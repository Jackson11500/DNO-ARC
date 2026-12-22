using System;
using System.Collections.Generic;
using System.IO;
using P=System.IntPtr;
using N=DnoCoop.Il2Cpp.Native;

namespace DnoCoop.Il2Cpp
{
    // Read only the local game's prefab registry. Neither the serialized
    // object id nor a peer's entity/token is an authority for local lookup.
    internal static class NativePrefabs
    {
        const string Registry="Door407.DOTS.Core.Runtime.Components.PrefabsMapSingleton",
            Id="Door407.DOTS.Core.Runtime.Components.ObjectId", Entity="Unity.Entities.Entity",
            Manager="Unity.Entities.EntityManager", Prefab="Unity.Entities.Prefab",
            Building="Components.BuildingBase", Unit="Components.Unit",
            Map="Unity.Collections.NativeParallelHashMap`2<"+Id+","+Entity+">";

        static void Require(bool valid)
        {
            if(!valid)throw new InvalidDataException("Invalid local opening prefab");
        }

        static void CheckWorld(NativeWorldBinding world,P manager,int revision)
        {
            Require(world.Matches() && N.ValueCall(manager,"get_World")==world.Root.Value &&
                N.Int(N.ValueCall(manager,"get_Version"))==revision);
        }

        static bool Exists(P manager,P entity)
        {
            return N.Bool(N.ValueCall(manager,"Exists",N.Unbox(entity)));
        }

        // Do not promise a usable guest loader until the current menu
        // exposes a live registry. Never retain a map across a scene change.
        internal static void CheckMenu(NativeWorldBinding world,Action guard,SessionTrace trace)
        {
            Inspect(world,null,guard,trace);
        }

        internal static void Check(NativeWorldBinding world,NativeSaveFacts facts,Action guard,SessionTrace trace)
        {
            Require(facts!=null);
            Inspect(world,facts,guard,trace);
        }

        const string Enemy="Components.Enemy",Transform="Unity.Transforms.LocalTransform",
            Parent="Unity.Transforms.Parent",Group="Unity.Entities.LinkedEntityGroup";

        static ulong Token(P box)
        {
            return N.ReadUInt64(N.Field(N.ExactObject(box,N.Class(Entity)),"m_RawData"));
        }

        static ulong Bar(NativeComponents types,P manager,P debug,P entity)
        {
            if(!types.Has(manager,entity,NativeHealthBar.Reference))return 0;
            using(var link=types.Read(debug,entity,NativeHealthBar.Reference))
            using(var bar=new N.Ref(N.ExactObject(N.Field(link.Value,"Bar"),N.Class(Entity))))
                return Token(bar.Value);
        }

        // Copy the template box while the registry is stable. Do not retain
        // a live native map across the structural change or into another tick.
        static N.Ref Template(NativeWorldBinding world,int kind,Action guard,bool building)
        {
            N.Ref copy=null;
            try
            {
                Inspect(world,null,guard,null,kind,entity=>copy=new N.Ref(entity),building);
                Require(copy!=null);
                return copy;
            }
            catch {if(copy!=null)copy.Dispose();throw;}
        }

        // No remote entity or resource can be supplied to Instantiate.
        // Instantiation can create linked children. If a readback fails,
        // abort this replica and let the original world unloader clean up.
        internal static ulong CreateUnit(NativeWorldBinding world,int kind,bool enemy,Action guard,
            Action<P,ulong?> register,SessionTrace trace)
        {
            return CreateRoot(world,kind,enemy,false,guard,register,trace);
        }

        internal static ulong CreateConstruction(NativeWorldBinding world,int kind,Action guard,
            Action<P> register,SessionTrace trace)
        {
            Require(register!=null);
            return CreateRoot(world,kind,false,true,guard,(entity,bar)=>register(entity),trace);
        }

        static ulong CreateRoot(NativeWorldBinding world,int kind,bool enemy,bool building,Action guard,
            Action<P,ulong?> register,SessionTrace trace)
        {
            string phase="boundary";
            string root=building?Building:Unit;
            try
            {
                guard();
                Require(world!=null && world.Matches() && kind>0 && register!=null);
                N.ExactMethod(N.Class(Manager),"CompleteAllTrackedJobs",false,"System.Void");
                N.ExactMethod(N.Class(Manager),"Instantiate",false,Entity,Entity);
                using(var owner=new N.Ref(N.ExactObject(N.Call(world.Root.Value,"get_EntityManager"),N.Class(Manager))))
                using(var types=new NativeComponents(new[]{Prefab,Id,Unit,Enemy,Transform,Parent,Building,
                    Group,NativeHealthBar.Reference,NativeHealthBar.Fill,"Components.Health"}))
                {
                    P m=owner.Value;
                    Require(N.ValueCall(m,"get_World")==world.Root.Value);
                    N.ValueCall(m,"CompleteAllTrackedJobs");
                    guard();
                    int before=N.Int(N.ValueCall(m,"get_Version"));
                    phase="template";
                    NativeHealthBar.Contract();
                    using(var template=Template(world,kind,guard,building))
                    {
                        P source=template.Value;
                        ulong original=Token(source),bar;
                        CheckWorld(world,m,before);
                        Require(original!=0 && Exists(m,source) && types.Has(m,source,Prefab) &&
                            types.Has(m,source,root) && types.Has(m,source,Enemy)==enemy &&
                            types.Has(m,source,Transform) && !types.Has(m,source,Parent));
                        using(var debug=new N.Ref(N.ExactObject(N.ValueCall(m,"get_Debug"),N.Class(Manager+"/EntityManagerDebug"))))
                            bar=Bar(types,m,debug.Value,source);
                        guard();
                        CheckWorld(world,m,before);
                        phase="instantiate";
                        using(var instance=new N.Ref(N.ExactObject(N.ValueCall(m,"Instantiate",N.Unbox(source)),N.Class(Entity))))
                        {
                            guard();
                            int after=N.Int(N.ValueCall(m,"get_Version"));
                            CheckWorld(world,m,after);
                            P e=instance.Value;
                            ulong local=Token(e);
                            // null leaves ownership with the full display adapter.
                            // A zero identifies a standalone instance, never a missing child.
                            ulong? simpleBar=null;
                            phase="instance";
                            Require(local!=0 && local!=original && local!=bar && Exists(m,source) && Exists(m,e) &&
                                types.Has(m,e,root) && types.Has(m,e,Transform) && types.Has(m,e,Id) &&
                                types.Has(m,e,Enemy)==enemy && !types.Has(m,e,Prefab) &&
                                !types.Has(m,e,building?Unit:Building) && !types.Has(m,e,Parent));
                            using(var debug=new N.Ref(N.ExactObject(N.ValueCall(m,"get_Debug"),N.Class(Manager+"/EntityManagerDebug"))))
                            using(var id=types.Read(debug.Value,e,Id))
                            {
                                Require(N.Int(N.ExactObject(N.Field(id.Value,"value"),N.Class("System.Int32")))==kind);
                                phase="bar";
                                ulong child=Bar(types,m,debug.Value,e);
                                Require((child==0)==(bar==0));
                                if(!building && child==0 && !types.Has(m,e,NativeHealthBar.Reference) &&
                                    !types.Has(m,e,Group))simpleBar=0;
                                if(child!=0)
                                {
                                    Require(child!=bar && child!=local && child!=original && types.Has(m,e,Group) &&
                                        N.FieldShape(Group,"Value")==Entity);
                                    int matches=0,roots=0,items=0;
                                    bool rootFirst=false;
                                    using(var linked=new NativeReadBuffer(Group))
                                        linked.Read(m,e,4096,()=>CheckWorld(world,m,after),item=>{
                                            ulong member=Token(N.Field(item,"Value"));
                                            if(items++==0)rootFirst=member==local;
                                            if(member==child)++matches;
                                            if(member==local)++roots;
                                        });
                                    Require(roots==1 && matches==1 &&
                                        NativeHealthBar.Capture(types,m,debug.Value,e,local).HasValue);
                                    if(!building && items==2 && rootFirst)
                                    using(var display=NativeHealthBar.Linked(types,debug.Value,e))
                                    {
                                        Require(Token(display.Value)==child);
                                        if(!types.Has(m,display.Value,Group))simpleBar=child;
                                    }
                                }
                            }
                            guard();
                            CheckWorld(world,m,after);
                            Require(Exists(m,e) && Token(e)==local);
                            phase="register";
                            register(e,simpleBar);
                            guard();
                            CheckWorld(world,m,after);
                            Require(Exists(m,e) && Token(e)==local);
                            if(!building && trace!=null && trace.Sample(37))
                                trace.Event("spawn-instantiated",new {prefab=kind,enemy,linkedBar=bar!=0});
                            return local;
                        }
                    }
                }
            }
            catch(Exception error)
            {
                if(trace!=null)trace.Event(building?"construction-create-failed":"spawn-create-failed",new {phase,prefab=kind,enemy,error=error.GetType().Name});
                throw new InvalidOperationException((building?"Cannot instantiate replica building at ":"Cannot instantiate replica infantry at ")+phase,error);
            }
        }

        static void Inspect(NativeWorldBinding world,NativeSaveFacts facts,Action guard,SessionTrace trace,
            int objectId=0,Action<P> template=null,bool building=false)
        {
            bool menu=facts==null;
            string stage="types";
            int prefab=0,capacity=0;
            try
            {
                guard();
                Require(world!=null && world.Matches() &&
                    N.FieldShape(Registry,"PrefabsMap")==Map && N.FieldShape(Id,"value")=="System.Int32");
                var kinds=new Dictionary<int,string>();
                if(template!=null)kinds.Add(objectId,building?Building:Unit);
                if(!menu)foreach(var item in facts.References.Values)
                {
                    if(item.Kind!="units" && item.Kind!="buildings")continue;
                    prefab=item.ObjectId.GetValueOrDefault();
                    string kind=item.Kind=="units"?Unit:Building;
                    string seen;
                    Require(prefab>0 && (!kinds.TryGetValue(prefab,out seen) || seen==kind));
                    kinds[prefab]=kind;
                }
                prefab=0;
                stage="manager";
                using(var types=new NativeComponents(new[]{Registry,Prefab,Id,Unit,Building}))
                using(var owner=new N.Ref(N.ExactObject(N.Call(world.Root.Value,"get_EntityManager"),N.Class(Manager))))
                {
                    P m=owner.Value;
                    int version=N.Int(N.ValueCall(m,"get_Version"));
                    CheckWorld(world,m,version);
                    stage="singleton";
                    using(var source=NativeComponents.Single(m,Registry,"Invalid local opening prefab"))
                    using(var debug=new N.Ref(N.ExactObject(N.ValueCall(m,"get_Debug"),N.Class(Manager+"/EntityManagerDebug"))))
                    {
                        CheckWorld(world,m,version);
                        Require(Exists(m,source.Value) && types.Has(m,source.Value,Registry));
                        stage="registry";
                        using(var table=types.Read(debug.Value,source.Value,Registry))
                        using(var map=new N.Ref(N.Field(table.Value,"PrefabsMap")))
                        {
                            P value=map.Value;
                            Require(N.BoxShape(value)==Map);
                            P type=N.ObjectClass(value);
                            N.ValueClass(type);
                            N.ExactMethod(type,"get_IsCreated",false,"System.Boolean");
                            N.ExactMethod(type,"Count",false,"System.Int32");
                            N.ExactMethod(type,"ContainsKey",false,"System.Boolean",Id);
                            N.ExactMethod(type,"get_Item",false,Entity,Id);
                            Require(N.Bool(N.ValueCall(value,"get_IsCreated")));
                            int count=N.Int(N.ValueCall(value,"Count"));
                            capacity=count;
                            Require(count>=kinds.Count && count>0);
                            var used=new HashSet<ulong>();
                            foreach(var entry in kinds)
                            {
                                prefab=entry.Key;
                                stage="lookup";
                                CheckWorld(world,m,version);
                                using(var key=N.AtomObjectId(prefab))
                                {
                                    Require(N.Bool(N.ValueCall(value,"ContainsKey",N.Unbox(key.Value))));
                                    using(var local=new N.Ref(N.ExactObject(N.ValueCall(value,"get_Item",N.Unbox(key.Value)),N.Class(Entity))))
                                    {
                                        P e=local.Value;
                                        stage="entity";
                                        ulong token=N.ReadUInt64(N.Field(e,"m_RawData"));
                                        Require(token!=0 && used.Add(token) && Exists(m,e) &&
                                            types.Has(m,e,Prefab) && types.Has(m,e,entry.Value) &&
                                            !types.Has(m,e,entry.Value==Unit?Building:Unit) && types.Has(m,e,Id));
                                        stage="identity";
                                        using(var id=types.Read(debug.Value,e,Id))
                                            Require(N.Int(N.ExactObject(N.Field(id.Value,"value"),N.Class("System.Int32")))==prefab);
                                        if(template!=null)template(e);
                                    }
                                }
                            }
                            stage="finish";
                            CheckWorld(world,m,version);
                            Require(Exists(m,source.Value) && N.Bool(N.ValueCall(value,"get_IsCreated")) &&
                                count==N.Int(N.ValueCall(value,"Count")));
                        }
                    }
                    CheckWorld(world,m,version);
                }
                guard();
                if(trace!=null)trace.Event(menu?"menu-prefabs":"opening-prefabs",new {types=kinds.Count,available=capacity});
            }
            catch
            {
                if(trace!=null)trace.Event(menu?"menu-prefabs-failed":"opening-prefabs-failed",new {stage,prefab});
                throw;
            }
        }
    }
}
