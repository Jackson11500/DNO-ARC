using System;
using System.Collections.Generic;
using System.IO;
using Components;
using Components.RawComponents;
using Components.SharedContainerSingletons;
using Components.SingletonComponents;
using DnoCoop.Core;
using Systems;
using Systems.GameStateSystems;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Rendering;
using Unity.Transforms;
using Utility;

namespace DnoCoop.GameAdapter {
public sealed partial class SceneWorld {
    // FairyCheatSystem owns one visiting fairy. It has no Health and therefore
    // never enters the actor catalog. Only its root mesh is replicated here.
    EntityQuery fairyQuery, fairyClock;
    Entity fairyReplica;
    SceneSync.Record lastFairy, drawnFairy;
    string fairyKey = "f";
    readonly FairyHistory fairyHistory = new FairyHistory();

    // These three temporary meshes use the same world-space shape and shader
    // lifetime as mass-heal visuals. Register only the active perk's recipes,
    // before the existing catalog validates and seals them on both peers.
    public static void RegisterFairyEffects(Dictionary<int,byte> requests, World world, HashSet<string> allowed){
        var em = world.EntityManager;
        using(var perks=em.CreateEntityQuery(ComponentType.ReadOnly<PerkContainerSingleton>())){
            if(perks.CalculateEntityCount()!=1) return;
            var data=em.GetComponentObject<PerkContainerSingleton>(perks.GetSingletonEntity()).Container.FairyPerk;
            if(data.fairyPrefabId<=0) return;
            var map=ComponentSystemBaseManagedComponentExtensions.GetSingleton<PrefabsMapSingleton>(world.GetExistingSystem<SharedContainersSystem>()).prefabsMap;
            Entity root;
            if(!map.TryGetValue(data.fairyPrefabId,out root)||!em.Exists(root)||!em.HasComponent<Fairy>(root)) return;
            foreach(var effect in new[]{data.spawnEffect,data.magicEffect,data.despawnEffect}){
                Entity e;
                int id=effect.effectPrefab;
                if(id<=0 || !(effect.lifetime>0 && effect.lifetime<=30) || !map.TryGetValue(id,out e) ||
                    !CanRegisterFairyEffect(em,e,id,allowed)) continue;
                byte existing;
                requests.TryGetValue(id,out existing);
                requests[id]=(byte)(existing|2);
            }
        }
    }

    // Optional visuals with unfamiliar gameplay components or child entities
    // must not prevent a map from loading. Keep the original effect checks too.
    static bool CanRegisterFairyEffect(EntityManager em, Entity e, int id, HashSet<string> allowed){
        if(!em.Exists(e) || !em.HasComponent<Prefab>(e) || !em.HasComponent<ObjectId>(e) ||
            em.GetComponentData<ObjectId>(e).value!=id ||
            !em.HasComponent<Translation>(e) || !em.HasComponent<Rotation>(e) ||
            !em.HasComponent<RenderMesh>(e) || !em.HasComponent<LinkedEntityGroup>(e)) return false;
        var group=em.GetBuffer<LinkedEntityGroup>(e);
        if(group.Length!=1 || group[0].Value!=e) return false;
        if(em.HasComponent<NonUniformScale>(e) && !math.all(math.isfinite(em.GetComponentData<NonUniformScale>(e).Value))) return false;
        using(var types=em.GetComponentTypes(e))
            foreach(var type in types) if(!allowed.Contains(type.GetManagedType().FullName)) return false;
        return true;
    }

    void InitializeFairy(){
        fairyQuery = manager.CreateEntityQuery(new EntityQueryDesc {
            All = new[]{ ComponentType.ReadOnly<Fairy>() },
            Options = EntityQueryOptions.IncludeDisabled
        });
        if(host) fairyClock = manager.CreateEntityQuery(ComponentType.ReadOnly<CurrentSessionTimeSingleton>());
    }

    Entity NativeFairy(){
        int count = fairyQuery.CalculateEntityCount();
        if(count>1) throw new InvalidDataException("Multiple native fairies in a singleton world");
        return count==0 ? Entity.Null : fairyQuery.GetSingletonEntity();
    }

    public static bool SameFairy(SceneSync.Record a, SceneSync.Record b){
        return a!=null && a.Action==b.Action &&
            (b.Action==SceneSync.FairyGone || (Same(a,b) && a.Loop==b.Loop));
    }

    void ScanFairy(){
        Entity e = NativeFairy();
        SceneSync.Record r;
        if(e==Entity.Null){
            if(lastFairy!=null && lastFairy.Action==SceneSync.FairyGone) return;
            // Always include an explicit absence in a fresh baseline so a
            // restored guest cannot keep a visitor the host no longer has.
            r = new SceneSync.Record {Action=SceneSync.FairyGone, Id=1};
        }else{
            float3 p = manager.GetComponentData<Translation>(e).Value;
            float4 q = manager.GetComponentData<Rotation>(e).Value.value;
            r = new SceneSync.Record {
                Action=SceneSync.FairyPose, Id=1, Prefab=manager.GetComponentData<ObjectId>(e).value,
                X=p.x, Y=p.y, Z=p.z, Qx=q.x, Qy=q.y, Qz=q.z, Qw=q.w,
                Animation=manager.GetComponentData<MmAnimationPropertyType>(e).Value,
                Start=manager.GetComponentData<MmAnimationPropertyTime>(e).Value,
                Loop=manager.GetComponentData<MmAnimationPropertyLoop>(e).Value,
                Flags=(byte)((manager.HasComponent<Disabled>(e)||manager.HasComponent<DisableRendering>(e))?4:0)
            };
            if(SameFairy(lastFairy,r)) return;
            r.HostTime = fairyClock.GetSingleton<CurrentSessionTimeSingleton>().elapsedTime;
        }
        PublishFairy(r);
    }

    void PublishFairy(SceneSync.Record r){
        Queue(r);
        // Coalesce pending positions within one visit only. A new arrival
        // cannot overwrite a departure waiting for reliable world credits.
        if(r.Action==SceneSync.FairyGone) fairyKey = "f"+r.Version;
        if(lastFairy==null || lastFairy.Action!=r.Action) AuditFairy(r);
        lastFairy = r;
    }

    void AuditFairy(SceneSync.Record r){
        audit(new Dictionary<string,object>{{"action",host?"authoritativeFairy":"replicaFairy"},
            {"present",r.Action==SceneSync.FairyPose},{"version",r.Version},{"prefab",r.Prefab}});
    }

    void ClearFairy(){
        if(fairyReplica!=Entity.Null && manager.Exists(fairyReplica) && manager.HasComponent<Fairy>(fairyReplica))
            manager.DestroyEntity(fairyReplica);
        fairyReplica = Entity.Null;
        drawnFairy = null;
        fairyHistory.Clear();
    }

    void ApplyFairy(SceneSync.Record r){
        // LoadFairy can already have restored the mesh from a checkpoint.
        // Adopt exactly that entity, excluding prefab entities from the query.
        if(fairyReplica==Entity.Null || !manager.Exists(fairyReplica)) fairyReplica = NativeFairy();
        if(r.Action==SceneSync.FairyGone){
            ClearFairy();
            AuditFairy(r);
            return;
        }
        if(fairyReplica!=Entity.Null && manager.GetComponentData<ObjectId>(fairyReplica).value!=r.Prefab)
            ClearFairy();
        if(fairyReplica==Entity.Null){
            Entity prefab;
            if(!GameState.PrefabsMap.TryGetValue(r.Prefab,out prefab) || !manager.Exists(prefab) ||
                !manager.HasComponent<Prefab>(prefab) || !manager.HasComponent<Fairy>(prefab) ||
                manager.GetComponentData<ObjectId>(prefab).value!=r.Prefab)
                throw new InvalidDataException("Unknown fairy content recipe");
            fairyReplica = manager.Instantiate(prefab);
            drawnFairy = null;
            fairyHistory.Clear();
        }
        fairyHistory.Push(r);
        if(drawnFairy==null){
            Flag<Disabled>(fairyReplica,false);
            RenderFairy(r.HostTime);
            AuditFairy(r);
        }
    }

    // Same presentation clock as NetworkWorld.Render. No navigation, cooldown,
    // resource generation, collection, fog calculation or prediction on guests.
    public void RenderFairy(float time){
        if(host || fairyReplica==Entity.Null || !manager.Exists(fairyReplica)) return;
        SceneSync.Record a,b;
        float t = fairyHistory.Sample(time,out a,out b);
        float3 p = math.lerp(new float3(a.X,a.Y,a.Z),new float3(b.X,b.Y,b.Z),t);
        quaternion q = math.slerp(new quaternion(a.Qx,a.Qy,a.Qz,a.Qw),new quaternion(b.Qx,b.Qy,b.Qz,b.Qw),t);
        manager.SetComponentData(fairyReplica,new Translation{Value=p});
        manager.SetComponentData(fairyReplica,new Rotation{Value=q});
        manager.SetComponentData(fairyReplica,new LocalToWorld{Value=float4x4.TRS(p,q,new float3(1))});
        var frame = t<1 ? a : b;
        if(drawnFairy==frame) return;
        if(drawnFairy==null || frame.Flags!=drawnFairy.Flags)
            Flag<DisableRendering>(fairyReplica,(frame.Flags&4)!=0);
        if(drawnFairy==null || frame.Animation!=drawnFairy.Animation || frame.Start!=drawnFairy.Start || frame.Loop!=drawnFairy.Loop)
            ReplicaPresentation.ApplyAnimation(manager,fairyReplica,frame.Animation,frame.Start,frame.Loop!=0);
        drawnFairy = frame;
    }

    public sealed class FairyHistory {
        readonly SceneSync.Record[] frames = new SceneSync.Record[4];
        int count;
        public void Clear(){ Array.Clear(frames,0,frames.Length); count=0; }
        public void Push(SceneSync.Record r){
            if(count>0 && (frames[count-1].HostTime>=r.HostTime || frames[count-1].Prefab!=r.Prefab)) Clear();
            if(count==frames.Length){
                Array.Copy(frames,1,frames,0,count-1);
                count--;
            }
            frames[count++] = r;
        }
        public float Sample(float time,out SceneSync.Record a,out SceneSync.Record b){
            int i=0;
            while(i+1<count && frames[i+1].HostTime<=time) i++;
            a=frames[i];
            b=i+1<count ? frames[i+1] : a;
            return a==b ? 1f : Math.Max(0f,(time-a.HostTime)/(b.HostTime-a.HostTime));
        }
    }

    void DisposeFairy(){
        if(host) fairyClock.Dispose();
        else if(world.IsCreated) ClearFairy();
        fairyQuery.Dispose();
    }
}
}
