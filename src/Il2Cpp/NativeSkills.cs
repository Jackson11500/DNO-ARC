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

        const string SessionTime="Components.SingletonComponents.CurrentSessionTimeSingleton";
        NativeComponents timeTypes;
        N.SingletonReader timeLookup;
        N.Ref timeEntity;
        int timeVersion;
        ulong timeToken;

        static void ClockCheck(bool valid)
        {
            if(!valid)throw new InvalidOperationException("Native clock binding changed");
        }

        // Cache the identity, never the component value or an EntityQuery.
        // A structural change requires a new singleton lookup in this world.
        void BindTime(P manager,int version)
        {
            if(timeTypes==null)
            {
                ClockCheck(N.FieldShape(SessionTime,"elapsedTime")=="System.Single");
                N.ExactMethod(N.Class("Unity.Entities.EntityQuery"),"GetSingletonEntity",false,Entity);
                timeLookup=new N.SingletonReader();
                timeTypes=new NativeComponents(new[]{SessionTime,Prefab});
            }
            if(timeEntity!=null && timeVersion==version)return;
            P query=timeLookup.Open(manager,SessionTime);
            N.Ref owner=null;
            try
            {
                owner=new N.Ref(query);
                ClockCheck(N.Int(N.ValueCall(owner.Value,"CalculateEntityCount"))==1);
                using(var candidate=new N.Ref(N.ExactObject(N.ValueCall(owner.Value,"GetSingletonEntity"),N.Class(Entity))))
                {
                    ulong raw=N.ReadUInt64(N.Field(candidate.Value,"m_RawData"));
                    ClockCheck(raw!=0 && (timeEntity==null || raw==timeToken));
                    if(timeEntity==null)timeEntity=new N.Ref(candidate.Value);
                    timeToken=raw;timeVersion=version;
                }
            }
            finally
            {
                try {N.ValueCall(query,"Dispose");}
                finally {if(owner!=null)owner.Dispose();}
            }
        }

        // Guests only read this during the frozen opening checks. Live skill
        // deadlines and recast eligibility are driven by the host's clock.
        internal float ReadElapsed(bool openingCheck)
        {
            check();
            ClockCheck(!disposed && (host || openingCheck));
            P origin=currentWorld();
            ClockCheck(origin!=P.Zero && N.Static("Unity.Entities.World","get_DefaultGameObjectInjectionWorld")==origin);
            using(var manager=new N.Ref(N.ExactObject(N.Call(origin,"get_EntityManager"),N.Class(Manager))))
            {
                P m=manager.Value;
                int version=N.Int(N.ValueCall(m,"get_Version"));
                ClockCheck(N.ValueCall(m,"get_World")==origin);
                BindTime(m,version);
                P e=timeEntity.Value;
                ClockCheck(N.ReadUInt64(N.Field(e,"m_RawData"))==timeToken && N.Bool(N.ValueCall(m,"Exists",N.Unbox(e))) &&
                    !timeTypes.Has(m,e,Prefab) && timeTypes.Has(m,e,SessionTime));
                using(var debug=new N.Ref(N.ExactObject(N.ValueCall(m,"get_Debug"),N.Class(Debug))))
                using(var copy=timeTypes.Read(debug.Value,e,SessionTime,"Native clock binding changed"))
                {
                    float now=N.Float(N.ExactObject(N.Field(copy.Value,"elapsedTime"),N.Class("System.Single")));
                    check();
                    ClockCheck(!disposed && currentWorld()==origin && N.ValueCall(m,"get_World")==origin &&
                        N.Static("Unity.Entities.World","get_DefaultGameObjectInjectionWorld")==origin &&
                        N.Int(N.ValueCall(m,"get_Version"))==version && N.Bool(N.ValueCall(m,"Exists",N.Unbox(e))));
                    return now;
                }
            }
        }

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
