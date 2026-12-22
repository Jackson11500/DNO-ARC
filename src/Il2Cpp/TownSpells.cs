using System;
using DnoCoop.Core;
using N=DnoCoop.Il2Cpp.Native;
using P=System.IntPtr;

namespace DnoCoop.Il2Cpp
{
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
            if(state.Ray!=0 && (old==null || old.Ray==0))
                Require(reserved.Count<700000 && reserved.Add(state.Ray));
            spells=state;
            if(trace.Sample(12))trace.Event(host?"spell-publish":"spell-apply",new {
                state.Version,state.HostTime,state.Owner,state.Ray,state.Fixed,state.Remaining,
                state.SummonCount,state.HealValue,state.RegenerationTime,state.RayDamage,state.RayExplosion});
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
