using System;
using System.Threading;
using DnoCoop.Core;
using Root = DnoCoop.Il2Cpp.RootDispatch.Root;

namespace DnoCoop.Il2Cpp
{
    // Owns the host's root schedule, never the World or the input interceptor.
    // Only an armed co-op adapter may attach a committed session. A menu
    // observation never constructs this gate or submits StartNewGame.
    internal sealed class HostFrameGate
    {
        readonly NativeWorldBinding binding, schedule;
        readonly LobbySelection selected;
        readonly int saveVersion, fogCells;
        readonly Func<bool> inputsBlocked, inputIntercepted;
        readonly Func<IntPtr> submittedSettings;
        readonly Action<string,Exception> progress;
        readonly Action<string> waiting;
        readonly Func<bool,bool> scenes;
        string lastWait;
        int transitions;
        readonly int owner = Thread.CurrentThread.ManagedThreadId;
        readonly RootDispatch dispatch;
        CoopSession session;
        RootBoundary boundary;
        ulong gameToken;
        internal ulong GameToken {get{return confirmed?gameToken:0;}}
        bool entered, submitted, held, confirmed, running, stepped, advancing, failed, cancelling, detached, retiring;
        int revision;
        ulong steps;

        internal HostFrameGate(NativeWorldBinding binding, LobbySelection selected,
            int saveVersion, int fogCells, Func<bool> inputsBlocked, Action<string> log, Func<bool> inputIntercepted=null,
            Func<IntPtr> submittedSettings=null,Action<string,Exception> progress=null,Func<bool,bool> scenes=null)
        {
            if (binding == null || !binding.Matches() || selected == null || inputsBlocked == null ||
                binding.Generation == 0 || saveVersion <= 0 || fogCells <= 0 || fogCells > 4194304)
                throw new InvalidOperationException("Incomplete host schedule");
            selected.Validate();
            if (selected.Kind != LobbyEntryKind.Map || selected.Rejoin || selected.Options.Sandbox != null ||
                selected.Options.EndlessHealth == EndlessHealthRule.NotApplicable)
                throw new InvalidOperationException("Expected a fresh endless selection");
            this.binding = binding;
            this.selected = selected.Freeze();
            this.saveVersion = saveVersion;
            this.fogCells = fogCells;
            this.inputsBlocked = inputsBlocked;
            this.inputIntercepted = inputIntercepted;
            this.submittedSettings = submittedSettings;
            this.progress=progress;
            this.scenes=scenes;
            waiting=WaitChanged;
            // Session shutdown can dispose its own binding before Unity has
            // published the restored player loop. Keep a separate pin through
            // the last readback, without changing the session's generation.
            schedule = new NativeWorldBinding(binding.Root.Value);
            try
            {
                Require(binding.Matches() && schedule.Matches() && binding.RawSequence == schedule.RawSequence &&
                    binding.Root.Value == schedule.Root.Value);
                dispatch = RootDispatch.Control(schedule,Before,After,log);
                if (dispatch == null) throw new InvalidOperationException("No exclusive host dispatch");
            }
            catch { schedule.Dispose(); throw; }
        }

        internal bool Armed
        {
            get
            {
                return Thread.CurrentThread.ManagedThreadId == owner && !failed && !cancelling && !retiring &&
                    dispatch != null && dispatch.Ready && !dispatch.Faulted && binding.Matches() &&
                    schedule.Matches() && binding.Root.Value == schedule.Root.Value &&
                    (inputIntercepted==null || inputIntercepted());
            }
        }
        internal RootBoundary CurrentBoundary { get { return boundary; } }
        internal bool Faulted { get { return failed || dispatch.Faulted; } }
        internal int? FrozenRevision { get { return confirmed && held ? (int?)revision : null; } }
        internal ulong CompletedTick { get { return steps; } }
        internal ulong SimulatedSteps { get { return steps; } }
        internal bool SchedulingFrozen
        {
            get
            {
                if (advancing || !Armed) return false;
                if (held) return inputsBlocked();
                // In play only simulation is held. Initialization and display
                // must keep processing UI and pause receipts at tick zero too.
                return running && session.Running && session.TimeState.Paused;
            }
        }

        void Require(bool condition)
        {
            if (condition) return;
            failed = true;
            throw new InvalidOperationException("Lost host frame ownership");
        }

        internal void Attach(CoopSession value)
        {
            Require(Armed && !entered && value != null && session == null && inputsBlocked() &&
                value.OwnsHostLaunch(binding,selected,saveVersion,fogCells));
            session = value;
        }

        void WaitChanged(string reason)
        {
            if(lastWait==reason || progress==null || transitions>=12)return;
            lastWait=reason;
            ++transitions;
            try {progress("host-wait-"+reason,null);}catch { }
        }

        IntPtr Settings()
        {
            if(submittedSettings==null)return IntPtr.Zero;
            var value=submittedSettings();
            Require(value!=IntPtr.Zero);
            return value;
        }

        // The first eligible root after submission may be presentation. Hold
        // it too, then independently recheck at the simulation boundary.
        // Tick zero denotes the start of the authoritative co-op timeline.
        void Probe()
        {
            held = true;
            ulong tick;
            int current;
            bool ready = HostReadiness.TryConfirmFrozen(binding,selected,saveVersion,fogCells,
                () => SchedulingFrozen, () => SchedulingFrozen ? (ulong?)steps : null,
                out tick,out current,Settings(),waiting,scenes);
            Require(SchedulingFrozen);
            if (!ready)
            {
                held = false;
                return;
            }
            Require(tick == steps && steps == 0 && ObserveGame()!=0 && SchedulingFrozen);
            revision = current;
        }

        internal bool TryFenceGeneratedHost()
        {
            Require(entered && boundary == RootBoundary.Simulation && submitted && !confirmed &&
                !advancing && !running && Armed && inputsBlocked());
            if (!held) return false;
            ulong tick;
            int current;
            Require(HostReadiness.TryConfirmFrozen(binding,selected,saveVersion,fogCells,
                () => SchedulingFrozen, () => SchedulingFrozen ? (ulong?)steps : null,
                out tick,out current,Settings(),waiting,scenes) && SchedulingFrozen && tick == steps && current == revision);
            Require(ObserveGame()!=0 && SchedulingFrozen);
            confirmed = true;
            return true;
        }

        // Only the original, synchronously invoked simulation may surface
        // a host UI event here. It cannot execute until the next boundary.
        internal bool InOriginalStep
        {
            get { return entered && advancing && stepped && confirmed && boundary==RootBoundary.Simulation &&
                session!=null && session.Running && !session.AligningPause && Armed; }
        }

        internal bool TryAdvanceHostStep()
        {
            Require(entered && boundary == RootBoundary.Simulation && confirmed && !advancing &&
                !stepped && Armed && (running || SchedulingFrozen) && steps < ulong.MaxValue &&
                session.Running && !session.TimeState.Paused && !session.AligningPause);
            stepped = advancing = true;
            try
            {
                dispatch.RunSimulationOnce();
                Require(Armed);
                ++steps;
                running = true;
                held = false;
                return true;
            }
            catch { failed = true; throw; }
            finally { advancing = false; }
        }

        // Generation can publish the running singleton inside the last
        // loading update. Remember it before presentation gets control,
        // even if the loader or menu still says the scene is pending.
        ulong ObserveGame()
        {
            ulong token=HostReadiness.RunningGame(binding);
            if(gameToken!=0 && token!=gameToken)
            {
                if(progress!=null)try {progress(token==0?"host-game-lost":"host-game-replaced",null);}catch { }
                Require(false);
            }
            gameToken=token;
            return token;
        }

        bool LiveDuringLoad(bool afterStep)
        {
            bool first=gameToken==0;
            bool live=ObserveGame()!=0;
            Require(Armed && inputsBlocked());
            if(live && first)
            {
                if(progress!=null)try
                {
                    progress(afterStep?"host-hold-after-loading-step":"host-hold-simulation",null);
                }
                catch { }
            }
            return live;
        }

        bool Before(Root root)
        {
            if(retiring)return false;
            Require(Armed && !entered);
            if (session == null) return true;
            entered = true;
            stepped = false;
            try
            {
                Require(running || inputsBlocked());
                if (submitted && !held && !running)
                {
                    Probe();
                    if(gameToken!=0 && !held && root!=Root.Simulation)LiveDuringLoad(false);
                }
                if (root == Root.Initialization)
                {
                    boundary = RootBoundary.Initialization;
                    session.BeforeInitialization();
                }
                else if (root == Root.Simulation)
                {
                    boundary = RootBoundary.Simulation;
                    session.Boundary();
                    // The connection may need multiple frames to collect all
                    // guest acknowledgements. Never probe a menu as a map.
                    if (!submitted && session.WorldSubmitted)
                    {
                        submitted = true;
                        // StartNewGame may have completed synchronously. Do
                        // not grant a first simulation before the first probe.
                        Probe();
                    }
                    if (held && confirmed && session.Running && !session.AligningPause && session.TimeState.Paused)
                    {
                        Require(SchedulingFrozen);
                        running = true;
                        held = false;
                    }
                }
                Require(Armed && (running || inputsBlocked()));
                // A running simulation was already invoked synchronously by
                // TryAdvanceHostStep or was intentionally skipped for pause.
                if(held)return false;
                if(root!=Root.Simulation)return true;
                if(!submitted || running)return false;
                // Allow the original loading work while there is no game.
                // Once the marker appears, initialization and presentation
                // may drain scene work but simulation stays at tick zero.
                return !LiveDuringLoad(false);
            }
            catch(Exception error)
            {
                failed=true;
                if(!confirmed && progress!=null)
                    try {progress(submitted?"host-freeze-failed":"host-submit-failed",error);}catch { }
                throw;
            }
            finally { boundary = RootBoundary.None; entered = false; }
        }

        void After(Root root, bool ran)
        {
            if(retiring) { Require(!ran);return; }
            if (session == null) return;
            if(root==Root.Simulation && ran && !running)
            {
                try
                {
                    Require(submitted && !confirmed && !held && !entered && !stepped && Armed && inputsBlocked());
                    LiveDuringLoad(true);
                }
                catch(Exception error)
                {
                    failed=true;
                    if(progress!=null)try {progress("host-loading-step-failed",error);}catch { }
                    throw;
                }
                return;
            }
            Require(Armed && !entered && (!held || !ran) &&
                (root != Root.Simulation || !running || ran == stepped));
        }

        // Leave all three roots closed while the game-specific unloader
        // retires the host. Do not restore a still-running single-player loop.
        internal void HoldForUnload()
        {
            Require(Thread.CurrentThread.ManagedThreadId==owner && !entered && !advancing);
            retiring=true;
        }

        // The caller retains the binding and keeps polling through delayed
        // PlayerLoop removal. Cancellation is explicit, even after a fault.
        internal bool Poll(long now, bool cancel)
        {
            if (Thread.CurrentThread.ManagedThreadId != owner || entered)
                throw new InvalidOperationException("Poll outside host callbacks on the owner thread");
            if (cancel) cancelling = true;
            if (dispatch.Poll(now,cancelling)) return true;
            if (!detached) { detached = true; schedule.Dispose(); }
            return false;
        }
    }
}
