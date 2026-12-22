using System;
using System.IO;
using System.Linq;
using DnoCoop.Core;
using DnoCoop.Il2Cpp;
using P=System.IntPtr;

namespace DnoCoop.Il2Cpp
{
    internal static partial class Native
    {
        static int marketResource;
        static P MarketField(int type,string field)
        {
            if(type==620 && field=="marketWindowOpened")return (P)(Active.MarketClosed?6400:6401);
            if(type==620 && field=="marketPanelDeal")return (P)621;
            if(type==621)
            {
                if(field=="ValueToSell")return Number(Active.SellAmount);
                if(field=="ValueToBuy")return Number(999); // local estimate must never be credited
                if(field=="TypeToSell" || field=="TypeToBuy")
                {
                    marketResource=field=="TypeToSell"?31:Active.WrongResource?35:32;
                    return (P)622;
                }
            }
            if(type==622 && field=="value__")return (P)623;
            throw new Exception(field);
        }
    }
}

static partial class TestCoopSession
{
    internal sealed partial class Driver
    {
        public int SellAmount=5,MarketWrites;
        public bool InFlight,MarketClosed,WrongResource;
        public string MarketIssue;
        public MarketRecord Exchange;
        public ulong MarketBuilding;

        public void AddMarket(ulong id)
        {
            MarketBuilding=id;
            var building=Buildings[id];
            building.Flags=0;
            Buildings[id]=building;
            changes.Add(new Packet{Kind=MessageKind.Building,Building=building});
            Exchange=new MarketRecord{Qw=1,AnchorQw=1,AirshipId=660,ObjectId=637,FlightDuration=10,
                UnloadAnimationDuration=1,Rates=Enumerable.Repeat(1f,25).ToArray()};
            changes.Add(new Packet{Kind=MessageKind.Market,Market=Exchange});
        }

        public CommandResult ExecuteMarket(CommandEnvelope c)
        {
            if(c.Targets.Single()!=MarketBuilding || !Host)throw new Exception("market ownership");
            ++MarketWrites;
            if(c.Operation==Operation.SetMarketRepeat)
            {
                if(c.Market.Repeat==Exchange.Repeat)throw new Exception("double toggle");
                Exchange.Repeat=c.Market.Repeat;
            }
            else
            {
                if(c.Market.Sell!=1 || c.Market.Buy!=2 || InFlight)throw new Exception("market route");
                ChangeStock(false);
                InFlight=true;
                Exchange.Flags=1;
                Exchange.Last=Exchange.Cargo=new MarketDealRecord{Sell=1,Buy=2,Bought=3,
                    Sold=c.Market.Amount+(MarketIssue=="market-settle"?1:0)};
            }
            changes.Add(new Packet{Kind=MessageKind.Market,Market=Exchange});
            return new CommandResult{Code=ResultCode.Committed,Applied=1};
        }

        public void UnloadMarket()
        {
            if(!Host || Paused || !InFlight)throw new Exception("invalid unloading");
            Stock[Exchange.Cargo.Buy]+=Exchange.Cargo.Bought;
            Exchange.Cargo=new MarketDealRecord();
            InFlight=false;
            Exchange.Flags=0;Exchange.HostTime=11;
            changes.Add(new Packet{Kind=MessageKind.Market,Market=Exchange});
        }
    }

    static void MarketPlay(Driver[] d,CoopSession[] s,Action poll,string fault)
    {
        var h=d[0];
        foreach(var v in d)v.TownTest=true;
        ulong id=Issue(s,d,poll,1,Build(6,1),ResultCode.Committed).Created.Single();
        Wait(()=>d.All(p=>p.Buildings.ContainsKey(id)),poll);
        var early=d[1].Input("MarketDealCommand",id);
        NoClick(d[1],early,poll,"unfinished market cannot trade");
        h.AddMarket(id);
        Wait(()=>d.All(p=>p.Exchange!=null),poll);
        if(fault!="market")
        {
            h.MarketIssue=fault;
            d[1].NextInput=d[1].Input("MarketDealCommand",id);
            Abort(()=>Wait(()=>h.Stopped>0,poll),h,fault);
            var rows=File.ReadAllText(s[0].TracePath);
            Check(h.MarketWrites==(fault=="market-quote"?0:1) && d[1].Stock[1]==20 && d[1].Stock[2]==6 &&
                rows.Contains(fault) && !rows.Contains("market-commit") && !rows.Contains("\"sold\":6"),"market failure never credits or retries "+fault);
            return;
        }
        var p1=d[1];var p2=d[2];
        p1.MarketClosed=true;
        NoClick(p1,p1.Input("MarketDealCommand",id),poll,"closed market ignores stale confirmation");
        p1.MarketClosed=false;p1.WrongResource=true;
        NoClick(p1,p1.Input("MarketDealCommand",id),poll,"unsupported market resource");
        p1.WrongResource=false;p1.SellAmount=25;
        Click(p1,p1.Input("MarketDealCommand",id),poll,ResultCode.InsufficientResources);
        p1.SellAmount=5;
        Check(h.MarketWrites==0,"insufficient resources cannot dispatch airship");
        var stale=p2.Input("MarketDealCommand",id);
        var deal=p1.Input("MarketDealCommand",id);
        Click(p1,deal,poll);
        Wait(()=>d.All(p=>p.Exchange.Last.Sold==5 && p.Stock[1]==15),poll);
        NoClick(p1,deal,poll,"trade gesture cannot be replayed");
        NoClick(p2,stale,poll,"old market revision cannot dispatch");
        Click(h,h.Input("MarketDealCommand",id),poll,ResultCode.UnsupportedState);
        Check(h.MarketWrites==1 && d.All(p=>p.Exchange.Cargo.Bought==3 && p.Stock[2]==6 && p.Paused),
            "one sale, no speculative cargo or second airship while paused");
        const string repeat="ToggleMarketDealRepeatStateCommand";
        p1.NextInput=p1.Input(repeat,id);
        p2.NextInput=p2.Input(repeat,id);
        Wait(()=>d.All(p=>p.Exchange.Repeat) && p1.Results.Count==4 && p2.Results.Count==1,poll);
        Check(h.MarketWrites==2 && p1.Results.Last().Code==ResultCode.Committed &&
            p2.Results.Last().Code==ResultCode.Committed,"two concurrent repeat enables toggle only once");
        Click(h,h.Input(repeat,id),poll);
        Wait(()=>d.All(p=>!p.Exchange.Repeat),poll);
        Check(s[2].RequestTime(SessionTimeAction.Resume),"another guest resumes the airship");
        Wait(()=>d.All(p=>!p.Paused),poll);
        h.UnloadMarket();
        Wait(()=>d.All(p=>p.Stock[2]==9 && p.Exchange.Cargo.Bought==0),poll);
        Check(d.All(p=>p.Stock[1]==15) && d.Skip(1).All(p=>p.MarketWrites==0 && p.LocalSteps==0),
            "only authoritative unloading credits three stone");
        Click(h,h.Input("MarketDealCommand",id),poll);
        Wait(()=>d.All(p=>p.Stock[1]==10 && p.Exchange.Cargo.Bought==3),poll);
        Check(h.MarketWrites==4,"host reuses the same market after guest trade");
        s[0].Dispose();
        var toggles=File.ReadAllLines(s[0].TracePath).Where(line=>line.Contains("market-commit") &&
            line.Contains("\"op\":"+(int)Operation.SetMarketRepeat+",")).ToArray();
        Check(toggles.Length==2 && toggles[0].Contains("\"repeatEnabled\":true") &&
            toggles[1].Contains("\"repeatEnabled\":false"),"market trace distinguishes enabling and disabling repeat");
    }
}
