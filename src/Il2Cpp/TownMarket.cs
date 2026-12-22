using System;
using System.IO;
using DnoCoop.Core;
using N=DnoCoop.Il2Cpp.Native;
using P=System.IntPtr;

namespace DnoCoop.Il2Cpp
{
    internal sealed partial class NativeTown
    {
        const string UIState="Systems.GameStateSystems.UIState",
            Deal="Components.Structs.MarketDeal",Resource="Utility.EnumsStorage.ResourceType";

        static byte MarketResource(P value,string field)
        {
            using(var kind=new N.Ref(N.ExactObject(N.Field(value,field),N.Class(Resource))))
            {
                int raw=N.ComponentByte(N.Field(kind.Value,"value__"));
                for(byte i=0;i<5;i++)if(raw==N.EnumByte(Resource,Names[i]))return i;
                throw new InvalidDataException("Invalid market resource");
            }
        }

        // Local UI confirmation supplies only the offer. Never put a quoted
        // return, balance or native enum number in the player request.
        internal static MarketRequest Offer()
        {
            using(var ui=new N.Ref(N.ExactObject(N.StaticField("Systems.GameStateSystems.GameState","UIState"),N.Class(UIState))))
            {
                if(!N.Bool(N.ExactObject(N.Field(ui.Value,"marketWindowOpened"),N.Class("System.Boolean"))))
                    return null;
                using(var deal=new N.Ref(N.ExactObject(N.Field(ui.Value,"marketPanelDeal"),N.Class(Deal))))
                {
                    if(Integer(deal.Value,"ValueToBuy")<=0)return null;
                    return new MarketRequest{Sell=MarketResource(deal.Value,"TypeToSell"),
                        Buy=MarketResource(deal.Value,"TypeToBuy"),Amount=Integer(deal.Value,"ValueToSell")};
                }
            }
        }
    }

    internal sealed partial class TownSession
    {
        MarketRecord market;

        void MarketState(MarketRecord state)
        {
            state.Validate();
            var old=market;
            Require(old==null || (state.Version>old.Version && state.HostTime>=old.HostTime));
            if(state.AirshipId!=0)
            {
                if(old!=null && old.AirshipId==state.AirshipId)
                    Require(old.ObjectId==state.ObjectId);
                else Require(reserved.Count<700000 && reserved.Add(state.AirshipId));
            }
            market=state;
            if(trace.Sample(10))trace.Event(host?"market-publish":"market-apply",
                new {state.Version,state.AirshipId,state.Repeat,state.Flags,
                    sell=state.Last.Sell,buy=state.Last.Buy,sold=state.Last.Sold,bought=state.Last.Bought});
        }

        CommandEnvelope MarketInput(CommandEnvelope order,NativeInput input,bool repeat)
        {
            if(input.TownRevision!=revision || order.Targets==null || order.Targets.Length!=1 ||
                !Live(order.Targets[0]) || (buildingFlags[order.Targets[0]]&1)!=0 || market==null)return null;
            order.Operation=repeat?Operation.SetMarketRepeat:Operation.Trade;
            order.Market=repeat?new MarketRequest{Repeat=!market.Repeat}:NativeTown.Offer();
            return order.Market==null?null:order;
        }

        static void CheckSettlement(CommandEnvelope order,Packet[] updates)
        {
            MarketRecord state=null;
            foreach(var packet in updates)
            {
                if(packet.Kind!=MessageKind.Market)continue;
                if(state!=null)throw new InvalidOperationException("Market settlement mismatch");
                state=packet.Market;
            }
            var offer=order.Market;
            if(state==null || (order.Operation==Operation.SetMarketRepeat?state.Repeat!=offer.Repeat:
                state.Last.Sell!=offer.Sell || state.Last.Buy!=offer.Buy ||
                state.Last.Sold!=offer.Amount || state.Last.Bought<=0))
                throw new InvalidOperationException("Market settlement mismatch");
        }

        CommandResult MarketOrder(CommandEnvelope order,byte slot)
        {
            if(order.Targets.Length!=1 || !Live(order.Targets[0]) ||
                (buildingFlags[order.Targets[0]]&1)!=0 || market==null || order.Market==null)
                return Reject(ResultCode.InvalidTarget);
            bool repeat=order.Operation==Operation.SetMarketRepeat;
            var offer=order.Market;
            // Native validation also checks the market prefab, enabled state,
            // current airship and route. A toggle is an absolute state request.
            bool unchanged=repeat && market.Repeat==offer.Repeat;
            var result=native.Settle(order,slot,false,!repeat,unchanged);
            if(result.Code!=ResultCode.Committed || unchanged)return result;
            if(result.Applied!=1)throw new InvalidOperationException("Market settlement mismatch");
            Publish(false,order);
            if(!Live(order.Targets[0]))throw new InvalidOperationException("Market settlement mismatch");
            if(trace.Sample(10))trace.Event("market-commit",new {slot,order.Sequence,revision,
                building=order.Targets[0],op=(int)order.Operation,repeatEnabled=market.Repeat,amount=offer.Amount});
            return result;
        }
    }
}
