using System;

namespace DnoCoop.Il2Cpp
{
    // Engine-specific callbacks only. The root gate supplies the boundary
    // number, NativeSystems resolves handles, and NativeReplicaAccess
    // validates the native system again before and after each operation.
    internal interface INativeReplicaHooks
    {
        NativeWorldBinding Binding { get; }
        bool InstalledFor(ReplicaFrameGate gate);
        bool ManagedHookReady { get; }
        bool UnmanagedHookReady { get; }
        bool LifecycleHooksReady { get; }
        bool RunGameHookReady { get; }
        bool InputFiltered { get; }
        bool RecoveryInitialization { get; }
        bool NoPendingPlayerLoopWrites { get; }
        bool BoundToHost { get; }
        bool Unloaded(ulong generation);
        void ApplyBaseline();
        void RunUnloaderStep();
    }

    internal sealed class NativeReplicaWorld : IReplicaFrameWorld,IReplicaAccessFence,IUnmanagedReplicaAccess,IReplicaLoaderWindow
    {
        readonly NativeWorldBinding binding;
        readonly INativeMapWorld game;
        readonly INativeReplicaHooks hooks;
        readonly NativeReplicaAccess access;
        readonly NativeLaunch launch;
        ReplicaSystem presentation,transforms;
        readonly ReplicaSystem[] input=new ReplicaSystem[3];
        long displayed;
        int presentationVersion;
        ulong lastLifecycle;
        bool applied;

        NativeReplicaWorld(Room room,INativeMapWorld game,INativeReplicaHooks hooks,Action<string> log)
        {
            Require(room!=null && room.Started && !room.IsHost && game!=null && hooks!=null);
            this.game=game;
            this.hooks=hooks;
            binding=game.WorldBinding;
            Require(binding!=null && hooks.Binding==binding && binding.Matches());
            access=new NativeReplicaAccess(binding,this,this);
            launch=new NativeLaunch(room,game,this,log);
        }

        internal static NativeLaunch Create(Room room,INativeMapWorld game,INativeReplicaHooks hooks,Action<string> log)
        {
            return new NativeReplicaWorld(room,game,hooks,log).launch;
        }

        static void Require(bool ok)
        {
            if(!ok)throw new InvalidOperationException("Replica access changed during handoff");
        }

        public NativeWorldBinding Binding {get{return binding;}}
        public IWorldHooks SessionHooks {get{return launch;}}
        public ulong BoundaryId {get{return launch==null?0:launch.GuestGate.BoundaryId;}}
        public bool IsReplica {get{return launch!=null && game.WorldBinding==binding && hooks.Binding==binding;}}
        public bool InstalledFor(ReplicaFrameGate gate)
        {
            return IsReplica && gate==launch.GuestGate && hooks.InstalledFor(gate);
        }
        bool Installed {get{return IsReplica && InstalledFor(launch.GuestGate);}}
        public bool IsMainThread {get{return access.IsMainThread;}}
        public bool AtBoundary {get{return access.AtBoundary;}}
        public bool IsCreated {get{return access.IsCreated;}}
        public bool ManagedHookReady {get{return Installed && hooks.ManagedHookReady;}}
        public bool HookReady {get{return Installed && hooks.UnmanagedHookReady;}}
        public bool UnmanagedHookReady {get{return HookReady;}}
        public bool InputFiltered {get{return Installed && hooks.InputFiltered && game.InputIntercepted;}}
        public bool LifecycleHooksReady {get{return Installed && hooks.LifecycleHooksReady && hooks.RunGameHookReady;}}
        public bool NoPendingPlayerLoopWrites {get{return Installed && hooks.NoPendingPlayerLoopWrites;}}
        public bool RecoveryInitialization {get{return Installed && hooks.RecoveryInitialization;}}
        public bool BoundToHost {get{return applied && Installed && hooks.BoundToHost;}}
        public ulong SequenceNumber {get{return binding.Generation;}}
        public int Version {get{return access.Version;}}
        public int ManagedCount {get{return access.ManagedCount;}}
        public int UnmanagedCount {get{return access.UnmanagedCount;}}
        public bool OwnsMappedGame(ulong generation)
        {
            // Access already verifies the default world, raw sequence, live
            // system generation and the independent hooks on every entry.
            return IsMainThread && generation==SequenceNumber && Installed && LifecycleHooksReady &&
                launch.Loader.Mapped && launch.Session!=null && launch.Session.WorldSubmitted &&
                !launch.Faulted && !game.Unloaded && game.OwnsWorld && (!applied || hooks.BoundToHost);
        }

        public bool Unloaded(ulong generation)
        {
            return generation==SequenceNumber && Installed && (hooks.Unloaded(generation) || launch.CancelledInMenu);
        }

        public void CompleteAllTrackedJobs(){access.CompleteAllTrackedJobs();}
        public bool ReadEnabled(ReplicaSystem system){return access.ReadEnabled(system);}
        public void WriteEnabled(ReplicaSystem system,bool value){access.WriteEnabled(system,value);}

        public ReplicaSystem[] Snapshot()
        {
            int version=Version;
            var result=access.Snapshot();
            var root=default(ReplicaSystem);
            var matrix=default(ReplicaSystem);
            Array.Clear(input,0,input.Length);
            foreach(var system in result)
            {
                int stage=ReplicaGuard.InputStage(system);
                if(stage>=0)
                {
                    Require(input[stage].Handle==0 && system.Handle!=0 && system.World==SequenceNumber);
                    input[stage]=system;
                }
                if(!system.Managed && system.Assembly=="Unity.Transforms" &&
                    system.FullName=="Unity.Transforms.LocalToWorldSystem")
                {
                    Require(matrix.Handle==0 && system.Handle!=0 && system.World==SequenceNumber);
                    matrix=system;
                }
                if(!system.Managed || system.Assembly!="Unity.Entities" ||
                    system.FullName!="Unity.Entities.PresentationSystemGroup")continue;
                Require(root.Handle==0 && system.Handle!=0 && system.World==SequenceNumber);
                root=system;
            }
            Require(version==Version);
            presentationVersion=version;
            presentation=root;
            transforms=matrix;
            return result;
        }

        internal bool InsideInput {get{return access.InsideInput;}}
        internal bool AdmitInput(IntPtr origin,IntPtr instance)
        {
            return access.AdmitInput(origin,instance);
        }

        void CheckInput(ReplicaSystem system)
        {
            Require(AtBoundary && BoundToHost && InputFiltered && LifecycleHooksReady &&
                launch.CurrentBoundary==RootBoundary.Simulation && Version==presentationVersion &&
                launch.Session.Running && !launch.Session.AligningPause && launch.SimulatedSteps==0 &&
                system.Handle!=0 && launch.Replica.AllowUpdate(system));
        }

        internal int ReadPlayerInput()
        {
            int enabled=0;
            // Check the entire chain before executing the first producer.
            for(int i=0;i<input.Length;++i)
            {
                CheckInput(input[i]);
                if(access.ReadEnabled(input[i]))enabled|=1<<i;
            }
            // A disabled producer may leave stale input for the next one.
            // Leave the whole chain idle without changing any Enabled bit.
            if(enabled!=7)return enabled;
            for(int i=0;i<input.Length;++i)
            {
                CheckInput(input[i]);
                Require(access.UpdateInput(input[i]));
                CheckInput(input[i]);
            }
            return enabled;
        }

        public void RefreshTransforms()
        {
            long received=launch.Session.DisplayUpdates;
            if(received==displayed)return;
            try
            {
                Require(received>displayed && AtBoundary && BoundToHost && LifecycleHooksReady &&
                    launch.CurrentBoundary==RootBoundary.Simulation && Version==presentationVersion &&
                    transforms.Handle!=0 && launch.Replica.AllowUpdate(transforms));
                access.RefreshTransforms(transforms);
                Require(AtBoundary && BoundToHost && LifecycleHooksReady && Version==presentationVersion &&
                    launch.Replica.AllowUpdate(transforms) && received==launch.Session.DisplayUpdates);
                launch.Session.TransformsRefreshed(received-displayed);
            }
            catch(Exception error)
            {
                launch.Session.TransformRefreshFailed(received-displayed,error);
                throw;
            }
            displayed=received;
        }

        internal bool AdmitTransform(IntPtr origin,IntPtr handle)
        {
            return access.AdmitTransform(origin,handle);
        }

        internal ReplicaSystem IdentifyUpdate(IntPtr origin,IntPtr value,bool managed)
        {
            Require(Installed && BoundToHost && LifecycleHooksReady && launch.GuestGate.Presenting);
            var system=access.IdentifyUpdate(origin,value,managed);
            Require(Installed && BoundToHost && LifecycleHooksReady && launch.GuestGate.Presenting);
            return system;
        }

        public bool TryPresentationRoot(out ReplicaSystem root)
        {
            root=default(ReplicaSystem);
            if(!BoundToHost || !IsCreated || presentation.Handle==0)return false;
            Require(Version==presentationVersion && presentation.World==SequenceNumber);
            root=presentation;
            return true;
        }

        public void VerifyBoundary(ReplicaSystem system,int version,ulong boundary)
        {
            Require(!system.Managed && system.Handle!=0 && system.World==SequenceNumber &&
                boundary!=0 && BoundaryId==boundary && HookReady && ManagedHookReady &&
                InputFiltered && LifecycleHooksReady && Version==version);
        }

        public Native.Ref Resolve(ReplicaSystem system,int version,ulong boundary)
        {
            VerifyBoundary(system,version,boundary);
            var value=access.ResolveHandle(system,version,boundary);
            try { VerifyBoundary(system,version,boundary);return value; }
            catch {value.Dispose();throw;}
        }

        void Begin(RootBoundary expected)
        {
            Require(Installed && ManagedHookReady && HookReady && InputFiltered && LifecycleHooksReady &&
                AtBoundary && launch.CurrentBoundary==expected && BoundaryId>lastLifecycle &&
                !Unloaded(SequenceNumber) && IsCreated);
            lastLifecycle=BoundaryId;
        }

        void End(bool unloading)
        {
            Require(Installed && ManagedHookReady && HookReady && InputFiltered && LifecycleHooksReady &&
                AtBoundary && BoundaryId==lastLifecycle &&
                (unloading && Unloaded(SequenceNumber) || IsCreated && !Unloaded(SequenceNumber)));
        }

        public bool AwaitingLoader(ReplicaSystem system)
        {
            return !applied && AtBoundary && Installed && LifecycleHooksReady &&
                launch.Replica.NeedsLoader && launch.Loader.Awaiting(system);
        }

        public void RunLoaderStep(ReplicaLifecycle callbacks)
        {
            Require(!applied && callbacks==launch.Replica);
            Begin(RootBoundary.Initialization);
            launch.Loader.Step(callbacks);
            End(false);
        }

        public void ApplyBaseline()
        {
            Require(!applied);
            Begin(RootBoundary.Simulation);
            hooks.ApplyBaseline();
            End(false);
            Require(hooks.BoundToHost);
            applied=true;
        }

        public void RunUnloaderStep()
        {
            Begin(RootBoundary.Initialization);
            hooks.RunUnloaderStep();
            End(true);
        }
    }
}
