using System;
using System.Linq;
using System.Collections.Generic;
using System.IO;
using Components;
using Components.Commands;
using Components.Commands.UnitCommands;
using Components.RawComponents;
using Components.RawComponents.ResearchComponents;
using Components.SharedContainerSingletons;
using Components.SingletonComponents;
using Components.SystemStateComponents;
using DnoCoop.Core;
using Systems;
using Systems.ConstructionSystems;
using Systems.GameStateSystems;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Rendering;
using Unity.Transforms;
using Utility;
using Utility.EnumsStorage;
using Utility.NativeContainers;
namespace DnoCoop.GameAdapter {
// Only the authority observes lifecycle changes. Replica entities are presentation
// copies; economy, AI, damage, collection and native death processors stay gated.
public sealed partial class SceneWorld : IDisposable {
    // Only this synchronous authority commit may bypass the ordinary pause
    // gate for native vegetation cleanup. Never grant it to another system or
    // thread, and always restore the prior scope when native cleanup throws.
    [ThreadStatic] static ComponentSystemBase constructionCleanup;
    public static bool IsConstructionCleanup(ComponentSystemBase system){return system!=null&&Object.ReferenceEquals(system,constructionCleanup);}
    readonly World world;
    readonly EntityManager manager;
    readonly Action<object> audit;
    readonly Dictionary<Entity,ulong> actors;
    // Native cleanup includes cleanable decorations as well as resource vegetation.
    // All identities come from the same save/bootstrap mapping, never query ordering.
    sealed class StaticSet {
        public readonly byte Action;
        public readonly GlobalMapCellFlags Mask;
        public readonly Dictionary<ulong,Entity> Entities=new Dictionary<ulong,Entity>();
        public readonly Dictionary<ulong,float3> Positions=new Dictionary<ulong,float3>();
        public EntityQuery Query;
        public StaticSet(byte action,GlobalMapCellFlags mask){Action=action;Mask=mask;}
    }
    readonly StaticSet trees=new StaticSet(SceneSync.TreeRemoved,GlobalMapCellFlags.SingleTree|GlobalMapCellFlags.HardForest|GlobalMapCellFlags.LightForest);
    readonly StaticSet berries=new StaticSet(SceneSync.BerryRemoved,GlobalMapCellFlags.BerryBush);
    readonly StaticSet decorations=new StaticSet(SceneSync.DecorationRemoved,0);
    readonly Dictionary<Entity,ulong> corpseIds=new Dictionary<Entity,ulong>();
    readonly Dictionary<ulong,Entity> corpses=new Dictionary<ulong,Entity>();
    readonly Dictionary<ulong,SceneSync.Record> sent=new Dictionary<ulong,SceneSync.Record>();
    readonly Dictionary<string,SceneSync.Record> pending=new Dictionary<string,SceneSync.Record>();
    readonly Queue<string> order=new Queue<string>();
    readonly SceneSync.Ledger ledger=new SceneSync.Ledger();
    EntityQuery deadQuery;
    readonly HashSet<Entity> liveTrees=new HashSet<Entity>();
    readonly List<ulong> removedTrees=new List<ulong>();
    double nextTreeScan;
    GlobalMap map;
    bool initialized,host,baselineSent;
    ulong nextCorpse=1,revision;
    double nextScan;
    public SceneWorld(World world,Dictionary<Entity,ulong> actors,Action<object> audit){this.world=world;manager=world.EntityManager;this.actors=actors;this.audit=audit;}
    public void Initialize(ReplicaRestore restore,bool authority){
        if(initialized){if(host!=authority)throw new InvalidOperationException("Scene authority changed");return;}
        host=authority;manager.CompleteAllJobs();
        map=ComponentSystemBaseManagedComponentExtensions.GetSingleton<GlobalMapFriendlySingleton>(world.GetExistingSystem<SharedContainersSystem>()).Container;
        foreach(var pair in restore.Entities){
            Entity e=pair.Value;if(!manager.Exists(e))continue;
            StaticSet set=manager.HasComponent<Tree>(e)?trees:manager.HasComponent<BerryBush>(e)?berries:manager.HasComponent<CleanableDecoration>(e)?decorations:null;
            if(set!=null&&manager.HasComponent<Translation>(e)){set.Entities.Add(pair.Key,e);set.Positions.Add(pair.Key,manager.GetComponentData<Translation>(e).Value);}
            if(restore.IsCorpseReference(pair.Key)){corpses.Add(pair.Key,e);corpseIds.Add(e,pair.Key);nextCorpse=Math.Max(nextCorpse,pair.Key+1);}
        }
        deadQuery=manager.CreateEntityQuery(new EntityQueryDesc{All=new[]{ComponentType.ReadOnly<Dead>(),ComponentType.ReadOnly<ObjectId>(),ComponentType.ReadOnly<Translation>(),ComponentType.ReadOnly<Rotation>()},Options=EntityQueryOptions.IncludeDisabled});
        trees.Query=manager.CreateEntityQuery(new EntityQueryDesc{All=new[]{ComponentType.ReadOnly<Tree>()},Options=EntityQueryOptions.IncludeDisabled});
        berries.Query=manager.CreateEntityQuery(new EntityQueryDesc{All=new[]{ComponentType.ReadOnly<BerryBush>()},Options=EntityQueryOptions.IncludeDisabled});
        decorations.Query=manager.CreateEntityQuery(new EntityQueryDesc{All=new[]{ComponentType.ReadOnly<CleanableDecoration>()},Options=EntityQueryOptions.IncludeDisabled});
        InitializeFairy();
        initialized=true;audit(new Dictionary<string,object>{{"action","sceneReplicationInitialized"},{"authority",host},{"trees",trees.Entities.Count},{"berries",berries.Entities.Count},{"decorations",decorations.Entities.Count},{"corpses",corpses.Count}});
    }
    static Packet Packet(uint epoch,SceneSync.Record r){return new Packet{Kind=(MessageKind)SceneSync.Kind,Epoch=epoch,Scene=r};}
    public Packet[] Baseline(Packet[] original,uint epoch){
        if(!initialized||!host||baselineSent)throw new InvalidOperationException("Invalid scene baseline stage");
        var result=new List<Packet>(original);result.Add(Packet(epoch,new SceneSync.Record{Action=SceneSync.Begin,Id=(ulong)trees.Entities.Count,BerryCount=berries.Entities.Count,DecorationCount=decorations.Entities.Count,Version=++revision}));
        Scan(0);while(order.Count>0)result.Add(Packet(epoch,Take()));
        result.Add(Packet(epoch,new SceneSync.Record{Action=SceneSync.End,Version=++revision}));baselineSent=true;return result.ToArray();
    }
    void Queue(SceneSync.Record r){
        r.Version=++revision;r.Validate();
        string key=SceneSync.IsFairy(r.Action)?fairyKey:(SceneSync.IsRemoval(r.Action)?r.Action.ToString():"c")+":"+r.Id;
        if(!pending.ContainsKey(key)){if(order.Count>=200000)throw new InvalidOperationException("Scene pending limit");order.Enqueue(key);}pending[key]=r;
    }
    SceneSync.Record Take(){string key=order.Dequeue();var r=pending[key];pending.Remove(key);return r;}
    public IEnumerable<Packet> Capture(IEnumerable<Packet> original,uint epoch,double now,int credits,bool globals){
        var result=new List<Packet>();
        if(initialized&&host&&baselineSent&&globals){
            manager.CompleteAllJobs();if(now>=nextScan){nextScan=now+0.1;Scan(now);}
            int budget=Math.Min(16,Math.Max(0,credits));while(budget-->0&&order.Count>0)result.Add(Packet(epoch,Take()));
        }
        result.AddRange(original);return result;
    }
    SceneSync.Record CaptureCorpse(ulong id,Entity e){
        float3 p=manager.GetComponentData<Translation>(e).Value;float4 q=manager.GetComponentData<Rotation>(e).Value.value;
        float3 scale=manager.HasComponent<NonUniformScale>(e)?manager.GetComponentData<NonUniformScale>(e).Value:new float3(1);
        Dead dead=manager.GetComponentData<Dead>(e);ulong actor;actors.TryGetValue(e,out actor);
        var r=new SceneSync.Record{Action=SceneSync.Corpse,Id=id,Actor=actor,Prefab=manager.GetComponentData<ObjectId>(e).value,X=p.x,Y=p.y,Z=p.z,Qx=q.x,Qy=q.y,Qz=q.z,Qw=q.w,Sx=scale.x,Sy=scale.y,Sz=scale.z,Death=dead.deadTime};
        bool animation=manager.HasComponent<MmAnimationPropertyType>(e)&&manager.HasComponent<MmAnimationPropertyTime>(e);
        if(animation){r.Flags|=1;r.Animation=manager.GetComponentData<MmAnimationPropertyType>(e).Value;r.Start=manager.GetComponentData<MmAnimationPropertyTime>(e).Value;}
        if(manager.HasComponent<HideUnitInFog>(e)){r.Flags|=2;r.Fog=manager.GetComponentData<HideUnitInFog>(e).Value;}
        if(manager.HasComponent<Disabled>(e)||manager.HasComponent<DisableRendering>(e))r.Flags|=4;
        // At the first boundary the native death job may not have selected animation yet.
        // Use the same content-derived death animation, then follow subsequent host samples.
        if(animation&&!manager.HasComponent<DeadProcessed>(e)&&manager.HasComponent<HealthBase>(e)){
            float4 lengths=DeathLengths(manager.GetComponentData<HealthBase>(e));
            if(dead.alternateDead&&lengths.y>0)r.Animation=14;else if(lengths.x>0)r.Animation=13;else r.Animation=0;r.Start=dead.deadTime;
        }
        return r;
    }
    static bool Same(SceneSync.Record a,SceneSync.Record b){return a.Prefab==b.Prefab&&a.Flags==b.Flags&&a.X==b.X&&a.Y==b.Y&&a.Z==b.Z&&a.Qx==b.Qx&&a.Qy==b.Qy&&a.Qz==b.Qz&&a.Qw==b.Qw&&a.Sx==b.Sx&&a.Sy==b.Sy&&a.Sz==b.Sz&&a.Animation==b.Animation&&a.Start==b.Start&&a.Fog==b.Fog&&a.Death==b.Death;}
    static unsafe float4 DeathLengths(HealthBase health){return ((Components.Structs.HealthBaseData*)health.value.GetUnsafePtr())->deathAnimationLength;}
    void ScanRemoved(StaticSet set){
        liveTrees.Clear();removedTrees.Clear();
        using(var alive=set.Query.ToEntityArray(Allocator.TempJob))foreach(Entity e in alive)liveTrees.Add(e);
        foreach(var pair in set.Entities){
            if(liveTrees.Contains(pair.Value))continue;
            float3 p=set.Positions[pair.Key];int2 cell=(int2)math.floor(p.xz/map.CellSize)+map.MapFullCellSizeHalf;int index=cell.y*map.MapFullCellSize+cell.x;
            int flags=0;if(set.Mask==0||cell.x<0||cell.y<0||cell.x>=map.MapFullCellSize||cell.y>=map.MapFullCellSize||index>=map.FullCellMap.Length)index=-1;else flags=(int)(map.FullCellMap[index]&set.Mask);
            Queue(new SceneSync.Record{Action=set.Action,Id=pair.Key,Cell=index,CellFlags=flags});removedTrees.Add(pair.Key);
        }
        foreach(ulong id in removedTrees){set.Entities.Remove(id);set.Positions.Remove(id);}
    }
    void Scan(double now){
        ScanFairy();
        if(now>=nextTreeScan){nextTreeScan=now+0.5;ScanRemoved(trees);ScanRemoved(berries);ScanRemoved(decorations);}
        using(var all=deadQuery.ToEntityArray(Allocator.TempJob))foreach(Entity e in all){
            if(!manager.HasComponent<UnitBase>(e)&&!manager.HasComponent<Citizen>(e))continue;
            ulong id;if(!corpseIds.TryGetValue(e,out id)){id=nextCorpse++;corpseIds.Add(e,id);corpses.Add(id,e);}
            var r=CaptureCorpse(id,e);SceneSync.Record old;if(!sent.TryGetValue(id,out old)||!Same(old,r)){Queue(r);sent[id]=r;}
        }
        foreach(var pair in corpses.ToArray())if(!manager.Exists(pair.Value)||!manager.HasComponent<Dead>(pair.Value)){
            Queue(new SceneSync.Record{Action=SceneSync.CorpseRemoved,Id=pair.Key});corpses.Remove(pair.Key);corpseIds.Remove(pair.Value);sent.Remove(pair.Key);
        }
    }
    public bool Apply(Packet packet){
        if((byte)packet.Kind!=SceneSync.Kind)return false;
        if(!initialized||host)throw new InvalidDataException("Scene packet on authority or before catalog");
        var r=packet.Scene;if(r==null)throw new InvalidDataException("Scene payload missing");
        if(r.Action==SceneSync.Begin&&(r.Id!=(ulong)trees.Entities.Count||r.BerryCount!=berries.Entities.Count||r.DecorationCount!=decorations.Entities.Count))throw new InvalidDataException("Scene vegetation bootstrap mapping differs");
        if(!ledger.Accept(r))return true;manager.CompleteAllJobs();
        if(r.Action==SceneSync.Begin||r.Action==SceneSync.End)return true;
        if(SceneSync.IsFairy(r.Action)){ApplyFairy(r);return true;}
        if(SceneSync.IsRemoval(r.Action)){
            StaticSet set=r.Action==SceneSync.TreeRemoved?trees:r.Action==SceneSync.BerryRemoved?berries:decorations;
            Entity e;if(!set.Entities.TryGetValue(r.Id,out e))throw new InvalidDataException("Unknown vegetation identity");
            if(r.Cell>=map.FullCellMap.Length||(r.CellFlags&~(int)set.Mask)!=0)throw new InvalidDataException("Vegetation map delta invalid");
            if(manager.Exists(e))manager.DestroyEntity(e);
            if(r.Cell>=0){var cells=map.FullCellMap;cells[r.Cell]=(cells[r.Cell]&~set.Mask)|(GlobalMapCellFlags)r.CellFlags;}
            manager.CreateEntity(ComponentType.ReadWrite<MinimapUpdateTask>());
            // Retain identity for duplicate/reordered delivery; the version ledger makes it idempotent.
            audit(new Dictionary<string,object>{{"action",r.Action==SceneSync.TreeRemoved?"replicaTreeRemoved":r.Action==SceneSync.BerryRemoved?"replicaBerryRemoved":"replicaDecorationRemoved"},{"id",r.Id}});return true;
        }
        Entity corpse;
        if(r.Action==SceneSync.CorpseRemoved){if(corpses.TryGetValue(r.Id,out corpse)){if(manager.Exists(corpse))manager.DestroyEntity(corpse);corpses.Remove(r.Id);}return true;}
        if(!corpses.TryGetValue(r.Id,out corpse)||!manager.Exists(corpse)){
            Entity prefab;if(!GameState.PrefabsMap.TryGetValue(r.Prefab,out prefab)||(!manager.HasComponent<UnitBase>(prefab)&&!manager.HasComponent<Citizen>(prefab)))throw new InvalidDataException("Unknown corpse content recipe");
            corpse=manager.Instantiate(prefab);corpses[r.Id]=corpse;
        }
        Set(corpse,new Dead(r.Death));Set(corpse,default(DeadProcessed));
        Remove<Selected>(corpse);Remove<ParentBuildingState>(corpse);Remove<GhostCitizen>(corpse);
        if(manager.HasComponent<Health>(corpse)){var h=manager.GetComponentData<Health>(corpse);h.currentHealth=0;manager.SetComponentData(corpse,h);}
        if(manager.HasComponent<HealthBarReference>(corpse)){Entity bar=manager.GetComponentData<HealthBarReference>(corpse).Bar;if(manager.Exists(bar))Flag<Disabled>(bar,true);}
        Set(corpse,new Translation{Value=new float3(r.X,r.Y,r.Z)});Set(corpse,new Rotation{Value=new quaternion(r.Qx,r.Qy,r.Qz,r.Qw)});Set(corpse,new NonUniformScale{Value=new float3(r.Sx,r.Sy,r.Sz)});
        Set(corpse,new LocalToWorld{Value=float4x4.TRS(new float3(r.X,r.Y,r.Z),new quaternion(r.Qx,r.Qy,r.Qz,r.Qw),new float3(r.Sx,r.Sy,r.Sz))});
        Flag<Disabled>(corpse,false);Flag<DisableRendering>(corpse,(r.Flags&4)!=0);
        if((r.Flags&1)!=0){Set(corpse,new MmAnimationPropertyType{Value=r.Animation});Set(corpse,new MmAnimationPropertyTime{Value=r.Start});Set(corpse,MmAnimationPropertyLoop.Create(false));}
        if((r.Flags&2)!=0)Set(corpse,new HideUnitInFog{Value=r.Fog});
        return true;
    }
    void Set<T>(Entity e,T value)where T:struct,IComponentData{if(manager.HasComponent<T>(e))manager.SetComponentData(e,value);else manager.AddComponentData(e,value);}
    void Remove<T>(Entity e)where T:struct,IComponentData{if(manager.HasComponent<T>(e))manager.RemoveComponent<T>(e);}
    void Flag<T>(Entity e,bool on)where T:struct,IComponentData{if(on){if(!manager.HasComponent<T>(e))manager.AddComponent<T>(e);}else Remove<T>(e);}
    public void FinishBaseline(){if(!ledger.Complete||!ledger.HasFairyState())throw new InvalidDataException("Scene baseline incomplete");}
    public void Dispose(){if(initialized){DisposeFairy();deadQuery.Dispose();trees.Query.Dispose();berries.Query.Dispose();decorations.Query.Dispose();}if(initialized&&!host&&world.IsCreated)foreach(Entity e in corpses.Values)if(manager.Exists(e))manager.DestroyEntity(e);corpses.Clear();}
    public static bool NeedsConstructionCleanup(CommandResult result){return result!=null&&result.Applied>0&&(result.Code==ResultCode.Committed||result.Code==ResultCode.Partial);}
    public static CommandResult CleanupConstruction(CommandResult result,ConstructionSystem native,Action<object> audit){
        // Commit is the authority command path; preview/check and replica Apply never call this.
        // Native jobs have already marked the exact occupied map cells and played back their ECB.
        if(!NeedsConstructionCleanup(result))return result;
        var world=native.World;world.EntityManager.CompleteAllJobs();
        var cleanup=world.GetExistingSystem<TreeCleanupSystem>();
        if(cleanup==null)throw new InvalidOperationException("Native tree cleanup was not initialized by the game loader");
        var previous=constructionCleanup;
        try{constructionCleanup=cleanup;cleanup.Update();}
        finally{constructionCleanup=previous;}
        audit(new Dictionary<string,object>{{"action","constructionVegetationCleaned"},{"applied",result.Applied},{"result",result.Code.ToString()}});
        return result;
    }
    public static bool HasRange(ref EntityManager manager,Entity e){return manager.HasComponent<WorkRadius>(e)||manager.HasComponent<FoodConsumingAffector>(e)||manager.HasComponent<ProduceSpeedAffector>(e)||manager.HasComponent<MaxHousematesAffector>(e)||manager.HasComponent<ArmyLimiterAffector>(e);}
    public static EntityQuery RangeQuery(ref EntityManager manager,EntityQueryDesc[] unused){
        return manager.CreateEntityQuery(new EntityQueryDesc{
            All=new[]{ComponentType.ReadOnly<Selected>(),ComponentType.ReadOnly<BuildingBase>(),ComponentType.ReadOnly<Translation>()},
            Any=new[]{ComponentType.ReadOnly<WorkRadius>(),ComponentType.ReadOnly<FoodConsumingAffector>(),ComponentType.ReadOnly<ProduceSpeedAffector>(),ComponentType.ReadOnly<MaxHousematesAffector>(),ComponentType.ReadOnly<ArmyLimiterAffector>()},
            None=new[]{ComponentType.ReadOnly<Dead>(),ComponentType.ReadOnly<DelayedDestroy>(),ComponentType.ReadOnly<CurrentBuildingForConstruction>()}
        });
    }
    public static unsafe WorkRadius RangeData(ref EntityManager manager,Entity e){
        if(manager.HasComponent<WorkRadius>(e))return manager.GetComponentData<WorkRadius>(e);
        int radius=0;
        if(manager.HasComponent<FoodConsumingAffector>(e)){
            radius=manager.GetComponentData<FoodConsumingAffector>(e).GetData().radius;
            if(manager.HasComponent<ResearchAffectedData>(e)){
                Entity affect=manager.GetComponentData<ResearchAffectedData>(e).affect;
                if(manager.Exists(affect)&&manager.HasComponent<ResearchFoodConsumingAffectData>(affect))radius=manager.GetComponentData<ResearchFoodConsumingAffectData>(affect).value.radius;
            }
        }else if(manager.HasComponent<ProduceSpeedAffector>(e))radius=((Components.Structs.AffectorParametersFloat*)manager.GetComponentData<ProduceSpeedAffector>(e).AffectorParameters.GetUnsafePtr())->radius;
        else if(manager.HasComponent<MaxHousematesAffector>(e))radius=((Components.Structs.AffectorParametersInt*)manager.GetComponentData<MaxHousematesAffector>(e).AffectorParameters.GetUnsafePtr())->radius;
        else if(manager.HasComponent<ArmyLimiterAffector>(e))radius=((Components.Structs.AffectorParametersFloat*)manager.GetComponentData<ArmyLimiterAffector>(e).AffectorParameters.GetUnsafePtr())->radius;
        return new WorkRadius{Value=radius};
    }
    // Garrison units stand on an unwalkable building cell. Use their authoritative
    // exit point to choose a navigation area; never teleport or relax target validation.
    public static int FormationArea(ref GlobalMap map,float2 position,EntityManager manager,Entity unit,CommandEnvelope command){
        if(command.Operation==Operation.LeaveTowerMove&&manager.HasComponent<UnitOnTower>(unit)){
            Entity holder=manager.GetComponentData<UnitOnTower>(unit).PlacesHolder;
            if(!manager.Exists(holder)||!manager.HasComponent<PlaceTowerReference>(holder))return -1;
            Entity tower=manager.GetComponentData<PlaceTowerReference>(holder).Value;
            if(!manager.Exists(tower)||!manager.HasComponent<BuildingBase>(tower))return -1;
            var edge=new BuildingEdgeUtility(Unity.Mathematics.Random.CreateFromIndex((uint)(command.Sequence%uint.MaxValue)),map,Allocator.Temp);
            try{float2 exit;if(!edge.GetClosestPoint(new float2(command.X,command.Z),manager.GetComponentData<BuildingBase>(tower),out exit))return -1;return map.GetAreaIdByPosition(exit);}finally{edge.Dispose();}
        }
        return map.GetAreaIdByPosition(position);
    }
}
}
