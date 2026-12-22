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
                N.FieldShape(Settings,"targetPosition")==Pair);
            P type=N.Class(Utility);
            N.ValueClass(type);
            N.ExactMethod(type,".ctor",false,"System.Void",Initialize,Allocator);
            N.ExactMethod(type,"get_IsCreated",false,"System.Boolean");
            N.ExactMethod(type,"Dispose",false,"System.Void");
            N.ExactMethod(type,"ResetStates",false,"System.Void",Settings);
            N.ExactMethod(type,"AsReader",false,Reader);
            N.ExactMethod(N.Class(Reader),"TryGetUnitPosition",false,"System.Boolean",Entity,Pair+"&");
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
            return order.Operation==Operation.Move && order.Mode==CommandMode.Replace && !order.Append &&
                order.Targets.Length>0 && order.DirectionX==0 && order.DirectionZ==0;
        }

        static void SetDestination(P utility,CommandEnvelope order)
        {
            using(var settings=new N.Ref(N.EmptyBox(N.Class(Settings))))
            using(var point=new N.Ref(N.EmptyBox(N.Class(Pair))))
            {
                N.PutFloat(point.Value,"x",order.X);
                N.PutFloat(point.Value,"y",order.Z);
                N.PutValue(settings.Value,"targetPosition",point.Value);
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
                    !N.Bool(N.Field(s,"isViewOnly")) && !N.Bool(N.Field(s,"hasDirection")) &&
                    !N.Bool(N.Field(s,"updateFormationFactor")) && !N.Bool(N.Field(s,"updateFormationDensity")) &&
                    Read(point.Value,"x")==order.X && Read(point.Value,"y")==order.Z);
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
        struct MovePoint
        {
            internal ulong Token;
            internal float X,Z;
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

        void ReadMoveQueue(CommandEnvelope order,BattleUnits roster,ulong id,P manager,P entity,ulong token,
            int group,float x,float z,Action current,bool submitted)
        {
            int count=0;
            string phase="buffer";
            try
            {
                int total=ReadUnitOrders(roster,id,manager,entity,token,current,row=>{
                    ++count;
                    if(submitted)
                    {
                        phase="replacement";
                        QueueGuard(count==1);
                        VerifyQueue(row,group,0,"ForceMove",x,z);
                    }
                    else
                    {
                        phase="prior-group";
                        QueueGuard(N.Int(N.ExactObject(N.Field(row,"groupId"),N.Class("System.Int32")))!=group);
                    }
                });
                phase="count";
                QueueGuard(total==count && (!submitted || total==1));
            }
            catch(Exception error)
            {
                if(roster.Trace!=null)roster.Trace.Event("host-move-readback-failed",
                    new {order.Sequence,id,group,phase,submitted,count,error=error.GetType().Name});
                throw;
            }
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

        // Only the original queue job may write orders. Neither accepting
        // an attack nor verifying its tail is evidence that damage occurred.
        ResultCode WithAttack(CommandEnvelope order,BattleUnits roster,P owner,P system,P manager,int revision,
            int group,AttackGoal goal,Action submit)
        {
            int index=0,count=0;
            bool submitted=false;
            string phase="preflight";
            ulong id=0;
            try
            {
                Action current=()=>QueueGuard(insideQueue && host && currentWorld()==owner &&
                    N.Static("Unity.Entities.World","get_DefaultGameObjectInjectionWorld")==owner &&
                    N.ValueCall(manager,"get_World")==owner && N.Call(system,"get_World")==owner &&
                    CommandSystem(owner)==system && N.Int(N.ValueCall(manager,"get_Version"))==revision);
                Action verify=()=>{
                    current();
                    phase="target";
                    QueueGuard(roster.UnitGeneration(order.Target)==goal.Token && goal.Enemy.Current() && goal.Enemy.Has(Enemy));
                    using(var health=goal.Enemy.Copy(Health))
                    using(var pose=goal.Enemy.Copy(Transform))
                    using(var position=Field(pose.Value,"Position",Vector))
                        QueueGuard(Read(health.Value,"currentHealth")>0 && Read(position.Value,"x")==goal.X &&
                            Read(position.Value,"z")==goal.Z && goal.Enemy.Current());
                    phase="selection";
                    QueueGuard(VerifyQueueSelection(system,owner,order,roster)==revision);
                    NativeFormation.Confirm(currentWorld,group);
                };
                int size=order.Targets.Length;
                QueueGuard(size>0 && size<=Protocol.MaxTargets);
                var tokens=new ulong[size];
                var prior=new List<PriorOrder>[size];
                for(int pass=0;pass<2;++pass)
                {
                    for(index=0;index<size;++index)
                    {
                        id=order.Targets[index];
                        count=0;
                        phase="actor";
                        if(!submitted)
                        {
                            tokens[index]=roster.UnitGeneration(id);
                            if(order.Append)prior[index]=new List<PriorOrder>();
                        }
                        ulong token=tokens[index];
                        var prefix=prior[index];
                        int keep=prefix==null?0:prefix.Count;
                        using(var unit=UnitBox(id,token))
                        {
                            phase="buffer";
                            int total=ReadUnitOrders(roster,id,manager,unit.Value,token,current,row=>{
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
                                    QueueGuard(actual==prefix[count].Group && prefix[count].Same(CopyPrior(row,actual)));
                                }
                                else
                                {
                                    phase="attack";
                                    QueueGuard(count==keep);
                                    VerifyQueue(row,group,goal.Token,"Attack",goal.X,goal.Z);
                                }
                                ++count;
                            });
                            phase="length";
                            QueueGuard(count==total && (!submitted || total==keep+1));
                            if(!submitted && order.Append && total==CommandCheckpoint.MaxOrdersPerUnit)
                                return ResultCode.QueueFull;
                        }
                    }
                    verify();
                    if(!submitted)
                    {
                        phase="submit";
                        submit();
                        submitted=true;
                    }
                }
                return ResultCode.Committed;
            }
            catch(Exception error)
            {
                if(roster.Trace!=null)roster.Trace.Event("host-attack-readback-failed",new {order.Sequence,
                    id,target=order.Target,group,phase,submitted,count,append=order.Append,error=error.GetType().Name});
                throw;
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
        void WithDestination(CommandEnvelope order,BattleUnits roster,P owner,P system,P ctx,P manager,
            int revision,P dep,int group,Action submit)
        {
            if(!DirectMove(order)){submit();return;}
            CheckDestination();
            Action current=()=>QueueGuard(insideQueue && host && currentWorld()==owner &&
                N.Static("Unity.Entities.World","get_DefaultGameObjectInjectionWorld")==owner &&
                N.ValueCall(manager,"get_World")==owner && N.Call(system,"get_World")==owner &&
                CommandSystem(owner)==system && N.Int(N.ValueCall(manager,"get_Version"))==revision);
            current();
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
                    pending=true;
                    ResolveDestination(system,ctx,dep,local,verify);
                    pending=false;
                    var points=new MovePoint[order.Targets.Length];
                    for(int i=0;i<points.Length;++i)
                    {
                        ulong id=order.Targets[i],token=roster.UnitGeneration(id);
                        QueueGuard(token!=0);
                        points[i].Token=token;
                        using(var actor=UnitBox(id,token))
                        {
                            try {ReadDestination(local,actor.Value,token,out points[i].X,out points[i].Z);}
                            catch(Exception error)
                            {
                                if(roster.Trace!=null)roster.Trace.Event("host-move-point-failed",
                                    new {order.Sequence,id,group,index=i,count=points.Length,error=error.GetType().Name});
                                throw;
                            }
                            ReadMoveQueue(order,roster,id,manager,actor.Value,token,group,points[i].X,points[i].Z,current,false);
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
                    for(int i=0;i<points.Length;++i)
                    {
                        ulong id=order.Targets[i];
                        var point=points[i];
                        QueueGuard(roster.UnitGeneration(id)==point.Token);
                        using(var actor=UnitBox(id,point.Token))
                            ReadMoveQueue(order,roster,id,manager,actor.Value,point.Token,group,point.X,point.Z,current,true);
                    }
                    QueueGuard(VerifyQueueSelection(system,owner,order,roster)==revision);
                    NativeFormation.Confirm(currentWorld,group);
                    verify();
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
