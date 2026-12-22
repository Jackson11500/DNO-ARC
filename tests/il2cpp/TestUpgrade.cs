using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using DnoCoop.Core;
using DnoCoop.Il2Cpp;
using P=System.IntPtr;

static partial class TestCoopSession
{
    internal sealed partial class Driver
    {
        public readonly Dictionary<ulong,int> Overrides=new Dictionary<ulong,int>();
        public bool ReadingOverride,UpgradeLocked;
        public int UpgradeWrites,UpgradeCost=9;
        public string UpgradeFault;
        public ulong LocalPanel,LocalGroup;
        public int Remaps;

        public int DefaultUpgrade(int prefab){return prefab==330 && UpgradeFault!="upgrade-link-catalog"?331:0;}
        public bool RemapBuildingViews(BuildingReplacement[] links)
        {
            if(CurrentBoundary!=RootBoundary.Simulation || !Host && (!Replica.IsolatedAtBoundary || LocalSteps!=0))
                throw new Exception("unsafe local remap");
            if(UpgradeFault=="upgrade-link-display")return false;
            foreach(var link in links)
            {
                ulong old=link.Change.Previous,id=link.Change.Current;
                if(link.PreviousToken!=old+(Host?1000UL:2000UL) || link.CurrentToken!=BuildingToken(id,331) ||
                    BuildingToken(old,0)!=0 || link.Change.Version!=UiRevision)throw new Exception("incorrect local replacement");
                if(LocalPanel==old)LocalPanel=id;
                if(LocalGroup==old)LocalGroup=id;
                ++Remaps;
            }
            return true;
        }

        public int NextLevel(ulong id)
        {
            int next;
            return Overrides.TryGetValue(id,out next)?next:0;
        }

        public void StartUpgradeTest()
        {
            for(ulong id=161;id<=162;id++)
            {
                var b=new BuildingRecord{ObjectId=330,Children=new[]{new BuildingChildState()},
                    State=new StateRecord{Id=id,X=id,Z=7,RotationW=1,Health=120}};
                Buildings.Add(id,b);
                changes.Add(new Packet{Kind=MessageKind.BuildingSpawn,Building=b});
                Recipe(id,id==161?331:0);
            }
        }

        public void Recipe(ulong id,int next)
        {
            Overrides[id]=next;
            changes.Add(new Packet{Kind=MessageKind.BuildingManagement,Management=new BuildingManagementRecord{
                Building=id,OverrideNextLevel=next}});
        }

        public bool IsUpgrading(ulong id){return (Buildings[id].Flags&2)!=0;}

        public bool UpgradeCommand(CommandEnvelope c)
        {
            return c.Operation==Operation.ManageBuilding &&
                (c.Management.Action==BuildingAction.Upgrade || c.Management.Action==BuildingAction.CancelUpgrade);
        }

        public CommandResult ExecuteUpgrade(CommandEnvelope order)
        {
            ++UpgradeWrites;
            bool cancel=order.Management.Action==BuildingAction.CancelUpgrade;
            ChangeStock(cancel);
            foreach(ulong id in order.Targets)
            {
                if(IsUpgrading(id)!=cancel)throw new Exception("wrong upgrade stage");
                var b=Buildings[id];
                b.Progress=0;
                b.Flags=(byte)(cancel || UpgradeFault=="upgrade-state"?0:2);
                changes.Add(new Packet{Kind=MessageKind.Building,Building=b});
                if(UpgradeFault!="upgrade-missing")Recipe(id,NextLevel(id));
            }
            return new CommandResult{Code=ResultCode.Committed,Applied=order.Targets.Length};
        }

        public void Progress(ulong id)
        {
            Buildings[id].Flags|=32;
            Buildings[id].Progress=.25f;
            changes.Add(new Packet{Kind=MessageKind.Building,Building=Buildings[id]});
        }

        public void CompleteUpgrade(ulong id,ulong replacement)
        {
            if(!Host || Paused || !IsUpgrading(id))throw new Exception("completion outside host simulation");
            var old=Buildings[id];
            Buildings.Remove(id);
            var link=new Packet{Kind=MessageKind.EntityReplacement,Replacement=new EntityReplacement{
                Previous=UpgradeFault=="upgrade-link-idle"?161:id,Current=replacement}};
            // The relation may arrive before both lifecycle records.
            changes.Add(link);
            if(UpgradeFault=="upgrade-link-duplicate")changes.Add(link);
            if(UpgradeFault!="upgrade-link-delete")changes.Add(new Packet{Kind=MessageKind.Delete,Id=id});
            var b=new BuildingRecord{ObjectId=UpgradeFault=="upgrade-link-prefab"?334:331,
                Orientation=(byte)(UpgradeFault=="upgrade-link-facing"?1:0),Children=new[]{new BuildingChildState()},
                State=new StateRecord{Id=replacement,X=old.State.X+(UpgradeFault=="upgrade-link-site"?1:0),
                    Z=old.State.Z,RotationW=1,Health=200}};
            Buildings.Add(replacement,b);
            if(UpgradeFault!="upgrade-link-spawn")changes.Add(new Packet{Kind=MessageKind.BuildingSpawn,Building=b});
            Recipe(replacement,0);
        }
    }

    static CommandEnvelope UpgradeRequest(bool cancel,ulong rev,params ulong[] ids)
    {
        return new CommandEnvelope{Operation=Operation.ManageBuilding,Targets=ids,
            Management=new BuildingManagementRequest{Value=(int)rev,
                Action=cancel?BuildingAction.CancelUpgrade:BuildingAction.Upgrade}};
    }

    static void UpgradePlay(Driver[] d,CoopSession[] s,Action poll,string fault)
    {
        var h=d[0];var g=d[1];
        const string start="BuildingUpgradeCommand",cancel="BuildingCancelUpgradeCommand";
        foreach(var p in d)p.TownTest=true;
        h.StartUpgradeTest();
        Wait(()=>d.All(p=>p.Buildings.Count==2 && p.NextLevel(161)==331),poll);
        if(fault.StartsWith("upgrade-link-",StringComparison.Ordinal))
        {
            Click(g,g.Input(start,162),poll);
            Wait(()=>d.All(p=>p.IsUpgrading(162)),poll);
            Check(s[1].RequestTime(SessionTimeAction.Resume),"resume to test replacement "+fault);
            Wait(()=>d.All(p=>!p.Paused),poll);
            bool remote=fault=="upgrade-link-catalog" || fault=="upgrade-link-display" || fault=="upgrade-link-guest-pose";
            int slot=remote?1:0;
            foreach(var p in d)p.LocalPanel=162;
            d[slot].UpgradeFault=fault;
            h.CompleteUpgrade(162,164);
            Abort(()=>Wait(()=>d[slot].Stopped>0,poll),d[slot],fault);
            Check(d[slot].Remaps==0 && d[slot].LocalPanel==162 && g.LocalSteps==0 &&
                (remote || g.Buildings.ContainsKey(162)) &&
                File.ReadAllText(s[slot].TracePath).Contains("upgrade-replace-failed") &&
                File.ReadAllText(s[slot].TracePath).Contains(fault.EndsWith("-pose")?"building-entity":"upgrade-replacement"),
                "invalid relation cannot move selection "+fault);
            return;
        }
        if(fault!="upgrade")
        {
            h.UpgradeFault=fault;
            h.BadCharge=fault=="upgrade-stock";
            g.NextInput=g.Input(start,161);
            Abort(()=>Wait(()=>h.Stopped>0,poll),h,fault);
            string reason=h.BadCharge?"stock-mismatch":fault=="upgrade-marker" || fault=="upgrade-recipe"?
                "building-entity":"upgrade-settlement";
            Check(h.UpgradeWrites==(fault=="upgrade-recipe"?0:1) && g.Stock[1]==50 && !g.IsUpgrading(161) &&
                File.ReadAllText(s[0].TracePath).Contains(reason),"no incorrect upgrade publication "+fault);
            return;
        }

        var ally=d[2];
        h.UpgradeLocked=true;
        Click(g,g.Input(start,161),poll,ResultCode.ResearchLocked);
        h.UpgradeLocked=false;
        h.UpgradeCost=70;
        Click(h,h.Input(start,161),poll,ResultCode.InsufficientResources);
        h.UpgradeCost=9;
        NoClick(g,g.Input(cancel,161),poll,"cannot cancel an idle building");
        int a=g.Results.Count,b=ally.Results.Count;
        g.NextInput=g.Input(start,161);ally.NextInput=ally.Input(start,161);
        Wait(()=>g.Results.Count>a && ally.Results.Count>b && d.All(p=>p.IsUpgrading(161)),poll);
        var codes=new[]{g.Results[a].Code,ally.Results[b].Code};
        Check(codes.Contains(ResultCode.Committed) && codes.Contains(ResultCode.StaleOrder) &&
            h.UpgradeWrites==1 && d.All(p=>p.Stock[1]==41),"simultaneous upgrade charged only once");
        ulong old=g.UiRevision;
        var oldInput=ally.Input(cancel,161);
        Click(h,h.Input(cancel,161),poll);
        Wait(()=>d.All(p=>!p.IsUpgrading(161) && p.Stock[1]==47),poll);
        var multi=h.Input(start);
        multi.Selection=new ulong[]{162,161};
        Click(h,multi,poll);
        Wait(()=>d.All(p=>p.IsUpgrading(161) && p.IsUpgrading(162) && p.Stock[1]==29),poll);
        NoClick(ally,oldInput,poll,"stale cancel UI blocked after restart");
        Issue(s,d,poll,1,UpgradeRequest(true,old,161),ResultCode.StaleOrder);
        Issue(s,d,poll,0,UpgradeRequest(true,h.UiRevision+100,162),ResultCode.StaleOrder);
        ulong shown=g.UiRevision;
        h.Progress(161);
        Wait(()=>d.All(p=>p.Buildings[161].Progress==.25f),poll);
        Issue(s,d,poll,1,UpgradeRequest(true,shown,161),ResultCode.Committed);
        Wait(()=>d.All(p=>!p.IsUpgrading(161) && p.IsUpgrading(162) && p.Stock[1]==35),poll);
        shown=ally.UiRevision;
        h.Recipe(161,0);
        Wait(()=>d.All(p=>p.NextLevel(161)==0),poll);
        Issue(s,d,poll,2,UpgradeRequest(false,shown,161),ResultCode.StaleOrder);
        Click(ally,ally.Input(start,161),poll);
        Wait(()=>d.All(p=>p.IsUpgrading(161) && p.Stock[1]==26),poll);
        Click(g,g.Input(cancel,161),poll);
        Wait(()=>d.All(p=>!p.IsUpgrading(161) && p.Stock[1]==32),poll);
        Check(h.UpgradeWrites==6 && d.All(p=>p.Paused && p.Spent[1]==36 && p.Income[1]==18),
            "either teammate can upgrade and cancel with capped refunds while paused");
        Check(s[2].RequestTime(SessionTimeAction.Resume),"guest resumes upgrade work");
        Wait(()=>d.All(p=>!p.Paused),poll);
        h.LocalPanel=162;h.LocalGroup=161;
        g.LocalGroup=162;g.LocalPanel=161;
        ally.LocalPanel=ally.LocalGroup=162;
        var stale=ally.Input(cancel,162);
        h.CompleteUpgrade(162,164);
        Wait(()=>d.All(p=>!p.Buildings.ContainsKey(162) && p.Buildings.ContainsKey(164)),poll);
        Check(h.LocalPanel==164 && h.LocalGroup==161 && g.LocalPanel==161 && g.LocalGroup==164 &&
            ally.LocalPanel==164 && ally.LocalGroup==164 && d.All(p=>p.Remaps==1),
            "each peer follows only its own selected panel and control group");
        NoClick(ally,stale,poll,"old UI event must not be redirected to upgraded building");
        Issue(s,d,poll,1,UpgradeRequest(true,shown,162),ResultCode.InvalidTarget);
        Check(d.All(p=>p.Buildings[164].ObjectId==331 && p.Stock[1]==32) &&
            d.Skip(1).All(p=>p.LocalSteps==0 && p.UpgradeWrites==0),"replacement does not inherit stale cancel");
        foreach(var session in s)session.Dispose();
        Check(File.ReadAllText(s[0].TracePath).Contains("upgrade-commit") &&
            File.ReadAllText(s[1].TracePath).Contains("upgrade-apply") &&
            File.ReadAllText(s[0].TracePath).Contains("upgrade-replace-publish") &&
            File.ReadAllText(s[2].TracePath).Contains("upgrade-replace-apply"),"both ends log upgrade stages");
    }
}
