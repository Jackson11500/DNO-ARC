using System;
using System.Collections.Generic;
using DnoCoop.Core;

namespace DnoCoop.Il2Cpp
{
    internal sealed partial class TownSession
    {
        Dictionary<ulong,GarrisonTower> towers=new Dictionary<ulong,GarrisonTower>();
        Dictionary<ulong,GarrisonUnit> placements=new Dictionary<ulong,GarrisonUnit>();
        ulong garrisonVersion;

        void VerifyGarrison(ulong next)
        {
            if(!host || garrisonVersion!=next)return;
            ulong building=0,actor=0;
            var holders=new Dictionary<ulong,ulong>();
            var seen=new HashSet<ulong>();
            try
            {
                foreach(var tower in towers.Values)
                {
                    building=tower.Id;
                    ulong token=units.TowerHolder(world,tower,tokens[building]);
                    if(units.LocalId(token)!=0 || !seen.Add(token))
                        throw new InvalidOperationException("Tower entity mismatch");
                    holders.Add(building,token);
                }
                foreach(var unit in placements.Values)
                {
                    actor=unit.Id;
                    building=unit.Tower;
                    units.VerifyOccupant(unit,building==0?0:holders[building]);
                }
            }
            catch
            {
                trace.Event("tower-readback-failed",new {revision=next,building,actor,checkedTowers=holders.Count});
                throw;
            }
            if(trace.Sample(22))trace.Event("tower-verified",new {revision=next,count=holders.Count,units=placements.Count});
        }

        // Apply an entire garrison frame only after validating both directions
        // of each link. A missing tower or a changed seat cannot be guessed.
        void ValidateGarrison(Packet[] changes,ulong next)
        {
            GarrisonFrame frame=null;
            var assembler=new GarrisonAssembler();
            int index=0;
            foreach(var p in changes)
            {
                if(p.Kind!=MessageKind.Garrison)continue;
                Require(frame==null && p.Garrison.Index==index++);
                frame=assembler.Add(p.Garrison);
            }
            Require(!assembler.Pending);
            if(frame==null)
            {
                foreach(ulong id in towers.Keys)Require(buildings.ContainsKey(id));
                return;
            }
            Require(frame.Version==next && frame.Baseline);
            var nextTowers=new Dictionary<ulong,GarrisonTower>();
            var nextUnits=new Dictionary<ulong,GarrisonUnit>();
            var seats=new HashSet<ulong>();
            foreach(var tower in frame.Towers)
            {
                Require(buildings.ContainsKey(tower.Id));
                nextTowers.Add(tower.Id,tower);
            }
            foreach(var unit in frame.Units)
            {
                Require(units.Live(unit.Id,false));
                nextUnits.Add(unit.Id,unit);
                if(unit.Approach!=0)Require(nextTowers.ContainsKey(unit.Approach));
                if(unit.Tower==0)continue;
                GarrisonTower tower;
                Require(nextTowers.TryGetValue(unit.Tower,out tower) && unit.Slot<tower.Slots.Length &&
                    tower.Slots[unit.Slot].Unit==unit.Id);
            }
            foreach(var tower in frame.Towers)
                for(int i=0;i<tower.Slots.Length;i++)
                {
                    ulong id=tower.Slots[i].Unit;
                    if(id==0)continue;
                    GarrisonUnit unit;
                    Require(seats.Add(id) && nextUnits.TryGetValue(id,out unit) &&
                        unit.Tower==tower.Id && unit.Slot==i);
                }
            towers=nextTowers;
            placements=nextUnits;
            garrisonVersion=next;
            if(trace.Sample(3))trace.Event("tower-frame",new { next, towers=towers.Count,
                occupied=seats.Count, units=placements.Count });
        }

        // H and directed healing can originate from either the tower panel
        // or an army selection. Freeze occupants before a later seat change.
        CommandEnvelope ArmySelection(CommandEnvelope order,ulong displayed)
        {
            var actors=new HashSet<ulong>();
            foreach(ulong id in order.Targets)
            {
                GarrisonTower tower;
                if(towers.TryGetValue(id,out tower))
                {
                    if(displayed!=revision || !Live(id) || (buildingFlags[id]&1)!=0)return null;
                    foreach(var seat in tower.Slots)
                        if(seat.Unit!=0 && units.Live(seat.Unit,false))actors.Add(seat.Unit);
                }
                else if(units.Live(id,false))actors.Add(id);
                if(actors.Count>DefensePreferenceRecord.MaxEntities)return null;
            }
            if(actors.Count==0)return null;
            order.Targets=new ulong[actors.Count];
            actors.CopyTo(order.Targets);
            Array.Sort(order.Targets);
            return order;
        }

        CommandResult Garrison(CommandEnvelope order,byte slot)
        {
            bool swap=order.Operation==Operation.SwapTowerSlots;
            ulong tower=swap?order.Targets[0]:order.Target;
            if(swap || order.Operation==Operation.EnterTower)
            {
                if(!Live(tower) || (buildingFlags[tower]&1)!=0 || !towers.ContainsKey(tower))
                    return Reject(ResultCode.InvalidTarget);
            }
            if(swap)
            {
                var request=order.TowerSwap;
                var slots=towers[tower].Slots;
                if(request.First>=slots.Length || request.Second>=slots.Length ||
                    !request.Matches(slots[request.First].Unit,slots[request.Second].Unit))
                    return Reject(ResultCode.StaleOrder);
                if((request.FirstUnit!=0 && !units.Live(request.FirstUnit,false)) ||
                    (request.SecondUnit!=0 && !units.Live(request.SecondUnit,false)))
                    return Reject(ResultCode.InvalidTarget);
            }
            else
            {
                if(!units.ValidTargets(order))return Reject(ResultCode.InvalidTarget);
                foreach(ulong id in order.Targets)
                {
                    GarrisonUnit before;
                    bool known=placements.TryGetValue(id,out before);
                    if(order.Operation==Operation.EnterTower)
                    {
                        if(known && (before.Tower==tower || before.Approach==tower))return Reject(ResultCode.StaleOrder);
                    }
                    else if(!known || before.Tower==0 || !Live(before.Tower))return Reject(ResultCode.StaleOrder);
                }
            }
            var result=native.Settle(order,slot,false,false);
            if(result.Code!=ResultCode.Committed)return result;
            Publish(false);
            Require(garrisonVersion==revision);
            if(swap)
            {
                var after=towers[tower].Slots;
                var request=order.TowerSwap;
                Require(request.First<after.Length && request.Second<after.Length &&
                    request.Matches(after[request.Second].Unit,after[request.First].Unit));
            }
            else foreach(var id in order.Targets)
            {
                GarrisonUnit after;
                bool present=placements.TryGetValue(id,out after);
                if(order.Operation==Operation.EnterTower)Require(present && (after.Tower==tower || after.Approach==tower));
                else Require(!present || (after.Tower==0 && after.Approach==0));
            }
            return result;
        }
    }
}
