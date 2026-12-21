using System;
using System.IO;
using DnoCoop.Core;
using P = System.IntPtr;
using N = DnoCoop.Il2Cpp.Native;

namespace DnoCoop.Il2Cpp
{
    // Single-world adapter. ReadUnit supplies closed component copies from
    // the current slice. Nothing borrowed here survives the calling boundary.
    internal sealed class NativeBattle
    {
        const string Entity="Unity.Entities.Entity", Transform="Unity.Transforms.LocalTransform",
            Health="Components.Health", Vector="Unity.Mathematics.float3",
            Quaternion="Unity.Mathematics.quaternion", Rotation="Unity.Mathematics.float4",
            Manager="Unity.Entities.EntityManager";
        readonly bool host;
        readonly IBattleWorld world;
        readonly Action check;
        readonly Func<P> currentWorld;

        internal NativeBattle(bool host,IBattleWorld world,Action check,Func<P> currentWorld)
        {
            this.host=host;
            this.world=world;
            this.check=check;
            this.currentWorld=currentWorld;
            N.ExactMethod(N.Class(Manager),"Exists",false,"System.Boolean",Entity);
            N.ExactMethod(N.Class(Vector),"get_xz",false,"Unity.Mathematics.float2");
        }

        void Verify(ulong id,ulong token)
        {
            if(id==0 || token==0 || token!=world.UnitGeneration(id))
                throw new InvalidOperationException("Stale combat component");
        }

        N.Ref Get(ulong id,ulong token,UnitPart part)
        {
            Verify(id,token);
            var box=world.ReadUnit(id,token,part);
            if(box==null)throw new InvalidOperationException("Missing combat component");
            try
            {
                N.ExactObject(box.Value,N.Class(part==UnitPart.Entity ? Entity :
                    part==UnitPart.Health ? Health : Transform));
                Verify(id,token);
                return box;
            }
            catch { box.Dispose(); throw; }
        }

        static N.Ref Field(P box,string name,string type)
        {
            return new N.Ref(N.ExactObject(N.Field(box,name),N.Class(type)));
        }

        static float Read(P box,string name)
        {
            float v=N.Float(N.ExactObject(N.Field(box,name),N.Class("System.Single")));
            if(float.IsNaN(v) || float.IsInfinity(v)) throw new InvalidDataException("Non-finite combat value");
            return v;
        }

        // Read-only comparison at the job fence. In particular, a replica
        // must not "repair" a bad load by writing Health or moving an actor.
        internal void VerifyFrozen(MapReplica.Visual expected,ulong token)
        {
            ulong id=(ulong)expected.Id;
            using(var transform=Get(id,token,UnitPart.Transform))
            using(var position=Field(transform.Value,"Position",Vector))
            using(var hp=Get(id,token,UnitPart.Health))
            {
                if(Read(position.Value,"x")!=expected.X || Read(position.Value,"y")!=expected.Y ||
                    Read(position.Value,"z")!=expected.Z)
                    throw new InvalidOperationException("Frozen unit position changed");
                if(Read(hp.Value,"currentHealth")!=expected.Health)
                    throw new InvalidOperationException("Frozen unit health changed");
                Verify(id,token);
            }
        }

        internal StateRecord Capture(StateRecord state,ulong token)
        {
            if(!host) throw new InvalidOperationException("Replica cannot capture");
            using(var transform=Get(state.Id,token,UnitPart.Transform))
            using(var position=Field(transform.Value,"Position",Vector))
            using(var rotation=Field(transform.Value,"Rotation",Quaternion))
            using(var v=Field(rotation.Value,"value",Rotation))
            using(var hp=Get(state.Id,token,UnitPart.Health))
            {
                state.X=Read(position.Value,"x");
                state.Y=Read(position.Value,"y");
                state.Z=Read(position.Value,"z");
                state.RotationX=Read(v.Value,"x");
                state.RotationY=Read(v.Value,"y");
                state.RotationZ=Read(v.Value,"z");
                state.RotationW=Read(v.Value,"w");
                state.Health=Math.Max(0,Read(hp.Value,"currentHealth"));
                Verify(state.Id,token);
                return state;
            }
        }

        // Mutate only a local copy. Preserve Scale, and leave Health, AI and
        // death processing untouched. Presentation consumes the copy now.
        internal void Display(StateRecord state,ulong token)
        {
            if(host) throw new InvalidOperationException("Host cannot apply replica transform");
            using(var transform=Get(state.Id,token,UnitPart.Transform))
            using(var position=Field(transform.Value,"Position",Vector))
            using(var rotation=Field(transform.Value,"Rotation",Quaternion))
            using(var v=Field(rotation.Value,"value",Rotation))
            {
                N.PutFloat(position.Value,"x",state.X);
                N.PutFloat(position.Value,"y",state.Y);
                N.PutFloat(position.Value,"z",state.Z);
                N.PutFloat(v.Value,"x",state.RotationX);
                N.PutFloat(v.Value,"y",state.RotationY);
                N.PutFloat(v.Value,"z",state.RotationZ);
                N.PutFloat(v.Value,"w",state.RotationW);
                N.PutValue(rotation.Value,"value",v.Value);
                N.PutValue(transform.Value,"Rotation",rotation.Value);
                N.PutValue(transform.Value,"Position",position.Value);
                check();
                Verify(state.Id,token);
                world.DisplayUnit(state,token,transform.Value);
                Verify(state.Id,token);
            }
        }

        static CommandResult Reject(ResultCode reason)
        {
            return new CommandResult { Code=reason };
        }

        // PrepareAttack must check local command state, append capacity and
        // formation membership, and allocate the game's group ID. No queue
        // writes until Commit. Never derive the point or entity from the wire.
        internal CommandResult Commit(CommandEnvelope order,byte slot,BattleUnits roster)
        {
            if(!host) throw new InvalidOperationException("Replica cannot commit");
            check();
            if(order.Operation==Operation.AttackPoint)
            {
                if(order.Mode!=CommandMode.Replace)return Reject(ResultCode.UnsupportedState);
                float x=order.X,z=order.Z;
                if(float.IsNaN(x) || float.IsNaN(z) || Math.Abs(x)>10000 || Math.Abs(z)>10000)
                    return Reject(ResultCode.InvalidPosition);
                P ownerAtClick=currentWorld();
                using(var attackPoint=N.CreateGroundAttack(x,z))
                using(var positionCopy=Field(N.ExactObject(attackPoint.Value,N.Class("Components.RawComponents.InAttackPoint")),
                    "targetPoint","Unity.Mathematics.float2"))
                {
                    if(Read(positionCopy.Value,"x")!=x || Read(positionCopy.Value,"y")!=z)
                        throw new InvalidOperationException("Native point readback mismatch");
                    check();
                    if(currentWorld()!=ownerAtClick || !roster.ValidTargets(order))return Reject(ResultCode.InvalidTarget);
                    return world.Commit(order,slot,attackPoint.Value);
                }
            }
            if(order.Operation!=Operation.AttackTarget) return world.Commit(order,slot,P.Zero);
            ulong id=order.Target, token=roster.UnitGeneration(id);
            if(token==0 || !world.Targetable(id,token)) return Reject(ResultCode.InvalidTarget);
            int group;
            var status=world.PrepareAttack(order.Freeze(),slot,out group);
            if(status!=ResultCode.Committed) return Reject(status);
            check();
            P owner=currentWorld();
            using(var manager=new N.Ref(N.ExactObject(N.Call(owner,"get_EntityManager"),N.Class(Manager))))
            using(var entity=Get(id,token,UnitPart.Entity))
            using(var hp=Get(id,token,UnitPart.Health))
            using(var transform=Get(id,token,UnitPart.Transform))
            using(var position=Field(transform.Value,"Position",Vector))
            {
                if(N.ValueCall(manager.Value,"get_World")!=owner ||
                    N.ReadUInt64(N.Field(entity.Value,"m_RawData"))!=token)
                    throw new InvalidOperationException("Stale combat component");
                if(!N.Bool(N.ValueCall(manager.Value,"Exists",N.Unbox(entity.Value))) ||
                    Read(hp.Value,"currentHealth")<=0) return Reject(ResultCode.InvalidTarget);
                if(Math.Abs(Read(position.Value,"x"))>10000 || Math.Abs(Read(position.Value,"z"))>10000)
                    return Reject(ResultCode.InvalidPosition);
                using(var point=new N.Ref(N.ValueCall(position.Value,"get_xz")))
                using(var attack=new N.Ref(N.CreateAttack(group,entity.Value,point.Value)))
                {
                    check();
                    if(currentWorld()!=owner || !roster.ValidTargets(order) || !world.Targetable(id,token))
                        return Reject(ResultCode.InvalidTarget);
                    Verify(id,token);
                    return world.Commit(order,slot,attack.Value);
                }
            }
        }
    }
}
