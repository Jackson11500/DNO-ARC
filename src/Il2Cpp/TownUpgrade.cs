using System;
using System.Collections.Generic;
using DnoCoop.Core;
using N=DnoCoop.Il2Cpp.Native;
using P=System.IntPtr;

namespace DnoCoop.Il2Cpp
{
    internal sealed partial class NativeBattle
    {
        const string InUpgrade="Components.RawComponents.InUpgrade",
            UpgradeOverride="Components.RawComponents.OverrideNextLevel";

        void VerifyUpgrade(P m,P e,bool active,int next)
        {
            CheckBuilding(host && buildingComponents.Has(m,e,InUpgrade)==active &&
                buildingComponents.Has(m,e,UpgradeOverride)==(next!=0));
            if(next==0)return;
            using(var debug=new N.Ref(N.ExactObject(N.ValueCall(m,"get_Debug"),N.Class(Debug))))
            using(var box=buildingComponents.Read(debug.Value,e,UpgradeOverride,"Building entity mismatch"))
            using(var key=Field(box.Value,"objectId",BuildingId))
                CheckBuilding(N.Int(N.ExactObject(N.Field(key.Value,"value"),N.Class("System.Int32")))==next);
        }
    }

    internal sealed partial class TownSession
    {
        internal const byte Upgrading=2;
        readonly HashSet<ulong> stageChanges=new HashSet<ulong>();
        readonly Dictionary<ulong,ulong> upgradeChanges=new Dictionary<ulong,ulong>();

        static bool UpgradeAction(BuildingAction action)
        {
            return action==BuildingAction.Upgrade || action==BuildingAction.CancelUpgrade;
        }

        // A progress sample or another building changing must not make a
        // valid cancel stale. A cancel/restart or recipe change must.
        void UpgradeStage(ulong id,byte flags,ulong next)
        {
            byte previous;
            bool known=buildingFlags.TryGetValue(id,out previous);
            if(((previous^flags)&Upgrading)!=0)stageChanges.Add(id);
            if(!known || ((previous^flags)&(1|Upgrading))!=0)
                upgradeChanges[id]=next;
        }

        void VerifyUpgradeChanges(ulong next)
        {
            foreach(ulong id in stageChanges)
            {
                BuildingManagementRecord state;
                if(!management.TryGetValue(id,out state))throw new InvalidOperationException("Upgrade settlement mismatch");
                if(host && state.Version!=next)CheckControl(id,false,next);
            }
        }

        void TraceUpgrades()
        {
            foreach(ulong id in stageChanges)
            {
                if(!trace.Sample(17))return;
                trace.Event(host?"upgrade-publish":"upgrade-apply",new {revision,id,
                    upgrading=(buildingFlags[id]&Upgrading)!=0});
            }
        }

        void UpgradeRecipe(BuildingManagementRecord state,ulong next)
        {
            if(state.Building==0)return;
            BuildingManagementRecord old;
            if(!management.TryGetValue(state.Building,out old) || old.OverrideNextLevel!=state.OverrideNextLevel)
                upgradeChanges[state.Building]=next;
        }

        CommandEnvelope UpgradeInput(NativeInput input,CommandEnvelope order,bool cancel)
        {
            if(input.Target!=0 || input.Preview!=null || input.Formation!=null || input.TownRevision!=revision ||
                revision==0 || revision>int.MaxValue || order.Targets.Length==0 || order.Targets.Length>24)return null;
            foreach(ulong id in order.Targets)
            {
                if(!Live(id) || !management.ContainsKey(id) || (buildingFlags[id]&1)!=0 ||
                    ((buildingFlags[id]&Upgrading)!=0)!=cancel)return null;
            }
            order.Operation=Operation.ManageBuilding;
            order.Management=new BuildingManagementRequest{Value=(int)revision,
                Action=cancel?BuildingAction.CancelUpgrade:BuildingAction.Upgrade};
            order.Management.Validate(order.Targets.Length);
            return order;
        }

        CommandResult UpgradeOrder(CommandEnvelope order,byte slot)
        {
            bool cancel=order.Management.Action==BuildingAction.CancelUpgrade;
            int shown=order.Management.Value;
            if(shown<=0 || (ulong)shown>revision)return Reject(ResultCode.StaleOrder);
            foreach(ulong id in order.Targets)
            {
                BuildingManagementRecord state;
                if(!Live(id) || !management.TryGetValue(id,out state))return Reject(ResultCode.InvalidTarget);
                if((ulong)shown<upgradeChanges[id] || ((buildingFlags[id]&Upgrading)!=0)!=cancel)
                    return Reject(ResultCode.StaleOrder);
                if((buildingFlags[id]&1)!=0 ||
                    !CheckControl(id,false,revision))return Reject(ResultCode.InvalidTarget);
                if(!cancel && state.OverrideNextLevel!=0 &&
                    (!world.KnownBuilding(state.OverrideNextLevel) || state.OverrideNextLevel==buildings[id]))
                    return Reject(ResultCode.InvalidTarget);
            }
            // Value names the displayed revision. Only the original building's
            // NextLevelBase / OverrideNextLevel can choose the actual recipe.
            var result=native.Settle(order,slot,cancel,true);
            if(result.Code!=ResultCode.Committed)return result;
            if(result.Applied!=order.Targets.Length || result.Created.Length!=0 || result.BuildItems.Length!=0)
                throw new InvalidOperationException("Upgrade settlement mismatch");
            Publish(false,order,slot);
            if(trace.Sample(17))trace.Event("upgrade-commit",new {revision,slot,order.Sequence,cancel,shown,result.Applied});
            return result;
        }

        static void UpgradeSettlement(CommandEnvelope order,Packet[] updates)
        {
            bool start=order.Management.Action==BuildingAction.Upgrade;
            var pending=new HashSet<ulong>(order.Targets);
            var pendingManagement=new HashSet<ulong>(order.Targets);
            foreach(var p in updates)
            {
                if(p.Kind==MessageKind.BuildingManagement)pendingManagement.Remove(p.Management.Building);
                if(p.Kind!=MessageKind.Building || !pending.Remove(p.Building.State.Id))continue;
                if((p.Building.Flags&1)!=0 || ((p.Building.Flags&Upgrading)!=0)!=start)
                    throw new InvalidOperationException("Upgrade settlement mismatch");
            }
            if(pending.Count!=0 || pendingManagement.Count!=0)
                throw new InvalidOperationException("Upgrade settlement mismatch");
        }
    }
}
