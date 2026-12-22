using System;
using System.Collections.Generic;
using System.Threading;

namespace DnoCoop.Il2Cpp
{
    // A system identity, never a native address. Handle is the complete
    // SystemHandle.ToUlong() token (including its generation), not a slot.
    public struct ReplicaSystem
    {
        public readonly ulong World, Handle;
        public readonly bool Managed;
        public readonly string Assembly, FullName;

        public ReplicaSystem(ulong world, ulong handle, bool managed, string assembly, string fullName)
        {
            World = world;
            Handle = handle;
            Managed = managed;
            Assembly = assembly;
            FullName = fullName;
        }

        internal bool Same(ReplicaSystem other)
        {
            return World == other.World && Handle == other.Handle && Managed == other.Managed &&
                Assembly == other.Assembly && FullName == other.FullName;
        }
    }

    // The native adapter owns the scheduler hooks, lifetime checks and job
    // barrier. Both kinds of handles must be enumerated once, without aliases.
    // Read/WriteEnabled must validate the system against this exact World and
    // IsSystemValid at access time. A menu callback is not a world boundary.
    public interface IReplicaWorld
    {
        bool IsMainThread { get; }
        bool AtBoundary { get; }
        bool IsReplica { get; }
        bool IsCreated { get; }
        bool ManagedHookReady { get; }
        bool UnmanagedHookReady { get; }
        bool InputFiltered { get; }
        ulong SequenceNumber { get; }
        int Version { get; }
        int ManagedCount { get; }
        int UnmanagedCount { get; }
        void CompleteAllTrackedJobs();
        ReplicaSystem[] Snapshot();
        bool ReadEnabled(ReplicaSystem system);
        void WriteEnabled(ReplicaSystem system, bool enabled);
    }

    // Only the native loader can identify the exact, already enabled
    // instance it still needs. This never changes the update allowlist.
    internal interface IReplicaLoaderWindow
    {
        bool AwaitingLoader(ReplicaSystem system);
        bool RetainUnloader(ReplicaSystem system);
    }

    public sealed class ReplicaGuard
    {
        // Exact assembly, class and implementation kind. Never grant access
        // based on a parent, group, short name or namespace. Native command
        // filtering is a separate prerequisite, including for input and UI.
        static readonly HashSet<string> Managed = new HashSet<string>(StringComparer.Ordinal)
        {
            "DNO.Main:Systems.ComponentSystemGroups.GameplayInitializationSystemsGroup",
            "DNO.Main:Systems.ComponentSystemGroups.PhysicsSystemsGroup",
            "DNO.Main:Systems.ComponentSystemGroups.ChangeCommandBufferSystem",
            "DNO.Main:Systems.ComponentSystemGroups.DestroyCommandBufferSystem",
            "DNO.Main:Systems.CameraControllerSystem",
            "DNO.Main:Systems.GameCursorSystem",
            "DNO.Main:Systems.GroundCursorSystem",
            "DNO.Main:Systems.InputSystems.PlayerInputSystem",
            "DNO.Main:Systems.ObjectSelectionSystem",
            "DNO.Main:Systems.SquadsSystem",
            "DNO.Main:Systems.GameStateSystems.UIInputHandler",
            "DNO.Main:Systems.GameStateSystems.UIBridge",
            "DNO.Main:Systems.GameStateSystems.GameStateUpdateHandler",
            "DNO.Main:Systems.GameStateSystems.UIUpdateHandler",
            "DNO.Main:Systems.SharedContainersSystem",
            "DNO.Main:Systems.SpaceCacheSystem",
            "DNO.Main:Systems.PlayerEntitiesSpatialMapSystem",
            "DNO.Main:Systems.SmoothedTransformMatrixUpdateSystem",
            "DNO.Main:Systems.DrawSystems.BarDrawSystem",
            "DNO.Main:Systems.DrawSystems.AttackRangeDrawSystem",
            "DNO.Main:Systems.DrawSystems.AttackPointCursorDrawSystem",
            "DNO.Main:Systems.DrawSystems.LinkLineDrawSystem",
            "DNO.Main:Systems.DrawSystems.GrassRenderSystem",
            "DNO.Main:Systems.MinimapSystem",
            "DNO.Main:Systems.AudioBridge",
            "Unity.Entities:Unity.Entities.InitializationSystemGroup",
            "Unity.Entities:Unity.Entities.SimulationSystemGroup",
            "Unity.Entities:Unity.Entities.PresentationSystemGroup",
            "Unity.Entities:Unity.Entities.FixedStepSimulationSystemGroup",
            "Unity.Entities:Unity.Entities.VariableRateSimulationSystemGroup",
            "Unity.Entities:Unity.Entities.LateSimulationSystemGroup",
            "Unity.Entities:Unity.Entities.BeginInitializationEntityCommandBufferSystem",
            "Unity.Entities:Unity.Entities.EndInitializationEntityCommandBufferSystem",
            "Unity.Entities:Unity.Entities.BeginFixedStepSimulationEntityCommandBufferSystem",
            "Unity.Entities:Unity.Entities.EndFixedStepSimulationEntityCommandBufferSystem",
            "Unity.Entities:Unity.Entities.BeginVariableRateSimulationEntityCommandBufferSystem",
            "Unity.Entities:Unity.Entities.EndVariableRateSimulationEntityCommandBufferSystem",
            "Unity.Entities:Unity.Entities.BeginSimulationEntityCommandBufferSystem",
            "Unity.Entities:Unity.Entities.EndSimulationEntityCommandBufferSystem",
            "Unity.Entities:Unity.Entities.BeginPresentationEntityCommandBufferSystem",
            "Unity.Entities:Unity.Entities.RetainBlobAssetSystem",
            "Unity.Entities.Hybrid:Unity.Entities.UpdateWorldTimeSystem",
            "Unity.Scenes:Unity.Scenes.ResolveSceneReferenceSystem",
            "Unity.Scenes:Unity.Scenes.SceneSectionStreamingSystem",
            "Unity.Scenes:Unity.Scenes.SceneSystemGroup",
            "Unity.Transforms:Unity.Transforms.TransformSystemGroup",
            "Unity.Entities.Graphics:Unity.Rendering.DeformationsInPresentation",
            "Unity.Entities.Graphics:Unity.Rendering.PushMeshDataSystem",
            "Unity.Entities.Graphics:Unity.Rendering.PushSkinMatrixSystem",
            "Unity.Entities.Graphics:Unity.Rendering.HybridLightBakingDataSystem",
            "Unity.Entities.Graphics:Unity.Rendering.RegisterMaterialsAndMeshesSystem",
            "Unity.Entities.Graphics:Unity.Rendering.EntitiesGraphicsSystem",
            "Unity.Entities.Graphics:Unity.Rendering.AddLODRequirementComponents",
            "Unity.Entities.Graphics:Unity.Rendering.LODRequirementsUpdateSystem",
            "Unity.Entities.Graphics:Unity.Rendering.MatrixPreviousSystem",
            "Unity.Entities.Graphics:Unity.Rendering.MatrixPreviousInitializationSystem",
            "Unity.Entities.Graphics:Unity.Rendering.LightProbeUpdateSystem",
            "Unity.Entities.Graphics:Unity.Rendering.ManageSHPropertiesSystem",
            "Unity.Entities.Graphics:Unity.Rendering.AddWorldAndChunkRenderBounds",
            "Unity.Entities.Graphics:Unity.Rendering.RenderBoundsUpdateSystem",
            "Unity.Entities.Graphics:Unity.Rendering.StructuralChangePresentationSystemGroup",
            "Unity.Entities.Graphics:Unity.Rendering.UpdateHybridChunksStructure",
            "Unity.Entities.Graphics:Unity.Rendering.UpdatePresentationSystemGroup"
        };

        static readonly HashSet<string> Unmanaged = new HashSet<string>(StringComparer.Ordinal)
        {
            "Unity.Entities:Unity.Entities.WorldUpdateAllocatorResetSystem",
            "Unity.Entities.Hybrid:Unity.Entities.CompanionGameObjectUpdateSystem",
            "Unity.Transforms.Hybrid:Unity.Entities.CompanionGameObjectUpdateTransformSystem",
            "Unity.Scenes:Unity.Scenes.SceneSystem",
            "Unity.Scenes:Unity.Scenes.WeakAssetReferenceLoadingSystem",
            "Unity.Transforms:Unity.Transforms.ParentSystem",
            "Unity.Transforms:Unity.Transforms.LocalToWorldSystem"
        };

        // Only these existing producers may run outside presentation.
        // No command processor, command buffer playback or parent group.
        internal static int InputStage(ReplicaSystem system)
        {
            if(!system.Managed || system.Assembly!="DNO.Main")return -1;
            switch(system.FullName)
            {
                case "Systems.InputSystems.PlayerInputSystem":return 0;
                case "Systems.GameStateSystems.UIInputHandler":return 1;
                case "Systems.ObjectSelectionSystem":return 2;
                default:return -1;
            }
        }

        internal static bool InPolicy(ReplicaSystem system)
        {
            if (string.IsNullOrEmpty(system.Assembly) || string.IsNullOrEmpty(system.FullName) ||
                system.Assembly.IndexOf(':') >= 0 || system.FullName.IndexOf(':') >= 0) return false;
            return (system.Managed ? Managed : Unmanaged).Contains(system.Assembly + ":" + system.FullName);
        }

        sealed class Entry
        {
            public ReplicaSystem Identity;
            public bool Allowed, Original;
        }

        readonly IReplicaWorld world;
        readonly int thread;
        readonly List<Entry> changed = new List<Entry>();
        Dictionary<ulong, Entry> inventory;
        ulong sequence;
        int version, managedCount, unmanagedCount;
        bool busy, closed;
        public bool Armed { get; private set; }
        public bool Faulted { get; private set; }
        public int DisabledCount { get; private set; }
        internal bool InventoryCurrent { get { return Armed && !busy && world.Version == version; } }

        public ReplicaGuard(IReplicaWorld world)
        {
            if (world == null) throw new ArgumentNullException("world");
            this.world = world;
            thread = Thread.CurrentThread.ManagedThreadId;
        }

        bool OnOwnerThread { get { return Thread.CurrentThread.ManagedThreadId == thread && world.IsMainThread; } }
        bool HooksReady { get { return world.IsReplica && world.ManagedHookReady && world.UnmanagedHookReady && world.InputFiltered; } }

        // Invoked before each managed or unmanaged update. The Enabled bit
        // alone cannot block a system re-enabled later in the same frame.
        public bool AllowUpdate(ReplicaSystem system)
        {
            if (!Armed || busy || Faulted || closed || system.World != sequence) return false;
            try
            {
                Entry known;
                return OnOwnerThread && HooksReady && world.IsCreated && world.SequenceNumber == sequence &&
                    world.Version == version && inventory.TryGetValue(system.Handle, out known) &&
                    known.Allowed && known.Identity.Same(system);
            }
            catch { Faulted = true; Armed = false; return false; }
        }

        public void Arm()
        {
            if (closed || busy || Armed || Faulted) throw new InvalidOperationException("Unexpected replica arm");
            Apply(false);
        }

        public void Enforce()
        {
            if (!Armed || busy || Faulted) throw new InvalidOperationException("Inactive replica guard");
            Apply(false);
        }

        // Run while the scheduler is still fenced, before removing either hook.
        public void Restore()
        {
            if (closed) return;
            if (busy) throw new InvalidOperationException("Replica boundary reentry");
            Apply(true);
        }

        void Check(int expected)
        {
            if (!OnOwnerThread || !world.AtBoundary || !HooksReady || !world.IsCreated ||
                world.SequenceNumber != sequence || world.Version != expected)
                throw new InvalidOperationException("Replica world boundary changed");
        }

        bool Read(ReplicaSystem system, int expected)
        {
            Check(expected);
            bool result = world.ReadEnabled(system);
            Check(expected);
            return result;
        }

        void Write(ReplicaSystem system, bool enabled, int expected)
        {
            Check(expected);
            world.WriteEnabled(system, enabled);
            if (Read(system, expected) != enabled)
                throw new InvalidOperationException("Replica system ignored enabled-state change");
        }

        void Refresh(int expected)
        {
            Check(expected);
            int managed = world.ManagedCount, unmanaged = world.UnmanagedCount;
            if (managed < 0 || unmanaged < 0 || checked(managed + unmanaged) == 0)
                throw new InvalidOperationException("Invalid replica system counts");
            Check(expected);
            if (inventory != null && expected == version)
            {
                if (managedCount != managed || unmanagedCount != unmanaged)
                    throw new InvalidOperationException("Unversioned system inventory change");
                return;
            }
            var snapshot = world.Snapshot();
            Check(expected);
            if (snapshot == null || snapshot.Length != managed + unmanaged)
                throw new InvalidOperationException("Incomplete replica system inventory");
            var next = new Dictionary<ulong, Entry>(snapshot.Length);
            int count = 0;
            foreach (var system in snapshot)
            {
                if (system.World != sequence || system.Handle == 0 || next.ContainsKey(system.Handle))
                    throw new InvalidOperationException("Invalid or aliased system handle");
                if (system.Managed) ++count;
                Entry entry;
                if (inventory != null && inventory.TryGetValue(system.Handle, out entry))
                {
                    if (!entry.Identity.Same(system)) throw new InvalidOperationException("Reused system identity");
                }
                else
                {
                    entry = new Entry { Identity = system, Allowed = InPolicy(system) };
                    if (!entry.Allowed) entry.Original = Read(system, expected);
                }
                next.Add(system.Handle, entry);
            }
            if (count != managed) throw new InvalidOperationException("Replica system kinds do not match");
            Check(expected);
            inventory = next;
            version = expected;
            managedCount = managed;
            unmanagedCount = unmanaged;
        }

        void Apply(bool restore)
        {
            if (!OnOwnerThread) throw new InvalidOperationException("Replica guard requires the world thread");
            busy = true;
            int expected = 0;
            try
            {
                if (!world.AtBoundary || !HooksReady) throw new InvalidOperationException("Replica hooks not fenced");
                if (restore && (inventory == null || !world.IsCreated))
                {
                    Close();
                    return;
                }
                if (!world.IsCreated) throw new InvalidOperationException("Missing replica world");
                if (inventory == null) sequence = world.SequenceNumber;
                expected = world.Version;
                Check(expected);
                world.CompleteAllTrackedJobs();
                Refresh(expected);
                int blocked=0;
                var loading=world as IReplicaLoaderWindow;
                // A system may be re-enabled without an inventory version change.
                foreach (var pair in inventory)
                {
                    var item = pair.Value;
                    if (item.Allowed) continue;
                    // PrepareSystems and WorldLoadingFinished may be on
                    // separate frames. Never re-enable anything. Preserve
                    // the pinned loader and the exact teardown system.
                    // Neither receives ordinary gameplay dispatch.
                    if(!restore && item.Original && item.Identity.Managed &&
                        item.Identity.Assembly=="DNO.Main" && loading!=null &&
                        ((item.Identity.FullName=="Systems.GameWorldLoaderSystem" ||
                            item.Identity.FullName=="Systems.SceneLoadingSystem") && loading.AwaitingLoader(item.Identity) ||
                        item.Identity.FullName=="Systems.GameWorldUnloaderSystem" && loading.RetainUnloader(item.Identity)))
                        continue;
                    ++blocked;
                    bool target = restore && item.Original;
                    if (Read(item.Identity, expected) == target) continue;
                    changed.Add(item); // setter may throw after performing its write
                    Write(item.Identity, target, expected);
                }
                Check(expected);
                if (restore) Close();
                else {DisabledCount=blocked;Armed=true;}
            }
            catch (Exception failure)
            {
                Armed = false;
                Faulted = true;
                // Never roll back through a stale handle or outside the fence.
                // Failed cleanup leaves the hooks closed for a later Restore.
                List<Exception> errors = null;
                for (int i = changed.Count - 1; i >= 0; --i)
                {
                    var item = changed[i];
                    bool previous = !(restore && item.Original);
                    try
                    {
                        if (Read(item.Identity, expected) != previous) Write(item.Identity, previous, expected);
                    }
                    catch (Exception ex)
                    {
                        if (errors == null) errors = new List<Exception> { failure };
                        errors.Add(ex);
                    }
                }
                if (errors != null) throw new AggregateException("Replica rollback incomplete", errors);
                throw;
            }
            finally { changed.Clear(); busy = false; }
        }

        void Close()
        {
            inventory = null;
            Armed = false;
            DisabledCount = 0;
            closed = true;
        }
    }

    // The adapter must register both dispatch filters, the loader callbacks,
    // direct UI mutation filters and the unload observer BEFORE beginning a
    // load. The two steps advance only the original load/unload lifecycle at
    // a fenced root boundary, independently of normal Enabled and Update
    // dispatch. Never call World.Update or grant a general scheduler bypass.
    public interface IReplicaLifecycleWorld : IReplicaWorld
    {
        bool LifecycleHooksReady { get; }
        void RunLoaderStep(ReplicaLifecycle callbacks);
        void ApplyBaseline();
        bool BoundToHost { get; }
        void RunUnloaderStep();
        // Positive confirmation for this load, after gameplay is gone and
        // pending work cannot run. A disconnect or unload request is not proof.
        bool Unloaded(ulong sequence);
    }

    // One instance per load. Keep AllowUpdate installed until UnloadStep
    // returns true, including after failure, cancellation or a lost connection.
    public sealed class ReplicaLifecycle
    {
        readonly IReplicaLifecycleWorld world;
        readonly ReplicaGuard guard;
        readonly int thread;
        ulong sequence;
        bool begun, loading, busy, callback, pickables, mapping, bound, closed;
        bool awaitingParty, startPermitted;
        Action deferredStart;
        Action<IntPtr> takeMapping;
        int stopping;

        public ReplicaLifecycle(IReplicaLifecycleWorld world)
        {
            guard = new ReplicaGuard(world);
            this.world = world;
            thread = Thread.CurrentThread.ManagedThreadId;
        }

        bool Owner { get { return Thread.CurrentThread.ManagedThreadId == thread && world.IsMainThread; } }
        bool Hooks { get { return world.IsReplica && world.LifecycleHooksReady &&
            world.ManagedHookReady && world.UnmanagedHookReady && world.InputFiltered; } }
        bool Live { get { return Owner && Hooks && world.IsCreated && world.SequenceNumber == sequence; } }
        bool Stopping { get { return Interlocked.CompareExchange(ref stopping, 0, 0) != 0; } }
        bool Loaded { get { return guard.Armed && mapping && deferredStart != null; } }

        internal bool IsolatedAtBoundary
        {
            get { return begun && !closed && !Stopping && !busy && Live && world.AtBoundary && !Stopping; }
        }

        internal ulong Sequence { get { return sequence; } }
        internal bool NeedsLoader { get { return !bound && !Loaded; } }
        internal bool NeedsBinding { get { return !bound && Loaded; } }
        bool bindingBaseline;
        // Only the synchronous binder owns writes here. Keep the ordinary
        // boundary closed to recursive steps and unrelated input callbacks.
        internal bool ApplyingBaseline
        {
            get {return bindingBaseline && busy && begun && !closed && !Stopping &&
                NeedsBinding && Live && world.AtBoundary && !Stopping;}
        }
        internal bool NeedsStart { get { return bound && startPermitted && deferredStart!=null; } }

        internal void BeginPartyLoad()
        {
            awaitingParty = true;
            BeginLoad();
            Require(sequence != 0);
        }

        // All participants have acknowledged the same frozen pair. Leave the
        // actual callback on the next simulation boundary, outside UDP Poll.
        internal void PermitPartyStart()
        {
            Require(awaitingParty && !startPermitted && IsolatedAtBoundary && FrozenAndBound &&
                deferredStart!=null);
            startPermitted = true;
        }

        internal bool PartyStarted
        {
            get { return startPermitted && deferredStart==null && FrozenAndBound; }
        }

        internal void ReleaseParty()
        {
            Require(awaitingParty && IsolatedAtBoundary && PartyStarted);
            awaitingParty = false;
        }

        public bool FrozenAndBound
        {
            get
            {
                try { return !Stopping && !busy && bound && Live && guard.InventoryCurrent &&
                    world.BoundToHost && !Stopping; }
                catch { BeginUnload(); return false; }
            }
        }

        public bool AllowUpdate(ReplicaSystem system)
        {
            try
            {
                return !Stopping && !awaitingParty && !busy && bound && guard.AllowUpdate(system) &&
                    world.LifecycleHooksReady && world.BoundToHost && !Stopping;
            }
            catch { BeginUnload(); return false; }
        }

        void Require(bool condition)
        {
            if (condition) return;
            BeginUnload();
            throw new InvalidOperationException("Invalid replica lifecycle transition");
        }

        void Check()
        {
            Require(!Stopping && begun && Live && world.AtBoundary && (!bound || world.BoundToHost));
        }

        public void BeginLoad()
        {
            Require(!Stopping && !busy && !begun && Owner && world.AtBoundary && Hooks && world.IsCreated);
            sequence = world.SequenceNumber;
            begun = true;
            Check();
        }

        // A loader step can issue several synchronous callbacks. A callback
        // never grants permission to run a simulation or dispatch another step.
        public void LoadStep()
        {
            Require(!busy && !bound);
            busy = true;
            try
            {
                Check();
                if (Loaded) return;
                loading = true;
                world.RunLoaderStep(this);
                loading = false;
                Check();
                if (guard.Armed) guard.Enforce();
            }
            catch { BeginUnload(); throw; }
            finally { busy = loading = false; }
        }

        void Callback(ulong source, Action action)
        {
            Require(loading && !callback && source == sequence && action != null);
            callback = true;
            try { Check(); action(); Check(); }
            catch { BeginUnload(); throw; }
            finally { callback = false; }
        }

        // Copy the native mapping while its borrowed storage is valid. Neither
        // the command buffer nor the navigation map may escape its callback.
        public void BeforeLoadPickableResources(ulong source, Action restore)
        {
            Require(!pickables);
            Callback(source, restore);
            pickables = true;
        }

        internal void BindMapping(Action<IntPtr> read)
        {
            Require(IsolatedAtBoundary && awaitingParty && !pickables && !mapping && takeMapping==null && read!=null);
            takeMapping=read;
        }

        public void AfterLoadNavigations(ulong source, Action capture)
        {
            AfterLoadNavigations(source,IntPtr.Zero,capture);
        }

        internal void AfterLoadNavigations(ulong source,IntPtr boxedMapping,Action capture)
        {
            Require(pickables && !mapping && capture!=null && (takeMapping==null)==(boxedMapping==IntPtr.Zero));
            Callback(source,()=>{
                if(takeMapping!=null)
                {
                    var read=takeMapping;
                    takeMapping=null;
                    read(boxedMapping);
                    Check();
                }
                capture();
            });
            mapping = true;
        }

        public void AfterPrepareSystems(ulong source)
        {
            Callback(source, guard.Arm);
        }

        // The adapter takes ownership of the original start action exactly
        // once. Do not invoke it from the loader's stack.
        public void AfterWorldLoadingFinished(ulong source, Action start)
        {
            Require(start != null && deferredStart == null);
            Callback(source, () => deferredStart = start);
        }

        // Both entries run before root-group dispatch, even while AllowUpdate
        // denies the root. Never drive these from the menu timer.
        public void BeforeInitialization() { Boundary(false); }
        public void BeforeSimulation() { Boundary(true); }

        void Boundary(bool simulation)
        {
            Require(!busy);
            busy = true;
            try
            {
                Check();
                if (!guard.Armed) return;
                guard.Enforce();
                Check();
                if (!bound && simulation && Loaded)
                {
                    bindingBaseline=true;
                    try {world.ApplyBaseline();}
                    finally {bindingBaseline=false;}
                    Check();
                    Require(world.BoundToHost);
                    guard.Enforce();
                    Check();
                    bound = true;
                }
                if (simulation && bound && deferredStart!=null && (!awaitingParty || startPermitted))
                {
                    var start = deferredStart;
                    deferredStart = null;
                    start();
                    Check();
                    guard.Enforce();
                }
                Check();
            }
            catch { BeginUnload(); throw; }
            finally { busy = false; }
        }

        // Can be signalled off-thread. No Unity access, restoration or hook
        // removal until the owner observes the completed unload at a boundary.
        public void BeginUnload() { Interlocked.Exchange(ref stopping, 1); }

        public bool UnloadStep()
        {
            if (closed) return true;
            Require(Stopping && !busy && Owner);
            busy = true;
            try
            {
                bound = false;
                takeMapping=null;
                deferredStart = null;
                if (begun)
                {
                    Require(world.AtBoundary && Hooks);
                    if (!world.Unloaded(sequence))
                    {
                        Require(Live);
                        world.RunUnloaderStep();
                        Require(Owner && world.AtBoundary && Hooks);
                        if (!world.Unloaded(sequence)) return false;
                    }
                    Require(!world.IsCreated || world.SequenceNumber == sequence);
                    guard.Restore();
                    Require(Owner && world.AtBoundary && Hooks && world.Unloaded(sequence));
                }
                closed = true;
                return true;
            }
            finally { busy = false; }
        }
    }
}
