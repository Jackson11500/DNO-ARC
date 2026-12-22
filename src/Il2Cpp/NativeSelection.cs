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

        unsafe ulong[] Copy(P query,P manager,P temp,int count,ulong command)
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
                    ids[i]=id;
                }
                return ids;
            }
            finally {Release(values,list);}
        }
    }
}
