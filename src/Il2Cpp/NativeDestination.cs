using System;
using System.Collections.Generic;
using DnoCoop.Core;
using P=System.IntPtr;
using N=DnoCoop.Il2Cpp.Native;

namespace DnoCoop.Il2Cpp
{
    internal sealed partial class NativeBattle
    {
        const string Utility="Utility.NativeContainers.NativeFormationUtility",
            Settings=Utility+"/Settings",Initialize=Utility+"/InitializeData",
            Reader=Utility+"/Reader",Pair="Unity.Mathematics.float2",
            Allocator="Unity.Collections.Allocator",Writer=Ecb+"/ParallelWriter";

        bool destinationChecked,staticProcess;
        void CheckDestination()
        {
            if(destinationChecked)return;
            QueueGuard(N.FieldShape(Commands,"_formationUtility")==Utility &&
                N.FieldShape(Commands+"/QueueCommandJob","FormationUtility")==Reader &&
                N.FieldShape(Utility,"_initializeData")==Initialize &&
                N.FieldShape(Utility,"CurrentSettings")==Settings &&
                N.FieldShape(Settings,"targetPosition")==Pair && N.FieldShape(Settings,"targetDirection")==Pair &&
                N.FieldShape(Settings,"hasDirection")=="System.Boolean");
            P type=N.Class(Utility);
            N.ValueClass(type);
            N.ExactMethod(type,".ctor",false,"System.Void",Initialize,Allocator);
            N.ExactMethod(type,"get_IsCreated",false,"System.Boolean");
            N.ExactMethod(type,"Dispose",false,"System.Void");
            N.ExactMethod(type,"ResetStates",false,"System.Void",Settings);
            N.ExactMethod(type,"AsReader",false,Reader);
            N.ExactMethod(N.Class(Reader),"TryGetUnitPosition",false,"System.Boolean",Entity,Pair+"&");
            N.ExactMethod(N.Class(Reader),"GetTargetDirection",false,Pair);
            N.ExactMethod(N.Class(Ecb),"AsParallelWriter",false,Writer);
            N.ExactMethod(N.Class(Commands),"ScheduleParallelPrepareFormationJob",false,Job,
                Context,"System.Boolean",Job);
            var parameters=new[]{Utility,"Unity.Entities.SystemBase",Ecb,Writer,Job};
            try{N.ExactMethod(N.Class(Commands),"ProcessFormations",false,Job,parameters);}
            catch(MissingMethodException)
            {
                N.ExactMethod(N.Class(Commands),"ProcessFormations",true,Job,parameters);
                staticProcess=true;
            }
            destinationChecked=true;
        }

        static bool DirectMove(CommandEnvelope order)
        {
            return (order.Operation==Operation.Move || order.Operation==Operation.AttackMove ||
                order.Operation==Operation.Patrol) && order.Targets.Length>0 &&
                (order.Mode==CommandMode.Replace || order.Mode==CommandMode.Append);
        }

        static bool Directed(CommandEnvelope order)
        {
            return order.DirectionX!=0 || order.DirectionZ!=0;
        }

        static void SetDestination(P utility,CommandEnvelope order)
        {
            using(var settings=new N.Ref(N.EmptyBox(N.Class(Settings))))
            using(var point=new N.Ref(N.EmptyBox(N.Class(Pair))))
            {
                N.PutFloat(point.Value,"x",order.X);
                N.PutFloat(point.Value,"y",order.Z);
                N.PutValue(settings.Value,"targetPosition",point.Value);
                if(Directed(order))
                using(var direction=new N.Ref(N.EmptyBox(N.Class(Pair))))
                {
                    N.PutFloat(direction.Value,"x",order.DirectionX);
                    N.PutFloat(direction.Value,"y",order.DirectionZ);
                    N.PutValue(settings.Value,"targetDirection",direction.Value);
                    N.PutBool(settings.Value,"hasDirection",true);
                }
                N.PutInt(settings.Value,"maxUnitCount",order.Targets.Length);
                N.PutBool(settings.Value,"isMoveCommand",true);
                N.ValueCall(utility,"ResetStates",N.Unbox(settings.Value));
            }
        }

        static void VerifyDestination(P utility,CommandEnvelope order)
        {
            using(var settings=Field(utility,"CurrentSettings",Settings))
            using(var point=Field(settings.Value,"targetPosition",Pair))
            {
                P s=settings.Value;
                QueueGuard(N.Int(N.Field(s,"maxUnitCount"))==order.Targets.Length && N.Bool(N.Field(s,"isMoveCommand")) &&
                    !N.Bool(N.Field(s,"isViewOnly")) && N.Bool(N.Field(s,"hasDirection"))==Directed(order) &&
                    !N.Bool(N.Field(s,"updateFormationFactor")) && !N.Bool(N.Field(s,"updateFormationDensity")) &&
                    Read(point.Value,"x")==order.X && Read(point.Value,"y")==order.Z);
                if(Directed(order))
                using(var direction=Field(s,"targetDirection",Pair))
                    QueueGuard(Read(direction.Value,"x")==order.DirectionX && Read(direction.Value,"y")==order.DirectionZ);
            }
        }

        unsafe void ResolveDestination(P system,P ctx,P dep,P utility,Action verify)
        {
            byte refresh=0;
            using(var prep=new N.Ref(N.ExactObject(N.Call(system,"ScheduleParallelPrepareFormationJob",
                ctx,(P)(&refresh),N.Unbox(dep)),N.Class(Job))))
            {
                CompleteQueue(prep.Value);
                verify();
                using(var ecb=new N.Ref(N.ExactObject(N.Call(ctx,"get_ChangeEcb"),N.Class(Ecb))))
                using(var writer=new N.Ref(N.ExactObject(N.ValueCall(ecb.Value,"AsParallelWriter"),N.Class(Writer))))
                {
                    var args=new[]{N.Unbox(utility),system,N.Unbox(ecb.Value),N.Unbox(writer.Value),N.Unbox(prep.Value)};
                    P job=staticProcess?N.Static(Commands,"ProcessFormations",args):N.Call(system,"ProcessFormations",args);
                    using(var processed=new N.Ref(N.ExactObject(job,N.Class(Job))))CompleteQueue(processed.Value);
                }
            }
            verify();
        }

        const string QueueElement="Components.RawComponents.FightComponents.UnitQueueCommand";
        NativeReadBuffer orderBuffer;

        // Each unit can have a different resolved point. Only retain local
        // generations and values across the job, never native buffer views.
        struct QueuePlan
        {
            internal ulong Token;
            internal float X,Z,DX,DZ;
            internal List<PriorOrder> Prefix;
        }

        int ReadUnitOrders(BattleUnits roster,ulong id,P manager,P entity,ulong token,Action current,Action<P> visit)
        {
            Action guard=()=>{
                current();
                QueueGuard(token!=0 && roster.UnitGeneration(id)==token &&
                    N.ReadUInt64(N.Field(entity,"m_RawData"))==token &&
                    N.Bool(N.ValueCall(manager,"Exists",N.Unbox(entity))));
            };
            guard();
            QueueGuard(queueTime.Has(manager,entity,QueueElement));
            if(orderBuffer==null)orderBuffer=new NativeReadBuffer(QueueElement);
            int total=orderBuffer.Read(manager,entity,CommandCheckpoint.MaxOrdersPerUnit,guard,visit);
            guard();
            return total;
        }

        // Local values only. For an append the entire old prefix, including
        // each target generation and facing, must survive in the same order.
        struct PriorOrder
        {
            internal int Group,Kind,Skill;
            internal ulong Target;
            internal float X,Z,DX,DZ;

            internal bool Same(PriorOrder other)
            {
                return Group==other.Group && Kind==other.Kind && Skill==other.Skill && Target==other.Target &&
                    X==other.X && Z==other.Z && DX==other.DX && DZ==other.DZ;
            }
        }

        static PriorOrder CopyPrior(P row,int group)
        {
            using(var target=Field(row,"entity",Entity))
            using(var kind=Field(row,"commandType","Utility.EnumsStorage.UnitQueueCommandType"))
            using(var skill=Field(row,"sourceSkill",SkillType))
            using(var point=Field(row,"point",Pair))
            using(var direction=Field(row,"direction",Pair))
            {
                P integer=N.Class("System.Int32");
                return new PriorOrder{Group=group,Target=N.ReadUInt64(N.Field(target.Value,"m_RawData")),
                    Kind=N.Int(N.ExactObject(N.Field(kind.Value,"value__"),integer)),
                    Skill=N.Int(N.ExactObject(N.Field(skill.Value,"value__"),integer)),
                    X=Read(point.Value,"x"),Z=Read(point.Value,"y"),
                    DX=Read(direction.Value,"x"),DZ=Read(direction.Value,"y")};
            }
        }

        sealed class AttackGoal
        {
            internal Actor Enemy;
            internal ulong Token;
            internal float X,Z;
        }

        // Read every original queue before any formation or command job.
        // The same prefix rules apply when players mix movement and attack.
        ResultCode CheckQueues(CommandEnvelope order,BattleUnits roster,P manager,int group,Action current,
            QueuePlan[] plans,bool submitted,AttackGoal attack=null)
        {
            string phase="actor";
            ulong id=0;
            int count=0;
            try
            {
                string kind=attack==null?MovementKind(order.Operation):"Attack";
                QueueGuard(plans.Length>0 && plans.Length<=Protocol.MaxTargets);
                for(int i=0;i<plans.Length;++i)
                {
                    phase="actor";
                    id=order.Targets[i];
                    count=0;
                    if(!submitted)
                    {
                        plans[i].Token=roster.UnitGeneration(id);
                        if(order.Append)plans[i].Prefix=new List<PriorOrder>();
                    }
                    var plan=plans[i];
                    var prefix=plan.Prefix;
                    int keep=prefix==null?0:prefix.Count;
                    QueueGuard(plan.Token!=0 && roster.UnitGeneration(id)==plan.Token);
                    using(var unit=UnitBox(id,plan.Token))
                    {
                        phase="buffer";
                        int total=ReadUnitOrders(roster,id,manager,unit.Value,plan.Token,current,row=>{
                            int actual=N.Int(N.ExactObject(N.Field(row,"groupId"),N.Class("System.Int32")));
                            if(!submitted)
                            {
                                phase="prior";
                                QueueGuard(actual!=group);
                                if(prefix!=null)prefix.Add(CopyPrior(row,actual));
                            }
                            else if(count<keep)
                            {
                                phase="prefix";
                                QueueGuard(prefix[count].Same(CopyPrior(row,actual)));
                            }
                            else
                            {
                                phase="tail";
                                QueueGuard(count==keep);
                                if(attack!=null)VerifyQueue(row,group,attack.Token,kind,attack.X,attack.Z);
                                else
                                {
                                    VerifyQueue(row,group,0,kind,plan.X,plan.Z);
                                    if(Directed(order))
                                    using(var direction=Field(row,"direction",Pair))
                                        QueueGuard(Read(direction.Value,"x")==plan.DX && Read(direction.Value,"y")==plan.DZ);
                                }
                            }
                            ++count;
                        });
                        phase="length";
                        QueueGuard(count==total && (!submitted || total==keep+1));
                        if(!submitted && order.Append && total==CommandCheckpoint.MaxOrdersPerUnit)
                            return ResultCode.QueueFull;
                    }
                }
                return ResultCode.Committed;
            }
            catch(Exception error)
            {
                if(roster.Trace!=null)roster.Trace.Event(attack==null?"host-move-readback-failed":"host-attack-readback-failed",
                    new {order.Sequence,id,target=order.Target,group,phase,submitted,count,append=order.Append,error=error.GetType().Name});
                throw;
            }
        }

        // Only the original queue job may write orders. Neither accepting
        // an attack nor verifying its tail is evidence that damage occurred.
        ResultCode WithAttack(CommandEnvelope order,BattleUnits roster,P owner,P system,P manager,int revision,
            int group,AttackGoal goal,Action submit)
        {
            Action current=()=>QueueGuard(insideQueue && host && currentWorld()==owner &&
                N.Static("Unity.Entities.World","get_DefaultGameObjectInjectionWorld")==owner &&
                N.ValueCall(manager,"get_World")==owner && N.Call(system,"get_World")==owner &&
                CommandSystem(owner)==system && N.Int(N.ValueCall(manager,"get_Version"))==revision);
            var plans=new QueuePlan[order.Targets.Length];
            bool submitted=false;
            for(int pass=0;pass<2;++pass)
            {
                var result=CheckQueues(order,roster,manager,group,current,plans,submitted,goal);
                if(result!=ResultCode.Committed)return result;
                string phase="target";
                try
                {
                    current();
                    QueueGuard(roster.UnitGeneration(order.Target)==goal.Token && goal.Enemy.Current() && goal.Enemy.Has(Enemy));
                    using(var health=goal.Enemy.Copy(Health))
                    using(var pose=goal.Enemy.Copy(Transform))
                    using(var position=Field(pose.Value,"Position",Vector))
                        QueueGuard(Read(health.Value,"currentHealth")>0 && Read(position.Value,"x")==goal.X &&
                            Read(position.Value,"z")==goal.Z && goal.Enemy.Current());
                    phase="selection";
                    QueueGuard(VerifyQueueSelection(system,owner,order,roster)==revision);
                    NativeFormation.Confirm(currentWorld,group);
                    if(!submitted)
                    {
                        phase="submit";
                        submit();
                        submitted=true;
                    }
                }
                catch(Exception error)
                {
                    if(roster.Trace!=null)roster.Trace.Event("host-attack-readback-failed",new {order.Sequence,
                        target=order.Target,group,phase,submitted,append=order.Append,error=error.GetType().Name});
                    throw;
                }
            }
            return ResultCode.Committed;
        }

        // The formation may normalize a drag. It must keep the requested
        // facing, and the queue must copy its actual resolved direction.
        static void ReadFacing(P utility,CommandEnvelope order,out float dx,out float dz)
        {
            using(var reader=new N.Ref(N.ExactObject(N.ValueCall(utility,"AsReader"),N.Class(Reader))))
            using(var direction=new N.Ref(N.ExactObject(N.ValueCall(reader.Value,"GetTargetDirection"),N.Class(Pair))))
            {
                dx=Read(direction.Value,"x");
                dz=Read(direction.Value,"y");
                float dot=dx*order.DirectionX+dz*order.DirectionZ;
                QueueGuard(Math.Abs(dx)<=1 && Math.Abs(dz)<=1 && dot>0 &&
                    Math.Abs(dx*order.DirectionZ-dz*order.DirectionX)<=.0001f*dot);
            }
        }

        void ReadDestination(P utility,P actor,ulong token,out float x,out float z)
        {
            using(var reader=new N.Ref(N.ExactObject(N.ValueCall(utility,"AsReader"),N.Class(Reader))))
            using(var result=new N.Ref(N.EmptyBox(N.Class(Pair))))
            {
                QueueGuard(token!=0 && N.ReadUInt64(N.Field(N.ExactObject(actor,N.Class(Entity)),"m_RawData"))==token &&
                    N.Bool(N.ValueCall(reader.Value,"TryGetUnitPosition",N.Unbox(actor),N.Unbox(result.Value))));
                x=Read(result.Value,"x");z=Read(result.Value,"y");
                QueueGuard(Math.Abs(x)<=10000 && Math.Abs(z)<=10000);
            }
        }

        // EnqueueCommand has no destination. The queue job borrows its reader
        // from this system. Preserve the host's local preview and never clear
        // or dispose its containers, even when both players select the same unit.
        ResultCode WithDestination(CommandEnvelope order,BattleUnits roster,P owner,P system,P ctx,P manager,
            int revision,P dep,int group,Action submit)
        {
            if(!DirectMove(order)){submit();return ResultCode.Committed;}
            CheckDestination();
            Action current=()=>QueueGuard(insideQueue && host && currentWorld()==owner &&
                N.Static("Unity.Entities.World","get_DefaultGameObjectInjectionWorld")==owner &&
                N.ValueCall(manager,"get_World")==owner && N.Call(system,"get_World")==owner &&
                CommandSystem(owner)==system && N.Int(N.ValueCall(manager,"get_Version"))==revision);
            current();
            var points=new QueuePlan[order.Targets.Length];
            var capacity=CheckQueues(order,roster,manager,group,current,points,false);
            if(capacity!=ResultCode.Committed)return capacity;
            using(var original=Field(system,"_formationUtility",Utility))
            using(var init=Field(original.Value,"_initializeData",Initialize))
            using(var allocator=new N.Ref(N.ExactObject(N.StaticField(Allocator,"TempJob"),N.Class(Allocator))))
            using(var work=new N.Ref(N.EmptyBox(N.Class(Utility))))
            {
                int count=N.Int(N.Field(init.Value,"maxUnitTypeCount"));
                QueueGuard(count>0 && count<=100000 && N.Bool(N.ValueCall(original.Value,"get_IsCreated")) &&
                    N.SameFormationTarget(original.Value,original.Value));
                P local=work.Value;
                N.ValueCall(local,".ctor",N.Unbox(init.Value),N.Unbox(allocator.Value));
                bool attached=false,pending=false,owned=false;
                try
                {
                    QueueGuard(N.Bool(N.ValueCall(local,"get_IsCreated")) && !N.SameFormationTarget(original.Value,local));
                    owned=true;
                    SetDestination(local,order);
                    VerifyDestination(local,order);
                    current();
                    using(var before=Field(system,"_formationUtility",Utility))
                        QueueGuard(N.SameFormationTarget(before.Value,original.Value));
                    attached=true;
                    N.PutValue(system,"_formationUtility",local);
                    Action verify=()=>{
                        current();
                        using(var live=Field(system,"_formationUtility",Utility))
                        {
                            QueueGuard(N.SameFormationTarget(live.Value,local));
                            VerifyDestination(live.Value,order);
                        }
                    };
                    verify();
                    Action resolve=()=>{
                        pending=true;
                        ResolveDestination(system,ctx,dep,local,verify);
                        pending=false;
                    };
                    if(points.Length>1)
                        NativeFormation.WithLayout(currentWorld,current,order.Formation,resolve,
                            ()=>{N.ValueCall(manager,"CompleteAllTrackedJobs");pending=false;});
                    else resolve();
                    float dx=0,dz=0;
                    if(Directed(order))ReadFacing(local,order,out dx,out dz);
                    for(int i=0;i<points.Length;++i)
                    {
                        ulong id=order.Targets[i],token=points[i].Token;
                        QueueGuard(roster.UnitGeneration(id)==token);
                        points[i].DX=dx;
                        points[i].DZ=dz;
                        using(var actor=UnitBox(id,token))
                        {
                            try {ReadDestination(local,actor.Value,token,out points[i].X,out points[i].Z);}
                            catch(Exception error)
                            {
                                if(roster.Trace!=null)roster.Trace.Event("host-move-point-failed",
                                    new {order.Sequence,id,group,index=i,count=points.Length,error=error.GetType().Name});
                                throw;
                            }
                        }
                    }
                    // Preflight the entire selection before issuing the one
                    // queue job. A missing last unit must not split an order.
                    QueueGuard(VerifyQueueSelection(system,owner,order,roster)==revision);
                    NativeFormation.Confirm(currentWorld,group);
                    verify();
                    pending=true;
                    submit();
                    pending=false;
                    verify();
                    CheckQueues(order,roster,manager,group,current,points,true);
                    QueueGuard(VerifyQueueSelection(system,owner,order,roster)==revision);
                    NativeFormation.Confirm(currentWorld,group);
                    verify();
                    return ResultCode.Committed;
                }
                finally
                {
                    if(attached)
                    {
                        current();
                        if(pending)N.ValueCall(manager,"CompleteAllTrackedJobs");
                        current();
                        using(var after=Field(system,"_formationUtility",Utility))
                        {
                            if(N.SameFormationTarget(after.Value,local))N.PutValue(system,"_formationUtility",original.Value);
                            else QueueGuard(N.SameFormationTarget(after.Value,original.Value));
                        }
                        using(var restored=Field(system,"_formationUtility",Utility))
                            QueueGuard(N.SameFormationTarget(restored.Value,original.Value));
                    }
                    if(owned)N.ValueCall(local,"Dispose");
                }
            }
        }
    }
}
