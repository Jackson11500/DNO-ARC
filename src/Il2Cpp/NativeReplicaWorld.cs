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
        bool InputFiltered { get; }
        bool RecoveryInitialization { get; }
        bool NoPendingPlayerLoopWrites { get; }
        bool BoundToHost { get; }
        bool Unloaded(ulong generation);
        void RunLoaderStep(ReplicaLifecycle callbacks);
        void ApplyBaseline();
        void RunUnloaderStep();
        bool ReadUnmanaged(ReplicaSystem system,Native.Ref handle,int version,ulong boundary);
        void WriteUnmanaged(ReplicaSystem system,Native.Ref handle,int version,ulong boundary,bool value);
    }

    internal sealed class NativeReplicaWorld : IReplicaFrameWorld,IReplicaAccessFence,IUnmanagedReplicaAccess
    {
        readonly NativeWorldBinding binding;
        readonly INativeMapWorld game;
        readonly INativeReplicaHooks hooks;
        readonly NativeReplicaAccess access;
        readonly NativeLaunch launch;
        ReplicaSystem presentation;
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
        public bool LifecycleHooksReady {get{return Installed && hooks.LifecycleHooksReady;}}
        public bool NoPendingPlayerLoopWrites {get{return Installed && hooks.NoPendingPlayerLoopWrites;}}
        public bool RecoveryInitialization {get{return Installed && hooks.RecoveryInitialization;}}
        public bool BoundToHost {get{return applied && Installed && hooks.BoundToHost;}}
        public ulong SequenceNumber {get{return binding.Generation;}}
        public int Version {get{return access.Version;}}
        public int ManagedCount {get{return access.ManagedCount;}}
        public int UnmanagedCount {get{return access.UnmanagedCount;}}
        public bool Unloaded(ulong generation)
        {
            return generation==SequenceNumber && Installed && hooks.Unloaded(generation);
        }

        public void CompleteAllTrackedJobs(){access.CompleteAllTrackedJobs();}
        public bool ReadEnabled(ReplicaSystem system){return access.ReadEnabled(system);}
        public void WriteEnabled(ReplicaSystem system,bool value){access.WriteEnabled(system,value);}

        public ReplicaSystem[] Snapshot()
        {
            int version=Version;
            var result=access.Snapshot();
            var root=default(ReplicaSystem);
            foreach(var system in result)
            {
                if(!system.Managed || system.Assembly!="Unity.Entities" ||
                    system.FullName!="Unity.Entities.PresentationSystemGroup")continue;
                Require(root.Handle==0 && system.Handle!=0 && system.World==SequenceNumber);
                root=system;
            }
            Require(version==Version);
            presentationVersion=version;
            presentation=root;
            return result;
        }

        public bool TryPresentationRoot(out ReplicaSystem root)
        {
            root=default(ReplicaSystem);
            if(!BoundToHost || !IsCreated || presentation.Handle==0)return false;
            Require(Version==presentationVersion && presentation.World==SequenceNumber);
            root=presentation;
            return true;
        }

        void Check(ReplicaSystem system,int version,ulong boundary)
        {
            Require(!system.Managed && system.Handle!=0 && system.World==SequenceNumber &&
                boundary!=0 && BoundaryId==boundary && HookReady && ManagedHookReady &&
                InputFiltered && LifecycleHooksReady && Version==version);
        }

        public Native.Ref Resolve(ReplicaSystem system,int version,ulong boundary)
        {
            Check(system,version,boundary);
            var value=access.ResolveHandle(system,version,boundary);
            try { Check(system,version,boundary);return value; }
            catch {value.Dispose();throw;}
        }

        public bool ReadEnabled(ReplicaSystem system,Native.Ref handle,int version,ulong boundary)
        {
            Check(system,version,boundary);
            bool value=hooks.ReadUnmanaged(system,handle,version,boundary);
            Check(system,version,boundary);
            return value;
        }

        public void WriteEnabled(ReplicaSystem system,Native.Ref handle,int version,ulong boundary,bool value)
        {
            Check(system,version,boundary);
            hooks.WriteUnmanaged(system,handle,version,boundary,value);
            Check(system,version,boundary);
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

        public void RunLoaderStep(ReplicaLifecycle callbacks)
        {
            Require(!applied && callbacks==launch.Replica);
            Begin(RootBoundary.Initialization);
            hooks.RunLoaderStep(callbacks);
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
