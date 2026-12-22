using System;
using System.IO;
using System.Linq;
using System.Reflection.Emit;
using System.Runtime.InteropServices;
using DnoCoop.Core;
using DnoCoop.Il2Cpp;

// Replace only the Unity root delegate delivery and the native readiness
// observation. Both frame gates, session, startup and transport are real.
namespace DnoCoop.Il2Cpp
{
    internal static partial class Native
    {
        // Opaque caller-owned arguments here are test tokens, not assumed
        // Unity struct layouts. No local pointer is sent to the peer.
        internal static int LocalArgumentSize(IntPtr type)
        {
            if(type!=(IntPtr)11 && type!=(IntPtr)2910 && type!=(IntPtr)2911)
                throw new Exception("unknown local type");
            return sizeof(long);
        }
        internal static unsafe Ref BoxLocalArgument(IntPtr type,IntPtr source,int size)
        {
            if(source==IntPtr.Zero || size!=LocalArgumentSize(type))throw new InvalidOperationException("argument size");
            long value=*(long*)source;
            if(type==(IntPtr)11 && value==703 || type==(IntPtr)2910 && (value==3 || value==8) ||
                type==(IntPtr)2911 && value==700)return new Ref((IntPtr)value);
            throw new Exception("unexpected local callback argument");
        }
    }
    // Component reads and native system handles are supplied by the synthetic
    // inventory. The adapter, frame, lifecycle and restore code are unchanged.
    internal sealed class NativeReplicaAccess
    {
        readonly TestReplicaGuard.World world;
        readonly IReplicaAccessFence fence;
        readonly IUnmanagedReplicaAccess unmanaged;
        internal NativeReplicaAccess(NativeWorldBinding binding,IReplicaAccessFence fence,IUnmanagedReplicaAccess native)
        {
            world=Native.Active.World;
            this.fence=fence;
            unmanaged=native;
            if(binding!=world.Binding || binding!=fence.Binding || binding!=native.Binding)
                throw new Exception("foreign inventory");
        }
        internal bool IsMainThread {get{return world.IsMainThread;}}
        internal bool IsCreated {get{return world.IsCreated && fence.Binding.Matches();}}
        internal bool AtBoundary {get{return world.AtBoundary && fence.BoundaryId!=0;}}
        internal int Version {get{return world.Version;}}
        internal int ManagedCount {get{return world.ManagedCount;}}
        internal int UnmanagedCount {get{return world.UnmanagedCount;}}
        internal void CompleteAllTrackedJobs(){world.CompleteAllTrackedJobs();}
        internal ReplicaSystem[] Snapshot()
        {
            if(!fence.OwnsMappedGame(fence.Binding.Generation) ||
                fence.OwnsMappedGame(fence.Binding.Generation+1))
                throw new Exception("loader proof unavailable after menu release");
            return world.Snapshot();
        }
        IntPtr inputInstance;
        bool hud,accepted;
        internal bool OwnsConfirmation(IntPtr producer)
        {
            return InsideInput && producer==inputInstance && producer==(IntPtr)12;
        }
        internal bool InsideInput {get{return accepted && !hud;}}
        internal bool AdmitInput(IntPtr origin,IntPtr instance)
        {
            if(inputInstance==IntPtr.Zero || instance!=inputInstance || origin!=fence.Binding.Root.Value ||
                accepted)return false;
            accepted=true;
            return true;
        }
        internal bool UpdateInput(ReplicaSystem system)
        {
            var d=Native.Active;
            if(!AtBoundary || d.Host || d.LocalSteps!=0 || !world.State[system.Handle] ||
                !world.Launch.Replica.AllowUpdate(system) || d.CurrentBoundary!=RootBoundary.Simulation ||
                !d.Launch.Session.Running || d.Launch.Session.AligningPause ||
                system.Handle!=(ulong)(11+d.InputCalls%3) || ReplicaGuard.InputStage(system)!=d.InputCalls%3)
                throw new Exception("guest input order or boundary");
            inputInstance=(IntPtr)(long)system.Handle;
            try
            {
                if(d.Launch.InsideGuestInput || !d.Managed(d.Pointer,inputInstance) ||
                    !d.Launch.InsideGuestInput || d.Unmanaged(d.Pointer,(IntPtr)8))
                    throw new Exception("invalid local input callback");
                if(d.Launch.AcceptsOriginalInput(inputInstance)!=(system.Handle==12) ||
                    d.Launch.AcceptsOriginalInput(IntPtr.Zero) || d.Launch.AcceptsOriginalInput((IntPtr)972))
                    throw new Exception("foreign or premature guest producer");
                ++d.InputCalls;
                if(system.Handle==12 && d.ProducerEvent.HasValue)
                {
                    var value=d.ProducerEvent.Value;
                    d.ProducerEvent=null;
                    d.Accepted=d.Confirm(value);
                }
                return true;
            }
            finally {accepted=false;inputInstance=IntPtr.Zero;}
        }
        internal bool RefreshUi(ReplicaSystem system)
        {
            var d=Native.Active;
            if(!AtBoundary || !system.Managed || system.Handle!=16 || !world.Launch.Replica.AllowUpdate(system) ||
                d.Host || d.LocalSteps!=0 || d.CurrentBoundary!=RootBoundary.Simulation || !d.Launch.Session.Running ||
                d.Launch.Session.AligningPause || d.HudBoundary>=fence.BoundaryId || d.MatrixCount!=d.TransformWrites)
                throw new Exception("unsafe HUD refresh");
            d.HudBoundary=fence.BoundaryId;
            if(!world.State[16])return false;
            hud=true;
            inputInstance=(IntPtr)16;
            try
            {
                if(!d.Managed(d.Pointer,inputInstance) || d.Launch.InsideGuestInput ||
                    d.Managed(d.Pointer,(IntPtr)12) || d.Unmanaged(d.Pointer,(IntPtr)8))
                    throw new Exception("HUD dispatch admitted local input or simulation");
                ++d.UiRefreshes;
                return true;
            }
            finally {accepted=hud=false;inputInstance=IntPtr.Zero;}
        }
        bool pendingMatrix;
        internal void RefreshTransforms(ReplicaSystem system)
        {
            var d=Native.Active;
            if(!AtBoundary || system.Handle!=3 || system.Managed || !world.State[3] ||
                d.Host || d.LocalSteps!=0 || !world.Launch.Replica.AllowUpdate(system) ||
                d.CurrentBoundary!=RootBoundary.Simulation || d.MatrixCount>=d.TransformWrites ||
                d.TransformReady || d.MatrixBoundary>=fence.BoundaryId)
                throw new Exception("invalid transform batch");
            pendingMatrix=true;
            if(d.Managed(d.Pointer,(IntPtr)1) ||
                !d.Unmanaged(d.Pointer,(IntPtr)3) ||
                d.Unmanaged(d.Pointer,(IntPtr)8))
                throw new Exception("bad transform allowance");
            d.MatrixCount=d.TransformWrites;
            d.MatrixBoundary=fence.BoundaryId;
        }
        internal bool AdmitTransform(IntPtr origin,IntPtr handle)
        {
            if(!pendingMatrix || origin!=fence.Binding.Root.Value || handle!=(IntPtr)3)return false;
            pendingMatrix=false;
            return true;
        }
        internal ReplicaSystem IdentifyUpdate(IntPtr origin,IntPtr value,bool managed)
        {
            if(origin!=fence.Binding.Root.Value || fence.BoundaryId!=0 || AtBoundary ||
                !fence.OwnsMappedGame(fence.Binding.Generation))
                throw new Exception("display on a mutation boundary");
            return world.Systems.Single(row=>row.Managed==managed && row.Handle==(ulong)(long)value);
        }
        internal Native.Ref ResolveHandle(ReplicaSystem system,int version,ulong callback)
        {
            if(!AtBoundary || version!=Version || callback!=fence.BoundaryId || !world.Systems.Any(s=>s.Same(system)))
                throw new Exception("foreign handle");
            return new Native.Ref((IntPtr)(long)system.Handle);
        }
        internal bool ReadEnabled(ReplicaSystem system)
        {
            if(system.Managed)return world.ReadEnabled(system);
            using(var h=unmanaged.Resolve(system,Version,fence.BoundaryId))
            {
                unmanaged.VerifyBoundary(system,Version,fence.BoundaryId);
                return world.ReadUnmanaged(system,h,Version,fence.BoundaryId);
            }
        }
        internal void WriteEnabled(ReplicaSystem system,bool value)
        {
            if(system.Managed){world.WriteEnabled(system,value);return;}
            using(var h=unmanaged.Resolve(system,Version,fence.BoundaryId))
            {
                unmanaged.VerifyBoundary(system,Version,fence.BoundaryId);
                world.WriteUnmanaged(system,h,Version,fence.BoundaryId,value);
            }
        }
    }

    internal sealed class RootDispatch
    {
        internal enum Root { Initialization,Simulation,Presentation }
        internal static RootDispatch Active;
        internal bool Ready,Faulted,InSimulation,Ran,Closing;
        internal int Initializations,Simulations,Presentations;
        Func<Root,bool> before;
        Action<Root,bool> after;
        internal static RootDispatch Control(NativeWorldBinding world,Func<Root,bool> before,
            Action<Root,bool> after,Action<string> log)
        {
            if(Active!=null || !world.Matches())throw new InvalidOperationException("foreign schedule");
            return Active=new RootDispatch{before=before,after=after};
        }
        internal bool OriginDestroyed(){return false;}
        internal bool RetireDestroyed(Func<bool> proof){return false;}
        internal bool Poll(long now,bool cancel)
        {
            if(Active!=this)throw new Exception("stale schedule");
            if(cancel)
            {
                if(Closing){Active=null;return false;}
                Closing=true;
                Ready=false;
            }
            else if(!Closing)Ready=!Faulted;
            return true;
        }
        internal void RunSimulationOnce()
        {
            if(!Ready || !InSimulation || Ran || !Native.Active.Host)
                throw new Exception("out of phase simulation");
            ++Simulations;
            Ran=true;
            if(!Native.Active.TryAdvanceHostStep())throw new Exception("unobserved simulation");
        }
        internal void Fire(Root root)
        {
            if(!Ready)return;
            InSimulation=root==Root.Simulation;
            Ran=false;
            bool allow;
            try{allow=before(root);}
            catch{Faulted=true;Ready=false;throw;}
            finally{InSimulation=false;}
            if(allow)
            {
                if(Ran)throw new Exception("duplicate simulation");
                if(root==Root.Initialization)++Initializations;
                else if(root==Root.Simulation)++Simulations;
                else
                {
                    ++Presentations;
                    var d=Native.Active;
                    if(!d.Host)
                    {
                        if(!d.Managed(d.Pointer,(IntPtr)7) ||
                            !d.Managed(d.Pointer,(IntPtr)1) ||
                            d.Managed(d.Pointer,(IntPtr)2) ||
                            d.Managed(d.Pointer,(IntPtr)5) ||
                            d.Unmanaged(d.Pointer,(IntPtr)8))
                            throw new Exception("guest presentation filter");
                    }
                }
            }
            after(root,allow || Ran);
        }
        internal void Frame()
        {
            Fire(Root.Initialization);
            Fire(Root.Simulation);
            Fire(Root.Presentation);
        }
    }

    internal static class HostReadiness
    {
        internal static ulong RunningGame(NativeWorldBinding binding)
        {
            var d=Native.Active;
            if(!d.Host || d.WorldBinding!=binding || d.Started!=1 || !binding.Matches())
                throw new Exception("unexpected submitted game marker lookup");
            return 966UL;
        }
        internal static bool TryConfirmFrozen(NativeWorldBinding binding,LobbySelection selected,int version,int cells,
            Func<bool> frozen,Func<ulong?> completed,out ulong tick,out int revision,IntPtr submitted,Action<string> wait,Func<bool,bool> scenes)
        {
            var d=Native.Active;
            if(scenes==null || submitted!=(IntPtr)961 || !d.Host || d.WorldBinding!=binding || !binding.Matches() || selected.Map!=-119 ||
                selected.Difficulty!=5 || version!=14 || cells!=4 || !frozen() || completed()!=0UL)
                throw new Exception("unexpected generation observation");
            tick=0;
            revision=d.Version;
            return d.Frozen=d.Released && d.Started==1 && !scenes(false);
        }
    }
}

static partial class TestReplicaGuard
{
    internal sealed partial class World : INativeReplicaHooks
    {
        internal NativeLaunch Launch;
        public NativeWorldBinding Binding {get;set;}
        public bool InstalledFor(ReplicaFrameGate gate){return Launch!=null && gate==Launch.GuestGate;}
        public IOpeningActors BoundActors {get;private set;}
        public void ApplyBaseline(IOpeningActors actors)
        {
            var d=Native.Active;
            if(d.Host || d.Jobs!=1 || d.NativeMaps!=1 || d.LocalSteps!=0 || d.ActorRegistrations!=0 ||
                d.OpeningActors!=null || BoundActors!=null || actors.Generation!=d.Generation ||
                actors.UnitToken(42)!=d.Friendly || !actors.MatchesUnit(42,d.Friendly,17,false) ||
                (actors.BuildingToken(57,330)!=0)!=d.OpeningBuilding || d.World.Starts!=0 ||
                !d.Replica.NeedsBinding || d.Replica.FrozenAndBound)
                throw new Exception("binding before the actor map or after public registration");
            ApplyBaseline();
            if(d.LoaderFault=="bind-drift")++d.Version;
            if(d.LoaderFault!="bind-lost")BoundActors=actors;
        }
        public void RequestUnload()
        {
            if(!Launch.ClosingSubmittedGuest || UnloadSteps!=0 || Native.Active.UnloadUpdates!=0 ||
                Launch.BeforeReplicaManaged(Native.Active.Pointer,(IntPtr)977))
                throw new Exception("unsafe unload request");
            RunUnloaderStep();
        }
        internal bool LostRunGame;
        public bool RunGameHookReady {get{return !LostRunGame;}}
        public bool RecoveryInitialization {get{return false;}}
        public bool NoPendingPlayerLoopWrites {get{return false;}}
        internal int UnmanagedWrites;
        public bool ReadUnmanaged(ReplicaSystem system,Native.Ref handle,int version,ulong boundary)
        {
            if(boundary==0 || boundary!=Launch.GuestGate.BoundaryId || version!=Version ||
                handle.Value!=(IntPtr)(long)system.Handle)throw new Exception("bad native access");
            return ReadEnabled(system);
        }
        public void WriteUnmanaged(ReplicaSystem system,Native.Ref handle,int version,ulong boundary,bool value)
        {
            ReadUnmanaged(system,handle,version,boundary);
            if(value!=Unloaded(SequenceNumber))throw new Exception("early native restore");
            WriteEnabled(system,value);
            UnmanagedWrites++;
        }
    }
}

static partial class TestCoopSession
{
    static void DeniedSchedule(Action work,string message)
    {
        try{work();throw new Exception("accepted "+message);}
        catch(InvalidOperationException){Check(true,message);}
    }

    internal static NativeBuild FixtureBuild(string dir)
    {
        string root=AppDomain.CurrentDomain.BaseDirectory;
        string game=Path.Combine(dir,"game.fixture"),metadata=Path.Combine(dir,"metadata.fixture");
        File.WriteAllBytes(game,new byte[]{8,9,10});
        File.WriteAllBytes(metadata,new byte[]{2,3,5});
        return new NativeBuild(new[]{game,metadata,typeof(TestCoopSession).Assembly.Location,
            Path.Combine(root,"DnoCoop.Core.dll"),Path.Combine(root,"DnoCoop.Transport.dll"),Path.Combine(root,"LiteNetLib.dll")});
    }

    static void LoaderWindows()
    {
        foreach(string fault in new[]{"ok","reordered","delayed-ui","delayed-activation","repeated-after-wait","run-world-replaced","run-hud-replaced","run-loader-returned","wrong-order","run-duplicate","missing","foreign","disabled","lost","no-hook","wrong-world","nested",
            "sender","map","early","wrong-root","no-binding","late","replaced-before-start","run-state","run-missing","run-origin","run-nested",
            "handle-swap","foreign-save","swap-save","wrong-seed","wrong-grid","wrong-map","wrong-difficulty","wrong-growth","wrong-perks","loaded-map","transition-foreign","transition-mode","transition-overlap","transition-unowned","run-settings","run-perks","run-growth","run-marker-duplicate","run-marker-extra","run-marker-foreign","swap-seed","scene-lost","scene-foreign","scene-disabled","scene-no-hook","scene-nested","scene-event"})
        {
            var d=new Driver(false,true);
            bool valid=fault=="ok" || fault=="reordered" || fault=="delayed-ui" || fault=="delayed-activation";
            var lifecycle=d.Replica;
            var binding=d.WorldBinding;
            d.CurrentBoundary=RootBoundary.Initialization;
            d.LoaderFault=fault;
            int errors=0;
            using(binding)
            using(var loader=new NativeLoader(binding,p=>d.CurrentBoundary==p && d.World.InputFiltered,
                phase=>{if(phase.StartsWith("loader-failed-"))++errors;Console.WriteLine("Loader stage "+phase);}))
            {
                loader.Expect(new NativeSaveFacts(14,-119,5,381,4,false,new[]{21,56},new int[0],
                    new[]{new NativeSaveFacts.Entity(42,"units",17,false,1)}));
                d.TestLoader=loader;
                d.World.Load=loader.Step;
                lifecycle.BeginPartyLoad();
                int copied=0;
                if(fault!="no-binding")lifecycle.BindMapping(map=>{
                    if(map!=(IntPtr)700 || d.CurrentBoundary!=RootBoundary.Initialization)
                        throw new Exception("borrowed mapping outside initialization");
                    ++copied;
                });
                Check(!loader.Admit(d.Pointer,(IntPtr)956),"no open loader allowance "+fault);
                if(fault=="early")
                    DeniedSchedule(()=>loader.AfterPrepareSystems((IntPtr)956),"reject early preparation");
                if(fault=="wrong-root")d.CurrentBoundary=RootBoundary.Simulation;
                if(fault.StartsWith("scene-",StringComparison.Ordinal))
                {
                    if(fault=="scene-lost")lifecycle.LoadStep();
                    DeniedSchedule(lifecycle.LoadStep,"reject invalid scene dispatch "+fault);
                    Check(errors==1 && d.LoaderUpdates==0 && copied==0 && d.World.Starts==0,
                        "no loading or activation after scene failure "+fault);
                    continue;
                }
                if(fault!="early" && fault!="wrong-root")
                {
                    lifecycle.LoadStep();
                    lifecycle.LoadStep();
                    if(valid)Check(d.SceneUpdates==2 && d.LoaderUpdates==0 && copied==0 &&
                        !loader.Admit(d.Pointer,(IntPtr)958),"scene updates are separate from world loader");
                }
                if(fault=="delayed-activation" || fault=="repeated-after-wait")
                {
                    d.ActivationWait=3;
                    for(int i=2;i>=0;--i)
                    {
                        lifecycle.LoadStep();
                        Check(d.ActivationWait==i && d.SceneUpdates==2 && d.LoaderUpdates==0 && copied==0 &&
                            d.World.Starts==0 && d.World.Baselines==0 && d.LocalSteps==0 && lifecycle.NeedsLoader &&
                            !loader.Admit(d.Pointer,(IntPtr)958) && !loader.Admit(d.Pointer,(IntPtr)956),
                            "no dispatch or handoff before scene activation "+i);
                    }
                    if(fault=="repeated-after-wait")
                    {
                        DeniedSchedule(lifecycle.LoadStep,"scene request cannot reappear after activation wait");
                        Check(errors==1 && d.SceneUpdates==2 && d.LoaderUpdates==0 && d.World.Starts==0 &&
                            copied==0,"reject repeated scene before dispatch");
                        continue;
                    }
                }
                if(valid)
                {
                    lifecycle.LoadStep();
                    Check(!loader.Admit(d.Pointer,(IntPtr)956) && copied==0 && d.World.Starts==0 && lifecycle.NeedsLoader,
                        "pending load closes window between updates");
                }
                d.Released=true;
                if(!valid && fault!="late" && fault!="replaced-before-start" && !fault.StartsWith("run-",StringComparison.Ordinal))
                {
                    DeniedSchedule(lifecycle.LoadStep,"failed closed loader "+fault);
                    Check(errors==1 && d.World.Starts==0 && !lifecycle.FrozenAndBound,"one reported loader failure, no start "+fault);
                    if(fault=="foreign-save" || fault=="swap-save" || fault.StartsWith("wrong-",StringComparison.Ordinal) || fault=="swap-seed")
                        Check(copied==0 && d.World.Baselines==0,"foreign data cannot seed actor bindings "+fault);
                    if(fault.StartsWith("wrong-",StringComparison.Ordinal) && fault!="wrong-world" && fault!="wrong-root")
                        Check(d.LoaderUpdates==0 && d.StartAttempts==0 && d.LocalSteps==0,
                            "reject changed guest payload before first loader update "+fault);
                    continue;
                }
                lifecycle.LoadStep();
                if(fault=="delayed-ui")
                {
                    lifecycle.LoadStep();
                    Check(lifecycle.NeedsLoader && !lifecycle.NeedsBinding && d.LoaderUpdates==2 && d.World.Baselines==0 &&
                        d.StartAttempts==0 && !d.HudScene,"wait without redispatch while a late HUD is absent");
                    d.HudScene=true;
                    lifecycle.LoadStep();
                }
                Check(copied==1 && d.World.Starts==0 && lifecycle.NeedsBinding && !loader.Admit(d.Pointer,(IntPtr)956),
                    "mapping captured exactly once without simulation "+fault);
                d.CurrentBoundary=RootBoundary.Simulation;
                lifecycle.BeforeSimulation();
                Check(d.World.Baselines==1 && d.World.Starts==0,"baseline waits for all players "+fault);
                lifecycle.PermitPartyStart();
                if(fault=="late")DeniedSchedule(()=>loader.BeforeLoadPickableResources((IntPtr)956),
                    "no callback after return from loader");
                if(fault=="replaced-before-start")d.LoaderFault="lost";
                if(fault=="run-settings")d.LoaderFault="settings-replaced";
                if(fault=="run-growth")d.LoaderFault="settings-growth";
                if(fault=="run-perks")d.LoaderFault="settings-perks";
                if(fault=="run-world-replaced")d.GameSceneId+=1L<<32;
                if(fault=="run-hud-replaced")d.HudSceneId+=1L<<32;
                if(fault=="run-loader-returned")d.LeftLoader=false;
                if(fault=="run-duplicate")d.LoaderFault="settings-duplicate";
                if(!valid)
                {
                    DeniedSchedule(lifecycle.BeforeSimulation,"deferred start rechecks loader "+fault);
                    bool attempted=fault.StartsWith("run-marker-",StringComparison.Ordinal);
                    Check(errors==1 && d.World.Starts==(attempted?1:0) && !lifecycle.PartyStarted && d.LocalSteps==0,
                        "no stale world acknowledgement "+fault);
                    if(fault=="run-settings" || fault=="run-growth" || fault=="run-perks" || fault=="run-duplicate")
                        Check(d.StartAttempts==0,"reject changed settings before original RunGame "+fault);
                    continue;
                }
                lifecycle.BeforeSimulation();
                lifecycle.BeforeSimulation();
                Check(!loader.AdmitStart(d.Pointer,(IntPtr)956) && d.StartAttempts==1 &&
                    errors==0 && d.World.Starts==1 && d.LoaderUpdates==2 && d.LocalSteps==0 && lifecycle.PartyStarted,
                    "one deferred start after confirmation, no guest simulation");
            }
        }
        foreach(string fault in new[]{"same-event","world-lost","loader-still-live","ui-first"})
        {
            var d=new Driver(false,true){GameScene=true,Stream=7,CurrentBoundary=RootBoundary.Initialization,LoaderFault=fault};
            var scenes=new NativeGameScenes();
            using(d.WorldBinding)
            {
                Func<bool> poll=()=>scenes.Pending(d.WorldBinding,stage=>{});
                if(fault=="same-event")DeniedSchedule(()=>poll(),"one entity cannot own two transitions");
                else
                {
                    Check(poll(),"paired scene requests "+fault);
                    d.Stream=8;
                    Check(poll(),"both operations in flight "+fault);
                    if(fault=="ui-first")
                    {
                        d.Stream=6;d.HudScene=true;
                        Check(poll(),"HUD alone does not release map");
                        d.Stream=0;d.LeftLoader=true;
                        Check(!poll() && !d.SceneQuery,"both transitions completed");
                    }
                    else
                    {
                        if(fault=="world-lost")d.GameScene=false;
                        else d.Stream=9;
                        DeniedSchedule(()=>poll(),"paired scene drift "+fault);
                    }
                }
            }
        }
        {
            var d=new Driver(true,true){Stream=5,GameScene=true,HudScene=true,CurrentBoundary=RootBoundary.Initialization};
            using(d.WorldBinding)
            {
                var scenes=new NativeGameScenes();
                Func<bool,bool> poll=pending=>scenes.HostPending(pending,d.WorldBinding,stage=>{});
                Check(poll(true),"host observes original scene exit");
                d.Stream=6;
                Check(poll(true),"host does not dispatch scene system while awaiting exit");
                d.Stream=0;d.LeftLoader=true;
                Check(!poll(false) && !d.SceneQuery && d.ExtraSceneUpdates==0,"host observes completed exit");
                d.GameSceneId+=1L<<32;
                DeniedSchedule(()=>poll(false),"a new world at the same scene index invalidates the host freeze");
                d.GameSceneId-=1L<<32;
                d.Stream=6;
                DeniedSchedule(()=>poll(true),"unobserved host scene cannot authorize a freeze");
            }
        }
        Check(Native.Pins==0,"all loader and world handles released");
    }

    static void ClaimFailure(string fault,Driver[] drivers,Room[] rooms)
    {
        int slot=fault.Contains("host")?0:1;
        var d=drivers[slot];
        var match=d.Match;
        drivers[1-slot].Stop();
        Native.Active=d;
        var source=rooms[slot];
        var other=rooms[1-slot];
        DeniedSchedule(()=>match.Claim(ref other,1),"cannot steal a different room");
        Check(other!=null && source.Active && !match.Claimed,"failed claim preserves menu ownership");
        match.Claim(ref source,1);
        Check(source==null && match.Claimed && match.Poll(2,false,false) && RootDispatch.Active==null,
            "no registration during observation");
        var duplicate=rooms[slot];
        DeniedSchedule(()=>match.Claim(ref duplicate,3),"no second claim");
        bool pending;
        if(fault=="claim-guest-partial" || fault=="claim-guest-displaced")
        {
            d.FailMappingInstall=fault=="claim-guest-partial";
            d.DropManagedDuringInstall=!d.FailMappingInstall;
            d.HoldDrain=true;
            pending=match.Poll(4,true,false);
            var pendingMap=d.ReadHook(NativeHookPoint.AfterNavigations);
            var partial=d.ReadCallbacks();
            Check(pending && d.Installs==5 && d.DrainAttempts==1 && d.Stopped==1 &&
                RootDispatch.Active==null && d.WorldBinding.Root.Value!=IntPtr.Zero &&
                !pendingMap.Empty && ((NativeCallbacks.Mapping)d.TestNativeDelivery(NativeHookPoint.AfterNavigations))(
                    d.Generation,d.Pointer,pendingMap.Method,(IntPtr)956,IntPtr.Zero,0)==0 &&
                partial.RunGame!=IntPtr.Zero && partial.Mapped!=IntPtr.Zero &&
                partial.Prepared==IntPtr.Zero && partial.Confirm==IntPtr.Zero,
                "partial guest registration holds callbacks and cannot start "+fault);
            pending=match.Poll(5,true,false);
            Check(!pending && d.DrainAttempts==2 && d.ReadCallbacks().Same(default(NativeCallbackTable)),
                "partial registration drains before the private binding is released");
        }
        else if(fault.EndsWith("-sites",StringComparison.Ordinal))
        {
            d.WrongSite=true;
            pending=match.Poll(4,true,false);
            Check(d.Launch!=null && d.DrainAttempts==1 && RootDispatch.Active==null &&
                d.ReadCallbacks().Same(default(NativeCallbackTable)),"wrong original method prevents arming");
        }
        else if(fault.StartsWith("claim-guest-slot-",StringComparison.Ordinal))
        {
            d.SlotFault=fault.Substring("claim-guest-slot-".Length);
            pending=match.Poll(4,true,false);
            Check(d.Installs==5 && d.DrainAttempts==1 && d.Started==0 && d.Loads==0 &&
                RootDispatch.Active==null && d.ReadCallbacks().Same(default(NativeCallbackTable)),
                "reject displaced native mapping slot and drain "+d.SlotFault);
        }
        else if(fault.Contains("-state-"))
        {
            var issue=fault.Substring(fault.IndexOf("-state-",StringComparison.Ordinal)+7);
            d.GameStateIssue=issue;
            pending=match.Poll(4,true,issue=="stop-receipt");
            Check(d.Installs==0 && d.Captures==0 && RootDispatch.Active==null &&
                (issue!="stop-receipt" || pending && d.Stopped==1 && d.WorldBinding.Root.Value==d.Pointer),
                "hold game state until scope and stop read back "+fault);
            if(issue=="stop-receipt")
            {
                Check(match.Poll(5,true,true) && d.StopRequests==1 && d.HeldReceipts==3 &&
                    d.WorldBinding.Root.Value==d.Pointer && !match.Closed,"do not resend stop or drop ownership "+fault);
            }
        }
        else if(fault=="claim-guest-table")
        {
            d.WrongTable=true;
            pending=match.Poll(4,true,false);
            Check(d.Launch!=null && d.DrainAttempts==1 && RootDispatch.Active==null &&
                d.ReadCallbacks().Same(default(NativeCallbackTable)),"swapped lifecycle callback prevents arming");
        }
        else if(fault.EndsWith("-swap",StringComparison.Ordinal))
        {
            d.SwapOnConnect=true;
            pending=match.Poll(4,true,false);
            Check(d.MenuChanged && d.Launch!=null && RootDispatch.Active==null,"lost manager before registration");
        }
        else if(fault=="claim-host-timeout")pending=match.Poll(15002,true,false);
        else if(fault=="claim-guest-start")
        {
            d.World.LostRunGame=true;
            pending=match.Poll(4,true,false);
            Check(d.Launch==null && RootDispatch.Active==null,"no game handoff without deferred start filter");
        }
        else if(fault=="claim-guest-filter")
        {
            d.World.InputFiltered=false;
            pending=match.Poll(4,true,false);
        }
        else if(fault=="claim-host-cancel")pending=match.Poll(4,false,true);
        else
        {
            Check(match.Poll(4,true,false) && RootDispatch.Active!=null && d.Launch.Session==null,
                "replica armed without attaching");
            pending=match.Poll(5,false,false);
        }
        if(pending)pending=match.Poll(15003,true,false);
        Check(!pending && match.Closed && !match.Poll(15004,true,true) && d.Stopped==1 &&
            !duplicate.Active && d.Loads==0 && d.Started==0 && RootDispatch.Active==null && Native.Pins==0,
            "claim failure cannot open a world or leak its transport "+fault);
    }

    // Drive one real guest schedule while the other side supplies a
    // complete authenticated map on its ordinary fenced test boundaries.
    static void GuestTransferFailure(string fault,Driver[] drivers,Room[] rooms,string dir,SessionManifest identity)
    {
        var host=drivers[0];
        var guest=drivers[1];
        host.Tick=host.LocalSteps=0;
        host.Released=true;
        bool preflight=fault=="schedule-guest-preflight-fault";
        bool submitted=!preflight && fault!="schedule-guest-prepare-fault";
        bool inactive=fault=="schedule-guest-inactive-scene";
        bool ui=fault=="schedule-guest-inactive-ui";
        bool marker=fault=="schedule-guest-marker-components" || fault=="schedule-guest-marker-lost-unit";
        bool display=fault.StartsWith("schedule-guest-display-",StringComparison.Ordinal);
        if(display)guest.OpeningTimer=guest.OpeningBar=0;
        bool binding=display || fault=="schedule-guest-bind-drift" || fault=="schedule-guest-bind-lost";
        bool mapSize=fault=="schedule-guest-map-size";
        guest.Released=ui || marker || binding || mapSize;
        guest.LoaderFault=marker || binding || mapSize?fault.Substring("schedule-guest-".Length):ui?"inactive-ui":inactive?"inactive-scene":preflight?"preflight-fault":submitted?"submitted-fault":"prepare-fault";
        Native.Active=host;
        using(var source=new CoopSession(rooms[0],host,dir,identity,14,4))
        {
            var launch=guest.Schedule(rooms[1]);
            var loop=RootDispatch.Active;
            Check(launch.Poll(1,false) && launch.ReadyToAttach,"install isolated guest before transfer");
            var target=launch.Attach(dir,identity);
            Wait(()=>launch.Faulted,()=>{
                Native.Active=host;
                host.CurrentBoundary=RootBoundary.Initialization;
                source.BeforeInitialization();
                host.CurrentBoundary=RootBoundary.Simulation;
                source.Boundary();
                Native.Active=guest;
                loop.Frame();
            });
            Check(guest.Validated>0 && guest.Replica.Sequence==guest.Generation &&
                target.WorldSubmitted==submitted && guest.Loads==(submitted?1:0) &&
                guest.Stopped==1 && loop.Simulations==0 && guest.SceneUpdates==(inactive || ui || marker || binding || mapSize?2:0),
                "guest failure at native submission boundary "+submitted);
            if(preflight || fault=="schedule-guest-submitted-fault")
            {
                var trace=File.ReadAllText(target.TracePath);
                Check(trace.Contains(preflight?"guest-load-not-submitted":"guest-load-retained") &&
                    !trace.Contains("guest-load-submitted") && guest.StartAttempts==0 && guest.NativeMaps==0,
                    "distinguish rejected payload from retained load "+fault);
            }
            if(display)
            {
                bool bar=guest.LoaderFault=="display-bar" || guest.LoaderFault=="display-version";
                var log=File.ReadAllText(target.TracePath);
                Check(guest.OpeningTimerWrites==1 && guest.OpeningBarWrites==(bar?1:0) &&
                    !guest.Replica.ApplyingBaseline && log.Contains("replica-display-failed") &&
                    !log.Contains("replica-display-bound") && !log.Contains("hello-sent"),
                    "stop before hello if a display write would corrupt the new world "+fault);
            }
            if(binding)
            {
                var log=File.ReadAllText(target.TracePath);
                Check(guest.World.Baselines==1 && guest.StartAttempts==0 && !target.Running &&
                    guest.ActorRegistrations==0 && guest.IndexItems==null && guest.OpeningActors==null &&
                    log.Contains("replica-bind-actors") && !log.Contains("replica-actors-applied") &&
                    !log.Contains("local-confirmed") && (guest.LoaderFault!="bind-drift" || log.Contains("guest-actors-drift")),
                    "failed baseline cannot publish the guest's actor table "+fault);
            }
            if(marker)
            {
                var log=File.ReadAllText(target.TracePath);
                Check(guest.StartAttempts==1 && guest.World.Starts==1 && guest.LocalSteps==0 && !target.Running &&
                    !guest.GameQuery && !log.Contains("ready-sent") && !log.Contains("guest-running-marker") &&
                    log.Contains(guest.LoaderFault=="marker-components"?"guest-run-drift":"opening-binding"),
                    "no guest ready after the running marker or an actor changed "+fault);
            }
            if(mapSize)
                Check(guest.LoaderUpdates==1 && guest.NativeMaps==0 && guest.World.Baselines==0 &&
                    guest.StartAttempts==0 && !target.Running && guest.LocalSteps==0 && guest.ActorRegistrations==0,
                    "wrong native map size never reaches actor mapping or starts local simulation");
            if(ui)
                Check(guest.ExtraSceneUpdates==6 && guest.NativeMaps==1 && !guest.SceneQuery &&
                    guest.GameScene && !guest.HudScene && guest.World.Baselines==0 && guest.StartAttempts==0 &&
                    !target.Running && File.ReadAllText(target.TracePath).Contains("game-scene-inactive"),
                    "incomplete UI scene stops after mapping before baseline or activation");
            if(inactive)
                Check(guest.LoaderUpdates==0 && guest.NativeMaps==0 && !target.Running &&
                    File.ReadAllText(target.TracePath).Contains("loader-scene-inactive"),
                    "wrong active scene stops before mapping and records a bounded diagnostic");
            guest.MenuBusy=true;
            Check(launch.Poll(2,true),"hold guest during failed transfer");
            loop.Frame();
            Check(launch.Poll(3,false) && !loop.Closing && !launch.CanRelease &&
                (submitted || guest.World.UnloadSteps==0),"never unload an unrelated scene");
            guest.MenuBusy=false;
            loop.Frame();
            if(submitted)
            {
                Check(launch.Poll(4,false) && !launch.CanRelease && !loop.Closing &&
                    guest.World.UnloadSteps==1 && guest.UnloadUpdates==0,"empty menu cannot release a submitted request");
                if(fault=="schedule-guest-duplicate-unload")
                {
                    guest.UnloadMarkers=2;
                    loop.Frame();
                    guest.UnloadMarkers=1;
                    loop.Frame();
                    Check(!launch.CanRelease && guest.World.UnloadSteps==1 && guest.UnloadUpdates==0 &&
                        !loop.Closing && loop.Simulations==0,"duplicate unload cannot be replayed");
                }
                guest.Unloaded=true;
                guest.World.Removed=guest.Generation;
                loop.Frame();
            }
            Check(launch.Poll(5,false) && launch.CanRelease && loop.Closing &&
                (submitted || !guest.Unloaded && guest.World.UnloadSteps==0),
                "only unsubmitted guest cancels through original idle menu");
            Check(!launch.Poll(6,false) && loop.Simulations==0 && RootDispatch.Active==null &&
                guest.Stopped==1 && guest.World.Starts==(marker?1:0),"failed guest transfer releases schedule once");
            Native.Active=host;
        }
    }

    static void ScheduledFailure(string fault,Driver[] drivers,Room[] rooms,string dir,SessionManifest identity)
    {
        bool host=fault.StartsWith("schedule-host-",StringComparison.Ordinal);
        var d=drivers[host?0:1];
        var room=rooms[host?0:1];
        if(fault=="schedule-guest-prepare-fault" || fault=="schedule-guest-preflight-fault" ||
            fault=="schedule-guest-submitted-fault" ||
            fault=="schedule-guest-duplicate-unload" || fault=="schedule-guest-inactive-scene" || fault=="schedule-guest-inactive-ui" ||
            fault=="schedule-guest-map-size" ||
            fault.StartsWith("schedule-guest-display-",StringComparison.Ordinal) ||
            fault=="schedule-guest-bind-drift" || fault=="schedule-guest-bind-lost" ||
            fault=="schedule-guest-marker-components" || fault=="schedule-guest-marker-lost-unit")
        {
            GuestTransferFailure(fault,drivers,rooms,dir,identity);
            return;
        }
        drivers[host?1:0].Stop();
        Native.Active=d;
        if(fault=="schedule-guest-identity")
        {
            d.World.Binding=drivers[0].WorldBinding;
            DeniedSchedule(()=>NativeReplicaWorld.Create(room,d,d.World,null),"foreign guest binding");
            d.Stop();
            Check(RootDispatch.Active==null && d.Loads==0 && Native.Pins==0,"foreign inventory never registered");
            return;
        }
        if(fault.EndsWith("-filter",StringComparison.Ordinal))
        {
            if(host)d.LostFilter=true;
            else d.World.InputFiltered=false;
            DeniedSchedule(()=>d.Schedule(room),"no input filter");
            Check(d.Launch.Faulted && !d.Launch.Poll(1,true) && d.Stopped==1 && d.Started==0 &&
                d.Loads==0 && RootDispatch.Active==null && Native.Pins==0,"failed registration released");
            return;
        }
        var launch=d.Schedule(room);
        var loop=RootDispatch.Active;
        Check(!launch.ReadyToAttach && loop!=null && d.Started==0 && d.Loads==0,"wait for root readback");
        DeniedSchedule(()=>launch.Attach(dir,identity),"cannot attach ahead of readback");
        if(fault.EndsWith("-drain",StringComparison.Ordinal))
        {
            d.HoldDrain=d.DrainReadback=true;
            var saved=d.ReadCallbacks();
            Check(launch.Poll(1,true) && launch.Poll(2,false) && d.Stopped==1 && RootDispatch.Active==null &&
                d.DrainAttempts==1 && d.ReadCallbacks().Same(saved),"keep callbacks alive through pending retirement");
            Check(launch.Poll(3,false) && d.DrainAttempts==2 && d.ReadCallbacks().Same(saved),
                "require removal readback after reported drain");
            Check(!launch.Poll(4,false) && d.DrainAttempts==3 && d.Stopped==1 && Native.Pins==0 &&
                d.ReadCallbacks().Same(default(NativeCallbackTable)),"retire drained callbacks only once");
            return;
        }
        if(fault.EndsWith("-cancel",StringComparison.Ordinal))
        {
            Check(launch.Poll(1,true) && !launch.Poll(2,false) && !launch.Poll(3,true) &&
                Native.Pins==0 && RootDispatch.Active==null && d.Stopped==1 && d.Started==0 &&
                d.Loads==0,"registration cancellation needs no scene");
            return;
        }
        Check(launch.Poll(1,false) && launch.ReadyToAttach,"installed roots");
        var session=launch.Attach(dir,identity);
        DeniedSchedule(()=>launch.Attach(dir,identity),"duplicate attachment");
        if(fault.EndsWith("-waiting",StringComparison.Ordinal))
        {
            loop.Frame();
            Check(!session.WorldSubmitted && !launch.CanRelease && loop.Simulations==0,
                "no world and no automatic release while waiting for the party "+fault);
            d.MenuBusy=d.FailStop=true;
            if(host)DeniedSchedule(()=>launch.Poll(2,true),"failed stop leaves the host schedule held");
            else Check(launch.Poll(2,true),"guest waits for initialization to stop");
            loop.Frame();
            Check(launch.Poll(3,false) && d.Stopped==1 && !loop.Closing && !launch.CanRelease &&
                !d.Unloaded && loop.Simulations==0,"retry stop without retiring a busy menu "+fault);
            d.MenuBusy=false;
            d.MenuChanged=true;
            loop.Frame();
            Check(launch.Poll(4,false) && !loop.Closing && !launch.CanRelease,
                "foreign manager cannot stand in for an idle origin "+fault);
            d.MenuChanged=false;
            loop.Frame();
            Check(launch.Poll(5,false) && launch.CanRelease && loop.Closing && !d.Unloaded,
                "cancel verified in original vacant menu "+fault);
            Check(!launch.Poll(6,false) && loop.Simulations==0 && d.Loads==0 && d.Started==0 &&
                d.Stopped==1 && RootDispatch.Active==null && Native.Pins==0,
                "waiting room released without a fake world unload "+fault);
            return;
        }
        if(fault.EndsWith("-drop",StringComparison.Ordinal))
        {
            loop.Frame();
            rooms[host?1:0].Dispose();
            Wait(()=>launch.Faulted,()=>{
                try {loop.Frame();}
                catch(IOException){if(!launch.Faulted)throw;}
            });
            Check(!session.WorldSubmitted && d.Started==0 && d.Loads==0 && !d.Unloaded &&
                loop.Simulations==0 && d.Stopped==1,"disconnect before world transfer "+fault);
            Check(File.ReadAllText(session.TracePath).Contains("launch-party-lost"),
                "disconnect during polling or final receipt is reported as party loss "+fault);
            bool held=launch.Poll(2,true);
            for(int k=3;held && k<9;++k){loop.Frame();held=launch.Poll(k,false);}
            Check(!held && !d.Unloaded && RootDispatch.Active==null && d.Stopped==1 && Native.Pins==0,
                "disconnect releases verified menu for another room "+fault);
            return;
        }
        if(fault=="schedule-host-attach")
        {
            var other=room.Selection.Freeze();
            other.Revision++;
            Check(!launch.Armed(false,room.Selection) && !launch.Armed(true,other),"role and revision must match");
        }
        else if(fault=="schedule-host-drift")
        {
            rooms[1].ReportGuestFrame(14,4);
            Wait(()=>room.ConfirmedFrames(14,4)==room.PartyRoster,()=>{rooms[1].Tick();room.Tick();});
            d.GameScene=d.HudScene=d.LeftLoader=true;
            d.Released=d.DriftAtDrain=true;
            loop.Frame();
            Check(d.Started==1 && loop.Simulations==0 && d.Frozen,"synchronous generation holds first step");
            DeniedSchedule(loop.Frame,"revision drift during job drain");
            Check(File.ReadAllText(session.TracePath).Contains("host-revision-drift") &&
                d.Captures==0 && d.Loads==0,"no capture after revision drift");
        }
        else
        {
            if(host){d.LostFilter=true;DeniedSchedule(loop.Frame,"lost host input filter");}
            else {d.World.InputFiltered=false;loop.Frame();d.World.InputFiltered=true;}
            Check(launch.Faulted && d.Started==0 && d.Loads==0,"filter loss fails closed");
        }
        // An unrelated scene transition is not proof of an idle menu.
        d.MenuBusy=true;
        Check(launch.Poll(2,true) && loop.Simulations==0,"remain frozen during teardown");
        d.Unloaded=true;
        if(!host)d.World.Removed=d.World.SequenceNumber;
        loop.Frame();
        Check(launch.Poll(3,false) && !launch.Poll(4,false) && d.Stopped==1 && Native.Pins==0 &&
            RootDispatch.Active==null,"release after unload");
    }

    internal sealed partial class Driver
    {
        internal NativeLaunch Launch;
        internal NativeMatch Match;
        NativeCallbackTable callbacks;
        internal bool WrongTable,WrongSite,HoldDrain,DrainReadback;
        internal int Installs;
        internal bool FailMappingInstall,DropManagedDuringInstall;
        internal int DrainAttempts,NativeConfirms,NativeMaps;

        // The fake engine supplies source slots only. Production code owns
        // registration, signature checks, dispatch, readback and retirement.
        readonly NativeProducerSlot[] sources=new NativeProducerSlot[8];
        bool Connected {get{return Launch!=null && Launch.Game is NativeMapWorld;}}
        internal static bool UseLocalHooks=false;
        NativeLocalHooks local;
        internal int SourceCount
        {
            get
            {
                if(local==null)return Installs;
                var state=local.Read();
                return Enumerable.Range(0,8).Count(i=>!state.At((NativeHookPoint)i).Empty);
            }
        }
        public NativeProducerSlot ReadHook(NativeHookPoint point)
        {
            return local==null?sources[(int)point]:local.Read().At(point);
        }

        public bool IsHost {get{return Host;}}
        public bool IsStopped {get{return Stopped!=0;}}
        public bool UnloadRequested {get{return !Host && World.UnloadSteps!=0;}}
        public NativeLocalHooks Receiver {get;private set;}
        public void Connect(NativeLocalHooks endpoint)
        {
            if(local!=null || endpoint==null || !endpoint.For(Host,WorldBinding))
                throw new Exception("wrong local registration");
            local=Receiver=endpoint;
        }
        void INativeLocalGame.Stop()
        {
            if(++StopRequests!=1)throw new Exception("replayed local stop");
            Stop();
        }
        internal bool ShiftRole,HoldRelease;
        internal static void CheckLocalOwnership(bool host)
        {
            var d=new Driver(host,true,host?0UL:1UL<<40);
            using(var binding=d.WorldBinding)
            {
                DeniedSchedule(()=>new NativeLocalGame(!host,binding,d),"refuse wrong local role");
                var port=new NativeLocalGame(host,binding,d).Port();
                port.Bind(host,binding,null);
                port.ConnectLocal();
                if(port.OwnsWorld || !port.DecoderVerified || port.CaptureContractVerified!=host)
                    throw new Exception("inactive local game owns simulation");
                d.DecoderVerified=false;
                if(port.DecoderVerified || port.CaptureContractVerified)throw new Exception("missing decoder proof");
                d.DecoderVerified=true;
                d.CaptureContractVerified=false;
                if(port.CaptureContractVerified)throw new Exception("missing capture proof");
                d.WrongSite=true;
                if(port.DecoderVerified || port.OwnsWorld)throw new Exception("unverified original input");
                d.WrongSite=false;
                d.ShiftRole=true;
                DeniedSchedule(()=>{bool ready=port.DecoderVerified;if(ready)throw new Exception("drift accepted");},
                    "stop after local owner changes during state read");
                d.ShiftRole=false;
                d.Host=host;
                d.HoldRelease=true;
                if(port.StopUnclaimed() || d.Receiver==null || d.DrainAttempts!=1 || d.StopRequests!=1)
                    throw new Exception("local release not yet observed");
                d.Receiver=null;
                if(!port.StopUnclaimed() || d.DrainAttempts!=1 || d.StopRequests!=1)
                    throw new Exception("local release repeated");
            }
            if(Native.Pins!=0)throw new Exception("lost unarmed local game binding");
        }
        public bool InspectInstalled(out NativeSites sites)
        {
            Native.Active=this;
            if(Match!=null && Match.Launch!=null && Launch==null)BindLaunch(Match.Launch,true);
            sites=ReadSites();
            if(WrongSite)sites.Input=(IntPtr)973;
            bool filtered=InputIntercepted;
            if(ShiftRole)Host=!Host;
            return filtered;
        }

        public bool Release(NativeLocalHooks endpoint)
        {
            if(endpoint!=Receiver || local!=Receiver)throw new Exception("wrong local drain");
            DrainBlocked=local.Confirm(Generation,Pointer,(IntPtr)972,(IntPtr)(Host?972:12),(IntPtr)1,8)==0;
            if(!Disconnect(Match==null?null:Match.Launch))return false;
            if(!HoldRelease)Receiver=null;
            return true;
        }

        internal void CheckBeforeHooks()
        {
            if(!UseLocalHooks)return;
            if(local==null || SourceCount!=0 || local.For(!Host,WorldBinding) ||
                local.Confirm(Generation,Pointer,(IntPtr)972,(IntPtr)972,(IntPtr)1,8)!=0 ||
                local.Dispatch(NativeHookPoint.BeforeRunGame,Generation,Pointer,(IntPtr)2905,(IntPtr)9)!=0)
                throw new Exception("premature local hooks");
            DeniedSchedule(()=>local.Activate(ReadSites()),"no activation before local subscriptions");
            DeniedSchedule(()=>local.Disconnect(Generation+1,Pointer),"no foreign local hook release");
        }

        internal bool CheckAfterHooks()
        {
            return !UseLocalHooks || local!=null && Receiver==null && !local.Active && SourceCount==0 && DrainAttempts==2 &&
                StopRequests==1 && exports.All(x=>x==null) && producers==null &&
                Installs==0 && NativeConfirms>0 && (Host || NativeMaps==1) &&
                local.Confirm(Generation,Pointer,(IntPtr)972,(IntPtr)972,(IntPtr)1,8)==0 &&
                local.Mapped(Generation,Pointer,(IntPtr)2902,(IntPtr)9,(IntPtr)1,8)==0;
        }
        NativeProducers producers;
        readonly Delegate[] exports=new Delegate[5];
        internal string GameStateIssue;
        internal int HeldReceipts,StopRequests;
        internal NativeGamePort CreateGamePort()
        {
            if(UseLocalHooks)throw new Exception("local game cannot depend on fixture state ABI");
            exports[3]=new NativeGamePort.Inspect(GameState);
            exports[4]=new NativeGamePort.Control(Control);
            return new NativeGamePort(Host,WorldBinding,this,Producers,
                (NativeGamePort.Inspect)InvokeExport(exports[3]),(NativeGamePort.Control)InvokeExport(exports[4]));
        }

        int GameState(int schema,int bytes,out NativeGameState state)
        {
            state=default(NativeGameState);
            if(schema!=1 || bytes!=40)return -1;
            try
            {
                Native.Active=this;
                state.Schema=1;state.Generation=Generation;state.RawSequence=RawSequence;
                state.Host=Host?1:0;state.World=Pointer;
                if(Enabled && Stopped==0)state.Flags|=NativeGameFlags.Available;
                if(DecoderVerified)state.Flags|=NativeGameFlags.DecoderVerified;
                if(CaptureContractVerified)state.Flags|=NativeGameFlags.CaptureVerified;
                if(Unloaded)state.Flags|=NativeGameFlags.Unloaded;
                else if(Bound)state.Flags|=NativeGameFlags.OwnsWorld;
                if(!Host)
                {
                    if(Unloaded && ConfirmedUnload(Generation))state.Flags|=NativeGameFlags.ConfirmedUnload;
                    if(World.UnloadSteps!=0)state.Flags|=NativeGameFlags.UnloadRequested;
                    if(RecoveryInitialization)state.Flags|=NativeGameFlags.RecoveryInitialization;
                    if(NoPendingPlayerLoopWrites)state.Flags|=NativeGameFlags.NoPendingLoopWrites;
                }
                if(Stopped!=0)state.Flags|=NativeGameFlags.Stopped;
                if(GameStateIssue=="stop-receipt" && Stopped==0)return 1;
                if(GameStateIssue=="generation")++state.Generation;
                if(GameStateIssue=="role")state.Host=1-state.Host;
                if(GameStateIssue=="closed")state.Flags|=NativeGameFlags.Unloaded;
                if(GameStateIssue=="stop-receipt")
                {
                    state.Flags&=~NativeGameFlags.Stopped;
                    if(++HeldReceipts<3)return 1;
                }
                GameStateIssue=null;
                return 1;
            }
            catch{return -1;}
        }

        int Control(int schema,NativeGamePort.Operation operation,ulong generation,IntPtr world)
        {
            if(schema!=1 || generation!=Generation || world!=Pointer)return -1;
            try
            {
                if(operation==NativeGamePort.Operation.Stop)
                {
                    if(++StopRequests!=1)return -1;
                    Stop();
                }
                else if(operation==NativeGamePort.Operation.RequestUnload && !Host && Stopped==1)RequestUnload();
                else return -1;
                return 1;
            }
            catch{return -1;}
        }
        internal string SlotFault;
        internal bool DrainBlocked;
        public NativeProducers Producers
        {
            get
            {
                if(producers!=null)return producers;
                exports[0]=new NativeProducers.Inspect(Inspect);
                exports[1]=new NativeProducers.Attach(Attach);
                exports[2]=new NativeProducers.Detach(Detach);
                producers=new NativeProducers((NativeProducers.Inspect)InvokeExport(exports[0]),
                    (NativeProducers.Attach)InvokeExport(exports[1]),(NativeProducers.Detach)InvokeExport(exports[2]));
                return producers;
            }
        }
        static Delegate InvokeExport(Delegate export)
        {
            return Bridge(export.GetType(),Marshal.GetFunctionPointerForDelegate(export),"Fixture"+export.GetType().Name);
        }
        int Inspect(int schema,int bytes,out NativeProducerState state)
        {
            state=default(NativeProducerState);
            if(schema!=1 || bytes!=408)return -1;
            try
            {
                state.Schema=1;
                state.InputFiltered=InputIntercepted?1:0;
                state.Sites=ReadSites();
                state.RunGame=sources[0];state.Managed=sources[1];state.Unmanaged=sources[2];
                state.Pickables=sources[3];state.Mapped=sources[4];state.Prepared=sources[5];
                state.Finished=sources[6];state.Confirm=sources[7];
                return 1;
            }
            catch{return -1;}
        }
        int Attach(int schema,int bytes,ref NativeProducerSlot slot)
        {
            if(schema!=1 || bytes!=40 || slot.Generation!=Generation || slot.World!=Pointer ||
                slot.Address==IntPtr.Zero || slot.Method==IntPtr.Zero)return -1;
            try {Subscribe(slot);return 1;}
            catch{return -1;}
        }
        int Detach(int schema,ulong generation,IntPtr world)
        {
            if(schema!=1 || generation!=Generation || world!=Pointer)return -1;
            try
            {
                if(SlotFault==null && !sources[7].Empty && Installs==(Host?1:8))
                {
                    var confirm=(NativeCallbacks.Command)TestNativeDelivery(NativeHookPoint.Confirm);
                    DrainBlocked=confirm(Generation,Pointer,sources[7].Method,(IntPtr)(Host?972:12),IntPtr.Zero,0)==0;
                }
                return Disconnect(Match.Launch)?1:0;
            }
            catch{return -1;}
        }
        void Subscribe(NativeProducerSlot listener)
        {
            var owner=Match.Launch;
            var point=listener.Point;
            if(RootDispatch.Active!=null || !WorldBinding.Matches() || Started!=0 || Loads!=0 ||
                owner.Game.WorldBinding!=WorldBinding || owner.WorldSequence!=Generation || Stopped!=0)
                throw new Exception("registration outside a clean handoff");
            if(Installs==0)BindLaunch(owner,true);
            if(owner!=Launch || owner.CallbacksInstalled || !ReadHook(point).Empty ||
                (Host?point!=NativeHookPoint.Confirm || Installs!=0:(int)point!=Installs))
                throw new Exception("invalid installer phase");
            sources[(int)point]=listener;
            ++Installs;
            if(SwapOnConnect)MenuChanged=true;
            if(point==NativeHookPoint.AfterNavigations)
            {
                if(FailMappingInstall)throw new InvalidOperationException("mapping attachment interrupted");
                if(DropManagedDuringInstall)sources[(int)NativeHookPoint.BeforeManaged]=default(NativeProducerSlot);
                if(SlotFault=="world")sources[4].World=(IntPtr)90;
                if(SlotFault=="generation")++sources[4].Generation;
                if(SlotFault=="entry")sources[4].Address=owner.Callbacks.Table.Mapped;
                if(SlotFault=="size")++sources[4].ArgumentBytes;
                if(SlotFault=="empty")sources[4].Address=IntPtr.Zero;
            }
            if(WrongTable && point==NativeHookPoint.AfterPrepare)
                sources[(int)NativeHookPoint.AfterNavigations]=listener;
        }
        public NativeCallbackTable ReadCallbacks(){return Connected?Launch.Game.ReadCallbacks():callbacks;}
        public bool Disconnect(NativeLaunch owner)
        {
            if(owner!=Launch || RootDispatch.Active!=null || Stopped!=1 ||
                (Connected && WorldBinding.Root.Value!=Pointer))
                throw new Exception("callbacks disconnected before schedule retirement");
            ++DrainAttempts;
            if(HoldDrain){HoldDrain=false;return false;}
            if(DrainReadback){DrainReadback=false;return true;}
            Array.Clear(calls,0,calls.Length);
            Array.Clear(sources,0,sources.Length);
            callbacks=default(NativeCallbackTable);
            return true;
        }

        // Exercise the C calling convention, including the reverse transition.
        // Marshal.GetDelegateForFunctionPointer on a managed thunk can just
        // return the original delegate. Use only our own fixture's live slot.
        readonly Delegate[] calls=new Delegate[8];
        internal Delegate TestNativeDelivery(NativeHookPoint point)
        {
            if(local!=null)throw new Exception("local producer escaped to synthetic ABI");
            var listener=ReadHook(point);
            if(listener.Empty || listener.World!=Pointer || listener.Generation!=Generation ||
                listener.Point!=point || listener.Address==IntPtr.Zero)
                throw new Exception("unbound test producer");
            int index=(int)point;
            if(calls[index]!=null)return calls[index];
            Type signature=point==NativeHookPoint.Confirm?typeof(NativeCallbacks.Command):
                point==NativeHookPoint.BeforeUnmanaged?typeof(NativeCallbacks.Update):
                point==NativeHookPoint.AfterNavigations?typeof(NativeCallbacks.Mapping):typeof(NativeCallbacks.Dispatch);
            return calls[index]=Bridge(signature,listener.Address,"Synthetic"+point);
        }
        static Delegate Bridge(Type signature,IntPtr address,string name)
        {
            var parameters=signature.GetMethod("Invoke").GetParameters().Select(p=>p.ParameterType).ToArray();
            var bridge=new DynamicMethod(name,typeof(int),parameters);
            var il=bridge.GetILGenerator();
            for(short i=0;i<parameters.Length;i++)il.Emit(OpCodes.Ldarg,i);
            il.Emit(OpCodes.Ldc_I8,address.ToInt64());
            il.Emit(OpCodes.Conv_I);
            il.EmitCalli(OpCodes.Calli,CallingConvention.Cdecl,typeof(int),parameters);
            il.Emit(OpCodes.Ret);
            return bridge.CreateDelegate(signature);
        }

        bool CallSite(NativeHookPoint point,IntPtr world,IntPtr method,IntPtr instance,IntPtr address)
        {
            if(local!=null)return local.Dispatch(point,Generation,world,method,instance)==1;
            var call=Connected?(NativeCallbacks.Dispatch)TestNativeDelivery(point):Dispatch(address);
            return call(Generation,world,method,instance)==1;
        }
        static NativeCallbacks.Dispatch Dispatch(IntPtr address)
        {
            return (NativeCallbacks.Dispatch)Marshal.GetDelegateForFunctionPointer(address,typeof(NativeCallbacks.Dispatch));
        }
        internal bool Managed(IntPtr world,IntPtr component)
        {
            return CallSite(NativeHookPoint.BeforeManaged,world,callbacks.Sites.Managed,component,callbacks.Managed);
        }
        internal unsafe bool Unmanaged(IntPtr world,IntPtr handle)
        {
            long value=(long)handle;
            var call=local!=null?new NativeCallbacks.Update(local.Update):
                Connected?(NativeCallbacks.Update)TestNativeDelivery(NativeHookPoint.BeforeUnmanaged):
                (NativeCallbacks.Update)Marshal.GetDelegateForFunctionPointer(callbacks.Unmanaged,typeof(NativeCallbacks.Update));
            if(call(Generation,world,callbacks.Sites.Managed,IntPtr.Zero,0)!=0)throw new Exception("wrong system site");
            return call(Generation,world,callbacks.Sites.Unmanaged,(IntPtr)(&value),sizeof(long))==1;
        }

        internal unsafe bool ConfirmOriginal(IntPtr producer)
        {
            long entity=703;
            var site=callbacks.Sites.Input;
            var call=local!=null?new NativeCallbacks.Command(local.Confirm):
                Connected?(NativeCallbacks.Command)TestNativeDelivery(NativeHookPoint.Confirm):
                (NativeCallbacks.Command)Marshal.GetDelegateForFunctionPointer(callbacks.Confirm,typeof(NativeCallbacks.Command));
            if(call(Generation+1,Pointer,site,producer,IntPtr.Zero,0)!=0 ||
                call(Generation,(IntPtr)90,site,producer,IntPtr.Zero,0)!=0 ||
                call(Generation,Pointer,IntPtr.Zero,producer,IntPtr.Zero,0)!=0)
                throw new Exception("stale command callback");
            if(call(Generation,Pointer,site,IntPtr.Zero,(IntPtr)(&entity),0)!=0 ||
                call(Generation,Pointer,site,(IntPtr)(Host?971:11),(IntPtr)(&entity),0)!=0 ||
                call(Generation,Pointer,site,(IntPtr)(Host?973:13),(IntPtr)(&entity),0)!=0 ||
                Launch.Faulted || CommandRetired)throw new Exception("wrong input producer reached command data");
            ++NativeConfirms;
            return call(Generation,Pointer,site,producer,(IntPtr)(&entity),sizeof(long))==1;
        }

        unsafe void MapLoaded(IntPtr loader,IntPtr map)
        {
            long mapping=(long)map;
            var site=callbacks.Sites.Mapped;
            var call=local!=null?new NativeCallbacks.Mapping(local.Mapped):
                Connected?(NativeCallbacks.Mapping)TestNativeDelivery(NativeHookPoint.AfterNavigations):
                (NativeCallbacks.Mapping)Marshal.GetDelegateForFunctionPointer(callbacks.Mapped,typeof(NativeCallbacks.Mapping));
            if(call(Generation+1,Pointer,site,loader,IntPtr.Zero,0)!=0 || call(Generation,(IntPtr)90,site,loader,IntPtr.Zero,0)!=0 ||
                call(Generation,Pointer,callbacks.Sites.Prepared,loader,IntPtr.Zero,0)!=0 ||
                call(Generation,Pointer,site,loader,(IntPtr)(&mapping),LoaderFault=="map-size"?1:sizeof(long))!=1)
                throw new Exception("rejected loader mapping");
            ++NativeMaps;
        }
        internal string LoaderFault;
        internal NativeLoader TestLoader;
        internal int LoaderUpdates,SceneUpdates,Stream,ExtraSceneUpdates,ActivationWait;
        internal long GameSceneId=113,HudSceneId=114;
        internal bool SceneQuery,GameScene,HudScene,LeftLoader,QueryUnload,ParallelHud;
        internal int SceneCount(string name)
        {
            if(CurrentBoundary!=RootBoundary.Initialization || !Host && LocalSteps!=0 || SceneQuery)
                throw new Exception("scene counts outside guest load");
            if(name.EndsWith(".LoadSceneData"))return Stream==1 || Stream==3 || Stream==7?(LoaderFault=="transition-overlap"?2:1):0;
            if(name.EndsWith(".UnloadSceneData"))return Stream==5 || Stream==7?1:0;
            if(name.EndsWith(".LoadSceneInProgress"))return Stream==2 || Stream==4 || Stream==8 || Stream==9?1:0;
            if(name.EndsWith(".UnloadSceneInProgress"))return Stream==6 || Stream==8?1:0;
            throw new Exception("unknown scene operation");
        }
        internal void UpdateScene(IntPtr system)
        {
            if(Host || CurrentBoundary!=RootBoundary.Initialization || LocalSteps!=0 ||
                SceneQuery || (Stream==0?SceneUpdates>=2 || LoaderUpdates>0:
                    SceneUpdates!=2 || LoaderUpdates==0 || World.Starts!=0 || World.Baselines!=0 || !World.State[15]))
                throw new Exception("unfenced or repeated scene update");
            var window=Launch==null?TestLoader:Launch.Loader;
            Func<IntPtr,IntPtr,bool> filter=Launch==null?(Func<IntPtr,IntPtr,bool>)window.Admit:Managed;
            if(LoaderFault=="scene-no-hook")return;
            if(filter(Pointer,(IntPtr)956) || Launch!=null && Launch.BeforeReplicaUnmanaged(Pointer,system))
                throw new Exception("game processor escaped in scene window");
            if(!filter(Pointer,system))return;
            if(LoaderFault=="scene-event")window.AfterPrepareSystems(system);
            if(LoaderFault=="scene-nested" && filter(Pointer,system))throw new Exception("nested scene update");
            if(Stream!=0)
            {
                ++ExtraSceneUpdates;
                if(Stream==7){Stream=8;return;}
                if(Stream==8){LeftLoader=true;Stream=9;return;}
                if(Stream==9){HudScene=true;Stream=0;return;}
                if(Stream%2==1){++Stream;return;}
                if(Stream==2)GameScene=true;
                if(Stream==4)HudScene=LoaderFault!="inactive-ui";
                if(Stream==6)LeftLoader=true;
                Stream=0;
                return;
            }
            ++SceneUpdates;
        }
        internal void UpdateLoader(IntPtr loader)
        {
            if(Host || CurrentBoundary!=RootBoundary.Initialization || LocalSteps!=0 || SceneUpdates!=2 || Stream!=0)
                throw new Exception("unfenced loader");
            var window=Launch==null?TestLoader:Launch.Loader;
            Func<IntPtr,IntPtr,bool> filter=Launch==null?(Func<IntPtr,IntPtr,bool>)window.Admit:Managed;
            if(LoaderFault=="no-hook")return;
            if(filter(Pointer,(IntPtr)2) || Launch!=null && Launch.BeforeReplicaUnmanaged(Pointer,loader))
                throw new Exception("guest system escaped loader window");
            if(!filter(LoaderFault=="wrong-world"?IntPtr.Zero:Pointer,loader))return;
            ++LoaderUpdates;
            if(Launch!=null)++World.LoadSteps;
            if(LoaderFault=="nested" && filter(Pointer,loader))throw new Exception("nested loader");
            if(!Released)return;
            if(Launch==null || LoaderUpdates==1)
            {
                if(Launch==null)
                {
                    window.BeforeLoadPickableResources(loader);
                    if(LoaderFault=="swap-seed")LoaderFault="wrong-seed";
                    window.AfterLoadNavigations(LoaderFault=="sender"?(IntPtr)3:loader,
                        LoaderFault=="map"?IntPtr.Zero:(IntPtr)700);
                    window.AfterPrepareSystems(loader);
                }
                else
                {
                    if(!CallSite(NativeHookPoint.BeforePickables,Pointer,callbacks.Sites.Pickables,loader,callbacks.Pickables))throw new Exception("no pickables");
                    MapLoaded(loader,(IntPtr)700);
                    if(!CallSite(NativeHookPoint.AfterPrepare,Pointer,callbacks.Sites.Prepared,loader,callbacks.Prepared))throw new Exception("not prepared");
                    Stream=1;
                    if(!World.State[9] || World.State[10] || !World.State[15] || World.State[2] || World.State[8] ||
                        World.Systems.Any(Replica.AllowUpdate))
                        throw new Exception("unavailable or unfenced loader continuation");
                    return;
                }
            }
            if(Launch!=null && LoaderUpdates==2)
            {
                if(!GameScene || !World.State[15])throw new Exception("world scene incomplete");
                if(!ParallelHud)Stream=5;
                return;
            }
            if(Launch!=null && (LoaderUpdates!=3 || !ParallelHud && !LeftLoader || !World.State[9] || World.State[10]))
                throw new Exception("lost active loader before WorldLoadingFinished");
            if(Launch==null)
            {
                window.AfterWorldLoadingFinished(loader);
                GameScene=LeftLoader=true;
                HudScene=LoaderFault!="delayed-ui";
            }
            else if(!CallSite(NativeHookPoint.AfterWorldLoaded,Pointer,callbacks.Sites.Finished,loader,callbacks.Finished))throw new Exception("not finished");
            if(Launch!=null && Launch.Game is NativeMapWorld)
            {
                // The fake ECS now supplies loaded objects as part of map
                // construction. The mod's real binder owns publication.
                Frozen=true;
                if(OpeningBuilding)AddOpeningBuilding();
            }
            if(Launch!=null)Stream=ParallelHud?7:3;
            else if(LoaderFault.StartsWith("transition-",StringComparison.Ordinal))Stream=LoaderFault=="transition-unowned"?2:1;
            if(AdmitRunGame(Pointer,loader))throw new Exception("native start escaped while still loading");
        }
        internal int StartAttempts,RunMarker,MarkerOrder;
        bool AdmitRunGame(IntPtr world,IntPtr loader)
        {
            return Launch==null?TestLoader.AdmitStart(world,loader):CallSite(NativeHookPoint.BeforeRunGame,world,callbacks.Sites.RunGame,loader,callbacks.RunGame);
        }
        internal void RunGame(IntPtr loader)
        {
            if(Host || CurrentBoundary!=RootBoundary.Simulation ||
                !(Launch==null?World.BoundToHost:Launch.Game.ReplicaHooks.BoundToHost) || World.Starts!=0 ||
                LocalSteps!=0 || ++StartAttempts!=1)throw new Exception("premature or repeated world start");
            if(Launch!=null && (!GameScene || !HudScene || !LeftLoader || Stream!=0 || ExtraSceneUpdates!=(ParallelHud?5:6) ||
                World.State[15]))throw new Exception("game started before world and UI scenes");
            if(LoaderFault=="run-missing")return;
            if(!AdmitRunGame(LoaderFault=="run-origin"?IntPtr.Zero:Pointer,loader))return;
            if(LoaderFault=="run-nested")
            {
                if(AdmitRunGame(Pointer,loader))throw new Exception("recursive start");
                return;
            }
            ++World.Starts;
            if(Launch!=null || LoaderFault.StartsWith("run-marker-",StringComparison.Ordinal))
            {
                RunMarker=LoaderFault=="run-marker-duplicate"?2:1;
                if(LoaderFault!="run-marker-foreign")++MarkerOrder;
                Version+=LoaderFault=="run-marker-extra"?2:1;
                if(LoaderFault=="marker-lost-unit")OpeningFault="gone";
            }
        }
        internal int PauseInputFrame=-1;
        internal bool NoHud;
        int hudFrame=-1;
        internal void PausedHud()
        {
            if(!Host || !Paused || NoHud || Launch==null || Launch.InHostStep || !Launch.Session.Running ||
                Launch.Session.AligningPause || CurrentBoundary!=RootBoundary.Simulation || Frames==hudFrame ||
                Launch.InsideHostInput || Launch.ConsumeConfirmed(Pointer,9999,UiRevision,(IntPtr)703,null,null,false,
                    true,(IntPtr)972)!=NativeLaunch.Confirmation.Suppressed)
                throw new Exception("invalid host HUD window");
            hudFrame=Frames;
            ++UiRefreshes;
        }
        internal bool NoRawInput;
        internal void PausedUpdate(int id)
        {
            if(!Host || !Paused || Launch==null || Launch.InHostStep || !Launch.Session.Running ||
                Launch.Session.AligningPause || CurrentBoundary!=RootBoundary.Simulation || NoRawInput ||
                id!=971+InputCalls%3 || (id==971 && PauseInputFrame==Frames))
                throw new Exception("wrong original host pause window");
            ++InputCalls;
            PauseInputFrame=Frames;
            if(id!=972 || !ProducerEvent.HasValue)return;
            var value=ProducerEvent.Value;
            ProducerEvent=null;
            Producing=true;
            try {Accepted=Confirm(value);}
            finally {Producing=false;}
        }
        internal ulong HudBoundary;
        internal int UiRefreshes;
        internal int InputCalls;
        internal NativeInput? ProducerEvent;
        internal int MatrixCount;
        internal ulong MatrixBoundary;
        internal int Frames;
        internal NativeLaunch Schedule(Room room)
        {
            Tick=LocalSteps=0;
            Native.Active=this;
            if(!Host)World.Binding=WorldBinding;
            Launch=Host?new NativeLaunch(room,this,null,s=>Console.WriteLine(s)):
                NativeReplicaWorld.Create(room,this,World,s=>Console.WriteLine(s));
            BindLaunch(Launch);
            Launch.Arm();
            return Launch;
        }

        internal void BindLaunch(NativeLaunch value,bool staged=false)
        {
            Launch=value;
            var callbacks=value.Callbacks.Table;
            if(callbacks.Generation!=Generation || callbacks.Confirm==IntPtr.Zero ||
                Host!=(callbacks.Managed==IntPtr.Zero) || Host!=(callbacks.RunGame==IntPtr.Zero))
                throw new Exception("wrong callback table");
            if(callbacks.Sites.Input!=(IntPtr)972 || callbacks.Sites.EntityBytes!=sizeof(long) ||
                callbacks.Sites.MapBytes!=(Host?0:sizeof(long)) || callbacks.Sites.HandleBytes!=(Host?0:sizeof(long)) || !Host &&
                (callbacks.Sites.Managed!=(IntPtr)957 || callbacks.Sites.Unmanaged!=(IntPtr)2900 ||
                callbacks.Sites.Mapped!=(IntPtr)2902 || callbacks.Sites.RunGame!=(IntPtr)2905))
                throw new Exception("missing original method identity");
            this.callbacks=staged?new NativeCallbackTable{Generation=Generation,Sites=ReadSites()}:callbacks;
            if(!Host)
            {
                Replica=Launch.Replica;
                World.Launch=Launch;
                World.Add(8,false,"DNO.Main","Systems.DamageSystem",true);
                World.Add(9,true,"DNO.Main","Systems.GameWorldLoaderSystem",true);
                World.Add(10,true,"DNO.Main","Systems.GameWorldLoaderSystem",true);
                World.Add(7,true,"Unity.Entities","Unity.Entities.PresentationSystemGroup",true);
                World.Add(14,true,"DNO.Main","Systems.GameWorldUnloaderSystem",true);
                World.Add(15,true,"DNO.Main","Systems.SceneLoadingSystem",true);
                World.Add(16,true,"DNO.Main","Systems.GameStateSystems.UIUpdateHandler",true);
                World.Add(13,true,"DNO.Main","Systems.ObjectSelectionSystem",true);
                World.Add(11,true,"DNO.Main","Systems.InputSystems.PlayerInputSystem",true);
                World.Add(12,true,"DNO.Main","Systems.GameStateSystems.UIInputHandler",true);
                World.Fenced=()=>Launch.CurrentBoundary!=RootBoundary.None;
            }
        }

        bool Scheduled(bool cancel)
        {
            return Match!=null?Match.Poll(++Frames,true,cancel):Launch.Poll(++Frames,cancel);
        }

        internal void Frame()
        {
            Native.Active=this;
            if(!Scheduled(false) || Launch.Faulted)throw new Exception("lost schedule");
            RootDispatch.Active.Frame();
            if(Launch.Faulted)throw new Exception("launch failure: "+File.ReadAllText(Launch.Session.TracePath)
                .Split('\n').LastOrDefault(row=>row.Contains("\"action\":\"failure\"")));
            if(Launch.SimulatedSteps!=LocalSteps || Launch.CurrentBoundary!=RootBoundary.None)
                throw new Exception("incorrect completed steps");
            if(!Host && (Launch.BeforeReplicaManaged(Pointer,(IntPtr)1) || Launch.BeforeReplicaUnmanaged(Pointer,(IntPtr)3)))
                throw new Exception("update outside guest presentation");
            if(!Host && (RootDispatch.Active.Simulations!=0 || RootDispatch.Active.Initializations!=0))
                throw new Exception("guest entered original gameplay root");
            if(!Host && Launch.Session.Running && (World.State[9] || World.State[10] || World.State[15] || LoaderUpdates!=3 ||
                World.State[2] || World.State[4] || World.State[8] ||
                World.State[5] || World.UnmanagedWrites!=2 || !World.State[14] ||
                Replica.AllowUpdate(World.Systems.Single(s=>s.Handle==14))))throw new Exception("unprotected guest systems");
        }

        internal int UnloadMarkers,UnloadUpdates;
        internal void UpdateUnload(IntPtr system)
        {
            if(Host || Stopped!=1 || World.UnloadSteps!=1 || !World.State[14] || LocalSteps!=0 ||
                !Launch.ClosingSubmittedGuest || UnloadUpdates>1 || UnloadMarkers!=1-UnloadUpdates ||
                Unmanaged(Pointer,(IntPtr)8) || Managed(Pointer,(IntPtr)956) ||
                CallSite(NativeHookPoint.BeforeRunGame,Pointer,callbacks.Sites.RunGame,(IntPtr)956,callbacks.RunGame) ||
                !Managed(Pointer,system) ||
                Managed(Pointer,(IntPtr)971))
                throw new Exception("unsafe native unload step");
            UnloadMarkers=0;
            ++UnloadUpdates;
        }

        internal bool ReleaseSchedule()
        {
            Native.Active=this;
            var loop=RootDispatch.Active;
            if(local!=null)HoldDrain=true;
            if(NativeConfirms==0 || NativeMaps!=(Host?0:1) || QueueJobs!=(Host?3:0) || SelectedForJob!=null ||
                RestoredSelections!=QueueJobs || (Host?ProjectionWrites==0:ProjectionWrites!=0) || !Scheduled(true))return false;
            int before=loop.Simulations;
            loop.Frame();
            if(!Scheduled(false) || before!=loop.Simulations)return false;
            if(!Host)
            {
                if(World.UnloadSteps!=1 || UnloadUpdates!=0 || Launch.CanRelease)return false;
                UnloadMarkers=1;
                for(int i=1;i<=3;++i)
                {
                    loop.Frame();
                    if(!Scheduled(false) || Launch.CanRelease || loop.Closing || World.UnloadSteps!=1 ||
                        UnloadUpdates!=Math.Min(2,i) || World.State[8] || loop.Simulations!=0 ||
                        Launch.BeforeReplicaManaged(Pointer,(IntPtr)977))return false;
                }
            }
            MenuBusy=true;
            Unloaded=true;
            if(!Host)World.Removed=World.SequenceNumber;
            loop.Frame();
            if(!Scheduled(false) || Launch.CanRelease || WorldBinding.Root.Value!=Pointer || loop.Closing ||
                loop.Simulations!=before || !Host && (World.State[8] || UnloadUpdates!=2))return false;
            MenuBusy=false;
            loop.Frame();
            if(!Scheduled(false) || Native.Pins==0)return false;
            loop.Frame();
            if(local!=null)
            {
                if(!Scheduled(false) || RootDispatch.Active!=null || Native.Pins==0 || DrainAttempts!=1 ||
                    !DrainBlocked || SourceCount!=(Host?1:8) ||
                    local.Confirm(Generation,Pointer,(IntPtr)972,(IntPtr)972,(IntPtr)1,8)!=0 ||
                    local.Dispatch(NativeHookPoint.BeforeManaged,Generation,Pointer,(IntPtr)957,(IntPtr)12)!=0)return false;
            }
            return !Scheduled(false) && before==loop.Simulations && RootDispatch.Active==null &&
                Stopped==1 && Native.Pins==0 && !Scheduled(true) && DrainAttempts==(local==null?1:2) &&
                callbacks.Same(default(NativeCallbackTable)) &&
                (Host || (World.UnmanagedWrites==4 && World.State[9] && World.State[10] && World.State[8] && World.State[4] && World.State[2] &&
                    !World.State[5] && World.Writes.Count(h=>h==4)==2 && World.Writes.Count(h=>h==8)==2));
        }
    }
}
