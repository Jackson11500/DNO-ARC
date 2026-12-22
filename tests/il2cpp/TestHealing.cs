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
        internal static Ref CreateHeal(int group,P entity,ulong token)
        {
            if(!Active.Host || group!=53 || entity!=(P)11 || token!=Active.UnitGeneration(Active.Subject) ||
                token==0 || token==Active.EnemyToken)throw new Exception("foreign heal target");
            ++Active.HealCopies;
            return new Ref((P)789);
        }
    }
}

static partial class TestCoopSession
{
    internal sealed partial class Driver
    {
        public ulong HealerId;
        public bool DeadAlly,LoseHealer,WrongHeal,ExpectPausedCast;
        public int PendingHeal,HealTicks,HealCopies,HealWrites;
        public byte HealPlayer;
        public ResultCode PrepareHeal(CommandEnvelope order,byte slot,out int group)
        {
            if(!Host || order.Operation!=Operation.HealTarget || order.Targets.Single()!=HealerId)
                throw new Exception("unexpected caster");
            group=53;
            if(LoseHealer)HealerId=0;
            return Full?ResultCode.QueueFull:ResultCode.Committed;
        }
        CommandResult QueueHeal(CommandEnvelope order,byte slot,P cast)
        {
            if(!Host || order.Target!=Subject || order.Targets.Single()!=HealerId ||
                cast!=(P)789 || Full || Paused!=ExpectPausedCast)throw new Exception("unverified heal");
            ++HealWrites;
            if(order.Target==42)PendingHeal=order.Mode==CommandMode.Replace?1:PendingHeal+1;
            LastUnit=order;
            HealPlayer=slot;
            return new CommandResult{Code=ResultCode.Committed,Applied=WrongHeal?2:1};
        }
    }

    const string HealKey="UnitCommands.UnitCastHealCommand";

    static void Healing(Driver[] d,CoopSession[] s,Action poll,string fault)
    {
        var h=d[0];
        foreach(var v in d)v.TownTest=true;
        h.HealerId=420;
        h.ExpectPausedCast=true;
        h.Hp=40;h.Sample=1;
        h.Born=true;
        Wait(()=>d.Skip(1).All(p=>p.Enemy && p.Hp==40 && p.EnemySamples>0),poll);
        h.Trained=true;
        Wait(()=>d.Skip(1).All(p=>p.SawTrained && p.Preferences==2),poll);
        var cast=d[1].Input(HealKey,420);
        cast.Target=42;
        if(fault=="heal-receipt")
        {
            h.WrongHeal=true;
            d[1].NextInput=cast;
            Abort(()=>Wait(()=>h.HealWrites>0,poll),h,"inconsistent healing receipt stops the session");
            Check(h.HealWrites==1 && h.HealTicks==0 && d[1].Results.Count==0 &&
                File.ReadAllText(s[0].TracePath).Contains("heal-receipt"),"no success or retry on corrupt cast count");
            return;
        }
        Click(d[1],cast,poll);
        NoClick(d[1],cast,poll,"replayed heal gesture is consumed once");
        Check(h.HealWrites==1 && h.PendingHeal==1 && h.HealPlayer==1 &&
            d.All(p=>p.Hp==40),"queued heal cannot grant health during pause");
        var again=h.Input(HealKey,420);
        again.Target=42;
        Click(h,again,poll);
        Check(h.HealPlayer==0 && h.PendingHeal==1 && h.HealWrites==2,
            "host can replace the guest order on the same healer");
        var mixed=d[2].Input(HealKey,420,1);
        mixed.Selection=new ulong[]{420,42};
        mixed.Target=42;
        var result=Click(d[2],mixed,poll,ResultCode.Partial);
        Check(result.Applied==1 && h.LastUnit.Append && h.LastUnit.Targets.Single()==420 &&
            h.PendingHeal==2 && h.HealPlayer==2,"another guest appends via the same healer in a mixed army");
        var denied=d[2].Input(HealKey,420);
        denied.Target=71;
        NoClick(d[2],denied,poll,"enemy cannot be a local healing target");
        var wire=new CommandEnvelope{Operation=Operation.HealTarget,Target=71,Targets=new ulong[]{420}};
        Issue(s,d,poll,2,wire,ResultCode.InvalidTarget);
        wire.Target=42;
        h.Full=true;
        Issue(s,d,poll,1,wire,ResultCode.QueueFull);
        h.Full=false;h.DeadAlly=true;
        Issue(s,d,poll,0,wire,ResultCode.InvalidTarget);
        h.DeadAlly=false;h.LoseHealer=true;
        Issue(s,d,poll,2,wire,ResultCode.InvalidTarget);
        h.LoseHealer=false;
        Issue(s,d,poll,0,wire,ResultCode.InvalidTarget);
        Check(h.HealCopies==3 && h.HealWrites==3 && h.Hp==40,"queue full, dead ally or lost healer cannot cast");
        h.HealerId=420;
        Check(s[2].RequestTime(SessionTimeAction.Resume),"guest can release the queued casts");
        Wait(()=>d.All(p=>p.Hp==70),poll);
        poll();
        Check(h.HealTicks==2 && h.PendingHeal==0 && d.All(p=>p.Hp==70) &&
            d.Skip(1).All(p=>p.LocalSteps==0 && p.HealCopies==0 && p.HealWrites==0 && p.HealTicks==0),
            "two authoritative heal ticks restore 30 HP on all peers without guest casting");
        for(int i=0;i<s.Length;++i)
        {
            s[i].Dispose();
            string log=File.ReadAllText(s[i].TracePath);
            Check(log.Contains("health-gain") && (i!=0 || log.Contains("heal-queue")),
                "independent health gain evidence on peer "+i);
        }
    }
}
