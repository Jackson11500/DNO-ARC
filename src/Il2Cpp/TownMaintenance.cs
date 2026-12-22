using System;
using System.Collections.Generic;
using DnoCoop.Core;
using N=DnoCoop.Il2Cpp.Native;
using P=System.IntPtr;

namespace DnoCoop.Il2Cpp
{
    internal sealed partial class BattleUnits
    {
        internal bool VerifyBuilding(ITownWorld map,ulong id,int prefab,ulong token,
            GateVisualState? gate,BuildingManagementRecord flags,bool upgrading,StateRecord? site=null)
        {
            return battle.VerifyBuilding(map,id,prefab,token,gate,flags,upgrading,site);
        }
    }

    internal sealed partial class NativeBattle
    {
        const string BuildingBase="Components.BuildingBase", BuildingId="Door407.DOTS.Core.Runtime.Components.ObjectId",
            GateState="Components.GateState", Motion="Components.RawComponents.OpenCloseGateProcess",
            Repair="Components.RawComponents.InRepair", Automatic="Components.RawComponents.AutoRepair";
        NativeComponents buildingComponents;

        static void CheckBuilding(bool valid)
        {
            if(!valid)throw new InvalidOperationException("Building entity mismatch");
        }

        static bool ReadSwitch(P data,string field)
        {
            return N.Bool(N.ExactObject(N.Field(data,field),N.Class("System.Boolean")));
        }

        void VerifyGate(P m,P debug,P e,GateVisualState gate)
        {
            const string failure="Building entity mismatch";
            CheckBuilding(buildingComponents.Has(m,e,GateState));
            using(var state=buildingComponents.Read(debug,e,GateState,failure))
                CheckBuilding(ReadSwitch(state.Value,"opened")==((gate.Flags&TownSession.GateOpened)!=0));
            bool moving=buildingComponents.Has(m,e,Motion);
            CheckBuilding(moving==((gate.Flags&TownSession.GateMoving)!=0));
            if(moving)
            using(var process=buildingComponents.Read(debug,e,Motion,failure))
                CheckBuilding(ReadSwitch(process.Value,"toOpen")==((gate.Flags&TownSession.GateOpening)!=0) &&
                    Read(process.Value,"time")==gate.ProcessTime);
        }

        // A peer can display an animation process while the gate system
        // remains disabled. Repair work tags are only read on the authority.
        internal bool VerifyBuilding(ITownWorld map,ulong id,int prefab,ulong token,
            GateVisualState? gate,BuildingManagementRecord flags,bool upgrading,StateRecord? site=null)
        {
            check();
            CheckBuilding(!disposed && token!=0 && id!=0);
            if(buildingComponents==null)
            {
                CheckBuilding(N.FieldShape(GateState,"opened")=="System.Boolean" &&
                    N.FieldShape(Motion,"toOpen")=="System.Boolean" && N.FieldShape(Motion,"time")=="System.Single");
                var names=new List<string>{BuildingBase,BuildingId,Prefab,Parent,GateState,Motion,Transform};
                if(host)names.AddRange(new[]{Enemy,Repair,Automatic,InUpgrade,UpgradeOverride});
                buildingComponents=new NativeComponents(names);
            }
            P owner=currentWorld();
            using(var manager=new N.Ref(N.ExactObject(N.Call(owner,"get_EntityManager"),N.Class(Manager))))
            {
                P m=manager.Value;
                int version=N.Int(N.ValueCall(m,"get_Version"));
                using(var copy=map.ReadBuildingEntity(id,token))
                {
                    CheckBuilding(copy!=null);
                    P e=N.ExactObject(copy.Value,N.Class(Entity));
                    Action current=delegate {
                        check();
                        CheckBuilding(!disposed && currentWorld()==owner && map.BuildingToken(id,prefab)==token &&
                            N.Static("Unity.Entities.World","get_DefaultGameObjectInjectionWorld")==owner &&
                            N.ValueCall(m,"get_World")==owner && N.Int(N.ValueCall(m,"get_Version"))==version &&
                            N.ReadUInt64(N.Field(e,"m_RawData"))==token &&
                            N.Bool(N.ValueCall(m,"Exists",N.Unbox(e))));
                    };
                    current();
                    CheckBuilding(buildingComponents.Has(m,e,BuildingBase) && buildingComponents.Has(m,e,BuildingId) &&
                        !buildingComponents.Has(m,e,Prefab) && !buildingComponents.Has(m,e,Parent));
                    using(var debug=new N.Ref(N.ExactObject(N.ValueCall(m,"get_Debug"),N.Class(Debug))))
                    using(var identity=buildingComponents.Read(debug.Value,e,BuildingId,"Building entity mismatch"))
                    {
                        CheckBuilding(N.Int(N.ExactObject(N.Field(identity.Value,"value"),N.Class("System.Int32")))==prefab);
                        if(gate.HasValue)VerifyGate(m,debug.Value,e,gate.Value);
                        if(site.HasValue)
                        {
                            StateRecord state=site.Value;
                            CheckBuilding(state.Id==id && buildingComponents.Has(m,e,Transform));
                            using(var transform=buildingComponents.Read(debug.Value,e,Transform,"Building entity mismatch"))
                            using(var pos=Field(transform.Value,"Position",Vector))
                                CheckBuilding(Read(pos.Value,"x")==state.X && Read(pos.Value,"y")==state.Y &&
                                    Read(pos.Value,"z")==state.Z);
                        }
                    }
                    if(host && flags!=null)
                        CheckBuilding(flags.Building==id &&
                            buildingComponents.Has(m,e,Repair)==((flags.Flags&TownSession.RepairOn)!=0) &&
                            buildingComponents.Has(m,e,Automatic)==((flags.Flags&TownSession.AutoRepairOn)!=0));
                    if(host && flags!=null)VerifyUpgrade(m,e,upgrading,flags.OverrideNextLevel);
                    bool team=host && !buildingComponents.Has(m,e,Enemy);
                    current();
                    return team;
                }
            }
        }
    }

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

        bool CheckControl(ulong id,bool gate,ulong version)
        {
            try
            {
                StateRecord site;
                return units.VerifyBuilding(world,id,buildings[id],tokens[id],
                    gate?(GateVisualState?)gates[id]:null,gate?null:management[id],(buildingFlags[id]&Upgrading)!=0,
                    upgradeSites.TryGetValue(id,out site)?(StateRecord?)site:null);
            }
            catch
            {
                trace.Event("building-readback-failed",new {revision=version,id,gate});
                throw;
            }
        }

        void VerifyControls(Packet[] changes,ulong version)
        {
            foreach(var p in changes)
            {
                if((p.Kind==MessageKind.Building || p.Kind==MessageKind.BuildingSpawn) &&
                    (p.Building.Gate.Flags&GatePresent)!=0)CheckControl(p.Building.State.Id,true,version);
                else if(host && p.Kind==MessageKind.BuildingManagement && p.Management.Building!=0)
                    CheckControl(p.Management.Building,false,version);
            }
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
                    if((buildingFlags[id]&1)!=0 || !CheckControl(id,true,revision))continue;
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
                    if(!CurrentSetting(action,id,out current) || id!=0 && !CheckControl(id,gate,revision))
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
