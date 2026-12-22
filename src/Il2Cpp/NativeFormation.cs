using System;
using System.Collections.Generic;
using System.IO;
using DnoCoop.Core;
using N=DnoCoop.Il2Cpp.Native;
using P=System.IntPtr;

namespace DnoCoop.Il2Cpp
{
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
        const string Subgroups="Unity.Collections.NativeParallelMultiHashMap`2<"+Id+","+Id+">";
        const string Iterator="Unity.Collections.NativeParallelMultiHashMapIterator`1<"+Id+">";

        static void Require(bool ok)
        {
            if(!ok)throw new InvalidDataException("Missing native formation");
        }

        static void Verify(Func<P> current,P world,P manager,int version)
        {
            if(world==P.Zero || current()!=world || N.Static("Unity.Entities.World","get_DefaultGameObjectInjectionWorld")!=world ||
                N.ValueCall(manager,"get_World")!=world ||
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
                var layout=ReadLayout(factor.Value,density.Value);
                var plan=new FormationPlan{Width=layout.Width,ReferenceCount=layout.Count,
                    Density=layout.Density,Groups=selected.ToArray()};
                plan.Validate();
                return plan;
            }
        }

        // The v112 keys and results are ObjectId values, not Int32
        // parameters. Match the original adapter's first subgroup lookup.
        static HashSet<int> Resolve(P data,HashSet<int> prefabs)
        {
            var groups=new HashSet<int>();
            using(var map=new N.Ref(N.Field(data,"SubGroupMap")))
            {
                P type=Created(map.Value,Subgroups);
                P lookup=N.ExactMethod(type,"TryGetFirstValue",false,"System.Boolean",Id,Id+"&",Iterator+"&");
                P idType=N.Class(Id);
                Require(N.ParameterClass(lookup,0)==idType && N.ParameterClass(lookup,1)==idType);
                using(var result=new N.Ref(N.EmptyBox(idType)))
                using(var iterator=new N.Ref(N.EmptyBox(N.ParameterClass(lookup,2))))
                {
                    Require(N.BoxShape(iterator.Value)==Iterator);
                    foreach(int prefab in prefabs)
                    {
                        Require(prefab>0);
                        using(var key=N.AtomObjectId(prefab))
                        {
                            bool present=N.Bool(N.ExactObject(N.ValueCall(map.Value,"TryGetFirstValue",
                                N.Unbox(key.Value),N.Unbox(result.Value),N.Unbox(iterator.Value)),N.Class("System.Boolean")));
                            int group=present?N.Int(N.ExactObject(N.Field(result.Value,"value"),N.Class("System.Int32"))):prefab;
                            Require(group!=0);
                            groups.Add(group);
                        }
                    }
                }
            }
            return groups;
        }

        const string Counter="Unity.Collections.NativeReference`1<System.Int32>";
        const string Next=Container+"/GetGroupIdJob";

        static int ReadCounter(P value)
        {
            N.ExactMethod(Created(value,Counter),"get_Value",false,"System.Int32");
            return N.Int(N.ExactObject(N.ValueCall(value,"get_Value"),N.Class("System.Int32")));
        }

        // Host only. Never reset a live counter after an order is rejected.
        internal static int Reserve(Func<P> current,Action guard)
        {
            guard();
            P world=current();
            Require(world!=P.Zero && N.Static("Unity.Entities.World","get_DefaultGameObjectInjectionWorld")==world &&
                N.FieldShape(Container,"GroupId")==Counter && N.FieldShape(Next,"GroupId")==Counter);
            P job=N.Class(Next);
            N.ExactMethod(job,"Execute",false,"System.Void");
            N.ExactMethod(N.Class(Manager),"CompleteAllTrackedJobs",false,"System.Void");
            using(var manager=new N.Ref(N.ExactObject(N.Call(world,"get_EntityManager"),N.Class(Manager))))
            {
                P m=manager.Value;
                int version=N.Int(N.ValueCall(m,"get_Version"));
                Verify(current,world,m,version);
                N.ValueCall(m,"CompleteAllTrackedJobs");
                guard();
                Verify(current,world,m,version);
                return Read(current,data=>{
                    using(var counter=new N.Ref(N.Field(data,"GroupId")))
                    using(var operation=new N.Ref(N.EmptyBox(job)))
                    {
                        int previous=ReadCounter(counter.Value);
                        Require(previous>=0 && previous<int.MaxValue);
                        N.PutValue(operation.Value,"GroupId",counter.Value);
                        using(var assigned=new N.Ref(N.Field(operation.Value,"GroupId")))
                            Require(ReadCounter(assigned.Value)==previous);
                        guard();
                        Verify(current,world,m,version);
                        N.ValueCall(operation.Value,"Execute");
                        Verify(current,world,m,version);
                        int next=ReadCounter(counter.Value);
                        if(next!=previous+1)throw new InvalidOperationException("Native order group mismatch");
                        return next;
                    }
                });
            }
        }

        internal static void Confirm(Func<P> current,int group)
        {
            int actual=Read(current,data=>{
                using(var counter=new N.Ref(N.Field(data,"GroupId")))return ReadCounter(counter.Value);
            });
            if(group<=0 || actual!=group)throw new InvalidOperationException("Native order group mismatch");
        }

        struct Layout
        {
            internal int Width,Count;
            internal float Density;
            internal bool SameFactor(Layout other){return Width==other.Width && Count==other.Count;}
            internal bool Same(Layout other){return SameFactor(other) && Density==other.Density;}
        }

        static Layout ReadLayout(P factor,P density)
        {
            using(var pair=new N.Ref(N.ExactObject(N.ValueCall(factor,"get_Value"),N.Class(Pair))))
            {
                float value=N.Float(N.ExactObject(N.ValueCall(density,"get_Value"),N.Class("System.Single")));
                Require(!float.IsNaN(value) && !float.IsInfinity(value));
                return new Layout{Width=N.Int(N.Field(pair.Value,"x")),Count=N.Int(N.Field(pair.Value,"y")),Density=value};
            }
        }

        static void WriteFactor(P reference,Layout value)
        {
            using(var pair=new N.Ref(N.EmptyBox(N.Class(Pair))))
            {
                N.PutInt(pair.Value,"x",value.Width);
                N.PutInt(pair.Value,"y",value.Count);
                N.ValueCall(reference,"set_Value",N.Unbox(pair.Value));
            }
        }

        static unsafe void WriteDensity(P reference,float value)
        {
            N.ValueCall(reference,"set_Value",(P)(&value));
        }

        static bool RestoreLayout(P live,Action guard,P factor,P density,Layout original,Layout requested,bool completed)
        {
            using(var width=new N.Ref(N.Field(live,"FormationFactor")))
            using(var spacing=new N.Ref(N.Field(live,"FormationDensity")))
            {
                P a=width.Value,b=spacing.Value;
                if(!N.SameFormationReference(factor,a,Pair) || !N.SameFormationReference(density,b,"System.Single") ||
                    Created(a,Width)!=N.ObjectClass(factor) || Created(b,Density)!=N.ObjectClass(density))
                    throw new InvalidOperationException("Formation references replaced");
                var observed=ReadLayout(a,b);
                guard();
                try
                {
                    if(!original.SameFactor(requested) && observed.SameFactor(requested))WriteFactor(a,original);
                }
                finally
                {
                    guard();
                    if(original.Density!=requested.Density && observed.Density==requested.Density)
                        WriteDensity(b,original.Density);
                }
                if(!ReadLayout(a,b).Same(original) || completed && !observed.Same(requested))
                    throw new InvalidOperationException("Formation settings drifted");
                return true;
            }
        }

        // Formation jobs consult the singleton even with a private utility.
        // Restore the host's local settings before the queue job. Never write
        // through an old reference or overwrite a newer edit during cleanup.
        internal static void WithLayout(Func<P> current,Action guard,FormationPlan plan,Action prepare,Action drain)
        {
            guard();
            plan.Validate();
            Require(N.FieldShape(Container,"FormationFactor")==Width && N.FieldShape(Container,"FormationDensity")==Density &&
                N.FieldShape(Pair,"x")=="System.Int32" && N.FieldShape(Pair,"y")=="System.Int32");
            var requested=new Layout{Width=plan.Width,Count=plan.ReferenceCount,Density=plan.Density};
            Read(current,data=>{
                using(var factor=new N.Ref(N.Field(data,"FormationFactor")))
                using(var density=new N.Ref(N.Field(data,"FormationDensity")))
                {
                    P f=factor.Value,d=density.Value;
                    P ft=Created(f,Width),dt=Created(d,Density);
                    Require(N.SameFormationReference(f,f,Pair) && N.SameFormationReference(d,d,"System.Single"));
                    N.ExactMethod(ft,"get_Value",false,Pair);
                    N.ExactMethod(dt,"get_Value",false,"System.Single");
                    var original=ReadLayout(f,d);
                    bool resize=!requested.SameFactor(original),space=requested.Density!=original.Density;
                    if(resize)N.ExactMethod(ft,"set_Value",false,"System.Void",Pair);
                    if(space)N.ExactMethod(dt,"set_Value",false,"System.Void","System.Single");
                    guard();
                    bool running=false,completed=false;
                    try
                    {
                        if(resize)WriteFactor(f,requested);
                        if(space)WriteDensity(d,requested.Density);
                        if(!ReadLayout(f,d).Same(requested))
                            throw new InvalidOperationException("Formation settings not applied");
                        guard();
                        running=true;
                        prepare();
                        running=false;
                        completed=true;
                    }
                    finally
                    {
                        guard();
                        if(running)drain();
                        guard();
                        Read(current,live=>RestoreLayout(live,guard,f,d,original,requested,completed));
                    }
                    return true;
                }
            });
            guard();
        }

        internal static HashSet<int> Groups(Func<P> current,HashSet<int> prefabs)
        {
            return Read(current,data=>Resolve(data,prefabs));
        }

        // Read the player's current layout at confirmation, before retiring
        // the event and independently of the host's selection at execution.
        internal static FormationPlan Capture(NativeWorldBinding world,ulong[] ids,Func<ulong,int> prefab)
        {
            Require(world!=null && world.Matches() && ids!=null && ids.Length>0 && ids.Length<=100000);
            Require(N.FieldShape(Container,"PriorityMap")==Order && N.FieldShape(Container,"AlignUnitHashSet")==Set &&
                N.FieldShape(Container,"FormationFactor")==Width && N.FieldShape(Container,"FormationDensity")==Density &&
                N.FieldShape(Pair,"x")=="System.Int32" && N.FieldShape(Pair,"y")=="System.Int32");
            var selected=new HashSet<int>();
            foreach(ulong id in ids)
            {
                int key=prefab(id);
                Require(key>0);
                selected.Add(key);
            }
            return Read(()=>world.Matches()?world.Root.Value:P.Zero,data=>{
                var groups=Resolve(data,selected);
                Require(groups.Count<=FormationPlan.MaxGroups);
                return Copy(data,groups);
            });
        }

        static T Read<T>(Func<P> current,Func<P,T> read)
        {
            P world=current();
            Require(world!=P.Zero && N.FieldShape(Environment,"Container")==Container &&
                N.FieldShape(Container,"SubGroupMap")==Subgroups);
            using(var manager=new N.Ref(N.ExactObject(N.Call(world,"get_EntityManager"),N.Class(Manager))))
            using(var types=new NativeComponents(new[]{Environment}))
            {
                P m=manager.Value;
                int version=N.Int(N.ValueCall(m,"get_Version"));
                Verify(current,world,m,version);
                using(var entity=NativeComponents.Single(m,Environment,"Missing native formation"))
                using(var debug=new N.Ref(N.ExactObject(N.ValueCall(m,"get_Debug"),N.Class(Manager+"/EntityManagerDebug"))))
                {
                    P e=entity.Value;
                    Require(N.Bool(N.ValueCall(m,"Exists",N.Unbox(e))) && types.Has(m,e,Environment));
                    using(var value=types.Read(debug.Value,e,Environment,"Missing formation environment"))
                    using(var data=new N.Ref(N.ExactObject(N.Field(value.Value,"Container"),N.Class(Container))))
                    {
                        var plan=read(data.Value);
                        Verify(current,world,m,version);
                        Require(N.Bool(N.ValueCall(m,"Exists",N.Unbox(e))) && types.Has(m,e,Environment));
                        return plan;
                    }
                }
            }
        }
    }
}
