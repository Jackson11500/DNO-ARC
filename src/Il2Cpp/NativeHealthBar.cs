using System;
using N=DnoCoop.Il2Cpp.Native;
using P=System.IntPtr;

namespace DnoCoop.Il2Cpp
{
    // The renderer is a separate, locally referenced entity. Its fill is
    // optional and need not equal current health / maximum health.
    internal static class NativeHealthBar
    {
        internal const string Reference="Components.HealthBarReference",Fill="Components.BarFillPercent";
        const string Entity="Unity.Entities.Entity",Parent="Unity.Transforms.Parent";

        static void Require(bool valid)
        {
            if(!valid)throw new InvalidOperationException("Invalid native health bar");
        }

        internal static void Contract()
        {
            Require(N.FieldShape(Reference,"Bar")==Entity && N.FieldShape(Fill,"Value")=="System.Single" &&
                N.FieldShape(Parent,"Value")==Entity);
        }

        static ulong Raw(P entity){return N.ReadUInt64(N.Field(entity,"m_RawData"));}

        internal static N.Ref Linked(NativeComponents types,P debug,P actor)
        {
            using(var link=types.Read(debug,actor,Reference,"Invalid native health bar"))
                return new N.Ref(N.ExactObject(N.Field(link.Value,"Bar"),N.Class(Entity)));
        }

        internal static void Target(NativeComponents types,P manager,P debug,P target,ulong owner,ulong token)
        {
            Require(token!=0 && token!=owner && Raw(target)==token && N.Bool(N.ValueCall(manager,"Exists",N.Unbox(target))) &&
                !types.Has(manager,target,"Unity.Entities.Prefab") && !types.Has(manager,target,"Components.Unit") &&
                !types.Has(manager,target,"Components.BuildingBase") && !types.Has(manager,target,"Components.Health") &&
                types.Has(manager,target,Fill));
            if(types.Has(manager,target,Parent))
            {
                using(var parent=types.Read(debug,target,Parent,"Invalid native health bar"))
                using(var entity=new N.Ref(N.ExactObject(N.Field(parent.Value,"Value"),N.Class(Entity))))
                    Require(Raw(entity.Value)==owner);
            }
        }

        static float ReadValue(P copy)
        {
            float value=N.Float(N.ExactObject(N.Field(copy,"Value"),N.Class("System.Single")));
            Require(value>=0 && value<=1);
            return value;
        }

        internal static float? Capture(NativeComponents types,P manager,P debug,P actor,ulong owner)
        {
            if(!types.Has(manager,actor,Reference))return null;
            using(var bar=Linked(types,debug,actor))
            {
                P target=bar.Value;
                ulong token=Raw(target);
                if(token==0)return null;
                Target(types,manager,debug,target,owner,token);
                using(var copy=types.Read(debug,target,Fill,"Invalid native health bar"))
                {
                    float value=ReadValue(copy.Value);
                    Require(N.Bool(N.ValueCall(manager,"Exists",N.Unbox(target))));
                    return value;
                }
            }
        }

        internal static bool Display(NativeComponents types,P manager,P debug,P actor,ulong owner,float amount,
            Action check,Func<N.Ref> setter)
        {
            if(!types.Has(manager,actor,Reference))return false;
            using(var bar=Linked(types,debug,actor))
            {
                P target=bar.Value;
                ulong token=Raw(target);
                if(token==0)return false;
                Require(amount>=0 && amount<=1);
                Target(types,manager,debug,target,owner,token);
                using(var copy=types.Read(debug,target,Fill,"Invalid native health bar"))
                {
                    if(ReadValue(copy.Value)==amount)return false;
                    N.PutFloat(copy.Value,"Value",amount);
                    Action fence=delegate {
                        check();
                        Require(types.Has(manager,actor,Reference));
                        using(var current=Linked(types,debug,actor))Require(Raw(current.Value)==token);
                        Target(types,manager,debug,target,owner,token);
                    };
                    NativeLoad.WriteBar(setter(),manager,target,copy.Value,fence);
                }
                using(var actual=types.Read(debug,target,Fill,"Invalid native health bar"))
                    if(ReadValue(actual.Value)!=amount)throw new InvalidOperationException("Replica health bar readback mismatch");
                check();
                return true;
            }
        }
    }
}
