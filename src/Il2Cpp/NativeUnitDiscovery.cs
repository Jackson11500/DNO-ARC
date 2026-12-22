using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using DnoCoop.Core;
using P=System.IntPtr;
using N=DnoCoop.Il2Cpp.Native;

namespace DnoCoop.Il2Cpp
{
    internal sealed partial class BattleUnits
    {
        const string UnitType="Components.Unit",ManagerType="Unity.Entities.EntityManager",
            ObjectType="Door407.DOTS.Core.Runtime.Components.ObjectId";
        NativeSelection unitQuery;
        int? lastUnitOrder;
        P orderMethod;

        // Per-event notifications are still needed for a unit which lives and
        // dies between two boundaries. Discover persistent roots directly from
        // this world's Unit query, including those with no training event.
        void DiscoverUnits()
        {
            if(!host || !collecting || !timeBound)throw new InvalidOperationException("Invalid host discovery boundary");
            check();
            P owner=currentWorld();
            string phase="order";
            var pending=new List<N.Ref>();
            try
            {
                if(orderMethod==P.Zero)
                {
                    P type=N.Class(ManagerType);
                    orderMethod=N.ExactMethod(type,"GetComponentOrderVersion",false,"System.Int32","Unity.Entities.ComponentType");
                    N.ExactMethod(type,"CompleteAllTrackedJobs",false,"System.Void");
                }
                using(var manager=new N.Ref(N.ExactObject(N.Call(owner,"get_EntityManager"),N.Class(ManagerType))))
                using(var component=new N.Ref(N.ExactObject(N.ReadOnlyComponent(UnitType),N.Class("Unity.Entities.ComponentType"))))
                {
                    P m=manager.Value;
                    Func<int> order=()=>N.Int(N.LoadInvoke(orderMethod,N.Unbox(m),N.Unbox(component.Value)));
                    if(N.ValueCall(m,"get_World")!=owner)throw new InvalidOperationException("Unstable unit discovery");
                    if(lastUnitOrder==order())return;
                    var elapsed=Stopwatch.StartNew();
                    phase="jobs";
                    N.ValueCall(m,"CompleteAllTrackedJobs");
                    int version=N.Int(N.ValueCall(m,"get_Version")),stamp=order();
                    Action stable=()=>{
                        check();
                        if(currentWorld()!=owner || N.Static("Unity.Entities.World","get_DefaultGameObjectInjectionWorld")!=owner ||
                            N.ValueCall(m,"get_World")!=owner || N.Int(N.ValueCall(m,"get_Version"))!=version || order()!=stamp)
                            throw new InvalidOperationException("Unstable unit discovery");
                    };
                    stable();
                    phase="query";
                    if(unitQuery==null)unitQuery=new NativeSelection();
                    var absent=new HashSet<ulong>();
                    foreach(var unit in units.Values)if(!unit.Retired)absent.Add(unit.Id);
                    int count=unitQuery.ReadUnits(m,(entity,token)=>{
                        ulong id;
                        if(localIds.TryGetValue(token,out id))
                        {
                            absent.Remove(id);
                            Binding existing;
                            if(units.TryGetValue(id,out existing) && existing.Retired && world.UnitGeneration(id)!=0)
                                throw new InvalidDataException("Retired unit reappeared");
                            return;
                        }
                        if(pending.Count>=Backlog)throw new InvalidDataException("Unit discovery backlog");
                        pending.Add(new N.Ref(entity));
                    });
                    // Dispose the temporary entity array and query before the
                    // first registration. A changed snapshot publishes nothing.
                    stable();
                    phase="retire";
                    int retired=0;
                    foreach(ulong id in absent)
                    {
                        Binding unit=units[id];
                        if(!battle.HostRootGone(m,id,unit.Token))continue;
                        stable();
                        // Use the existing ordered terminal packet, including
                        // crew protection and late notification deduplication.
                        Retired(id,unit.Token);
                        unit.RemovalRecorded=true;
                        ++retired;
                    }
                    stable();
                    int registered=0;
                    if(pending.Count!=0)
                    {
                        phase="roots";
                        var names=new[]{UnitType,ObjectType,"Components.Enemy","Components.Citizen","Components.BuildingBase",
                            "Unity.Entities.Prefab","Unity.Transforms.Parent","Unity.Entities.Disabled",
                            "Components.RawComponents.Dead","Components.RawComponents.DelayedDestroy",
                            "Unity.Transforms.LocalTransform","Components.Health"};
                        using(var types=new NativeComponents(names))
                        using(var debug=new N.Ref(N.ExactObject(N.ValueCall(m,"get_Debug"),N.Class(ManagerType+"/EntityManagerDebug"))))
                            foreach(var box in pending)
                            {
                                phase="identity";
                                P e=box.Value;
                                if(!N.Bool(N.ValueCall(m,"Exists",N.Unbox(e))) || !types.Has(m,e,UnitType))
                                    throw new InvalidOperationException("Unstable unit discovery");
                                if(types.Has(m,e,"Unity.Entities.Prefab") || types.Has(m,e,"Unity.Transforms.Parent") ||
                                    types.Has(m,e,"Unity.Entities.Disabled") || types.Has(m,e,"Components.BuildingBase") ||
                                    types.Has(m,e,"Components.RawComponents.Dead") ||
                                    types.Has(m,e,"Components.RawComponents.DelayedDestroy"))continue;
                                if(!types.Has(m,e,ObjectType) || !types.Has(m,e,"Unity.Transforms.LocalTransform") ||
                                    !types.Has(m,e,"Components.Health"))
                                    throw new InvalidOperationException("Incomplete host unit");
                                int prefab;
                                using(var value=types.Read(debug.Value,e,ObjectType))
                                    prefab=N.Int(N.ExactObject(N.Field(value.Value,"value"),N.Class("System.Int32")));
                                bool enemy;
                                if(!world.InfantryPrefab(prefab,out enemy))
                                {
                                    if(types.Has(m,e,"Components.Citizen"))continue;
                                    throw new InvalidOperationException("Incomplete host unit");
                                }
                                if(types.Has(m,e,"Components.Enemy")!=enemy)
                                    throw new InvalidOperationException("Incomplete host unit");
                                stable();
                                phase="register";
                                ulong token=N.ReadUInt64(N.Field(e,"m_RawData"));
                                ulong id=world.RegisterHostUnit(e,prefab,enemy,high);
                                stable();
                                if(id<=high || id==ulong.MaxValue || Reserved.Contains(id) ||
                                    world.UnitGeneration(id)!=token || N.ReadUInt64(N.Field(e,"m_RawData"))!=token)
                                    throw new InvalidOperationException("Invalid host unit registration");
                                battle.RememberSpawn(id,e);
                                phase="publish";
                                Born(new SpawnRecord{ObjectId=prefab,Kind=ReplicaEntityKind.Infantry,
                                    State=new StateRecord{Id=id,Version=1}});
                                ++registered;
                            }
                    }
                    stable();
                    if(Trace!=null && (!lastUnitOrder.HasValue || registered>0 || retired>0) && Trace.Sample(39))
                        Trace.Event("host-units-discovered",new {count,candidates=pending.Count,registered,retired,
                            seconds=sampleSeconds,ms=elapsed.ElapsedMilliseconds});
                    lastUnitOrder=stamp;
                }
            }
            catch(Exception ex)
            {
                if(Trace!=null)Trace.Event("host-discovery-failed",new {phase,candidates=pending.Count,
                    seconds=sampleSeconds,error=ex.GetType().Name});
                throw;
            }
            finally {foreach(var value in pending)value.Dispose();}
        }
    }
}
