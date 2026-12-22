using System;
using System.IO;
using System.Threading;
using DnoCoop.Core;
using DnoCoop.Transport;

namespace DnoCoop.Il2Cpp
{
    // A single owner follows the transport from the committed room through
    // the player loop installation, map transfer and confirmed unload. It
    // outlives the menu objects and never runs a simulation from the UI timer.
    internal sealed class NativeMatch
    {
        readonly int owner=Thread.CurrentThread.ManagedThreadId;
        readonly bool host;
        readonly INativeMapWorld game;
        readonly INativeReplicaHooks replica;
        readonly NativeWorldBinding binding;
        Native.Ref menu;
        readonly Action<string> log;
        readonly string directory;
        readonly NativeBuild build;
        SessionManifest manifest;
        Room room;
        LobbySelection choice;
        NativeLaunch launch;
        long started;
        bool arming,attached,closing,closed,busy,reported;

        // Bind the actual menu separately from the disposable multiplayer
        // page. Only a verified installer can supply the gameplay callbacks.
        internal static NativeMatch Prepare(bool host,IntPtr owner,string directory,NativeBuild build,
            Func<bool,IntPtr,INativeMapWorld> open,Action<string> log)
        {
            if(open==null)return null;
            Require(owner!=IntPtr.Zero && !string.IsNullOrEmpty(directory) &&
                Path.IsPathFullyQualified(directory) && build!=null);
            NativeSaveCodec.Contract();
            if(host)NativeCapture.VerifyContract();
            else
            {
                NativeLoad.VerifyContract();
            }
            NativeSites.Resolve(host);
            var game=open(host,owner);
            if(game==null)return null;
            try {return new NativeMatch(host,owner,game,directory,build,log);}
            catch
            {
                var world=game.WorldBinding;
                try {game.Stop();}
                finally {if(world!=null)world.Dispose();}
                throw;
            }
        }

        NativeMatch(bool host,IntPtr owner,INativeMapWorld game,string directory,NativeBuild build,Action<string> log)
        {
            this.host=host;
            this.game=game;
            replica=game.ReplicaHooks;
            binding=game.WorldBinding;
            Require(host==(replica==null) && binding!=null && binding.Generation!=0 &&
                (host || replica.Binding==binding) && InMenu(owner));
            menu=new Native.Ref(owner);
            this.directory=directory;
            this.log=log;
            this.build=build;
        }

        static void Require(bool ok)
        {
            if(!ok)throw new InvalidOperationException("Invalid native room handoff");
        }

        bool InMenu(IntPtr value)
        {
            return value!=IntPtr.Zero && game.Menu==value && game.WorldBinding==binding && binding.Matches() &&
                NativeLoad.CanSubmit(value,binding.Root.Value,binding.RawSequence);
        }

        void ReleaseMenu()
        {
            if(menu==null)return;
            menu.Dispose();
            menu=null;
        }

        internal bool Claimed { get {return choice!=null;} }
        internal bool Closing { get {return closing;} }
        internal bool Closed { get {return closed;} }
        internal NativeLaunch Launch {get{return launch;}}

        bool Available(LobbySelection selection)
        {
            if(owner!=Thread.CurrentThread.ManagedThreadId || closing || selection==null ||
                selection.Kind!=LobbyEntryKind.Map || selection.Rejoin || selection.Options.Sandbox!=null ||
                selection.Options.EndlessHealth==EndlessHealthRule.NotApplicable ||
                selection.MapContentHash==new string('0',64))return false;
            // After submission the old MainMenu is expected to disappear.
            // Check the committed world, never rerun menu preflight here.
            if(Claimed && !choice.Same(selection))return false;
            if(launch!=null && attached)return launch.Armed(host,selection);
            if(!game.Armed(host,selection.Freeze()) || menu==null || !InMenu(menu.Value) ||
                !game.DecoderVerified || !game.InputIntercepted || game.ReplicaHooks!=replica)return false;
            return host ? game.CaptureContractVerified : replica.Binding==game.WorldBinding &&
                replica.InputFiltered && replica.ManagedHookReady && replica.UnmanagedHookReady &&
                replica.LifecycleHooksReady && replica.RunGameHookReady;
        }

        internal static void ConfigureRoom(NativeMatch match,Room value,Func<int,int,LobbySelection> resolve)
        {
            if(match==null)value.ConfigureSelectionOnly(resolve);
            else match.Configure(value,resolve);
        }

        internal void Configure(Room value,Func<int,int,LobbySelection> resolve)
        {
            Require(owner==Thread.CurrentThread.ManagedThreadId && value!=null && !value.Active &&
                room==null && !closing && resolve!=null && value.BuildFingerprint==build.Fingerprint);
            value.Configure(resolve,Available);
            room=value;
        }

        // The caller clears its local reference only when ownership transfers.
        internal void Claim(ref Room value,long now)
        {
            Require(owner==Thread.CurrentThread.ManagedThreadId && !busy && !Claimed && !closing &&
                room!=null && value==room && room.Active && room.Started && room.Ready &&
                room.IsHost==host && !room.HandedOff && now>=0);
            var selected=room.Selection.Freeze();
            selected.Validate();
            Require(Available(selected) && selected.Same(room.Selection));
            manifest=build.ForMap(selected.MapContentHash);
            choice=selected;
            started=now;
            value=null;
            Report("claimed",now,null);
        }

        void Report(string phase,long now,Exception error)
        {
            try
            {
                if(log!=null)log("Room handoff stage="+phase+" role="+(host?"host":"guest")+
                    " epoch="+(choice==null?0:choice.Epoch)+" revision="+(choice==null?0:choice.Revision)+
                    " elapsedMs="+Math.Max(0,now-started)+(error==null?"":" error="+error.GetType().Name));
            }
            catch { }
        }

        void CheckRoster()
        {
            room.Tick();
            Require(room.Active && room.Started && room.Ready && room.IsHost==host &&
                choice.Same(room.Selection) && Available(choice));
        }

        // Return true while we own any native or network resources. Do not
        // submit until both observer removal and control installation have
        // been read back. Only CoopSession may poll the room once attached.
        internal bool Poll(long now,bool observersGone,bool cancel)
        {
            Require(owner==Thread.CurrentThread.ManagedThreadId && !busy && now>=0);
            if(closed)return false;
            busy=true;
            try
            {
                closing|=cancel;
                if(!closing)
                {
                    try
                    {
                        Require(Claimed && now>=started);
                        if(!attached)
                        {
                            if(now-started>15000)throw new TimeoutException("Native loop registration timeout");
                            CheckRoster();
                            if(launch==null)
                            {
                                if(!observersGone)return true;
                                launch=host?new NativeLaunch(room,game,null,log):NativeReplicaWorld.Create(room,game,replica,log);
                                game.Connect(launch);
                                if(!launch.CallbacksInstalled)
                                {
                                    Report("callback-registration-mismatch",now,null);
                                    throw new InvalidOperationException("Native callback registration mismatch");
                                }
                                Require(InMenu(menu.Value) && launch.WorldBinding==binding);
                                Report("callbacks-verified",now,null);
                                arming=true;
                                launch.Arm();
                                return true;
                            }
                        }
                        Require(observersGone);
                        if(attached && menu!=null && launch.Session.WorldSubmitted)ReleaseMenu();
                        if(!launch.Poll(now,false))
                        {
                            ReleaseMenu();
                            closing=closed=true;
                            Report("released",now,null);
                            return false;
                        }
                        if(launch.Faulted)closing=true;
                        else
                        {
                            if(!attached && launch.ReadyToAttach)
                            {
                                CheckRoster();
                                launch.Attach(directory,manifest);
                                attached=true;
                                Report("attached",now,null);
                            }
                            return true;
                        }
                    }
                    catch(Exception e)
                    {
                        closing=true;
                        Report(attached?"session-failed":arming?"schedule-failed":"claim-failed",now,e);
                    }
                }
                try
                {
                    if(arming)
                    {
                        if(launch.Poll(now,true))return true;
                    }
                    else
                    {
                        if(room!=null)room.Dispose();
                        if(launch==null)game.Stop();
                        else
                        {
                            launch.Stop();
                            if(!launch.Disconnect())return true;
                        }
                        binding.Dispose();
                    }
                    ReleaseMenu();
                    closed=true;
                    Report("released",now,null);
                    return false;
                }
                catch(Exception e)
                {
                    if(!reported){reported=true;Report("release-pending",now,e);}
                    return true;
                }
            }
            finally {busy=false;}
        }
    }
}
