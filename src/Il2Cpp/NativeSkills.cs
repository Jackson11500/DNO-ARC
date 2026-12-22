using System;
using System.Collections.Generic;
using System.IO;
using DnoCoop.Core;
using N=DnoCoop.Il2Cpp.Native;
using P=System.IntPtr;

namespace DnoCoop.Il2Cpp
{
    internal sealed partial class NativeBattle
    {
        internal const string Skills="Components.Skills.SkillsData";
        internal const string SkillType="Utility.EnumsStorage.UnitSkillType";
        const string AddType="Utility.EnumsStorage.UnitSkillAddType";
        static readonly string[] SkillNames={"Heal","MassHeal","Berserk","Rage",
            "LastStand","Speeds","HorseDose","ExplosiveArrows"};
        internal static readonly string[] SkillComponents=ComponentsForSkills();
        readonly uint[] masks=new uint[SkillRecord.Count];

        static string[] ComponentsForSkills()
        {
            var result=new string[SkillRecord.Count+1];
            for(int i=0;i<SkillRecord.Count;i++)result[i]="Components.Skills."+SkillNames[i]+"SkillData";
            result[SkillRecord.Count]=Skills;
            return result;
        }

        internal uint Mask(HumanSkill skill)
        {
            int index=(int)skill-1;
            if(index<0 || index>=SkillNames.Length)throw new InvalidDataException("Unknown skill");
            if(masks[index]!=0)return masks[index];
            uint value=checked((uint)N.EnumInt(SkillType,SkillNames[index]));
            if(value==0 || (value&(value-1))!=0 || (value&SkillRecord.KnownNativeMask)==0 ||
                Array.IndexOf(masks,value)>=0)throw new InvalidOperationException("Invalid native skill bit");
            return masks[index]=value;
        }

        static uint Bits(P value,string field,string type)
        {
            using(var flags=Field(value,field,type))
                return unchecked((uint)N.Int(N.ExactObject(N.Field(flags.Value,"value__"),N.Class("System.Int32"))));
        }

        // TimeLeft is sampled against the host's simulation clock, never
        // against network time. Collapse roundoff for an unchanged deadline.
        static float Deadline(float now,float left,float previous)
        {
            if(left<=0)return 0;
            float until=now+left;
            return previous>now && Math.Abs(previous-until)<.002f?previous:until;
        }

        internal SkillRecord ReadSkills(ulong id,ulong token,float now,SkillRecord previous)
        {
            if(!host)throw new InvalidOperationException("Replica cannot read skill state");
            if(!(now>=0) || float.IsInfinity(now) || (previous!=null && now<previous.HostTime))
                throw new InvalidOperationException("Skill clock drift");
            using(var actor=new Actor(this,id,token))
            {
                if(!actor.Has(Skills) || !AliveFriendly(actor,false))return null;
                var state=new SkillRecord{Id=id,HostTime=now,Version=previous==null?1:checked(previous.Version+1),Flags=1};
                using(var data=actor.Copy(Skills))
                {
                    P v=data.Value;
                    state.BetweenBase=Read(v,"castBetweenSkillsCooldownBase");
                    state.BetweenUntil=Deadline(now,Read(v,"castBetweenSkillsCooldown"),previous==null?0:previous.BetweenUntil);
                    state.AutoCast=Bits(v,"autoCastSkillsState",SkillType);
                    state.AutoCastAdded=Bits(v,"autoCastSkillsAddState",AddType);
                    state.Blocked=Bits(v,"blockedPerUnitSkills",SkillType);
                    state.BlockedAdded=Bits(v,"blockedAddPerUnitSkills",AddType);
                }
                for(int i=0;i<SkillRecord.Count;i++)
                {
                    string component=SkillComponents[i];
                    if(!actor.Has(component))continue;
                    state.Present|=(byte)(1<<i);
                    using(var timer=actor.Copy(component))
                    {
                        state.CooldownUntil[i]=Deadline(now,Read(timer.Value,"cooldownTimeLeft"),
                            previous==null?0:previous.CooldownUntil[i]);
                        if(i!=0 && i!=1 && i!=4)
                            state.ActiveUntil[i]=Deadline(now,Read(timer.Value,"activeTimeLeft"),
                                previous==null?0:previous.ActiveUntil[i]);
                    }
                }
                if(!actor.Current())throw new InvalidOperationException("Stale combat component");
                state.Validate();
                return state;
            }
        }
    }
}
