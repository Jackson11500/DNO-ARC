using System;
using P=System.IntPtr;
using N=DnoCoop.Il2Cpp.Native;

namespace DnoCoop.Il2Cpp
{
    // A closed read-only EntityManager.GetBuffer<T>(Entity, bool) in the
    // game's runtime. Keep the method, never a buffer or an element address.
    internal sealed class NativeReadBuffer : IDisposable
    {
        const string Manager="Unity.Entities.EntityManager",Entity="Unity.Entities.Entity",
            Buffer="Unity.Entities.DynamicBuffer`1",Flag="System.Boolean";
        readonly N.Ref getter;
        readonly string element;

        static void Require(bool ok)
        {
            if(!ok)throw new InvalidOperationException("Native buffer mismatch");
        }

        static unsafe P Item(P values,int index){return N.Call(values,"GetValueImpl",(P)(&index));}
        static int Count(P values){return N.Int(N.Call(values,"get_Length"));}

        static bool EntityReader(P method)
        {
            if(N.Bool(N.Call(method,"get_IsStatic")))return false;
            using(var parameters=new N.Ref(N.Call(method,"GetParameters")))
                return Count(parameters.Value)==2 &&
                    N.Call(Item(parameters.Value,0),"get_ParameterType")==N.TypeOf(Entity) &&
                    N.Call(Item(parameters.Value,1),"get_ParameterType")==N.TypeOf(Flag);
        }

        internal NativeReadBuffer(string name)
        {
            element=name;
            N.ValueClass(N.Class(name));
            using(var methods=new N.Ref(N.Call(N.TypeOf(Manager),"GetMethods")))
            {
                int count=Count(methods.Value);
                Require(count>0 && count<=4096);
                P found=P.Zero;
                for(int i=0;i<count;++i)
                {
                    P method=Item(methods.Value,i);
                    if(N.Text(N.Call(method,"get_Name"))!="GetBuffer" ||
                        !N.Bool(N.Call(method,"get_IsGenericMethodDefinition")) || !EntityReader(method) ||
                        Count(N.Call(method,"GetGenericArguments"))!=1)continue;
                    Require(found==P.Zero);
                    found=method;
                }
                Require(found!=P.Zero);
                using(var types=new N.Ref(N.LoadArray("System.Type",N.TypeOf(name))))
                using(var closed=new N.Ref(N.Call(found,"MakeGenericMethod",types.Value)))
                using(var result=new N.Ref(N.Call(closed.Value,"get_ReturnType")))
                {
                    Require(!N.Bool(N.Call(closed.Value,"get_ContainsGenericParameters")) && EntityReader(closed.Value) &&
                        N.Bool(N.Call(result.Value,"get_IsGenericType")) &&
                        N.Call(result.Value,"GetGenericTypeDefinition")==N.TypeOf(Buffer));
                    using(var args=new N.Ref(N.Call(result.Value,"GetGenericArguments")))
                        Require(Count(args.Value)==1 && Item(args.Value,0)==N.TypeOf(name));
                    getter=new N.Ref(closed.Value);
                }
            }
        }

        internal unsafe int Read(P manager,P entity,int limit,Action guard,Action<P> visit)
        {
            Require(limit>0 && guard!=null && visit!=null && getter.Value!=P.Zero);
            guard();
            N.ExactObject(manager,N.Class(Manager));
            N.ExactObject(entity,N.Class(Entity));
            using(var readOnly=N.AtomBoolean(true))
            using(var args=new N.Ref(N.LoadArray("System.Object",entity,readOnly.Value)))
            using(var buffer=new N.Ref(N.Call(getter.Value,"Invoke",manager,args.Value)))
            {
                guard();
                P value=buffer.Value,type=N.ObjectClass(value);
                Require(N.Call(value,"GetType")==N.Call(getter.Value,"get_ReturnType"));
                N.ValueClass(type);
                N.ExactMethod(type,"get_IsCreated",false,Flag);
                N.ExactMethod(type,"get_Length",false,"System.Int32");
                N.ExactMethod(type,"get_Item",false,element,"System.Int32");
                Require(N.Bool(N.ValueCall(value,"get_IsCreated")));
                int count=N.Int(N.ValueCall(value,"get_Length"));
                Require(count>=0 && count<=limit);
                for(int i=0;i<count;i++)
                {
                    using(var box=new N.Ref(N.ExactObject(N.ValueCall(value,"get_Item",(P)(&i)),N.Class(element))))
                    {
                        guard();
                        visit(box.Value);
                    }
                    guard();
                }
                Require(N.Bool(N.ValueCall(value,"get_IsCreated")) && count==N.Int(N.ValueCall(value,"get_Length")));
                guard();
                return count;
            }
        }
        public void Dispose(){getter.Dispose();}
    }
}
