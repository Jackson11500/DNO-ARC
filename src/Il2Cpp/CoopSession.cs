using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using DnoCoop.Core;
using DnoCoop.Transport;

namespace DnoCoop.Il2Cpp
{
    // The driver owns native objects. A player is not ready merely because a
    // directory or a Unity World exists. Every check is at a world boundary.
    internal struct FrozenFrame
    {
        internal readonly ulong World, Tick;
        internal readonly int EntityVersion;

        internal FrozenFrame(ulong world, ulong tick, int entityVersion)
        {
            World=world;
            Tick=tick;
            EntityVersion=entityVersion;
        }
    }

    internal enum RootBoundary { None, Initialization, Simulation }

    // The game supplies content and the installed input interceptors. It
    // cannot declare a root boundary, clock tick or successful simulation.
    internal interface INativeGameplay : IBattleWorld, ITownWorld
    {
        bool Supports(LobbySelection selected);
        IOpeningActors OpeningActors {get;set;}
        bool ControlsAllowed { get; }
        // Consume confirmed UI events once, with the revision displayed to the
        // player. A false result requests local feedback, never local execution.
        void CaptureInputs(Func<NativeCommand,bool> receive);
        void Result(CommandResult result);
    }

    internal interface INativeMapWorld
    {
        INativeGameplay Gameplay {get;}
        NativeWorldBinding WorldBinding {get;}
        INativeReplicaHooks ReplicaHooks {get;}
        void Connect(NativeLaunch launch);
        // Read the live local registrations, not a copy of the requested
        // table. Disconnect returns true only after all callbacks drained.
        NativeCallbackTable ReadCallbacks();
        bool Disconnect(NativeLaunch launch);
        bool Armed(bool host, LobbySelection selection);
        bool InputIntercepted { get; }
        IntPtr Menu { get; }
        bool DecoderVerified { get; }
        bool Unloaded { get; }
        bool CanReleaseAfterUnload { get; }
        bool CaptureContractVerified { get; }
        void ValidatePayload(string path, SessionManifest manifest);
        void PrepareReplica(ulong tick, MapReplica baseline, NativeSaveFacts facts);
        IOpeningActors OpeningActors {get;set;}
        bool OwnsWorld { get; }

        // Freeze and stop input. Leave an armed replica binding alive until UnloadStep completes.
        void Stop();
    }

    internal interface IWorldHooks
    {
        INativeMapWorld Game { get; }
        bool Armed(bool host,LobbySelection selection);
        IntPtr Menu { get; }
        NativeWorldBinding WorldBinding { get; }
        ulong WorldSequence { get; }
        bool OwnsWorld { get; }
        bool CanRelease { get; }
        bool DecoderVerified { get; }
        ReplicaLifecycle Replica { get; }
        RootBoundary CurrentBoundary { get; }
        bool TryFenceGeneratedHost();
        int? FrozenRevision { get; }
        bool SchedulingFrozen { get; }
        ulong CompletedTick { get; }
        ulong SimulatedSteps { get; }
        bool TryAdvanceHostStep();
        void PrepareReplica(ulong tick, MapReplica baseline, NativeSaveFacts facts);
        void SetPresentationTick(ulong tick);
        void Stop();
    }

    internal sealed class CoopSession : IDisposable
    {
        readonly bool host;
        readonly Room room;
        readonly LobbySelection selected;
        readonly IWorldHooks driver;
        readonly INativeGameplay gameplay;
        readonly INativeMapWorld game;
        readonly NativeWorldDriver native;
        readonly ReplicaLifecycle replica;
        readonly int owner = Thread.CurrentThread.ManagedThreadId;
        FrozenFrame? frame;
        MapReplica.Visual[] frozenUnits;
        FrozenVisibility frozenFog;
        NativeFogView fogView;
        NativeFogSource fogSource;
        ulong simulated;
        readonly WorldFiles files;
        readonly int saveVersion, fogCells;
        readonly SessionManifest identity;
        readonly Stopwatch watch = Stopwatch.StartNew();
        readonly SessionTrace trace;
        long nextSummary;
        internal string TracePath { get { return trace.FileName; } }
        double lastPoll, nextHeartbeat;
        readonly double[] received = new double[6];
        int partyMask;
        byte sealedRoster;
        BattlePings pings;
        // Testable monotonic deadline, independent of transport-level pings.
        internal static void CheckLiveness(double now, double[] activity, int mask)
        {
            for(int i=0;i<activity.Length;i++)
                if((mask & (1<<i))!=0 && now-activity[i]>30)
                    throw new TimeoutException("Missing gameplay heartbeat for slot "+i);
        }
        LaunchSession loading;
        LobbyHandoff play;
        SessionClock clock;
        BattleCommands orders;
        BattleUnits units;
        UnitMotion motion;
        PauseFrame pause;
        TownSession town;
        VisibilitySession visibility;
        bool partyReleased;
        int inputBudget;
        ulong inputSerial,displayedRevision;
        // An ECS confirmation may also be seen by the boundary pump. Both
        // paths use one monotonic serial. Retain full local generations as
        // a second guard against a mislabeled duplicate in the recent burst.
        readonly HashSet<ulong> seenEvents=new HashSet<ulong>();
        readonly Queue<ulong> recentEvents=new Queue<ulong>();
        NativeCommandReader inputReader;
        internal bool OwnsHostLaunch(NativeWorldBinding world,LobbySelection requested,int version,int cells)
        {
            return !disposed && host && owner == Thread.CurrentThread.ManagedThreadId &&
                version == saveVersion && cells == fogCells && selected.Same(requested) &&
                world != null && driver.WorldBinding == world && world.Matches() &&
                world.Generation != 0 && driver.WorldSequence == world.Generation;
        }

        internal bool WorldSubmitted {get{return native!=null && native.Submitted;}}
        internal bool AligningPause { get { return Running && pause!=null && pause.Pending; } }
        bool hostSubmitted, staged, began, confirmed, startPermitted, disposed, busy, loaderEntered;

        bool Linked { get { return !disposed && play!=null && clock!=null && orders!=null; } }
        internal bool Running { get { return Linked && town.Ready; } }
        internal long DisplayUpdates {get{return units==null?0:units.Displayed+units.PlacedBuildings;}}
        internal void TransformRefreshFailed(long count,Exception error)
        {
            trace.Event("transform-matrices-failed",new {count,tick=driver.CompletedTick,error=error.GetType().Name});
        }
        bool reportedTransforms;
        internal void TransformsRefreshed(long count)
        {
            if(reportedTransforms)return;
            reportedTransforms=true;
            trace.Event("transform-matrices",new {count,tick=driver.CompletedTick});
        }
        internal SessionTimeState TimeState { get { return Running ? clock.State : default(SessionTimeState); } }
        internal string Status
        {
            get
            {
                if(disposed) return "已停止同步";
                if(AligningPause) return "正在核对暂停帧";
                if(Linked && !Running) return "正在核对建筑和资源";
                if(Running) return TimeState.Paused ? "已同步，暂停中" : "已同步";
                return loading!=null ? loading.Status : host ? "正在建立房主世界" : "等待房主准备世界";
            }
        }

        internal CoopSession(Room room, IWorldHooks driver, string dataRoot, SessionManifest identity,
            int saveVersion, int fogCells)
        {
            if(room==null || driver==null || identity==null || !room.Started || room.Selection==null)
                throw new InvalidOperationException("A committed lobby is required");
            this.room=room;
            this.driver=driver;
            game=driver.Game;
            if(game==null || game.Gameplay==null || game.Gameplay.WorldBinding!=game.WorldBinding)
                throw new InvalidOperationException("Missing map adapter");
            gameplay=game.Gameplay;
            this.saveVersion=saveVersion;
            this.fogCells=fogCells;
            selected=room.Selection.Freeze();
            host=room.IsHost;
            trace=new SessionTrace(dataRoot,host,selected);
            this.identity=new SessionManifest { GameHash=identity.GameHash, AdapterHash=identity.AdapterHash,
                SchemaHash=identity.SchemaHash, ContentHash=identity.ContentHash };
            try
            {
                replica=driver.Replica;
                if(host != (replica==null)) throw new InvalidOperationException("Wrong replica role");
                CheckArmed();
                trace.Mark("native-contract");
                native=new NativeWorldDriver(host,driver,selected,saveVersion,fogCells,trace);
                files=new WorldFiles(dataRoot,selected,this.identity,saveVersion,fogCells,game.ValidatePayload,native);
                trace.Mark(host ? "wait-host-boundary" : "wait-host");
            }
            catch(Exception error) { Abort(error); throw; }
        }

        void Abort(Exception error)
        {
            trace.Failure(error);
            // Preserve the original failure even if a shutdown hook fails.
            try { Dispose(); } catch { }
        }

        void CheckArmed()
        {
            if(Thread.CurrentThread.ManagedThreadId!=owner || !driver.Armed(host,selected.Freeze()) ||
                driver.Game!=game || game.Gameplay!=gameplay || game.WorldBinding!=gameplay.WorldBinding || !driver.DecoderVerified || !game.InputIntercepted ||
                driver.Replica!=replica || (!host && began && (driver.SimulatedSteps!=0 || !replica.IsolatedAtBoundary ||
                (frame.HasValue && !replica.FrozenAndBound))))
                throw new InvalidOperationException("World driver unavailable");
        }

        void CheckFrozen()
        {
            if(disposed || Running || !busy) throw new InvalidOperationException("Outside frozen handoff");
            CheckOwnership();
            var current=native.ReadFrozen();
            if(!frame.HasValue || frame.Value.World!=current.World || frame.Value.Tick!=current.Tick ||
                frame.Value.EntityVersion!=current.EntityVersion || (staged && files.FrozenTick!=current.Tick))
            {
                trace.Event("drift",new { actualTick=current.Tick, actualWorld=current.World,
                    actualVersion=current.EntityVersion, expectedVersion=frame.GetValueOrDefault().EntityVersion });
                throw new InvalidOperationException("World changed while waiting for the party");
            }
        }

        void PinFrame()
        {
            CheckOwnership();
            var current=native.ReadFrozen();
            trace.World=current.World;
            trace.FrozenTick=current.Tick;
            trace.Mark("check-frame",new { version=current.EntityVersion, expected=host?current.Tick:files.FrozenTick });
            if(frame.HasValue || current.World==0 || current.Tick==ulong.MaxValue ||
                (!host && (current.World!=replica.Sequence || current.Tick!=files.FrozenTick)))
                throw new InvalidOperationException("Invalid world or frozen tick");
            simulated=host ? current.Tick : 0;
            trace.Steps=simulated;
            frame=current;
            CheckFrozen();
            trace.Mark("frozen");
        }

        byte reportedFrames;
        bool guestReported;

        bool FramesReady()
        {
            if(!host)
            {
                if(driver.SimulatedSteps!=0)throw new InvalidOperationException("Guest advanced before launch");
                if(!guestReported)
                {
                    var menu=driver.Menu;
                    var world=driver.WorldBinding;
                    NativePrefabs.CheckMenu(world,()=>{
                        CheckArmed();
                        if(menu==IntPtr.Zero || driver.Menu!=menu || world!=driver.WorldBinding ||
                            driver.CurrentBoundary!=RootBoundary.Simulation || driver.SimulatedSteps!=0)
                            throw new InvalidOperationException("Guest menu lost before launch");
                    },trace);
                    room.ReportGuestFrame(saveVersion,fogCells);
                    guestReported=true;
                    trace.Mark("guest-frame-ready",new { roster=room.PartyRoster,saveVersion,fogCells });
                }
                return true;
            }
            byte mask=room.ConfirmedFrames(saveVersion,fogCells);
            byte roster=room.PartyRoster;
            if(mask!=reportedFrames)
            {
                reportedFrames=mask;
                trace.Mark(mask==roster?"frames-ready":"wait-frames",new { mask,roster,saveVersion,fogCells });
            }
            if(mask==roster)return true;
            if(watch.Elapsed.TotalSeconds>30)throw new TimeoutException("Guest frame timeout");
            return false;
        }

        void LobbyBoundary()
        {
            room.Tick();
            if(!room.Active || !room.Started || !selected.Same(room.Selection) ||
                watch.Elapsed.TotalSeconds>240) throw new IOException("Lobby closed or changed before world transfer");
            CheckArmed();
            if(!FramesReady())return;
            if(host && !staged)
            {
                // Keep the session reachable even if StartNewGame takes ownership
                // of its settings and then throws. Cleanup requires a later menu.
                if(!hostSubmitted)
                {
                    trace.Mark("host-begin",new { saveVersion,fogCells });
                    native.BeginHost(room);
                    hostSubmitted=true;
                    trace.Mark("wait-freeze");
                    return;
                }
                if(!native.TryFreezeHost()) return;
                PinFrame();
                CaptureHost();
                staged=true;
                CheckFrozen();
                room.Tick();
                if(!room.Active || !room.Started || !selected.Same(room.Selection))
                    throw new IOException("Host changed during capture");
                CheckFrozen();
                if(room.ConfirmedFrames(saveVersion,fogCells)!=room.PartyRoster)
                    throw new InvalidOperationException("Guest frame changed during capture");
                room.HostWorldReady();
                trace.Mark("host-ready");
            }
            if(host) CheckFrozen();
            if(!room.HandedOff) return;
            trace.Mark("transfer");
            sealedRoster=room.PartyRoster;
            loading=new LaunchSession(host,room.Detach(),identity,files.WorldPath,files.Validate);
            trace.Slot=loading.Slot;
            loading.Transition=action=>trace.Mark(action);
            loading.CheckFrozen=CheckFrozen;
            loading.CheckReady=()=>VerifyFrozenUnits("ready");
            loading.DeferReady=true;
            loading.QueueEarlyWorld=data=>{
                if(town==null)return false;
                if(town.ReceiveStock(Channel.World,data))return true;
                var packet=Protocol.Decode(data,6);
                return town.Receive(Channel.World,packet) || units.Receive(Channel.World,packet);
            };
            loading.OnSynchronized=EnterPlay;
        }

        void RememberFrozenUnits()
        {
            // Copy before PrepareReplica sees the mutable presentation data.
            // WorldFiles has already checked each unique unit against the map.
            var actors=new System.Collections.Generic.List<MapReplica.Visual>();
            foreach(var v in files.Baseline.Objects)
                if(files.DirectoryFacts.References[v.Id].Kind=="units")actors.Add(v);
            frozenUnits=actors.ToArray();
            frozenFog=new FrozenVisibility(files.Baseline,host);
        }

        void VerifyFrozenUnits(string phase)
        {
            CheckFrozen();
            var launch=driver as NativeLaunch;
            if(launch!=null)launch.CheckOpeningScenes();
            trace.Mark("check-frozen-units",new {phase,count=frozenUnits.Length});
            units.SampleTime(frame.Value.Tick,native.FrozenSeconds,phase);
            if(confirmed)VerifyOpeningPause();
            native.Opening.CheckNewMapSpells(phase,trace);
            units.CheckBaseline(frozenUnits,native.Opening);
            native.VerifyOrders(frozenUnits,phase);
            town.CheckFrozenBuildings(phase);
            CheckFrozen();
            trace.Mark("frozen-units-verified",new {phase,count=frozenUnits.Length});
            if(!host && !confirmed)frozenFog.Apply(files.Baseline,fogView,trace);
            frozenFog.Verify(phase,host,fogView,CheckFrozen,trace);
        }

        void VerifyOpeningPause()
        {
            CheckFrozen();
            bool restored=false;
            try
            {
                if(!units.OpeningPauseHeld())
                {
                    // Only the held guest start can reset a speed. Never
                    // repair a changed host clock or a simulated guest.
                    if(host || !replica.PartyStarted || driver.SimulatedSteps!=0)
                        throw new InvalidOperationException("Unexpected opening clock change");
                    CheckFrozen();
                    WriteClock(LaunchSession.InitialPause);
                    CheckFrozen();
                    if(!units.OpeningPauseHeld())throw new InvalidOperationException("Initial pause was lost");
                    restored=true;
                }
                CheckFrozen();
                trace.Event("opening-pause-verified",new {restored,tick=driver.CompletedTick});
            }
            catch
            {
                trace.Event("opening-pause-failed",new {tick=driver.CompletedTick});
                throw;
            }
        }

        void CaptureHost()
        {
            trace.Mark("capture");
            var world=native.Handle;
            Func<bool> guarded=()=>{
                CheckFrozen();
                return world!=IntPtr.Zero && world==native.Handle && game.CaptureContractVerified;
            };
            if(!guarded()) throw new InvalidOperationException("Capture contract unavailable");
            NativeSaveFacts facts;
            byte[] bytes;
            MapReplica baseline;
            using(var mapping=NativeCapture.Capture(room,selected.Freeze(),world,frame.Value.World,native.RawSequence,
                saveVersion,NativeStart.SubmittedSettings(selected),guarded,()=>game.CaptureContractVerified,native.Opening.Add))
            {
                if(!guarded()) throw new InvalidOperationException("Lost world during capture");
                trace.Mark("encode",new {mapped=mapping.Count,tick=frame.Value.Tick});
                var queues=new OpeningQueues();
                bytes=NativeSaveCodec.EncodeForTransfer(mapping,saveVersion,selected.Freeze(),out facts,queues.Add);
                if(!guarded()) throw new InvalidOperationException("Lost world during encoding");
                trace.Mark("copy-baseline",new { bytes=bytes.Length, references=facts.References.Count });
                native.SealOpening(facts,frame.Value.EntityVersion,mapping);
                native.Opening.CheckNewMapSpells("capture",trace);
                baseline=new MapReplica{Spells=new SpellCheckpoint(),Commands=queues.Build(facts.PickableCount)};
                trace.Event("capture-queues",new {units=queues.Units,orders=queues.Count});
                CheckFrozen();
                baseline.Objects=native.Opening.CaptureVisuals(facts,trace);
                CheckFrozen();
                trace.Mark("capture-frozen-fog",new {cells=facts.FogCells});
                if(facts.FogCells!=fogCells)throw new InvalidOperationException("Invalid native fog grid");
                FrozenVisibility.Capture(baseline,fogCells,CheckFrozen);
            }
            if(!guarded()) throw new InvalidOperationException("Lost world during baseline capture");
            var launch=driver as NativeLaunch;
            if(launch!=null)launch.CheckOpeningScenes();
            trace.Mark("stage-pair");
            files.StageFrozen(bytes,facts,baseline,frame.Value.Tick);
            native.CheckOpening(files.Baseline,files.DirectoryFacts);
            trace.Pair=files.PairTag;
            trace.Mark("staged");
        }

        void CheckOwnership()
        {
            CheckArmed();
            if (!driver.OwnsWorld || (frame.HasValue && (!native.MatchesWorld || driver.WorldSequence!=frame.Value.World ||
                driver.SimulatedSteps!=simulated)))
            {
                if(driver.OwnsWorld) trace.Event("unexpected-step",new { actual=driver.SimulatedSteps, world=driver.WorldSequence });
                throw new InvalidOperationException("Lost world ownership");
            }
        }

        bool clockWriteFailed;
        void WriteClock(SessionTimeState state)
        {
            if(driver.CurrentBoundary!=RootBoundary.Simulation || !frame.HasValue || units==null)
                throw new InvalidOperationException("Clock outside a bound simulation boundary");
            try
            {
                units.ApplyTime(state);
                if(state.Version==1)trace.Event("native-clock-applied",
                    new {state.Version,state.Speed,state.LastSpeed,tick=driver.CompletedTick});
            }
            catch(Exception ex)
            {
                clockWriteFailed=true;
                trace.Event("native-clock-failed",new {state.Version,state.Speed,tick=driver.CompletedTick,error=ex.GetType().Name});
                throw;
            }
        }

        void ApplyClock(SessionTimeState state, bool asHost)
        {
            // SessionClock freezes synchronously inside its failure handler.
            // The failed write may already have reached ECS. Do not retry it.
            if(clockWriteFailed && clock!=null && clock.Frozen)return;
            // Disposal after a world transition cannot write into a new world.
            if(disposed && (Thread.CurrentThread.ManagedThreadId!=owner || driver.CurrentBoundary!=RootBoundary.Simulation ||
                game.Unloaded || native.GameEnded ||
                !driver.OwnsWorld ||
                !frame.HasValue || driver.WorldSequence!=frame.Value.World || driver.SimulatedSteps!=simulated ||
                !driver.Armed(host,selected.Freeze()) || !native.MatchesWorld || (!host && (driver.Replica!=replica ||
                !replica.IsolatedAtBoundary || !replica.FrozenAndBound)))) return;
            CheckOwnership();
            if(asHost!=host)throw new InvalidDataException("Clock role changed");
            // Installation of SessionClock occurs in the receive callback.
            // The adapter already applied this exact pause before sending Hello.
            if(state.Version==1 && confirmed && clock==null)
            {
                if(!state.Paused || state.LastSpeed!=1) throw new InvalidDataException("Wrong initial clock");
                return;
            }
            WriteClock(state);
            CheckOwnership();
            if(!disposed && state.Paused && state.Version>1)
            {
                double now=watch.Elapsed.TotalSeconds;
                pause.Pause(state.Version,simulated,now);
                if(host)town.PauseConstructions(simulated,now);
            }
            if(trace.Sample(1)) trace.Event(state.Paused?"paused":"resumed",
                new {state.Version,state.Speed,state.LastSpeed,tick=driver.CompletedTick,nativeReadback=true});
        }

        void TraceMovement(CommandEnvelope order,int player,ulong sequence,CommandResult result)
        {
            if(order.Operation!=Operation.Move && order.Operation!=Operation.AttackMove &&
                order.Operation!=Operation.Patrol)return;
            bool request=result==null;
            if(trace.Sample(request?23:24))trace.Event(request?"movement-submit":"movement-commit",new {
                tick=driver.CompletedTick,player,sequence,op=(int)order.Operation,mode=(int)order.Mode,
                targets=order.Targets.Length,groups=order.Formation==null?0:order.Formation.Groups.Length,
                order.X,order.Z,order.DirectionX,order.DirectionZ,
                result=request?-1:(int)result.Code,applied=request?0:result.Applied });
        }

        CommandResult Commit(CommandEnvelope order,byte player)
        {
            CheckOwnership();
            if(!host)throw new InvalidOperationException("Guest attempted commit");
            ++trace.Commands;
            CommandResult reply;
            try { reply=TownSession.Handles(order.Operation)?town.Commit(order,player):units.Commit(order,player); }
            catch
            {
                trace.Event("commit-failed",new { player, order.Sequence, op=(int)order.Operation,
                    targets=order.Targets.Length, target=order.Target });
                throw;
            }
            if(reply==null) throw new InvalidDataException("Missing native command result");
            TraceMovement(order,player,order.Sequence,reply);
            if(reply.Code!=ResultCode.Committed && reply.Code!=ResultCode.Partial) ++trace.Rejected;
            if(trace.Sample()) trace.Event("commit",new { player, order.Sequence, op=(int)order.Operation,
                targets=order.Targets.Length, target=order.Target, result=(int)reply.Code, reply.Applied });
            CheckOwnership();
            return reply;
        }

        void Observe(CommandResult result)
        {
            CheckOwnership();
            gameplay.Result(result);
            ++trace.Results;
            if(trace.Sample()) trace.Event("result",new { result.Player,result.Sequence,result.HostOrder,
                result.Applied, code=(int)result.Code });
        }

        void EnterPlay()
        {
            if(!confirmed) throw new InvalidOperationException("Unconfirmed world");
            CheckFrozen();
            native.CheckPlaying();
            frozenUnits=null;
            frozenFog=null;
            var initial=loading.TimeState;
            play=loading.Detach();
            loading=null;
            lastPoll=watch.Elapsed.TotalSeconds;
            partyMask=host ? (play.Transport.ActiveMask & ~1) : 1;
            for(int i=0;i<received.Length;i++)received[i]=lastPoll;
            pings=new BattlePings(selected.Epoch,play.LocalSlot,sealedRoster,trace,
                bytes=>play.Transport.TrySend(Channel.Control,bytes));
            clock=new SessionClock(play,initial,CanControl,ApplyClock);
            CheckFrozen();
            orders=new BattleCommands(play,CanControl,host ?
                (Func<CommandEnvelope,byte,CommandResult>)Commit : null,Observe);
            motion=new UnitMotion(play,()=> !disposed && driver.OwnsWorld &&
                driver.WorldSequence==frame.Value.World,units,units.Admits);
            pause=new PauseFrame(host,selected.Epoch,partyMask,trace,CheckOwnership,driver,units,motion);
            clock.HoldingPause=()=>pause.Pending || (clock.State.Paused && town.Pending);
            play.Transport.Received+=Receive;
            play.Transport.DisconnectedEvent+=Lost;
            play.Transport.MemberLeft+=Left;
            trace.Mark("synchronized-paused",new { version=initial.Version, mask=partyMask });
            town.Begin(partyMask,watch.Elapsed.TotalSeconds);
            nextSummary=watch.ElapsedMilliseconds+15000;
        }

        // Only the current locked transfer may authorize the game adapter.
        // The gameplay implementation never receives a path, mutable world
        // state or a chance to choose a different pair for this launch.
        internal NativeSaveFacts CheckMapOffer(INativeMapWorld receiver,bool authority,string path,SessionManifest manifest)
        {
            if(Thread.CurrentThread.ManagedThreadId!=owner || receiver!=game || host!=authority ||
                !busy || disposed || began || confirmed || driver.CurrentBoundary!=RootBoundary.Simulation ||
                host!=frame.HasValue || host!=WorldSubmitted || driver.SimulatedSteps!=0)
                throw new InvalidOperationException("Outside native map offer");
            CheckArmed();
            if(host)CheckFrozen();
            var facts=files.OfferedDirectory(path,manifest,host,0);
            trace.Event("native-map-checked",new {tick=0,entities=facts.References.Count,version=facts.SaveVersion});
            return facts;
        }

        internal void CheckMapLoad(INativeMapWorld receiver,ulong tick,MapReplica baseline,NativeSaveFacts facts)
        {
            if(Thread.CurrentThread.ManagedThreadId!=owner || receiver!=game || host || !busy || disposed ||
                !began || confirmed || frame.HasValue || WorldSubmitted || tick!=0 ||
                driver.CurrentBoundary!=RootBoundary.Simulation || driver.SimulatedSteps!=0 ||
                !replica.IsolatedAtBoundary || replica.Sequence!=driver.WorldSequence)
                throw new InvalidOperationException("Outside native map consumption");
            files.CheckGuestLoad(tick,baseline,facts);
            CheckArmed();
            trace.Event("native-load-checked",new {tick,entities=facts.References.Count,objects=baseline.Objects.Length});
        }

        internal IOpeningActors ApplyReplicaActors(Action<IOpeningActors> apply)
        {
            if(Thread.CurrentThread.ManagedThreadId!=owner || host || !busy || disposed || !began ||
                confirmed || frame.HasValue || files.Baseline==null || driver.CurrentBoundary!=RootBoundary.Simulation)
                throw new InvalidOperationException("Outside guest actor binding");
            return native.ApplyLoaded(files.Baseline,files.DirectoryFacts,files.FrozenTick,apply);
        }

        void LoadBoundary()
        {
            CheckArmed();
            if(frame.HasValue) CheckFrozen();
            loading.Poll();
            if(Linked) return;
            if(frame.HasValue) CheckFrozen();
            if(!loading.BootstrapReady) return;
            CheckArmed();
            if(!began)
            {
                trace.Pair=files.PairTag;
                trace.Mark("verify-load",new { tick=files.FrozenTick, references=files.DirectoryFacts.References.Count });
                RememberFrozenUnits();
                if(!host)
                {
                    files.WithVerifiedPair(loading.Manifest,(path,tick)=>{
                        native.CheckOpening(files.Baseline,files.DirectoryFacts);
                        trace.Mark("isolate-replica");
                        native.BindReplica();
                        native.Opening.RememberBuildings(files.Baseline,files.DirectoryFacts);
                        replica.BeginPartyLoad();
                        began=true;
                        CheckArmed();
                        trace.Mark("load-replica");
                        native.BeginReplica(path,tick,files.Baseline,files.DirectoryFacts);
                        CheckArmed();
                        trace.Mark("wait-binding");
                    });
                }
                else
                {
                    native.Opening.RememberBuildings(files.Baseline,files.DirectoryFacts);
                    began=true;
                }
            }
            if(!host && !replica.FrozenAndBound) return;
            if(!frame.HasValue) PinFrame();
            CheckFrozen();
            if(confirmed)
            {
                if(loading.AwaitingStart)
                {
                    if(!startPermitted)
                    {
                        replica.PermitPartyStart();
                        startPermitted=true;
                        trace.Mark("start-permitted");
                    }
                    else if(replica.PartyStarted)
                    {
                        native.CheckPlaying();
                        loading.ConfirmStarted();
                        trace.Mark("replica-started");
                    }
                }
                return;
            }
            files.VerifyForLoad(loading.Manifest);
            CheckFrozen();
            if(!host)native.FinishReplicaOpening(files.DirectoryFacts,frame.Value.EntityVersion);
            native.BindActors();
            CheckFrozen();
            trace.Mark("bind-units");
            units=new BattleUnits(host,selected.Epoch,files.DirectoryFacts,gameplay,CheckOwnership,
                ()=>native.Handle,native.Index) {
                    Trace=trace,
                    CanChangeReplicas=()=>!host && busy && Linked && driver.CurrentBoundary==RootBoundary.Simulation &&
                        driver.WorldBinding==game.WorldBinding && replica.IsolatedAtBoundary && replica.FrozenAndBound &&
                        replica.PartyStarted && driver.SimulatedSteps==0
                };
            town=new TownSession(host,selected.Epoch,files.DirectoryFacts,gameplay,CheckOwnership,trace,units,native.TakeBuildings(),native.Opening,native.TakeWalls(),native.FrozenCrew);
            if(host)fogSource=new NativeFogSource(driver.WorldBinding,fogCells,CheckOwnership);
            else fogView=new NativeFogView(driver.WorldBinding,fogCells,CheckOwnership);
            visibility=new VisibilitySession(host,selected.Epoch,files.Baseline,fogView,CheckOwnership,trace);
            VerifyFrozenUnits("hello");
            // All roots are already held. Verify local time and entity identity
            // before touching the native clock and before confirming Hello.
            CheckFrozen();
            trace.Mark("apply-initial-pause");
            WriteClock(LaunchSession.InitialPause);
            files.ReleaseBaseline();
            CheckFrozen();
            confirmed=true;
            trace.Mark("local-confirmed");
            loading.ConfirmLoaded();
        }

        bool CanControl() { return Running && driver.OwnsWorld && gameplay.ControlsAllowed; }

        bool collectingGuestInput,confirming;
        int lastInputMask=-1;
        bool InsideNativeInput
        {
            get
            {
                var launch=driver as NativeLaunch;
                return launch!=null && (host?launch.InsideHostInput:collectingGuestInput && launch.InsideGuestInput);
            }
        }

        bool ReadLocalInput()
        {
            var launch=driver as NativeLaunch;
            if(launch==null || AligningPause || !CanControl() || (host && !TimeState.Paused))return false;
            collectingGuestInput=!host;
            try
            {
                int mask=host?launch.ReadPausedInput():launch.ReadGuestInput();
                if(mask!=lastInputMask && trace.Sample(30))
                    trace.Event(host?"host-paused-input":"guest-input",new {mask,tick=driver.CompletedTick});
                lastInputMask=mask;
                return host && mask==7;
            }
            catch(Exception error)
            {
                trace.Event(host?"host-paused-input-failed":"guest-input-failed",new {tick=driver.CompletedTick,error=error.GetType().Name});
                throw;
            }
            finally {collectingGuestInput=false;}
        }

        // The user saw the previous publication, even when the host polls
        // another town revision before entering this frame's original step.
        internal NativeCommand OriginalInput(IntPtr entity)
        {
            if(Thread.CurrentThread.ManagedThreadId!=owner || !busy || confirming || !Running ||
                !InsideNativeInput || displayedRevision==0 || inputSerial==ulong.MaxValue)
                throw new InvalidOperationException("Missing original input window");
            CheckInputSource(true);
            return NativeCommand.AtDispatch(inputSerial+1,frame.Value.World,displayedRevision,entity,null,null,false);
        }

        // The original command entity may disappear before the next ECS
        // boundary. Resolve it now and retain only the translated values.
        internal bool QueueConfirmed(NativeCommand input,bool ownsEvent=false)
        {
            if(Thread.CurrentThread.ManagedThreadId!=owner || confirming || !Running || !input.ReadSelected)return false;
            bool nested=busy;
            if(nested ? !InsideNativeInput : driver.CurrentBoundary!=RootBoundary.None)return false;
            confirming=busy=true;
            try
            {
                if(!ownsEvent)return ReadInput(input,true);
                CheckInputSource(true);
                if(inputReader==null)inputReader=new NativeCommandReader(driver.WorldBinding);
                var elapsed=System.Diagnostics.Stopwatch.StartNew();
                bool copied=false;
                bool accepted=inputReader.ConsumeOwned(input,()=>{
                    copied=true;
                    return ReadInput(input,true);
                },()=>{
                    CheckInputSource(true);
                    if(units.LocalId(input.Token)!=0)
                        throw new InvalidOperationException("Command aliases a mapped actor");
                });
                if(copied && trace.Sample(accepted?28:29))trace.Event("ui-command-retired",
                    new {input.Serial,accepted,ms=elapsed.ElapsedMilliseconds});
                return accepted;
            }
            catch(Exception error)
            {
                if(ownsEvent)
                {
                    controls.Clear();
                    trace.Event("ui-retire-failed",new {input.Serial});
                }
                trace.Failure(error);
                throw;
            }
            finally { confirming=false;busy=nested; }
        }

        void CheckInputSource(bool deferred)
        {
            if(!deferred){CheckOwnership();return;}
            var binding=driver.WorldBinding;
            if(!Running || (driver.CurrentBoundary!=RootBoundary.None && !InsideNativeInput) || !game.InputIntercepted ||
                driver.Game!=game || !driver.OwnsWorld || binding==null || binding!=game.WorldBinding ||
                binding.Generation!=frame.Value.World || !native.MatchesWorld || driver.SimulatedSteps!=simulated ||
                (!host && (!replica.FrozenAndBound || driver.SimulatedSteps!=0)))
                throw new InvalidOperationException("Confirmation world changed");
        }

        bool CaptureInput(NativeCommand input)
        {
            if(Thread.CurrentThread.ManagedThreadId!=owner || !busy || inputBudget<=0 || !Running)return false;
            --inputBudget;
            return ReadInput(input,false);
        }

        bool ReadInput(NativeCommand input,bool deferred)
        {
            CheckInputSource(deferred);
            bool accepted=false;
            string key=null,reason="inactive";
            int op=0;
            try
            {
                if(input.World!=frame.Value.World){reason="foreign-world";return false;}
                if(input.Serial<=inputSerial){reason="replay";return false;}
                inputSerial=input.Serial;
                if(input.ViewUpdate){reason="preview";return false;}
                if(input.Token==0){reason="stale-command";return false;}
                if(!seenEvents.Add(input.Token)){reason="duplicate-entity";return false;}
                recentEvents.Enqueue(input.Token);
                if(recentEvents.Count>256)seenEvents.Remove(recentEvents.Dequeue());
                if(deferred && controls.Count>=64){reason="queue-full";return false;}
                if(orders.Frozen || clock.Frozen || !CanControl())return false;
                if(inputReader==null)inputReader=new NativeCommandReader(driver.WorldBinding);
                accepted=inputReader.Read(input,town.ResolveInput,decoded=>{
                    CheckInputSource(deferred);
                    if(!CanControl())return false;
                    key=decoded.Key();
                    if(key==null)return false;
                    if(key=="TimeControlCommand")
                    {
                        var action=decoded.Time(clock.State);
                        return deferred?DeferControl(decoded,key,null,action):clock.Request(action);
                    }
                    if(input.ReadSelected && decoded.Formation==null && decoded.Ground!=IntPtr.Zero &&
                        decoded.Target==0 && decoded.Selection!=null && decoded.Selection.Length>0 &&
                        (decoded.Selection.Length>1 || decoded.Direction!=IntPtr.Zero) &&
                        (key=="UnitCommands.UnitMoveCommand" || key=="UnitCommands.UnitMoveAttackCommand" ||
                            key=="UnitCommands.UnitPatrolCommand"))
                    {
                        reason="formation";
                        try {decoded.Formation=NativeFormation.Capture(driver.WorldBinding,decoded.Selection,units.FormationPrefab);}
                        catch(InvalidDataException)
                        {
                            if(trace.Sample(32))trace.Event("formation-unavailable",new {input.Serial,count=decoded.Selection.Length});
                            return false;
                        }
                        CheckInputSource(deferred);
                        var plan=decoded.Formation;
                        if(trace.Sample(33))trace.Event("formation-captured",new {input.Serial,count=decoded.Selection.Length,
                            plan.Width,plan.ReferenceCount,plan.Density,groups=plan.Groups.Length});
                    }
                    if(input.ReadSelected && input.Preview==null && decoded.Preview!=null && trace.Sample(34))
                        trace.Event("placement-captured",new {input.Serial,input.TownRevision,tick=driver.CompletedTick,
                            decoded.Preview.ObjectId,decoded.Preview.Orientation});
                    var command=town.Translate(key,decoded);
                    if(command==null)return false;
                    op=(int)command.Operation;
                    if(deferred)return DeferControl(decoded,key,command,default(SessionTimeAction));
                    bool sent=command.Operation==Operation.Disband?orders.SubmitDisband(command.Targets):orders.Submit(command);
                    if(sent)TraceMovement(command,trace.Slot,orders.SubmittedSequence,null);
                    return sent;
                },out reason);
                if(!accepted && reason==null)reason="refused";
                return accepted;
            }
            catch(InvalidDataException)
            {
                if(clock.Frozen || orders.Frozen)throw;
                reason="invalid-arguments";
                return false;
            }
            finally
            {
                if(deferred && trace.Sample(accepted?19:26))trace.Event("ui-confirm",new { key,input.Serial,input.TownRevision,
                    original=InsideNativeInput,current=town.Revision,op,queued=accepted,reason,depth=controls.Count,
                    hostStep=host && InsideNativeInput && ((NativeLaunch)driver).InHostStep,
                    hostPaused=host && InsideNativeInput && TimeState.Paused,tick=driver.CompletedTick });
                if((!deferred || !accepted) && trace.Sample(accepted?5:27))trace.Event("ui-command",new { key,input.Serial,input.TownRevision,reason,
                    current=town.Revision,op,accepted,deferred,sequence=op!=0 && accepted?orders.SubmittedSequence:0UL });
                CheckInputSource(deferred);
            }
        }
        bool DeferControl(NativeInput input,string key,CommandEnvelope command,SessionTimeAction action)
        {
            var item=new PendingControl{Serial=input.Serial,Revision=input.TownRevision,Key=key,Time=action};
            if(command!=null)
            {
                if(command.Targets==null || command.Targets.Length>100000 ||
                    command.Targets.Length>200000-waitingTargets || command.Operation==Operation.Sandbox ||
                    command.Sandbox!=null || command.Sequence!=0 || command.Epoch!=0)return false;
                int count=command.Targets.Length;
                bool split=command.Operation==Operation.Disband;
                if(split && (count==0 || count>Protocol.MaxArmyTargets))return false;
                item.Reserved=split?(count+Protocol.MaxTargets-1)/Protocol.MaxTargets:1;
                if(orders.SubmittedSequence>ulong.MaxValue-(ulong)(waitingCommands+item.Reserved))return false;
                item.Command=command.Freeze();
                if(!split)
                {
                    item.Command.Epoch=selected.Epoch;
                    item.Command.Sequence=orders.SubmittedSequence+(ulong)waitingCommands+1;
                    Protocol.ValidateCommand(item.Command);
                    item.Command.Sequence=0;
                }
                waitingCommands+=item.Reserved;
                waitingTargets+=count;
            }
            else new SessionTimeRequest{Sequence=1,Action=action}.Validate();
            controls.Enqueue(item);
            return true;
        }

        void Lost(string reason) { throw new IOException("Session connection lost: "+reason); }
        void Left(byte slot,string reason) { Lost(reason); }

        void Receive(Channel channel,byte[] data)
        {
            int slot=host ? play.Transport.SourceSlot : 0;
            if(slot>=received.Length || (partyMask & (1<<slot))==0)throw new InvalidDataException("Unsealed participant");
            if(DnoCoop.Runtime.PingWire.IsPing(data))
            {
                // Presentation traffic never substitutes for a peer heartbeat.
                if(Running)pings.Receive(channel,(byte)slot,data,watch.Elapsed.TotalSeconds);
                return;
            }
            if(town.ReceiveControl(channel,slot,data) || town.ReceiveStock(channel,data))
            {
                received[slot]=watch.Elapsed.TotalSeconds;
                return;
            }
            if(PauseFrame.IsFrame(data))
            {
                trace.Stage="pause-receive";
                pause.Receive(channel,slot,data);
                received[slot]=watch.Elapsed.TotalSeconds;
                trace.Stage="play-poll";
                return;
            }
            var packet=Protocol.Decode(data,6);
            if(packet.Epoch!=selected.Epoch) throw new InvalidDataException("Wrong session epoch");
            if(packet.Kind==MessageKind.Heartbeat && channel==Channel.Control) { received[slot]=watch.Elapsed.TotalSeconds; return; }
            if(!clock.Receive(channel,packet) && !orders.Receive(channel,packet) &&
                !town.Receive(channel,packet) && !visibility.Receive(channel,packet) &&
                !units.Receive(channel,packet) && !motion.Receive(channel,packet))
                throw new InvalidDataException("Unsupported gameplay packet "+packet.Kind);
            if(packet.Kind==MessageKind.States)
            {
                ++trace.StatePackets;
                trace.StateRecords+=packet.States.Length;
            }
            received[slot]=watch.Elapsed.TotalSeconds;
        }

        // The original loader is allowed a single step at initialization.
        // Binding and the deferred start belong to simulation, outside Poll.
        internal void BeforeInitialization()
        {
            if(disposed) throw new ObjectDisposedException("CoopSession");
            if(busy || Thread.CurrentThread.ManagedThreadId!=owner)
                throw new InvalidOperationException("Nested or off-thread world boundary");
            if(host || !began) return;
            busy=true;
            try
            {
                if(!loaderEntered) { trace.Mark("loader-enter"); loaderEntered=true; }
                native.PumpReplica(RootBoundary.Initialization);
                CheckOwnership();
            }
            catch(Exception error) { Abort(error); throw; }
            finally { busy=false; }
        }

        // One fenced simulation opportunity. A menu timer or a network poll
        // alone must never call this. The driver decides whether a native
        // step is due. The speed setting does not multiply calls here.
        internal void Boundary()
        {
            if(disposed) throw new ObjectDisposedException("CoopSession");
            if(busy || Thread.CurrentThread.ManagedThreadId!=owner)
                throw new InvalidOperationException("Nested or off-thread world boundary");
            busy=true;
            try
            {
                if(!host && began)
                {
                    bool starting=replica.NeedsStart;
                    if(starting)CheckFrozen();
                    native.PumpReplica(RootBoundary.Simulation);
                    CheckOwnership();
                    if(starting)
                    {
                        var next=native.AfterGuestStart(frame.Value);
                        if(next.EntityVersion!=frame.Value.EntityVersion)frame=next;
                        CheckFrozen();
                    }
                }
                else if(!Linked) native.Guard(RootBoundary.Simulation);
                if(!Linked)
                {
                    if(loading==null) LobbyBoundary();
                    if(loading!=null) LoadBoundary();
                    return;
                }
                CheckOwnership();
                trace.Stage="running-world";
                native.CheckPlaying();
                bool polledPause=false;
                if(Running)
                {
                    pings.Prepare();
                    trace.Stage="ui-input";
                    displayedRevision=town.Revision;
                    polledPause=ReadLocalInput();
                    CheckOwnership();
                    DrainControls();
                    inputBudget=64;
                    try { gameplay.CaptureInputs(CaptureInput); }
                    finally { inputBudget=0; }
                    CheckOwnership();
                }
                trace.Stage="play-poll";
                double now=watch.Elapsed.TotalSeconds;
                play.Transport.Poll((float)((now-lastPoll)*1000));
                lastPoll=now;
                CheckLiveness(now,received,partyMask);
                if(now>=nextHeartbeat)
                {
                    nextHeartbeat=now+1;
                    play.Transport.Send(Channel.Control,Protocol.Encode(new Packet {
                        Kind=MessageKind.Heartbeat,Epoch=selected.Epoch }));
                }
                trace.Stage="town";
                town.Boundary(play.Transport,now,driver.CompletedTick);
                if(!town.Ready)return;
                native.ReleaseOpening();
                if(!host && !partyReleased)
                {
                    replica.ReleaseParty();
                    partyReleased=true;
                }
                // An asynchronous crew revision may reference a unit that the
                // lifecycle callback will register on this same boundary.
                // Keep pumping UDP and acknowledgements without another step.
                if(host && town.AwaitingCrew)
                {
                    trace.Stage="crew-birth";
                    units.SampleTime(simulated,null,"crew-birth");
                    units.Boundary(play.Transport,now,town.Acknowledged);
                    return;
                }
                trace.Stage="ping";
                pings.Boundary(watch.Elapsed.TotalSeconds,CanControl());
                CheckOwnership();
                trace.Stage="visibility";
                visibility.Boundary(play.Transport,fogSource);
                trace.Stage="clock";
                clock.Boundary();
                trace.Stage="unit-lifecycle";
                if(host)units.SampleTime(simulated,null,"play");
                if(!pause.Sending) units.Boundary(play.Transport,now,town.Acknowledged);
                trace.Stage="pause-frame";
                if(host && pause.Pending && town.Pending)return;
                pause.Boundary(play.Transport,clock.State,now);
                if(pause.Pending) return;
                trace.Stage="orders";
                orders.Boundary();
                CheckOwnership();
                trace.Stage="motion";
                motion.Boundary();
                CheckOwnership();
                // The normal HUD update belongs to the skipped simulation
                // root. Refresh only after the complete pause frame is ready.
                if(host && clock.State.Paused && !disposed && Running && driver is NativeLaunch)
                {
                    trace.Stage="paused-hud";
                    ((NativeLaunch)driver).RefreshPausedHud();
                    CheckOwnership();
                    native.CheckPlaying();
                }
                // Publish the previous completed step before entering the
                // next one. Reliable changes are drained on the next boundary.
                // If input resumed the clock here, the next simulation
                // opportunity must sample raw input only once.
                if(host && !clock.State.Paused && !disposed && !polledPause)
                {
                    trace.Stage="host-step";
                    if(simulated==ulong.MaxValue) throw new OverflowException("Simulation counter exhausted");
                    if(driver.TryAdvanceHostStep()) ++simulated;
                    trace.Steps=simulated;
                    CheckOwnership();
                    native.CheckPlaying();
                }
                if(watch.ElapsedMilliseconds>=nextSummary)
                {
                    trace.Summary(units,false);
                    nextSummary=watch.ElapsedMilliseconds+15000;
                }
            }
            catch(Exception error) { Abort(error); throw; }
            finally { displayedRevision=0;busy=false; }
        }

        // Menu callbacks may arrive between two Unity roots. Keep only value
        // copies here. Admission is not a receipt, and cannot touch native
        // objects, query a replica fence, send a packet or run the simulator.
        struct PendingControl
        {
            internal SessionTimeAction Time;
            internal CommandEnvelope Command;
            internal string Key;
            internal ulong Serial,Revision;
            internal int Reserved;
        }
        readonly Queue<PendingControl> controls=new Queue<PendingControl>();
        int waitingTargets,waitingCommands;
        bool CanEnqueue()
        {
            return Thread.CurrentThread.ManagedThreadId==owner && !busy && Running &&
                controls.Count<64 && !orders.Frozen && !clock.Frozen;
        }

        internal bool RequestTime(SessionTimeAction action)
        {
            if(!CanEnqueue())return false;
            try { new SessionTimeRequest { Sequence=1, Action=action }.Validate(); }
            catch(InvalidDataException) { return false; }
            controls.Enqueue(new PendingControl { Time=action });
            return true;
        }

        internal bool Submit(CommandEnvelope command)
        {
            if(!CanEnqueue() || command==null || command.Targets==null ||
                command.Targets.Length>100000 || command.Targets.Length>200000-waitingTargets ||
                command.Operation==Operation.Sandbox || command.Sandbox!=null ||
                (command.Epoch!=0 && command.Epoch!=selected.Epoch) ||
                orders.SubmittedSequence>=ulong.MaxValue-(ulong)waitingCommands)return false;
            ulong next=orders.SubmittedSequence+(ulong)waitingCommands+1;
            if(command.Sequence!=0 && command.Sequence!=next)return false;
            try
            {
                var value=command.Freeze();
                value.Epoch=selected.Epoch;
                value.Sequence=next;
                Protocol.ValidateCommand(value);
                // Only the transport allocates a real sequence. If an earlier
                // intent is rejected, unsent requests must not leave a gap.
                value.Sequence=command.Sequence;
                controls.Enqueue(new PendingControl { Command=value });
                ++waitingCommands;
                waitingTargets+=value.Targets.Length;
                return true;
            }
            catch(InvalidDataException) { return false; }
        }

        void DrainControls()
        {
            while(controls.Count!=0)
            {
                CheckOwnership();
                var item=controls.Dequeue();
                var command=item.Command;
                if(command!=null)
                {
                    waitingCommands-=item.Reserved==0?1:item.Reserved;
                    waitingTargets-=command.Targets.Length;
                }
                bool accepted=false;
                try
                {
                    accepted=command==null ? clock.Request(item.Time) :
                        item.Serial!=0 && command.Operation==Operation.Disband ?
                            orders.SubmitDisband(command.Targets) : orders.Submit(command);
                }
                catch(InvalidDataException) { if(clock.Frozen || orders.Frozen)throw; }
                if(accepted && command!=null)TraceMovement(command,trace.Slot,orders.SubmittedSequence,null);
                if(item.Serial!=0)
                {
                    if(trace.Sample(accepted?5:27))trace.Event("ui-command",new { key=item.Key,item.Serial,TownRevision=item.Revision,
                        current=town.Revision,op=command==null?0:(int)command.Operation,accepted,deferred=true,
                        tick=driver.CompletedTick,
                        reason=accepted?null:"refused",sequence=command!=null && accepted?orders.SubmittedSequence:0UL });
                }
                else if(command==null)
                {
                    if(trace.Sample(1))trace.Event("time-request",new { action=(int)item.Time,accepted });
                }
                else if(trace.Sample())trace.Event("submit",new { Sequence=orders.SubmittedSequence,
                    op=(int)command.Operation,targets=command.Targets.Length,accepted });
                CheckOwnership();
            }
        }

        internal bool ReleaseAfterUnload(IntPtr menu)
        {
            return disposed && (native==null || native.ReleaseAfterUnload(menu));
        }

        public void Dispose()
        {
            if(disposed)return;
            disposed=true;
            frozenUnits=null;
            frozenFog=null;
            controls.Clear();
            seenEvents.Clear();
            recentEvents.Clear();
            waitingCommands=waitingTargets=0;
            trace.Stage="shutdown";
            try { Shutdown(); }
            catch(Exception error) { trace.Failure(error); throw; }
            finally { trace.Summary(units,true); trace.Dispose(); }
        }

        void Shutdown()
        {
            try
            {
                if(fogSource!=null)fogSource.Dispose();
                if(fogView!=null)fogView.Dispose();
                if(pings!=null)pings.Dispose();
                if(inputReader!=null)inputReader.Dispose();
                if(town!=null)town.Dispose();
                try
                {
                    if(motion!=null) motion.Freeze();
                    if(orders!=null) orders.Freeze();
                    if(clock!=null) clock.Freeze();
                }
                finally { if(units!=null)units.Dispose(); }
            }
            finally
            {
                try
                {
                    if(play!=null)
                    {
                        play.Transport.Received-=Receive;
                        play.Transport.DisconnectedEvent-=Lost;
                        play.Transport.MemberLeft-=Left;
                        play.Transport.Dispose();
                    }
                    if(loading!=null) loading.Dispose();
                    room.Dispose();
                }
                finally
                {
                    if(replica!=null) replica.BeginUnload();
                    try { driver.Stop(); }
                    finally
                    {
                        try { if(native!=null) native.Dispose(); }
                        finally { if(files!=null) files.Dispose(); }
                    }
                }
            }
        }
    }
}
