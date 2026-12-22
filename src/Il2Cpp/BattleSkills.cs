using System;
using System.Collections.Generic;
using System.IO;
using DnoCoop.Core;

namespace DnoCoop.Il2Cpp
{
    internal sealed partial class BattleUnits
    {
        bool timeBound;
        ulong timeTick;
        float sampleSeconds;

        internal void SampleTime(ulong tick,float? frozen,string phase)
        {
            try
            {
                float value=battle.ReadElapsed(frozen.HasValue);
                if(!(value>=0) || float.IsInfinity(value) || frozen.HasValue && frozen.Value!=value ||
                    timeBound && (tick<timeTick || value<sampleSeconds || tick==timeTick && value!=sampleSeconds))
                    throw new InvalidOperationException("Skill clock drift");
                timeBound=true;
                timeTick=tick;
                sampleSeconds=value;
                if(frozen.HasValue && Trace!=null)Trace.Event("skill-clock-verified",new {phase,tick,seconds=value});
            }
            catch
            {
                if(Trace!=null)Trace.Event("skill-clock-failed",new {phase,tick,previous=timeTick,expected=frozen});
                throw;
            }
        }

        // Dirty units are coalesced. Sample at most one slice per boundary,
        // then use the same ordered World stream as creation and retirement.
        readonly Queue<Binding> skillQueue=new Queue<Binding>();

        void QueueSkills(Binding item)
        {
            if(!host || item.SkillPending || item.Retired || item.Enemy)return;
            item.SkillPending=true;
            skillQueue.Enqueue(item);
        }

        void PublishSkills()
        {
            int left=Math.Min(Burst,skillQueue.Count);
            while(left-- > 0 && outbound.Count<Backlog)
            {
                var item=skillQueue.Dequeue();
                item.SkillPending=false;
                if(item.Retired)continue;
                if(!item.Published){QueueSkills(item);continue;}
                float now=sampleSeconds;
                var state=battle.ReadSkills(item.Id,UnitGeneration(item.Id),now,item.Skills);
                item.SkillSample=now;
                if(state==null)
                {
                    if(item.Skills==null || item.Skills.Flags==0)continue;
                    state=new SkillRecord{Id=item.Id,Version=checked(item.Skills.Version+1),HostTime=now};
                }
                if(item.Skills!=null && state.Same(item.Skills))continue;
                state.Validate();
                item.Skills=state;
                Enqueue(new Packet{Epoch=epoch,Kind=MessageKind.Skills,Skills=state});
                SkillLog("skills-publish",state);
            }
        }

        void SkillLog(string action,SkillRecord state)
        {
            if(Trace!=null && Trace.Sample(9))Trace.Event(action,new {id=state.Id,version=state.Version,
                present=state.Present,auto=state.AutoCast,blocked=state.Blocked,hostTime=state.HostTime});
        }

        void ApplySkills(SkillRecord state)
        {
            if(state==null)throw new InvalidDataException("Invalid skill revision");
            state.Validate();
            Binding item;
            if(!Live(state.Id,false) || !units.TryGetValue(state.Id,out item) ||
                (item.Skills==null ? state.Version!=1 : state.Version!=item.Skills.Version+1 ||
                state.HostTime<item.Skills.HostTime) || (state.Flags!=0 && state.Flags!=1) ||
                (state.Flags==0 && state.Present!=0))throw new InvalidDataException("Invalid skill revision");
            check();
            world.DisplaySkills(state.Freeze(),item.Token);
            check();
            if(!Live(state.Id,false))throw new InvalidOperationException("Stale combat component");
            item.Skills=state;
            SkillLog("skills-apply",state);
        }

        // Convert a local toggle to an absolute request before network send.
        // Concurrent requests for the same value must never invert it twice.
        internal bool? NextAutoHeal(ulong[] selection)
        {
            bool any=false;
            uint mask=battle.Mask(HumanSkill.Heal);
            foreach(ulong id in selection)
            {
                if(!Live(id,false))continue;
                var state=units[id].Skills;
                if(state==null || (state.Present&1)==0)continue;
                any=true;
                if((state.AutoCast&mask)==0)return true;
            }
            return any?(bool?)false:null;
        }

        CommandResult Skill(CommandEnvelope order,byte player)
        {
            if(order.Skill==null || order.Mode!=CommandMode.Replace || order.Target!=0)
                return new CommandResult{Code=ResultCode.UnsupportedState};
            bool auto=order.Operation==Operation.SetAutoCast;
            var skill=order.Skill.Skill;
            int index=(int)skill-1;
            if(index<0 || index>=SkillRecord.Count || auto!=(skill==HumanSkill.Heal) || (!auto && order.Skill.Enabled))
                return new CommandResult{Code=ResultCode.UnsupportedState};
            uint bit=battle.Mask(skill);
            var actors=new List<ulong>();
            int unchanged=0;
            bool blocked=false;
            float now=sampleSeconds;
            foreach(ulong id in order.Targets)
            {
                if(!Live(id,false))continue;
                var item=units[id];
                var data=battle.ReadSkills(id,item.Token,now,item.Skills);
                if(data==null || (data.Present&(1<<index))==0)continue;
                QueueSkills(item);
                if(auto && ((data.AutoCast&bit)!=0)==order.Skill.Enabled){++unchanged;continue;}
                if((data.Blocked&bit)!=0 || (!auto && (data.BetweenUntil>now ||
                    data.CooldownUntil[index]>now || data.ActiveUntil[index]>now)))
                {blocked=true;continue;}
                actors.Add(id);
            }
            int applied=unchanged;
            var reason=blocked?ResultCode.UnsupportedState:ResultCode.InvalidTarget;
            if(actors.Count!=0)
            {
                var request=order.Freeze();
                request.Targets=actors.ToArray();
                check();
                foreach(ulong id in actors)if(!Live(id,false))return new CommandResult{Code=ResultCode.InvalidTarget};
                var result=world.Commit(request,player,IntPtr.Zero);
                check();
                if(result==null || result.Applied<0 || result.Applied>actors.Count ||
                    (result.Code==ResultCode.Committed ? result.Applied!=actors.Count :
                    result.Code==ResultCode.Partial ? result.Applied==0 || result.Applied==actors.Count :
                    result.Applied!=0))throw new InvalidOperationException("Invalid skill receipt");
                reason=result.Code;
                if(auto)
                {
                    int confirmed=0;
                    foreach(ulong id in actors)
                    {
                        var current=battle.ReadSkills(id,UnitGeneration(id),sampleSeconds,units[id].Skills);
                        if(current!=null && (current.Present&1)!=0 && ((current.AutoCast&bit)!=0)==order.Skill.Enabled)
                            ++confirmed;
                    }
                    if(confirmed!=result.Applied)throw new InvalidOperationException("Auto heal readback mismatch");
                }
                applied+=result.Applied;
            }
            if(Trace!=null && Trace.Sample(9))Trace.Event("skill-commit",new {player,order.Sequence,
                skill=(int)skill,auto,selected=order.Targets.Length,unchanged,applied});
            return new CommandResult{Applied=applied,Code=applied==0?reason:
                applied==order.Targets.Length?ResultCode.Committed:ResultCode.Partial};
        }
    }
}
