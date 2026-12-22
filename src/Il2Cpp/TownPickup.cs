using System;
using System.Collections.Generic;
using DnoCoop.Core;

namespace DnoCoop.Il2Cpp
{
    internal sealed partial class TownSession
    {
        readonly Dictionary<ulong,PickableRecord> drops=new Dictionary<ulong,PickableRecord>();

        bool GroundItem(ulong id)
        {
            ulong token;
            PickableRecord item;
            return drops.TryGetValue(id,out item) && !item.NonResource &&
                tokens.TryGetValue(id,out token) && token!=0 && world.PickableToken(id,item.ObjectId)==token;
        }

        void ValidateDrop(Packet packet,HashSet<ulong> seen)
        {
            if(packet.Kind==MessageKind.PickableDelete)
            {
                Require(seen.Add(packet.Id) && drops.Remove(packet.Id));
                tokens.Remove(packet.Id);
                return;
            }
            var item=packet.Pickable;
            item.Validate();
            Require(seen.Add(item.Id) && world.KnownPickable(item.ObjectId,item.Kind));
            PickableRecord previous;
            if(drops.TryGetValue(item.Id,out previous))
                Require(item.ObjectId==previous.ObjectId && item.Kind==previous.Kind &&
                    item.HostTime>=previous.HostTime && item.Children.Length==previous.Children.Length &&
                    item.NonResource==previous.NonResource && item.ResourceType==previous.ResourceType);
            else
                Require(drops.Count<PickableRecord.MaxObjects && reserved.Count<700000 && reserved.Add(item.Id));
            drops[item.Id]=item;
        }

        void VerifyDrop(Packet packet)
        {
            bool removed=packet.Kind==MessageKind.PickableDelete;
            ulong id=removed?packet.Id:packet.Pickable.Id;
            if(removed)Require(world.PickableToken(id,0)==0);
            else
            {
                ulong token=world.PickableToken(id,packet.Pickable.ObjectId),old;
                Require(token!=0);
                if(tokens.TryGetValue(id,out old))Require(old==token);
                else
                {
                    units.BindTownToken(token,id);
                    tokens.Add(id,token);
                }
            }
            if(trace.Sample(11))trace.Event(host?"drop-publish":"drop-apply",new {id,removed,version=Version(packet)});
        }

        CommandEnvelope PickupInput(CommandEnvelope order,NativeInput input)
        {
            if(!input.Pickable || !GroundItem(input.Target) || order.Targets==null || order.Targets.Length==0)return null;
            foreach(ulong id in order.Targets)if(!units.Live(id,false))return null;
            order.Operation=Operation.Pickup;
            order.Target=input.Target;
            order.Mode=input.Mode();
            return order;
        }

        CommandResult Pickup(CommandEnvelope order,byte slot)
        {
            if(!GroundItem(order.Target))return Reject(ResultCode.InvalidTarget);
            ulong token=tokens[order.Target];
            if(world.PickupPending(order.Target,token))return Reject(ResultCode.StaleOrder);
            foreach(ulong id in order.Targets)if(!units.Live(id,false))return Reject(ResultCode.InvalidTarget);
            // Only queue the original pickup order here, without a reward.
            // A later host collection publishes removal and stock together.
            var result=native.Settle(order,slot,false,false);
            if(result.Code!=ResultCode.Committed)return result;
            if(result.Applied>order.Targets.Length || !GroundItem(order.Target) ||
                !world.PickupPending(order.Target,token))
                throw new InvalidOperationException("Pickup queue mismatch");
            if(trace.Sample(11))trace.Event("pickup-queue",new {slot,order.Sequence,order.Target,
                count=result.Applied,mode=(int)order.Mode,revision});
            return result;
        }
    }
}
