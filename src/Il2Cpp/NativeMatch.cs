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
        readonly Action<NativeLaunch> connect;
        readonly Action<string> log;
        readonly string directory;
        readonly SessionManifest build;
        Room room;
        LobbySelection choice;
        NativeLaunch launch;
        long started;
        bool arming,attached,closing,closed,busy,reported;

        internal NativeMatch(bool host,INativeMapWorld game,INativeReplicaHooks replica,
            Action<NativeLaunch> connect,string directory,SessionManifest build,Action<string> log)
        {
            Require(game!=null && connect!=null && host==(replica==null) &&
                !string.IsNullOrEmpty(directory) && Path.IsPathFullyQualified(directory) && build!=null);
            foreach(var hash in new[]{build.GameHash,build.AdapterHash,build.SchemaHash,build.ContentHash})
            {
                LobbyWire.CheckHash(hash);
                Require(hash!=new string('0',64));
            }
            this.host=host;
            this.game=game;
            this.replica=replica;
            this.connect=connect;
            this.directory=directory;
            this.log=log;
            this.build=new SessionManifest{GameHash=build.GameHash,AdapterHash=build.AdapterHash,
                SchemaHash=build.SchemaHash,ContentHash=build.ContentHash};
        }

        static void Require(bool ok)
        {
            if(!ok)throw new InvalidOperationException("Invalid native room handoff");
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
            if(!game.Armed(host,selection.Freeze()) || game.WorldBinding==null ||
                !game.WorldBinding.Matches() || !game.DecoderVerified || !game.InputIntercepted ||
                (!Claimed && game.Menu==IntPtr.Zero))return false;
            return host ? game.CaptureContractVerified : replica.Binding==game.WorldBinding &&
                replica.InputFiltered && replica.ManagedHookReady && replica.UnmanagedHookReady &&
                replica.LifecycleHooksReady;
        }

        internal static void ConfigureRoom(NativeMatch match,Room value,Func<int,int,LobbySelection> resolve)
        {
            if(match==null)value.ConfigureSelectionOnly(resolve);
            else match.Configure(value,resolve);
        }

        internal void Configure(Room value,Func<int,int,LobbySelection> resolve)
        {
            Require(owner==Thread.CurrentThread.ManagedThreadId && value!=null && !value.Active &&
                room==null && !closing && resolve!=null);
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
                                connect(launch);
                                arming=true;
                                launch.Arm();
                                return true;
                            }
                        }
                        Require(observersGone);
                        if(!launch.Poll(now,false))
                        {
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
                                launch.Attach(directory,build);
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
                        game.Stop();
                        if(game.WorldBinding!=null)game.WorldBinding.Dispose();
                    }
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
