using System;
using System.Diagnostics;
using DnoCoop.Core;
using N=DnoCoop.Il2Cpp.Native;
using P=System.IntPtr;

namespace DnoCoop.Il2Cpp
{
    internal sealed partial class TownSession
    {
        struct PlacedSite
        {
            internal ulong Token;
            internal int Prefab;
        }
        readonly System.Collections.Generic.Dictionary<ulong,PlacedSite> placedSites=
            new System.Collections.Generic.Dictionary<ulong,PlacedSite>();

        // Only roots we instantiated can take the direct removal path.
        // The port still owns complex linked groups and opening entities.
        bool RemoveConstruction(ulong id,ulong version)
        {
            PlacedSite site;
            if(!placedSites.TryGetValue(id,out site))return false;
            return units.RemoveConstruction(world,id,site.Token,site.Prefab,version);
        }

        void CheckRemovedSite(ulong id,ulong version)
        {
            if(!placedSites.ContainsKey(id))return;
            if(world.BuildingToken(id,0)!=0)
            {
                trace.Event("construction-still-bound",new {id,version});
                throw new InvalidOperationException("Construction target still bound");
            }
            placedSites.Remove(id);
        }

        // Only fresh, ordinary construction. The opening already has local
        // entities. Fields, sections and replacements use their own batches.
        bool PlaceConstruction(BuildingRecord site,ulong version)
        {
            int count;
            if(site.Flags!=1 || site.Gate.Flags!=0 || world.IsSection(site.ObjectId) ||
                world.FarmFieldPrefab(site.ObjectId,out count)!=0 || count!=0)return false;
            ulong id=site.State.Id;
            if(host || !created.Contains(id) || site.State.Version!=version || tokens.ContainsKey(id) ||
                world.BuildingToken(id,0)!=0)throw new InvalidOperationException("Invalid construction registration");
            ulong local=units.PlaceConstruction(world,site);
            // PresentTown must keep this root. The regular town verification
            // then binds its local selection token and acknowledges the batch.
            tokens.Add(id,local);
            placedSites.Add(id,new PlacedSite{Token=local,Prefab=site.ObjectId});
            return true;
        }
    }

    internal sealed partial class BattleUnits
    {
        internal long PlacedBuildings;

        Action SiteGuard(ITownWorld map)
        {
            var binding=map.WorldBinding;
            return ()=>{
                check();
                if(host || CanChangeReplicas==null || !CanChangeReplicas() || binding==null ||
                    binding!=map.WorldBinding || !binding.Matches() || currentWorld()!=binding.Root.Value)
                    throw new InvalidOperationException("Invalid local construction");
            };
        }

        internal bool RemoveConstruction(ITownWorld map,ulong id,ulong token,int prefab,ulong version)
        {
            var timer=Stopwatch.StartNew();
            string stage="boundary";
            try
            {
                var guard=SiteGuard(map);
                guard();
                if(token==0 || LocalId(token)!=id || map.BuildingToken(id,prefab)!=token)
                    throw new InvalidOperationException("Invalid construction target");
                stage="root";
                bool removed=battle.RemoveConstruction(map,id,token,prefab,guard,ref stage);
                if(Trace!=null && Trace.Sample(41))Trace.Event(removed?"construction-removed":"construction-linked",
                    new {id,version,prefab,ms=timer.ElapsedMilliseconds});
                return removed;
            }
            catch(Exception ex)
            {
                if(Trace!=null)Trace.Event("construction-remove-failed",
                    new {stage,id,version,prefab,ms=timer.ElapsedMilliseconds,error=ex.GetType().Name});
                throw;
            }
        }

        internal ulong PlaceConstruction(ITownWorld map,BuildingRecord site)
        {
            var binding=map.WorldBinding;
            var state=site.State;
            int prefab=site.ObjectId;
            byte facing=site.Orientation;
            var timer=Stopwatch.StartNew();
            string stage="boundary";
            Action guard=SiteGuard(map);
            try
            {
                guard();
                stage="template";
                ulong local=NativePrefabs.CreateConstruction(binding,prefab,guard,entity=>{
                    stage="placement";
                    ulong token=N.ReadUInt64(N.Field(entity,"m_RawData"));
                    if(token==0 || localIds.ContainsKey(token) || map.BuildingToken(state.Id,0)!=0)
                        throw new InvalidOperationException("Invalid construction registration");
                    battle.PlaceBuilding(entity,token,state,facing,guard);
                    stage="register";
                    guard();
                    map.RegisterConstruction(state.Id,prefab,entity);
                    guard();
                    if(map.BuildingToken(state.Id,prefab)!=token)
                        throw new InvalidOperationException("Invalid construction registration");
                },Trace);
                ++PlacedBuildings;
                if(Trace!=null && Trace.Sample(40))Trace.Event("construction-placed",
                    new {state.Id,state.Version,prefab,facing,ms=timer.ElapsedMilliseconds});
                return local;
            }
            catch(Exception ex)
            {
                if(Trace!=null)Trace.Event("construction-place-failed",
                    new {stage,state.Id,state.Version,prefab,facing,ms=timer.ElapsedMilliseconds,error=ex.GetType().Name});
                throw;
            }
        }
    }

    internal sealed partial class NativeBattle
    {
        const string SiteOrientation="Components.RawComponents.Orientation",
            SiteFacing="Utility.EnumsStorage.OrientationType";
        N.Ref facingSetter;

        // DestroyEntity can recursively remove linked children. Never send a
        // group or a bar through this single-root path. No demolition jobs,
        // damage or refunds run locally. The UI detaches without ECS writes.
        internal bool RemoveConstruction(ITownWorld map,ulong id,ulong token,int prefab,Action guard,ref string stage)
        {
            guard();
            if(host || disposed)throw new InvalidOperationException("Invalid construction removal");
            const string group="Unity.Entities.LinkedEntityGroup";
            P owner=currentWorld(),type=N.Class(Manager);
            N.ExactMethod(type,"CompleteAllTrackedJobs",false,"System.Void");
            P destroy=N.ExactMethod(type,"DestroyEntity",false,"System.Void",Entity);
            using(var manager=new N.Ref(N.ExactObject(N.Call(owner,"get_EntityManager"),type)))
            using(var types=new NativeComponents(new[]{BuildingBase,BuildingId,Unit,Enemy,Prefab,Parent,group,NativeHealthBar.Reference}))
            {
                P m=manager.Value;
                if(N.ValueCall(m,"get_World")!=owner)throw new InvalidOperationException("Foreign construction world");
                N.ValueCall(m,"CompleteAllTrackedJobs");
                guard();
                int version=N.Int(N.ValueCall(m,"get_Version"));
                using(var copy=BuildingBox(map,id,token))
                {
                    P e=N.ExactObject(copy.Value,N.Class(Entity));
                    Action current=()=>{
                        guard();
                        if(disposed || currentWorld()!=owner || N.ValueCall(m,"get_World")!=owner ||
                            N.ReadUInt64(N.Field(e,"m_RawData"))!=token)
                            throw new InvalidOperationException("Lost construction owner");
                    };
                    Func<bool> standalone=()=>{
                        current();
                        if(N.Int(N.ValueCall(m,"get_Version"))!=version || !N.Bool(N.ValueCall(m,"Exists",N.Unbox(e))) ||
                            !types.Has(m,e,BuildingBase) || !types.Has(m,e,BuildingId) || types.Has(m,e,Unit) ||
                            types.Has(m,e,Enemy) || types.Has(m,e,Parent) || types.Has(m,e,Prefab))
                            throw new InvalidOperationException("Changed construction root");
                        using(var debug=new N.Ref(N.ExactObject(N.ValueCall(m,"get_Debug"),N.Class(Debug))))
                        using(var identity=types.Read(debug.Value,e,BuildingId))
                            if(N.Int(N.ExactObject(N.Field(identity.Value,"value"),N.Class("System.Int32")))!=prefab)
                                throw new InvalidOperationException("Changed construction prefab");
                        return !types.Has(m,e,group) && !types.Has(m,e,NativeHealthBar.Reference);
                    };
                    if(!standalone())return false;
                    stage="detach";
                    if(map.BuildingToken(id,prefab)!=token)throw new InvalidOperationException("Lost construction target");
                    map.UnregisterConstruction(id,token);
                    if(map.BuildingToken(id,0)!=0 || !standalone())
                        throw new InvalidOperationException("Construction target still bound");
                    stage="destroy";
                    current();
                    N.LoadInvoke(destroy,N.Unbox(m),N.Unbox(e));
                    current();
                    if(N.Bool(N.ValueCall(m,"Exists",N.Unbox(e))) || map.BuildingToken(id,0)!=0)
                        throw new InvalidOperationException("Construction removal not confirmed");
                    return true;
                }
            }
        }

        static byte ReadFacing(P box)
        {
            using(var value=Field(box,"value",SiteFacing))
                return N.ComponentByte(N.Field(value.Value,"value__"));
        }

        // Only the isolated local clone may be written. Preserve prefab scale,
        // the hit timer and all other fields. Do not simulate construction,
        // debit resources, or run any building or damage system on the guest.
        internal void PlaceBuilding(P entity,ulong token,StateRecord state,byte facing,Action guard)
        {
            guard();
            if(host || disposed || facing>3 || !(state.Health>=0) || float.IsInfinity(state.Health) ||
                N.FieldShape(SiteOrientation,"value")!=SiteFacing || N.FieldShape(SiteFacing,"value__")!="System.Byte")
                throw new InvalidOperationException("Invalid construction display");
            P owner=currentWorld();
            using(var manager=new N.Ref(N.ExactObject(N.Call(owner,"get_EntityManager"),N.Class(Manager))))
            using(var types=new NativeComponents(new[]{BuildingBase,Unit,Prefab,Parent,Transform,Health,SiteOrientation}))
            using(var debug=new N.Ref(N.ExactObject(N.ValueCall(manager.Value,"get_Debug"),N.Class(Debug))))
            {
                P m=manager.Value;
                int version=N.Int(N.ValueCall(m,"get_Version"));
                Action fence=()=>{
                    guard();
                    if(disposed || currentWorld()!=owner || N.ValueCall(m,"get_World")!=owner ||
                        N.Int(N.ValueCall(m,"get_Version"))!=version || N.ReadUInt64(N.Field(entity,"m_RawData"))!=token ||
                        !N.Bool(N.ValueCall(m,"Exists",N.Unbox(entity))) || !types.Has(m,entity,BuildingBase) ||
                        types.Has(m,entity,Unit) || types.Has(m,entity,Prefab) || types.Has(m,entity,Parent) ||
                        !types.Has(m,entity,Transform) || !types.Has(m,entity,Health) || !types.Has(m,entity,SiteOrientation))
                        throw new InvalidOperationException("Invalid local construction");
                };
                fence();
                float scale,timer;
                using(var pose=types.Read(debug.Value,entity,Transform))
                {
                    scale=SetPose(pose.Value,state);
                    if(transformSetter==null)transformSetter=NativeLoad.TransformSetter();
                    NativeLoad.WriteTransform(transformSetter,m,entity,pose.Value,fence);
                }
                using(var rotation=types.Read(debug.Value,entity,SiteOrientation))
                    if(ReadFacing(rotation.Value)!=facing)
                    {
                        using(var value=N.AtomInteger(SiteFacing,facing))N.PutValue(rotation.Value,"value",value.Value);
                        if(facingSetter==null)facingSetter=NativeLoad.OrientationSetter();
                        NativeLoad.WriteOrientation(facingSetter,m,entity,rotation.Value,fence);
                    }
                using(var hp=types.Read(debug.Value,entity,Health))
                {
                    timer=Read(hp.Value,"underAttackTimerEnd");
                    if(Read(hp.Value,"currentHealth")!=state.Health)
                    {
                        N.PutFloat(hp.Value,"currentHealth",state.Health);
                        if(healthSetter==null)healthSetter=NativeLoad.HealthSetter();
                        NativeLoad.WriteHealth(healthSetter,m,entity,hp.Value,fence);
                    }
                }
                fence();
                using(var pose=types.Read(debug.Value,entity,Transform))VerifyTransform(pose.Value,state,scale);
                using(var direction=types.Read(debug.Value,entity,SiteOrientation))
                using(var health=types.Read(debug.Value,entity,Health))
                    if(ReadFacing(direction.Value)!=facing || Read(health.Value,"currentHealth")!=state.Health ||
                        Read(health.Value,"underAttackTimerEnd")!=timer)
                        throw new InvalidOperationException("Invalid construction display");
                fence();
            }
        }
    }
}
