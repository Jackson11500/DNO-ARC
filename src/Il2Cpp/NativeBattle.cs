using System;
using System.IO;
using System.Collections.Generic;
using DnoCoop.Core;
using P = System.IntPtr;
using N = DnoCoop.Il2Cpp.Native;

namespace DnoCoop.Il2Cpp
{
    // Bind only a local unit entity. Read its actual components in the
    // current world and release all copies at the end of each operation.
    internal sealed partial class NativeBattle : IDisposable
    {
        const string Entity="Unity.Entities.Entity", Transform="Unity.Transforms.LocalTransform",
            Health="Components.Health", Vector="Unity.Mathematics.float3",
            Quaternion="Unity.Mathematics.quaternion", Rotation="Unity.Mathematics.float4",
            Manager="Unity.Entities.EntityManager";
        readonly bool host;
        readonly IBattleWorld world;
        readonly Action check;
        readonly Func<P> currentWorld;

        readonly NativeOpening.Index opening;

        // Copy only a local query result or instantiated Entity. Like the
        // opening index, keep value-type pages, not a GC handle per soldier.
        // Birth IDs are never reused, and the session caps all units at 100k.
        const int PageSize=256;
        readonly List<N.Ref> spawned=new List<N.Ref>();
        struct SpawnSlot
        {
            internal int Slot;
            internal ulong? Bar;
        }
        readonly Dictionary<ulong,SpawnSlot> spawnSlots=new Dictionary<ulong,SpawnSlot>();
        NativeReadBuffer replicaLinks;
        int allocated;

        internal unsafe void RememberSpawn(ulong id,P entity,ulong? bar=null)
        {
            check();
            if(disposed || id==0 || opening==null || opening.UnitToken(id)!=0 ||
                spawnSlots.ContainsKey(id) || allocated>=BattleUnits.Limit)
                throw new InvalidOperationException("Invalid replica unit index");
            N.ExactObject(entity,N.Class(Entity));
            int offset=allocated%PageSize;
            if(offset==0)
            {
                var array=N.NewRecordArray(N.Class(Entity),PageSize);
                spawned.Add(array);
                if(N.BoxShape(array.Value)!=Entity+"[]" || N.Int(N.Call(array.Value,"get_Length"))!=PageSize)
                    throw new InvalidOperationException("Invalid replica unit index");
            }
            N.Call(spawned[allocated/PageSize].Value,"SetValueImpl",entity,(P)(&offset));
            spawnSlots.Add(id,new SpawnSlot{Slot=allocated++,Bar=bar});
            check();
        }

        // A query excludes disabled entities. Only an exact local Entity
        // which has ceased to exist AND lost its binding can be retired here.
        // Transient event-only units are owned by their original notifications.
        internal bool HostRootGone(P manager,ulong id,ulong token)
        {
            if(!host || disposed || token==0)throw new InvalidOperationException("Invalid host retirement");
            if(!spawnSlots.ContainsKey(id) && (opening==null || opening.UnitToken(id)!=token))return false;
            using(var entity=UnitBox(id,token))
            {
                if(N.ReadUInt64(N.Field(entity.Value,"m_RawData"))!=token)
                    throw new InvalidOperationException("Invalid host retirement");
                bool live=N.Bool(N.ValueCall(manager,"Exists",N.Unbox(entity.Value)));
                if(world.UnitGeneration(id)!=(live?token:0UL))
                    throw new InvalidOperationException("Invalid host retirement");
                return !live;
            }
        }

        internal bool RemoveReplica(ulong id,ulong token,int prefab,bool enemy,Func<bool> isolated,ref string phase)
        {
            Action guard=()=>{
                check();
                if(host || disposed || isolated==null || !isolated())
                    throw new InvalidOperationException("Lost replica retirement boundary");
            };
            guard();
            phase="jobs";
            P owner=currentWorld(),type=N.Class(Manager);
            N.ExactMethod(type,"CompleteAllTrackedJobs",false,"System.Void");
            using(var manager=new N.Ref(N.ExactObject(N.Call(owner,"get_EntityManager"),type)))
            {
                if(N.ValueCall(manager.Value,"get_World")!=owner)
                    throw new InvalidOperationException("Lost replica retirement boundary");
                N.ValueCall(manager.Value,"CompleteAllTrackedJobs");
            }
            guard();
            phase="identity";
            if(currentWorld()!=owner)throw new InvalidOperationException("Lost replica retirement boundary");
            bool direct;
            SpawnSlot slot;
            spawnSlots.TryGetValue(id,out slot);
            using(var actor=new Actor(this,id,token))
                direct=actor.RetireReplica(prefab,enemy,slot.Bar,guard,ref phase);
            if(!spawnSlots.Remove(id) && (opening==null || opening.UnitToken(id)!=token))
                throw new InvalidOperationException("Invalid replica unit index");
            return direct;
        }

        unsafe N.Ref UnitBox(ulong id,ulong token)
        {
            var box=opening==null?null:opening.Find(id,token,"units");
            if(box!=null)return box;
            SpawnSlot saved;
            if(!spawnSlots.TryGetValue(id,out saved))
            {
                if(host)return world.ReadUnitEntity(id,token);
                throw new InvalidOperationException("Invalid replica unit index");
            }
            int offset=saved.Slot%PageSize;
            P value=N.Call(spawned[saved.Slot/PageSize].Value,"GetValueImpl",(P)(&offset));
            // Actor.Current checks the full local token, manager and Exists
            // before reading even the first component from this box.
            return new N.Ref(N.ExactObject(value,N.Class(Entity)));
        }

        N.Ref BuildingBox(ITownWorld map,ulong id,ulong token,bool field=false)
        {
            var box=opening==null?null:opening.Find(id,token,field?"farms":"buildings");
            if(box!=null)return box;
            int slot;
            if(!field && siteSlots.TryGetValue(id,out slot))return SiteBox(slot,token);
            return map.ReadBuildingEntity(id,token);
        }

        internal NativeBattle(bool host,IBattleWorld world,Action check,Func<P> currentWorld,NativeOpening.Index opening=null)
        {
            this.opening=opening;
            this.host=host;
            this.world=world;
            this.check=check;
            this.currentWorld=currentWorld;
            N.ExactMethod(N.Class(Manager),"Exists",false,"System.Boolean",Entity);
            N.ExactMethod(N.Class(Vector),"get_xz",false,"Unity.Mathematics.float2");
        }

        void Verify(ulong id,ulong token)
        {
            if(id==0 || token==0 || token!=world.UnitGeneration(id))
                throw new InvalidOperationException("Stale combat component");
        }

        const string Debug=Manager+"/EntityManagerDebug", Unit="Components.Unit",
            Prefab="Unity.Entities.Prefab", Parent="Unity.Transforms.Parent", Enemy="Components.Enemy";
        const string Filter="Components.UnitSearchFilterState", Search="Utility.EnumsStorage.UnitSearchFilter",
            Dead="Components.RawComponents.Dead", Dying="Components.RawComponents.DelayedDestroy",
            Disabled="Unity.Entities.Disabled", Destroy="Components.RawComponents.BuildingDestroyRequest";
        const string UnitBase="Components.UnitBase", UnitData="Components.Structs.UnitBaseData",
            Citizen="Components.Citizen", Summoned="Components.RawComponents.Summoned",
            Exploded="Components.RawComponents.Exploded", Tower="Components.RawComponents.UnitOnTower",
            Crew="Components.RawComponents.GhostCitizenReference", Healer="Components.Skills.Healer";
        NativeComponents components;
        const string ReplicaGroup="Unity.Entities.LinkedEntityGroup";
        const string SpawnPrefab="Door407.DOTS.Core.Runtime.Components.ObjectId";
        const string UnitFog="Components.RawComponents.HideUnitInFog";
        const string AnimKind="Components.MmAnimationPropertyType",AnimTime="Components.MmAnimationPropertyTime",
            AnimLoop="Components.MmAnimationPropertyLoop",AnimSpeed="Components.MmAnimationPropertyAttackSpeedModifier",
            AnimEmission="Components.MmAnimationPropertyEmission",HiddenRenderer="Unity.Rendering.DisableRendering",
            HoldTag="Components.RawComponents.InHold",MoveLimit="Components.RawComponents.ArmyMoveLimiter",
            AgentData="Components.Structs.NavigationAgentBaseData";
        static readonly string[] AnimationTypes={AnimKind,AnimTime,AnimLoop,AnimSpeed,AnimEmission};
        N.Ref transformSetter,barSetter,unitFogSetter,healthSetter;
        N.Ref BarSetter()
        {
            if(host || disposed)throw new InvalidOperationException("Invalid native health bar");
            if(barSetter==null)barSetter=NativeLoad.BarSetter();
            return barSetter;
        }
        bool disposed;

        public void Dispose()
        {
            disposed=true;
            foreach(var page in spawned)page.Dispose();
            spawned.Clear();
            spawnSlots.Clear();
            if(replicaLinks!=null){replicaLinks.Dispose();replicaLinks=null;}
            foreach(var held in crewEntities.Values)held.Entity.Dispose();
            crewEntities.Clear();
            if(timeSetter!=null){timeSetter.Dispose();timeSetter=null;}
            if(timeEntity!=null){timeEntity.Dispose();timeEntity=null;}
            if(timeTypes!=null){timeTypes.Dispose();timeTypes=null;}
            if(orderBuffer!=null){orderBuffer.Dispose();orderBuffer=null;}
            if(queueTime!=null){queueTime.Dispose();queueTime=null;}
            if(unitFogSetter!=null){unitFogSetter.Dispose();unitFogSetter=null;}
            if(facingSetter!=null){facingSetter.Dispose();facingSetter=null;}
            if(healthSetter!=null){healthSetter.Dispose();healthSetter=null;}
            if(barSetter!=null){barSetter.Dispose();barSetter=null;}
            if(transformSetter!=null){transformSetter.Dispose();transformSetter=null;}
            if(components!=null)components.Dispose();
            if(rayComponents!=null)rayComponents.Dispose();
            foreach(var page in sitePages)page.Dispose();
            sitePages.Clear();
            siteSlots.Clear();
            freeSites.Clear();
            if(siteTypes!=null)siteTypes.Dispose();
            if(buildingComponents!=null)buildingComponents.Dispose();
            if(farmComponents!=null)farmComponents.Dispose();
            if(places!=null)places.Dispose();
            if(seats!=null)seats.Dispose();
            if(wallBuffer!=null)wallBuffer.Dispose();
            if(wallTypes!=null)wallTypes.Dispose();
        }

        // A new read scope owns exactly one Entity, its manager and the
        // component accessor. Never combine copies from two unit lookups.
        sealed class Actor : IDisposable
        {
            readonly NativeBattle battle;
            readonly ulong id,token;
            readonly P owner;
            readonly int version;
            N.Ref manager,entity,debug;
            internal P Value {get{return entity.Value;}}
            internal bool Exists {get;private set;}

            internal Actor(NativeBattle battle,ulong id,ulong token)
            {
                this.battle=battle;
                this.id=id;
                this.token=token;
                if(battle.disposed)throw new ObjectDisposedException("NativeBattle");
                battle.Verify(id,token);
                try
                {
                    if(battle.components==null)
                    {
                        var names=new System.Collections.Generic.List<string>{Unit,Prefab,Parent,Enemy,Health,Transform,Filter,Dead,Dying,Disabled,Destroy,
                            UnitBase,Citizen,Summoned,Exploded,Tower,Crew,Healer};
                        NativeHealthBar.Contract();
                        if(N.FieldShape(UnitFog,"Value")!="System.Single")
                            throw new InvalidOperationException("Invalid unit fog");
                        names.Add(UnitFog);
                        if(!battle.host)names.Add(ReplicaGroup);
                        names.Add(SpawnPrefab);
                        if(battle.host)
                        {
                            foreach(var type in AnimationTypes)
                                if(N.FieldShape(type,"Value")!="System.Single")
                                    throw new InvalidOperationException("Invalid actor presentation");
                            if(N.FieldShape(MoveLimit,"navigationLimiter")!=AgentData)
                                throw new InvalidOperationException("Invalid actor presentation");
                            foreach(string field in new[]{"speed","rotationSpeed","acceleration","speedRotationSlowdown"})
                                if(N.FieldShape(AgentData,field)!="System.Single")
                                    throw new InvalidOperationException("Invalid actor presentation");
                            names.AddRange(AnimationTypes);
                            names.AddRange(new[]{HiddenRenderer,HoldTag,MoveLimit});
                        }
                        names.AddRange(new[]{BuildingBase,NativeHealthBar.Reference,NativeHealthBar.Fill});
                        names.AddRange(SkillComponents);
                        battle.components=new NativeComponents(names);
                    }
                    owner=battle.currentWorld();
                    manager=new N.Ref(N.ExactObject(N.Call(owner,"get_EntityManager"),N.Class(Manager)));
                    version=N.Int(N.ValueCall(manager.Value,"get_Version"));
                    entity=battle.UnitBox(id,token);
                    if(entity==null)throw new InvalidOperationException("Missing combat component");
                    N.ExactObject(Value,N.Class(Entity));
                    Exists=Current();
                    if(!Exists)return;
                    if(!Has(Unit) || Has(Prefab) || Has(Parent))
                        throw new InvalidOperationException("Invalid combat unit root");
                    debug=new N.Ref(N.ExactObject(N.ValueCall(manager.Value,"get_Debug"),N.Class(Debug)));
                }
                catch { Dispose();throw; }
            }

            internal bool Current()
            {
                battle.Verify(id,token);
                if(battle.currentWorld()!=owner || N.Static("Unity.Entities.World","get_DefaultGameObjectInjectionWorld")!=owner ||
                    N.ValueCall(manager.Value,"get_World")!=owner ||
                    N.Int(N.ValueCall(manager.Value,"get_Version"))!=version ||
                    N.ReadUInt64(N.Field(Value,"m_RawData"))!=token)
                    throw new InvalidOperationException("Stale combat component");
                return N.Bool(N.ValueCall(manager.Value,"Exists",N.Unbox(Value)));
            }

            // The local birth, never a network id, authorizes removal.
            // Certify root and bar again after detaching the UI. Never
            // retain a borrowed DynamicBuffer while destroying an entity.
            void CheckRemovalGroup(ulong bar,Action owned)
            {
                if(Has(Crew) || Has(Tower) || Has(BuildingBase) ||
                    Has(NativeHealthBar.Reference)!=(bar!=0) || Has(ReplicaGroup)!=(bar!=0))
                    throw new InvalidOperationException("Invalid replica retirement root");
                if(bar==0)return;
                Action stable=()=>{
                    owned();
                    if(N.Int(N.ValueCall(manager.Value,"get_Version"))!=version ||
                        !N.Bool(N.ValueCall(manager.Value,"Exists",N.Unbox(Value))))
                        throw new InvalidOperationException("Invalid replica retirement root");
                };
                stable();
                using(var target=NativeHealthBar.Linked(battle.components,debug.Value,Value))
                {
                    NativeHealthBar.Target(battle.components,manager.Value,debug.Value,target.Value,token,bar);
                    if(battle.components.Has(manager.Value,target.Value,ReplicaGroup))
                        throw new InvalidOperationException("Invalid replica retirement group");
                }
                if(battle.replicaLinks==null)battle.replicaLinks=new NativeReadBuffer(ReplicaGroup);
                int index=0;
                bool exact=true;
                battle.replicaLinks.Read(manager.Value,Value,4096,stable,member=>{
                    ulong child=N.ReadUInt64(N.Field(N.ExactObject(N.Field(member,"Value"),N.Class(Entity)),"m_RawData"));
                    exact&=index<2 && child==(index==0?token:bar);
                    ++index;
                });
                if(!exact || index!=2)throw new InvalidOperationException("Invalid replica retirement group");
            }

            internal bool RetireReplica(int prefab,bool enemy,ulong? simpleBar,Action guard,ref string phase)
            {
                Action owned=()=>{
                    guard();
                    if(battle.currentWorld()!=owner || N.Static("Unity.Entities.World","get_DefaultGameObjectInjectionWorld")!=owner ||
                        N.ValueCall(manager.Value,"get_World")!=owner || N.ReadUInt64(N.Field(Value,"m_RawData"))!=token)
                        throw new InvalidOperationException("Lost replica retirement boundary");
                };
                using(var actual=Copy(SpawnPrefab))
                    if(N.Int(N.ExactObject(N.Field(actual.Value,"value"),N.Class("System.Int32")))!=prefab ||
                        Has(Enemy)!=enemy || !Current())
                        throw new InvalidOperationException("Invalid replica retirement root");
                bool direct=simpleBar.HasValue && !Has(Crew) && !Has(Tower) && !Has(BuildingBase);
                ulong bar=simpleBar.GetValueOrDefault();
                P destroy=direct?N.ExactMethod(N.Class(Manager),"DestroyEntity",false,"System.Void",Entity):P.Zero;
                owned();
                if(direct)
                {
                    phase="group";
                    CheckRemovalGroup(bar,owned);
                }
                if(!Current())throw new InvalidOperationException("Invalid replica retirement root");
                using(var child=direct && bar!=0?NativeHealthBar.Linked(battle.components,debug.Value,Value):null)
                {
                    if(child!=null && N.ReadUInt64(N.Field(child.Value,"m_RawData"))!=bar)
                        throw new InvalidOperationException("Invalid replica retirement group");
                    phase=direct?"detach":"presentation";
                    battle.world.RemoveVisual(id,token,Value,direct);
                    if(battle.world.UnitGeneration(id)!=0)throw new InvalidOperationException("Retired unit still bound");
                    owned();
                    if(direct)
                    {
                        if(N.Int(N.ValueCall(manager.Value,"get_Version"))!=version ||
                            !N.Bool(N.ValueCall(manager.Value,"Exists",N.Unbox(Value))) ||
                            !Has(Unit) || Has(Prefab) || Has(Parent) || Has(Enemy)!=enemy)
                            throw new InvalidOperationException("Invalid replica retirement root");
                        using(var actual=Copy(SpawnPrefab))
                            if(N.Int(N.ExactObject(N.Field(actual.Value,"value"),N.Class("System.Int32")))!=prefab)
                                throw new InvalidOperationException("Invalid replica retirement root");
                        phase="detached-group";
                        CheckRemovalGroup(bar,owned);
                        owned();
                        phase="destroy";
                        N.LoadInvoke(destroy,N.Unbox(manager.Value),N.Unbox(Value));
                    }
                    phase="verify";
                    owned();
                    if(N.Bool(N.ValueCall(manager.Value,"Exists",N.Unbox(Value))) || battle.world.UnitGeneration(id)!=0)
                        throw new InvalidOperationException("Replica retirement not confirmed");
                    if(child!=null && (N.ReadUInt64(N.Field(child.Value,"m_RawData"))!=bar ||
                        N.Bool(N.ValueCall(manager.Value,"Exists",N.Unbox(child.Value)))))
                        throw new InvalidOperationException("Replica health bar still live");
                }
                return direct;
            }

            void DisplayFence()
            {
                battle.check();
                if(battle.host || battle.disposed || !Current() || !Has(Transform))
                    throw new InvalidOperationException("Stale combat component");
            }

            internal void SetTransform(P component)
            {
                DisplayFence();
                if(battle.transformSetter==null)battle.transformSetter=NativeLoad.TransformSetter();
                NativeLoad.WriteTransform(battle.transformSetter,manager.Value,Value,component,DisplayFence);
            }

            internal void CaptureFog(ref StateRecord state)
            {
                if(!battle.host)throw new InvalidOperationException("Invalid unit fog");
                // Never accept a guessed visibility bit from a presentation
                // provider. The original ray and selection jobs read this value.
                state.Flags=(byte)(state.Flags & ~4);
                state.HideInFog=0;
                if(!Has(UnitFog))
                {
                    if(Has(Enemy))throw new InvalidOperationException("Missing enemy visibility");
                    return;
                }
                using(var copy=Copy(UnitFog))
                {
                    float amount=Read(copy.Value,"Value");
                    if(amount<0 || amount>1)throw new InvalidOperationException("Invalid unit fog");
                    state.Flags|=4;
                    state.HideInFog=amount;
                }
            }

            void HealthFence()
            {
                DisplayFence();
                if(!Has(Health))throw new InvalidOperationException("Missing replica unit health");
            }

            // Apply a host absolute, never a damage delta. The same path is
            // used for the reliable spawn, motion and a paused snapshot.
            // Keep all local fields except currentHealth, including the timer.
            internal bool ApplyHealth(float amount)
            {
                HealthFence();
                if(!(amount>=0) || float.IsInfinity(amount))
                    throw new InvalidOperationException("Invalid replica unit health");
                float timer;
                using(var copy=battle.components.Read(debug.Value,Value,Health,"Missing replica unit health"))
                {
                    if(Read(copy.Value,"currentHealth")==amount)return false;
                    timer=Read(copy.Value,"underAttackTimerEnd");
                    N.PutFloat(copy.Value,"currentHealth",amount);
                    if(battle.healthSetter==null)battle.healthSetter=NativeLoad.HealthSetter();
                    NativeLoad.WriteHealth(battle.healthSetter,manager.Value,Value,copy.Value,HealthFence);
                }
                using(var actual=battle.components.Read(debug.Value,Value,Health,"Missing replica unit health"))
                    if(Read(actual.Value,"currentHealth")!=amount || Read(actual.Value,"underAttackTimerEnd")!=timer)
                        throw new InvalidOperationException("Replica unit health readback mismatch");
                HealthFence();
                return true;
            }

            internal bool ApplyFog(StateRecord state)
            {
                DisplayFence();
                bool present=Has(UnitFog);
                if(present!=((state.Flags & 4)!=0) || !present && Has(Enemy))
                    throw new InvalidOperationException("Invalid unit fog");
                if(!present)return false;
                float amount=state.HideInFog;
                if(!(amount>=0 && amount<=1))throw new InvalidOperationException("Invalid unit fog");
                using(var copy=battle.components.Read(debug.Value,Value,UnitFog,"Invalid unit fog"))
                {
                    if(Read(copy.Value,"Value")==amount)return false;
                    N.PutFloat(copy.Value,"Value",amount);
                    if(battle.unitFogSetter==null)battle.unitFogSetter=NativeLoad.UnitFogSetter();
                    NativeLoad.WriteUnitFog(battle.unitFogSetter,manager.Value,Value,copy.Value,delegate {
                        DisplayFence();
                        if(!Has(UnitFog))throw new InvalidOperationException("Invalid unit fog");
                    });
                }
                using(var actual=battle.components.Read(debug.Value,Value,UnitFog,"Invalid unit fog"))
                    if(Read(actual.Value,"Value")!=amount)
                        throw new InvalidOperationException("Unit fog readback mismatch");
                DisplayFence();
                return true;
            }

            internal float? CaptureBar()
            {
                if(!battle.host)throw new InvalidOperationException("Invalid native health bar");
                return NativeHealthBar.Capture(battle.components,manager.Value,debug.Value,Value,token);
            }

            internal bool DisplayBar(float amount)
            {
                DisplayFence();
                return NativeHealthBar.Display(battle.components,manager.Value,debug.Value,Value,token,amount,
                    DisplayFence,battle.BarSetter);
            }

            internal bool Has(string name)
            {
                return Exists && battle.components.Has(manager.Value,Value,name);
            }

            internal N.Ref Copy(string name)
            {
                if((!battle.host && name!=Transform && name!=SpawnPrefab) || !Has(name))
                    throw new InvalidOperationException("Missing combat component");
                return battle.components.Read(debug.Value,Value,name,"Missing combat component");
            }

            public void Dispose()
            {
                if(debug!=null)debug.Dispose();
                if(entity!=null)entity.Dispose();
                if(manager!=null)manager.Dispose();
            }
        }

        static N.Ref Field(P box,string name,string type)
        {
            return new N.Ref(N.ExactObject(N.Field(box,name),N.Class(type)));
        }

        static float Read(P box,string name)
        {
            float v=N.Float(N.ExactObject(N.Field(box,name),N.Class("System.Single")));
            if(float.IsNaN(v) || float.IsInfinity(v)) throw new InvalidDataException("Non-finite combat value");
            return v;
        }

        // Only a crew matching the registered citizens and the current
        // original buffer can contribute to the disband quote.
        internal bool CanDisband(ulong id,ulong token,List<SpawnRecord> passengers)
        {
            if(!host)throw new InvalidOperationException("Replica cannot disband");
            using(var actor=new Actor(this,id,token))
            {
                if(!actor.Exists || !actor.Has(UnitBase) || !actor.Has(Citizen) || actor.Has(Enemy) ||
                    actor.Has(Dead) || actor.Has(Dying) || actor.Has(Disabled) || actor.Has(Destroy) ||
                    actor.Has(Summoned) || actor.Has(Exploded) || actor.Has(Tower))return false;
                if(passengers!=null)
                {
                    CheckCrew(actor.Has(Crew));
                    VerifyCrew(passengers,actor,token);
                }
                else if(actor.Has(Crew))return false;
                N.ExactMethod(N.Class(UnitBase),"GetData",false,UnitData);
                using(var hp=actor.Copy(Health))
                using(var unit=actor.Copy(UnitBase))
                using(var data=new N.Ref(N.ExactObject(N.ValueCall(unit.Value,"GetData"),N.Class(UnitData))))
                    return actor.Current() && Read(hp.Value,"currentHealth")>0 &&
                        !N.Bool(N.ExactObject(N.Field(data.Value,"disbandDisabled"),N.Class("System.Boolean")));
            }
        }

        // Map the native filter enum by name. UnitStateCommandType and
        // UnitSearchFilter use different underlying types and numeric values.
        internal byte Preference(ulong id,ulong token)
        {
            if(!host)throw new InvalidOperationException("Replica cannot read AI preference");
            using(var actor=new Actor(this,id,token))
            {
                if(!actor.Exists || actor.Has(Enemy) || actor.Has(Dead) || actor.Has(Dying) ||
                    actor.Has(Disabled) || actor.Has(Destroy) || !actor.Has(Filter))
                    return DefensePreferenceRecord.Absent;
                using(var hp=actor.Copy(Health))
                using(var state=actor.Copy(Filter))
                using(var filter=Field(state.Value,"currentFilter",Search))
                {
                    if(!actor.Current() || Read(hp.Value,"currentHealth")<=0)return DefensePreferenceRecord.Absent;
                    byte raw=N.ComponentByte(N.Field(filter.Value,"value__"));
                    if(raw==N.EnumByte(Search,"Defend"))return 1;
                    if(raw==N.EnumByte(Search,"DefendPriority"))return 2;
                    if(raw==N.EnumByte(Search,"Ignore"))return 0;
                    throw new InvalidOperationException("Unknown native defense state");
                }
            }
        }

        static float VisualValue(Actor actor,string type)
        {
            using(var copy=actor.Copy(type))return Read(copy.Value,"Value");
        }

        static void CapturePresentation(Actor actor,ref StateRecord state)
        {
            float? bar=actor.CaptureBar();
            if(bar.HasValue){state.Flags|=1;state.BarFill=bar.Value;}
            if(actor.Has(AnimKind) && actor.Has(AnimTime) && actor.Has(AnimLoop))
            {
                state.Flags|=2;
                state.Animation=VisualValue(actor,AnimKind);
                state.AnimationTime=VisualValue(actor,AnimTime);
                state.AnimationLoop=VisualValue(actor,AnimLoop)!=0;
            }
            actor.CaptureFog(ref state);
            if(actor.Has(Disabled))state.Flags|=8;
            if(actor.Has(HiddenRenderer))state.Flags|=16;
            if(actor.Has(AnimSpeed))
            {
                state.Flags|=32;
                state.AttackAnimationSpeed=VisualValue(actor,AnimSpeed);
            }
            if(actor.Has(AnimEmission))
            {
                state.Flags|=64;
                state.Emission=VisualValue(actor,AnimEmission);
            }
            state.Hold=actor.Has(HoldTag);
            if(actor.Has(MoveLimit))
            using(var limiter=actor.Copy(MoveLimit))
            using(var data=Field(limiter.Value,"navigationLimiter",AgentData))
            {
                state.SpeedLimited=true;
                state.LimitSpeed=Read(data.Value,"speed");
                state.LimitRotation=Read(data.Value,"rotationSpeed");
                state.LimitAcceleration=Read(data.Value,"acceleration");
                state.LimitRotationSlowdown=Read(data.Value,"speedRotationSlowdown");
            }
        }

        internal StateRecord Capture(StateRecord state,ulong token)
        {
            bool unused;
            return Capture(state,token,false,out unused);
        }

        internal StateRecord Capture(StateRecord state,ulong token,bool birth,out bool summoned)
        {
            if(!host) throw new InvalidOperationException("Replica cannot capture");
            using(var actor=new Actor(this,state.Id,token))
            using(var transform=actor.Copy(Transform))
            using(var position=Field(transform.Value,"Position",Vector))
            using(var rotation=Field(transform.Value,"Rotation",Quaternion))
            using(var v=Field(rotation.Value,"value",Rotation))
            using(var hp=actor.Copy(Health))
            {
                state.X=Read(position.Value,"x");
                state.Y=Read(position.Value,"y");
                state.Z=Read(position.Value,"z");
                state.RotationX=Read(v.Value,"x");
                state.RotationY=Read(v.Value,"y");
                state.RotationZ=Read(v.Value,"z");
                state.RotationW=Read(v.Value,"w");
                state.Health=Math.Max(0,Read(hp.Value,"currentHealth"));
                CapturePresentation(actor,ref state);
                summoned=birth && actor.Has(Summoned);
                if(!actor.Current())throw new InvalidOperationException("Stale combat component");
                return state;
            }
        }

        // Only the existing root's LocalTransform may be changed. Re-read
        // position, orientation and untouched scale before visual effects.
        static float SetPose(P local,StateRecord state)
        {
            using(var position=Field(local,"Position",Vector))
            using(var rotation=Field(local,"Rotation",Quaternion))
            using(var v=Field(rotation.Value,"value",Rotation))
            {
                float scale=Read(local,"Scale");
                N.PutFloat(position.Value,"x",state.X);
                N.PutFloat(position.Value,"y",state.Y);
                N.PutFloat(position.Value,"z",state.Z);
                N.PutFloat(v.Value,"x",state.RotationX);
                N.PutFloat(v.Value,"y",state.RotationY);
                N.PutFloat(v.Value,"z",state.RotationZ);
                N.PutFloat(v.Value,"w",state.RotationW);
                N.PutValue(rotation.Value,"value",v.Value);
                N.PutValue(local,"Rotation",rotation.Value);
                N.PutValue(local,"Position",position.Value);
                return scale;
            }
        }

        static void VerifyTransform(P local,StateRecord state,float scale)
        {
            using(var position=Field(local,"Position",Vector))
            using(var rotation=Field(local,"Rotation",Quaternion))
            using(var v=Field(rotation.Value,"value",Rotation))
                if(Read(position.Value,"x")!=state.X || Read(position.Value,"y")!=state.Y ||
                    Read(position.Value,"z")!=state.Z || Read(v.Value,"x")!=state.RotationX ||
                    Read(v.Value,"y")!=state.RotationY || Read(v.Value,"z")!=state.RotationZ ||
                    Read(v.Value,"w")!=state.RotationW || Read(local,"Scale")!=scale)
                    throw new InvalidOperationException("Replica transform readback mismatch");
        }

        // The game callback supplies only a candidate. Check its real ECS
        // identity on both peers before publishing or acknowledging the spawn.
        internal void VerifySpawn(ulong id,ulong token,int prefab,bool enemy)
        {
            check();
            using(var actor=new Actor(this,id,token))
            using(var actual=actor.Copy(SpawnPrefab))
            {
                if(prefab<=0 || N.Int(N.ExactObject(N.Field(actual.Value,"value"),N.Class("System.Int32")))!=prefab ||
                    actor.Has(Enemy)!=enemy || actor.Has(Dead) || actor.Has(Dying) ||
                    !actor.Has(Transform) || !actor.Current())
                    throw new InvalidOperationException("Invalid native unit spawn");
            }
            check();
        }

        internal bool Display(StateRecord state,ulong token,out bool fogChanged,out bool healthChanged,out string failure)
        {
            failure="transform-failed";
            if(host) throw new InvalidOperationException("Host cannot apply replica transform");
            using(var actor=new Actor(this,state.Id,token))
            using(var transform=actor.Copy(Transform))
            {
                failure="unit-fog-failed";
                fogChanged=actor.ApplyFog(state);
                failure="transform-failed";
                float scale=SetPose(transform.Value,state);
                actor.SetTransform(transform.Value);
                using(var actual=actor.Copy(Transform))VerifyTransform(actual.Value,state,scale);
                failure="unit-health-failed";
                healthChanged=actor.ApplyHealth(state.Health);
                failure="bar-failed";
                bool changed=(state.Flags & 1)!=0 && actor.DisplayBar(state.BarFill);
                failure="unit-display-failed";
                check();
                if(!actor.Current())throw new InvalidOperationException("Stale combat component");
                world.DisplayUnit(state,token);
                if(!actor.Current())throw new InvalidOperationException("Stale combat component");
                return changed;
            }
        }

        static bool AliveFriendly(Actor actor,bool caster)
        {
            if(!actor.Exists || actor.Has(Enemy) || actor.Has(Dead) || actor.Has(Dying) ||
                actor.Has(Disabled) || actor.Has(Destroy) || actor.Has(Exploded) || !actor.Has(Health) ||
                (caster && !actor.Has(Healer)))return false;
            using(var hp=actor.Copy(Health))
                return Read(hp.Value,"currentHealth")>0 && actor.Current();
        }

        internal bool CanHeal(ulong id,ulong token,bool caster)
        {
            if(!host)throw new InvalidOperationException("Replica cannot heal");
            using(var actor=new Actor(this,id,token))return AliveFriendly(actor,caster);
        }

        // A receipt confirms insertion only. HP may increase later, exclusively
        // via the host's normal simulation and the existing state stream.
        internal CommandResult Heal(CommandEnvelope order,byte slot,BattleUnits roster)
        {
            if(!host)throw new InvalidOperationException("Replica cannot heal");
            ulong target=order.Target,token=roster.UnitGeneration(target);
            P owner=currentWorld();
            int group;
            var status=world.PrepareHeal(order.Freeze(),slot,out group);
            check();
            if(status!=ResultCode.Committed)return Reject(status);
            if(currentWorld()!=owner || !roster.Live(target,false) || roster.UnitGeneration(target)!=token)
                return Reject(ResultCode.InvalidTarget);
            foreach(ulong id in order.Targets)
                if(!roster.Live(id,false) || !CanHeal(id,roster.UnitGeneration(id),true))
                    return Reject(ResultCode.InvalidTarget);
            using(var actor=new Actor(this,target,token))
            {
                if(!AliveFriendly(actor,false))return Reject(ResultCode.InvalidTarget);
                using(var cast=N.CreateHeal(group,actor.Value,token))
                {
                    check();
                    if(!actor.Current() || !AliveFriendly(actor,false) || !roster.Live(target,false))
                        return Reject(ResultCode.InvalidTarget);
                    foreach(ulong id in order.Targets)
                        if(!roster.Live(id,false))return Reject(ResultCode.InvalidTarget);
                    return world.Commit(order,slot,cast.Value);
                }
            }
        }

        static CommandResult Reject(ResultCode reason)
        {
            return new CommandResult { Code=reason };
        }

        // PrepareAttack must check local command state, append capacity and
        // formation membership. The original job allocates the group. No queue
        // writes until Commit. Never derive the point or entity from the wire.
        internal CommandResult Commit(CommandEnvelope order,byte slot,BattleUnits roster)
        {
            if(!host) throw new InvalidOperationException("Replica cannot commit");
            check();
            if(order.Operation==Operation.Move || order.Operation==Operation.AttackMove || order.Operation==Operation.Patrol)
                return Move(order,slot,roster);
            if(order.Operation==Operation.AttackPoint)
            {
                if(order.Mode!=CommandMode.Replace)return Reject(ResultCode.UnsupportedState);
                float x=order.X,z=order.Z;
                if(float.IsNaN(x) || float.IsNaN(z) || Math.Abs(x)>10000 || Math.Abs(z)>10000)
                    return Reject(ResultCode.InvalidPosition);
                P ownerAtClick=currentWorld();
                using(var attackPoint=N.CreateGroundAttack(x,z))
                using(var positionCopy=Field(N.ExactObject(attackPoint.Value,N.Class("Components.RawComponents.InAttackPoint")),
                    "targetPoint","Unity.Mathematics.float2"))
                {
                    if(Read(positionCopy.Value,"x")!=x || Read(positionCopy.Value,"y")!=z)
                        throw new InvalidOperationException("Native point readback mismatch");
                    check();
                    if(currentWorld()!=ownerAtClick || !roster.ValidTargets(order))return Reject(ResultCode.InvalidTarget);
                    return world.Commit(order,slot,attackPoint.Value);
                }
            }
            if(order.Operation!=Operation.AttackTarget) return world.Commit(order,slot,P.Zero);
            ulong id=order.Target, token=roster.UnitGeneration(id);
            if(token==0 || !world.Targetable(id,token)) return Reject(ResultCode.InvalidTarget);
            var status=world.PrepareAttack(order.Freeze(),slot);
            if(status!=ResultCode.Committed) return Reject(status);
            check();
            using(var actor=new Actor(this,id,token))
            {
                if(!actor.Exists || !actor.Has(Enemy))return Reject(ResultCode.InvalidTarget);
                return Attack(order,slot,roster,actor,token);
            }
        }

        static string MovementKind(Operation operation)
        {
            switch(operation)
            {
                case Operation.Move:return "ForceMove";
                case Operation.AttackMove:return "AttackInMove";
                case Operation.Patrol:return "Patrol";
                default:throw new InvalidOperationException("Unknown movement kind");
            }
        }

        CommandResult Move(CommandEnvelope order,byte slot,BattleUnits roster)
        {
            string kind=MovementKind(order.Operation);
            P owner=currentWorld();
            var status=world.PrepareMovement(order.Freeze(),slot);
            if(status!=ResultCode.Committed)return Reject(status);
            check();
            if(currentWorld()!=owner || !roster.ValidTargets(order))return Reject(ResultCode.InvalidTarget);
            int group=NativeFormation.Reserve(currentWorld,check);
            if(currentWorld()!=owner || !roster.ValidTargets(order))return Reject(ResultCode.InvalidTarget);
            using(var move=N.CreateMovement(group,kind,order.X,order.Z,order.DirectionX,order.DirectionZ))
            {
                VerifyQueue(move.Value,group,0,kind,order.X,order.Z);
                using(var direction=Field(move.Value,"direction","Unity.Mathematics.float2"))
                    if(Read(direction.Value,"x")!=order.DirectionX || Read(direction.Value,"y")!=order.DirectionZ)
                        throw new InvalidOperationException("Native movement readback mismatch");
                using(var enqueue=N.CreateEnqueue(order.Append,kind,P.Zero))
                {
                    VerifyEnqueue(enqueue.Value,order.Append,kind,0);
                    check();
                    if(currentWorld()!=owner || !roster.ValidTargets(order))return Reject(ResultCode.InvalidTarget);
                    return SubmitQueue(order,slot,roster,move.Value,enqueue.Value,group);
                }
            }
        }

        static void VerifyEnqueue(P enqueue,bool append,string operation,ulong token)
        {
            const string kind="Utility.EnumsStorage.UnitQueueCommandType";
            using(var has=Field(enqueue,"HasCommand","System.Boolean"))
            using(var add=Field(enqueue,"IsEnqueue","System.Boolean"))
            using(var target=Field(enqueue,"CommandTarget",Entity))
            using(var action=Field(enqueue,"CommandType",kind))
            using(var source=Field(enqueue,"SourceSkill",SkillType))
            {
                P integer=N.Class("System.Int32");
                if(!N.Bool(has.Value) || N.Bool(add.Value)!=append ||
                    N.ReadUInt64(N.Field(target.Value,"m_RawData"))!=token ||
                    N.Int(N.ExactObject(N.Field(action.Value,"value__"),integer))!=N.EnumInt(kind,operation) ||
                    N.Int(N.ExactObject(N.Field(source.Value,"value__"),integer))!=N.EnumInt(SkillType,"None"))
                    throw new InvalidOperationException("Native enqueue readback mismatch");
            }
        }

        CommandResult SubmitQueue(CommandEnvelope order,byte slot,BattleUnits roster,P unit,P enqueue,int group,
            AttackGoal attack=null)
        {
            var owner=currentWorld();
            QueueGuard(host && !disposed && !insideQueue);
            if(jobSelection==null)jobSelection=new NativeSelection();
            var elapsed=System.Diagnostics.Stopwatch.StartNew();
            bool direct=DirectMove(order),native=direct || attack!=null;
            insideQueue=true;
            try
            {
                var result=jobSelection.WithUnits(owner,order.Targets,roster.UnitGeneration,UnitBox,()=>{
                    check();
                    QueueGuard(currentWorld()==owner && roster.ValidTargets(order));
                },()=>{
                    if(!native)return RunQueue(order,slot,roster,unit,enqueue,owner,group);
                    // A fenced native submission proves every selected buffer.
                    // Never replay via the adapter, even on a partial write.
                    var code=ScheduleQueue(order,roster,owner,enqueue,group,attack);
                    return code==ResultCode.Committed?
                        new CommandResult{Code=code,Applied=order.Targets.Length}:Reject(code);
                });
                // A failed selection restore invalidates the transaction too.
                if(roster.Trace!=null && roster.Trace.Sample(31))
                    roster.Trace.Event("host-unit-queue",new {slot,order.Sequence,op=(int)order.Operation,
                        group,direct,destinationVerified=direct && result.Code==ResultCode.Committed,adapter=!native,
                        attackVerified=attack!=null && result.Code==ResultCode.Committed,
                        mode=(int)order.Mode,append=order.Append,count=order.Targets.Length,code=(int)result.Code,result.Applied,
                        ms=elapsed.ElapsedMilliseconds});
                return result;
            }
            catch(Exception ex)
            {
                if(roster.Trace!=null)roster.Trace.Event("host-selection-failed",new {slot,order.Sequence,
                    op=(int)order.Operation,count=order.Targets.Length,error=ex.GetType().Name});
                throw;
            }
            finally {insideQueue=false;}
        }

        CommandResult RunQueue(CommandEnvelope order,byte slot,BattleUnits roster,P unit,P enqueue,P owner,int group)
        {
            bool open=true,invoked=false,completed=false,duplicate=false;
            int thread=System.Threading.Thread.CurrentThread.ManagedThreadId;
            CommandResult result;
            try
            {
                result=world.CommitQueued(order.Freeze(),slot,unit,()=>{
                    if(thread!=System.Threading.Thread.CurrentThread.ManagedThreadId || !open)
                        throw new InvalidOperationException("Expired native queue submission");
                    if(invoked){duplicate=true;throw new InvalidOperationException("Duplicate native queue submission");}
                    invoked=true;
                    ScheduleQueue(order,roster,owner,enqueue,group);
                    completed=true;
                });
            }
            finally {open=false;}
            if(duplicate || invoked!=completed || completed!=(result.Code==ResultCode.Committed) ||
                completed && result.Applied!=order.Targets.Length || !completed && result.Applied!=0)
                throw new InvalidOperationException("Native queue result mismatch");
            return result;
        }

        const string Commands="Systems.FightSystems.UnitCommandSystem",Context=Commands+"/Context",
            Enqueue=Commands+"/EnqueueCommand",Job="Unity.Jobs.JobHandle",Query="Unity.Entities.EntityQuery";
        const string Ecb="Unity.Entities.EntityCommandBuffer",WorldTime="Unity.Entities.WorldTime",
            TimeData="Unity.Core.TimeData";
        NativeComponents queueTime;
        NativeSelection jobSelection;
        bool insideQueue,queueVerified;

        static void QueueGuard(bool ok)
        {
            if(!ok)throw new InvalidOperationException("Native queue scope changed");
        }

        static void CompleteQueue(P job)
        {
            N.ValueCall(job,"Complete");
            QueueGuard(N.Bool(N.ValueCall(job,"get_IsCompleted")));
        }

        P CommandSystem(P owner)
        {
            P system=N.Call(owner,"GetExistingSystemManaged",N.TypeOf(Commands));
            QueueGuard(system!=P.Zero && N.ExactObject(system,N.Class(Commands))==system &&
                N.Call(system,"get_World")==owner && N.Bool(N.Call(system,"get_Enabled")));
            return system;
        }

        int VerifyQueueSelection(P instance,P owner,CommandEnvelope order,BattleUnits roster)
        {
            using(var manager=new N.Ref(N.ExactObject(N.Call(owner,"get_EntityManager"),N.Class(Manager))))
            using(var query=new N.Ref(N.ExactObject(N.Field(instance,"_selectedUnitQueue"),N.Class(Query))))
            {
                P m=manager.Value;
                int revision=N.Int(N.ValueCall(m,"get_Version"));
                QueueGuard(currentWorld()==owner && N.ValueCall(m,"get_World")==owner);
                var tokens=new HashSet<ulong>(jobSelection.ReadJobSelection(m,query.Value,order.Targets.Length));
                foreach(ulong id in order.Targets)QueueGuard(tokens.Remove(roster.UnitGeneration(id)));
                QueueGuard(tokens.Count==0 && roster.ValidTargets(order) &&
                    (order.Operation!=Operation.AttackTarget || world.Targetable(order.Target,roster.UnitGeneration(order.Target))));
                check();
                QueueGuard(currentWorld()==owner && CommandSystem(owner)==instance &&
                    N.Int(N.ValueCall(m,"get_Version"))==revision);
                return revision;
            }
        }

        // Read the active world's own time component, never a packet,
        // render delta or wall clock. A paused input pass has no time step.
        float QueueDelta(P owner,P manager)
        {
            using(var singleton=new N.Ref(N.ExactObject(N.Call(owner,"get_TimeSingleton"),N.Class(Entity))))
            using(var debug=new N.Ref(N.ExactObject(N.ValueCall(manager,"get_Debug"),N.Class(Debug))))
            {
                P e=singleton.Value;
                QueueGuard(N.ReadUInt64(N.Field(e,"m_RawData"))!=0 && N.Bool(N.ValueCall(manager,"Exists",N.Unbox(e))) &&
                    !queueTime.Has(manager,e,Prefab) && queueTime.Has(manager,e,WorldTime));
                using(var component=queueTime.Read(debug.Value,e,WorldTime,"Missing host world time"))
                using(var data=Field(component.Value,"Time",TimeData))
                {
                    float seconds=N.Float(N.ExactObject(N.Field(data.Value,"DeltaTime"),N.Class("System.Single")));
                    QueueGuard(seconds>=0 && !float.IsInfinity(seconds));
                    return queuePaused?0f:seconds;
                }
            }
        }

        static void QueueBuffer(P context,string getter)
        {
            using(var buffer=new N.Ref(N.ExactObject(N.Call(context,getter),N.Class(Ecb))))
                QueueGuard(N.Bool(N.ValueCall(buffer.Value,"get_IsCreated")) &&
                    N.Bool(N.ValueCall(buffer.Value,"get_ShouldPlayback")));
        }

        const string RayOwner="Systems.GameStateSystems.GameState",Ray="Systems.GameStateSystems.RayState";
        const string RayReference="Unity.Collections.NativeReference`1<"+Ray+">";

        static bool SameRay(P a,P b)
        {
            return N.Bool(N.Static("System.Object","Equals",a,b));
        }

        static N.Ref RayBox()
        {
            var value=new N.Ref(N.StaticField(RayOwner,"RayState"));
            try
            {
                QueueGuard(N.BoxShape(value.Value)==RayReference && N.Bool(N.ValueCall(value.Value,"get_IsCreated")));
                return value;
            }
            catch {value.Dispose();throw;}
        }

        static N.Ref RayValue(P reference)
        {
            return new N.Ref(N.ExactObject(N.ValueCall(reference,"get_Value"),N.Class(Ray)));
        }

        // QueueCommandJob also consults the local cursor. An order from
        // either player already has an explicit target. Do not let a pickup
        // under the host's mouse override it. Only the host, after the job
        // fence and inside the synchronous selection scope, can enter here.
        void WithNeutralRay(P owner,P manager,int revision,Action submit)
        {
            Action verify=()=>QueueGuard(host && insideQueue && currentWorld()==owner &&
                N.Static("Unity.Entities.World","get_DefaultGameObjectInjectionWorld")==owner &&
                N.ValueCall(manager,"get_World")==owner && N.Int(N.ValueCall(manager,"get_Version"))==revision);
            verify();
            using(var reference=RayBox())
            using(var saved=RayValue(reference.Value))
            using(var empty=new N.Ref(N.EmptyBox(N.Class(Ray))))
            {
                P type=N.ObjectClass(reference.Value);
                N.ExactMethod(type,"get_Value",false,Ray);
                N.ExactMethod(type,"set_Value",false,"System.Void",Ray);
                bool changed=!SameRay(saved.Value,empty.Value);
                bool running=false;
                verify();
                try
                {
                    if(changed)N.ValueCall(reference.Value,"set_Value",N.Unbox(empty.Value));
                    using(var live=RayBox())
                    using(var neutral=RayValue(live.Value))
                        QueueGuard(SameRay(neutral.Value,empty.Value));
                    verify();
                    running=true;
                    submit();
                    running=false;
                }
                finally
                {
                    verify();
                    if(running)N.ValueCall(manager,"CompleteAllTrackedJobs");
                    verify();
                    using(var live=RayBox())
                    using(var actual=RayValue(live.Value))
                    {
                        // Never overwrite a later input or a replacement world.
                        if(!SameRay(actual.Value,saved.Value))
                        {
                            if(!changed || !SameRay(actual.Value,empty.Value))
                                throw new InvalidOperationException("Native command ray changed");
                            N.ValueCall(live.Value,"set_Value",N.Unbox(saved.Value));
                            using(var restored=RayValue(live.Value))
                                if(!SameRay(restored.Value,saved.Value))
                                    throw new InvalidOperationException("Native command ray restoration failed");
                        }
                    }
                    verify();
                }
            }
        }

        // The context and command buffers come from the original live
        // system after the authoritative selection has been established.
        // Never retain them across requests, even within a paused frame.
        unsafe ResultCode ScheduleQueue(CommandEnvelope order,BattleUnits roster,P owner,P enqueue,int group,
            AttackGoal attack=null)
        {
            var status=ResultCode.Committed;
            string phase="system";
            try
            {
                check();
                QueueGuard(host && !disposed && currentWorld()==owner);
                if(!queueVerified)
                {
                    QueueGuard(N.FieldShape(RayOwner,"RayState")==RayReference &&
                        N.FieldShape(Commands+"/QueueCommandJob","RayState")==RayReference);
                    N.ValueClass(N.Class(Ray));
                    N.ExactMethod(N.Class("System.Object"),"Equals",true,"System.Boolean","System.Object","System.Object");
                    N.ExactMethod(N.Class(Commands),"CreateContext",false,Context,Commands);
                    N.ExactMethod(N.Class("Unity.Entities.SystemBase"),"get_Dependency",false,Job);
                    N.ExactMethod(N.Class(Commands),"ScheduleParallelQueueCommandJob",false,Job,
                        Context,Enqueue,Job,"System.Single");
                    N.ExactMethod(N.Class(Job),"Complete",false,"System.Void");
                    N.ExactMethod(N.Class(Job),"get_IsCompleted",false,"System.Boolean");
                    N.ExactMethod(N.Class(Manager),"IsQueryValid",false,"System.Boolean",Query);
                    QueueGuard(N.FieldShape(Commands,"_selectedUnitQueue")==Query);
                    N.ExactMethod(N.Class("Unity.Entities.World"),"get_TimeSingleton",false,Entity);
                    N.ExactMethod(N.Class(Context),"get_ChangeEcb",false,Ecb);
                    N.ExactMethod(N.Class(Context),"get_DestroyEcb",false,Ecb);
                    N.ExactMethod(N.Class(Ecb),"get_IsCreated",false,"System.Boolean");
                    N.ExactMethod(N.Class(Ecb),"get_ShouldPlayback",false,"System.Boolean");
                    QueueGuard(N.FieldShape(WorldTime,"Time")==TimeData && N.FieldShape(TimeData,"DeltaTime")=="System.Single");
                    queueTime=new NativeComponents(new[]{WorldTime,Prefab,QueueElement});
                    queueVerified=true;
                }
                using(var system=new N.Ref(CommandSystem(owner)))
                using(var dep=new N.Ref(N.ExactObject(N.Call(system.Value,"get_Dependency"),N.Class(Job))))
                {
                    P instance=system.Value;
                    phase="dependency";
                    CompleteQueue(dep.Value);
                    check();
                    QueueGuard(currentWorld()==owner && CommandSystem(owner)==instance);
                    phase="selection";
                    int revision=VerifyQueueSelection(instance,owner,order,roster);
                    phase="context";
                    using(var ctx=new N.Ref(N.ExactObject(N.Call(instance,"CreateContext",instance),N.Class(Context))))
                    using(var manager=new N.Ref(N.ExactObject(N.Call(owner,"get_EntityManager"),N.Class(Manager))))
                    {
                        check();
                        QueueGuard(currentWorld()==owner && N.Call(ctx.Value,"get_System")==instance &&
                            CommandSystem(owner)==instance && N.ValueCall(manager.Value,"get_World")==owner &&
                            N.Int(N.ValueCall(manager.Value,"get_Version"))==revision);
                        phase="change-buffer";
                        QueueBuffer(ctx.Value,"get_ChangeEcb");
                        phase="destroy-buffer";
                        QueueBuffer(ctx.Value,"get_DestroyEcb");
                        phase="world-time";
                        float delta=QueueDelta(owner,manager.Value);
                        phase="context-selection";
                        QueueGuard(N.Int(N.ValueCall(manager.Value,"get_Version"))==revision &&
                            VerifyQueueSelection(instance,owner,order,roster)==revision);
                        phase="order-group";
                        NativeFormation.Confirm(currentWorld,group);
                        phase="command-ray";
                        WithNeutralRay(owner,manager.Value,revision,()=>{
                            Action submit=()=>{
                                float elapsed=delta;
                                phase="schedule";
                                using(var fence=new N.Ref(N.ExactObject(N.Call(instance,"ScheduleParallelQueueCommandJob",
                                    ctx.Value,N.Unbox(N.ExactObject(enqueue,N.Class(Enqueue))),N.Unbox(dep.Value),(P)(&elapsed)),N.Class(Job))))
                                {
                                    phase="complete";
                                    CompleteQueue(fence.Value);
                                }
                                phase=attack==null?"restore-destination":"verify-attack";
                            };
                            if(attack!=null)
                            {
                                phase="attack";
                                status=WithAttack(order,roster,owner,instance,manager.Value,revision,group,attack,submit);
                            }
                            else
                            {
                                phase="destination";
                                status=WithDestination(order,roster,owner,instance,ctx.Value,manager.Value,revision,dep.Value,group,submit);
                            }
                            phase="restore-ray";
                        });
                    }
                    check();
                    QueueGuard(currentWorld()==owner && N.Call(instance,"get_World")==owner);
                }
                return status;
            }
            catch(Exception ex)
            {
                if(roster.Trace!=null)roster.Trace.Event("host-queue-failed",new {phase,order.Sequence,
                    op=(int)order.Operation,count=order.Targets.Length,error=ex.GetType().Name});
                throw;
            }
        }

        // Verify the returned value before lending it to the host queue.
        static void VerifyQueue(P command,int group,ulong token,string action,float x,float z)
        {
            const string kind="Utility.EnumsStorage.UnitQueueCommandType";
            P integer=N.Class("System.Int32");
            using(var target=Field(command,"entity",Entity))
            using(var actualKind=Field(command,"commandType",kind))
            using(var actualSkill=Field(command,"sourceSkill",SkillType))
            using(var point=Field(command,"point","Unity.Mathematics.float2"))
                if(N.ReadUInt64(N.Field(target.Value,"m_RawData"))!=token ||
                    N.Int(N.ExactObject(N.Field(command,"groupId"),integer))!=group ||
                    N.Int(N.ExactObject(N.Field(actualKind.Value,"value__"),integer))!=N.EnumInt(kind,action) ||
                    N.Int(N.ExactObject(N.Field(actualSkill.Value,"value__"),integer))!=N.EnumInt(SkillType,"None") ||
                    Read(point.Value,"x")!=x || Read(point.Value,"y")!=z)
                    throw new InvalidOperationException(token==0?"Native movement readback mismatch":"Native attack readback mismatch");
        }

        CommandResult Attack(CommandEnvelope order,byte slot,BattleUnits roster,Actor actor,ulong token)
        {
            using(var hp=actor.Copy(Health))
            using(var transform=actor.Copy(Transform))
            using(var position=Field(transform.Value,"Position",Vector))
            {
                if(Read(hp.Value,"currentHealth")<=0)return Reject(ResultCode.InvalidTarget);
                float x=Read(position.Value,"x"),z=Read(position.Value,"z");
                if(Math.Abs(x)>10000 || Math.Abs(z)>10000)
                    return Reject(ResultCode.InvalidPosition);
                if(!actor.Current())return Reject(ResultCode.InvalidTarget);
                int group=NativeFormation.Reserve(currentWorld,check);
                if(!actor.Current())return Reject(ResultCode.InvalidTarget);
                using(var point=new N.Ref(N.ValueCall(position.Value,"get_xz")))
                using(var attack=new N.Ref(N.CreateAttack(group,actor.Value,point.Value)))
                {
                    VerifyQueue(attack.Value,group,token,"Attack",x,z);
                    using(var enqueue=N.CreateEnqueue(order.Append,"Attack",actor.Value))
                    {
                        VerifyEnqueue(enqueue.Value,order.Append,"Attack",token);
                        check();
                        if(!actor.Current() || !actor.Has(Enemy) || !roster.ValidTargets(order) ||
                            !world.Targetable(order.Target,roster.UnitGeneration(order.Target)))
                            return Reject(ResultCode.InvalidTarget);
                        var goal=order.Mode==CommandMode.Replace || order.Mode==CommandMode.Append?
                            new AttackGoal{Enemy=actor,Token=token,X=x,Z=z}:null;
                        return SubmitQueue(order,slot,roster,attack.Value,enqueue.Value,group,goal);
                    }
                }
            }
        }
    }
}
