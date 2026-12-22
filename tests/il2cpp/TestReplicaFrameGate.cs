using System;
using System.Threading;
using DnoCoop.Core;
using P = System.IntPtr;

namespace DnoCoop.Core
{
    internal class SessionManifest { }
}
namespace DnoCoop.Il2Cpp
{
    // Transport and game-specific hooks are stand-ins. RootDispatch, frame
    // discovery, world binding, replica lifecycle and guard are production.
    internal enum RootBoundary { None, Initialization, Simulation }
    internal sealed class Room { internal bool Started=true, IsHost; }
    internal interface IWorldHooks
    {
        NativeWorldBinding WorldBinding { get; }
        ulong WorldSequence { get; }
        ReplicaLifecycle Replica { get; }
        bool DecoderVerified { get; }
        bool OwnsWorld { get; }
        ulong SimulatedSteps { get; }
        RootBoundary CurrentBoundary { get; }
        P Menu { get; }
    }

    internal sealed class CoopSession : IDisposable
    {
        readonly Guest world;
        readonly ReplicaLifecycle replica;
        internal bool Permit, Release, Disposed, Running, AligningPause;
        internal int Initializations, Simulations;
        internal ulong InitId, SimulationId, ReleaseId;
        internal Action Step;

        internal CoopSession(Room room, IWorldHooks hooks, string path, SessionManifest identity, int version, int cells)
        {
            world=(Guest)hooks;
            replica=hooks.Replica;
            if(!world.Gate.Armed || world.FailAttach)throw new InvalidOperationException();
        }

        internal void BeforeInitialization()
        {
            if(Disposed || world.CurrentBoundary!=RootBoundary.Initialization)throw new InvalidOperationException();
            InitId=world.Gate.BoundaryId;
            Initializations++;
            if(replica.Sequence==0)return;
            if(replica.NeedsLoader)replica.LoadStep();
            replica.BeforeInitialization();
        }

        internal void Boundary()
        {
            if(Disposed || world.CurrentBoundary!=RootBoundary.Simulation)throw new InvalidOperationException();
            SimulationId=world.Gate.BoundaryId;
            Simulations++;
            if(replica.Sequence==0)
            {
                replica.BeginPartyLoad();
                world.Gate.PrepareReplicaTick(world.BaseTick);
            }
            else
            {
                replica.BeforeSimulation();
                if(Permit && replica.FrozenAndBound)
                {
                    replica.PermitPartyStart();
                    Permit=false;
                }
                if(Release && replica.PartyStarted && !Running)
                {
                    replica.ReleaseParty();
                    Running=true;
                }
            }
            if(Step!=null)Step();
        }

        public void Dispose() { Disposed=true; replica.BeginUnload(); }

        internal bool ReleaseAfterUnload(P menu)
        {
            if(!Disposed || world.CurrentBoundary!=RootBoundary.Initialization)throw new InvalidOperationException();
            ReleaseId=world.Gate.BoundaryId;
            if(!replica.UnloadStep())return false;
            // As in NativeWorldDriver, the session binding can be gone before
            // the replacement menu and native load wrapper are ready.
            if(replica.Sequence!=0)world.WorldBinding.Dispose();
            return world.Removed && menu!=P.Zero;
        }
    }

    internal sealed class Guest : IReplicaFrameWorld, IWorldHooks
    {
        internal readonly ReplicaFrameGate Gate;
        internal readonly ReplicaSystem[] Systems;
        internal readonly bool[] Enabled={true,true,true,true,true,false,true,true,true,true};
        internal readonly NativeWorldBinding Binding;
        internal bool Installed=true, Main=true, Managed=true, Unmanaged=true, Life=true, Input=true;
        internal bool Verified=true, Owned=true, GuestRole=true, RecoveryBoundary, LostAdapter;
        internal bool DelayLoad, CanUnload, Removed, HasMenu=true, NoPresentation, BadRoot, FailAttach;
        internal bool HostBound, ReportGone, UnknownQueue;
        internal int Loads, Starts, Baselines, Unloads, Jobs, Revision=12;
        internal ulong Sequence, ExtraSteps, BaseTick=123;
        internal Action InsideLoader;
        internal string Last;

        internal Guest()
        {
            Binding=new NativeWorldBinding();
            Sequence=Binding.Generation;
            Systems=new[] {
                new ReplicaSystem(Sequence,1,true,"Unity.Entities","Unity.Entities.PresentationSystemGroup"),
                new ReplicaSystem(Sequence,2,true,"Unity.Entities","Unity.Entities.SimulationSystemGroup"),
                new ReplicaSystem(Sequence,3,true,"Unity.Entities","Unity.Entities.InitializationSystemGroup"),
                new ReplicaSystem(Sequence,4,true,"DNO.Main","Systems.DrawSystems.BarDrawSystem"),
                new ReplicaSystem(Sequence,5,true,"DNO.Main","Systems.DeadProcessorSystem"),
                new ReplicaSystem(Sequence,6,true,"DNO.Main","Systems.EconomySystem"),
                new ReplicaSystem(Sequence,7,false,"Unity.Transforms","Unity.Transforms.LocalToWorldSystem"),
                new ReplicaSystem(Sequence,8,true,"Unity.Entities.Graphics","Unity.Rendering.EntitiesGraphicsSystem"),
                new ReplicaSystem(Sequence,9,false,"DNO.Main","Systems.AIAndDamage"),
                new ReplicaSystem(Sequence,10,true,"DNO.Main","Systems.DrawSystems.FakeDrawSystem")
            };
            Gate=new ReplicaFrameGate(Binding,this,m=>Last=m);
        }

        public IWorldHooks SessionHooks { get { return LostAdapter ? null : this; } }
        public bool InstalledFor(ReplicaFrameGate gate) { return Installed && gate==Gate; }
        internal int MatrixBatches;
        public void RefreshPresentation()
        {
            if(CurrentBoundary!=RootBoundary.Simulation || !Replica.FrozenAndBound ||
                Gate.AllowUpdate(Systems[6]) || Gate.SimulatedSteps!=0)
                throw new Exception("transform refresh outside held world");
            ++MatrixBatches;
        }

        public bool TryPresentationRoot(out ReplicaSystem root)
        {
            root=BadRoot ? Systems[1] : Systems[0];
            return !NoPresentation;
        }
        public NativeWorldBinding WorldBinding { get { return Binding; } }
        public ulong WorldSequence { get { return Sequence; } }
        public ReplicaLifecycle Replica { get { return Gate.Replica; } }
        public bool DecoderVerified { get { return Verified; } }
        public bool OwnsWorld { get { return Owned; } }
        public ulong SimulatedSteps { get { return Gate.SimulatedSteps+ExtraSteps; } }
        public RootBoundary CurrentBoundary { get { return Gate.CurrentBoundary; } }
        public P Menu { get { return HasMenu ? new P(11) : P.Zero; } }
        public bool IsMainThread { get { return Main; } }
        public bool RecoveryInitialization { get { return RecoveryBoundary; } }
        public bool NoPendingPlayerLoopWrites { get { return !UnknownQueue && Native.NoPendingWrites; } }
        public bool AtBoundary { get { return CurrentBoundary!=RootBoundary.None && Gate.BoundaryId!=0; } }
        public bool IsReplica { get { return GuestRole; } }
        public bool IsCreated { get { return !ReportGone && Binding.Root.Value!=P.Zero; } }
        public bool ManagedHookReady { get { return Managed; } }
        public bool UnmanagedHookReady { get { return Unmanaged; } }
        public bool LifecycleHooksReady { get { return Life; } }
        public bool InputFiltered { get { return Input; } }
        public ulong SequenceNumber { get { return Sequence; } }
        public int Version { get { return Revision; } }
        public int ManagedCount { get { return 8; } }
        public int UnmanagedCount { get { return 2; } }
        public void CompleteAllTrackedJobs() { ++Jobs; }
        public ReplicaSystem[] Snapshot() { return (ReplicaSystem[])Systems.Clone(); }
        public bool ReadEnabled(ReplicaSystem item) { return Enabled[item.Handle-1]; }
        public void WriteEnabled(ReplicaSystem item,bool value) { Enabled[item.Handle-1]=value; }
        public bool BoundToHost { get { return HostBound; } }

        public void RunLoaderStep(ReplicaLifecycle callbacks)
        {
            if(CurrentBoundary!=RootBoundary.Initialization)throw new InvalidOperationException();
            ++Loads;
            if(InsideLoader!=null)InsideLoader();
            if(DelayLoad)return;
            callbacks.BeforeLoadPickableResources(Sequence,()=>{});
            callbacks.AfterLoadNavigations(Sequence,()=>{});
            callbacks.AfterPrepareSystems(Sequence);
            callbacks.AfterWorldLoadingFinished(Sequence,()=>{
                if(CurrentBoundary!=RootBoundary.Simulation || Gate.AllowUpdate(Systems[0]))
                    throw new InvalidOperationException();
                ++Starts;
            });
        }

        public void ApplyBaseline()
        {
            if(CurrentBoundary!=RootBoundary.Simulation || Gate.AllowUpdate(Systems[1]))
                throw new InvalidOperationException();
            ++Baselines;
            HostBound=true;
        }

        public void RunUnloaderStep()
        {
            if(CurrentBoundary!=RootBoundary.Initialization || Gate.AllowUpdate(Systems[0]))
                throw new InvalidOperationException();
            ++Unloads;
            if(CanUnload) { HostBound=false; Removed=true; }
        }

        public bool Unloaded(ulong sequence) { return sequence==Binding.Generation && Removed; }

        internal CoopSession Attach(Room room=null)
        {
            return Gate.Attach(room ?? new Room(),"test",new SessionManifest(),1,64);
        }
    }

    static class TestReplicaFrameGate
    {
        static int count;
        static Guest w;
        static ReplicaFrameGate g;
        static CoopSession s;
        static bool Counts(int displays)
        {
            return Native.Calls[0]==0 && Native.Calls[1]==0 && Native.Calls[2]==displays;
        }
        static void Check(bool valid,string label)
        {
            if(!valid)throw new Exception(label+" / "+w.Last);
            ++count;
            Console.WriteLine("PASS "+label);
        }
        static bool Rejected(Action action)
        {
            try { action(); return false; }
            catch(InvalidOperationException) { return true; }
        }
        static bool OtherThread(Func<bool> fn)
        {
            bool held=false;
            var thread=new Thread(()=>{held=fn();});
            thread.Start(); thread.Join();
            return held;
        }
        static void Begin()
        {
            Native.Reset(); w=new Guest(); g=w.Gate; s=null;
        }
        static void Play()
        {
            Begin(); g.Arm(); s=w.Attach();
            s.Permit=s.Release=true;
            Native.Tick(); Native.Tick(); Native.Tick();
            Check(s.Running && Counts(1) && !g.Faulted && g.SimulatedSteps==0,"guest bound, no simulation");
        }
        static void Close()
        {
            Check(g.Poll(1,true) && !g.Armed && !Native.Restored(),"cancellation holds the original loop");
            if(g.Replica.Sequence==0)w.Removed=true;
            w.CanUnload=true;
            Native.Tick();
            Check(g.AwaitingConfirmation && !Native.Restored(),"positive unload requires explicit confirmation");
            g.ConfirmUnload();
            Check(!g.Poll(2,false) && Native.Restored(),"confirmed release restores original callbacks");
            w.Binding.Dispose();
            Check(Native.Handles==0,"no retained scheduler or world pins");
        }
        static void Preflight()
        {
            Begin();
            Check(w.Binding.RawSequence==0 && w.Sequence!=0 && !g.Armed && Native.Sets==0,"construction does not arm a zero-sequence world");
            Check(Rejected(()=>w.Attach()) && !g.AllowUpdate(w.Systems[0]),"no session or display without a schedule");
            Check(OtherThread(()=>Rejected(g.Arm)),"arm requires owner thread");
            w.Main=false; Check(Rejected(g.Arm),"Unity main thread required"); w.Main=true;
            w.GuestRole=false; Check(Rejected(g.Arm),"host role rejected"); w.GuestRole=true;
            w.Managed=false; Check(Rejected(g.Arm),"managed interceptor required"); w.Managed=true;
            w.Unmanaged=false; Check(Rejected(g.Arm),"unmanaged interceptor required"); w.Unmanaged=true;
            w.Input=false; Check(Rejected(g.Arm),"direct input filter required"); w.Input=true;
            w.Life=false; Check(Rejected(g.Arm),"lifecycle interceptor required"); w.Life=true;
            w.Installed=false; Check(Rejected(g.Arm),"hooks must belong to this gate"); w.Installed=true;
            w.Sequence=0; Check(Rejected(g.Arm),"zero local generation rejected"); w.Sequence=w.Binding.Generation;
            w.Verified=false; Check(Rejected(g.Arm),"unverified decoder rejected"); w.Verified=true;
            Native.Sequence=9; Check(Rejected(g.Arm),"Unity sequence must match pinned world"); Native.Sequence=0;
            Check(Native.Sets==0 && Native.Handles==1,"preflight failures preserve the single player loop");
            Native.Delay=true;
            g.Arm();
            Check(!g.Armed && Rejected(()=>w.Attach()),"deferred installation cannot accept a session");
            Native.Publish(); Native.Delay=false; Native.Tick();
            Check(Counts(0) && g.Poll(0,false) && g.Armed,"control wrappers suppress all three until readback");
            Native.Tick();
            Check(Counts(0) && Native.ForeignCalls==2,"unattached guest does not tick any ECS group");
            Check(Rejected(g.Arm) && Rejected(()=>w.Attach(new Room{IsHost=true})) &&
                Rejected(()=>w.Attach(new Room{Started=false})),"no duplicate arm, host or uncommitted lobby");
            Check(OtherThread(()=>!g.Armed && Rejected(()=>w.Attach()) && Rejected(()=>g.Poll(1,true))),
                "off-thread attach and cancellation refused");
            Close();

            Begin(); Native.Fault="missing";
            Check(Rejected(g.Arm) && Native.Restored() && Native.Handles==1,"failed schedule installation releases extra pin");
            w.Binding.Dispose();

            Begin(); g.Arm(); w.FailAttach=true;
            Check(Rejected(()=>w.Attach()) && g.Faulted && !g.Armed,"constructor failure keeps control closed");
            Check(g.Poll(0,true,true) && !Native.Restored(),"failed attach cannot claim registration-only release");
            Close();

            Begin(); Native.Delay=true; g.Arm();
            Native.Delay=false;
            Check(g.Poll(0,true,true) && Native.Restored() && w.Unloads==0 && Native.Handles>1,
                "pending control must retain delegates even if subsequent writes are synchronous");
            Native.Publish(); Native.Tick();
            Check(Counts(0) && !g.Poll(1,true,true) && Native.Restored() && Native.Handles==1,
                "delayed install cannot resurrect a cancelled registration");
            w.Binding.Dispose();
            Check(Native.Handles==0,"cancelled registration releases pins");
        }

        static void Lifecycle()
        {
            Begin(); g.Arm(); w.DelayLoad=true; w.BaseTick=0; s=w.Attach();
            Check(Rejected(()=>w.Attach()) && Rejected(()=>g.PrepareReplicaTick(99)) &&
                Rejected(()=>g.SetPresentationTick(99)),"no duplicate session or external clock write");
            Native.Tick();
            Check(s.Initializations==1 && s.Simulations==1 && w.Loads==0 && g.CompletedTick==0 &&
                g.Replica.Sequence==w.Sequence && Counts(0),"network boundary can stage a zero tick without running Unity groups");
            ulong previous=s.SimulationId;
            bool fenced=false;
            bool sameScope=false;
            w.InsideLoader=()=>{sameScope=previous>0 && previous<s.InitId && s.InitId==g.BoundaryId &&
                OtherThread(()=>g.BoundaryId==0 && g.CurrentBoundary==RootBoundary.None);
                fenced=!g.AllowUpdate(w.Systems[0]) && !g.AllowUpdate(w.Systems[1]) &&
                !g.SchedulingFrozen && Rejected(()=>g.Poll(1,true)) && Rejected(()=>g.PrepareReplicaTick(1));};
            Native.Tick();
            Check(sameScope && s.SimulationId>s.InitId && g.BoundaryId==0,
                "owner-only boundary IDs strictly increase across initialization and simulation");
            Check(fenced && w.Loads==1 && w.Baselines==0 && Counts(0),"loader callbacks cannot dispatch, reenter or steal the inherited tick");
            w.DelayLoad=false; bool frozen=false;
            s.Step=()=>{frozen=g.SchedulingFrozen && Rejected(()=>g.PrepareReplicaTick(5));};
            Native.Tick();
            Check(frozen && !g.SchedulingFrozen && w.Loads==2 && w.Baselines==1 &&
                w.Starts==0 && w.Jobs>0 && Counts(0),"baseline binding and frozen readback are simulation-boundary only");
            Check(!w.Enabled[4] && !w.Enabled[5] && !w.Enabled[8] && !w.Enabled[9],"unsafe managed and unmanaged systems disabled");
            w.Enabled[4]=true; s.Permit=true; Native.Tick();
            Check(!w.Enabled[4] && w.Starts==0 && Counts(0),"re-enabled damage disabled and party permission deferred");
            Native.Tick();
            Check(w.Starts==1 && !s.Running && Counts(0),"start callback alone never opens display");
            w.NoPresentation=true; s.Release=true; Native.Tick();
            Check(s.Running && Counts(0) && !g.Faulted,"missing optional presentation root remains closed");
            w.NoPresentation=false; int mask=0; bool impostors=false, noBoundary=false;
            Native.OnUpdate=()=>{
                noBoundary=g.BoundaryId==0 && g.CurrentBoundary==RootBoundary.None;
                for(int i=0;i<w.Systems.Length;i++)if(g.AllowUpdate(w.Systems[i]))mask|=1<<i;
                var draw=w.Systems[3];
                impostors=!g.AllowUpdate(new ReplicaSystem(draw.World+1,draw.Handle,true,draw.Assembly,draw.FullName)) &&
                    !g.AllowUpdate(new ReplicaSystem(draw.World,draw.Handle+100,true,draw.Assembly,draw.FullName)) &&
                    !g.AllowUpdate(new ReplicaSystem(draw.World,draw.Handle,false,draw.Assembly,draw.FullName)) &&
                    !g.AllowUpdate(new ReplicaSystem(draw.World,draw.Handle,true,draw.Assembly,"Systems.MinimapSystem")) &&
                    !g.AllowUpdate(default(ReplicaSystem)) && Rejected(()=>g.Poll(1,true)) && !g.SchedulingFrozen &&
                    OtherThread(()=>!g.AllowUpdate(draw));
            };
            Native.Tick(); Native.OnUpdate=null;
            Check(noBoundary && g.BoundaryId==0,"presentation and between-frame code cannot reuse a native boundary ID");
            Check(mask==137 && impostors && !g.AllowUpdate(w.Systems[3]) && Counts(1),
                "display only within root, exact handles, no nested group, command, damage, AI or transform update");
            bool rejected=false;
            s.Step=()=>{rejected=Rejected(()=>g.SetPresentationTick(17));};
            Native.Tick();
            Check(rejected && Counts(2) && g.CompletedTick==0,"unverified live clock update refused");
            s.AligningPause=true;
            s.Step=()=>{
                g.SetPresentationTick(17);
                rejected=Rejected(()=>g.SetPresentationTick(16)) && Rejected(()=>g.SetPresentationTick(ulong.MaxValue));
            };
            Native.Tick();
            Check(rejected && g.CompletedTick==17 && Counts(2),"aligning pause holds rendering and forbids decreasing or invalid clock");
            s.Step=null; s.AligningPause=false; Native.Tick();
            Check(Counts(3) && w.Loads==2 && w.Baselines==1 && w.Starts==1 && g.SimulatedSteps==0,
                "rendering resumes without replaying any loader or simulation");
            Check(Rejected(g.ConfirmUnload) && g.Poll(1,true) && !s.Disposed,"no shutdown or release from ordinary poll");
            Native.Tick();
            Check(s.Disposed && w.Unloads==1 && !w.Removed && !g.AwaitingConfirmation && !w.Enabled[4] &&
                Counts(3) && Rejected(g.ConfirmUnload),"unload request leaves isolation intact");
            ulong firstRelease=s.ReleaseId;
            w.CanUnload=true; w.HasMenu=false; Native.Tick();
            Check(firstRelease>s.SimulationId && s.ReleaseId>firstRelease && g.BoundaryId==0,
                "each protected unload step has its own fresh boundary ID");
            Check(w.Removed && w.Enabled[4] && !w.Enabled[5] && w.Enabled[8] && w.Binding.Root.Value==P.Zero &&
                !g.AwaitingConfirmation && !Native.Restored() && Counts(3),"systems restored but dispatch pinned pending native wrapper");
            w.HasMenu=true; Native.Tick();
            Check(g.AwaitingConfirmation && g.Poll(2,false) && !Native.Restored() && Counts(3),
                "poll cannot auto-confirm after native release");
            w.Removed=false; Check(Rejected(g.ConfirmUnload),"recheck positive unload"); w.Removed=true;
            w.Input=false; Check(Rejected(g.ConfirmUnload),"retain input isolation through confirmation"); w.Input=true;
            Check(OtherThread(()=>Rejected(g.ConfirmUnload)),"no off-thread confirmation");
            g.ConfirmUnload(); Native.Delay=true;
            Check(Rejected(g.ConfirmUnload) && g.Poll(3,false),"wait for deferred removal readback");
            Native.Tick();
            Check(Counts(3) && !Native.Restored(),"no raw updates while return of control is pending");
            Native.Publish();
            Check(!g.Poll(4,false) && !g.Poll(5,false) && Native.Handles==0 && Native.Restored(),
                "both strong references released only after their respective owners finish");
            Native.Tick();
            Check(Native.Calls[0]==1 && Native.Calls[1]==1 && Native.Calls[2]==4,
                "ordinary single player loop resumes after manual release");
        }

        static void Failures()
        {
            Begin(); g.Arm(); s=w.Attach(); Native.Tick();
            w.InsideLoader=()=>{w.Unmanaged=false;}; Native.Tick();
            Check(g.Faulted && !g.Armed && !g.AllowUpdate(w.Systems[0]) && w.Baselines==0 && Counts(0),
                "loss of isolation inside loader prevents binding");
            Native.Tick();
            Check(!s.Disposed && w.Unloads==0 && !Native.Restored(),"no unloader without restored interceptors");
            w.Unmanaged=true;
            Close();

            Play(); w.BadRoot=true; Native.Tick();
            Check(g.Faulted && Counts(1),"simulation root cannot impersonate presentation");
            Close();

            Play(); w.ExtraSteps=1; Native.Tick();
            Check(g.Faulted && Counts(1),"nonzero guest simulation evidence stops all roots");
            Close();

            Play(); w.Owned=false; Native.Tick();
            Check(g.Faulted && Counts(1),"lost world ownership keeps guest closed");
            Close();

            Play(); w.LostAdapter=true;
            Check(g.Poll(1,false) && g.Faulted && Counts(1),"session adapter swap rejected by poll");
            w.LostAdapter=false;
            Close();

            Play();
            bool held=false;
            Native.OnUpdate=()=>{
                w.Input=false;
                held=!g.AllowUpdate(w.Systems[0]) && !g.AllowUpdate(w.Systems[3]);
            };
            Native.Tick(); Native.OnUpdate=null;
            Check(g.Faulted && held && Counts(2),"input interceptor lost during display immediately closes nested updates");
            w.Input=true; Close();

            Play();
            Native.OnUpdate=()=>{
                w.Revision++;
                held=!g.AllowUpdate(w.Systems[3]);
            };
            Native.Tick(); Native.OnUpdate=null;
            Check(g.Faulted && held && Counts(2),"stale system inventory cannot be used in display");
            Close();

            Play();
            g.InvalidUpdate();
            Check(!g.Faulted && !g.Presenting,"late notification outside presentation is inert");
            Native.OnUpdate=()=>{
                held=g.Presenting;
                g.InvalidUpdate();
                held=held && !g.Presenting && !g.AllowUpdate(w.Systems[3]);
            };
            Native.Tick(); Native.OnUpdate=null;
            Check(g.Faulted && held && Counts(2),"unknown callback origin stops nested presentation");
            Close();

            Play();
            s.Step=()=>{throw new InvalidOperationException();}; Native.Tick();
            Check(g.Faulted && Counts(1),"session exception stops before display");
            Close();

            Play();
            Native.OnUpdate=()=>{throw new InvalidOperationException();}; Native.Tick(); Native.OnUpdate=null;
            Check(g.Faulted && Counts(2) && !g.AllowUpdate(w.Systems[3]),"native exception skips After but leaves display closed");
            Check(g.Poll(2,false) && Rejected(g.UnloadAtInitialization) && Rejected(g.ConfirmUnload),
                "faulted callback requires independent initialization fence to unload");
            Native.Tick();
            Check(Counts(2) && w.Unloads==0 && !Native.Restored(),"failed dispatch cannot release itself");
            w.RecoveryBoundary=true; w.CanUnload=true;
            g.UnloadAtInitialization();
            w.RecoveryBoundary=false;
            Check(g.AwaitingConfirmation && w.Unloads==1 && w.Enabled[4] && !Native.Restored() &&
                s.ReleaseId>s.SimulationId && g.BoundaryId==0,
                "independent recovery fence still requires explicit confirmation");
            g.ConfirmUnload();
            Check(!g.Poll(3,false) && Native.Restored() && Native.Handles==0,"recovered fault leaves no pins");

            Play(); Native.Sequence=12; Native.Tick();
            Check(g.Faulted && Counts(1) && g.Poll(2,true),"foreign Unity world never runs an old callback");
            w.RecoveryBoundary=true; w.CanUnload=true;
            Check(Rejected(g.UnloadAtInitialization) && !w.Removed,"unload cannot run against a replacement world");
            Native.Sequence=0;
            g.UnloadAtInitialization(); w.RecoveryBoundary=false;
            g.ConfirmUnload();
            Check(!g.Poll(3,false) && Native.Restored() && Native.Handles==0,"original world must match before release");
        }

        static void Destroyed()
        {
            Play();
            P old=Native.Originals[1], wrapped=Native.Receiver(2);
            int writes=Native.Sets;
            Native.ReplaceWorld();
            w.RecoveryBoundary=w.ReportGone=w.Removed=true;
            Check(g.Poll(10,true) && g.Faulted && Rejected(g.UnloadAtInitialization) && !s.Disposed,
                "a replacement default and a stale adapter are not proof of destruction");
            Native.OldDestroyed=true;
            w.Removed=false;
            Check(Rejected(g.UnloadAtInitialization),"destroyed pin requires a positive lifecycle receipt");
            w.Removed=true; w.HasMenu=false;
            g.UnloadAtInitialization();
            Check(!g.AwaitingConfirmation && w.Unloads==0 && !w.Enabled[4] && Rejected(g.ConfirmUnload),
                "never restore old state into the new world or release a live loader");
            w.HasMenu=true; g.UnloadAtInitialization(); w.RecoveryBoundary=false;
            Check(g.AwaitingConfirmation && g.Poll(11,false) && Native.Handles>0,"manual confirmation remains mandatory");
            g.ConfirmUnload();
            Check(g.Poll(12,false) && Native.Sets==writes && Native.Handles>0,
                "live old wrappers retain the scheduler without touching the replacement loop");
            Native.QueueCurrent(); Native.MenuLoop();
            Check(g.Poll(13,false) && Native.Sets==writes && Native.Handles>0,"queued old loop prevents retirement");
            Native.DiscardQueue(); w.UnknownQueue=true;
            Check(g.Poll(14,false) && Native.Handles>0,"unknown engine queue blocks retirement");
            w.UnknownQueue=false; Native.Extra(old);
            Check(g.Poll(15,false) && Native.Handles>0,"old delegate nested in unrelated multicast blocks retirement");
            Native.Extra(wrapped);
            Check(g.Poll(16,false) && Native.Handles>0,"relocated wrapper in a multicast blocks retirement");
            Native.MenuLoop(); w.Removed=false;
            Check(g.Poll(17,false) && Native.Handles>0,"lifecycle proof is rechecked at retirement");
            w.Removed=true;
            Check(!g.Poll(18,false) && Native.Handles==0 && Native.Sets==writes && Native.Restored(),
                "retire only after both trees are clean, no write to the replacement world");
            Native.Call(wrapped,"Invoke");
            Check(Counts(1) && Native.Handles==0,"late retired callback cannot affect the new world");
            var next=new Guest(); next.Gate.Arm();
            Check(next.Gate.Armed,"destroyed world releases exclusive dispatch ownership");
            w=next; g=w.Gate;
            Close();
        }

        public static void Main()
        {
            Console.WriteLine("Runtime "+Environment.Version);
            Preflight();
            Lifecycle();
            Failures();
            Destroyed();
            Console.WriteLine("Checks passed "+count);
        }
    }
}
