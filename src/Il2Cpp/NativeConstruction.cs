using System;
using System.Diagnostics;
using DnoCoop.Core;
using N=DnoCoop.Il2Cpp.Native;
using P=System.IntPtr;

namespace DnoCoop.Il2Cpp
{
    internal sealed partial class TownSession
    {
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
            return true;
        }
    }

    internal sealed partial class BattleUnits
    {
        internal long PlacedBuildings;

        internal ulong PlaceConstruction(ITownWorld map,BuildingRecord site)
        {
            var binding=map.WorldBinding;
            var state=site.State;
            int prefab=site.ObjectId;
            byte facing=site.Orientation;
            var timer=Stopwatch.StartNew();
            string stage="boundary";
            Action guard=()=>{
                check();
                if(host || CanChangeReplicas==null || !CanChangeReplicas() || binding==null ||
                    binding!=map.WorldBinding || !binding.Matches() || currentWorld()!=binding.Root.Value)
                    throw new InvalidOperationException("Invalid local construction");
            };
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
