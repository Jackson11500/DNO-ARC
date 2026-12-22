using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DnoCoop.Core;
using DnoCoop.Il2Cpp;
using P=System.IntPtr;

namespace DnoCoop.Il2Cpp
{
    internal static partial class Native
    {
        static P BuildingField(int v,string field)
        {
            ulong id=Active.ReadingBuilding;
            var b=Active.Buildings[id];
            var fault=Active.ControlFault;
            if(v==12 && field=="currentHealth")
            {
                if(Active.SiteFault=="drift")++Active.Version;
                scalar=Active.SiteFault=="health"?-1:b.State.Health;
                return (P)17;
            }
            if(v==16 && "xyzw".Contains(field))
            {
                scalar=field=="x"?b.State.RotationX:field=="y"?b.State.RotationY:field=="z"?b.State.RotationZ:b.State.RotationW;
                return (P)17;
            }
            if(v==14)
            {
                bool drift=id==164 && (Active.UpgradeFault=="upgrade-link-guest-pose" ||
                    Active.UpgradeFault=="upgrade-link-host-pose");
                scalar=field=="x"?b.State.X:field=="y"?b.State.Y:b.State.Z+(drift || Active.SiteFault=="position"?1:0);
                return (P)17;
            }
            if(v==708 && field=="m_RawData")
                return (P)(long)(Active.BuildingToken(id,b.ObjectId)^(fault=="maintenance-generation" || Active.SiteFault=="replaced"?1UL<<32:0));
            if(v==128 && field=="objectId"){Active.ReadingOverride=true;return (P)87;}
            if(v==87 && field=="value")
            {
                if(!Active.ReadingOverride)return Number(b.ObjectId);
                Active.ReadingOverride=false;
                return Number(Active.NextLevel(id)+(Active.UpgradeFault=="upgrade-recipe"?1:0));
            }
            if(v==123 && field=="opened")return (P)((b.Gate.Flags&2)!=0?6401:6400);
            if(v==124 && field=="toOpen")
                return (P)(((b.Gate.Flags&8)!=0 ^ fault=="maintenance-direction")?6401:6400);
            if(v==124 && field=="time")
            {
                scalar=b.Gate.ProcessTime+(fault=="maintenance-clock"?1:0);
                return (P)17;
            }
            throw new Exception("invalid building field");
        }

        static P BuildingComponent(P receiver,int kind)
        {
            ulong id=Active.ReadingBuilding;
            byte flags;
            Active.ControlFlags.TryGetValue(id,out flags);
            if(id==0 || !Active.Host && (kind==86 || (kind>=125 && kind<=128)))
                throw new Exception("guest reading building simulation");
            bool present=kind==90 || kind==87 || kind==13 || kind==131 || kind==132 || kind==12 || kind==83 ||
                (kind==86 && (id==153 && Active.ControlFlags.ContainsKey(id) || Active.SiteFault=="enemy")) ||
                (kind==123 && (Active.Buildings[id].Gate.Flags&1)!=0) ||
                (kind==124 && (Active.Buildings[id].Gate.Flags&4)!=0) ||
                (kind==125 && (flags&32)!=0 && Active.ControlFault!="maintenance-marker") ||
                (kind==126 && (flags&64)!=0) ||
                (kind==127 && Active.IsUpgrading(id) && Active.UpgradeFault!="upgrade-marker") ||
                (kind==128 && Active.NextLevel(id)!=0);
            if(receiver==(P)2)return (P)(present?6401:6400);
            if(receiver!=(P)81 || !present)throw new Exception("invalid building component");
            return (P)kind;
        }
    }
}

static partial class TestCoopSession
{
    internal sealed partial class Driver
    {
        public readonly Dictionary<ulong,byte> ControlFlags=new Dictionary<ulong,byte>();
        public int ControlWrites,RepairCost=2;
        public string ControlFault;

        public ulong ReadingBuilding;
        public int BuildingReads;

        public Native.Ref ReadBuildingEntity(ulong id,ulong token)
        {
            if(IndexItems!=null && (id==57 || OpeningFarm && id>=801 && id<=805))
                throw new Exception("opening building used external adapter");
            if(ReadingBuilding!=0 || token!=BuildingToken(id,FieldRows.ContainsKey(id)?FieldRows[id].Building.ObjectId:Buildings[id].ObjectId) ||
                CurrentBoundary!=RootBoundary.Simulation || !Host && (!Replica.IsolatedAtBoundary || LocalSteps!=0))
                throw new Exception("unsafe building read");
            if(!Host && ReplicaSites.ContainsKey(id))
            {
                if(RemovingSite!=0 || SiteCreating || SpawnFences!=Instances+SiteInstances+SiteReads+1)
                    throw new Exception("construction read without job fence");
                ++SiteReads;
                RemovingSite=id;
                RemovingPrefab=Buildings[id].ObjectId;
                SiteFacing=SiteFacings[id];
                SiteHp=SiteHealth[id];
                SiteSerial=token^(SiteFault=="swapped"?1UL<<40:0);
                SiteDestroyed=false;
                return new Native.Ref((P)3200);
            }
            ReadingBuilding=id;
            ++BuildingReads;
            return new Native.Ref((P)708);
        }

        public bool SharedGate(ulong id,int prefab)
        {
            return prefab==330 && (id==151 || id==152);
        }

        public void SetupControls()
        {
            for(ulong id=151;id<=153;id++)
            {
                var b=new BuildingRecord{ObjectId=330,Orientation=0,Children=new[]{new BuildingChildState()},
                    State=new StateRecord{Id=id,X=id,Z=4,RotationW=1,Health=80},
                    Gate=new GateVisualState{Flags=1,Duration=2}};
                Buildings.Add(id,b);
                changes.Add(new Packet{Kind=MessageKind.BuildingSpawn,Building=b});
                ReportControl(id,0);
            }
            ReportControl(0,0);
        }

        void ReportControl(ulong id,byte flags)
        {
            ControlFlags[id]=flags;
            if(ControlFault=="maintenance-missing")return;
            changes.Add(new Packet{Kind=MessageKind.BuildingManagement,Management=new BuildingManagementRecord{
                Building=id,Flags=flags,Priority=id==0?new byte[]{1,2}:new byte[0]}});
        }

        public bool GateTarget(ulong id)
        {
            byte flags=Buildings[id].Gate.Flags;
            return (flags&4)==0?(flags&2)!=0:(flags&8)!=0;
        }

        public bool ControlOrder(CommandEnvelope c)
        {
            if(c.Operation!=Operation.ManageBuilding)return false;
            var a=c.Management.Action;
            return a==BuildingAction.Gate || a==BuildingAction.AllGates || a==BuildingAction.Repair ||
                a==BuildingAction.AutoRepair || a==BuildingAction.GlobalAutoRepair;
        }

        public CommandResult ExecuteControl(CommandEnvelope c)
        {
            var a=c.Management.Action;
            bool desired=c.Management.Value==1;
            if(a==BuildingAction.Repair)ChangeStock(!desired);
            int n=0;
            ulong[] ids=a==BuildingAction.AllGates?new ulong[]{151,152}:c.Management.Global?new ulong[]{0}:c.Targets;
            foreach(ulong id in ids)
            {
                if(a==BuildingAction.Gate || a==BuildingAction.AllGates)
                {
                    if(!SharedGate(id,Buildings[id].ObjectId))throw new Exception("order directed at non-team gate");
                    if(GateTarget(id)==desired)continue;
                    var b=Buildings[id];
                    b.Gate=new GateVisualState{Duration=2,Flags=(byte)((desired^(ControlFault=="maintenance-gate"))?13:7)};
                    changes.Add(new Packet{Kind=MessageKind.Building,Building=b});
                }
                else
                {
                    byte bit=(byte)(a==BuildingAction.AutoRepair?64:a==BuildingAction.GlobalAutoRepair?128:32);
                    byte old=ControlFlags[id];
                    if(((old&bit)!=0)==desired)continue;
                    ReportControl(id,(byte)(desired?old|bit:old&~bit));
                }
                ++n;
            }
            if(n==0)throw new Exception("duplicate control execution");
            ++ControlWrites;
            return new CommandResult{Code=ResultCode.Committed,Applied=c.Management.Global?1:n};
        }
    }

    static void MaintenancePlay(Driver[] d,CoopSession[] s,Action poll,string fault)
    {
        var h=d[0];
        var guest=d[1];
        foreach(var p in d)p.TownTest=true;
        h.SetupControls();
        Wait(()=>d.All(p=>p.Buildings.Count==3 && p.ControlFlags.Count==4),poll);
        const string gate="GateToggleCommand",all="GateAllOpenCloseCommand",repair="BuildingRepairCommand",
            auto="BuildingAutoRepairCommand",global="AutoRepairGlobalCommand";
        if(fault!="maintenance")
        {
            bool display=fault=="maintenance-clock" || fault=="maintenance-generation";
            if(display || fault=="maintenance-direction" || fault=="maintenance-marker" || fault=="maintenance-gone")
            {
                int side=display?1:0;
                var observer=d[side];
                observer.ControlFault=fault;
                guest.NextInput=guest.Input(fault=="maintenance-marker"?repair:gate,151);
                Abort(()=>Wait(()=>observer.Stopped>0,poll),observer,fault);
                var log=File.ReadAllText(s[side].TracePath);
                Check(log.Contains("building-readback-failed") && log.Contains("building-entity") &&
                    h.ControlWrites==(fault=="maintenance-gone"?0:1) &&
                    guest.LocalSteps==0 && observer.ReadingBuilding==0,"control entity readback "+fault);
                return;
            }
            h.ControlFault=fault;
            guest.NextInput=guest.Input(fault=="maintenance-gate"?gate:fault=="maintenance-global"?global:repair,151);
            Abort(()=>Wait(()=>h.Stopped>0,poll),h,fault);
            Check(guest.ControlFlags[0]==0 && guest.ControlFlags[151]==0 && guest.Stock[1]==50 && !guest.GateTarget(151) &&
                h.ControlWrites==1 && File.ReadAllText(s[0].TracePath).Contains("building-control-mismatch"),
                "no false control revision "+fault);
            return;
        }
        var ally=d[2];
        NoClick(guest,guest.Input(all,0,5),poll,"unknown gate parameter rejected");
        Click(guest,guest.Input(gate,153),poll,ResultCode.InvalidTarget);
        Click(h,h.Input(repair,153),poll,ResultCode.InvalidTarget);
        var old=ally.Input(gate,152);
        guest.NextInput=guest.Input(gate,151);
        ally.NextInput=ally.Input(gate,151);
        int a=guest.Results.Count,b=ally.Results.Count;
        Wait(()=>guest.Results.Count>a && ally.Results.Count>b && d.All(p=>p.GateTarget(151)),poll);
        Check(h.ControlWrites==1 && guest.Results[a].Code==ResultCode.Committed && ally.Results[b].Code==ResultCode.Committed,
            "simultaneous opening does not close a moving gate");
        NoClick(ally,old,poll,"stale gate UI cannot invert the new state");
        Click(h,h.Input(all,99999,30),poll);
        Wait(()=>d.All(p=>p.GateTarget(151) && p.GateTarget(152) && !p.GateTarget(153)),poll);
        Click(guest,guest.Input(all,0,31),poll);
        Wait(()=>d.All(p=>!p.GateTarget(151) && !p.GateTarget(152)),poll);
        Click(h,h.Input(gate,152),poll);
        Wait(()=>d.All(p=>p.GateTarget(152)),poll);
        Click(ally,ally.Input(gate,152),poll);
        Wait(()=>d.All(p=>!p.GateTarget(152)),poll);
        Check(h.ControlWrites==5 && d.All(p=>!p.GateTarget(153)),"either player controls own faction gates only");
        h.RepairCost=80;
        Click(guest,guest.Input(repair,151),poll,ResultCode.InsufficientResources);
        h.RepairCost=2;
        var first=guest.Input(repair,151);
        Click(guest,first,poll);
        Wait(()=>d.All(p=>p.Stock[1]==48 && p.ControlFlags[151]==32),poll);
        NoClick(guest,first,poll,"replayed repair cannot charge twice");
        Click(ally,ally.Input(repair,151),poll);
        Wait(()=>d.All(p=>p.Stock[1]==49 && p.ControlFlags[151]==0),poll);
        var both=h.Input(auto);
        both.Selection=new ulong[]{152,151};
        Click(h,both,poll);
        Wait(()=>d.All(p=>p.ControlFlags[151]==64 && p.ControlFlags[152]==64),poll);
        Click(guest,guest.Input(auto,152),poll);
        Wait(()=>d.All(p=>p.ControlFlags[151]==64 && p.ControlFlags[152]==0),poll);
        Click(ally,ally.Input(global,99999),poll);
        Wait(()=>d.All(p=>p.ControlFlags[0]==128),poll);
        Click(h,h.Input(global),poll);
        Wait(()=>d.All(p=>p.ControlFlags[0]==0),poll);
        Check(d.All(p=>p.BuildingReads>3 && p.ReadingBuilding==0),"both sides checked gate components");
        Check(h.ControlWrites==11 && d.All(p=>p.Paused && p.Stock[1]==49) &&
            d.Skip(1).All(p=>p.TownWrites==0 && p.LocalSteps==0),
            "paused repair, capped refund, multi-select and global auto-repair shared");
        foreach(var session in s)session.Dispose();
        Check(File.ReadAllText(s[0].TracePath).Contains("gate-publish") &&
            File.ReadAllText(s[1].TracePath).Contains("gate-apply") &&
            File.ReadAllText(s[2].TracePath).Contains("management-apply"),"both sides log building controls");
    }
}
