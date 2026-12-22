using System;
using System.Linq;
using System.IO;
using DnoCoop.Core;
using DnoCoop.Il2Cpp;
using P=System.IntPtr;

namespace DnoCoop.Il2Cpp
{
    internal static partial class Native
    {
        static int seatIndex;
        static bool readingPlaces;
        static unsafe P PlaceBufferValue(string name,P[] args)
        {
            if(!Active.Host || Active.ReadingBuilding==0)throw new Exception("foreign tower buffer");
            if(name=="get_IsCreated")return (P)1;
            if(name=="get_Length")return (P)(Active.SeatFault=="length"?63:64);
            if(name!="get_Item")throw new Exception("unexpected tower mutation");
            seatIndex=*(int*)args[0];
            if(seatIndex<0 || seatIndex>=64)throw new Exception("tower overrun");
            ++Active.SlotReads;
            return (P)135;
        }
        static P PlaceField(int v,string name)
        {
            if(!Active.Host || Active.CurrentBoundary!=RootBoundary.Simulation)
                throw new Exception("unfenced tower component");
            var fault=Active.SeatFault;
            ulong id=Active.ReadingBuilding;
            bool occupied=Active.OccupiedTower==id && Active.Seat>=0;
            if(v==132 && name=="Value")return (P)750;
            if(v==133 && name=="Value")return (P)751;
            if(v==134 && name=="UnitOnTowerCount")return Number((occupied?1:0)+(fault=="count"?1:0));
            if(v==134 && name=="UnitTowerSize")return (P)136;
            if(v==136 && name=="value__")return (P)755;
            if(v==135 && name=="Place")return (P)754;
            if(v==135 && name=="Unit")return (P)752;
            if(v==754)
            {
                scalar=name=="x" && fault=="position"?1:0;
                return (P)17;
            }
            if(v==107 && name=="PositionIndex")return Number(Active.Seat+(fault=="index"?1:0));
            if(v==107 && name=="PlacesHolder")return (P)753;
            if(name=="m_RawData")
            {
                if(v==750)return (P)(long)((1UL<<46)+id);
                if(v==751)return (P)(long)(Active.BuildingToken(id,0)^(fault=="owner"?1UL<<32:0));
                if(v==752)return occupied && Active.Seat==seatIndex?
                    (P)(long)(Active.Friendly^(fault=="generation"?1UL<<32:0)):P.Zero;
                if(v==753)return (P)(long)((1UL<<46)+Active.OccupiedTower+(fault=="holder"?1UL:0UL));
            }
            throw new Exception("invalid tower field "+name);
        }
        static P HolderComponents(P receiver,int kind)
        {
            if(!Active.Host)throw new Exception("guest reads tower simulation");
            bool present=kind==133 || kind==134 || kind==135;
            if(receiver==(P)2)return (P)(present?6401:6400);
            if(receiver!=(P)81 || !present || kind==135)throw new Exception("invalid tower holder component");
            return (P)kind;
        }
    }
}

static partial class TestCoopSession
{
    internal sealed partial class Driver
    {
        internal string SeatFault;
        internal int SlotReads;
    }

    static void SeatFailure(Driver[] d,CoopSession[] s,Action poll,string fault)
    {
        var h=d[0];var guest=d[1];
        foreach(var p in d)p.TownTest=true;
        ulong id=Issue(s,d,poll,1,Build(7,1),ResultCode.Committed).Created[0];
        Wait(()=>guest.Buildings.ContainsKey(id),poll);
        h.Producer=id;
        h.Finish(id);
        h.TowerFrame(false);
        Wait(()=>guest.UiRevision==h.UiRevision && guest.Buildings[id].Flags==0 && h.SlotReads==64,poll);
        ulong previous=guest.UiRevision;
        h.SeatFault=fault.Substring("seat-".Length);
        int receipts=guest.Results.Count;
        var enter=guest.Input("UnitCommands.UnitToTowerCommand",42,1);
        enter.Target=id;
        guest.NextInput=enter;
        Abort(()=>Wait(()=>h.Stopped>0,poll),h,fault);
        string log=File.ReadAllText(s[0].TracePath);
        Check(h.ReadingBuilding==0 && guest.SlotReads==0 && guest.Seat==-1 && guest.LocalSteps==0 &&
            guest.UiRevision==previous && guest.Results.Count==receipts &&
            log.Contains("tower-readback-failed") && log.Contains("tower-entity"),
            "native tower disagreement stops before guest presentation or receipt "+fault);
    }
}
