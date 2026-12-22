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
        internal static P RayField(int v,string name)
        {
            var state=Active.Magic;
            var pose=Active.Effects[state.Ray];
            string issue=Active.SpellFault;
            if(v==707 && name=="m_RawData")
                return (P)(long)(Active.SpellVisualToken(state.Ray,pose.ObjectId)^(issue=="ray-generation"?1UL<<32:0));
            if(v==87 && name=="value")return Number(pose.ObjectId+(issue=="ray-wrong"?1:0));
            if(v==14)scalar=name=="x"?pose.X:name=="z"?pose.Z:pose.Y+(issue=="ray-pose"?1:0);
            else if(v==122 && name=="isFixed")return (P)((state.Fixed^(issue=="ray-fixed"))?6401:6400);
            else if(v==122 && name=="timeToEnd")scalar=state.Remaining+(issue=="ray-timer"?1:0);
            else throw new Exception("unknown ray field");
            return (P)17;
        }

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
    static void RejectOpeningSpells()
    {
        foreach(var checkpoint in new SpellCheckpoint[]{null,new SpellCheckpoint{RayOwner=1},
            new SpellCheckpoint{Objects=new[]{new SavedSpellObject()}},new SpellCheckpoint{Points=new[]{new SavedSummonPoint()}},
            new SpellCheckpoint{Effects=new[]{new SavedSpellEffect()}},new SpellCheckpoint{Summons=null}})
        {
            try {NativeOpening.CheckSpellPayload(checkpoint);throw new Exception("active new map spell accepted");}
            catch(InvalidOperationException error){Check(error.Message=="Unexpected new map spells","reject foreign spell payload");}
        }
    }

    static void CheckOpeningSpells(Driver[] d,CoopSession[] sessions,Action poll,string issue)
    {
        int slot=issue=="payload" || issue.StartsWith("guest",StringComparison.Ordinal)?1:0;
        d[slot].OpeningSpellFault=issue;
        d[1].Released=true;
        Action start=()=>Wait(()=>sessions.All(x=>x.Running),poll);
        if(issue=="clear")
        {
            start();
            Check(d[0].OpeningSpellReads==18 && d[1].OpeningSpellReads==12 && d[1].LocalSteps==0,
                "no hidden replay of spells at capture, Hello and Ready");
            foreach(var session in sessions)session.Dispose();
            Check(sessions.All(s=>File.ReadAllText(s.TracePath).Contains("opening-spells-clear")),
                "clear spell state confirmed by both sides");
            return;
        }
        Abort(start,d[slot],"stop at opening spell "+issue);
        var log=File.ReadAllText(sessions[slot].TracePath);
        bool query=issue!="payload" && issue!="first";
        string phase=issue=="late" || issue=="guest-late"?"ready":slot==1?"hello":"capture";
        Check(!log.Contains("town-ready") && (issue=="version" || issue=="query" || log.Contains("opening-spells")) &&
            (!query || log.Contains("opening-spell-failed") && log.Contains("\"phase\":\""+phase+"\"")) &&
            (issue!="payload" || d[1].Loads==0) && (issue!="first" || d[1].Effects.Count==0) &&
            SessionCapture.Open==0 && d[1].LocalSteps==0 && d.All(p=>p.SpellWrites==0 && p.TownWrites==0),
            "no publication or replay of unknown opening spells "+issue);
    }

    internal sealed partial class Driver
    {
        public string SpellSelection,SpellFault;
        internal string OpeningSpellFault;
        internal int OpeningSpellReads;
        internal int CountOpeningSpell(string name)
        {
            int round=OpeningSpellReads/6;
            int i=OpeningSpellReads++%6;
            var expected=new[]{"Components.Meteorite","Components.RawComponents.MeteoriteRainTarget",
                "Components.RawComponents.DeathRay","Components.RawComponents.SpellEffect",
                "Components.RawComponents.SummonSpell","Components.RawComponents.SummonSpellPoint"};
            if(name!=expected[i] || (Host && round==0)!=(SessionCapture.Open==1))
                throw new Exception("spell query lifetime or component");
            if(OpeningSpellFault=="query" && i==3)throw new InvalidOperationException("query failure");
            if(OpeningSpellFault=="version" && i==5)++Version;
            if(OpeningSpellFault=="late" && round==2 || OpeningSpellFault=="guest-late" && round==1)
                return i==2?1:0;
            if(OpeningSpellFault=="guest")return i==3?1:0;
            return OpeningSpellFault==new[]{"meteor","rain","ray","effect","summon","point"}[i]?1:0;
        }
        public GlobalSpellState Magic;
        public bool SummonFixture,SummonPending,SummonMarker,ExpireSummon;
        public int SpellWrites,SpellCost=2,SummonSize=3;
        public ulong RaySerial=780;
        public SpellRequest LastSpell;

        public readonly System.Collections.Generic.Dictionary<ulong,SpellVisualRecord> Effects=
            new System.Collections.Generic.Dictionary<ulong,SpellVisualRecord>();
        public int EffectChanges,EffectDeletes;

        public bool KnownSpellVisual(int prefab,int source,bool alternate,bool ray)
        {
            return SpellFault!="view-catalog" && source==0 && !alternate && (ray?prefab==900:prefab==901);
        }

        public ulong SpellVisualToken(ulong id,int prefab)
        {
            SpellVisualRecord current;
            if(!Effects.TryGetValue(id,out current))return SpellFault=="view-ghost"?4444UL:0;
            if(prefab!=0 && current.ObjectId!=prefab)return 0;
            return id+(Host?40000UL:50000UL)+(SpellFault=="view-rebound" && EffectChanges>1?1UL<<32:0);
        }

        public bool RayRead;
        public int RayReads;
        public Native.Ref ReadRayEntity(ulong id,ulong token)
        {
            if(RayRead || Magic.Ray!=id || token!=SpellVisualToken(id,900) || CurrentBoundary!=RootBoundary.Simulation ||
                (!Host && (!Replica.IsolatedAtBoundary || LocalSteps!=0)))throw new Exception("unsafe ray binding");
            ++RayReads;
            RayRead=true;
            return new Native.Ref((P)707);
        }

        public void ShowSpell(Packet p)
        {
            if(p.Kind==MessageKind.SpellVisualDelete)
            {
                ++EffectDeletes;
                Effects.Remove(p.Id);
            }
            else
            {
                ++EffectChanges;
                Effects[p.SpellVisual.Id]=p.SpellVisual;
            }
            if(Host)changes.Add(p);
        }

        public void SpellObject(ulong id,bool spawn,bool ray,float x,float z)
        {
            var view=new SpellVisualRecord{Id=id,ObjectId=ray?900:901,X=x,Y=2,Z=z,Qw=1,Sx=1,Sy=1,Sz=1};
            ShowSpell(new Packet{Kind=spawn?MessageKind.SpellVisual:MessageKind.SpellVisualState,SpellVisual=view});
        }

        public void EndSpell(ulong id)
        {
            ShowSpell(new Packet{Kind=MessageKind.SpellVisualDelete,Id=id});
        }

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
            if(SummonFixture && LastSpell.Spell==HumanSpell.Summon)SummonPending=true;
            if(LastSpell.Spell!=HumanSpell.DeathRay)
                SpellObject((ulong)(800+SpellWrites),true,false,LastSpell.X,LastSpell.Z);
            else if(LastSpell.Action==SpellAction.CancelRay)EndSpell(LastSpell.Ray);
            else if(SpellFault!="view-missing")
            {
                SpellObject(Magic.Ray,LastSpell.Action==SpellAction.Cast,true,
                    Magic.X+(SpellFault=="view-offset"?1:0),Magic.Z);
                if(SpellFault=="view-duplicate")SpellObject(Magic.Ray,true,true,Magic.X,Magic.Z);
            }
            if(SpellFault=="spell-wrong")Magic.X++;
            if(SpellFault!="spell-missing")SpellUpdate();
            return new CommandResult{Code=ResultCode.Committed,Applied=1};
        }
    }

    static void SummonPlay(Driver[] d,CoopSession[] s,Action poll)
    {
        var h=d[0];
        foreach(var peer in d){peer.TownTest=true;peer.SpellSelection="Summon";}
        h.Stock[5]=4;
        h.SpellUpdate();
        Wait(()=>d.All(p=>p.Magic!=null && p.Stock[5]==4),poll);
        h.SummonFixture=true;
        Click(d[1],d[1].Input("SpellCommands.SpellCastCommand",0,0,15,20),poll);
        Wait(()=>d.All(p=>p.Stock[5]==2 && p.Effects.Count==1),poll);
        Check(h.SummonPending && d.All(p=>p.Paused && !p.Recruit),
            "paused summon charges once and awaits the authoritative spawn");
        Check(s[2].RequestTime(SessionTimeAction.Resume),"another player resumes summoned infantry");
        Wait(()=>d.All(p=>!p.Paused && p.Recruit) && d.Skip(1).All(p=>p.SawTrained),poll);
        Check(h.SummonMarker && h.SpellWrites==1 && d.Skip(1).All(p=>!p.SummonMarker && p.LocalSteps==0),
            "only host creates and times summoned infantry");
        foreach(var p in new[]{d[2],h,d[1]})
            Click(p,p.Input("UnitCommands.UnitSwitchStateCommand",420,2),poll);
        Check(h.Applied==3 && h.LastUnit.Targets.Single()==420,"all teammates command the same summoned unit");
        int people=h.People,quotes=h.Quotes;
        Click(h,h.Input("UnitCommands.UnitDisbandCommand",420),poll,ResultCode.InvalidTarget);
        // The original tag can disappear during teardown, before the root.
        h.SummonMarker=false;
        Click(d[2],d[2].Input("UnitCommands.UnitDisbandCommand",420),poll,ResultCode.InvalidTarget);
        Check(people==h.People && h.Quotes==quotes && h.TownWrites==1 && d.All(p=>p.Dismissals==0),
            "summon never grants a resident after its temporary tag disappears");
        var late=d[1].Input("UnitCommands.UnitSwitchStateCommand",420,2);
        h.ExpireSummon=true;
        Wait(()=>d.All(p=>!p.Recruit && p.Effects.Count==0),poll);
        NoClick(d[1],late,poll,"expired summon not selectable by a late UI event");
        Issue(s,d,poll,2,new CommandEnvelope{Operation=Operation.Stop,Targets=new ulong[]{420}},ResultCode.InvalidTarget);
        Check(h.Applied==3 && h.People==people && d.All(p=>p.Stock[5]==2 && p.Effects.Count==0) &&
            d.Skip(1).All(p=>p.Removals==1 && p.TownWrites==0 && p.LocalSteps==0),
            "one terminal summon deletion with no refund or independent simulation");
        foreach(var session in s)session.Dispose();
        var rows=File.ReadAllLines(s[0].TracePath);
        Check(rows.Count(r=>r.Contains("summon-born"))==1 && rows.Count(r=>r.Contains("summon-retired"))==1,
            "single summoned infantry lifetime recorded");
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
        if(fault.StartsWith("ray-",StringComparison.Ordinal))
        {
            int slot=fault=="ray-fixed" || fault=="ray-timer" || fault=="ray-parent" || fault=="ray-generation"?0:1;
            var peer=d[slot];
            peer.SpellFault=fault;
            guest.NextInput=guest.Input(cast,0,0,3,4);
            Abort(()=>Wait(()=>peer.Stopped>0,poll),peer,fault);
            string rows=File.ReadAllText(s[slot].TracePath);
            Check(guest.LocalSteps==0 && guest.SpellWrites==0 && !peer.RayRead && peer.RayReads==1 &&
                rows.Contains("ray-entity") && rows.Contains("ray-readback-failed") &&
                !rows.Contains("spell-commit") && !rows.Contains(slot==0?"effect-publish":"effect-apply") &&
                (slot==1 || guest.Effects.Count==0),
                "readback prevents further ray settlement "+fault);
            return;
        }
        if(fault.StartsWith("view-",StringComparison.Ordinal))
        {
            bool local=fault=="view-catalog" || fault=="view-ghost" || fault=="view-rebound";
            var peer=local?guest:h;
            int slot=local?1:0;
            peer.SpellFault=fault;
            if(fault=="view-rebound" || fault=="view-ghost")
            {
                Click(guest,guest.Input(cast,0,0,3,4),poll);
                Wait(()=>guest.Effects.Count==1,poll);
                h.NextInput=h.Input(fault=="view-ghost"?cancel:move,0,0,9,5);
            }
            else if(fault=="view-reused")
            {
                h.SpellObject(916,true,false,3,4);
                Wait(()=>guest.Effects.Count==1,poll);
                h.EndSpell(916);
                Wait(()=>guest.Effects.Count==0,poll);
                h.SpellObject(916,true,false,3,4);
            }
            else guest.NextInput=guest.Input(cast,0,0,3,4);
            Abort(()=>Wait(()=>peer.Stopped>0,poll),peer,fault);
            Check(guest.LocalSteps==0 && guest.SpellWrites==0 && File.ReadAllText(s[slot].TracePath).Contains("spell-visual") &&
                (fault=="view-ghost" || fault=="view-rebound" || guest.Effects.Count==0) &&
                (!local || fault!="view-catalog" || guest.EffectChanges==0),"no unverified spell presentation "+fault);
            return;
        }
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
        Check(d.All(p=>p.Effects[781].X==6 && p.Effects[781].Z==10 && p.EffectChanges==3 && p.RayReads==3 && !p.RayRead),
            "one visual follows guest cast, teammate aim and host confirmation");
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
        Check(d.All(p=>p.EffectDeletes==2 && p.Effects.Count==3 &&
            p.Effects.Values.All(v=>v.X==15 && v.Z==20 && v.ObjectId==901)),
            "both rays retired and three ordinary casts visible");
        foreach(ulong id in h.Effects.Keys.ToArray())h.EndSpell(id);
        Wait(()=>d.All(p=>p.Effects.Count==0 && p.EffectDeletes==5),poll);
        h.SummonSize=4;
        h.SpellUpdate();
        Wait(()=>d.All(p=>p.Magic.SummonCount==4),poll);
        Check(h.SpellWrites==9 && d.Skip(1).All(p=>p.SpellWrites==0 && p.LocalSteps==0) &&
            d.All(p=>p.Stock[5]==2 && p.Spent[5]==10),"shared spell costs and research settings, no guest execution");
        foreach(var session in s)session.Dispose();
        Check(File.ReadAllText(s[0].TracePath).Contains("spell-commit") &&
            File.ReadAllText(s[0].TracePath).Contains("effect-publish") &&
            s.Skip(1).All(g=>File.ReadAllText(g.TracePath).Contains("spell-apply") &&
                File.ReadAllText(g.TracePath).Contains("effect-apply")),"spell diagnostics collected on both sides");
    }
}
