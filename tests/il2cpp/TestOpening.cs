using System;
using DnoCoop.Core;
using P=System.IntPtr;

namespace DnoCoop.Il2Cpp
{
    // Synthetic engine objects. The production reader selects exact boxed
    // overloads and checks actual entity and world identity on both peers.
    internal static partial class Native
    {
        internal const string FogType="Systems.FogOfWarCalculationSystem";
        internal const string GridType="Unity.Collections.NativeArray`1<System.Int32>";
        internal static P FogField(string member)
        {
            if(!Active.Host || !Active.Frozen || Active.CurrentBoundary!=RootBoundary.Simulation)
                throw new Exception("fog map outside host fence");
            if(member=="FogMapDynamicDependency")return (P)680;
            if(member=="FogMapStatic")return (P)681;
            if(member=="FogMapDynamic")return (P)682;
            throw new Exception(member);
        }
        internal static P FogCall(P value,string member)
        {
            if(value==(P)680)
            {
                if(member=="Complete"){++Active.FogFences;return P.Zero;}
                if(member=="get_IsCompleted")return (P)(Active.FogFault=="job"?0:1);
            }
            if(Active.FogFences==0)throw new Exception("fog dependency not drained");
            bool live=value==(P)682;
            if(member=="get_IsCreated")return (P)(live && Active.FogFault=="disposed"?0:1);
            if(member=="get_Length")return (P)(!live && Active.FogFault=="size"?5:4);
            if(member=="ToArray")return (P)(live?684:683);
            throw new Exception(member);
        }
        internal static int[] CopyFog(P p,int cells)
        {
            if(cells!=4 || (p!=(P)683 && p!=(P)684))throw new Exception("fog array");
            var grid=(int[])(p==(P)683?Active.Explored:Active.Visible).Clone();
            if(p==(P)684)
            {
                if(Active.FogFault=="copy")throw new InvalidOperationException("Native fog copy failed");
                if(Active.FogFault=="late" && Active.FogFences==3)grid[3]^=1;
                if(Active.FogFault=="version")++Active.Version;
            }
            return grid;
        }

        internal static void ValueClass(P k){if(k==P.Zero)throw new Exception("missing type");}
        internal static P ReadOnlyComponent(string name){return (P)(1000+(int)Class(name));}
        internal static string FieldShape(string type,string name)
        {
            if(type==FogType)return name=="FogMapDynamicDependency"?"Unity.Jobs.JobHandle":GridType;
            switch(name)
            {
                case "value":return Class(type)==(P)93?"Unity.Entities.Entity":Class(type)==(P)87?"System.Int32":"Utility.EnumsStorage.OrientationType";
                case "m_RawData":return "System.UInt64";
                case "currentHealth":return "System.Single";
                case "Position":return "Unity.Mathematics.float3";
                case "value__":return "System.Byte";
                default:throw new Exception("unexpected component field");
            }
        }

        internal static string BoxShape(P p)
        {
            if(p==(P)681 || p==(P)682)return Active.FogFault=="shape"?"System.Int32[]":GridType;
            if(p!=(P)700 || Active.Host || Active.CurrentBoundary!=RootBoundary.Initialization)
                throw new Exception("mapping outside loader");
            return Active.OpeningFault=="map-type"?"System.Int32":
                "Unity.Collections.NativeParallelHashMap`2<System.Int32,Unity.Entities.Entity>";
        }

        internal static unsafe P Loaded(P value,string name,P[] args)
        {
            BoxShape(value);
            if(name=="get_IsCreated")return (P)1;
            if(name=="Count")return (P)(Active.OpeningFault=="map-count" && Active.MapReads!=0?0:2);
            if(args.Length!=1)throw new Exception("key");
            int id=*(int*)args[0];
            if(id!=42 && (id!=57 || !Active.OpeningBuilding))throw new Exception("unknown entity");
            if(name=="ContainsKey")return (P)(Active.OpeningFault=="missing"?0:1);
            if(name!="get_Item")throw new Exception("borrowed map changed");
            ++Active.MapReads;
            return (P)(id==42 || Active.OpeningFault=="duplicate"?701:702);
        }

        internal static P ComponentCall(P method,P receiver,P entity,P component)
        {
            if(entity==(P)11 && method==receiver)
            {
                int type=(int)component-1000;
                string issue=Active.CombatFault;
                if(type>=110 && type<=118)
                {
                    bool skill=Active.HasSkills && Active.Subject==42 &&
                        (type==118 || (Active.AvailableSkills&(1<<(type-110)))!=0);
                    if(receiver==(P)2)return (P)(skill?6401:6400);
                    if(receiver==(P)81 && skill && Active.Host)return (P)type;
                    throw new Exception("unauthorized skill read");
                }
                if(receiver==(P)2)
                {
                    bool present=type==109?Active.HealerId==Active.Subject:
                        type==98?Active.DeadAlly && Active.Subject==42:
                        type==102 || type==104?true:
                        type==105?Active.DisbandFault=="summoned":type==106?Active.DisbandFault=="exploded":
                        type==107?Active.Seat>=0 && Active.Subject==42:type==108?Active.DisbandFault=="crew":
                        type==96?!Active.NoFilter:type==89?issue!="not-unit":type==91?issue=="prefab":type==85?issue=="parent":
                        type==86?Active.Subject==71 && issue!="friendly":type==12?issue!="missing-hp":type==13;
                    return (P)(present?6401:6400);
                }
                if(receiver==(P)81 && (type==96 || type==102) && Active.Host)return (P)type;
                if(receiver!=(P)81 || (type!=13 && (type!=12 || !Active.Host)))
                    throw new Exception("unsafe combat copy");
                if(type==12 && issue=="changed")++Active.Version;
                return (P)(type==12 && issue=="wrong-copy"?13:type);
            }
            if(entity==(P)704 && method==(P)2 && receiver==method && component==(P)1119)
                return (P)(Active.Drop!=null && Active.CommandTargetToken==Active.DropToken &&
                    Active.CommandFault!="not-pickable"?6401:6400);
            if(entity==(P)703 && method==receiver)return Active.CommandComponent(receiver,(int)component-1000);
            if(method!=receiver || (entity!=(P)701 && entity!=(P)702) ||
                Active.CurrentBoundary!=RootBoundary.Simulation || !Active.Frozen || !Active.Paused ||
                (!Active.Host && !Active.Replica.IsolatedAtBoundary))
                throw new Exception("component read outside frozen boundary");
            int k=(int)component-1000;
            string fault=Active.OpeningFault;
            if(receiver==(P)2)
            {
                bool unit=entity==(P)701;
                bool present=k==85?fault=="parent":k==86?fault=="enemy":
                    k==89?unit && fault!="kind":k==90?!unit:k==91?fault=="template":
                    k!=12 || fault!="component";
                return (P)(present?6401:6400);
            }
            if(receiver!=(P)81 || (k!=87 && k!=13 && k!=12 && k!=83))
                throw new Exception("unexpected component overload");
            bool building=entity==(P)702;
            Active.Subject=building?57UL:42UL;
            if(building && k==87)Active.ReadFrozenBuilding(57,Active.BuildingToken(57,330));
            if(k==12 && fault=="version")Active.Version++;
            if(k==12 && fault=="wrong-box")return (P)13;
            return (P)k;
        }

        internal static P ActorField(int v,string name)
        {
            if(v==701 && name=="m_RawData")return (P)(long)(Active.Friendly+(Active.OpeningFault=="raw"?1UL:0UL));
            if(v==702 && name=="m_RawData")return (P)(Active.Host?1057:2057);
            if(v==87 && name=="value")
                return Number(Active.OpeningFault=="prefab"?809:Active.Subject==57?330:17);
            if(v==83 && name=="value")return (P)84;
            if(v==84 && name=="value__")return (P)88;
            if(Active.Subject==57)
            {
                var b=Active.Buildings[57].State;
                if(v==12 && name=="currentHealth")scalar=b.Health;
                else if(v==14 && name=="x")scalar=b.X;
                else if(v==14 && name=="y")scalar=2;
                else if(v==14 && name=="z")scalar=b.Z;
                else throw new Exception("bad building field");
                return (P)17;
            }
            throw new Exception("unknown actor field");
        }

        internal static byte ComponentByte(P v)
        {
            if(v==(P)623)return (byte)marketResource;
            if(v==(P)101 && Active.Host)return (byte)(7+(Active.Subject==42?Active.Primary:Active.Secondary));
            if(v!=(P)88 || Active.Subject!=57)throw new Exception("orientation");
            return Active.Buildings[57].Orientation;
        }
    }
}

static partial class TestCoopSession
{
    internal sealed partial class Driver
    {
        internal string OpeningFault;
        internal int MapReads;
        internal void LoadActors(DnoCoop.Il2Cpp.ReplicaLifecycle c)
        {
            ulong seq=World.SequenceNumber;
            c.BeforeLoadPickableResources(seq,()=>{});
            c.AfterLoadNavigations(seq,(P)700,()=>{});
            c.AfterPrepareSystems(seq);
            c.AfterWorldLoadingFinished(seq,()=>++World.Starts);
        }
    }
}
