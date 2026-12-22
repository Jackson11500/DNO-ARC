using System;
using System.Collections.Generic;
using System.IO;
using P=System.IntPtr;
using N=DnoCoop.Il2Cpp.Native;

namespace DnoCoop.Il2Cpp
{
    // Synchronous only: a delayed callback must use its own captured selection.
    // Query and NativeArray<Entity> belong to this dispatch, not the session.
    internal sealed class NativeSelection
    {
        const string Selected="Components.RawComponents.Selected",Entity="Unity.Entities.Entity",
            ArrayType="Unity.Collections.NativeArray`1<Unity.Entities.Entity>",
            Handle="Unity.Collections.AllocatorManager/AllocatorHandle";
        readonly N.SingletonReader queries=new N.SingletonReader();
        readonly P array,allocator,entity;
        internal NativeSelection()
        {
            entity=N.Class(Entity);
            P toArray=N.ExactMethod(N.Class("Unity.Entities.EntityQuery"),"ToEntityArray",false,ArrayType,Handle);
            array=N.ReturnClass(toArray);
            allocator=N.ParameterClass(toArray,0);
            foreach(P type in new[]{array,allocator,entity,N.Class(Selected)})N.ValueClass(type);
            N.ExactMethod(array,"get_Length",false,"System.Int32");
            N.ExactMethod(array,"get_Item",false,Entity,"System.Int32");
            N.ExactMethod(array,"get_IsCreated",false,"System.Boolean");
            N.ExactMethod(array,"Dispose",false,"System.Void");
        }

        static void Verify(NativeWorldBinding world,P manager,int revision)
        {
            if(!world.Matches() || N.ValueCall(manager,"get_World")!=world.Root.Value ||
                N.Int(N.ValueCall(manager,"get_Version"))!=revision)
                throw new InvalidOperationException("Command world changed");
        }

        static int Count(P query)
        {
            int n=N.Int(N.ValueCall(query,"CalculateEntityCount"));
            if(n<0 || n>100000)throw new InvalidDataException("Invalid selection count");
            return n;
        }

        static void Release(P value,N.Ref pin)
        {
            try {N.ValueCall(value,"Dispose");}
            finally {if(pin!=null)pin.Dispose();}
        }

        internal ulong[] Read(NativeWorldBinding world,P manager,int revision,ulong command)
        {
            Verify(world,manager,revision);
            using(var temp=new N.Ref(N.ExactObject(N.StaticField("Unity.Collections.AllocatorManager","Temp"),allocator)))
            {
                N.Ref owner=null;
                P query=queries.Open(manager,Selected);
                try
                {
                    owner=new N.Ref(query);
                    int count=Count(owner.Value);
                    if(count==0)return new ulong[0];
                    var ids=Copy(owner.Value,manager,temp.Value,count,command);
                    if(Count(owner.Value)!=count)throw new InvalidOperationException("Selection changed");
                    Verify(world,manager,revision);
                    return ids;
                }
                finally {Release(query,owner);}
            }
        }

        // A borrowed query belongs to the original UnitCommandSystem. Only
        // dispose our temporary array. Never change or dispose its filters.
        internal ulong[] ReadJobSelection(P manager,P query,int expected)
        {
            if(expected<=0 || !N.Bool(N.ValueCall(manager,"IsQueryValid",N.Unbox(query))) ||
                Count(query)!=expected)throw new InvalidOperationException("Native queue selection mismatch");
            using(var temp=new N.Ref(N.ExactObject(N.StaticField("Unity.Collections.AllocatorManager","Temp"),allocator)))
            {
                var ids=Copy(query,manager,temp.Value,expected,0);
                if(!N.Bool(N.ValueCall(manager,"IsQueryValid",N.Unbox(query))) || Count(query)!=expected)
                    throw new InvalidOperationException("Native queue selection changed");
                return ids;
            }
        }

        internal int ReadUnits(P manager,Action<P,ulong> keep)
        {
            return Snapshot(manager,keep,"Components.Unit").Length;
        }

        ulong[] Snapshot(P manager,Action<P,ulong> keep,string component=Selected)
        {
            using(var temp=new N.Ref(N.ExactObject(N.StaticField("Unity.Collections.AllocatorManager","Temp"),allocator)))
            {
                N.Ref owner=null;
                P query=queries.Open(manager,component);
                try
                {
                    owner=new N.Ref(query);
                    int count=Count(query);
                    if(count==0)return new ulong[0];
                    var ids=Copy(query,manager,temp.Value,count,0,keep);
                    Require(Count(query)==count);
                    return ids;
                }
                finally {Release(query,owner);}
            }
        }

        static void Require(bool ok)
        {
            if(!ok)throw new InvalidOperationException("Host command selection changed");
        }

        // Pin every changed Entity before the first write, including any
        // buildings that the local player selected. The view and command
        // selection must be independent. No gameplay group runs inside this
        // scope and all jobs must complete before we restore the flags.
        internal T WithUnits<T>(P world,ulong[] ids,Func<ulong,ulong> resolve,Func<ulong,ulong,N.Ref> lookup,
            Action guard,Func<T> submit)
        {
            guard();
            N.ExactMethod(N.Class("Unity.Entities.EntityManager"),"CompleteAllTrackedJobs",false,"System.Void");
            using(var manager=new N.Ref(N.ExactObject(N.Call(world,"get_EntityManager"),N.Class("Unity.Entities.EntityManager"))))
            using(var selected=new N.SelectionFlag())
            {
                P m=manager.Value;
                Require(N.ValueCall(m,"get_World")==world);
                N.ValueCall(m,"CompleteAllTrackedJobs");
                int version=N.Int(N.ValueCall(m,"get_Version"));
                var actors=new Dictionary<ulong,N.Ref>();
                var requested=new HashSet<ulong>();
                var changed=new List<ulong>();
                Action sameWorld=()=>Require(N.Static("Unity.Entities.World","get_DefaultGameObjectInjectionWorld")==world &&
                    N.Bool(N.Call(world,"get_IsCreated")) && N.ValueCall(m,"get_World")==world);
                Action identity=()=>{
                    sameWorld();
                    Require(N.Int(N.ValueCall(m,"get_Version"))==version);
                };
                Func<ulong,P> local=token=>{
                    identity();
                    P e=actors[token].Value;
                    Require(e!=P.Zero && N.ExactObject(e,entity)==e && N.ReadUInt64(N.Field(e,"m_RawData"))==token &&
                        N.Bool(N.ValueCall(m,"Exists",N.Unbox(e))));
                    return e;
                };
                try
                {
                    var original=new HashSet<ulong>(Snapshot(m,(e,token)=>actors.Add(token,new N.Ref(e))));
                    Require(ids.Length>0);
                    foreach(ulong id in ids)
                    {
                        ulong token=resolve(id);
                        Require(token!=0 && requested.Add(token));
                        if(actors.ContainsKey(token))continue;
                        var value=lookup(id,token);
                        Require(value!=null);
                        actors.Add(token,value);
                    }
                    foreach(ulong token in actors.Keys)Require(selected.Read(m,local(token))==original.Contains(token));
                    guard();
                    try
                    {
                        foreach(ulong token in actors.Keys)
                        {
                            bool enabled=requested.Contains(token);
                            if(enabled==original.Contains(token))continue;
                            P e=local(token);
                            changed.Add(token);
                            selected.Set(m,e,enabled);
                            Require(selected.Read(m,local(token))==enabled);
                        }
                        Require(requested.SetEquals(Snapshot(m,null)));
                        identity();
                        guard();
                        return submit();
                    }
                    finally
                    {
                        sameWorld();
                        N.ValueCall(m,"CompleteAllTrackedJobs");
                        sameWorld();
                        // A structural change invalidates the order. Restore only
                        // when every original box still belongs to this world,
                        // and no new selection has superseded our projection.
                        int originalVersion=version;
                        version=N.Int(N.ValueCall(m,"get_Version"));
                        if(version!=originalVersion)
                        {
                            foreach(ulong token in actors.Keys)
                                Require(selected.Read(m,local(token))==requested.Contains(token));
                            Require(requested.SetEquals(Snapshot(m,null)));
                            identity();
                        }
                        Exception failure=null;
                        for(int i=changed.Count-1;i>=0;--i)
                        {
                            try
                            {
                                ulong token=changed[i];
                                bool before=original.Contains(token);
                                P e=local(token);
                                if(selected.Read(m,e)!=before)selected.Set(m,e,before);
                                Require(selected.Read(m,local(token))==before);
                            }
                            catch(Exception ex){if(failure==null)failure=ex;}
                        }
                        if(failure!=null)throw new InvalidOperationException("Host selection restore failed",failure);
                        Require(original.SetEquals(Snapshot(m,null)));
                        identity();
                        Require(originalVersion==version);
                    }
                }
                finally {foreach(var value in actors.Values)value.Dispose();}
            }
        }

        unsafe ulong[] Copy(P query,P manager,P temp,int count,ulong command,Action<P,ulong> keep=null)
        {
            N.Ref list=null;
            P values=N.ExactObject(N.ValueCall(query,"ToEntityArray",N.Unbox(temp)),array);
            try
            {
                list=new N.Ref(values);
                if(!N.Bool(N.ValueCall(list.Value,"get_IsCreated")) ||
                    N.Int(N.ValueCall(list.Value,"get_Length"))!=count)
                    throw new InvalidOperationException("Selection changed");
                var ids=new ulong[count];
                var seen=new HashSet<ulong>();
                for(int i=0;i<count;i++)
                using(var item=new N.Ref(N.ExactObject(N.ValueCall(list.Value,"get_Item",(P)(&i)),entity)))
                {
                    ulong id=N.ReadUInt64(N.Field(item.Value,"m_RawData"));
                    if(id==0 || id==command || !seen.Add(id) ||
                        !N.Bool(N.ValueCall(manager,"Exists",N.Unbox(item.Value))))
                        throw new InvalidDataException("Invalid original selection");
                    if(keep!=null)keep(item.Value,id);
                    ids[i]=id;
                }
                return ids;
            }
            finally {Release(values,list);}
        }
    }
}
