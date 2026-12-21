using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using P=System.IntPtr;

namespace DnoCoop.Il2Cpp
{
    static class FrameSchedule
    {
        internal static string Read(Action<P> action)
        {
            if(Native.Mode=="loop")throw new Exception("loop unavailable");
            action(new P(2));
            return "fixture";
        }
    }

    static class Native
    {
        internal static string Mode;
        internal static int Handles,Adds,Removes;
        internal static P Pre,Post;
        static readonly Dictionary<P,FrameProbe.Pulse> callbacks=new Dictionary<P,FrameProbe.Pulse>();
        static readonly Dictionary<P,P> types=new Dictionary<P,P>();
        internal static void Reset(string mode)
        {
            Mode=mode;
            Adds=Removes=0;
            Pre=Post=P.Zero;
            callbacks.Clear();types.Clear();
        }
        internal static P ExactMethod(P cls,string method,bool stat,string result,params string[] args)
        {
            if(Mode=="missing")throw new MissingMethodException();
            return new P(1);
        }
        internal static P ParameterClass(P method,uint index){return new P(2);}
        internal static P Class(string name){return new P(1);}
        internal static P TypeOf(string name){return new P(1);}
        internal static string FieldShape(string cls,string name){return "System.Action";}
        internal static bool Bool(P p){return p!=P.Zero;}
        internal static P ExactObject(P value,P type){if(types[value]!=type)throw new Exception();return value;}
        internal static P StaticField(string cls,string name){return name.StartsWith("Pre")?Pre:Post;}
        internal static P Call(P obj,string op)
        {
            if(op=="GetType")return types[obj];
            if(op!="Invoke")throw new Exception();
            if(Mode!="no echo")callbacks[obj]();
            if(Mode=="double echo")callbacks[obj]();
            return P.Zero;
        }
        internal static unsafe P Static(string type,string op,params P[] args)
        {
            if(op=="CurrentThreadIsMainThread")return Mode=="worker"?P.Zero:new P(1);
            if(op=="GetDelegateForFunctionPointer")
            {
                var key=new P(10+callbacks.Count);
                types.Add(key,args[1]);
                callbacks.Add(key,(FrameProbe.Pulse)Marshal.GetDelegateForFunctionPointer(*(P*)args[0],typeof(FrameProbe.Pulse)));
                return key;
            }
            bool pre=op.EndsWith("_PreFrameUpdate");
            if(op.StartsWith("add_"))
            {
                Adds++;
                if(pre)Pre=args[0];else Post=args[0];
                if(!pre && Mode=="partial")throw new Exception("partial registration");
            }
            else if(op.StartsWith("remove_"))
            {
                if(args[0]!=(pre?Pre:Post))throw new Exception("foreign removal");
                Removes++;
                if(pre)Pre=P.Zero;else Post=P.Zero;
            }
            else throw new Exception(op);
            return P.Zero;
        }
        internal sealed class Ref:IDisposable
        {
            public P Value;
            public Ref(P key){Value=key;Handles++;}
            public void Dispose(){Value=P.Zero;Handles--;}
        }
    }

    class TestFrameProbe
    {
        static int checks;
        static string status;
        static void Check(bool test,string label)
        {
            if(!test)throw new Exception(label+" "+status);
            Console.WriteLine("PASS "+label);checks++;
        }
        static FrameProbe Begin(string mode)
        {
            Check(Native.Handles==0,"no handles before "+mode);
            Native.Reset(mode);
            status="";
            if(mode=="occupied")Native.Pre=new P(999);
            return FrameProbe.Begin(100,line=>status=line);
        }
        static void Before(){Native.Call(Native.Pre,"Invoke");}
        static void After(){Native.Call(Native.Post,"Invoke");}
        static void Main()
        {
            foreach(var id in new[]{"worker","missing","no echo","double echo","occupied","partial"})
            {
                Check(Begin(id)==null && Native.Handles==0 && Native.Adds==Native.Removes,id+" rejected, cleanup complete");
                Check(Native.Pre==(id=="occupied"?new P(999):P.Zero) && Native.Post==P.Zero,id+" events intact");
            }
            var probe=Begin("valid");
            Check(FrameProbe.Begin(100,Console.WriteLine)==null,"no double attach");
            After();
            for(int i=0;i<4;i++){Before();After();}
            Check(!probe.Poll(500,false) && probe.CanObserveRoots && status.Contains("paired pairs=4 detached=True"),"four balanced pairs");
            Check(!probe.Poll(600,true) && Native.Removes==2,"idempotent detach");
            probe=Begin("loop");
            Check(probe.Poll(2599,false) && !probe.Poll(2600,false) && status.Contains("timeout"),"deadline without callbacks");
            probe=Begin("loop");
            for(int i=0;i<4;i++){Before();After();}
            Check(!probe.Poll(600,false) && !probe.CanObserveRoots,"failed loop scan prevents root observer");
            probe=Begin("order");
            Before();Before();
            Check(!probe.Poll(150,false) && status.Contains("invalid sequence"),"unexpected order");
            probe=Begin("background");
            Thread other=new Thread(Before);other.Start();other.Join();
            Check(!probe.Poll(150,false) && status.Contains("invalid sequence"),"background rejected");
            probe=Begin("cancel");
            Check(!probe.Poll(150,true) && Native.Pre==P.Zero && Native.Post==P.Zero,"cancelled on detach");
            probe=Begin("replaced");
            var old=Native.Post;
            Native.Post=new P(999);
            Check(!probe.Poll(150,true) && Native.Post==new P(999) && Native.Removes==1 &&
                status.Contains("detached=False"),"foreign event not removed");
            Native.Call(old,"Invoke");
            Check(Native.Handles==0,"late notification inert");
            Console.WriteLine("Checks passed "+checks);
        }
    }
}
