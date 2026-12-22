using System;
using System.Threading;
using DnoCoop.Core;
using Root = DnoCoop.Il2Cpp.RootDispatch.Root;

namespace DnoCoop.Il2Cpp
{
    internal sealed class NativeWorldBinding
    {
        internal ulong Generation = 11;
        internal bool Valid = true;
        internal ulong RawSequence;
        internal NativeWorldBinding Root { get { return this; } }
        internal IntPtr Value = new IntPtr(33);
        internal static int SchedulePins;
        internal NativeWorldBinding() { RawSequence = 0; }
        internal NativeWorldBinding(IntPtr value) { Value = value; Generation++; SchedulePins++; }
        internal void Dispose() { Valid=false; SchedulePins--; }
        internal bool Matches() { return Valid; }
    }

    // Forward the gate's actual decisions, including synchronous simulation
    // inside Before. A failed callback never falls through to a native update.
    internal sealed class RootDispatch
    {
        internal enum Root { Initialization, Simulation, Presentation }
        internal static RootDispatch Active;
        Func<Root,bool> before;
        Action<Root,bool> after;
        bool inSimulation, invoked, closing;
        internal bool Installed = true, DelayRemoval;
        internal Exception Fault;
        internal bool Faulted { get { return Fault != null; } }
        internal bool Ready { get { return Installed && !closing && !Faulted; } }
        internal string Originals = "";
        internal Action<Root> OnRun;

        internal static RootDispatch Control(NativeWorldBinding binding, Func<Root,bool> before,
            Action<Root,bool> after, Action<string> log)
        {
            if (Active != null) return null;
            return Active = new RootDispatch { before = before, after = after };
        }
        internal bool Poll(long now, bool cancel)
        {
            if (Active != this) return false;
            if (!cancel) return true;
            closing = true;
            if (DelayRemoval) { DelayRemoval = false; return true; }
            Active = null;
            return false;
        }
        void Original(Root root)
        {
            Originals += "ISP"[(int)root];
            if (OnRun != null) OnRun(root);
        }
        internal void RunSimulationOnce()
        {
            if (!inSimulation || invoked || !Ready) throw new InvalidOperationException("Wrong simulation boundary");
            invoked = true;
            Original(Root.Simulation);
        }
        internal void Fire(Root root)
        {
            if (!Ready) return;
            try
            {
                invoked = false;
                inSimulation = root == Root.Simulation;
                bool allow = before(root);
                inSimulation = false;
                if (allow) Original(root);
                if (invoked && allow) throw new InvalidOperationException("Duplicate dispatch");
                after(root, invoked || allow);
            }
            catch (Exception ex) { Fault = ex; }
            finally { inSimulation = false; }
        }
        internal void Frame() { Fire(Root.Initialization); Fire(Root.Simulation); Fire(Root.Presentation); }
    }

    internal static class HostReadiness
    {
        internal static NativeWorldBinding Expected;
        internal static LobbySelection Selection;
        internal static int Probes, Revision;
        internal static bool Generated,Marker;
        internal static ulong MarkerToken;
        internal static ulong RunningGame(NativeWorldBinding world)
        {
            if(world!=Expected || !world.Matches())throw new Exception("unexpected pending simulation check");
            return Marker || Generated?MarkerToken:0;
        }
        internal static Action DuringProbe;
        internal static bool TryConfirmFrozen(NativeWorldBinding binding, LobbySelection selected,
            int saveVersion, int fogCells, Func<bool> frozen, Func<ulong?> completed,
            out ulong tick, out int version,IntPtr submitted,Action<string> wait,Func<bool,bool> scenes)
        {
            if (binding != Expected || !Selection.Same(selected) || saveVersion != 32 ||
                fogCells != 81 || !frozen() || completed() != 0UL)
                throw new InvalidOperationException("Invalid readiness input");
            Probes++;
            if (DuringProbe != null) DuringProbe();
            version = Revision;
            tick = completed().GetValueOrDefault();
            if(!Generated)wait("generation");
            return Generated;
        }
    }

    internal enum RootBoundary { None, Initialization, Simulation }
    internal sealed class CoopSession
    {
        internal HostFrameGate Gate;
        internal int Initializations, Boundaries;
        internal bool WorldSubmitted=true;
        internal bool Fenced, Advance, ReadyAtZero, AligningPause, Foreign, ForcePause;
        internal bool Running { get { return Fenced && (ReadyAtZero || Advance || Gate.CompletedTick > 0); } }
        internal SessionTimeState TimeState
        {
            get { return new SessionTimeState { Speed = (byte)(!Advance || ForcePause ? 0 : 1) }; }
        }
        internal bool OwnsHostLaunch(NativeWorldBinding world,LobbySelection selected,int version,int cells)
        {
            return !Foreign && world == HostReadiness.Expected && selected.Same(HostReadiness.Selection) &&
                version == 32 && cells == 81;
        }
        internal Action OnInit, OnBoundary;
        internal void BeforeInitialization()
        {
            if (Gate.CurrentBoundary != RootBoundary.Initialization) throw new InvalidOperationException();
            Initializations++;
            if (OnInit != null) OnInit();
        }
        internal void Boundary()
        {
            if (Gate.CurrentBoundary != RootBoundary.Simulation) throw new InvalidOperationException();
            Boundaries++;
            if (WorldSubmitted && Boundaries > 1 && !Fenced) Fenced = Gate.TryFenceGeneratedHost();
            if (OnBoundary != null) OnBoundary();
            if (Advance && !Gate.TryAdvanceHostStep()) throw new InvalidOperationException("Step refused");
        }
    }

    internal static class TestHostFrameGate
    {
        static int checks,waitMessages,holds,lateHolds,loadErrors;
        static NativeWorldBinding world;
        static LobbySelection selected;
        static bool blocked;
        static HostFrameGate gate;
        static CoopSession session;
        static RootDispatch loop;

        static void Check(bool ok, string name)
        {
            if (!ok) throw new Exception(name, loop == null ? null : loop.Fault);
            checks++;
        }
        static void Reject(Action action, string why)
        {
            try { action(); }
            catch (InvalidOperationException) { Check(true,why); return; }
            throw new Exception("Allowed " + why);
        }
        static HostFrameGate Create()
        {
            return new HostFrameGate(world, selected, 32, 81, () => blocked, null,null,null,
                (phase,error)=>{if(phase=="host-wait-generation")++waitMessages;
                    if(phase=="host-hold-after-loading-step")++lateHolds;
                    if(phase=="host-loading-step-failed" && error!=null)++loadErrors;
                    if(phase=="host-hold-simulation")++holds;});
        }
        static void Start(bool attach = true)
        {
            if (NativeWorldBinding.SchedulePins != 0) throw new Exception("Schedule pin leaked");
            world = HostReadiness.Expected = new NativeWorldBinding();
            selected = new LobbySelection { Kind = LobbyEntryKind.Map, Epoch = 3, Revision = 1, Map = -43,
                MapContentHash = new string('A',64), Difficulty = 1,
                Options = new GameStartOptions { EndlessHealth = EndlessHealthRule.Fixed, Perks = new[] { 1, 6 }, Seed = 37 } };
            HostReadiness.Selection = selected.Freeze();
            HostReadiness.DuringProbe = null;
            HostReadiness.Generated = HostReadiness.Marker = false;
            HostReadiness.MarkerToken=11;
            holds=lateHolds=loadErrors=0;
            HostReadiness.Probes = waitMessages = 0;
            HostReadiness.Revision = 19;
            blocked = true;
            gate = Create();
            loop = RootDispatch.Active;
            session = new CoopSession { Gate = gate };
            if (attach) gate.Attach(session);
        }
        static void Stop()
        {
            Check(!gate.Poll(200,true) && !gate.Armed && !gate.SchedulingFrozen &&
                !gate.Poll(201,false) && RootDispatch.Active == null, "explicit cleanup");
        }
        static void Frozen()
        {
            Start();
            loop.OnRun = root => { if (root==Root.Simulation) HostReadiness.Generated=true; };
            loop.Frame();
            loop.OnRun = null;
            loop.Frame();
            Check(gate.SchedulingFrozen && session.Fenced && loop.Originals == "IS", "freeze before presentation");
        }
        static void Closed(string why, string expected = "IS", ulong steps = 0)
        {
            Check(!gate.Armed && !gate.SchedulingFrozen && gate.CurrentBoundary == RootBoundary.None, why);
            blocked = world.Valid = true;
            loop.Frame();
            Check(gate.Poll(100,false) && !gate.Armed && loop.Originals == expected &&
                gate.CompletedTick == steps && gate.SimulatedSteps == steps, why + " stays closed");
            Stop();
        }
        static void Loading()
        {
            Start();
            loop.OnRun=root=>{if(root==Root.Simulation)HostReadiness.Marker=true;};
            loop.Frame();
            loop.Frame();
            Check(!gate.Faulted && lateHolds==1 && holds==0 && loop.Originals=="ISPIP" &&
                !session.Fenced && gate.CompletedTick==0,"last loading update publishes game before scene");
            HostReadiness.Generated=true;
            loop.Frame();
            Check(session.Fenced && gate.SchedulingFrozen && gate.CompletedTick==0 && loop.Originals=="ISPIP",
                "hold after loading until the scene is verified");
            Stop();

            Start();
            loop.OnRun=root=>{if(root==Root.Simulation)HostReadiness.Marker=true;};
            loop.Fire(Root.Initialization);
            loop.Fire(Root.Simulation);
            HostReadiness.Marker=false;
            loop.Fire(Root.Presentation);
            Check(lateHolds==1 && !session.Fenced,"remember the running game before presentation");
            Closed("game disappeared immediately after loading","IS");

            Start();
            loop.OnRun=root=>{if(root==Root.Simulation)blocked=false;};
            loop.Frame();
            Check(loadErrors==1 && !session.Fenced,"loss of input during last loading update reported");
            Closed("lost input at the end of a loading step","IS");

            Start();
            HostReadiness.Marker=true;
            loop.Frame();
            HostReadiness.MarkerToken+=1UL<<32;
            HostReadiness.Generated=true;
            loop.Frame();
            Check(!session.Fenced && gate.GameToken==0,"replacement cannot enter capture");
            Closed("same Unity world, recycled game marker before scene arrival","IP");

            Start();
            HostReadiness.Generated=true;
            loop.Frame();
            HostReadiness.MarkerToken+=1UL<<32;
            loop.Frame();
            Closed("recycled game marker at final fence","I");

            Start();
            session.OnBoundary=()=>HostReadiness.Marker=true;
            loop.Frame();
            loop.Frame();
            Check(!gate.Faulted && loop.Originals=="IPIP" && holds==1 && !session.Fenced &&
                gate.CompletedTick==0 && gate.FrozenRevision==null,"live host holds only simulation during scene work");
            HostReadiness.Generated=true;
            loop.Frame();
            Check(!gate.Faulted && session.Fenced && loop.Originals=="IPIP" && gate.CompletedTick==0 && gate.GameToken==11,
                "no hidden step before live host capture");
            Stop();

            Start();
            HostReadiness.Marker=true;
            loop.Frame();
            HostReadiness.Marker=false;
            loop.Frame();
            Closed("lost game while the scene was pending","IP");

            Start();
            session.WorldSubmitted=false;
            loop.Frame();
            loop.Frame();
            Check(!loop.Faulted && HostReadiness.Probes==0 && loop.Originals=="IPIP" &&
                gate.CompletedTick==0 && session.Boundaries==2,"no simulation or generation probe while awaiting guests");
            session.Boundaries=0;
            session.WorldSubmitted=true;
            HostReadiness.Generated=true;
            loop.Frame();
            Check(!loop.Faulted && HostReadiness.Probes==1 && loop.Originals=="IPIPI" &&
                gate.SchedulingFrozen,"synchronous map still held after delayed first submission");
            Stop();

            Start(false);
            loop.Installed = false;
            Check(!gate.Armed && gate.Poll(1,false), "pending installation");
            loop.Installed = true;
            Reject(() => Create(), "second dispatch");
            blocked = false;
            loop.Frame();
            Check(gate.Armed && loop.Originals == "ISP" && HostReadiness.Probes == 0, "unattached passthrough");
            blocked = true;
            gate.Attach(session);
            selected.Options.Perks[0] = 2;
            loop.Frame();
            Check(loop.Originals == "ISPISP" && session.Boundaries == 1 && HostReadiness.Probes == 2,
                "no probe before host submission");
            loop.Frame();
            Check(loop.Originals == "ISPISPISP" && !gate.SchedulingFrozen && !session.Fenced &&
                HostReadiness.Probes == 5 && gate.CompletedTick == 0, "pending generation");
            Check(waitMessages==1,"repeated waiting probes produce a single stage log");
            HostReadiness.Generated = true;
            loop.Fire(Root.Initialization);
            Check(gate.SchedulingFrozen && !session.Fenced && loop.Originals == "ISPISPISP", "hold initialization");
            loop.Fire(Root.Simulation);
            loop.Fire(Root.Presentation);
            Check(gate.Armed && session.Fenced && HostReadiness.Probes == 7 && loop.Originals == "ISPISPISP" &&
                session.Initializations == 3 && session.Boundaries == 3, "second check before handoff");
            Stop();

            Start();
            loop.Frame();
            loop.Fire(Root.Initialization);
            HostReadiness.Generated = true;
            loop.Fire(Root.Simulation);
            loop.Fire(Root.Presentation);
            Check(loop.Originals == "ISPI" && gate.SchedulingFrozen && session.Fenced &&
                HostReadiness.Probes == 5, "hold simulation and presentation");
            Stop();

            Start();
            session.OnBoundary=()=>HostReadiness.Generated=true;
            loop.Frame();
            Check(loop.Originals=="I" && gate.SchedulingFrozen && gate.FrozenRevision==null &&
                !session.Fenced && gate.CompletedTick==0,"synchronous generation cannot leak a simulation");
            loop.Frame();
            Check(loop.Originals=="I" && session.Fenced && gate.FrozenRevision==HostReadiness.Revision,
                "synchronous generation confirmed at next simulation boundary");
            Stop();
        }
        static void Timeline()
        {
            Frozen();
            loop.Frame();
            Check(loop.Originals == "IS" && gate.CompletedTick == 0 && gate.SimulatedSteps == 0 &&
                session.Boundaries == 3 && session.Initializations == 3, "paused at tick zero");
            ulong calls = 0;
            loop.OnRun = root => {
                if (root != Root.Simulation) return;
                if (gate.CurrentBoundary != RootBoundary.Simulation || gate.SchedulingFrozen ||
                    gate.CompletedTick != calls || gate.SimulatedSteps != calls)
                    throw new InvalidOperationException("Tick published before original returned");
                calls++;
            };
            session.Advance = true;
            loop.Frame();
            Check(gate.Armed && !gate.SchedulingFrozen && gate.CurrentBoundary == RootBoundary.None &&
                loop.Originals == "ISSP" && gate.CompletedTick == 1 && calls == 1, "resume synchronously");
            blocked = false;
            session.Advance = false;
            loop.Frame();
            Check(loop.Originals == "ISSPIP" && gate.CompletedTick == 1 && calls == 1 && gate.SchedulingFrozen, "ordinary pause");
            session.Advance = true;
            loop.Frame();
            loop.Frame();
            Check(gate.Armed && loop.Originals == "ISSPIPISPISP" && calls == 3 &&
                gate.CompletedTick == 3 && gate.SimulatedSteps == 3 && HostReadiness.Probes == 3, "one per step");
            loop.DelayRemoval = true;
            Check(gate.Poll(101,true) && !gate.Armed, "delayed removal");
            loop.Frame();
            Check(!gate.Poll(102,false) && loop.Originals == "ISSPIPISPISP" && calls == 3, "finish removal");
            Stop();
        }
        static void Faults()
        {
            Start(false);
            session.Foreign = true;
            Reject(() => gate.Attach(session),"wrong host session");
            Closed("wrong binding","");
            Frozen();
            session.Advance = session.ForcePause = true;
            loop.Frame();
            Closed("cannot advance during pause");
            Frozen();
            session.Advance = session.AligningPause = true;
            loop.Frame();
            Closed("cannot advance during alignment");
            Frozen();
            session.ReadyAtZero = true;
            loop.Frame();
            Check(gate.SchedulingFrozen && loop.Originals == "ISP","initial party pause displays first frame");
            blocked = false;
            loop.Frame();
            Check(gate.Armed && gate.SchedulingFrozen && gate.SimulatedSteps == 0 && loop.Originals == "ISPIP",
                "initial pause displays UI without simulation");
            session.Advance = true;
            loop.Frame();
            Check(gate.Armed && !gate.SchedulingFrozen && gate.CompletedTick == 1 && loop.Originals == "ISPIPISP",
                "first step after initial party pause");
            world.Valid = false;
            loop.DelayRemoval = true;
            Check(gate.Poll(5,true) && NativeWorldBinding.SchedulePins == 1,"retain schedule after shutdown");
            Check(!gate.Poll(6,true) && NativeWorldBinding.SchedulePins == 0,"release schedule only after readback");
            Start(false);
            blocked = false;
            Reject(() => gate.Attach(session), "attach without input guard");
            Closed("unguarded attach", "");
            world.Generation = 0;
            Reject(() => Create(), "unbound generation");
            Start();
            session.OnBoundary = () => { throw new InvalidOperationException("Start failed"); };
            loop.Frame();
            Closed("failed host submission", "I");
            Start();
            loop.Frame();
            HostReadiness.DuringProbe = () => blocked = false;
            loop.Frame();
            Closed("input lost during probe", "ISP");
            Start();
            HostReadiness.Generated = true;
            loop.Frame();
            HostReadiness.Revision++;
            loop.Frame();
            Closed("revision changed before confirmation","I");
            Start();
            HostReadiness.Generated = true;
            loop.Frame();
            HostReadiness.Generated = false;
            loop.Frame();
            Closed("readiness lost before confirmation","I");
            Frozen();
            blocked = false;
            loop.Frame();
            Closed("input lost while held");
            Frozen();
            session.OnBoundary = () => blocked = false;
            session.Advance = true;
            loop.Frame();
            Closed("input lost before first step");
            Frozen();
            world.Valid = false;
            loop.Frame();
            Closed("scene replaced");
            Frozen();
            session.Advance = true;
            loop.OnRun = root => world.Valid = false;
            loop.Frame();
            Closed("scene replaced during simulation", "ISS");
            Frozen();
            session.Advance = true;
            loop.OnRun = root => { throw new InvalidOperationException("Simulation failed"); };
            loop.Frame();
            Closed("failed native step", "ISS");
            Frozen();
            session.Advance = true;
            loop.OnRun = root => gate.TryAdvanceHostStep();
            loop.Frame();
            Closed("recursive step", "ISS");
            Frozen();
            session.OnBoundary = () => gate.TryAdvanceHostStep();
            session.Advance = true;
            loop.Frame();
            Closed("second step within a callback", "ISS", 1);
            Frozen();
            session.OnInit = () => gate.TryAdvanceHostStep();
            loop.Frame();
            Closed("step during initialization");
            Frozen();
            Reject(() => gate.TryAdvanceHostStep(), "step outside callback");
            Closed("step outside callback");
            Start();
            Reject(() => gate.TryFenceGeneratedHost(), "fence outside callback");
            Closed("fence outside callback", "");
            Start();
            session.Advance = true;
            loop.Frame();
            Closed("step before generation", "I");
        }
        static void Ownership()
        {
            Frozen();
            bool armed = true, pollRejected = false;
            var worker = new Thread(() => {
                armed = gate.Armed;
                try { gate.Poll(50,true); }
                catch (InvalidOperationException) { pollRejected = true; }
            });
            worker.Start();
            worker.Join();
            Check(!armed && pollRejected && gate.Armed && gate.SchedulingFrozen, "owner thread");
            pollRejected = false;
            session.OnBoundary = () => {
                try { gate.Poll(51,true); }
                catch (InvalidOperationException) { pollRejected = true; }
            };
            loop.Frame();
            Check(pollRejected && gate.Armed && gate.SchedulingFrozen, "no nested cancellation");
            Stop();
        }
        static int Main()
        {
            Console.WriteLine("Runtime " + Environment.Version);
            try
            {
                Loading();
                Timeline();
                Faults();
                Ownership();
                Console.WriteLine("Checks passed " + checks);
                return 0;
            }
            catch (Exception ex)
            {
                Console.WriteLine("Fixture failed: " + ex);
                return 1;
            }
        }
    }
}
