using System;
using System.Threading;
using DnoCoop.Core;
using Root = DnoCoop.Il2Cpp.RootDispatch.Root;

namespace DnoCoop.Il2Cpp
{
    // Implemented by the native adapter. The two update interceptors must
    // call gate.AllowUpdate for *every* managed and unmanaged dispatch,
    // including dispatches nested in a group. Keep input, load, update and
    // unload interception installed until Poll returns false.
    internal interface IReplicaFrameWorld : IReplicaLifecycleWorld
    {
        IWorldHooks SessionHooks { get; }
        bool InstalledFor(ReplicaFrameGate gate);
        // Independent proof of a fenced initialization callback after a
        // failed dispatch. Return false if no such fallback is installed.
        bool RecoveryInitialization { get; }
        // An independent engine queue fence. GetCurrentPlayerLoop alone is
        // insufficient. Return false when a pending write cannot be ruled out.
        bool NoPendingPlayerLoopWrites { get; }
        // Optional. Resolve the currently registered presentation root and
        // full SystemHandle, never a name-only guess or a simulation root.
        bool TryPresentationRoot(out ReplicaSystem root);
        void RefreshPresentation();
    }

    // A committed guest owns no simulation. Only the explicit lifecycle
    // methods may advance a loader or an unloader, at a real frame boundary.
    internal sealed class ReplicaFrameGate
    {
        const string PresentationGroup = "Unity.Entities.PresentationSystemGroup";
        static long nextBoundary;
        readonly int thread = Thread.CurrentThread.ManagedThreadId;
        readonly NativeWorldBinding world;
        readonly ulong generation;
        readonly IReplicaFrameWorld adapter;
        readonly ReplicaLifecycle replica;
        readonly Action<string> log;
        NativeWorldBinding schedule;
        RootDispatch dispatch;
        IWorldHooks hooks;
        CoopSession session;
        RootBoundary boundary;
        Root expected;
        ReplicaSystem presentation;
        ulong tick, simulated, boundaryId;
        bool clockBound, starting, entered, pending, showing, failed;
        bool stopping, shutdown, released, confirmed, detached, attachAttempted, cancellingRegistration;

        internal ReplicaFrameGate(NativeWorldBinding binding, IReplicaFrameWorld adapter, Action<string> log)
        {
            if (binding == null || !binding.Matches() || binding.Generation == 0 || adapter == null)
                throw new InvalidOperationException("Incomplete replica schedule");
            world = binding;
            generation = binding.Generation;
            this.adapter = adapter;
            this.log = log;
            replica = new ReplicaLifecycle(adapter);
        }

        internal ReplicaLifecycle Replica { get { return replica; } }
        internal NativeWorldBinding WorldBinding { get { return world; } }
        internal RootBoundary CurrentBoundary { get { return Owner && entered ? boundary : RootBoundary.None; } }
        internal ulong BoundaryId { get { return CurrentBoundary == RootBoundary.None ? 0 : boundaryId; } }
        internal ulong CompletedTick { get { return tick; } }
        internal ulong SimulatedSteps { get { return simulated; } }
        internal bool Faulted { get { return failed || (dispatch != null && dispatch.Faulted); } }
        internal bool AwaitingConfirmation { get { return released && !confirmed; } }
        internal bool NeedsRecoveryBoundary { get { return stopping && !released && dispatch!=null && dispatch.Faulted; } }
        bool Owner { get { return Thread.CurrentThread.ManagedThreadId == thread; } }

        static void Require(bool value)
        {
            if (!value) throw new InvalidOperationException("Replica dispatch isolation unavailable");
        }

        void OpenBoundary(RootBoundary phase)
        {
            Require(Owner && entered && boundary == RootBoundary.None && phase != RootBoundary.None);
            long id = Interlocked.Increment(ref nextBoundary);
            Require(id > 0);
            boundaryId = (ulong)id;
            boundary = phase;
        }

        bool Filters()
        {
            return Owner && adapter.IsMainThread && adapter.IsReplica && adapter.InputFiltered &&
                adapter.ManagedHookReady && adapter.UnmanagedHookReady && adapter.LifecycleHooksReady &&
                adapter.SequenceNumber == generation && adapter.InstalledFor(this) &&
                (hooks == null || adapter.SessionHooks == hooks);
        }

        bool Bound()
        {
            return world.Matches() && adapter.IsCreated && world.Generation == generation &&
                schedule.Matches() && schedule.Root.Value == world.Root.Value &&
                schedule.RawSequence == world.RawSequence &&
                hooks.WorldBinding == world && hooks.WorldSequence == generation && hooks.Replica == replica &&
                hooks.DecoderVerified && hooks.SimulatedSteps == 0 && simulated == 0 &&
                (replica.Sequence == 0 || (replica.Sequence == generation && hooks.OwnsWorld));
        }

        internal bool Armed
        {
            get
            {
                return Owner && !stopping && !failed && dispatch != null &&
                    dispatch.Ready && Filters() && Bound();
            }
        }

        internal bool SchedulingFrozen
        {
            get
            {
                return Armed && clockBound && !showing && replica.Sequence == generation &&
                    replica.IsolatedAtBoundary && replica.FrozenAndBound;
            }
        }

        // Construct the gate first, install each filter for that instance,
        // then arm explicitly. The menu and room by themselves do none of this.
        internal void Arm()
        {
            Require(Owner && !starting && !stopping && dispatch == null && schedule == null);
            starting = true;
            try
            {
                Require(Filters() && world.Matches() && adapter.IsCreated && replica.Sequence == 0);
                hooks = adapter.SessionHooks;
                Require(hooks != null);
                // NativeWorldDriver releases the session binding after its
                // restore. The scheduler still needs a strong reference for
                // PlayerLoop readback. Never use this second pin's generation
                // for input, inventory, callbacks or network identities.
                schedule = new NativeWorldBinding(world.Root.Value);
                Require(Bound() && Filters());
                dispatch = RootDispatch.Control(schedule, Before, After, log);
                Require(dispatch != null);
            }
            finally
            {
                starting = false;
                if (dispatch == null && schedule != null) { schedule.Dispose(); schedule = null; }
            }
        }

        internal CoopSession Attach(Room room, string dataRoot, SessionManifest identity, int saveVersion, int fogCells)
        {
            Require(Owner && !entered && !pending && !starting && session == null && Armed &&
                room != null && room.Started && !room.IsHost &&
                identity != null && saveVersion > 0 && fogCells > 0 && fogCells <= 4194304);
            attachAttempted=true;
            starting = true;
            try
            {
                session = new CoopSession(room, hooks, dataRoot, identity, saveVersion, fogCells);
                Require(Armed && replica.Sequence == 0);
                return session;
            }
            catch { Fail("attach"); throw; }
            finally { starting = false; }
        }

        // Call once from IWorldHooks.PrepareReplica, after the verified
        // baseline and before NativeLoad.Begin. Zero is a valid frozen tick.
        internal void PrepareReplicaTick(ulong value)
        {
            Require(Armed && entered && boundary == RootBoundary.Simulation && session != null &&
                replica.IsolatedAtBoundary && replica.Sequence == generation &&
                !clockBound && !session.Running && value != ulong.MaxValue);
            tick = value;
            clockBound = true;
        }

        // Only PauseFrame's verified presentation receipt can move the
        // inherited clock. No Unity update is dispatched by this method.
        internal void SetPresentationTick(ulong value)
        {
            Require(entered && boundary == RootBoundary.Simulation && SchedulingFrozen &&
                session.Running && session.AligningPause && value >= tick && value != ulong.MaxValue);
            tick = value;
        }

        void Fail(string phase)
        {
            if (failed) return;
            failed = true;
            stopping = true;
            showing = false;
            replica.BeginUnload();
            try { if (log != null) log("ECS replica dispatch stopped stage=" + phase); } catch { }
        }

        bool DisplayReady()
        {
            return Armed && session != null && session.Running && !session.AligningPause &&
                clockBound && replica.Sequence == generation && replica.FrozenAndBound &&
                presentation.World == generation && presentation.Managed && presentation.Handle != 0 &&
                presentation.Assembly == "Unity.Entities" && presentation.FullName == PresentationGroup &&
                replica.AllowUpdate(presentation);
        }

        // No blanket grant to a group. Even if Unity nests a whitelisted
        // root inside Presentation, Simulation and Initialization stay shut.
        internal bool Presenting
        {
            get { return Owner && showing && !stopping && pending && expected==Root.Presentation; }
        }

        internal void InvalidUpdate()
        {
            if(Presenting)Fail("display-identity");
        }

        internal bool AllowUpdate(ReplicaSystem system)
        {
            if (!Presenting) return false;
            try
            {
                if (!DisplayReady()) { Fail("display-fence"); return false; }
                if (system.World != generation || !replica.AllowUpdate(system)) return false;
                if (system.Same(presentation)) return true;
                if (system.Assembly == "Unity.Entities.Graphics" && system.Managed) return true;
                return system.Assembly == "DNO.Main" && system.Managed &&
                    (system.FullName.StartsWith("Systems.DrawSystems.", StringComparison.Ordinal) ||
                    system.FullName == "Systems.MinimapSystem" ||
                    system.FullName == "Systems.CameraControllerSystem");
            }
            catch { Fail("display-filter"); return false; }
        }

        bool Before(Root root)
        {
            if (!Owner || entered || pending || starting) { Fail("nested"); return false; }
            entered = pending = true;
            expected = root;
            showing = false;
            try
            {
                if (stopping)
                {
                    if (root == Root.Initialization && !released)
                    {
                        Require(Filters() && schedule.Matches());
                        OpenBoundary(RootBoundary.Initialization);
                        Unload();
                    }
                    return false;
                }
                Require(Armed);
                if (session == null) return false;
                if (root == Root.Presentation)
                {
                    if (!session.Running || session.AligningPause) return false;
                    if (!adapter.TryPresentationRoot(out presentation)) return false;
                    Require(DisplayReady());
                    showing = true;
                    return true;
                }
                OpenBoundary(root == Root.Initialization ? RootBoundary.Initialization : RootBoundary.Simulation);
                Require(adapter.AtBoundary && hooks.CurrentBoundary == boundary);
                if (root == Root.Initialization) session.BeforeInitialization();
                else if (root == Root.Simulation)
                {
                    session.Boundary();
                    if(session.Running && !session.AligningPause)
                    {
                        Require(Armed && replica.FrozenAndBound && adapter.AtBoundary);
                        adapter.RefreshPresentation();
                    }
                }
                else throw new InvalidOperationException("Unexpected guest root");
                Require(Armed && adapter.AtBoundary && (replica.Sequence == 0 ||
                    (replica.Sequence == generation && replica.IsolatedAtBoundary && clockBound)));
                // Do not enter either original root, even in play or pause.
                return false;
            }
            catch { boundary = RootBoundary.None; Fail("before-" + root); return false; }
            finally { entered = false; boundary = RootBoundary.None; }
        }

        void After(Root root, bool ran)
        {
            if (ran && root == Root.Simulation) simulated++;
            try
            {
                Require(Owner && pending && expected == root && !entered && ran == showing &&
                    (!ran || (root == Root.Presentation && DisplayReady())));
                if (!stopping) Require(Armed);
            }
            catch { Fail("after-" + root); }
            finally { showing = pending = false; }
        }

        // Called only at initialization. Dispose sends BeginUnload, then
        // ReleaseAfterUnload drives the existing unloader and Restore. Keep
        // the gate closed while the original loader holds any wrapper.
        bool DestroyedAndUnloaded()
        {
            return !adapter.IsCreated && adapter.Unloaded(generation) && dispatch.OriginDestroyed();
        }

        bool MayUnload() { return schedule.Matches() || DestroyedAndUnloaded(); }

        bool ReadyToRetire()
        {
            return confirmed && released && shutdown && Filters() && DestroyedAndUnloaded() &&
                adapter.NoPendingPlayerLoopWrites;
        }

        void Unload()
        {
            Require(stopping && entered && boundary == RootBoundary.Initialization &&
                Filters() && adapter.AtBoundary && MayUnload());
            if (!shutdown)
            {
                if (session != null) session.Dispose();
                shutdown = true;
            }
            if (session != null && !session.ReleaseAfterUnload(hooks.Menu)) return;
            released = Filters() && MayUnload() && adapter.Unloaded(generation);
        }

        // Recovery for a failed root callback. The adapter must independently
        // attest a real fenced initialization boundary. Never call from Poll.
        internal void UnloadAtInitialization()
        {
            Require(Owner && stopping && !entered && !pending && !starting && !released &&
                dispatch != null && dispatch.Faulted && Filters() && adapter.RecoveryInitialization &&
                MayUnload());
            entered = true;
            try { OpenBoundary(RootBoundary.Initialization); Unload(); }
            finally { entered = false; boundary = RootBoundary.None; }
        }

        // An explicit second decision is required even after a positive
        // unload. Only this permits reinstallation of the original ECS loop.
        internal void ConfirmUnload()
        {
            Require(Owner && !entered && !pending && !starting && stopping && released &&
                !confirmed && Filters() && adapter.Unloaded(generation) && MayUnload());
            confirmed = true;
        }

        internal bool Poll(long now, bool cancel, bool registrationOnly=false)
        {
            Require(Owner && !entered && !starting && dispatch != null);
            if (detached) return false;
            if (pending)
            {
                // A failing native delegate skips After. A faulted control
                // dispatcher is closed, so discard its unfinished pair only.
                Require(dispatch.Faulted);
                showing = pending = false;
                Fail("missing-after");
            }
            if (cancel) stopping = true;
            // Cancelling a registration that has never owned a session
            // cannot require a scene-unload callback. Never use this path
            // after an attach attempt, even if the constructor threw.
            if(!cancellingRegistration && cancel && registrationOnly && !attachAttempted && session==null &&
                replica.Sequence==0 && !shutdown && !Faulted && Filters() && Bound())
                cancellingRegistration=true;
            if(cancellingRegistration)
            {
                if(!schedule.Matches() || dispatch.Poll(now,true))return true;
                schedule.Dispose();
                detached=true;
                return false;
            }
            if (confirmed)
            {
                if (!Filters() || !adapter.Unloaded(generation)) return true;
                if (schedule.Matches())
                {
                    if (dispatch.Poll(now,true)) return true;
                }
                else if (!dispatch.RetireDestroyed(ReadyToRetire)) return true;
                detached = true;
                schedule.Dispose();
                return false;
            }
            dispatch.Poll(now,false);
            try
            {
                if (dispatch.Faulted || (!stopping && (!Filters() || !Bound()))) Fail("poll");
            }
            catch { Fail("poll"); }
            return true;
        }
    }
}
