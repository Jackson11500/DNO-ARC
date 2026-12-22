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

        static void Inspect(NativeWorldBinding world,NativeSaveFacts facts,Action guard,SessionTrace trace)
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
                trace.Event(menu?"menu-prefabs":"opening-prefabs",new {types=kinds.Count,available=capacity});
            }
            catch
            {
                trace.Event(menu?"menu-prefabs-failed":"opening-prefabs-failed",new {stage,prefab});
                throw;
            }
        }
    }
}
