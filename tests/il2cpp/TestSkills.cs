using System;
using System.IO;
using System.Linq;
using DnoCoop.Core;
using DnoCoop.Il2Cpp;
using P=System.IntPtr;

namespace DnoCoop.Il2Cpp
{
    internal static partial class Native
    {
        static int skillBits;
        static P SkillField(int type,string member)
        {
            if(type==120 || type==121)
            {
                if(member!="value__")throw new Exception(member);
                return Number(skillBits);
            }
            if(type==118)
            {
                switch(member)
                {
                    case "castBetweenSkillsCooldownBase":scalar=2;return (P)17;
                    case "castBetweenSkillsCooldown":scalar=Active.Between;return (P)17;
                    case "autoCastSkillsState":skillBits=Active.AutoBits;return (P)120;
                    case "blockedPerUnitSkills":skillBits=Active.Locked;return (P)120;
                    case "autoCastSkillsAddState":case "blockedAddPerUnitSkills":
                        skillBits=0;return (P)121;
                    default:throw new Exception(member);
                }
            }
            int index=type-110;
            if(member=="cooldownTimeLeft")scalar=Active.Cooldown[index];
            else if(member=="activeTimeLeft" && index!=0 && index!=1 && index!=4)scalar=Active.ActiveTime[index];
            else throw new Exception(member);
            return (P)17;
        }
    }
}

static partial class TestCoopSession
{
    internal sealed partial class Driver
    {
        public float SkillTime {get;set;}
        public int AutoBits,Locked,SkillWrites,SkillShows,AvailableSkills=255;
        public bool HasSkills,IgnoreToggle;
        public float Between;
        public readonly float[] Cooldown=new float[8],ActiveTime=new float[8];
        public SkillRecord Panel;

        public void DisplaySkills(SkillRecord data,ulong generation)
        {
            if(Host || data.Id!=42 || generation!=Friendly || LocalSteps!=0 ||
                data.Version!=(Panel==null?1:Panel.Version+1))throw new Exception("bad skill display");
            Panel=data;++SkillShows;
        }

        CommandResult CommitSkill(CommandEnvelope c,byte player,P box)
        {
            if(!Host || !HasSkills || c.Targets.Single()!=42 || box!=P.Zero)throw new Exception("invalid caster");
            ++SkillWrites;
            int index=(int)c.Skill.Skill-1;
            if(c.Operation==Operation.SetAutoCast)
            {
                int mask=Native.EnumInt(NativeBattle.SkillType,"Heal");
                if(!IgnoreToggle)AutoBits=c.Skill.Enabled?AutoBits|mask:AutoBits&~mask;
            }
            else
            {
                if(index==0 || Cooldown[index]!=0 || Between!=0)throw new Exception("skill bypass");
                Cooldown[index]=10+index;
                if(index!=1 && index!=4)ActiveTime[index]=4;
            }
            return new CommandResult{Code=ResultCode.Committed,Applied=1};
        }
    }

    static void SkillFailures()
    {
        var facts=new NativeSaveFacts(14,-119,5,381,4,false,new int[0],new int[0],new[]{
            new NativeSaveFacts.Entity(42,"units",17,false,1),new NativeSaveFacts.Entity(71,"units",19,true,1)});
        var d=Native.Active=new Driver(false){Enemy=true};
        Func<ulong,ulong,Packet> packet=(id,v)=>new Packet{Kind=MessageKind.Skills,Epoch=21,
            Skills=new SkillRecord{Id=id,Version=v,Flags=1,Present=2}};
        using(var host=new BattleUnits(true,21,facts,d,()=>{},()=>d.Pointer))
            Invalid(()=>host.Receive(Channel.World,packet(42,1)),"guest cannot write an authoritative skill snapshot");
        using(var guest=new BattleUnits(false,21,facts,d,()=>{},()=>d.Pointer))
        {
            Invalid(()=>guest.Receive(Channel.State,packet(42,1)),"no unreliable skill revision");
            foreach(var bad in new[]{packet(42,2),packet(71,1),packet(99,1)})
            {
                guest.Receive(Channel.World,bad);
                Invalid(()=>guest.Boundary(null,0),"skill revision gap or unbound target "+bad.Skills.Id);
            }
            Check(d.SkillShows==0 && d.SkillWrites==0,"rejected skills cannot change HUD or simulation");
        }
    }

    static void SkillsPlay(Driver[] d,CoopSession[] s,Action poll,string test)
    {
        var host=d[0];
        foreach(var p in d)p.TownTest=true;
        var peers=d.Skip(1).ToArray();
        Wait(()=>peers.All(p=>p.Panel!=null && p.Panel.Present==255),poll);
        const string auto="UnitCommands.UnitAutoCastCommand";
        int heal=Native.EnumInt(NativeBattle.SkillType,"Heal");
        if(test=="skill-readback")
        {
            host.IgnoreToggle=true;
            d[1].NextInput=d[1].Input(auto,42,heal);
            Abort(()=>Wait(()=>host.SkillWrites>0,poll),host,"autocast requires native readback");
            Check(host.SkillWrites==1 && d[1].Results.Count==0 && d[1].Panel.AutoCast==0 &&
                File.ReadAllText(s[0].TracePath).Contains("skill-readback"),"no false automatic healing success");
            return;
        }
        NoClick(d[1],d[1].Input(auto,42,0),poll,"unknown auto-cast parameter cannot toggle healing");
        foreach(var p in peers)p.NextInput=p.Input(auto,42,heal);
        Wait(()=>peers.All(p=>p.Results.Count==1 && p.Panel.AutoCast==heal),poll);
        Check(host.SkillWrites==1 && peers.All(p=>p.Results[0].Code==ResultCode.Committed && p.SkillShows==2),
            "concurrent guest enables resolve to one absolute automatic healing change");
        Click(host,host.Input(auto,42,heal),poll);
        Wait(()=>peers.All(p=>p.Panel.AutoCast==0 && p.Panel.Version==3),poll);
        Check(host.SkillWrites==2,"host can disable a shared guest setting");
        host.Locked=Native.EnumInt(NativeBattle.SkillType,"Rage");
        const string rage="UnitCommands.UnitRageCommand";
        Click(d[2],d[2].Input(rage,42),poll,ResultCode.UnsupportedState);
        host.Locked=0;host.Between=3;
        Click(host,host.Input(rage,42),poll,ResultCode.UnsupportedState);
        host.Between=0;host.AvailableSkills=1;
        Click(d[1],d[1].Input(rage,42),poll,ResultCode.InvalidTarget);
        Check(host.SkillWrites==2,"missing, blocked and global cooldown skills never execute");
        host.AvailableSkills=255;
        for(int i=1;i<8;i++)
        {
            var peer=d[i%3];
            string key="UnitCommands.Unit"+(HumanSkill)(i+1)+"Command";
            Click(peer,peer.Input(key,42),poll);
            Wait(()=>peers.All(p=>p.Panel.CooldownUntil[i]==10+i),poll);
        }
        Click(d[2],d[2].Input(rage,42),poll,ResultCode.UnsupportedState);
        int writes=host.SkillWrites;
        Check(writes==9 && peers.All(p=>p.SkillWrites==0 && p.Panel.ActiveUntil[3]==4 &&
            p.Panel.ActiveUntil[1]==0 && p.LocalSteps==0),"seven native skill markers, active timers and cooldowns");
        Wait(()=>peers.All(p=>p.Panel.Version==d[1].Panel.Version),poll);
        ulong version=d[1].Panel.Version;
        for(int i=0;i<5;i++)poll();
        Check(peers.All(p=>p.Panel.Version==version) && host.SkillTime==0,"pause cannot advance cooldowns or spam identical states");
        Check(s[1].RequestTime(SessionTimeAction.Resume),"resume from skill panel");
        Wait(()=>d.All(p=>!p.Paused),poll);
        host.SkillTime=20;
        Array.Clear(host.Cooldown,0,8);Array.Clear(host.ActiveTime,0,8);
        Wait(()=>peers.All(p=>p.Panel.HostTime==20 && p.Panel.CooldownUntil[3]==0),poll);
        Click(d[1],d[1].Input(rage,42),poll);
        Wait(()=>peers.All(p=>p.Panel.CooldownUntil[3]==33),poll);
        host.HasSkills=false;host.SkillTime=21;
        Wait(()=>peers.All(p=>p.Panel.Flags==0 && p.Panel.Present==0),poll);
        Check(host.SkillWrites==writes+1 && peers.All(p=>p.SkillWrites==0),
            "host cooldown expiration permits reuse and loss clears guest skills");
    }
}
