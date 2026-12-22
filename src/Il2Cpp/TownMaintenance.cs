using System;
using System.Collections.Generic;
using DnoCoop.Core;
using N=DnoCoop.Il2Cpp.Native;

namespace DnoCoop.Il2Cpp
{
    internal sealed partial class NativeTown
    {
        internal static bool GlobalRepair()
        {
            using(var common=new N.Ref(N.ExactObject(N.StaticField(GameState,"CommonState"),
                N.Class("Systems.GameStateSystems.CommonState"))))
                return N.Bool(N.ExactObject(N.Field(common.Value,"globalAutoRepairOn"),N.Class("System.Boolean")));
        }
    }

    internal sealed partial class TownSession
    {
        // IL2CPP presentation contract. The occupied state and the target
        // of an opening/closing animation are different values.
        internal const byte GatePresent=1,GateOpened=2,GateMoving=4,GateOpening=8;
        internal const byte RepairOn=32,AutoRepairOn=64,GlobalRepairOn=128;
        const string GateEnum="Utility.EnumsStorage.GateParameterType";
        readonly Dictionary<ulong,GateVisualState> gates=new Dictionary<ulong,GateVisualState>();

        static bool GateDesired(GateVisualState gate)
        {
            return (gate.Flags&GateMoving)!=0 ? (gate.Flags&GateOpening)!=0 : (gate.Flags&GateOpened)!=0;
        }

        static bool MaintenanceAction(BuildingAction action)
        {
            return action==BuildingAction.Gate || action==BuildingAction.AllGates ||
                action==BuildingAction.Repair || action==BuildingAction.AutoRepair ||
                action==BuildingAction.GlobalAutoRepair;
        }

        static byte RepairFlag(BuildingAction action)
        {
            return action==BuildingAction.Repair?RepairOn:action==BuildingAction.AutoRepair?AutoRepairOn:GlobalRepairOn;
        }

        bool CurrentSetting(BuildingAction action,ulong id,out bool value)
        {
            value=false;
            if(id!=0 && (!Live(id) || (buildingFlags[id]&1)!=0))return false;
            if(action==BuildingAction.Gate || action==BuildingAction.AllGates)
            {
                GateVisualState gate;
                if(!gates.TryGetValue(id,out gate))return false;
                value=GateDesired(gate);
                return true;
            }
            BuildingManagementRecord state;
            if(!management.TryGetValue(id,out state))return false;
            value=(state.Flags&RepairFlag(action))!=0;
            return true;
        }

        // Freeze the local intent, not a toggle. Two teammates looking at
        // the same closed gate must issue the same request.
        CommandEnvelope MaintenanceInput(NativeInput input,CommandEnvelope order,BuildingAction action)
        {
            if(input.TownRevision!=revision || input.Target!=0 || input.Preview!=null || input.Formation!=null)
                return null;
            var request=new BuildingManagementRequest{Action=action};
            if(request.Global)order.Targets=new ulong[0];
            if(action==BuildingAction.AllGates)
            {
                int arg=input.Argument();
                if(arg==N.EnumInt(GateEnum,"Open"))request.Value=1;
                else if(arg!=N.EnumInt(GateEnum,"Close"))return null;
            }
            else
            {
                var targets=request.Global?new ulong[]{0}:order.Targets;
                if(targets.Length==0 || targets.Length>24)return null;
                bool all=true;
                foreach(ulong id in targets)
                {
                    bool enabled;
                    if(!CurrentSetting(action,id,out enabled))return null;
                    all&=enabled;
                }
                request.Value=all?0:1;
            }
            request.Validate(order.Targets.Length);
            order.Operation=Operation.ManageBuilding;
            order.Management=request;
            return order;
        }

        CommandResult MaintenanceOrder(CommandEnvelope order,byte slot)
        {
            var request=order.Management;
            var action=request.Action;
            var changed=new HashSet<ulong>();
            bool gate=action==BuildingAction.Gate || action==BuildingAction.AllGates;
            bool wanted=request.Value==1;
            if(action==BuildingAction.AllGates)
            {
                foreach(ulong id in gates.Keys)
                {
                    if((buildingFlags[id]&1)!=0 || !world.SharedGate(id,buildings[id]))continue;
                    bool current;
                    if(!CurrentSetting(action,id,out current))return Reject(ResultCode.InvalidTarget);
                    if(current!=wanted)changed.Add(id);
                }
            }
            else
            {
                foreach(ulong id in request.Global?new ulong[]{0}:order.Targets)
                {
                    bool current;
                    if(!CurrentSetting(action,id,out current) || gate && !world.SharedGate(id,buildings[id]))
                        return Reject(ResultCode.InvalidTarget);
                    if(current!=wanted)changed.Add(id);
                }
            }
            // Only immediate, effective amounts are quoted. Later repair
            // work and material consumption stay in the native simulation.
            bool priced=action==BuildingAction.Repair;
            var result=native.Settle(order,slot,priced && !wanted,priced,changed.Count==0);
            if(result.Code!=ResultCode.Committed)return result;
            if(changed.Count!=0)
            {
                if(result.Applied!=(request.Global?1:changed.Count))
                    throw new InvalidOperationException("Building control mismatch");
                Publish(false,order,slot,changed);
            }
            if(trace.Sample(16))trace.Event("building-control",new {revision,slot,order.Sequence,
                action=(int)action,wanted,changed=changed.Count});
            return result;
        }

        void ControlTrace(Packet[] changes)
        {
            foreach(var p in changes)
            {
                if(p.Kind==MessageKind.BuildingManagement)
                {
                    if(!trace.Sample(16))return;
                    trace.Event(host?"management-publish":"management-apply",new {revision,p.Management.Building,p.Management.Flags});
                }
                else if((p.Kind==MessageKind.BuildingSpawn || p.Kind==MessageKind.Building) &&
                    (p.Building.Gate.Flags&GatePresent)!=0)
                {
                    if(!trace.Sample(16))return;
                    trace.Event(host?"gate-publish":"gate-apply",new {revision,p.Building.State.Id,p.Building.Gate.Flags,
                        target=GateDesired(p.Building.Gate)});
                }
            }
        }

        static void MaintenanceSettlement(CommandEnvelope order,Packet[] updates,HashSet<ulong> changed)
        {
            var action=order.Management.Action;
            bool gate=action==BuildingAction.Gate || action==BuildingAction.AllGates;
            var pending=new HashSet<ulong>(changed);
            foreach(var p in updates)
            {
                bool actual;
                if(gate)
                {
                    if(p.Kind!=MessageKind.Building || !pending.Remove(p.Building.State.Id))continue;
                    if((p.Building.Gate.Flags&GatePresent)==0)throw new InvalidOperationException("Building control mismatch");
                    actual=GateDesired(p.Building.Gate);
                }
                else
                {
                    if(p.Kind!=MessageKind.BuildingManagement || !pending.Remove(p.Management.Building))continue;
                    actual=(p.Management.Flags&RepairFlag(action))!=0;
                }
                if(actual!=(order.Management.Value==1))throw new InvalidOperationException("Building control mismatch");
            }
            if(pending.Count!=0)throw new InvalidOperationException("Building control mismatch");
        }
    }
}
