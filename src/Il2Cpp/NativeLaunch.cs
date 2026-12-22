using System;
using System.Diagnostics;
using System.Threading;
using DnoCoop.Core;

namespace DnoCoop.Il2Cpp
{
    // One committed new map. The game adapter owns input/component access.
    // This owner derives time, generation and boundaries from the actual
    // gates. The lobby must still have an independently verified adapter.
    internal sealed class NativeLaunch : IWorldHooks
    {
        readonly int owner=Thread.CurrentThread.ManagedThreadId;
        readonly Stopwatch timer=Stopwatch.StartNew();
        readonly Room room;
        readonly bool host;
        readonly LobbySelection selected;
        readonly NativeWorldBinding binding;
        readonly IntPtr menu,origin;
        readonly INativeMapWorld game;
        readonly IReplicaFrameWorld filters;
        readonly Action<string> log;
        readonly ReplicaFrameGate guest;
        HostFrameGate authority;
        CoopSession session;
        int version,cells;
        bool attempted,installed,attaching,stopping,stopped,detached,busy,failed;
        bool reportedStop,reportedPollError,reportedIdle,stopInProgress,stopFailed;

        internal NativeLaunch(Room room,INativeMapWorld game,IReplicaFrameWorld filters,Action<string> log)
        {
            Require(room!=null && room.Started && room.Selection!=null && game!=null);
            this.room=room;
            this.game=game;
            this.filters=filters;
            this.log=log;
            host=room.IsHost;
            selected=room.Selection.Freeze();
            selected.Validate();
            Require(host==(filters==null) && selected.Kind==LobbyEntryKind.Map && !selected.Rejoin &&
                selected.Options.Sandbox==null && selected.Options.EndlessHealth!=EndlessHealthRule.NotApplicable &&
                selected.MapContentHash!=new string('0',64));
            binding=game.WorldBinding;
            menu=game.Menu;
            Require(binding!=null && binding.Generation!=0 && binding.Matches());
            origin=binding.Root.Value;
            if(!host)
            {
                guest=new ReplicaFrameGate(binding,filters,log);
                Loader=new NativeLoader(binding,phase=>Owner && installed && session!=null &&
                    CurrentBoundary==phase && guest.Armed && ContentReady() && SimulatedSteps==0,
                    phase=>Report(phase));
            }
        }

        static void Require(bool value)
        {
            if(!value)throw new InvalidOperationException("Invalid native launch transition");
        }

        void Report(string phase,Exception error=null)
        {
            try
            {
                if(log!=null)log("Coop launch stage="+phase+" role="+(host?"host":"guest")+
                    " epoch="+selected.Epoch+" revision="+selected.Revision+" generation="+binding.Generation+
                    " tick="+CompletedTick+" elapsedMs="+timer.ElapsedMilliseconds+
                    (error==null?"":" error="+error.GetType().Name));
            }
            catch { }
        }

        // Supply this gate and this IWorldHooks instance to the guest's
        // independent interceptors before Arm. Identity is checked on use.
        internal NativeLoader Loader {get;private set;}
        internal ReplicaFrameGate GuestGate {get{return guest;}}

        // Both interceptors receive the actual dispatch arguments. A type
        // string or a network id is never sufficient to allow an update.
        internal bool BeforeReplicaRunGame(IntPtr world,IntPtr loader)
        {
            return Owner && !host && installed && session!=null && !stopping && !stopped && !detached &&
                !failed && !guest.Presenting && Loader.AdmitStart(world,loader);
        }

        internal bool BeforeReplicaManaged(IntPtr world,IntPtr component)
        {
            return BeforeReplicaUpdate(world,component,true);
        }

        internal bool BeforeReplicaUnmanaged(IntPtr world,IntPtr boxedHandle)
        {
            return BeforeReplicaUpdate(world,boxedHandle,false);
        }

        int filterReports;
        bool BeforeReplicaUpdate(IntPtr world,IntPtr system,bool managed)
        {
            if(!Owner || host || stopping || stopped || detached || failed)return false;
            if(!guest.Presenting && installed && session!=null && CurrentBoundary==RootBoundary.Simulation)
            {
                var native=filters as NativeReplicaWorld;
                return native!=null && (managed?native.AdmitInput(world,system):native.AdmitTransform(world,system));
            }
            if(!guest.Presenting)
                return managed && installed && session!=null && CurrentBoundary==RootBoundary.Initialization &&
                    Loader.Admit(world,system);
            try
            {
                var native=filters as NativeReplicaWorld;
                Require(native!=null && installed && session!=null && world!=IntPtr.Zero && system!=IntPtr.Zero);
                var row=native.IdentifyUpdate(world,system,managed);
                bool allow=guest.AllowUpdate(row);
                int bit=managed?(allow?1:2):(allow?4:8);
                if((filterReports&bit)==0)
                {
                    filterReports|=bit;
                    Report((managed?"managed":"unmanaged")+(allow?"-display":"-blocked"));
                }
                return allow;
            }
            catch(Exception ex)
            {
                Report(managed?"managed-update-invalid":"unmanaged-update-invalid",ex);
                guest.InvalidUpdate();
                return false;
            }
        }
        internal bool InsideGuestInput
        {
            get
            {
                var native=filters as NativeReplicaWorld;
                return Owner && !host && installed && !stopping && !failed && session!=null &&
                    CurrentBoundary==RootBoundary.Simulation && native!=null && native.InsideInput;
            }
        }

        bool hostProducer;
        internal bool InsideHostInput
        {
            get {return Owner && host && hostProducer && !failed && !stopping && authority.InOriginalStep;}
        }

        bool HostProducer(IntPtr sender)
        {
            const string type="Systems.GameStateSystems.UIInputHandler";
            if(sender==IntPtr.Zero || !host || authority==null || !authority.InOriginalStep)return false;
            IntPtr root=binding.Root.Value;
            return Native.Call(root,"GetExistingSystemManaged",Native.TypeOf(type))==sender &&
                Native.ExactObject(sender,Native.Class(type))==sender && Native.Call(sender,"get_World")==root &&
                Native.Bool(Native.Call(sender,"get_Enabled")) && binding.Matches() && authority.InOriginalStep;
        }

        internal int ReadGuestInput()
        {
            Require(Owner && !host && !busy && session!=null && Armed(false,selected) &&
                CurrentBoundary==RootBoundary.Simulation && guest.Replica.FrozenAndBound);
            var native=filters as NativeReplicaWorld;
            Require(native!=null);
            int mask=native.ReadPlayerInput();
            Require(Armed(false,selected) && guest.Replica.FrozenAndBound && !native.InsideInput);
            return mask;
        }

        // Called synchronously by the original confirmation interceptor,
        // after it has claimed this simulation event. Neither outcome may
        // fall through to the original local command processors.
        internal enum Confirmation { Suppressed, Queued }

        internal Confirmation ConsumeConfirmed(IntPtr world,ulong serial,ulong displayed,IntPtr command,
            BuildRequest preview,FormationPlan formation,bool viewUpdate,bool ownsEvent=false,
            IntPtr producer=default(IntPtr))
        {
            if(!Owner || busy || !installed || stopping || stopped || detached || failed ||
                session==null || !session.Running ||
                world==IntPtr.Zero || command==IntPtr.Zero || serial==0 || viewUpdate)
                return Confirmation.Suppressed;
            busy=true;
            try
            {
                if(world!=binding.Root.Value || !Armed(host,selected) || !OwnsWorld ||
                    (!host && !guest.Replica.FrozenAndBound))return Confirmation.Suppressed;
                if(producer!=IntPtr.Zero)
                {
                    if(!HostProducer(producer))return Confirmation.Suppressed;
                    hostProducer=true;
                }
                else if(CurrentBoundary!=RootBoundary.None && !InsideGuestInput)return Confirmation.Suppressed;
                var input=NativeCommand.AtDispatch(serial,binding.Generation,displayed,command,preview,formation,false);
                bool queued=session.QueueConfirmed(input,ownsEvent);
                if(hostProducer)Require(HostProducer(producer) && Armed(true,selected));
                return queued?Confirmation.Queued:Confirmation.Suppressed;
            }
            catch(Exception error)
            {
                failed=stopping=true;
                Report("input-confirm-failed",error);
                return Confirmation.Suppressed;
            }
            finally {hostProducer=false;busy=false;}
        }

        internal CoopSession Session {get{return session;}}
        internal bool Faulted {get{return failed || (host ? authority!=null && authority.Faulted : guest.Faulted);}}
        internal bool NeedsRecoveryBoundary {get{return !host && guest.NeedsRecoveryBoundary;}}
        internal bool ReadyToAttach {get{return session==null && !attaching && Armed(host,selected);}}
        bool Owner {get{return Thread.CurrentThread.ManagedThreadId==owner;}}
        public INativeMapWorld Game {get{return game;}}
        public IntPtr Menu
        {
            get
            {
                if(stopping || stopped)return game.Menu;
                Require(Owner && menu!=IntPtr.Zero && game.Menu==menu && binding.Matches() &&
                    (session!=null && session.WorldSubmitted?
                        NativeLoad.CanSubmit(menu,binding.Root.Value,binding.RawSequence):
                        NativeLoad.IdleMenu(menu,binding.Root.Value,binding.RawSequence)));
                return menu;
            }
        }
        public NativeWorldBinding WorldBinding {get{return binding;}}
        public ulong WorldSequence {get{return binding.Generation;}}
        public bool OwnsWorld {get{return game.WorldBinding==binding && game.OwnsWorld;}}
        public bool DecoderVerified {get{return game.DecoderVerified;}}
        public ReplicaLifecycle Replica {get{return host?null:guest.Replica;}}
        public RootBoundary CurrentBoundary
        {
            get{return !Owner?RootBoundary.None:!host?guest.CurrentBoundary:
                authority==null?RootBoundary.None:authority.CurrentBoundary;}
        }
        public ulong CompletedTick {get{return !host?guest.CompletedTick:authority==null?0:authority.CompletedTick;}}
        public ulong SimulatedSteps {get{return host?CompletedTick:guest.SimulatedSteps;}}
        public int? FrozenRevision {get{return host && authority!=null?authority.FrozenRevision:null;}}
        public bool SchedulingFrozen {get{return host?authority!=null && authority.SchedulingFrozen:guest.SchedulingFrozen;}}

        bool reportedWorldLoss;
        bool ContentReady()
        {
            if(!Owner || stopping || stopped || detached)return false;
            if(session!=null && session.WorldSubmitted && game.Unloaded)
            {
                if(!reportedWorldLoss){reportedWorldLoss=true;Report("unexpected-unload");}
                return false;
            }
            return game.Armed(host,selected.Freeze()) &&
                game.WorldBinding==binding && binding.Matches() && game.DecoderVerified && game.InputIntercepted &&
                (host ? game.CaptureContractVerified : filters.SessionHooks==this && filters.InstalledFor(guest));
        }

        public bool Armed(bool asHost,LobbySelection choice)
        {
            return installed && asHost==host && choice!=null && selected.Same(choice) && ContentReady() &&
                (host?authority.Armed:guest.Armed);
        }

        void CheckSelection()
        {
            Require(room.Active && room.Started && room.IsHost==host && selected.Same(room.Selection));
        }

        // Arm and attach are distinct: SetPlayerLoop may publish later.
        internal void Arm()
        {
            Require(Owner && !attempted && !stopping && !busy);
            attempted=true;
            busy=true;
            try
            {
                CheckSelection();
                Require(ContentReady() && Menu!=IntPtr.Zero);
                var menu=Menu;
                var schema=NativeStart.Preflight(menu,selected.Freeze());
                version=schema.SaveVersion;
                cells=schema.FogCells;
                Require(ContentReady() && Menu==menu && version>0 && cells>0 && cells<=4194304);
                CheckSelection();
                if(host)authority=new HostFrameGate(binding,selected,version,cells,ContentReady,log,
                    ()=>game.WorldBinding==binding && game.InputIntercepted,()=>NativeStart.SubmittedSettings(selected),Report);
                else guest.Arm();
                installed=true;
                Report("registered");
            }
            catch(Exception e) {failed=stopping=true;Report("arm-failed",e);throw;}
            finally {busy=false;}
        }

        internal CoopSession Attach(string dataRoot,SessionManifest identity)
        {
            Require(Owner && !busy && ReadyToAttach && identity!=null);
            busy=attaching=true;
            try
            {
                CheckSelection();
                if(host)
                {
                    session=new CoopSession(room,this,dataRoot,identity,version,cells);
                    authority.Attach(session);
                }
                else session=guest.Attach(room,dataRoot,identity,version,cells);
                Require(Armed(host,selected));
                Report("attached");
                return session;
            }
            catch(Exception e) {failed=stopping=true;Report("attach-failed",e);throw;}
            finally {busy=attaching=false;}
        }

        public bool TryFenceGeneratedHost()
        {
            Require(host && Armed(true,selected));
            bool held=authority.TryFenceGeneratedHost();
            if(held)Report("generated-frozen");
            return held;
        }

        public bool TryAdvanceHostStep()
        {
            Require(host && Armed(true,selected));
            return authority.TryAdvanceHostStep();
        }

        public void PrepareReplica(ulong tick,MapReplica baseline,NativeSaveFacts facts)
        {
            Require(!host && Armed(false,selected) && baseline!=null && facts!=null);
            guest.PrepareReplicaTick(tick);
            Loader.Expect(facts);
            game.PrepareReplica(tick,baseline,facts);
            Require(Armed(false,selected) && guest.CompletedTick==tick && guest.Replica.IsolatedAtBoundary);
            Report("replica-clock-bound");
        }

        public void SetPresentationTick(ulong tick)
        {
            Require(!host && Armed(false,selected));
            guest.SetPresentationTick(tick);
        }

        // After submission, even an exception can mean that the native
        // loader owns our objects. Only a positive unload can release them.
        internal bool CancelledInMenu
        {
            get
            {
                if(!Owner || !stopped || session==null || session.WorldSubmitted ||
                    SimulatedSteps!=0 || (!host && Replica.Sequence!=0 && Replica.Sequence!=binding.Generation) ||
                    game.WorldBinding!=binding || game.Menu!=menu ||
                    !NativeLoad.IdleMenu(menu,origin,binding.RawSequence))return false;
                if(!reportedIdle){reportedIdle=true;Report("cancelled-in-menu");}
                return true;
            }
        }
        public bool CanRelease { get {return stopped && (game.Unloaded || CancelledInMenu);} }

        public void Stop()
        {
            Require(Owner && !stopInProgress);
            if(stopped)return;
            stopping=stopInProgress=true;
            try {game.Stop();stopped=true;stopFailed=false;}
            catch(Exception e){if(!stopFailed)Report("stop-pending",e);stopFailed=true;throw;}
            finally {stopInProgress=false;}
        }

        // Called outside the roots. Returning true retains all interception
        // and pins. The engine must report actual unload, never just a
        // connection loss. A failed guest delegate requires a real, separate
        // initialization fence via GuestGate.UnloadAtInitialization.
        internal bool Poll(long now,bool cancel)
        {
            Require(Owner && !busy && attempted && CurrentBoundary==RootBoundary.None);
            if(detached)return false;
            busy=true;
            try
            {
                if(cancel || Faulted)stopping=true;
                if(!stopping)
                {
                    if(!ContentReady())failed=stopping=true;
                    else
                    {
                        bool pending=host ? authority.Poll(now,false) : guest.Poll(now,false);
                        if(pending && !Faulted)return true;
                        failed=stopping=true;
                    }
                    Report("schedule-lost");
                }
                if(!reportedStop)
                {
                    reportedStop=true;
                    Report(Faulted?"stopping-fault":session==null?"cancel-registration":"stopping");
                }
                if(stopFailed)Stop();
                if(!installed || host)
                {
                    if(authority!=null)authority.HoldForUnload();
                    if(session!=null)session.Dispose();
                    else room.Dispose();
                    Stop();
                    if(session!=null && !session.ReleaseAfterUnload(Menu))return true;
                    if(authority!=null && authority.Poll(now,true))return true;
                }
                else
                {
                    if(guest.AwaitingConfirmation && CanRelease)guest.ConfirmUnload();
                    if(guest.Poll(now,true,session==null))return true;
                    if(session==null)room.Dispose();
                    Stop();
                }
                if(Loader!=null)Loader.Dispose();
                binding.Dispose();
                detached=true;
                Report("detached");
                return false;
            }
            catch(Exception e)
            {
                failed=stopping=true;
                if(!reportedPollError){reportedPollError=true;Report("poll-failed",e);}
                throw;
            }
            finally {busy=false;}
        }
    }
}
