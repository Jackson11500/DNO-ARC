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
                if(value==2808 && d.PointToken==1700)scalar+=field=="x"?2:-3;
                if(value==2808 && d.JobFault=="adjusted")scalar+=.25f;
                if(value==2808 && d.JobFault=="off-map")scalar=10001;
                return (P)17;
            }
            throw new Exception("unknown utility field "+field);
        }

        static unsafe P AttackBuffer(string name,P[] args)
        {
            var d=Active;
            if(!d.Host || !d.DirectJob || !d.OrderAccess || d.Allocated || !d.BeforeJob ||
                d.CurrentBoundary!=RootBoundary.Simulation)throw new Exception("unfenced attack buffer");
            if(name=="get_IsCreated")return (P)1;
            int prior=d.JobFault=="attack-full" && d.QueueToken==1700?CommandCheckpoint.MaxOrdersPerUnit:
                d.JobFault=="attack-empty"?0:d.QueueToken==1700?2:1;
            int keep=d.AfterJob && (!d.EnqueueAppend || d.JobFault=="attack-drop")?0:prior;
            int length=keep+(!d.AfterJob || d.JobFault=="attack-missing" && d.QueueToken==1700?0:
                d.JobFault=="attack-double"?2:1);
            if(name=="get_Length")
            {
                if(d.OrderStarted)d.OrderAccess=false;else d.OrderStarted=true;
                return (P)length;
            }
            if(name!="get_Item")throw new Exception("unexpected attack buffer write");
            int index=*(int*)args[0];
            if(index<0 || index>=length)throw new Exception("attack row out of bounds");
            d.OrderIndex=index>=keep?-1:index;
            return (P)139;
        }

        static P AttackValue(int v,string name)
        {
            var d=Active;
            string issue=d.JobFault;
            bool tail=d.OrderIndex<0;
            bool changed=!tail && d.AfterJob && d.QueueToken==1700 && d.OrderIndex==1;
            if(v==139)
            {
                if(name=="groupId")return Number(tail?(issue=="attack-group"?d.OrderGroup-1:d.OrderGroup):
                    issue=="attack-reuse"?d.OrderGroup:1000+d.OrderIndex);
                if(name=="entity")return (P)920;
                if(name=="commandType")return (P)921;
                if(name=="sourceSkill")return (P)922;
                if(name=="point")return (P)923;
                if(name=="direction")return (P)924;
            }
            if(v==920 && name=="m_RawData")
            {
                ulong token=tail?d.EnemyToken:0;
                if(tail && issue=="attack-target" || changed && issue=="prefix-target")token^=1UL<<32;
                return (P)(long)token;
            }
            if(v==921 && name=="value__")return Number(tail && issue!="attack-kind"?478:479);
            if(v==922 && name=="value__")return Number(tail && issue=="attack-skill"?76:75);
            if((v==923 || v==924) && (name=="x" || name=="y"))
            {
                scalar=v==924?0:tail?(name=="x"?83:2):(name=="x"?d.JobX:d.JobZ)+d.OrderIndex;
                if(tail && issue=="attack-position" || changed && issue=="prefix-direction" && v==924)++scalar;
                return (P)17;
            }
            throw new Exception("unexpected attack field "+name);
        }

        static unsafe P MoveBuffer(string name,P[] args)
        {
            var d=Active;
            if(!d.Host || !d.OrderAccess || !d.Allocated || !d.JobOpen || !d.BeforeJob ||
                d.CurrentBoundary!=RootBoundary.Simulation || d.PendingDestination)
                throw new Exception("unfenced move buffer");
            if(name=="get_IsCreated")return (P)1;
            if(name=="get_Length")
            {
                if(d.OrderStarted)d.OrderAccess=false;else d.OrderStarted=true;
                if(d.AfterJob && d.JobFault=="move-empty")return P.Zero;
                return (P)(d.AfterJob && d.JobFault=="move-extra"?2:1);
            }
            if(name=="get_Item" && *(int*)args[0]>=0 && *(int*)args[0]<=1)return (P)139;
            throw new Exception("unsafe move buffer read");
        }

        static P MoveValue(int v,string name)
        {
            var d=Active;
            string issue=d.JobFault;
            if(v==139 && name=="groupId")
                return Number(d.OrderGroup+(d.AfterJob?(issue=="move-stale"?-1:0):(issue=="move-duplicate"?0:-1)));
            if(!d.AfterJob)throw new Exception("unexpected prior command detail");
            if(v==139)
            {
                if(name=="entity")return (P)920;
                if(name=="commandType")return (P)921;
                if(name=="sourceSkill")return (P)922;
                if(name=="point")return (P)923;
            }
            if(v==920 && name=="m_RawData")return issue=="move-target"?(P)42:P.Zero;
            if(v==921 && name=="value__")return Number(issue=="move-kind"?478:479);
            if(v==922 && name=="value__")return Number(issue=="move-skill"?1:75);
            if(v==923 && (name=="x" || name=="y"))
            {
                scalar=name=="x"?d.JobX:d.JobZ;
                if(d.QueueToken==1700 && issue!="squad-swapped")scalar+=name=="x"?2:-3;
                if(d.QueueToken==1700 && issue=="squad-stale")scalar-=1;
                if(issue=="move-coordinate")scalar+=1;
                return (P)17;
            }
            throw new Exception("unexpected move field");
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
                if(name=="ResetStates" && args[0]==(P)2802 && d.IsMove && d.HasPoint && d.DestinationCount==d.SelectedForJob.Count)return P.Zero;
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
                    args[2]==(P)993 && !d.Prepared && d.SelectedForJob.Contains(d.Friendly) && d.SelectedForJob.Count==d.DestinationCount)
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
            if(box==(P)2803 && name=="TryGetUnitPosition" && d.Processed && args[1]==(P)2808)
            {
                d.PointToken=ReadUInt64(Field(args[0],"m_RawData"));
                if(!d.SelectedForJob.Contains(d.PointToken))throw new Exception("unselected destination");
                if(d.PointToken==1700 && d.JobFault=="squad-missing")return P.Zero;
                ++d.PointReads;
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
        internal bool DirectJob;
        CommandEnvelope PreparedMove,PreparedAttack;
        byte PreparedSlot;
        static bool PlainMove(CommandEnvelope cmd)
        {
            return cmd!=null && cmd.Operation==Operation.Move && !cmd.Append &&
                cmd.Mode==CommandMode.Replace && cmd.DirectionX==0 && cmd.DirectionZ==0;
        }
        internal void BeginDirectJob()
        {
            var request=EnqueueTarget?PreparedAttack:PreparedMove;
            if(!Host || request==null || InQuery || InArray || request.Append!=EnqueueAppend ||
                (EnqueueTarget?request.Operation!=Operation.AttackTarget || request.Target!=71 || !Enemy:!PlainMove(request)) ||
                SelectedForJob==null || !SelectedForJob.SetEquals(System.Linq.Enumerable.Select(request.Targets,LocalToken)) ||
                ProjectionDrains!=1)throw new Exception("wrong selection for direct queue");
            if(JobFault=="order-drift")++OrderGroup;
            JobOpen=DirectJob=true;
            BeforeJob=AfterJob=false;
        }
        // Model the original job's side effect. A later readback failure
        // cannot undo this write, and must never trigger another submission.
        void RunDirectJob()
        {
            var command=PreparedMove;
            float offset=JobFault=="adjusted"?.25f:0;
            if(!Allocated || !CheckedPoint || JobX!=command.X+offset || JobZ!=command.Z+offset)
                throw new Exception("job destination mismatch");
            if(Match!=null)
            {
                var plan=command.Formation;
                if(!Paused || command.Targets.Length!=1 || command.Targets[0]!=42 ||
                    plan.ReferenceCount!=1 || plan.Width!=1 || plan.Groups.Length!=1 || plan.Groups[0].ObjectId!=17 ||
                    PreparedSlot!=FormationOrders || JobX!=(PreparedSlot==0?13:83) || JobZ!=4)
                    throw new Exception("unexpected single-unit order");
                MarchDestination=JobX;
            }
            ++FormationOrders;
            LastUnit=command;
            if(JobFault=="move-group-drift")++OrderGroup;
        }
        internal bool IsMoveActor(P box)
        {
            int offset=(int)box-2100;
            if(!Host || !JobOpen || SelectedForJob==null)return false;
            if(offset>=0 && offset<SelectionBoxes.Count)QueueToken=SelectionBoxes[offset];
            else return false;
            return QueueToken!=0 && SelectedForJob.Contains(QueueToken);
        }
        internal ulong PointToken,QueueToken;
        internal int PointReads;
        internal int Preview=2800,DestinationCount,Freed;
        internal bool Allocated,IsMove,HasPoint,Prepared,Processed,CheckedPoint,PendingDestination;
        internal float EndX,EndZ,JobX,JobZ;
        internal void SubmittedDestination()
        {
            if(!Allocated || Preview!=2806 || !CheckedPoint || !Processed || PendingDestination)
                throw new Exception("host preview leaked into move");
            JobX=EndX+(JobFault=="adjusted"?.25f:0);
            JobZ=EndZ+(JobFault=="adjusted"?.25f:0);
        }
    }

    static void DirectedAttacks()
    {
        var facts=new NativeSaveFacts(14,-119,5,381,4,false,new int[0],new int[0],new[]{
            new NativeSaveFacts.Entity(42,"units",17,false,1),new NativeSaveFacts.Entity(420,"units",17,false,1),
            new NativeSaveFacts.Entity(71,"units",19,true,1)});
        foreach(string issue in new[]{"host","guest","replace","attack-empty","attack-full","attack-reuse","attack-drop",
            "prefix-direction","prefix-target","attack-missing","attack-group","attack-target","attack-skill",
            "attack-kind","attack-position","attack-double","attack-hidden","attack-dead"})
        {
            var d=Native.Active=new Driver(true){Enemy=true,Recruit=true,JobFault=issue,Selected=new ulong[]{57}};
            var order=new CommandEnvelope{Operation=Operation.AttackTarget,Targets=new ulong[]{42,420},Target=71,
                Mode=issue=="replace"?CommandMode.Replace:CommandMode.Append};
            bool full=issue=="attack-full",early=full || issue=="attack-reuse" || issue=="attack-dead";
            using(var roster=new BattleUnits(true,21,facts,d,()=>{},()=>d.Pointer))
            {
                if(issue=="host" || issue=="guest" || issue=="replace" || issue=="attack-empty" || full)
                {
                    var r=roster.Commit(order,issue=="host"?(byte)0:(byte)1);
                    Check(r.Code==(full?ResultCode.QueueFull:ResultCode.Committed) && r.Applied==(full?0:2) &&
                        d.OrderReads==(full?2:4),"all attack buffers verified "+issue);
                }
                else DeniedSchedule(()=>roster.Commit(order,1),"reject unconfirmed attack "+issue);
            }
            Check(Native.Pins==0 && !d.OrderAccess && !d.JobOpen && d.SelectedForJob==null && d.CursorRay==192 &&
                d.QueueJobs==(early?0:1) && d.Applied==d.QueueJobs && d.Strike==!early && d.EnemyHp==100,
                "no replay or immediate damage on attack "+issue);
        }
    }

    static void SquadMoves()
    {
        var facts=new NativeSaveFacts(14,-119,5,381,4,false,new int[0],new int[0],new[]{
            new NativeSaveFacts.Entity(42,"units",17,false,1),new NativeSaveFacts.Entity(420,"units",17,false,1)});
        foreach(string issue in new[]{"host","guest","squad-missing","squad-swapped","squad-stale"})
        {
            var d=Native.Active=new Driver(true){TownTest=true,Recruit=true,JobFault=issue,Selected=new ulong[]{57}};
            var order=new CommandEnvelope{Operation=Operation.Move,Mode=CommandMode.Replace,Targets=new ulong[]{42,420},
                X=3,Z=-8,Formation=new FormationPlan{Width=2,ReferenceCount=2,Density=.5f,
                    Groups=new[]{new FormationGroup{ObjectId=17}}}};
            bool ok=issue=="host" || issue=="guest";
            using(var roster=new BattleUnits(true,21,facts,d,()=>{},()=>d.Pointer))
            {
                if(ok)
                {
                    var result=roster.Commit(order,issue=="host"?(byte)0:(byte)1);
                    Check(result.Code==ResultCode.Committed && result.Applied==2 && d.PointReads==2 &&
                        d.DestinationCount==2 && d.OrderReads==4 && d.LastUnit.Targets.Length==2,
                        "each selected unit verified in one movement job "+issue);
                }
                else DeniedSchedule(()=>roster.Commit(order,1),"reject wrong squad destination "+issue);
            }
            Check(Native.Pins==0 && !d.OrderAccess && !d.Allocated && d.Freed==1 && d.Preview==2800 &&
                d.SelectedForJob==null && d.CursorRay==192 && d.QueueJobs==(issue=="squad-missing"?0:1) &&
                d.FormationOrders==d.QueueJobs && !d.JobOpen,"no split job, replay or leaked preview "+issue);
        }
    }

    static void DirectMoves(NativeSaveFacts facts)
    {
        SquadMoves();
        foreach(string issue in new[]{"ok","other-player","adjusted","no-preview","wrong-point","ignored-swap",
            "unfinished-prep","process-throw","no-result","off-map","ray-throw","move-no-buffer","move-duplicate",
            "move-empty","move-stale","move-group-drift","move-kind","move-target","move-skill","move-coordinate","move-extra"})
        {
            var d=Native.Active=new Driver(true){TownTest=true,Enemy=true,JobFault=issue,Selected=new ulong[]{71}};
            var order=new CommandEnvelope{Operation=Operation.Move,Mode=CommandMode.Replace,Targets=new ulong[]{42},
                X=3,Z=-8,Formation=new FormationPlan{Width=1,ReferenceCount=1,Density=.5f,
                    Groups=new[]{new FormationGroup{ObjectId=17}}}};
            bool ok=issue=="ok" || issue=="other-player" || issue=="adjusted";
            using(var roster=new BattleUnits(true,21,facts,d,()=>{},()=>d.Pointer))
            {
                if(ok)Check(roster.Commit(order,issue=="ok"?(byte)0:(byte)1).Code==ResultCode.Committed &&
                    d.JobX==(issue=="adjusted"?3.25f:3) && d.JobZ==(issue=="adjusted"?-7.75f:-8) &&
                    d.OrderReads==2 && !d.OrderAccess,"job consumed resolved move from either player "+issue);
                else DeniedSchedule(()=>roster.Commit(order,1),"reject unsafe formation "+issue);
            }
            Check(Native.Pins==0 && d.Preview==2800 && !d.Allocated && !d.PendingDestination &&
                d.Freed==(issue=="no-preview"?0:1) && d.QueueJobs==(ok || issue=="ray-throw" ||
                    issue.StartsWith("move-") && issue!="move-no-buffer" && issue!="move-duplicate"?1:0) &&
                d.FormationOrders==(issue=="ray-throw"?0:d.QueueJobs) && !d.JobOpen &&
                d.SelectedForJob==null && d.CursorRay==192,
                "release only the private move and restore host selection "+issue);
        }
    }
}
