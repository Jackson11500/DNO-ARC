using System;
using System.Collections.Generic;
using System.IO;
using DnoCoop.Core;
using N=DnoCoop.Il2Cpp.Native;
using P=System.IntPtr;

namespace DnoCoop.Il2Cpp
{
    // Only at the original, job-free confirmation. Read the player's current
    // layout before retiring the event, never when the remote request arrives.
    internal static class NativeFormation
    {
        const string Environment="Components.SharedContainerSingletons.FormationEnvironmentSingleton";
        const string Container="Utility.NativeContainers.FormationEnvironmentContainer";
        const string Id="Door407.DOTS.Core.Runtime.Components.ObjectId",Pair="Unity.Mathematics.int2";
        const string Order="Unity.Collections.NativeArray`1<"+Id+">";
        const string Set="Unity.Collections.NativeParallelHashSet`1<"+Id+">";
        const string Width="Unity.Collections.NativeReference`1<"+Pair+">";
        const string Density="Unity.Collections.NativeReference`1<System.Single>";
        const string Manager="Unity.Entities.EntityManager";

        static void Require(bool ok)
        {
            if(!ok)throw new InvalidDataException("Missing native formation");
        }

        static void Verify(NativeWorldBinding world,P manager,int version)
        {
            if(!world.Matches() || N.ValueCall(manager,"get_World")!=world.Root.Value ||
                N.Int(N.ValueCall(manager,"get_Version"))!=version)
                throw new InvalidOperationException("Formation world changed");
        }

        static P Created(P value,string shape)
        {
            Require(N.BoxShape(value)==shape);
            P type=N.ObjectClass(value);
            N.ValueClass(type);
            N.ExactMethod(type,"get_IsCreated",false,"System.Boolean");
            Require(N.Bool(N.ValueCall(value,"get_IsCreated")));
            return type;
        }

        static unsafe FormationPlan Copy(P data,HashSet<int> requested)
        {
            using(var priorities=new N.Ref(N.Field(data,"PriorityMap")))
            using(var align=new N.Ref(N.Field(data,"AlignUnitHashSet")))
            using(var factor=new N.Ref(N.Field(data,"FormationFactor")))
            using(var density=new N.Ref(N.Field(data,"FormationDensity")))
            {
                P list=Created(priorities.Value,Order);
                N.ExactMethod(list,"get_Length",false,"System.Int32");
                N.ExactMethod(list,"get_Item",false,Id,"System.Int32");
                N.ExactMethod(Created(align.Value,Set),"Contains",false,"System.Boolean",Id);
                N.ExactMethod(Created(factor.Value,Width),"get_Value",false,Pair);
                N.ExactMethod(Created(density.Value,Density),"get_Value",false,"System.Single");
                int count=N.Int(N.ValueCall(priorities.Value,"get_Length"));
                Require(count>=requested.Count && count<=100000);
                var selected=new List<FormationGroup>(requested.Count);
                for(int i=0;i<count && requested.Count!=0;i++)
                {
                    int index=i;
                    using(var key=new N.Ref(N.ExactObject(N.ValueCall(priorities.Value,"get_Item",(P)(&index)),N.Class(Id))))
                    {
                        int id=N.Int(N.Field(key.Value,"value"));
                        if(requested.Remove(id))
                            selected.Add(new FormationGroup{ObjectId=id,
                                Align=N.Bool(N.ValueCall(align.Value,"Contains",N.Unbox(key.Value)))});
                    }
                }
                Require(requested.Count==0);
                using(var pair=new N.Ref(N.ExactObject(N.ValueCall(factor.Value,"get_Value"),N.Class(Pair))))
                {
                    var plan=new FormationPlan{Width=N.Int(N.Field(pair.Value,"x")),ReferenceCount=N.Int(N.Field(pair.Value,"y")),
                        Density=N.Float(N.ExactObject(N.ValueCall(density.Value,"get_Value"),N.Class("System.Single"))),
                        Groups=selected.ToArray()};
                    plan.Validate();
                    return plan;
                }
            }
        }

        internal static FormationPlan Capture(NativeWorldBinding world,ulong[] ids,Func<ulong,int> group)
        {
            Require(world!=null && world.Matches() && ids!=null && ids.Length>0 && ids.Length<=100000);
            Require(N.FieldShape(Environment,"Container")==Container &&
                N.FieldShape(Container,"PriorityMap")==Order && N.FieldShape(Container,"AlignUnitHashSet")==Set &&
                N.FieldShape(Container,"FormationFactor")==Width && N.FieldShape(Container,"FormationDensity")==Density &&
                N.FieldShape(Pair,"x")=="System.Int32" && N.FieldShape(Pair,"y")=="System.Int32");
            using(var manager=new N.Ref(N.ExactObject(N.Call(world.Root.Value,"get_EntityManager"),N.Class(Manager))))
            using(var types=new NativeComponents(new[]{Environment}))
            {
                P m=manager.Value;
                int version=N.Int(N.ValueCall(m,"get_Version"));
                Verify(world,m,version);
                var requested=new HashSet<int>();
                foreach(var id in ids)
                {
                    int key=group(id);
                    Require(key!=0);
                    requested.Add(key);
                    Require(requested.Count<=FormationPlan.MaxGroups);
                }
                Verify(world,m,version);
                using(var entity=NativeComponents.Single(m,Environment,"Missing native formation"))
                using(var debug=new N.Ref(N.ExactObject(N.ValueCall(m,"get_Debug"),N.Class(Manager+"/EntityManagerDebug"))))
                {
                    P e=entity.Value;
                    Require(N.Bool(N.ValueCall(m,"Exists",N.Unbox(e))) && types.Has(m,e,Environment));
                    using(var value=types.Read(debug.Value,e,Environment,"Missing formation environment"))
                    using(var data=new N.Ref(N.ExactObject(N.Field(value.Value,"Container"),N.Class(Container))))
                    {
                        var plan=Copy(data.Value,requested);
                        Verify(world,m,version);
                        Require(N.Bool(N.ValueCall(m,"Exists",N.Unbox(e))) && types.Has(m,e,Environment));
                        return plan;
                    }
                }
            }
        }
    }
}
