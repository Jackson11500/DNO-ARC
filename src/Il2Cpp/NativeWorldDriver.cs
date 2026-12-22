using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using DnoCoop.Core;
using P = System.IntPtr;
using N = DnoCoop.Il2Cpp.Native;

namespace DnoCoop.Il2Cpp
{
    // Preserve the order and group of the frozen native queue. No new
    // actions are submitted and no local Entity or pickable id is inferred.
    internal sealed class OpeningQueues
    {
        readonly List<SavedUnitQueue> queues=new List<SavedUnitQueue>();
        readonly Dictionary<int,SavedOrder[]> byUnit=new Dictionary<int,SavedOrder[]>();

        internal SavedOrder[] For(int id)
        {
            SavedOrder[] result;
            return byUnit.TryGetValue(id,out result)?result:Array.Empty<SavedOrder>();
        }
        internal int Count {get;private set;}
        internal int Units {get{return queues.Count;}}

        internal void Add(int id,WorldTransfer.Order[] values)
        {
            if(id<=0 || queues.Count>=CommandCheckpoint.MaxUnits || values.Length>CommandCheckpoint.MaxOrdersPerUnit ||
                values.Length>CommandCheckpoint.MaxOrders-Count)throw new InvalidDataException("Invalid frozen order");
            var queue=new SavedUnitQueue{UnitReference=id,Orders=new SavedOrder[values.Length]};
            for(int i=0;i<values.Length;++i)
            {
                var v=values[i];
                queue.Orders[i]=new SavedOrder{Group=v.Group,Type=checked((byte)v.Kind),Skill=v.Skill,
                    X=v.X,Z=v.Z,DirectionX=v.DirectionX,DirectionZ=v.DirectionZ,
                    TargetKind=v.Target>0?SavedOrderTarget.NativeReference:SavedOrderTarget.None,
                    Target=v.Target>0?v.Target:0};
            }
            if(!byUnit.TryAdd(id,queue.Orders))throw new InvalidDataException("Invalid frozen order");
            Count+=values.Length;
            queues.Add(queue);
        }

        internal CommandCheckpoint Build(int pickups)
        {
            return new CommandCheckpoint{Units=queues.ToArray(),PickableCount=pickups};
        }

        static void Match(bool value)
        {
            if(!value)throw new InvalidOperationException("Opening queue mismatch");
        }

        internal void Verify(CommandCheckpoint copy,int pickups)
        {
            Match(copy!=null && copy.PickableCount==pickups && copy.Units!=null && copy.Units.Length==queues.Count);
            for(int i=0;i<queues.Count;++i)
            {
                var expected=queues[i];
                var actual=copy.Units[i];
                Match(actual!=null && !actual.ResetHead && expected.UnitReference==actual.UnitReference &&
                    actual.Orders!=null && expected.Orders.Length==actual.Orders.Length);
                for(int j=0;j<expected.Orders.Length;++j)
                {
                    var a=expected.Orders[j];var b=actual.Orders[j];
                    Match(b!=null && a.Type==b.Type && a.Skill==b.Skill && a.Group==b.Group && a.X==b.X && a.Z==b.Z &&
                        a.DirectionX==b.DirectionX && a.DirectionZ==b.DirectionZ &&
                        a.TargetKind==b.TargetKind && a.Target==b.Target);
                }
            }
        }
    }

    // Owns the native world for a single committed map. The scheduler, ECS
    // component adapters are supplied locally. The map reader is fixed.
    // There is deliberately no fallback to ReadGame on wire bytes.
    internal sealed class NativeWorldDriver : IDisposable, INativeWorldReader
    {
        const string World="Unity.Entities.World", Manager="Unity.Entities.EntityManager";
        readonly int owner=Thread.CurrentThread.ManagedThreadId;
        readonly bool host;
        readonly IWorldHooks hooks;
        readonly ReplicaLifecycle replica;
        readonly LobbySelection selected;
        readonly int version, cells;
        readonly SessionTrace trace;
        NativeWorldBinding binding;
        ulong sequence;
        bool submitted, stopped, drained, loaderWindow;
        internal bool Submitted {get{return submitted;}}
        NativeOpening opening;
        internal NativeOpening Opening
        {
            get
            {
                if(opening==null || stopped)throw new InvalidOperationException("Invalid opening entity binding");
                return opening;
            }
        }

        internal NativeOpening.Index Index {get;private set;}

        bool applying;
        int? loadedRevision;

        // Mapping is copied at LoadNavigations. The isolated baseline binder
        // needs local identities before it can report that it bound anything.
        // Publication to ordinary input and gameplay stays behind ReadFrozen.
        internal IOpeningActors ApplyLoaded(MapReplica baseline,NativeSaveFacts facts,ulong tick,Action<IOpeningActors> apply)
        {
            var launch=hooks as NativeLaunch;
            if(host || launch==null || !applying || !submitted || !launch.Loader.Mapped ||
                !replica.NeedsBinding || replica.Sequence!=sequence || hooks.SimulatedSteps!=0 ||
                hooks.CompletedTick!=tick || Index!=null || drained || apply==null)
                throw new InvalidOperationException("Outside guest actor binding");
            CheckWorld();
            using(var manager=new N.Ref(N.ExactObject(N.Call(Handle,"get_EntityManager"),N.Class(Manager))))
            {
                P m=manager.Value;
                if(N.ValueCall(m,"get_World")!=Handle)throw new InvalidOperationException("Foreign entity manager");
                trace.Mark("complete-jobs");
                N.ValueCall(m,"CompleteAllJobs");
                drained=true;
                CheckWorld();
                int revision=N.Int(N.ValueCall(m,"get_Version"));
                SealOpening(facts,revision);
                Opening.CheckLoaded(revision);
                trace.Mark("replica-bind-actors",new {tick,revision,generation=sequence});
                apply(Index);
                CheckWorld();
                if(!replica.NeedsBinding || hooks.CompletedTick!=tick || hooks.SimulatedSteps!=0 ||
                    N.ValueCall(m,"get_World")!=Handle || N.Int(N.ValueCall(m,"get_Version"))!=revision)
                    throw new InvalidOperationException("Guest actor binding changed");
                Opening.RestoreDisplay(baseline,facts,delegate {
                    CheckWorld();
                    if(!applying || !replica.ApplyingBaseline || replica.Sequence!=sequence ||
                        hooks.SimulatedSteps!=0 || hooks.CompletedTick!=tick ||
                        N.ValueCall(m,"get_World")!=Handle || N.Int(N.ValueCall(m,"get_Version"))!=revision)
                        throw new InvalidOperationException("Guest display binding changed");
                },trace);
                loadedRevision=revision;
                trace.Mark("replica-actors-applied",new {tick,revision,generation=sequence});
                return Index;
            }
        }

        internal void FinishReplicaOpening(NativeSaveFacts facts,int revision)
        {
            CheckReplica(RootBoundary.Simulation);
            if(!replica.FrozenAndBound || applying)throw new InvalidOperationException("Outside guest actor binding");
            if(hooks is NativeLaunch)
            {
                if(Index==null || loadedRevision!=revision || Index.Generation!=sequence)
                    throw new InvalidOperationException("Guest actor binding changed");
            }
            else SealOpening(facts,revision);
        }

        internal void SealOpening(NativeSaveFacts facts,int revision,NativeCapture source=null)
        {
            CheckWorld();
            if(host!=(source!=null))throw new InvalidOperationException("Unexpected opening source");
            int count=Opening.Seal(facts,revision);
            if(host)
            {
                Opening.CheckCaptured(revision,source);
                trace.Event("host-map-verified",new {count,mapped=source.Count,revision,tick=hooks.CompletedTick});
            }
            trace.Event("opening-entities-bound",new {count,revision});
            Index=new NativeOpening.Index(Opening,facts);
            trace.Event("opening-index-bound",new {count,revision});
        }

        // Publish only after the final pair check and the local load fence.
        // A different registration cannot replace an earlier map in place.
        INativeMapWorld registered;
        internal void BindActors()
        {
            CheckWorld();
            var game=hooks.Game;
            if(registered!=null || game.OpeningActors!=null || Index==null || Index.Generation!=sequence ||
                game.WorldBinding!=binding || !host && (!replica.FrozenAndBound || hooks.SimulatedSteps!=0))
                throw new InvalidOperationException("Opening registration mismatch");
            registered=game;
            game.OpeningActors=Index;
            if(game.OpeningActors!=Index || hooks.Game!=game || game.WorldBinding!=binding || Index.Generation!=sequence)
                throw new InvalidOperationException("Opening registration mismatch");
            CheckWorld();
            trace.Event("opening-actors-registered",new {generation=sequence,revision=selected.Revision});
        }

        internal void VerifyOrders(MapReplica.Visual[] actors,string phase)
        {
            if(frozenQueues==null)throw new InvalidOperationException("Opening queue mismatch");
            Opening.VerifyOrders(actors,frozenQueues,phase,trace);
            Opening.VerifyCrew(actors,FrozenCrew,phase,trace);
        }

        internal void ReleaseOpening()
        {
            frozenQueues=null;
            FrozenCrew=null;
            if(opening==null)return;
            opening.Dispose();
            opening=null;
            trace.Event("opening-entities-released",new { });
        }
        Dictionary<ulong,WorldTransfer.Building> buildings;
        OpeningQueues frozenQueues;
        internal Dictionary<ulong,ulong> FrozenCrew {get;private set;}
        internal float FrozenSeconds {get;private set;}
        List<WorldTransfer.Wall> frozenWalls;

        internal NativeWorldDriver(bool host,IWorldHooks hooks,LobbySelection selected,
            int version,int cells,SessionTrace trace)
        {
            this.host=host;
            this.hooks=hooks;
            this.selected=selected.Freeze();
            this.version=version;
            this.cells=cells;
            this.trace=trace;
            replica=hooks.Replica;
            CheckThread();
            if(!hooks.DecoderVerified || host!=(replica==null))
                throw new InvalidOperationException("Unverified native map contract");
            P type=N.Class(Manager);
            N.ExactMethod(N.Class(World),"get_EntityManager",false,Manager);
            N.ExactMethod(type,"get_World",false,World);
            N.ExactMethod(type,"get_Version",false,"System.Int32");
            N.ExactMethod(type,"CompleteAllJobs",false,"System.Void");
        }

        void CheckThread()
        {
            if(Thread.CurrentThread.ManagedThreadId!=owner ||
                !N.Bool(N.Static("UnityEngine.Object","CurrentThreadIsMainThread")))
                throw new InvalidOperationException("Outside native world thread");
        }

        internal void Guard(RootBoundary expected=RootBoundary.Simulation)
        {
            CheckThread();
            if(stopped || !hooks.DecoderVerified || !hooks.Armed(host,selected.Freeze()) ||
                expected==RootBoundary.None || hooks.CurrentBoundary!=expected || hooks.Replica!=replica)
                throw new InvalidOperationException("Native scheduling fence unavailable");
        }

        P Preflight()
        {
            Guard();
            var menu=hooks.Menu;
            if(submitted || menu==P.Zero) throw new InvalidOperationException("Unexpected world submission");
            var schema=NativeStart.Preflight(menu,selected.Freeze());
            Guard();
            if(menu!=hooks.Menu || schema.SaveVersion!=version || schema.FogCells!=cells)
                throw new InvalidOperationException("Native launch schema changed");
            return menu;
        }

        internal void BeginHost(Room room)
        {
            if(!host || !hooks.Game.CaptureContractVerified) throw new InvalidOperationException("Capture contract unavailable");
            P menu=Preflight();
            submitted=true;
            trace.Mark("start-new-game");
            try
            {
                NativeStart.BeginHost(menu,room,selected.Freeze(),()=>{
                    Guard();
                    return menu==hooks.Menu && hooks.Game.CaptureContractVerified &&
                        room.ConfirmedFrames(version,cells)==room.PartyRoster;
                });
            }
            catch
            {
                // Before StartNewGame the native owner destroys every
                // private settings object on failure. Once entered, even
                // an exception can leave those settings with the loader.
                if(!NativeStart.PendingStart)
                {
                    submitted=false;
                    trace.Event("host-start-not-submitted",new {tick=hooks.CompletedTick});
                }
                throw;
            }
        }

        internal P Handle { get { return binding==null ? P.Zero : binding.Root.Value; } }
        internal ulong RawSequence { get { return binding.RawSequence; } }
        internal bool MatchesWorld
        {
            get
            {
                return !stopped && binding!=null && hooks.WorldBinding==binding && hooks.OwnsWorld &&
                    (registered==null || hooks.Game==registered && registered.OpeningActors==Index) &&
                    sequence!=0 && hooks.WorldSequence==sequence && binding.Generation==sequence && binding.Matches();
            }
        }

        internal void CheckWorld(RootBoundary expected=RootBoundary.Simulation)
        {
            Guard(expected);
            if(!MatchesWorld)throw new InvalidOperationException("Native world replaced");
        }

        const string ActiveGame="Components.SingletonComponents.GameRunningSingleton";
        const string Unloading="Components.SingletonComponents.BeginGameWorldUnloadingSingleton";
        N.SingletonReader gameMarkers;
        ulong runningToken;
        int runningRevision;
        internal bool GameEnded {get;private set;}

        // The menu and the next map can share a Unity World. Follow the
        // marker's full entity generation across structural changes. Keep
        // neither a borrowed query nor a boxed component between boundaries.
        internal void CheckPlaying(bool markerOnly=false)
        {
            string stage="owner";
            try
            {
                CheckWorld();
                if(GameEnded || hooks.Game.Unloaded)throw new InvalidOperationException("World already unloaded");
                P world=Handle;
                using(var manager=new N.Ref(N.ExactObject(N.Call(world,"get_EntityManager"),N.Class(Manager))))
                {
                    P m=manager.Value;
                    stage="manager";
                    if(N.ValueCall(m,"get_World")!=world)throw new InvalidOperationException("Foreign game manager");
                    int revision=N.Int(N.ValueCall(m,"get_Version"));
                    if(!markerOnly && runningToken!=0 && runningRevision==revision)return;
                    if(gameMarkers==null)
                    {
                        N.ExactMethod(N.Class("Unity.Entities.EntityQuery"),"GetSingletonEntity",false,"Unity.Entities.Entity");
                        gameMarkers=new N.SingletonReader();
                    }
                    stage="unloading";
                    if(gameMarkers.Count(m,Unloading)!=0)throw new InvalidOperationException("Game unload requested");
                    stage="running";
                    ulong token;
                    P query=gameMarkers.Open(m,ActiveGame);
                    N.Ref holder=null;
                    try
                    {
                        holder=new N.Ref(query);
                        if(N.Int(N.ValueCall(holder.Value,"CalculateEntityCount"))!=1)
                            throw new InvalidOperationException("No unique running game");
                        using(var entity=new N.Ref(N.ExactObject(N.ValueCall(holder.Value,"GetSingletonEntity"),
                            N.Class("Unity.Entities.Entity"))))
                        {
                            token=N.ReadUInt64(N.Field(entity.Value,"m_RawData"));
                            if(markerOnly)
                            {
                                stage="marker-composition";
                                P count=N.ExactMethod(N.Class(Manager),"GetComponentCount",false,"System.Int32","Unity.Entities.Entity");
                                if(runningToken!=0 || !N.Bool(N.ValueCall(m,"Exists",N.Unbox(entity.Value))) ||
                                    N.Int(N.LoadInvoke(count,N.Unbox(m),N.Unbox(entity.Value)))!=1)
                                    throw new InvalidOperationException("Unexpected guest running entity");
                            }
                        }
                    }
                    finally
                    {
                        try {N.ValueCall(query,"Dispose");}
                        finally {if(holder!=null)holder.Dispose();}
                    }
                    stage="generation";
                    var launch=hooks as NativeLaunch;
                    if(token==0 || runningToken!=0 && token!=runningToken ||
                        host && launch!=null && token!=launch.HostGameToken ||
                        N.Int(N.ValueCall(m,"get_Version"))!=revision || N.ValueCall(m,"get_World")!=world)
                        throw new InvalidOperationException("Running game changed");
                    CheckWorld();
                    if(runningToken==0)trace.Event("running-world-bound",new {tick=hooks.CompletedTick,revision});
                    runningToken=token;
                    runningRevision=revision;
                }
            }
            catch
            {
                GameEnded=true;
                trace.Event("running-world-lost",new {stage,tick=hooks.CompletedTick});
                throw;
            }
        }

        void Pin()
        {
            Guard();
            if(submitted!=host || binding!=null || hooks.WorldSequence==0)
                throw new InvalidOperationException("Invalid native generation");
            binding=hooks.WorldBinding;
            sequence=hooks.WorldSequence;
            trace.World=sequence;
            CheckWorld();
            opening=new NativeOpening(binding,()=>CheckWorld());
            trace.Mark("bind-world",new { unitySequence=binding.RawSequence });
        }

        internal void BindReplica()
        {
            if(host || replica.Sequence!=0)throw new InvalidOperationException("Unexpected replica binding");
            Pin();
        }

        bool Isolated()
        {
            CheckWorld();
            return !host && replica.Sequence==sequence && replica.IsolatedAtBoundary &&
                hooks.SimulatedSteps==0;
        }

        // Never delegate parsing the received map to a game-specific reader.
        // WorldFiles has already locked and hashed both files. The hooks
        // still have to approve game-specific content and the load fence.
        public NativeSaveFacts ReadVerifiedWorld(Stream input,SessionManifest manifest,int[] frozenExplored,
            Action<int,float,float,float,float> unit)
        {
            if(stopped || manifest==null || manifest.Map!=selected.Map || manifest.Difficulty!=selected.Difficulty)
                throw new InvalidDataException("Wrong binary world selection");
            byte[] plain;
            var poses=new Dictionary<ulong,WorldTransfer.Building>();
            var orders=new OpeningQueues();
            var walls=new List<WorldTransfer.Wall>();
            var crew=new Dictionary<ulong,ulong>();
            var facts=WorldTransfer.Read(input,out plain,frozenExplored,unit,b=>{
                if(poses.Count>=BuildingRecord.MaxBuildings || poses.ContainsKey((ulong)b.Id))
                    throw new InvalidDataException("Invalid frozen building");
                poses.Add((ulong)b.Id,b);
            },orders.Add,walls.Add,seconds=>FrozenSeconds=seconds,(holder,id)=>crew.Add((ulong)id,(ulong)holder));
            foreach(var entry in crew)
            {
                var member=facts.References[(int)entry.Key];
                if(member.Kind!="citizens" || member.IsGhostCitizen!=true || !member.ObjectId.HasValue ||
                    facts.References[(int)entry.Value].IsEnemy!=false)
                    throw new InvalidDataException("Invalid frozen crew");
            }
            foreach(var value in facts.References.Values)
                if(value.Kind=="citizens" && value.IsGhostCitizen==true && value.RootUnitId>0 &&
                    facts.References[value.RootUnitId.Value].Kind=="units" && !crew.ContainsKey((ulong)value.ReferenceId))
                    throw new InvalidDataException("Invalid frozen crew");
            FrozenCrew=crew;
            if(facts.FogCells!=cells || facts.SaveVersion!=version || facts.Map!=manifest.Map ||
                facts.Difficulty!=manifest.Difficulty)throw new InvalidDataException("Wrong binary world selection");
            var budget=new WorldRecordReader();
            try { budget.CheckCapacity(plain); }
            catch
            {
                trace.Event("map-preflight-failed",new {budget.Stage,budget.OwnerId,budget.Key,budget.Elements});
                throw;
            }
            buildings=poses;
            frozenWalls=walls;
            frozenQueues=orders;
            trace.Event("world-directory",new { bytes=input.Length,plainBytes=plain.Length,entities=facts.References.Count,
                buildings=poses.Count,walls=walls.Count,crew=crew.Count,seconds=FrozenSeconds,
                cells=facts.FogCells,pickups=facts.PickableCount,budget.Elements });
            return facts;
        }

        // Catalog reads belong to the owner thread, outside network parsing.
        // The trusted map remains the source even if the UI has no building.
        internal void CheckOpening(MapReplica baseline,NativeSaveFacts facts)
        {
            Guard();
            NativePrefabs.Check(hooks.WorldBinding,facts,()=>Guard(),trace);
            NativeOpening.CheckSpellPayload(baseline.Spells);
            if(frozenQueues==null)throw new InvalidOperationException("Opening queue mismatch");
            frozenQueues.Verify(baseline.Commands,facts.PickableCount);
            trace.Event("opening-queues-verified",new {units=frozenQueues.Units,orders=frozenQueues.Count});
            if(buildings==null)throw new InvalidOperationException("Missing frozen buildings");
            var prefabs=new HashSet<int>();
            var fieldCounts=new Dictionary<ulong,int>();
            foreach(var item in facts.References.Values)
            {
                if(item.Kind!="farms")continue;
                ulong root=(ulong)item.Field.Parent;
                WorldTransfer.Building b;
                int count,prior;
                fieldCounts.TryGetValue(root,out prior);
                if(!buildings.TryGetValue(root,out b) ||
                    hooks.Game.Gameplay.FarmFieldPrefab(b.Prefab,out count)!=item.ObjectId ||
                    count>FarmFieldRecord.MaxFieldsPerFarm || prior>=count ||
                    !hooks.Game.Gameplay.KnownBuilding(item.ObjectId.Value))
                    throw new InvalidDataException("Unknown opening farm");
                fieldCounts[root]=prior+1;
            }
            foreach(var pair in buildings)
            {
                int expected,actual;
                int kind=hooks.Game.Gameplay.FarmFieldPrefab(pair.Value.Prefab,out expected);
                fieldCounts.TryGetValue(pair.Key,out actual);
                if(expected!=actual || (kind==0)!=(expected==0))
                    throw new InvalidDataException("Unknown opening farm");
            }
            foreach(var b in buildings.Values)
                if(prefabs.Add(b.Prefab) && !hooks.Game.Gameplay.KnownBuilding(b.Prefab))
                {
                    trace.Event("building-catalog-miss",new {id=b.Id,prefab=b.Prefab});
                    throw new InvalidDataException("Unknown opening building");
                }
            if(frozenWalls==null)throw new InvalidOperationException("Missing frozen walls");
            foreach(var link in frozenWalls)
                if(!hooks.Game.Gameplay.CanLinkWalls(buildings[(ulong)link.A].Prefab,buildings[(ulong)link.B].Prefab))
                    throw new InvalidDataException("Invalid frozen wall");
            foreach(var v in baseline.Objects)
            {
                if(facts.References[v.Id].Kind!="buildings")continue;
                WorldTransfer.Building b;
                if(!buildings.TryGetValue((ulong)v.Id,out b) || b.Prefab!=v.ObjectId ||
                    b.X!=v.X || b.Z!=v.Z || b.Health!=v.Health)
                    throw new InvalidDataException("Frozen building differs from world");
            }
            Guard();
            trace.Event("building-catalog-verified",new {count=buildings.Count,types=prefabs.Count,farms=fieldCounts.Count});
        }

        internal List<WorldTransfer.Wall> TakeWalls()
        {
            Guard();
            var result=frozenWalls;
            if(result==null)throw new InvalidOperationException("Missing frozen walls");
            frozenWalls=null;
            return result;
        }

        internal Dictionary<ulong,WorldTransfer.Building> TakeBuildings()
        {
            Guard();
            var result=buildings;
            if(result==null)throw new InvalidOperationException("Missing frozen buildings");
            buildings=null;
            return result;
        }

        Native.Ref ConstructReplica(Stream input, NativeSaveFacts facts,int[] explored)
        {
            var reader=new WorldRecordReader();
            try
            {
                var result=reader.RebuildReplica(input,facts,explored,Isolated,NativeSaveCodec.RewriteReplica);
                trace.Mark("map-rebuilt",new { reader.Objects,reader.Written,reader.Elements });
                return result;
            }
            catch
            {
                trace.Event("map-rebuild-failed",new { reader.Stage,reader.OwnerId,reader.Key,reader.Written });
                throw;
            }
        }

        internal void BeginReplica(string path,ulong tick,MapReplica baseline,NativeSaveFacts facts)
        {
            if(host || baseline==null || facts==null || !replica.IsolatedAtBoundary)
                throw new InvalidOperationException("Unprotected world load");
            P menu=Preflight();
            trace.FrozenTick=tick;
            if(!Isolated()) throw new InvalidOperationException("Replica fence lost");
            var registeredMap=hooks.Game as NativeMapWorld;
            if(registeredMap!=null && !registeredMap.CanBuildReplica)
                throw new InvalidOperationException("Map not admitted for replica construction");
            trace.Mark("materialize-verified-map");
            // The coordinator holds both read locks across this call. The
            // decoder constructs only the locally verified field allowlist.
            using(var input=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.Read))
            using(var container=ConstructReplica(input,facts,baseline.Explored))
            {
                if(container==null || container.Value==P.Zero || input.Position!=input.Length)
                    throw new InvalidDataException("Incomplete verified map construction");
                if(!Isolated() || hooks.Menu!=menu)
                    throw new InvalidOperationException("Replica fence lost");
                N.ExactObject(container.Value,N.Class("Utility.SaveContainer"));
                replica.BindMapping(map=>{
                    if(!loaderWindow || host || stopped || hooks.CurrentBoundary!=RootBoundary.Initialization ||
                        hooks.SimulatedSteps!=0 || hooks.WorldBinding!=binding || !binding.Matches())
                        throw new InvalidOperationException("Outside replica mapping window");
                    Opening.CopyLoaded(map,facts);
                    trace.Event("replica-mapping-copied",new {generation=sequence});
                });
                hooks.PrepareReplica(tick,baseline,facts);
                NativeOpening.CheckSpellPayload(baseline.Spells);
                frozenQueues.Verify(baseline.Commands,facts.PickableCount);
                if(!Isolated()) throw new InvalidOperationException("Replica fence lost");
                trace.Mark("native-load");
                // The local rebuild above creates no native load request.
                // From this call on even an exception may leave one alive.
                var approved=selected.Freeze();
                submitted=true;
                try { NativeLoad.Begin(menu,container.Value,approved,Isolated); }
                catch
                {
                    // Never drive the game unloader for a rejected preset
                    // or a fully unwound request. NativeLaunch still checks
                    // the original idle menu and isolation before release.
                    submitted=NativeLoad.PendingSubmission;
                    trace.Event(submitted?"guest-load-retained":"guest-load-not-submitted",
                        new {tick,generation=sequence});
                    throw;
                }
                if(!Isolated()) throw new InvalidOperationException("Replica fence lost");
                trace.Event("guest-load-submitted",new {tick,generation=sequence});
            }
        }

        void CheckReplica(RootBoundary phase)
        {
            CheckWorld(phase);
            if(host || !replica.IsolatedAtBoundary || replica.Sequence!=sequence || hooks.SimulatedSteps!=0)
                throw new InvalidOperationException("Replica fence lost");
        }

        internal void PumpReplica(RootBoundary phase)
        {
            CheckReplica(phase);
            if(phase==RootBoundary.Initialization)
            {
                if(replica.NeedsLoader)
                {
                    loaderWindow=true;
                    try { replica.LoadStep(); }
                    finally { loaderWindow=false; }
                    CheckReplica(phase);
                    if(replica.NeedsBinding) trace.Mark("loader-finished");
                }
                replica.BeforeInitialization();
            }
            else
            {
                if(replica.NeedsBinding) trace.Mark("apply-baseline");
                if(replica.NeedsStart) trace.Mark("deferred-start");
                applying=replica.NeedsBinding;
                try {replica.BeforeSimulation();}
                finally {applying=false;}
            }
            CheckReplica(phase);
        }

        internal bool TryFreezeHost()
        {
            Guard();
            if(!host || !submitted || binding!=null) throw new InvalidOperationException("Unexpected host freeze");
            if(!hooks.TryFenceGeneratedHost()) return false;
            Pin();
            return true;
        }

        internal FrozenFrame AfterGuestStart(FrozenFrame before)
        {
            CheckWorld();
            if(host || !replica.PartyStarted || hooks.SimulatedSteps!=0 || registered==null)
                throw new InvalidOperationException("Unexpected guest start");
            var after=ReadFrozen();
            if(before.EntityVersion==after.EntityVersion)return after;
            var launch=hooks as NativeLaunch;
            if(before.World!=after.World || before.Tick!=after.Tick || launch==null ||
                !launch.Loader.ConsumeRunMarker(before.EntityVersion,after.EntityVersion))
                throw new InvalidOperationException("Unexpected guest structural change");
            CheckPlaying(true);
            Opening.RecheckAfterStart(before.EntityVersion,after.EntityVersion);
            trace.Event("guest-running-marker",new {tick=before.Tick,previous=before.EntityVersion,current=after.EntityVersion});
            return after;
        }

        internal FrozenFrame ReadFrozen()
        {
            CheckWorld();
            if(!hooks.SchedulingFrozen || (!host && (!Isolated() || !replica.FrozenAndBound)))
                throw new InvalidOperationException("Native world not frozen");
            ulong tick=hooks.CompletedTick;
            P world=Handle;
            using(var manager=new N.Ref(N.ExactObject(N.Call(world,"get_EntityManager"),N.Class(Manager))))
            {
                P value=manager.Value;
                if(N.ValueCall(value,"get_World")!=world)
                    throw new InvalidOperationException("Foreign entity manager");
                if(!drained)
                {
                    trace.Mark("complete-jobs");
                    N.ValueCall(value,"CompleteAllJobs");
                    drained=true;
                    CheckWorld();
                }
                if(host && runningToken==0 && hooks is NativeLaunch)CheckPlaying();
                int revision=N.Int(N.ValueCall(value,"get_Version"));
                CheckWorld();
                if(host && hooks.FrozenRevision!=revision)
                    throw new InvalidOperationException("Host revision changed after generation");
                if(!hooks.SchedulingFrozen || tick!=hooks.CompletedTick || N.ValueCall(value,"get_World")!=world)
                    throw new InvalidOperationException("World changed while waiting for the party");
                return new FrozenFrame(sequence,tick,revision);
            }
        }

        // Only call after actual unload is observed, with the replacement
        // menu. NativeStart/Load independently reject a live loader.
        internal bool ReleaseAfterUnload(P menu)
        {
            CheckThread();
            if(!stopped)return false;
            if(replica!=null)
            {
                if(binding!=null && (binding!=hooks.WorldBinding || binding.Root.Value==P.Zero ||
                    binding.Generation!=replica.Sequence))
                    throw new InvalidOperationException("Lost original replica binding during unload");
                // An isolated guest can reject the pair before the loader
                // ever owns it. Do not drive the unloader against a busy menu.
                if(!submitted && replica.Sequence!=0 && !hooks.CanRelease)return false;
                if(!replica.UnloadStep())return false;
                ReleaseBinding();
            }
            if(!hooks.CanRelease)return false;
            return !submitted || (host ? NativeStart.ReleaseAfterUnload(menu) : NativeLoad.ReleaseAfterUnload(menu));
        }

        void ReleaseBinding()
        {
            // A launch owns this root through menu verification and callback drain.
            if(binding!=null && !(hooks is NativeLaunch))binding.Dispose();
            binding=null;
        }

        public void Dispose()
        {
            if(stopped) return;
            stopped=true;
            try
            {
                ReleaseOpening();
                if(Index==null)return;
                int reads=Index.Reads;
                try
                {
                    if(registered!=null && registered.OpeningActors==Index)registered.OpeningActors=null;
                }
                finally { registered=null;Index.Dispose();Index=null; }
                trace.Event("opening-index-released",new {reads});
            }
            finally
            {
                // UnloadStep still needs the guest's original inventory.
                if(replica==null || replica.Sequence==0)ReleaseBinding();
            }
        }
    }
}
