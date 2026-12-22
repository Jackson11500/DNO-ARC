using System;
using System.Collections.Generic;
using System.Threading;
using DnoCoop.Core;
using N = DnoCoop.Il2Cpp.Native;
using P = System.IntPtr;

namespace DnoCoop.Il2Cpp
{
    // Keep only component type handles between callbacks. Component values
    // are fresh boxed copies, owned by the caller during a single read.
    internal sealed class NativeComponents : IDisposable
    {
        const string Manager="Unity.Entities.EntityManager", Debug=Manager+"/EntityManagerDebug",
            Entity="Unity.Entities.Entity", Component="Unity.Entities.ComponentType";
        readonly Dictionary<string,N.Ref> types=new Dictionary<string,N.Ref>();
        readonly P has,read;

        internal NativeComponents(IEnumerable<string> names)
        {
            var manager=N.Class(Manager);
            var debug=N.Class(Debug);
            N.ValueClass(manager);
            N.ValueClass(debug);
            N.ValueClass(N.Class(Entity));
            N.ValueClass(N.Class(Component));
            N.ExactMethod(manager,"get_Debug",false,Debug);
            has=N.ExactMethod(manager,"HasComponent",false,"System.Boolean",Entity,Component);
            read=N.ExactMethod(debug,"GetComponentBoxed",false,"System.Object",Entity,Component);
            N.ExactMethod(manager,"Exists",false,"System.Boolean",Entity);
            try
            {
                foreach(string name in names)
                {
                    N.ValueClass(N.Class(name));
                    types.Add(name,new N.Ref(N.ExactObject(N.ReadOnlyComponent(name),N.Class(Component))));
                }
            }
            catch { Dispose();throw; }
        }

        internal bool Has(P manager,P entity,string name)
        {
            return N.Bool(N.ExactObject(N.ComponentCall(has,manager,entity,types[name].Value),N.Class("System.Boolean")));
        }

        internal N.Ref Read(P debug,P entity,string name,string failure="Missing opening component")
        {
            P value=N.ComponentCall(read,debug,entity,types[name].Value);
            if(value==P.Zero || N.ObjectClass(value)!=N.Class(name))throw new InvalidOperationException(failure);
            return new N.Ref(value);
        }

        public void Dispose()
        {
            foreach(var type in types.Values)type.Dispose();
            types.Clear();
        }
    }

    // Boxes come from the local save mapping or the local load callback.
    // Never reconstruct an Entity from a network id, index or prefab.
    internal sealed class NativeOpening : IDisposable
    {
        const string Manager="Unity.Entities.EntityManager", Debug=Manager+"/EntityManagerDebug",
            Entity="Unity.Entities.Entity",
            ObjectId="Door407.DOTS.Core.Runtime.Components.ObjectId",
            Health="Components.Health", Transform="Unity.Transforms.LocalTransform",
            Parent="Unity.Transforms.Parent", Enemy="Components.Enemy",
            Unit="Components.Unit", Building="Components.BuildingBase", Prefab="Unity.Entities.Prefab",
            Orientation="Components.RawComponents.Orientation", Facing="Utility.EnumsStorage.OrientationType";
        readonly int owner=Thread.CurrentThread.ManagedThreadId;
        readonly NativeWorldBinding world;
        readonly Action check;
        struct Local
        {
            internal N.Ref Entity;
            internal ulong Token;
        }
        readonly Dictionary<ulong,Local> entities=new Dictionary<ulong,Local>();
        readonly HashSet<ulong> tokens=new HashSet<ulong>();
        readonly NativeComponents components;
        bool closed,sealedMap;
        int version;

        internal NativeOpening(NativeWorldBinding world,Action check)
        {
            this.world=world;
            this.check=check;
            Require(world!=null && world.Matches() && check!=null);
            Require(N.FieldShape(ObjectId,"value")=="System.Int32" &&
                N.FieldShape(Health,"currentHealth")=="System.Single" &&
                N.FieldShape(Transform,"Position")=="Unity.Mathematics.float3" &&
                N.FieldShape(Orientation,"value")==Facing && N.FieldShape(Facing,"value__")=="System.Byte" &&
                N.FieldShape(Entity,"m_RawData")=="System.UInt64");
            components=new NativeComponents(new[]{ObjectId,Health,Transform,Parent,Enemy,Orientation,Unit,Building,Prefab});
        }

        static void Require(bool valid)
        {
            if(!valid)throw new InvalidOperationException("Invalid opening entity binding");
        }

        internal void Add(int id,P entity)
        {
            Require(!closed && !sealedMap && owner==Thread.CurrentThread.ManagedThreadId &&
                id>0 && entities.Count<100000+BuildingRecord.MaxBuildings+FarmFieldRecord.MaxFields &&
                !entities.ContainsKey((ulong)id) && entity!=P.Zero);
            var temp=new N.Ref(N.ExactObject(entity,N.Class(Entity)));
            try
            {
                ulong raw=N.ReadUInt64(N.Field(temp.Value,"m_RawData"));
                Require(raw!=0 && tokens.Add(raw));
                entities.Add((ulong)id,new Local{Entity=temp,Token=raw});
            }
            catch { temp.Dispose();throw; }
        }

        // Borrow the closed map only during LoadNavigations. Look up the
        // already verified ids instead of iterating or retaining its storage.
        internal unsafe void CopyLoaded(P mapping,NativeSaveFacts facts)
        {
            Require(!closed && !sealedMap && owner==Thread.CurrentThread.ManagedThreadId &&
                mapping!=P.Zero && entities.Count==0 && world.Matches() &&
                N.BoxShape(mapping)=="Unity.Collections.NativeParallelHashMap`2<System.Int32,Unity.Entities.Entity>");
            using(var map=new N.Ref(mapping))
            {
                P type=N.ObjectClass(mapping);
                N.ValueClass(type);
                N.ExactMethod(type,"Count",false,"System.Int32");
                N.ExactMethod(type,"get_IsCreated",false,"System.Boolean");
                N.ExactMethod(type,"ContainsKey",false,"System.Boolean","System.Int32");
                N.ExactMethod(type,"get_Item",false,Entity,"System.Int32");
                Require(N.Bool(N.ValueCall(mapping,"get_IsCreated")));
                int count=N.Int(N.ValueCall(mapping,"Count"));
                Require(count>=0 && count<=500000);
                foreach(var item in facts.References.Values)
                {
                    if(item.Kind!="units" && item.Kind!="buildings" && item.Kind!="farms")continue;
                    int id=item.ReferenceId;
                    if(!N.Bool(N.ValueCall(mapping,"ContainsKey",(P)(&id))))
                        throw new InvalidOperationException("Missing loaded entity");
                    Add(id,N.ValueCall(mapping,"get_Item",(P)(&id)));
                }
                Require(world.Matches() && N.Bool(N.ValueCall(map.Value,"get_IsCreated")) &&
                    entities.Count<=count && N.Int(N.ValueCall(map.Value,"Count"))==count);
            }
        }

        // Original identities are required on both peers. Do not discard
        // missing units, infer ownership from faction or accept extra ids.
        internal int Seal(NativeSaveFacts facts,int revision)
        {
            Require(!closed && !sealedMap && owner==Thread.CurrentThread.ManagedThreadId && facts!=null);
            check();
            int expected=0;
            foreach(var item in facts.References.Values)
                if(item.Kind=="buildings" || item.Kind=="units" || item.Kind=="farms")
                {
                    Require(entities.ContainsKey((ulong)item.ReferenceId));
                    ++expected;
                }
            Require(expected==entities.Count && world.Matches());
            version=revision;
            sealedMap=true;
            tokens.Clear();
            return expected;
        }

        // Copy the actual local Entity values, never the borrowed native map.
        // A single rooted array survives the release of the opening boxes.
        internal sealed class Index : IDisposable
        {
            struct Entry
            {
                internal int Slot;
                internal ulong Token;
                internal string Kind;
            }
            readonly Dictionary<ulong,Entry> slots;
            readonly NativeWorldBinding world;
            N.Ref array;
            internal int Reads {get;private set;}

            internal Index(NativeOpening source,NativeSaveFacts facts)
            {
                Require(!source.closed && source.sealedMap && source.owner==Thread.CurrentThread.ManagedThreadId);
                source.check();
                world=source.world;
                slots=new Dictionary<ulong,Entry>(source.entities.Count);
                var values=new P[source.entities.Count];
                foreach(var pair in source.entities)
                {
                    int slot=slots.Count;
                    values[slot]=pair.Value.Entity.Value;
                    slots.Add(pair.Key,new Entry {Slot=slot,Token=pair.Value.Token,Kind=facts.References[(int)pair.Key].Kind});
                }
                try
                {
                    array=N.PinnedArray(Entity,values);
                    Validate(N.BoxShape(array.Value)==Entity+"[]" && N.Int(N.Call(array.Value,"get_Length"))==values.Length);
                    foreach(var entry in slots.Values)
                        using(var copy=Box(entry.Slot))
                            Validate(N.ReadUInt64(N.Field(copy.Value,"m_RawData"))==entry.Token);
                    source.check();
                }
                catch {Dispose();throw;}
            }

            static void Validate(bool valid)
            {
                if(!valid)throw new InvalidOperationException("Opening index mismatch");
            }

            unsafe N.Ref Box(int slot)
            {
                P value=N.Call(array.Value,"GetValueImpl",(P)(&slot));
                Validate(value!=P.Zero && N.ObjectClass(value)==N.Class(Entity));
                return new N.Ref(value);
            }

            // Null only for a post-launch birth. The caller verifies raw data,
            // Exists and manager revision within its own component read scope.
            internal N.Ref Find(ulong id,ulong token,string kind)
            {
                Validate(array!=null);
                Entry entry;
                if(!slots.TryGetValue(id,out entry))return null;
                Validate(entry.Token==token && entry.Kind==kind && world.Matches());
                var value=Box(entry.Slot);
                ++Reads;
                return value;
            }

            public void Dispose()
            {
                if(array==null)return;
                array.Dispose();
                array=null;
                slots.Clear();
            }
        }

        internal void VerifyFieldBinding(ulong id,ulong token)
        {
            Require(!closed && sealedMap && owner==Thread.CurrentThread.ManagedThreadId);
            check();
            Local local;
            Require(entities.TryGetValue(id,out local) && local.Token==token);
            using(var manager=new N.Ref(N.ExactObject(N.Call(world.Root.Value,"get_EntityManager"),N.Class(Manager))))
                Verify(manager.Value,local.Entity.Value,token);
        }

        N.Ref Copy(P manager,P debug,P entity,string name)
        {
            if(!components.Has(manager,entity,name))throw new InvalidOperationException("Missing opening component");
            return components.Read(debug,entity,name);
        }

        void Verify(P manager,P entity,ulong token)
        {
            Require(token!=0 && world.Matches() && N.ValueCall(manager,"get_World")==world.Root.Value &&
                N.Int(N.ValueCall(manager,"get_Version"))==version &&
                N.ReadUInt64(N.Field(entity,"m_RawData"))==token &&
                N.Bool(N.ValueCall(manager,"Exists",N.Unbox(entity))));
        }

        static float Number(P value,string field)
        {
            float v=N.Float(N.ExactObject(N.Field(value,field),N.Class("System.Single")));
            Require(!float.IsNaN(v) && !float.IsInfinity(v));
            return v;
        }

        StateRecord Read(ulong id,ulong token,int prefab,bool? enemy,out byte orientation)
        {
            Require(!closed && sealedMap && owner==Thread.CurrentThread.ManagedThreadId);
            check();
            Local entity;
            if(!entities.TryGetValue(id,out entity) || entity.Token!=token)throw new InvalidOperationException("Invalid opening entity binding");
            using(var manager=new N.Ref(N.ExactObject(N.Call(world.Root.Value,"get_EntityManager"),N.Class(Manager))))
            {
                P m=manager.Value,e=entity.Entity.Value;
                Verify(m,e,token);
                if(components.Has(m,e,Prefab) || !components.Has(m,e,enemy.HasValue?Unit:Building) ||
                    components.Has(m,e,enemy.HasValue?Building:Unit))
                    throw new InvalidOperationException("Opening entity kind changed");
                if(components.Has(m,e,Parent))throw new InvalidOperationException("Parented opening entity");
                if(enemy.HasValue && components.Has(m,e,Enemy)!=enemy.Value)
                    throw new InvalidOperationException("Opening entity faction changed");
                using(var debug=new N.Ref(N.ExactObject(N.ValueCall(m,"get_Debug"),N.Class(Debug))))
                using(var identity=Copy(m,debug.Value,e,ObjectId))
                using(var transform=Copy(m,debug.Value,e,Transform))
                using(var position=new N.Ref(N.ExactObject(N.Field(transform.Value,"Position"),N.Class("Unity.Mathematics.float3"))))
                using(var hp=Copy(m,debug.Value,e,Health))
                {
                    if(N.Int(N.ExactObject(N.Field(identity.Value,"value"),N.Class("System.Int32")))!=prefab)
                        throw new InvalidOperationException("Opening entity prefab changed");
                    var state=new StateRecord{Id=id,X=Number(position.Value,"x"),Y=Number(position.Value,"y"),
                        Z=Number(position.Value,"z"),Health=Number(hp.Value,"currentHealth")};
                    orientation=0;
                    if(!enemy.HasValue)
                    {
                        using(var facing=Copy(m,debug.Value,e,Orientation))
                        using(var value=new N.Ref(N.ExactObject(N.Field(facing.Value,"value"),N.Class(Facing))))
                            orientation=N.ComponentByte(N.Field(value.Value,"value__"));
                    }
                    Verify(m,e,token);
                    check();
                    return state;
                }
            }
        }

        internal void VerifyUnit(MapReplica.Visual expected,ulong token,bool enemy)
        {
            byte unused;
            var state=Read((ulong)expected.Id,token,expected.ObjectId,enemy,out unused);
            if(state.X!=expected.X || state.Y!=expected.Y || state.Z!=expected.Z)
                throw new InvalidOperationException("Frozen unit position changed");
            if(state.Health!=expected.Health)throw new InvalidOperationException("Frozen unit health changed");
        }

        internal BuildingRecord ReadBuilding(ulong id,ulong token,int prefab)
        {
            byte facing;
            var state=Read(id,token,prefab,null,out facing);
            return new BuildingRecord{ObjectId=prefab,State=state,Orientation=facing};
        }

        public void Dispose()
        {
            if(closed)return;
            closed=true;
            foreach(var entity in entities.Values)entity.Entity.Dispose();
            components.Dispose();
            entities.Clear();
            tokens.Clear();
        }
    }
}
