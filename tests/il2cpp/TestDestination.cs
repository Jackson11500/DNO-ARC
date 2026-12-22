using System;
using DnoCoop.Core;
using DnoCoop.Il2Cpp;
using P=System.IntPtr;

namespace DnoCoop.Il2Cpp
{
    internal static partial class Native
    {
        const string DestType="Utility.NativeContainers.NativeFormationUtility";
        static readonly string[] DestNames={DestType,DestType+"/InitializeData",DestType+"/Settings",
            DestType+"/Reader","Unity.Collections.Allocator","Unity.Entities.EntityCommandBuffer/ParallelWriter"};

        internal static bool SameFormationTarget(P a,P b)
        {
            if(!Active.JobOpen || a!=(P)2800 && a!=(P)2806 || b!=(P)2800 && b!=(P)2806)
                throw new Exception("wrong utility owner");
            return a==b;
        }

        static P DestinationField(int value,string field)
        {
            var d=Active;
            if(value==991 && field=="_formationUtility")return (P)d.Preview;
            if(value==2800 && field=="_initializeData")return (P)2801;
            if(value==2801 && field=="maxUnitTypeCount")return Number(64);
            if(value==2806 && field=="CurrentSettings")return (P)2802;
            if(value==2802)
            {
                if(field=="targetPosition")return (P)2807;
                if(field=="maxUnitCount")return Number(d.DestinationCount);
                if(field=="isMoveCommand")return (P)(d.IsMove?1:0);
                if(field=="hasDirection" || field=="isViewOnly" || field=="updateFormationFactor" ||
                    field=="updateFormationDensity")return P.Zero;
            }
            if((value==2807 || value==2808) && (field=="x" || field=="y"))
            {
                scalar=field=="x"?d.EndX:d.EndZ;
                if(value==2807 && d.JobFault=="wrong-point")scalar+=1;
                if(value==2808 && d.JobFault=="off-map")scalar=10001;
                return (P)17;
            }
            throw new Exception("unknown utility field "+field);
        }

        static unsafe P DestinationCall(P box,string name,P[] args)
        {
            var d=Active;
            if(!d.Host || !d.JobOpen || d.CursorRay!=193 || !d.BeforeJob || d.InArray || d.InQuery)
                throw new Exception("unsafe formation update");
            if(box==(P)2800 && name=="get_IsCreated")return (P)(d.JobFault=="no-preview"?0:1);
            if(box==(P)2806)
            {
                if(name==".ctor" && args[0]==(P)2801 && args[1]==(P)2804 && d.Preview==2800 && !d.Allocated)
                {
                    d.Allocated=true;
                    d.DestinationCount=0;
                    d.IsMove=d.HasPoint=d.Prepared=d.Processed=d.CheckedPoint=false;
                    d.EndX=d.EndZ=float.NaN;
                    return P.Zero;
                }
                if(!d.Allocated)throw new Exception("expired utility");
                if(name=="get_IsCreated")return (P)1;
                if(name=="ResetStates" && args[0]==(P)2802 && d.IsMove && d.HasPoint && d.DestinationCount==1)return P.Zero;
                if(name=="AsReader" && d.Processed && d.Preview==2806)return (P)2803;
                if(name=="Dispose" && d.Preview==2800 && !d.PendingDestination)
                {
                    d.Allocated=false;
                    ++d.Freed;
                    return P.Zero;
                }
            }
            if(box==(P)991 && d.Preview==2806 && d.Allocated)
            {
                if(name=="ScheduleParallelPrepareFormationJob" && args[0]==(P)992 && *(byte*)args[1]==0 &&
                    args[2]==(P)993 && !d.Prepared && d.SelectedForJob.SetEquals(new[]{d.Friendly}))
                {
                    d.PendingDestination=true;
                    return (P)2809;
                }
                if(name=="ProcessFormations" && d.Prepared && !d.Processed && args[0]==(P)2806 &&
                    args[1]==(P)991 && args[2]==(P)995 && args[3]==(P)2805 && args[4]==(P)2809)
                {
                    d.PendingDestination=true;
                    if(d.JobFault=="process-throw")throw new InvalidOperationException("process failed");
                    return (P)2810;
                }
            }
            if(box==(P)995 && name=="AsParallelWriter" && d.Prepared)return (P)2805;
            if(box==(P)2809 || box==(P)2810)
            {
                if(name=="Complete" && d.PendingDestination)
                {
                    if(box==(P)2809)d.Prepared=true;
                    else d.Processed=true;
                    d.PendingDestination=false;
                    return P.Zero;
                }
                if(name=="get_IsCompleted" && !d.PendingDestination)return (P)(d.JobFault=="unfinished-prep"?0:1);
            }
            if(box==(P)2803 && name=="TryGetUnitPosition" && d.Processed && args[1]==(P)2808 &&
                ReadUInt64(Field(args[0],"m_RawData"))==d.Friendly)
            {
                d.CheckedPoint=true;
                return (P)(d.JobFault=="no-result"?0:1);
            }
            throw new Exception("wrong destination call "+name);
        }
    }
}

static partial class TestCoopSession
{
    internal sealed partial class Driver
    {
        internal int Preview=2800,DestinationCount,Freed;
        internal bool Allocated,IsMove,HasPoint,Prepared,Processed,CheckedPoint,PendingDestination;
        internal float EndX,EndZ,JobX,JobZ;
        internal void SubmittedDestination()
        {
            if(!Allocated || Preview!=2806 || !CheckedPoint || !Processed || PendingDestination)
                throw new Exception("host preview leaked into move");
            JobX=EndX;
            JobZ=EndZ;
        }
    }

    static void DirectMoves(NativeSaveFacts facts)
    {
        foreach(string issue in new[]{"ok","other-player","no-preview","wrong-point","ignored-swap",
            "unfinished-prep","process-throw","no-result","off-map","ray-throw"})
        {
            var d=Native.Active=new Driver(true){TownTest=true,Enemy=true,JobFault=issue,Selected=new ulong[]{71}};
            var order=new CommandEnvelope{Operation=Operation.Move,Mode=CommandMode.Replace,Targets=new ulong[]{42},
                X=3,Z=-8,Formation=new FormationPlan{Width=1,ReferenceCount=1,Density=.5f,
                    Groups=new[]{new FormationGroup{ObjectId=17}}}};
            bool ok=issue=="ok" || issue=="other-player";
            using(var roster=new BattleUnits(true,21,facts,d,()=>{},()=>d.Pointer))
            {
                if(ok)Check(roster.Commit(order,issue=="ok"?(byte)0:(byte)1).Code==ResultCode.Committed &&
                    d.JobX==3 && d.JobZ==-8,"job consumed move from either player "+issue);
                else DeniedSchedule(()=>roster.Commit(order,1),"reject unsafe formation "+issue);
            }
            Check(Native.Pins==0 && d.Preview==2800 && !d.Allocated && !d.PendingDestination &&
                d.Freed==(issue=="no-preview"?0:1) && d.QueueJobs==(ok || issue=="ray-throw"?1:0) &&
                d.FormationOrders==(ok?1:0) && d.SelectedForJob==null && d.CursorRay==192,
                "release only the private move and restore host selection "+issue);
        }
    }
}
