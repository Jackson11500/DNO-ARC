using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DnoCoop.Core;
using DnoCoop.Il2Cpp;
using P=System.IntPtr;

static partial class TestCoopSession
{
    internal sealed partial class Driver
    {
        public readonly Dictionary<ulong,byte> ControlFlags=new Dictionary<ulong,byte>();
        public int ControlWrites,RepairCost=2;
        public string ControlFault;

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
        Check(h.ControlWrites==11 && d.All(p=>p.Paused && p.Stock[1]==49) &&
            d.Skip(1).All(p=>p.TownWrites==0 && p.LocalSteps==0),
            "paused repair, capped refund, multi-select and global auto-repair shared");
        foreach(var session in s)session.Dispose();
        Check(File.ReadAllText(s[0].TracePath).Contains("gate-publish") &&
            File.ReadAllText(s[1].TracePath).Contains("gate-apply") &&
            File.ReadAllText(s[2].TracePath).Contains("management-apply"),"both sides log building controls");
    }
}
