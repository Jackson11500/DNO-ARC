using System;
using System.Collections.Generic;
using System.IO;
using DnoCoop.Core;
using P=System.IntPtr;
using N=DnoCoop.Il2Cpp.Native;

namespace DnoCoop.Il2Cpp
{
    // Both tokens are local full generations and never travel over the wire.
    internal struct BuildingReplacement
    {
        internal EntityReplacement Change;
        internal StateRecord Destination;
        internal ulong PreviousToken,CurrentToken;
    }

    // All callbacks run on the fenced owner. Resolve the original, locally
    // unlocked recipe, snapped footprint, ownership, limits and actual price
    // in QuoteTown. Only ExecuteTown may mutate the authoritative simulation.
    internal interface ITownWorld
    {
        Native.Ref ReadStock(int index);
        int FreePeople { get; }
        bool TownChanged { get; }
        // Includes farm fields. A zero prefab asks if any binding survives deletion.
        ulong BuildingToken(ulong id,int prefab);
        // Read both values from the local recipe. Non-farms return two zeros.
        int FarmFieldPrefab(int building,out int count);
        ulong ResourceToken(ulong id);
        // A zero prefab asks whether any binding still exists after removal.
        ulong PickableToken(ulong id,int prefab);
        bool KnownPickable(int prefab,byte kind);
        // Resolve the local display catalog and the exact generation of a
        // spell object. Zero prefab queries a just-retired local binding.
        bool KnownSpellVisual(int prefab,int projectileSource,bool alternate,bool ray);
        ulong SpellVisualToken(ulong id,int prefab);
        Native.Ref ReadRayEntity(ulong id,ulong token);
        bool PickupPending(ulong id,ulong token);
        bool KnownBuilding(int prefab);
        int DefaultUpgrade(int prefab);
        // Keep local selection and groups only. Do not redirect existing
        // orders, copy simulation components or select an unselected object.
        bool RemapBuildingViews(BuildingReplacement[] changes);
        bool IsSection(int prefab);
        bool CanLinkWalls(int a,int b);
        bool KnownWallVisual(int prefab);
        ulong WallModelToken(ulong model);
        // Copy the local renderer state, or null once the last link is gone.
        WallVisualRecord ReadWallVisual(ulong model);
        Native.Ref ReadBuildingEntity(ulong id,ulong token);
        ResultCode QuoteTown(CommandEnvelope order,byte player,out Native.Ref price);
        CommandResult ExecuteTown(CommandEnvelope order,byte player);
        IEnumerable<Packet> CaptureTown(bool initial,ulong version);
        void PresentTown(Packet[] changes,ResourcesRecord totals);
    }

    internal sealed partial class NativeTown
    {
        const string Raw="Components.RawComponents.", Price="Components.Structs.PriceBaseData";
        static readonly string[] Names={"Food","Wood","Stone","Iron","Money","Souls"};
        static readonly string[] Costs={"foodPrice","woodPrice","stonePrice","ironPrice","moneyPrice","soulsPrice"};
        static readonly string[] Other={"bonesPrice","spiritPrice","allowancePrice","spreaderPrice","deathMetalPrice"};
        readonly ITownWorld world;
        readonly Action check;

        internal NativeTown(ITownWorld world,Action check)
        {
            this.world=world;
            this.check=check;
            foreach(var name in Names)
                N.ExactMethod(N.Class(Raw+"Current"+name),"CurrentAmount",false,"System.Int32");
        }

        static int Integer(P value,string name)
        {
            return N.Int(N.ExactObject(N.Field(value,name),N.Class("System.Int32")));
        }

        // Keep both native representations plus the daily counters. Do not
        // derive current stock by summing changes, or trust a peer's balances.
        internal ResourcesRecord Stock(ulong version,int[] available)
        {
            check();
            var result=new ResourcesRecord{Version=version};
            for(int i=0;i<Names.Length;i++)
            using(var copy=world.ReadStock(i))
            {
                if(copy==null)throw new InvalidOperationException("Missing native stock");
                P raw=N.ExactObject(copy.Value,N.Class(Raw+"Current"+Names[i]));
                using(var box=new N.Ref(N.ExactObject(N.Field(raw,"valueContainer"),N.Class(Raw+"CurrentResources"))))
                {
                    int n=4*i;
                    result.Values[n]=Integer(raw,"value");
                    result.Values[n+1]=Integer(box.Value,"value");
                    result.Values[n+2]=Integer(box.Value,"dailyIncrease");
                    result.Values[n+3]=Integer(box.Value,"dailyDecrease");
                }
                if(available!=null)
                    available[i]=N.Int(N.ExactObject(N.ValueCall(raw,"CurrentAmount"),N.Class("System.Int32")));
            }
            check();
            return result;
        }

        static CommandResult Refuse(ResultCode code)
        {
            if(code==ResultCode.Committed || code==ResultCode.Partial)
                throw new InvalidOperationException("Invalid town refusal");
            return new CommandResult { Code=code };
        }

        // Native settlement has exactly one outcome. Partial belongs to the
        // outer command, never to an individual purchase or ticket refund.
        internal OrderResult SettleTraining(CommandEnvelope batch,byte slot,ulong id,ulong ticket)
        {
            bool refund=batch.Operation==Operation.CancelTraining;
            var single=new CommandEnvelope { Epoch=batch.Epoch, Sequence=batch.Sequence, Operation=batch.Operation,
                Targets=new[]{id}, Training=new TrainingRequest{Recipe=batch.Training.Recipe,Count=1,Ticket=ticket} };
            single.Training.Validate(single.Operation,1);
            var result=Settle(single,slot,refund,true);
            bool paid=result.Code==ResultCode.Committed;
            if((byte)result.Code>=(byte)ResultCode.Partial || result.Applied!=(paid?1:0) ||
                result.Created.Length!=0 || result.BuildItems.Length!=0 || result.Orders.Length>1)
                throw new InvalidOperationException("Ambiguous single training settlement");
            if(result.Orders.Length==1)
            {
                var item=result.Orders[0];
                if(item.Building!=id || item.Code!=result.Code ||
                    (refund?item.Ticket!=ticket:(item.Ticket!=0)!=paid))
                    throw new InvalidOperationException("Training ticket mismatch");
                return item;
            }
            if(paid && !refund)throw new InvalidOperationException("Missing new training ticket");
            return new OrderResult{Code=result.Code,Building=id,Ticket=ticket};
        }

        // The quote is the exact aggregate amount the original action will
        // consume or return, including multipliers, rounding and storage caps.
        // Never debit a second time or manufacture a percentage refund.
        internal CommandResult Settle(CommandEnvelope request,byte slot,bool refund,bool priced,bool alreadySet=false)
        {
            check();
            N.Ref quote;
            var decision=world.QuoteTown(request.Freeze(),slot,out quote);
            var due=new int[Names.Length];
            using(quote)
            {
                check();
                if(decision!=ResultCode.Committed) return Refuse(decision);
                if(priced!=(quote!=null))throw new InvalidOperationException("Missing or unexpected town price");
                if(priced)
                {
                    P price=N.ExactObject(quote.Value,N.Class(Price));
                    foreach(string name in Other) if(Integer(price,name)!=0) return Refuse(ResultCode.UnsupportedState);
                    int people=Integer(price,"peoplePrice");
                    if(request.Operation==Operation.Trade && people!=0)
                        throw new InvalidOperationException("Market quote mismatch");
                    if(request.Operation==Operation.Disband && people!=1)return Refuse(ResultCode.UnsupportedState);
                    if(people<0)throw new InvalidDataException("Invalid town price");
                    if(!refund && people>0 && people>world.FreePeople) return Refuse(ResultCode.InsufficientPopulation);
                    for(int i=0;i<due.Length;i++)
                    {
                        int cost=Integer(price,Costs[i]);
                        if(cost<0)throw new InvalidDataException("Invalid town price");
                        if(request.Operation==Operation.Trade && cost!=(i==request.Market.Sell?request.Market.Amount:0))
                            throw new InvalidOperationException("Market quote mismatch");
                        due[i]=refund ? cost : -cost;
                    }
                }
            }
            if(alreadySet && (request.Operation==Operation.SetMarketRepeat ||
                request.Operation==Operation.ManageBuilding))
                return new CommandResult{Code=ResultCode.Committed,Applied=1};
            var before=new int[Names.Length];
            var after=new int[Names.Length];
            Stock(1,before);
            for(int i=0;i<due.Length;i++)
            {
                if(due[i]<0 && (long)before[i]+due[i]<0)return Refuse(ResultCode.InsufficientResources);
                if((long)before[i]+due[i]>int.MaxValue)return Refuse(ResultCode.UnsupportedState);
            }
            check();
            int beforePeople=request.Operation==Operation.Disband?world.FreePeople:0;
            var reply=world.ExecuteTown(request.Freeze(),slot);
            check();
            if(reply==null || reply.Code==ResultCode.Partial ||
                (reply.Code==ResultCode.Committed ? reply.Applied<=0 : reply.Applied!=0))
                throw new InvalidOperationException("Ambiguous town settlement");
            if(request.Operation==Operation.Disband &&
                (long)world.FreePeople-beforePeople!=(reply.Code==ResultCode.Committed?1:0))
                throw new InvalidOperationException("Disband population mismatch");
            Stock(1,after);
            for(int i=0;i<due.Length;i++)
                if((long)after[i]-before[i]!=(reply.Code==ResultCode.Committed?due[i]:0))
                    throw new InvalidOperationException("Town balance mismatch");
            return reply;
        }
    }
}
