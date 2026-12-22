using System;
using System.Collections.Generic;
using DnoCoop.Core;
using N=DnoCoop.Il2Cpp.Native;
using P=System.IntPtr;

namespace DnoCoop.Il2Cpp
{
    internal sealed partial class BattleUnits
    {
        internal void VerifyField(ITownWorld map,FarmFieldRecord plot,ulong token,ulong parent,bool planeOnly=false)
        {
            battle.VerifyField(map,plot,token,parent,planeOnly);
        }
    }

    internal sealed partial class NativeBattle
    {
        const string FieldComponent="Components.FarmField", FarmComponent="Components.Farm";
        NativeComponents farmComponents;

        static void FarmCheck(bool valid)
        {
            if(!valid)throw new InvalidOperationException("Farm entity mismatch");
        }

        // Resolve the actual parent from the field. Both raw Entity values
        // are local to this World and must never be sent over the wire.
        internal void VerifyField(ITownWorld map,FarmFieldRecord plot,ulong token,ulong parent,bool planeOnly=false)
        {
            check();
            ulong id=plot.Building.State.Id;
            FarmCheck(!disposed && token!=0 && parent!=0 && token!=parent);
            if(farmComponents==null)
            {
                FarmCheck(N.FieldShape(FieldComponent,"farm")==Entity);
                farmComponents=new NativeComponents(new[]{FarmComponent,FieldComponent,BuildingId,Prefab,Transform,Parent});
            }
            P owner=currentWorld();
            using(var manager=new N.Ref(N.ExactObject(N.Call(owner,"get_EntityManager"),N.Class(Manager))))
            {
                P m=manager.Value;
                int version=N.Int(N.ValueCall(m,"get_Version"));
                FarmCheck(N.Static("Unity.Entities.World","get_DefaultGameObjectInjectionWorld")==owner &&
                    N.ValueCall(m,"get_World")==owner);
                using(var entity=map.ReadBuildingEntity(id,token))
                {
                    FarmCheck(entity!=null);
                    P e=N.ExactObject(entity.Value,N.Class(Entity));
                    FarmCheck(N.ReadUInt64(N.Field(e,"m_RawData"))==token && N.Bool(N.ValueCall(m,"Exists",N.Unbox(e))) &&
                        !farmComponents.Has(m,e,Prefab) && !farmComponents.Has(m,e,Parent) &&
                        farmComponents.Has(m,e,FieldComponent) && farmComponents.Has(m,e,BuildingId) &&
                        farmComponents.Has(m,e,Transform));
                    const string failure="Farm entity mismatch";
                    using(var debug=new N.Ref(N.ExactObject(N.ValueCall(m,"get_Debug"),N.Class(Debug))))
                    using(var field=farmComponents.Read(debug.Value,e,FieldComponent,failure))
                    using(var root=Field(field.Value,"farm",Entity))
                    using(var prefab=farmComponents.Read(debug.Value,e,BuildingId,failure))
                    using(var transform=farmComponents.Read(debug.Value,e,Transform,failure))
                    using(var pos=Field(transform.Value,"Position",Vector))
                    {
                        P r=root.Value;
                        FarmCheck(N.ReadUInt64(N.Field(r,"m_RawData"))==parent && N.Bool(N.ValueCall(m,"Exists",N.Unbox(r))) &&
                            !farmComponents.Has(m,r,Prefab) && farmComponents.Has(m,r,FarmComponent));
                        var s=plot.Building.State;
                        FarmCheck(N.Int(N.ExactObject(N.Field(prefab.Value,"value"),N.Class("System.Int32")))==plot.Building.ObjectId &&
                            Read(pos.Value,"x")==s.X && (planeOnly || Read(pos.Value,"y")==s.Y) && Read(pos.Value,"z")==s.Z);
                    }
                    check();
                    FarmCheck(!disposed && currentWorld()==owner && N.Static("Unity.Entities.World","get_DefaultGameObjectInjectionWorld")==owner &&
                        N.ValueCall(m,"get_World")==owner && N.Int(N.ValueCall(m,"get_Version"))==version &&
                        map.BuildingToken(id,plot.Building.ObjectId)==token && N.Bool(N.ValueCall(m,"Exists",N.Unbox(e))));
                }
            }
        }
    }

    internal sealed partial class TownSession
    {
        sealed class FarmSlots
        {
            internal readonly ulong[] Ids;
            internal readonly int Prefab;
            internal FarmSlots(int prefab,int count){Prefab=prefab;Ids=new ulong[count];}
        }

        readonly Dictionary<ulong,FarmSlots> farms=new Dictionary<ulong,FarmSlots>();
        readonly Dictionary<ulong,FarmFieldRecord> plots=new Dictionary<ulong,FarmFieldRecord>();
        readonly Dictionary<ulong,NativeSaveFacts.Entity> initialFields=new Dictionary<ulong,NativeSaveFacts.Entity>();

        void CheckFrozenFields(string phase)
        {
            if(initialFields.Count==0)return;
            foreach(var pair in initialFields)
            {
                ulong id=pair.Key;
                var item=pair.Value;
                int prefab=item.ObjectId.Value;
                var expected=item.Field;
                ulong parent=(ulong)expected.Parent;
                try
                {
                    ulong previous,token=world.BuildingToken(id,prefab);
                    FarmRequire(token!=0 && tokens.ContainsKey(parent) &&
                        (tokens.TryGetValue(id,out previous)?token==previous:phase=="hello"));
                    opening.VerifyFieldBinding(id,token);
                    var plot=new FarmFieldRecord{Farm=parent,Building=new BuildingRecord{ObjectId=prefab,
                        State=new StateRecord{Id=id,X=expected.X,Z=expected.Z}}};
                    units.VerifyField(world,plot,token,tokens[parent],true);
                    opening.VerifyFieldBinding(id,token);
                    tokens[id]=token;
                }
                catch
                {
                    trace.Event("frozen-field-failed",new {phase,id,parent});
                    throw;
                }
            }
            trace.Event("frozen-fields-verified",new {phase,count=initialFields.Count});
        }

        static void FarmRequire(bool valid)
        {
            if(!valid)throw new InvalidOperationException("Farm layout mismatch");
        }

        bool FarmPlan(CommandEnvelope order)
        {
            var build=order.Build;
            int count;
            int field=world.FarmFieldPrefab(build.ObjectId,out count);
            if(field==0)return count==0 && build.Fields.Length==0;
            if(field==build.ObjectId || count!=BuildRequest.FarmFields || build.Fields.Length!=count ||
                build.Sections.Length!=0 || !world.KnownBuilding(field))return false;
            for(int i=0;i<count;i++)
            {
                var item=build.Fields[i];
                if(item.X==order.X && item.Z==order.Z)return false;
                for(int j=0;j<i;j++)
                    if(item.X==build.Fields[j].X && item.Z==build.Fields[j].Z)return false;
            }
            return true;
        }

        // The root and all its fields form one purchase. Field positions are
        // the snapped placements that the player actually confirmed.
        void FarmSettlement(CommandEnvelope order,ulong id,ulong version,Packet[] updates)
        {
            FarmRequire(created.Contains(id) && buildings[id]==order.Build.ObjectId && facing[id]==order.Build.Orientation);
            foreach(var p in updates)
                if(p.Kind==MessageKind.BuildingSpawn && p.Building.State.Id==id)
                    FarmRequire(p.Building.State.X==order.X && p.Building.State.Z==order.Z);
            FarmSlots farm;
            FarmRequire(farms.TryGetValue(id,out farm) && farm.Ids.Length==order.Build.Fields.Length);
            for(int i=0;i<farm.Ids.Length;i++)
            {
                var wanted=order.Build.Fields[i];
                var actual=plots[farm.Ids[i]].Building;
                FarmRequire(actual.State.Version==version && actual.State.X==wanted.X &&
                    actual.State.Z==wanted.Z && actual.Orientation==wanted.Orientation);
            }
        }

        void ValidateFarmChanges(Packet[] changes,ulong next)
        {
            HashSet<ulong> touched=null,seen=null;
            foreach(var p in changes)
            {
                if(p.Kind==MessageKind.BuildingSpawn)
                {
                    int count;
                    int prefab=world.FarmFieldPrefab(p.Building.ObjectId,out count);
                    if(prefab==0){FarmRequire(count==0);continue;}
                    ulong id=p.Building.State.Id;
                    FarmRequire(count>0 && count<=FarmFieldRecord.MaxFieldsPerFarm &&
                        world.KnownBuilding(prefab) && prefab!=p.Building.ObjectId);
                    farms.Add(id,new FarmSlots(prefab,count));
                    if(touched==null)touched=new HashSet<ulong>();
                    touched.Add(id);
                }
                else if(p.Kind==MessageKind.Delete && farms.ContainsKey(p.Id))
                {
                    if(touched==null)touched=new HashSet<ulong>();
                    touched.Add(p.Id);
                }
            }
            // Consume removals first. A replacement may arrive before its
            // predecessor's deletion, but never reuse that id or raw token.
            foreach(var p in changes)
            {
                if(p.Kind!=MessageKind.FarmDelete)continue;
                FarmFieldRecord old;
                FarmRequire(plots.TryGetValue(p.Id,out old) && next!=1);
                var slots=farms[old.Farm];
                FarmRequire(slots.Ids[old.Slot]==p.Id);
                slots.Ids[old.Slot]=0;
                plots.Remove(p.Id);
                tokens.Remove(p.Id);
                if(touched==null)touched=new HashSet<ulong>();
                touched.Add(old.Farm);
            }
            foreach(var p in changes)
            {
                if(p.Kind!=MessageKind.FarmField)continue;
                var plot=p.FarmField;
                var b=plot.Building;
                ulong id=b.State.Id;
                if(seen==null)seen=new HashSet<ulong>();
                FarmSlots slots;
                FarmRequire(farms.TryGetValue(plot.Farm,out slots));
                FarmRequire(seen.Add(id) && buildings.ContainsKey(plot.Farm) && plot.Slot<slots.Ids.Length &&
                    b.ObjectId==slots.Prefab && b.Gate.Flags==0);
                FarmFieldRecord old;
                if(plots.TryGetValue(id,out old))
                {
                    var prev=old.Building;
                    FarmRequire(plot.Farm==old.Farm && plot.Slot==old.Slot && slots.Ids[plot.Slot]==id &&
                        b.Orientation==prev.Orientation && b.State.X==prev.State.X && b.State.Z==prev.State.Z &&
                        b.State.HostTime>=prev.State.HostTime && plot.HasHealth==old.HasHealth);
                }
                else
                {
                    FarmRequire(plots.Count<FarmFieldRecord.MaxFields && slots.Ids[plot.Slot]==0);
                    if(next==1)
                    {
                        NativeSaveFacts.Entity expected;
                        FarmRequire(initialFields.TryGetValue(id,out expected) && expected.ObjectId==b.ObjectId &&
                            (ulong)expected.Field.Parent==plot.Farm && b.State.X==expected.Field.X && b.State.Z==expected.Field.Z);
                        initialFields.Remove(id);
                    }
                    Register(id,"farms",next);
                    slots.Ids[plot.Slot]=id;
                    if(touched==null)touched=new HashSet<ulong>();
                    touched.Add(plot.Farm);
                }
                plots[id]=plot;
            }
            if(next==1)FarmRequire(initialFields.Count==0);
            if(touched==null)return;
            foreach(ulong id in touched)
            {
                bool keep=buildings.ContainsKey(id);
                var ids=farms[id].Ids;
                for(int i=0;i<ids.Length;i++)
                {
                    FarmRequire((ids[i]!=0)==keep);
                    if(!keep)continue;
                    var a=plots[ids[i]].Building.State;
                    for(int j=0;j<i;j++)
                    {
                        var b=plots[ids[j]].Building.State;
                        FarmRequire(a.X!=b.X || a.Z!=b.Z);
                    }
                }
                if(!keep)farms.Remove(id);
            }
        }

        void VerifyFields(Packet[] changes,ulong version)
        {
            foreach(var p in changes)
            {
                bool removed=p.Kind==MessageKind.FarmDelete;
                if(!removed && p.Kind!=MessageKind.FarmField)continue;
                ulong id=removed?p.Id:p.FarmField.Building.State.Id;
                try
                {
                    if(removed)FarmRequire(world.BuildingToken(id,0)==0);
                    else
                    {
                        var plot=p.FarmField;
                        ulong token=world.BuildingToken(id,plot.Building.ObjectId),old;
                        FarmRequire(token!=0 && Live(plot.Farm));
                        if(tokens.TryGetValue(id,out old))
                        {
                            FarmRequire(token==old);
                            if(version==1)units.BindTownToken(token,id);
                        }
                        else
                        {
                            units.BindTownToken(token,id);
                            tokens.Add(id,token);
                        }
                        units.VerifyField(world,plot,token,tokens[plot.Farm]);
                        FarmRequire(Live(plot.Farm));
                    }
                }
                catch
                {
                    trace.Event("farm-readback-failed",new {version,id,removed});
                    throw;
                }
            }
        }

        void TraceFields(Packet[] changes)
        {
            int fields=0,removed=0;
            ulong first=0;
            foreach(var p in changes)
            {
                if(p.Kind==MessageKind.FarmDelete)++removed;
                else if(p.Kind==MessageKind.FarmField)
                {
                    ++fields;
                    if(first==0)first=p.FarmField.Farm;
                }
            }
            if(fields+removed!=0 && trace.Sample(18))
                trace.Event(host?"farm-publish":"farm-apply",new {revision,first,fields,removed,total=plots.Count});
        }
    }
}
