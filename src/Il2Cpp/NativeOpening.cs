using System;
using System.Collections.Generic;
using System.IO;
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

        internal static N.Ref Single(P manager,string component,string error)
        {
            N.ExactMethod(N.Class("Unity.Entities.EntityQuery"),"GetSingletonEntity",false,Entity);
            var reader=new N.SingletonReader();
            P query=reader.Open(manager,component);
            N.Ref pin=null,entity=null;
            try
            {
                try
                {
                    pin=new N.Ref(query);
                    if(N.Int(N.ValueCall(query,"CalculateEntityCount"))!=1)
                        throw new InvalidDataException(error);
                    entity=new N.Ref(N.ExactObject(N.ValueCall(query,"GetSingletonEntity"),N.Class(Entity)));
                }
                finally
                {
                    try { N.ValueCall(query,"Dispose"); }
                    finally {if(pin!=null)pin.Dispose();}
                }
                return entity;
            }
            catch {if(entity!=null)entity.Dispose();throw;}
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

    // A read-only view of the local opening, available to the original UI
    // and gameplay adapter after map verification. These tokens are not wire
    // identifiers or proof of continued life after a unit has been retired.
    internal interface IOpeningActors
    {
        ulong Generation { get; }
        ulong UnitToken(ulong id);
        bool MatchesUnit(ulong id,ulong token,int prefab,bool enemy);
        ulong BuildingToken(ulong id,int prefab);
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
            CrewItem="Components.RawComponents.GhostCitizenReference", Ghost="Components.RawComponents.GhostCitizen",
            Citizen="Components.Citizen", QueueItem="Components.RawComponents.FightComponents.UnitQueueCommand",
            HealthBar=NativeHealthBar.Reference, Fill=NativeHealthBar.Fill, Disabled="Unity.Entities.Disabled",
            Unit="Components.Unit", Building="Components.BuildingBase", Prefab="Unity.Entities.Prefab",
            Orientation="Components.RawComponents.Orientation", Facing="Utility.EnumsStorage.OrientationType";
        readonly int owner=Thread.CurrentThread.ManagedThreadId;
        readonly NativeWorldBinding world;
        readonly Action check;
        struct Local
        {
            internal N.Ref Entity;
            internal ulong Token;
            internal int? Prefab;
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
                N.FieldShape(Health,"underAttackTimerEnd")=="System.Single" &&
                N.FieldShape(Transform,"Position")=="Unity.Mathematics.float3" &&
                N.FieldShape(Orientation,"value")==Facing && N.FieldShape(Facing,"value__")=="System.Byte" &&
                N.FieldShape(Entity,"m_RawData")=="System.UInt64");
            NativeHealthBar.Contract();
            components=new NativeComponents(new[]{ObjectId,Health,Transform,Parent,Enemy,Orientation,Unit,Building,Prefab,HealthBar,Fill,Disabled,QueueItem,CrewItem,Ghost,Citizen});
        }

        static void Require(bool valid)
        {
            if(!valid)throw new InvalidOperationException("Invalid opening entity binding");
        }

        internal void Add(int id,P entity)
        {
            Require(!closed && !sealedMap && owner==Thread.CurrentThread.ManagedThreadId &&
                id>0 && entities.Count<200000+BuildingRecord.MaxBuildings+FarmFieldRecord.MaxFields &&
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

        static bool Mapped(NativeSaveFacts.Entity item)
        {
            return item.Kind=="units" || item.Kind=="buildings" || item.Kind=="farms" ||
                item.Kind=="citizens" && item.IsGhostCitizen==true;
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
                    if(!Mapped(item))continue;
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
                if(Mapped(item))
                {
                    Local local;
                    Require(entities.TryGetValue((ulong)item.ReferenceId,out local));
                    local.Prefab=item.ObjectId;
                    entities[(ulong)item.ReferenceId]=local;
                    ++expected;
                }
            Require(expected==entities.Count && world.Matches());
            version=revision;
            sealedMap=true;
            tokens.Clear();
            return expected;
        }

        // Only the verified guest RunGame marker can advance the local
        // structural revision. Re-read every original box before doing so.
        internal void RecheckAfterStart(int before,int after)
        {
            Require(!closed && sealedMap && version==before && owner==Thread.CurrentThread.ManagedThreadId &&
                after==unchecked(before+1));
            CheckMappedActors(after);
            version=after;
        }

        internal void CheckLoaded(int revision)
        {
            Require(!closed && sealedMap && version==revision && owner==Thread.CurrentThread.ManagedThreadId);
            CheckMappedActors(revision);
        }

        // Serialization can run native code after the Temp map is gone.
        // Verify the exact retained boxes against the host's original map
        // before copying any of them to the long-lived match index.
        internal void CheckCaptured(int revision,NativeCapture source)
        {
            Require(!closed && sealedMap && version==revision && owner==Thread.CurrentThread.ManagedThreadId && source!=null);
            CheckMappedActors(revision,source);
        }

        void CheckMappedActors(int after,NativeCapture source=null)
        {
            check();
            using(var manager=new N.Ref(N.ExactObject(N.Call(world.Root.Value,"get_EntityManager"),N.Class(Manager))))
            {
                P m=manager.Value;
                Require(N.ValueCall(m,"get_World")==world.Root.Value && N.Int(N.ValueCall(m,"get_Version"))==after);
                foreach(var pair in entities)
                {
                    P e=pair.Value.Entity.Value;
                    ulong raw=N.ReadUInt64(N.Field(e,"m_RawData")),id;
                    bool live=raw==pair.Value.Token && N.Bool(N.ValueCall(m,"Exists",N.Unbox(e)));
                    if(source!=null && (!live || !source.TryReference(world.Generation,raw,out id) || id!=pair.Key))
                        throw new InvalidDataException("Captured actor changed during encoding");
                    Require(live);
                }
                check();
                Require(N.Int(N.ValueCall(m,"get_Version"))==after && N.ValueCall(m,"get_World")==world.Root.Value);
            }
        }

        // Copy the actual local Entity values, never the borrowed native map.
        // A single rooted array survives the release of the opening boxes.
        internal sealed class Index : IDisposable,IOpeningActors
        {
            struct Entry
            {
                internal int Slot;
                internal ulong Token;
                internal string Kind;
                internal int? Prefab;
                internal bool? Enemy;
            }
            readonly int owner=Thread.CurrentThread.ManagedThreadId;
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
                    var saved=facts.References[(int)pair.Key];
                    slots.Add(pair.Key,new Entry {Slot=slot,Token=pair.Value.Token,Kind=saved.Kind,
                        Prefab=saved.ObjectId,Enemy=saved.IsEnemy});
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

            public ulong Generation
            {
                get
                {
                    Validate(array!=null && Thread.CurrentThread.ManagedThreadId==owner && world.Matches());
                    return world.Generation;
                }
            }

            // Cheap lookups inside an already fenced operation. The caller
            // still checks Exists, raw token and components on the actual box.
            bool Get(ulong id,out Entry entry)
            {
                Validate(Thread.CurrentThread.ManagedThreadId==owner && array!=null);
                return slots.TryGetValue(id,out entry);
            }

            public ulong UnitToken(ulong id)
            {
                Entry item;
                return Get(id,out item) && item.Kind=="units"?item.Token:0;
            }

            public bool MatchesUnit(ulong id,ulong token,int prefab,bool enemy)
            {
                Entry item;
                return Get(id,out item) && item.Kind=="units" && item.Token==token &&
                    item.Prefab==prefab && item.Enemy==enemy;
            }

            public ulong BuildingToken(ulong id,int prefab)
            {
                Entry item;
                return Get(id,out item) && (item.Kind=="buildings" || item.Kind=="farms") &&
                    (prefab==0 || item.Prefab==prefab)?item.Token:0;
            }

            // Match the directory from the verified offer against the exact
            // local loaded array, including non-selectable children. No network
            // entity token participates in this check.
            internal void CheckReplica(NativeWorldBinding binding,NativeSaveFacts facts)
            {
                Validate(binding==world && Generation==binding.Generation && facts!=null);
                int count=0;
                foreach(var item in facts.References.Values)
                {
                    if(!Mapped(item))continue;
                    Entry entry;
                    Validate(Get((ulong)item.ReferenceId,out entry) && entry.Kind==item.Kind &&
                        entry.Prefab==item.ObjectId && entry.Enemy==item.IsEnemy && entry.Token!=0);
                    using(var box=Box(entry.Slot))
                        Validate(N.ReadUInt64(N.Field(box.Value,"m_RawData"))==entry.Token);
                    ++count;
                }
                Validate(count==slots.Count && Generation==binding.Generation);
            }

            internal ulong CitizenToken(ulong id)
            {
                Entry entry;
                Validate(slots.TryGetValue(id,out entry) && entry.Kind=="citizens");
                return entry.Token;
            }

            internal N.Ref Citizen(ulong id,out ulong token)
            {
                token=CitizenToken(id);
                return Find(id,token,"citizens");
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

        // A new game freezes before any player cast. v112 has no transfer
        // for active spells. Never silently discard an effect or replay a
        // queued summon as an order on the guest.
        static readonly string[] spellMarkers={
            "Components.Meteorite","Components.RawComponents.MeteoriteRainTarget",
            "Components.RawComponents.DeathRay","Components.RawComponents.SpellEffect",
            "Components.RawComponents.SummonSpell","Components.RawComponents.SummonSpellPoint"
        };
        N.SingletonReader spellReader;

        internal static void CheckSpellPayload(SpellCheckpoint spells)
        {
            if(spells==null || spells.RayOwner!=0 || spells.Objects==null || spells.Objects.Length!=0 ||
                spells.Summons==null || spells.Summons.Length!=0 || spells.Points==null || spells.Points.Length!=0 ||
                spells.Effects==null || spells.Effects.Length!=0)
                throw new InvalidOperationException("Unexpected new map spells");
        }

        internal void CheckNewMapSpells(string phase,SessionTrace trace)
        {
            Require(!closed && sealedMap && owner==Thread.CurrentThread.ManagedThreadId);
            check();
            Require(world.Matches());
            string marker=null;
            int count=-1;
            try
            {
                if(spellReader==null)spellReader=new N.SingletonReader();
                using(var manager=new N.Ref(N.ExactObject(N.Call(world.Root.Value,"get_EntityManager"),N.Class(Manager))))
                {
                    P m=manager.Value;
                    foreach(var name in spellMarkers)
                    {
                        marker=name;
                        count=-1;
                        Require(world.Matches() && N.ValueCall(m,"get_World")==world.Root.Value &&
                            N.Int(N.ValueCall(m,"get_Version"))==version);
                        count=spellReader.Count(m,name);
                        if(count!=0)throw new InvalidOperationException("Unexpected new map spells");
                    }
                    Require(world.Matches() && N.ValueCall(m,"get_World")==world.Root.Value &&
                        N.Int(N.ValueCall(m,"get_Version"))==version);
                }
                check();
            }
            catch
            {
                trace.Event("opening-spell-failed",new {phase,marker,count});
                throw;
            }
            trace.Event("opening-spells-clear",new {phase,types=spellMarkers.Length});
        }

        static void QueueCheck(bool ok)
        {
            if(!ok)throw new InvalidOperationException("Opening queue mismatch");
        }

        static int OrderInteger(P box,string field)
        {
            return N.Int(N.ExactObject(N.Field(box,field),N.Class("System.Int32")));
        }

        static N.Ref OrderField(P box,string field,string type)
        {
            return new N.Ref(N.ExactObject(N.Field(box,field),N.Class(type)));
        }

        void VerifyOrder(P manager,P row,SavedOrder expected)
        {
            using(var type=OrderField(row,"commandType","Utility.EnumsStorage.UnitQueueCommandType"))
            using(var skill=OrderField(row,"sourceSkill","Utility.EnumsStorage.UnitSkillType"))
            using(var point=OrderField(row,"point","Unity.Mathematics.float2"))
            using(var direction=OrderField(row,"direction","Unity.Mathematics.float2"))
            using(var target=OrderField(row,"entity",Entity))
            {
                QueueCheck(OrderInteger(row,"groupId")==expected.Group &&
                    OrderInteger(type.Value,"value__")==expected.Type && OrderInteger(skill.Value,"value__")==expected.Skill &&
                    Number(point.Value,"x")==expected.X && Number(point.Value,"y")==expected.Z &&
                    Number(direction.Value,"x")==expected.DirectionX && Number(direction.Value,"y")==expected.DirectionZ);
                ulong token=N.ReadUInt64(N.Field(target.Value,"m_RawData"));
                if(expected.TargetKind==SavedOrderTarget.None)
                {
                    QueueCheck(token==0);
                    return;
                }
                Local local;
                if(expected.TargetKind!=SavedOrderTarget.NativeReference ||
                    !entities.TryGetValue((ulong)expected.Target,out local) || local.Token!=token)
                    throw new InvalidOperationException("Opening queue target changed");
                Verify(manager,local.Entity.Value,token);
            }
        }

        static void CrewCheck(bool ok)
        {
            if(!ok)throw new InvalidOperationException("Opening crew mismatch");
        }

        // A passenger is an existing citizen. Resolve the holder list by
        // local Entity identity and verify each citizen points back to it.
        internal void VerifyCrew(MapReplica.Visual[] actors,Dictionary<ulong,ulong> expected,string phase,SessionTrace trace)
        {
            Require(!closed && sealedMap && owner==Thread.CurrentThread.ManagedThreadId);
            check();
            int id=0,verified=0,buffers=0;
            ulong passenger=0;
            NativeReadBuffer reader=null;
            try
            {
                var pending=new Dictionary<ulong,ulong>();
                foreach(ulong member in expected.Keys)pending.Add(entities[member].Token,member);
                using(var manager=new N.Ref(N.ExactObject(N.Call(world.Root.Value,"get_EntityManager"),N.Class(Manager))))
                using(var debug=new N.Ref(N.ExactObject(N.ValueCall(manager.Value,"get_Debug"),N.Class(Debug))))
                {
                    P m=manager.Value;
                    foreach(var actor in actors)
                    {
                        id=actor.Id;
                        passenger=0;
                        var local=entities[(ulong)id];
                        P unit=local.Entity.Value;
                        Verify(m,unit,local.Token);
                        if(!components.Has(m,unit,CrewItem))continue;
                        if(reader==null)
                        {
                            CrewCheck(N.FieldShape(CrewItem,"ghost")==Entity && N.FieldShape(Ghost,"rootUnit")==Entity);
                            reader=new NativeReadBuffer(CrewItem);
                        }
                        ++buffers;
                        reader.Read(m,unit,7,()=>Verify(m,unit,local.Token),row=>{
                            using(var reference=new N.Ref(N.ExactObject(N.Field(row,"ghost"),N.Class(Entity))))
                            {
                                ulong token=N.ReadUInt64(N.Field(reference.Value,"m_RawData"));
                                CrewCheck(pending.TryGetValue(token,out passenger) && pending.Remove(token) &&
                                    expected[passenger]==(ulong)id);
                                var saved=entities[passenger];
                                P citizen=saved.Entity.Value;
                                Verify(m,citizen,token);
                                CrewCheck(components.Has(m,citizen,Citizen) && !components.Has(m,citizen,Prefab) &&
                                    !components.Has(m,citizen,Enemy) && components.Has(m,citizen,Ghost));
                                using(var ghost=Copy(m,debug.Value,citizen,Ghost))
                                using(var root=new N.Ref(N.ExactObject(N.Field(ghost.Value,"rootUnit"),N.Class(Entity))))
                                using(var identity=Copy(m,debug.Value,citizen,ObjectId))
                                    CrewCheck(N.ReadUInt64(N.Field(root.Value,"m_RawData"))==local.Token &&
                                        N.Int(N.ExactObject(N.Field(identity.Value,"value"),N.Class("System.Int32")))==saved.Prefab);
                                Verify(m,citizen,token);
                                ++verified;
                            }
                        });
                    }
                }
                CrewCheck(pending.Count==0 && verified==expected.Count);
                check();
            }
            catch
            {
                trace.Event("crew-buffer-failed",new {phase,id,passenger,verified,expected=expected.Count});
                throw;
            }
            finally {if(reader!=null)reader.Dispose();}
            trace.Event("crew-buffers-verified",new {phase,buffers,verified});
        }

        // A valid file pair alone cannot prove that the native loader copied
        // the same queue, in the same order, onto the same local units.
        internal void VerifyOrders(MapReplica.Visual[] actors,OpeningQueues queues,string phase,SessionTrace trace)
        {
            Require(!closed && sealedMap && owner==Thread.CurrentThread.ManagedThreadId);
            check();
            int id=0,index=0,verified=0,buffers=0;
            NativeReadBuffer reader=null;
            try
            {
                using(var manager=new N.Ref(N.ExactObject(N.Call(world.Root.Value,"get_EntityManager"),N.Class(Manager))))
                {
                    P m=manager.Value;
                    foreach(var actor in actors)
                    {
                        id=actor.Id;index=0;
                        var local=entities[(ulong)id];
                        P unit=local.Entity.Value;
                        Verify(m,unit,local.Token);
                        var saved=queues.For(id);
                        if(!components.Has(m,unit,QueueItem))
                        {
                            QueueCheck(saved.Length==0);
                            continue;
                        }
                        if(reader==null)reader=new NativeReadBuffer(QueueItem);
                        ++buffers;
                        int count=reader.Read(m,unit,CommandCheckpoint.MaxOrdersPerUnit,
                            ()=>Verify(m,unit,local.Token),row=>{
                                QueueCheck(index<saved.Length);
                                VerifyOrder(m,row,saved[index]);
                                ++index;
                            });
                        QueueCheck(count==saved.Length && index==count);
                        verified+=count;
                    }
                }
                QueueCheck(verified==queues.Count);
                check();
            }
            catch
            {
                trace.Event("order-buffer-failed",new {phase,id,index,verified});
                throw;
            }
            finally {if(reader!=null)reader.Dispose();}
            trace.Event("order-buffers-verified",new {phase,buffers,verified});
        }

        // Only unit and building roots have a visual row. Farm children
        // follow their own saved pose and parent validation.
        internal MapReplica.Visual[] CaptureVisuals(NativeSaveFacts facts,SessionTrace trace)
        {
            Require(!closed && sealedMap && owner==Thread.CurrentThread.ManagedThreadId);
            var result=new List<MapReplica.Visual>();
            int bars=0,disabled=0,buildings=0;
            foreach(var item in facts.References.Values)
            {
                bool unit=item.Kind=="units";
                if(!unit && item.Kind!="buildings")continue;
                ulong id=(ulong)item.ReferenceId;
                try
                {
                    Require(result.Count<100000 && item.ObjectId.HasValue && (!unit || item.IsEnemy.HasValue));
                    byte orientation;
                    var visual=Read(id,entities[id].Token,item.ObjectId.Value,unit?item.IsEnemy:null,out orientation);
                    if(visual.BarFill.HasValue)++bars;
                    if(visual.Disabled)++disabled;
                    if(!unit)++buildings;
                    result.Add(visual);
                }
                catch
                {
                    trace.Event("capture-visual-failed",new {id,unit});
                    throw;
                }
            }
            trace.Event("capture-visuals",new {units=result.Count-buildings,buildings,bars,disabled});
            return result.ToArray();
        }

        readonly Dictionary<int,MapReplica.Visual> buildingViews=new Dictionary<int,MapReplica.Visual>();

        internal void RememberBuildings(MapReplica baseline,NativeSaveFacts facts)
        {
            Require(!closed && owner==Thread.CurrentThread.ManagedThreadId && buildingViews.Count==0);
            foreach(var view in baseline.Objects)
                if(facts.References[view.Id].Kind=="buildings")buildingViews.Add(view.Id,view);
            foreach(var item in facts.References.Values)
                if(item.Kind=="buildings" && !buildingViews.ContainsKey(item.ReferenceId))
                    throw new InvalidOperationException("Missing opening building view");
        }

        MapReplica.Visual Read(ulong id,ulong token,int prefab,bool? enemy,out byte orientation)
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
                    var state=new MapReplica.Visual{Id=checked((int)id),ObjectId=prefab,
                        X=Number(position.Value,"x"),Y=Number(position.Value,"y"),Z=Number(position.Value,"z"),
                        Health=Number(hp.Value,"currentHealth"),AttackTimer=Number(hp.Value,"underAttackTimerEnd"),
                        Disabled=components.Has(m,e,Disabled),BarFill=NativeHealthBar.Capture(components,m,debug.Value,e,token)};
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

        // The game's save does not carry these renderer values. Restore them
        // once on the isolated replica, after binding and before public use.
        // Position, faction, disabled state and HP must already match the save.
        internal void RestoreDisplay(MapReplica baseline,NativeSaveFacts facts,Action fence,SessionTrace trace)
        {
            int id=0,timers=0,bars=0;
            string phase="read";
            N.Ref healthSetter=null,barSetter=null;
            try
            {
                fence();
                foreach(var expected in baseline.Objects)
                {
                    phase="read";
                    id=expected.Id;
                    var saved=facts.References[id];
                    bool unit=saved.Kind=="units";
                    Require((unit && saved.IsEnemy.HasValue || saved.Kind=="buildings") &&
                        saved.ObjectId==expected.ObjectId);
                    var entry=entities[(ulong)id];
                    byte orientation;
                    bool? side=unit?saved.IsEnemy:null;
                    var actual=Read((ulong)id,entry.Token,expected.ObjectId,side,out orientation);
                    Require(actual.X==expected.X && actual.Y==expected.Y && actual.Z==expected.Z &&
                        actual.Health==expected.Health && actual.Disabled==expected.Disabled &&
                        actual.BarFill.HasValue==expected.BarFill.HasValue);
                    if(actual.AttackTimer==expected.AttackTimer && actual.BarFill==expected.BarFill)continue;
                    using(var manager=new N.Ref(N.ExactObject(N.Call(world.Root.Value,"get_EntityManager"),N.Class(Manager))))
                    using(var debug=new N.Ref(N.ExactObject(N.ValueCall(manager.Value,"get_Debug"),N.Class(Debug))))
                    {
                        P m=manager.Value,e=entry.Entity.Value;
                        Action guard=()=>{fence();Verify(m,e,entry.Token);};
                        guard();
                        if(actual.AttackTimer!=expected.AttackTimer)
                        {
                            phase="timer";
                            using(var hp=Copy(m,debug.Value,e,Health))
                            {
                                Require(Number(hp.Value,"currentHealth")==expected.Health &&
                                    Number(hp.Value,"underAttackTimerEnd")==actual.AttackTimer &&
                                    !float.IsInfinity(expected.AttackTimer) && !float.IsNaN(expected.AttackTimer));
                                if(healthSetter==null)healthSetter=NativeLoad.HealthSetter();
                                N.PutFloat(hp.Value,"underAttackTimerEnd",expected.AttackTimer);
                                NativeLoad.WriteHealth(healthSetter,m,e,hp.Value,guard);
                            }
                            using(var hp=Copy(m,debug.Value,e,Health))
                                Require(Number(hp.Value,"currentHealth")==expected.Health &&
                                    Number(hp.Value,"underAttackTimerEnd")==expected.AttackTimer);
                            ++timers;
                        }
                        if(actual.BarFill!=expected.BarFill)
                        {
                            phase="bar";
                            if(barSetter==null)barSetter=NativeLoad.BarSetter();
                            Require(NativeHealthBar.Display(components,m,debug.Value,e,entry.Token,
                                expected.BarFill.Value,guard,()=>barSetter));
                            ++bars;
                        }
                        guard();
                    }
                }
                fence();
                trace.Event("replica-display-bound",new {actors=baseline.Objects.Length,timers,bars});
            }
            catch(Exception error)
            {
                trace.Event("replica-display-failed",new {id,phase,timers,bars,error=error.GetType().Name});
                throw;
            }
            finally
            {
                if(healthSetter!=null)healthSetter.Dispose();
                if(barSetter!=null)barSetter.Dispose();
            }
        }

        static void VerifyDisplay(MapReplica.Visual expected,MapReplica.Visual state)
        {
            if(expected.AttackTimer!=state.AttackTimer || expected.Disabled!=state.Disabled ||
                expected.BarFill!=state.BarFill || expected.Y!=state.Y)
                throw new InvalidOperationException("Opening display changed");
        }

        internal void VerifyUnit(MapReplica.Visual expected,ulong token,bool enemy)
        {
            byte unused;
            var state=Read((ulong)expected.Id,token,expected.ObjectId,enemy,out unused);
            if(state.X!=expected.X || state.Y!=expected.Y || state.Z!=expected.Z)
                throw new InvalidOperationException("Frozen unit position changed");
            if(state.Health!=expected.Health)throw new InvalidOperationException("Frozen unit health changed");
            VerifyDisplay(expected,state);
        }

        internal BuildingRecord ReadBuilding(ulong id,ulong token,int prefab)
        {
            byte facing;
            var view=Read(id,token,prefab,null,out facing);
            VerifyDisplay(buildingViews[view.Id],view);
            return new BuildingRecord{ObjectId=prefab,Orientation=facing,
                State=new StateRecord{Id=id,X=view.X,Y=view.Y,Z=view.Z,Health=view.Health}};
        }

        public void Dispose()
        {
            if(closed)return;
            closed=true;
            foreach(var entity in entities.Values)entity.Entity.Dispose();
            components.Dispose();
            buildingViews.Clear();
            entities.Clear();
            tokens.Clear();
        }
    }
}
