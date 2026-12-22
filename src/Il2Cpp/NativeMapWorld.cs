using System;
using System.IO;
using System.Threading;
using DnoCoop.Core;
using P=System.IntPtr;

namespace DnoCoop.Il2Cpp
{
    internal enum NativeHookPoint
    {
        BeforeRunGame, BeforeManaged, BeforeUnmanaged, BeforePickables,
        AfterNavigations, AfterPrepare, AfterWorldLoaded, Confirm
    }

    internal sealed class NativeMapWorld : INativeMapWorld, INativeReplicaHooks
    {
        internal delegate NativeGamePort Acquire(bool host,NativeWorldBinding binding);
        static Acquire source;
        static int opening;
        static NativeGamePort pending;
        static bool draining,reportedWait;

        // A failed preparation has no NativeMatch for the regular poller.
        // Retain the original binding until the installer has really detached.
        internal static bool DrainFailedPreparation(Action<string> log)
        {
            var port=pending;
            if(port==null)return true;
            if(draining)return false;
            draining=true;
            string error=null;
            try
            {
                if(port.StopUnclaimed())
                {
                    port.WorldBinding.Dispose();
                    pending=null;
                    reportedWait=false;
                    if(log!=null)log("Room adapter stage=failed-setup-released generation="+port.WorldBinding.Generation);
                    return true;
                }
            }
            catch(Exception ex){error=ex.GetType().Name;}
            finally {draining=false;}
            if(!reportedWait && log!=null)
            {
                reportedWait=true;
                log("Room adapter stage=failed-setup-draining generation="+port.WorldBinding.Generation+
                    (error==null?"":" error="+error));
            }
            return false;
        }

        // Only a local installer can register. Never select a provider from a
        // remote handshake, a command line switch or a user-supplied file.
        internal static void RegisterLocal(Func<bool,NativeWorldBinding,INativeLocalGame> acquire)
        {
            if(acquire==null)throw new ArgumentNullException("acquire");
            Register((host,binding)=>{
                var local=acquire(host,binding);
                return local==null?null:new NativeLocalGame(host,binding,local).Port();
            });
        }

        internal static void Register(Acquire acquire)
        {
            if(acquire==null || Interlocked.CompareExchange(ref source,acquire,null)!=null)
                throw new InvalidOperationException("Invalid native game registration");
        }

        internal static NativeMatch Prepare(bool host,P menu,string directory,NativeBuild build,Action<string> log)
        {
            var acquire=Volatile.Read(ref source);
            if(acquire==null)
            {
                if(log!=null)log("Room adapter stage=unavailable role="+(host?"host":"guest")+" reason=missing-game-port");
                return null;
            }
            Require(Interlocked.CompareExchange(ref opening,1,0)==0);
            try
            {
                Require(DrainFailedPreparation(log));
                Require(menu!=P.Zero && !string.IsNullOrEmpty(directory) && Path.IsPathFullyQualified(directory) && build!=null);
                NativeSaveCodec.Contract();
                if(host)NativeCapture.VerifyContract();
                else NativeLoad.VerifyContract();
                var sites=NativeSites.Resolve(host);
                var binding=new NativeWorldBinding();
                NativeGamePort port=null;
                try
                {
                    Require(NativeLoad.IdleMenu(menu,binding.Root.Value,binding.RawSequence));
                    var acquired=acquire(host,binding);
                    if(acquired==null)
                    {
                        binding.Dispose();
                        if(log!=null)log("Room adapter stage=unavailable role="+(host?"host":"guest")+" reason=sites-not-installed");
                        return null;
                    }
                    acquired.Bind(host,binding,log);
                    port=acquired;
                    port.ConnectLocal();
                    var game=new NativeMapWorld(host,menu,build,binding,port,sites);
                    if(log!=null)log("Room adapter stage=bound role="+(host?"host":"guest")+" generation="+binding.Generation);
                    return new NativeMatch(host,menu,game,directory,build,log);
                }
                catch
                {
                    if(port==null || !port.HasReceiver)binding.Dispose();
                    else
                    {
                        pending=port;
                        DrainFailedPreparation(log);
                    }
                    throw;
                }
            }
            finally {Interlocked.Exchange(ref opening,0);}
        }

        readonly int owner=Thread.CurrentThread.ManagedThreadId;
        readonly bool host;
        readonly P menu;
        readonly NativeBuild build;
        readonly NativeWorldBinding binding;
        readonly NativeGameHooks hooks;
        readonly NativeGamePort port;
        readonly NativeSites sites;
        NativeLaunch launch;
        LobbySelection selected;
        bool stopping,stopped,disconnected,validated,prepared;

        static void Require(bool ok)
        {
            if(!ok)throw new InvalidOperationException("Invalid native map binding");
        }

        NativeMapWorld(bool host,P menu,NativeBuild build,NativeWorldBinding binding,NativeGamePort port,NativeSites expected)
        {
            this.host=host;
            this.menu=menu;
            this.build=build;
            this.binding=binding;
            this.port=port;
            hooks=new NativeGameHooks(port,binding);
            sites=expected;
            Require(Owner &&
                Menu==menu && port.Battlefield.OpeningActors==null && !port.Unloaded &&
                hooks.Snapshot().Same(default(NativeCallbackTable)) && Live && InputIntercepted &&
                NativeLoad.IdleMenu(menu,binding.Root.Value,binding.RawSequence));
        }

        bool Owner {get{return owner==Thread.CurrentThread.ManagedThreadId;}}
        // After a confirmed unload the entity map may release its World
        // before the player loop has finished draining its last callback.
        // A live registration still guards the loop. Only a live world can play.
        bool Registered {get{return Owner && !disconnected && port.WorldBinding==binding;}}
        bool Live {get{return Registered && binding.Matches();}}
        public INativeGameplay Gameplay {get{return port.Battlefield;}}
        public NativeWorldBinding WorldBinding {get{return binding;}}
        public INativeReplicaHooks ReplicaHooks {get{return host?null:this;}}
        public bool InputIntercepted {get{return Registered && hooks.Ready(sites);}}
        public bool DecoderVerified {get{return !stopping && Registered && port.DecoderVerified;}}
        public bool CaptureContractVerified {get{return host && !stopping && Registered && port.CaptureContractVerified;}}
        public bool Unloaded {get{return Owner && port.Unloaded;}}
        public bool OwnsWorld {get{return Registered && launch!=null && port.OwnsWorld;}}
        public P Menu {get{return Owner && !disconnected?NativeLoad.CurrentMenu():P.Zero;}}

        bool reportedReturnWait,reportedReturn;
        bool UnloadReported
        {
            get{return Registered && port.CanRelease;}
        }
        public bool CanReleaseAfterUnload
        {
            get
            {
                if(!UnloadReported)return false;
                bool ready=NativeLoad.ReturnedMenu(binding.Root.Value,binding.RawSequence) && UnloadReported;
                if(launch!=null && !ready && !reportedReturnWait){reportedReturnWait=true;launch.Report("menu-return-wait");}
                if(launch!=null && ready && !reportedReturn){reportedReturn=true;launch.Report("menu-return-verified");}
                return ready;
            }
        }

        // Bind the mapped ECS inventory privately first. Normal UI and
        // command access stay unavailable until the session publishes this
        // very index after all local baseline checks.
        NativeSaveFacts expected;
        NativeOpening.Index mapped;
        bool requested;
        NativeWorldBinding INativeReplicaHooks.Binding {get{return binding;}}
        bool GuestSites {get{return !host && InputIntercepted;}}
        bool INativeReplicaHooks.ManagedHookReady {get{return GuestSites;}}
        bool INativeReplicaHooks.UnmanagedHookReady {get{return GuestSites;}}
        bool INativeReplicaHooks.LifecycleHooksReady {get{return GuestSites;}}
        bool INativeReplicaHooks.RunGameHookReady {get{return GuestSites;}}
        bool INativeReplicaHooks.InputFiltered {get{return GuestSites;}}
        bool INativeReplicaHooks.RecoveryInitialization {get{return GuestSites && port.RecoveryInitialization;}}
        bool INativeReplicaHooks.NoPendingPlayerLoopWrites {get{return GuestSites && port.NoPendingPlayerLoopWrites;}}
        bool INativeReplicaHooks.InstalledFor(ReplicaFrameGate gate)
        {
            return GuestSites && launch!=null && gate!=null && gate==launch.GuestGate &&
                launch.Callbacks.Table.Same(hooks.Snapshot());
        }

        bool INativeReplicaHooks.Unloaded(ulong generation)
        {
            return !host && generation==binding.Generation && CanReleaseAfterUnload;
        }

        IOpeningActors INativeReplicaHooks.BoundActors {get{return mapped;}}
        bool INativeReplicaHooks.BoundToHost
        {
            get {return Registered && !host && mapped!=null && launch!=null && launch.SimulatedSteps==0 &&
                (port.Battlefield.OpeningActors==null || port.Battlefield.OpeningActors==mapped);}
        }

        void INativeReplicaHooks.ApplyBaseline(IOpeningActors actors)
        {
            var index=actors as NativeOpening.Index;
            Require(!host && prepared && validated && !stopping && mapped==null && expected!=null &&
                index!=null && port.Battlefield.OpeningActors==null && launch!=null && launch.CallbacksInstalled &&
                launch.Loader.Mapped && launch.CurrentBoundary==RootBoundary.Simulation &&
                launch.SimulatedSteps==0 && launch.Replica.ApplyingBaseline && OwnsWorld);
            index.CheckReplica(binding,expected);
            Require(launch.Replica.ApplyingBaseline && launch.SimulatedSteps==0 && OwnsWorld &&
                port.Battlefield.OpeningActors==null && launch.CallbacksInstalled);
            mapped=index;
            expected=null;
            launch.Report("guest-map-bound");
        }

        void INativeReplicaHooks.RequestUnload()
        {
            Require(!host && !requested && stopped && Registered && launch!=null &&
                launch.ClosingSubmittedGuest && launch.CallbacksInstalled && !port.Unloaded);
            requested=true;
            port.RequestUnload();
        }

        public bool Armed(bool role,LobbySelection choice)
        {
            if(!Owner || role!=host || stopping || choice==null || !port.Armed(role,choice.Freeze()) ||
                !Registered || !InputIntercepted || port.Unloaded)return false;
            if(launch!=null)return selected.Same(choice) && launch.Callbacks.Table.Same(ReadCallbacks());
            return Menu==menu && hooks.Snapshot().Same(default(NativeCallbackTable)) &&
                NativeLoad.IdleMenu(menu,binding.Root.Value,binding.RawSequence);
        }

        public void Connect(NativeLaunch next)
        {
            Require(next!=null && launch==null && !stopping && next.Game==this && next.WorldBinding==binding &&
                next.Callbacks.Table.Generation==binding.Generation && sites.Same(next.Callbacks.Table.Sites) &&
                InputIntercepted && !port.Unloaded && Menu==menu &&
                hooks.Snapshot().Same(default(NativeCallbackTable)));
            selected=next.SelectedMap;
            selected.Validate();
            launch=next;
            InstallInputsAndLoader(next);
        }

        // Gate original startup and both kinds of dispatch before permitting
        // any loader notification. Input is the last attachment on both roles.
        // A failed install can already own a callback, so keep the entire
        // launch rooted until the normal stop/disconnect path proves drain.
        void InstallInputsAndLoader(NativeLaunch next)
        {
            var full=next.Callbacks.Table;
            var prefix=new NativeCallbackTable{Generation=binding.Generation,Sites=sites};
            var point=NativeHookPoint.Confirm;
            try
            {
                if(!host)
                {
                    point=NativeHookPoint.BeforeRunGame;
                    prefix.RunGame=full.RunGame;
                    Install(point,sites.RunGame,prefix.RunGame,0,prefix);
                    point=NativeHookPoint.BeforeManaged;
                    prefix.Managed=full.Managed;
                    Install(point,sites.Managed,prefix.Managed,0,prefix);
                    point=NativeHookPoint.BeforeUnmanaged;
                    prefix.Unmanaged=full.Unmanaged;
                    Install(point,sites.Unmanaged,prefix.Unmanaged,sites.HandleBytes,prefix);
                    point=NativeHookPoint.BeforePickables;
                    prefix.Pickables=full.Pickables;
                    Install(point,sites.Pickables,prefix.Pickables,0,prefix);
                    point=NativeHookPoint.AfterNavigations;
                    prefix.Mapped=full.Mapped;
                    Install(point,sites.Mapped,prefix.Mapped,sites.MapBytes,prefix);
                    point=NativeHookPoint.AfterPrepare;
                    prefix.Prepared=full.Prepared;
                    Install(point,sites.Prepared,prefix.Prepared,0,prefix);
                    point=NativeHookPoint.AfterWorldLoaded;
                    prefix.Finished=full.Finished;
                    Install(point,sites.Finished,prefix.Finished,0,prefix);
                }
                point=NativeHookPoint.Confirm;
                prefix.Confirm=full.Confirm;
                Install(point,sites.Input,prefix.Confirm,sites.EntityBytes,prefix);
                Require(prefix.Same(full));
                hooks.Activate(next);
            }
            catch(Exception ex)
            {
                next.Report("hook-install-failed-"+point,ex);
                throw;
            }
        }

        void Install(NativeHookPoint point,P method,P entry,int size,NativeCallbackTable expected)
        {
            Require(method!=P.Zero && entry!=P.Zero && size>=0 && !stopping && Live && InputIntercepted &&
                !port.Unloaded && Menu==menu);
            hooks.Install(launch,point,method,entry,size);
            Require(!stopping && Live && InputIntercepted && !port.Unloaded && Menu==menu &&
                expected.Same(hooks.Snapshot()));
        }

        public NativeCallbackTable ReadCallbacks()
        {
            Require(Owner);
            return hooks.Snapshot();
        }

        public bool Disconnect(NativeLaunch previous)
        {
            Require(Owner && stopped && !disconnected && previous!=null && previous.Game==this);
            if(launch==null)return hooks.Snapshot().Same(default(NativeCallbackTable));
            Require(previous==launch);
            if(!hooks.Disconnect(previous))return false;
            mapped=null;
            expected=null;
            disconnected=true;
            return true;
        }

        public void ValidatePayload(string path,SessionManifest manifest)
        {
            Require(!validated && selected!=null && manifest!=null && Armed(host,selected));
            var local=build.ForMap(selected.MapContentHash);
            if(manifest.GameHash!=local.GameHash || manifest.AdapterHash!=local.AdapterHash ||
                manifest.ContentHash!=local.ContentHash || manifest.SchemaHash!=local.SchemaHash ||
                manifest.Map!=selected.Map || manifest.Difficulty!=selected.Difficulty || manifest.Epoch!=selected.Epoch)
                throw new InvalidDataException("Payload differs from committed native map");
            Require(launch!=null && launch.Session!=null && launch.CompletedTick==0);
            var facts=launch.Session.CheckMapOffer(this,host,path,manifest);
            Require(facts.Map==selected.Map && facts.Difficulty==selected.Difficulty && Armed(host,selected));
            if(!host)expected=facts;
            validated=true;
        }

        internal bool CanBuildReplica
        {
            get
            {
                return Owner && !host && validated && !prepared && expected!=null && launch!=null &&
                    launch.Session!=null && launch.CurrentBoundary==RootBoundary.Simulation &&
                    launch.CompletedTick==0 && launch.SimulatedSteps==0 && launch.Replica.IsolatedAtBoundary &&
                    port.Battlefield.OpeningActors==null && Armed(false,selected) &&
                    NativeLoad.CanSubmit(menu,binding.Root.Value,binding.RawSequence);
            }
        }

        public void PrepareReplica(ulong tick,MapReplica baseline,NativeSaveFacts facts)
        {
            Require(CanBuildReplica && baseline!=null && facts==expected && tick==launch.CompletedTick &&
                facts.Map==selected.Map && facts.Difficulty==selected.Difficulty);
            launch.Session.CheckMapLoad(this,tick,baseline,facts);
            prepared=true;
            Require(Armed(false,selected) && launch.CompletedTick==tick && launch.SimulatedSteps==0 &&
                launch.Replica.IsolatedAtBoundary && port.Battlefield.OpeningActors==null);
        }

        public IOpeningActors OpeningActors
        {
            get{return port.Battlefield.OpeningActors;}
            set
            {
                Require(Owner);
                if(value!=null)Require(validated && Armed(host,selected) && value.Generation==binding.Generation &&
                    launch.CurrentBoundary==RootBoundary.Simulation && port.Battlefield.OpeningActors==null &&
                    (host || prepared && value==mapped && launch.Replica.FrozenAndBound && launch.SimulatedSteps==0));
                port.Battlefield.OpeningActors=value;
                Require(port.Battlefield.OpeningActors==value);
            }
        }

        public void Stop()
        {
            Require(Owner);
            if(stopped)return;
            stopping=true;
            if(launch==null)
            {
                if(!port.StopUnclaimed())throw new InvalidOperationException("Pending menu hook release");
            }
            else port.Stop();
            stopped=true;
        }
    }
}
