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
        internal static P SpellField(int v,string name)
        {
            if(v==601 && name=="activeSpellType")return (P)624;
            if(v==624 && name=="value__")return (P)625;
            if(v!=626 || !Active.Host)throw new Exception("replica read native spell settings");
            if(name=="summonCount")return Number(Active.SummonSize);
            if(name=="healValue")scalar=35;
            else if(name=="regenerationTime")scalar=6;
            else if(name=="deathRayDamagePerSecond")scalar=12;
            else if(name=="deathRayExplosionDamage")scalar=25;
            else throw new Exception(name);
            return (P)17;
        }
    }
}

static partial class TestCoopSession
{
    internal sealed partial class Driver
    {
        public string SpellSelection,SpellFault;
        public GlobalSpellState Magic;
        public int SpellWrites,SpellCost=2,SummonSize=3;
        public ulong RaySerial=780;
        public SpellRequest LastSpell;

        public void SpellUpdate()
        {
            if(!Host)throw new Exception("guest spell update");
            if(Magic==null)Magic=new GlobalSpellState();
            changes.Add(new Packet{Kind=MessageKind.GlobalSpellState,GlobalSpell=Magic});
        }

        public CommandResult ApplySpell(CommandEnvelope command,byte player)
        {
            if(!Host || command.Targets.Length!=0)throw new Exception("invalid spell execution");
            ++SpellWrites;
            LastSpell=command.Spell;
            if(LastSpell.Action==SpellAction.Cast)ChangeStock(false);
            if(LastSpell.Spell==HumanSpell.DeathRay)
            {
                if(LastSpell.Action==SpellAction.CancelRay)Magic=new GlobalSpellState{HostTime=Magic.HostTime};
                else
                {
                    if(LastSpell.Action==SpellAction.Cast)
                    {
                        Magic.Owner=player;
                        Magic.Ray=++RaySerial;
                        Magic.Remaining=8;
                    }
                    else if(LastSpell.Ray!=Magic.Ray || Magic.Fixed)throw new Exception("stale ray executed");
                    Magic.X=LastSpell.X;
                    Magic.Z=LastSpell.Z;
                    Magic.Fixed=LastSpell.Action==SpellAction.FixRay;
                }
            }
            if(SpellFault=="spell-wrong")Magic.X++;
            if(SpellFault!="spell-missing")SpellUpdate();
            return new CommandResult{Code=ResultCode.Committed,Applied=1};
        }
    }

    static void SpellPlay(Driver[] d,CoopSession[] s,Action poll,string fault)
    {
        const string cast="SpellCommands.SpellCastCommand",move="SpellCommands.SpellTargetMoveCommand",
            cancel="SpellCommands.SpellCancelCommand";
        var h=d[0];
        var guest=d[1];
        foreach(var player in d){player.TownTest=true;player.SpellSelection="DeathRay";}
        NoClick(guest,guest.Input(cast),poll,"cannot cast before spell catalog");
        h.Stock[5]=12;
        h.SpellUpdate();
        Wait(()=>d.All(p=>p.Magic!=null && p.Stock[5]==12),poll);
        Check(d.All(p=>p.Magic.SummonCount==3 && p.Magic.HealValue==35 && p.Magic.RegenerationTime==6 &&
            p.Magic.RayDamage==12 && p.Magic.RayExplosion==25),"authoritative spell settings delivered");
        if(fault!="spells")
        {
            h.SpellFault=fault;
            h.BadCharge=fault=="spell-price";
            guest.NextInput=guest.Input(cast,0,0,3,4);
            Abort(()=>Wait(()=>h.Stopped>0,poll),h,fault);
            string log=File.ReadAllText(s[0].TracePath);
            Check(h.SpellWrites==1 && guest.SpellWrites==0 && guest.Stock[5]==12 && guest.Magic.Ray==0 &&
                !log.Contains("spell-commit") && log.Contains(h.BadCharge?"stock-mismatch":"spell-settle"),
                "no successful acknowledgement after "+fault);
            return;
        }
        var ally=d[2];
        guest.SpellSelection="UndeadResurrection";
        NoClick(guest,guest.Input(cast),poll,"unknown or undead targeting stays local");
        guest.SpellSelection="DeathRay";
        NoClick(guest,guest.Input(move),poll,"ray preview cannot steer before cast");
        h.SpellCost=13;
        Click(guest,guest.Input(cast),poll,ResultCode.InsufficientResources);
        h.SpellCost=2;
        Click(guest,guest.Input(cast,0,0,-1,8),poll,ResultCode.InvalidPosition);
        Check(h.SpellWrites==0 && h.Stock[5]==12,"underfunded or invalid cast never executes");
        var stale=ally.Input(cast);
        var first=guest.Input(cast,98765,0,7,8);
        Click(guest,first,poll);
        Wait(()=>d.All(p=>p.Magic.Ray==781 && p.Magic.Owner==1 && p.Stock[5]==10),poll);
        Check(h.LastSpell.X==7 && h.LastSpell.Z==8,"stale unrelated unit selection cannot change a spell");
        NoClick(guest,first,poll,"replayed cast cannot charge again");
        NoClick(ally,stale,poll,"late cast cannot implicitly fix another player's ray");
        Click(ally,ally.Input(move,0,0,5,9),poll);
        Wait(()=>d.All(p=>p.Magic.X==5 && p.Magic.Z==9 && !p.Magic.Fixed),poll);
        Click(h,h.Input(cast,0,0,6,10),poll);
        Wait(()=>d.All(p=>p.Magic.Fixed && p.Magic.X==6 && p.Magic.Z==10),poll);
        NoClick(guest,guest.Input(move),poll,"fixed ray ignores targeting movement");
        Click(ally,ally.Input(cancel),poll);
        Wait(()=>d.All(p=>p.Magic.Ray==0 && p.Stock[5]==10),poll);
        Check(h.SpellWrites==4 && d.All(p=>p.Paused),"teammates steer, fix and cancel one paid guest ray while paused");
        Click(h,h.Input(cast,0,0,11,8),poll);
        Wait(()=>d.All(p=>p.Magic.Ray==782 && p.Magic.Owner==0 && p.Stock[5]==8),poll);
        Issue(s,d,poll,1,new CommandEnvelope{Operation=Operation.GlobalSpell,Spell=new SpellRequest{
            Spell=HumanSpell.DeathRay,Action=SpellAction.CancelRay,Ray=781}},ResultCode.StaleOrder);
        Check(h.SpellWrites==5 && h.Magic.Ray==782,"retired ray cannot cancel new host cast");
        Click(guest,guest.Input(cancel),poll);
        Wait(()=>d.All(p=>p.Magic.Ray==0),poll);
        int budget=8;
        foreach(var spell in new[]{HumanSpell.Meteorite,HumanSpell.Heal,HumanSpell.Summon})
        {
            var who=spell==HumanSpell.Heal?h:ally;
            who.SpellSelection=spell.ToString();
            Click(who,who.Input(cast,42,0,15,20),poll);
            budget-=2;
            Wait(()=>d.All(p=>p.Stock[5]==budget),poll);
            Check(h.LastSpell.Spell==spell && h.LastSpell.X==15 && h.LastSpell.Z==20 &&
                h.LastSpell.Action==SpellAction.Cast,"ground cast with army selected "+spell);
        }
        h.SummonSize=4;
        h.SpellUpdate();
        Wait(()=>d.All(p=>p.Magic.SummonCount==4),poll);
        Check(h.SpellWrites==9 && d.Skip(1).All(p=>p.SpellWrites==0 && p.LocalSteps==0) &&
            d.All(p=>p.Stock[5]==2 && p.Spent[5]==10),"shared spell costs and research settings, no guest execution");
        foreach(var session in s)session.Dispose();
        Check(File.ReadAllText(s[0].TracePath).Contains("spell-commit") &&
            s.Skip(1).All(g=>File.ReadAllText(g.TracePath).Contains("spell-apply")),"spell diagnostics collected on both sides");
    }
}
