using System;
using System.Collections.Generic;
using DnoCoop.Core;
using N=DnoCoop.Il2Cpp.Native;
using P=System.IntPtr;

namespace DnoCoop.Il2Cpp
{
    internal sealed partial class BattleUnits
    {
        internal void VerifyRay(ITownWorld map,SpellVisualRecord view,GlobalSpellState state,ulong token)
        {
            battle.VerifyRay(map,view,state,token);
        }
    }

    internal sealed partial class NativeBattle
    {
        const string RayComponent="Components.RawComponents.DeathRay",
            RayPrefab="Door407.DOTS.Core.Runtime.Components.ObjectId";
        NativeComponents rayComponents;

        static void CheckRay(bool valid)
        {
            if(!valid)throw new InvalidOperationException("Ray entity mismatch");
        }

        void RayIdentity(ITownWorld map,P owner,P manager,P entity,int version,SpellVisualRecord view,ulong token)
        {
            check();
            CheckRay(!disposed && currentWorld()==owner &&
                N.Static("Unity.Entities.World","get_DefaultGameObjectInjectionWorld")==owner &&
                N.ValueCall(manager,"get_World")==owner && N.Int(N.ValueCall(manager,"get_Version"))==version &&
                map.SpellVisualToken(view.Id,view.ObjectId)==token &&
                N.ReadUInt64(N.Field(entity,"m_RawData"))==token &&
                N.Bool(N.ValueCall(manager,"Exists",N.Unbox(entity))));
        }

        // Root coordinates are world coordinates only for unparented
        // objects. Only the host has a live damage/timer component.
        internal void VerifyRay(ITownWorld map,SpellVisualRecord view,GlobalSpellState state,ulong token)
        {
            check();
            CheckRay(!disposed && state.Ray==view.Id && token!=0);
            if(rayComponents==null)
            {
                if(host)CheckRay(N.FieldShape(RayComponent,"timeToEnd")=="System.Single" &&
                    N.FieldShape(RayComponent,"isFixed")=="System.Boolean");
                rayComponents=new NativeComponents(host?new[]{Transform,RayPrefab,Prefab,Parent,RayComponent}:
                    new[]{Transform,RayPrefab,Prefab,Parent});
            }
            P owner=currentWorld();
            using(var manager=new N.Ref(N.ExactObject(N.Call(owner,"get_EntityManager"),N.Class(Manager))))
            {
                P m=manager.Value;
                int version=N.Int(N.ValueCall(m,"get_Version"));
                using(var entity=map.ReadRayEntity(view.Id,token))
                {
                    CheckRay(entity!=null);
                    P e=N.ExactObject(entity.Value,N.Class(Entity));
                    RayIdentity(map,owner,m,e,version,view,token);
                    CheckRay(!rayComponents.Has(m,e,Prefab) && !rayComponents.Has(m,e,Parent) &&
                        rayComponents.Has(m,e,Transform) && rayComponents.Has(m,e,RayPrefab));
                    using(var debug=new N.Ref(N.ExactObject(N.ValueCall(m,"get_Debug"),N.Class(Debug))))
                    using(var transform=rayComponents.Read(debug.Value,e,Transform,"Ray entity mismatch"))
                    using(var identity=rayComponents.Read(debug.Value,e,RayPrefab,"Ray entity mismatch"))
                    using(var pos=Field(transform.Value,"Position",Vector))
                    {
                        CheckRay(N.Int(N.ExactObject(N.Field(identity.Value,"value"),N.Class("System.Int32")))==view.ObjectId &&
                            Read(pos.Value,"x")==view.X && Read(pos.Value,"y")==view.Y && Read(pos.Value,"z")==view.Z);
                        if(host)
                        {
                            CheckRay(rayComponents.Has(m,e,RayComponent));
                            using(var ray=rayComponents.Read(debug.Value,e,RayComponent,"Ray entity mismatch"))
                                CheckRay(N.Bool(N.ExactObject(N.Field(ray.Value,"isFixed"),N.Class("System.Boolean")))==state.Fixed &&
                                    Read(ray.Value,"timeToEnd")==state.Remaining);
                        }
                    }
                    RayIdentity(map,owner,m,e,version,view,token);
                }
            }
        }
    }

    internal sealed partial class NativeTown
    {
        const string SpellType="Utility.EnumsStorage.SpellType",GameState="Systems.GameStateSystems.GameState";
        const string SpellSettings="Components.SingletonComponents.SpellsSettingSingleton";
        static readonly HumanSpell[] HumanSpells={HumanSpell.Meteorite,HumanSpell.Heal,HumanSpell.Summon,HumanSpell.DeathRay};

        // Read the local targeting mode at synchronous confirmation. A menu
        // selection alone never spends resources or becomes a cast.
        internal static HumanSpell? ActiveSpell()
        {
            using(var common=new N.Ref(N.ExactObject(N.StaticField(GameState,"CommonState"),
                N.Class("Systems.GameStateSystems.CommonState"))))
            using(var kind=new N.Ref(N.ExactObject(N.Field(common.Value,"activeSpellType"),N.Class(SpellType))))
            {
                int raw=N.ComponentByte(N.Field(kind.Value,"value__"));
                foreach(var spell in HumanSpells)
                    if(raw==N.EnumByte(SpellType,spell.ToString()))return spell;
                return null;
            }
        }

        static float SpellNumber(P value,string field)
        {
            return N.Float(N.ExactObject(N.Field(value,field),N.Class("System.Single")));
        }

        // The authority supplies the current ray lifetime/identity, never
        // the modifiers. Research can change these in the same revision.
        internal static void ReadSpellSettings(GlobalSpellState state)
        {
            using(var box=new N.Ref(N.ExactObject(N.StaticField(GameState,"SpellsSettingSingleton"),N.Class(SpellSettings))))
            {
                state.SummonCount=Integer(box.Value,"summonCount");
                state.HealValue=SpellNumber(box.Value,"healValue");
                state.RegenerationTime=SpellNumber(box.Value,"regenerationTime");
                state.RayDamage=SpellNumber(box.Value,"deathRayDamagePerSecond");
                state.RayExplosion=SpellNumber(box.Value,"deathRayExplosionDamage");
            }
        }
    }

    internal sealed partial class TownSession
    {
        GlobalSpellState spells;
        readonly Dictionary<ulong,SpellVisualRecord> effects=new Dictionary<ulong,SpellVisualRecord>();

        static bool SpellVisualKind(MessageKind kind)
        {
            return kind==MessageKind.SpellVisual || kind==MessageKind.SpellVisualState ||
                kind==MessageKind.SpellVisualDelete;
        }

        static void Effect(bool valid)
        {
            if(!valid)throw new InvalidOperationException("Invalid spell visual");
        }

        // Match the complete batch before asking the display to create or
        // destroy anything. The global record can precede or follow its ray.
        void CheckEffects(Packet[] changes,ulong previousRay)
        {
            var changed=new HashSet<ulong>();
            ulong ray=spells==null?0:spells.Ray;
            if(revision==0 && ray!=0)throw new InvalidOperationException("Unexpected new map spells");
            foreach(var p in changes)
            {
                if(!SpellVisualKind(p.Kind))continue;
                if(revision==0)throw new InvalidOperationException("Unexpected new map spells");
                if(p.Kind==MessageKind.SpellVisualDelete)
                {
                    Effect(p.Id!=ray && changed.Add(p.Id) && effects.Remove(p.Id));
                    tokens.Remove(p.Id);
                    continue;
                }
                var v=p.SpellVisual;
                v.Validate();
                if(v.Id==ray && previousRay!=ray)Effect(p.Kind==MessageKind.SpellVisual);
                var projectile=v.Projectile;
                Effect(changed.Add(v.Id) && world.KnownSpellVisual(v.ObjectId,
                    projectile==null?0:projectile.SourceObjectId,projectile!=null && projectile.Alternate,v.Id==ray));
                if(p.Kind==MessageKind.SpellVisual)
                {
                    Effect(effects.Count<SpellVisualRecord.MaxActive && reserved.Count<700000 && reserved.Add(v.Id));
                }
                else
                {
                    SpellVisualRecord old;
                    Effect(effects.TryGetValue(v.Id,out old) && v.Version>old.Version &&
                        old.ObjectId==v.ObjectId && v.HostTime>=old.HostTime && v.Start==old.Start &&
                        (projectile==null)==(old.Projectile==null) &&
                        (projectile==null || projectile.SourceObjectId==old.Projectile.SourceObjectId &&
                            projectile.Alternate==old.Projectile.Alternate && projectile.SpawnTime==old.Projectile.SpawnTime));
                }
                effects[v.Id]=v;
            }
            if(previousRay!=0 && previousRay!=ray)Effect(!effects.ContainsKey(previousRay));
            if(ray!=0)
            {
                SpellVisualRecord view;
                Effect(effects.TryGetValue(ray,out view) && view.Projectile==null &&
                    view.X==spells.X && view.Z==spells.Z && (previousRay==ray || changed.Contains(ray)));
            }
        }

        void VerifyEffect(Packet p)
        {
            bool removed=p.Kind==MessageKind.SpellVisualDelete;
            ulong id=removed?p.Id:p.SpellVisual.Id;
            ulong token=world.SpellVisualToken(id,removed?0:p.SpellVisual.ObjectId);
            if(removed)Effect(token==0);
            else
            {
                Effect(token!=0);
                if(p.Kind==MessageKind.SpellVisual)
                {
                    units.BindTownToken(token,id);
                    tokens.Add(id,token);
                }
                else
                {
                    ulong before;
                    Effect(tokens.TryGetValue(id,out before) && token==before);
                }
            }
        }

        CommandEnvelope SpellInput(string key,NativeInput input)
        {
            if(input.TownRevision!=revision || spells==null || input.Target!=0 || input.Preview!=null ||
                input.Formation!=null)return null;
            HumanSpell? kind=NativeTown.ActiveSpell();
            if(!kind.HasValue)return null;
            bool cancel=key=="SpellCommands.SpellCancelCommand",move=key=="SpellCommands.SpellTargetMoveCommand";
            bool ray=kind.Value==HumanSpell.DeathRay && spells.Ray!=0;
            if((cancel || move) && !ray || (ray && spells.Fixed && !cancel))return null;
            var request=new SpellRequest {Spell=kind.Value,Ray=ray?spells.Ray:0,
                Action=cancel?SpellAction.CancelRay:move?SpellAction.AimRay:ray?SpellAction.FixRay:SpellAction.Cast};
            if(!cancel)
            {
                if(input.Ground==P.Zero)return null;
                var point=new CommandEnvelope();
                input.Point(point);
                request.X=point.X;
                request.Z=point.Z;
            }
            request.Validate();
            return new CommandEnvelope{Operation=Operation.GlobalSpell,Spell=request};
        }

        void SpellState(GlobalSpellState state)
        {
            state.Validate();
            var old=spells;
            if(old!=null)
            {
                Require(state.Version>old.Version && state.HostTime>=old.HostTime);
                if(old.Ray!=0 && state.Ray!=0)
                    Require(state.Ray==old.Ray && state.Owner==old.Owner &&
                        (!old.Fixed || (state.Fixed && old.X==state.X && old.Z==state.Z)));
            }
            spells=state;
        }

        // Emit successful state and visual records only after the final
        // entity readback and stock revision have both been accepted.
        void SpellTrace(Packet[] changes)
        {
            var state=spells;
            if(state!=null && state.Version==revision && trace.Sample(12))
                trace.Event(host?"spell-publish":"spell-apply",new {
                    state.Version,state.HostTime,state.Owner,state.Ray,state.Fixed,state.Remaining,
                    state.SummonCount,state.HealValue,state.RegenerationTime,state.RayDamage,state.RayExplosion});
            foreach(var p in changes)
            {
                if(!SpellVisualKind(p.Kind))continue;
                if(!trace.Sample(14))break;
                bool removed=p.Kind==MessageKind.SpellVisualDelete;
                trace.Event(host?"effect-publish":"effect-apply",new {
                    id=removed?p.Id:p.SpellVisual.Id,version=revision,kind=(int)p.Kind,removed,active=effects.Count});
            }
        }

        void SpellSettlement(CommandEnvelope order,Packet[] updates,byte slot)
        {
            GlobalSpellState state=null;
            foreach(var p in updates)
            {
                if(p.Kind!=MessageKind.GlobalSpellState)continue;
                if(state!=null)throw new InvalidOperationException("Spell settlement mismatch");
                state=p.GlobalSpell;
            }
            var r=order.Spell;
            if(state==null)throw new InvalidOperationException("Spell settlement mismatch");
            if(r.Spell!=HumanSpell.DeathRay)
            {
                if(state.Ray!=spells.Ray)throw new InvalidOperationException("Spell settlement mismatch");
                return;
            }
            if(r.Action==SpellAction.CancelRay)
            {
                if(state.Ray!=0)throw new InvalidOperationException("Spell settlement mismatch");
                return;
            }
            if(state.Ray==0 || state.X!=r.X || state.Z!=r.Z || state.Fixed!=(r.Action==SpellAction.FixRay) ||
                (r.Action==SpellAction.Cast?state.Owner!=slot:state.Ray!=r.Ray || state.Owner!=spells.Owner))
                throw new InvalidOperationException("Spell settlement mismatch");
        }

        CommandResult SpellOrder(CommandEnvelope order,byte slot)
        {
            var r=order.Spell;
            if(r==null || spells==null)return Reject(ResultCode.InvalidTarget);
            r.Validate();
            bool cast=r.Action==SpellAction.Cast;
            // Owner is visual attribution. Any teammate can steer, fix or
            // cancel this exact generation, including the original caster.
            if(cast && r.Spell==HumanSpell.DeathRay && spells.Ray!=0 ||
                !cast && (spells.Ray!=r.Ray || spells.Fixed && r.Action!=SpellAction.CancelRay))
                return Reject(ResultCode.StaleOrder);
            var result=native.Settle(order,slot,false,cast);
            if(result.Code!=ResultCode.Committed)return result;
            if(result.Applied!=1)throw new InvalidOperationException("Spell settlement mismatch");
            Publish(false,order,slot);
            if(trace.Sample(13))trace.Event("spell-commit",new {slot,order.Sequence,revision,
                spell=(int)r.Spell,action=(int)r.Action,ray=r.Ray,active=spells.Ray,spells.Fixed});
            return result;
        }
    }
}
