using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using P=System.IntPtr;
using Root=DnoCoop.Il2Cpp.RootDispatch.Root;

namespace DnoCoop.Il2Cpp
{
    // Game calls go through an in-process value graph. PlayerLoopSystem
    // retrieval copies the boxed value but shares its arrays, so even a
    // premature nested write before SetPlayerLoop would be observable.
    static class Native
    {
        const string World="Unity.Entities.World", Node="UnityEngine.LowLevel.PlayerLoopSystem",
            Order="Unity.Entities.ScriptBehaviourUpdateOrder";
        static readonly string[] names={"Initialization","Simulation","Presentation"};
        static readonly string[] parents={"Initialization","Update","PreLateUpdate"};
        static readonly Dictionary<string,P> types=new Dictionary<string,P>();
        static readonly Dictionary<P,string> typeNames=new Dictionary<P,string>();
        static readonly Dictionary<P,Dictionary<string,P>> fields=new Dictionary<P,Dictionary<string,P>>();
        static readonly Dictionary<P,P[]> arrays=new Dictionary<P,P[]>();
        static readonly Dictionary<P,FrameProbe.Pulse> actions=new Dictionary<P,FrameProbe.Pulse>();
        static readonly Dictionary<P,P> systems=new Dictionary<P,P>();
        internal static readonly P[] Originals=new P[3];
        internal static readonly int[] Calls=new int[3];
        internal static int Handles,Sets,Scans,ForeignCalls,Sequence;
        static int next;
        static P world,initialWorld,update,wrapper,loop,pending,other;
        internal static bool OldDestroyed;
        internal static bool NoPendingWrites { get { return pending==P.Zero; } }
        internal static string Fault;
        internal static bool Delay;
        internal static Action OnUpdate;

        static P Num(int value){return new P(value);}
        static P Obj()
        {
            var key=Num(++next);
            fields.Add(key,new Dictionary<string,P>());
            return key;
        }
        static P New(P type)
        {
            P key=Obj();
            fields[key]["GetType"]=type;
            return key;
        }
        static P Copy(P value)
        {
            if(value==P.Zero || !fields[value].ContainsKey("updateDelegate"))return value;
            P key=Obj();
            fields[key]=new Dictionary<string,P>(fields[value]);
            return key;
        }
        internal static P TypeOf(string name)
        {
            P result;
            if(!types.TryGetValue(name,out result))
            {
                types.Add(name,result=Obj());
                typeNames.Add(result,name);
            }
            return result;
        }
        internal static P Class(string name){return TypeOf(name);}
        internal static P ExactMethod(P klass,string name,bool stat,string result,params string[] parameters)
        {
            if(Fault=="missing" && name=="SetPlayerLoop")throw new MissingMethodException();
            return klass;
        }
        internal static P ParameterClass(P method,uint index){return update;}
        internal static P Need(P obj,string message)
        {
            if(obj==P.Zero)throw new InvalidOperationException(message);
            return obj;
        }
        internal static P Unbox(P obj){return Need(obj,"unbox");}
        internal static P ExactObject(P obj,P type)
        {
            if(Call(obj,"GetType")!=type)throw new InvalidOperationException("wrong class");
            return obj;
        }
        internal static string FieldShape(string type,string name)
        {
            if(name=="type")return "System.Type";
            if(name=="subSystemList")return Node+"[]";
            if(name=="updateDelegate")return Node+"/UpdateFunction";
            if(name=="updateFunction" || name=="loopConditionFunction")return "System.IntPtr";
            throw new Exception(name);
        }
        internal static string Text(P value){return typeNames[value];}
        internal static bool Bool(P value){return value!=P.Zero;}
        internal static int Int(P value){return value.ToInt32();}
        internal static ulong ReadUInt64(P value){return (ulong)value.ToInt64();}
        internal sealed class Ref:IDisposable
        {
            internal P Value;
            internal Ref(P value){ Value=Need(value,"missing reference"); ++Handles; }
            public void Dispose()
            {
                if(Value==P.Zero)throw new Exception("double release");
                --Handles; Value=P.Zero;
            }
        }

        static P Many(params P[] items)
        {
            P key=Obj(); arrays.Add(key,items); return key;
        }
        static P Branch(P type,P callback,params P[] children)
        {
            var key=New(TypeOf(Node));
            fields[key]["type"]=type;
            fields[key]["updateDelegate"]=callback;
            fields[key]["subSystemList"]=children.Length==0?P.Zero:Many(children);
            fields[key]["updateFunction"]=fields[key]["loopConditionFunction"]=TypeOf("0");
            return key;
        }
        static P NewDelegate()
        {
            var result=New(update);
            fields[result]["get_Target"]=P.Zero;
            fields[result]["GetInvocationList"]=Many(result);
            return result;
        }
        static P Group(int i)
        {
            P type=TypeOf("Unity.Entities."+names[i]+"SystemGroup");
            P receiver=Originals[i]=NewDelegate();
            P target=New(wrapper),system=New(type),method=Obj();
            fields[receiver]["get_Target"]=target;
            fields[receiver]["get_Method"]=method;
            fields[method]["get_DeclaringType"]=wrapper;
            fields[method]["get_Name"]=TypeOf(Fault=="wrong" && i==0?"Wrong":"TriggerUpdate");
            fields[target]["get_System"]=system;
            fields[system]["get_World"]=world;
            systems[type]=system;
            P leaf=Branch(type,receiver);
            if(Fault=="native" && i==1)fields[leaf]["updateFunction"]=TypeOf("12");
            return Branch(TypeOf("UnityEngine.PlayerLoop."+parents[i]),P.Zero,leaf);
        }
        internal static void Reset(string test="")
        {
            if(Handles!=0)throw new Exception("handles still live");
            Fault=test; OnUpdate=null; Delay=false; Sets=Scans=ForeignCalls=Sequence=0;
            Array.Clear(Calls,0,3);
            next=1; types.Clear(); typeNames.Clear(); fields.Clear(); arrays.Clear(); actions.Clear(); systems.Clear();
            initialWorld=world=New(TypeOf(World));
            OldDestroyed=false;
            wrapper=TypeOf(Order+"+DummyDelegateWrapper");
            fields[wrapper]["get_DeclaringType"]=TypeOf(Order);
            update=TypeOf(Node+"+UpdateFunction");
            fields[update]["get_DeclaringType"]=TypeOf(Node);
            other=NewDelegate();
            loop=Branch(P.Zero,P.Zero,Group(0),Group(1),Group(2),Branch(TypeOf("Other"),other));
            pending=P.Zero;
        }
        static P Leaf(int i)
        {
            P parent=arrays[Field(loop,"subSystemList")][i];
            return i==3?parent:arrays[Field(parent,"subSystemList")][0];
        }
        internal static P Receiver(int i){return Field(Leaf(i),"updateDelegate");}
        internal static void Replace(int i){fields[Leaf(i)]["updateDelegate"]=NewDelegate();}
        internal static void NativeSlot(int i){fields[Leaf(i)]["updateFunction"]=TypeOf("4999999999");}
        internal static void ReplaceGroup(int i){systems[Field(Leaf(i),"type")]=Obj();}
        internal static void ReplaceWorld(){world=New(TypeOf(World));}
        internal static void QueueCurrent(){pending=loop;}
        internal static void DiscardQueue(){pending=P.Zero;}
        internal static void MenuLoop()
        {
            loop=Branch(P.Zero,P.Zero,Group(0),Group(1),Group(2),Branch(TypeOf("Other"),other));
        }
        internal static void Extra(P old)
        {
            var combined=NewDelegate();
            fields[combined]["GetInvocationList"]=Many(other,old);
            fields[Leaf(3)]["updateDelegate"]=combined;
        }
        internal static void Publish(){ if(pending!=P.Zero){loop=pending;pending=P.Zero;} }
        internal static void Tick()
        {
            for(int i=0;i<4;i++)Call(Receiver(i),"Invoke");
        }
        internal static bool Restored()
        {
            return Receiver(0)==Originals[0] && Receiver(1)==Originals[1] && Receiver(2)==Originals[2];
        }
        internal static unsafe P Static(string type,string method,params P[] args)
        {
            switch(method)
            {
                case "CurrentThreadIsMainThread":return Num(Fault=="worker"?0:1);
                case "get_DefaultGameObjectInjectionWorld":return world;
                case "GetCurrentPlayerLoop":
                    if(++Scans==4)
                    {
                        if(Fault=="race")Replace(3);
                        if(Fault=="function" || Fault=="condition")
                            fields[Leaf(3)][Fault=="function"?"updateFunction":"loopConditionFunction"]=TypeOf("4999999999");
                    }
                    return Copy(loop);
                case "SetPlayerLoop":
                    ++Sets;
                    if(Sets==1 && !Restored())throw new Exception("mutated live loop before publish");
                    if(Sets==2 && Fault=="retry")throw new InvalidOperationException();
                    if(Delay)pending=Copy(args[0]);else loop=Copy(args[0]);
                    if(Sets==1 && Fault=="partial")throw new InvalidOperationException();
                    if(Sets==1 && Fault=="external")Replace(3);
                    return P.Zero;
                case "GetDelegateForFunctionPointer":
                    P receiver=NewDelegate();
                    actions.Add(receiver,(FrameProbe.Pulse)Marshal.GetDelegateForFunctionPointer(
                        *(P*)args[0],typeof(FrameProbe.Pulse)));
                    return receiver;
                default:throw new Exception(method);
            }
        }
        internal static P StaticField(string type,string field){throw new Exception(field);}
        internal static void PutReference(P value,string field,P item)
        {
            if(field!="subSystemList" && field!="updateDelegate")throw new Exception(field);
            if(Fault=="lost-"+field)return;
            fields[value][field]=item;
        }
        internal static P Field(P value,string field){return fields[value][field];}
        internal static P ValueCall(P value,string op,params P[] args)
        {
            if(op=="ToString")return value;
            throw new Exception(op);
        }
        internal static unsafe P Call(P obj,string name,params P[] args)
        {
            switch(name)
            {
                case "get_IsCreated":return Num(OldDestroyed && obj==initialWorld ? 0 : 1);
                case "get_SequenceNumber":return Num(Sequence);
                case "get_Version":return Num(12);
                case "get_FullName":return obj;
                case "GetExistingSystemManaged":return systems[args[0]];
                case "get_Length":return Num(arrays[obj].Length);
                case "GetValueImpl":return Copy(arrays[obj][*(int*)args[0]]);
                case "SetValueImpl":
                    if(Fault=="write")throw new InvalidOperationException();
                    if(Fault=="ignored")return P.Zero;
                    arrays[obj][*(int*)args[1]]=Copy(args[0]);return P.Zero;
                case "Clone":return Fault=="alias" ? obj : Many((P[])arrays[obj].Clone());
                case "Invoke":
                    FrameProbe.Pulse callback;
                    if(actions.TryGetValue(obj,out callback))
                    {
                        if(Fault!="silent")callback();
                        if(Fault=="double")callback();
                        return P.Zero;
                    }
                    int index=Array.IndexOf(Originals,obj);
                    if(index<0)++ForeignCalls;
                    else
                    {
                        Calls[index]++;
                        if(OnUpdate!=null)OnUpdate();
                        if(Fault=="update" && index==1)throw new InvalidOperationException();
                    }
                    return P.Zero;
                default:return fields[obj][name];
            }
        }
    }

    static class TestRootDispatch
    {
        static int count;
        static string status;
        static void Check(bool ok,string text)
        {
            if(!ok)throw new Exception(text+" "+status);
            count++;
            Console.WriteLine("PASS "+text);
        }
        static void Log(string message){status=message;}
        static RootDispatch Open(string scenario="")
        {
            Native.Reset(scenario);
            status="";
            return RootDispatch.Observe(50,Log);
        }
        static bool Counts(int i,int s,int p)
        {
            return Native.Calls[0]==i && Native.Calls[1]==s && Native.Calls[2]==p;
        }

        static bool Refused(RootDispatch gate)
        {
            try { gate.RunSimulationOnce(); return false; }
            catch(InvalidOperationException){return true;}
        }

        static void ManualStep()
        {
            Native.Reset();
            using(var binding=new NativeWorldBinding())
            {
                RootDispatch gate=null;
                bool wrongThread=false, ran=false, correct=true;
                int after=0;
                gate=RootDispatch.Control(binding,group=>{
                    if(group!=Root.Simulation)
                    {
                        correct&=Refused(gate);
                        return true;
                    }
                    var worker=new Thread(()=>wrongThread=Refused(gate));
                    worker.Start();worker.Join();
                    gate.RunSimulationOnce();
                    ran=Counts(1,1,0);
                    return false;
                },(group,didRun)=>{after++;correct&=Refused(gate) && didRun;},Log);
                Check(Refused(gate) && Counts(0,0,0),"reject manual step outside callback");
                Native.Tick();
                Check(gate.Ready && wrongThread && ran && correct && after==3 && Counts(1,1,1),
                    "synchronous step only in simulation before, count complete before return, after reports true");
                gate.Dispose();
                Check(Refused(gate) && Native.Restored(),"retired control cannot dispatch");
            }
            foreach(string test in new[]{"duplicate","pass","recursive","nested","update","foreign","same-raw"})
            {
                Native.Reset(test);
                using(var binding=new NativeWorldBinding())
                {
                    RootDispatch gate=null;
                    bool denied=false;
                    gate=RootDispatch.Control(binding,group=>{
                        if(group!=Root.Simulation)return false;
                        try
                        {
                            gate.RunSimulationOnce();
                            if(test=="duplicate")gate.RunSimulationOnce();
                        }
                        catch(InvalidOperationException) {denied=true;}
                        return test=="pass";
                    },(group,ran)=>{},Log);
                    Native.OnUpdate=()=>{
                        if(test=="recursive")Native.Call(Native.Receiver(1),"Invoke");
                        if(test=="nested")gate.RunSimulationOnce();
                        if(test=="foreign")Native.ReplaceGroup(2);
                        if(test=="same-raw")Native.ReplaceWorld();
                    };
                    Native.Tick();
                    Check(gate.Faulted && (test=="pass" || denied) && Counts(0,1,0),"fail closed on host step "+test);
                    gate.Dispose();
                }
                Check(Native.Handles==0,"step failure cleanup "+test);
            }
        }

        static void Main(string[] args)
        {
            Console.WriteLine("Runtime "+Environment.Version);
            if(args.Length==1)Audit(args[0]);
            foreach(var scenario in new[]{"worker","wrong","native","silent","double","missing","alias","write","race",
                "ignored","lost-updateDelegate","lost-subSystemList","function","condition"})
            {
                var unavailable=Open(scenario);
                Check(unavailable==null && Native.Handles==0 && Native.Sets==0 && Native.Restored(),
                    "registration rejected "+scenario);
                if(scenario=="ignored" || scenario=="function")
                    Check(status.Contains(scenario=="ignored"?"stage=copy-and-write":"stage=verify-original"),
                        "fixed setup failure stage "+scenario);
            }

            var observe=Open();
            Check(observe!=null && observe.Ready && Native.Sets==1 && Counts(0,0,0),
                "publish without manually invoking ECS");
            Check(Refused(observe),"observation cannot step a host");
            Check(RootDispatch.Observe(55,Log)==null && Native.Sets==1,"one active owner");
            P old=Native.Receiver(0);
            var clone=Native.Receiver(3);
            for(int i=0;i<4;i++)Native.Tick();
            Check(Counts(4,4,4) && Native.ForeignCalls==4 && Native.Receiver(3)==clone,
                "observation forwards exactly once and leaves unrelated systems intact");
            Check(!observe.Poll(500,false) && Native.Sets==2 && Native.Restored() && Native.Handles==0 &&
                status.Contains("observed cycles=4 detached=True"),"four balanced triplets detach automatically");
            observe.Dispose();
            Check(Native.Sets==2,"idempotent release");
            var again=RootDispatch.Observe(510,Log);
            Native.Call(old,"Invoke");
            Check(again.Ready && Counts(4,4,4),"retired callback cannot reach next binding");
            Check(!again.Poll(520,true) && Native.Handles==0 && Native.Restored(),"explicit cancel");

            observe=Open();
            Check(observe.Poll(2549,false) && !observe.Poll(2550,false) && Native.Restored() &&
                status.Contains("timeout"),"timeout without root calls");
            observe=Open();
            Native.Call(Native.Receiver(2),"Invoke");
            Native.Tick();
            Check(Counts(1,1,2) && !observe.Faulted,"do not skip tail of registration frame");
            Native.Call(Native.Receiver(2),"Invoke");
            Check(Counts(1,1,3) && observe.Faulted && !observe.Poll(300,false) && Native.Restored(),"out-of-order observation still forwarded");

            observe=Open("partial");
            Check(observe==null && Native.Sets==2 && Native.Restored() && Native.Handles==0,"exception after publication restores original");
            observe=Open("external");
            Check(observe==null && Native.Restored() && Native.Handles==0 && Native.Sets==2,
                "readback detects unrelated delegate change and cleans up");
            observe=Open("retry");
            Check(observe.Poll(100,true) && !Native.Restored(),"failed detach keeps callbacks available");
            Native.Tick();
            Check(Counts(1,1,1) && !observe.Poll(120,true) && Native.Handles==0 && Native.Restored(),
                "safe retry and forwarding while awaiting removal");

            Native.Reset();
            Native.Delay=true;
            observe=RootDispatch.Observe(10,Log);
            Check(observe!=null && !observe.Ready && Native.Restored(),"pending Unity publication");
            Native.Publish();
            Native.Tick();
            Check(observe.Poll(30,false) && observe.Ready && Counts(1,1,1),"delayed publication verified");
            Check(observe.Poll(35,true) && Native.Handles>0,"retain originals until delayed removal");
            Native.Tick(); Native.Publish();
            Check(!observe.Poll(40,true) && Native.Restored() && Counts(2,2,2) && Native.Handles==0,
                "no skipped call before delayed removal");
            Native.Reset();
            Native.Delay=true;
            observe=RootDispatch.Observe(10,Log);
            observe.Dispose(); Native.Publish();
            Check(Native.Restored() && Native.Handles==0,"cancel a queued registration");

            observe=Open();
            Native.Replace(3); Native.Replace(1);
            P outside=Native.Receiver(3), foreign=Native.Receiver(1);
            Check(!observe.Poll(70,false) && Native.Receiver(0)==Native.Originals[0] &&
                Native.Receiver(2)==Native.Originals[2] && Native.Receiver(1)==foreign &&
                Native.Receiver(3)==outside && Native.Handles==0,"preserve foreign changes during detach");
            observe=Open();
            Native.Replace(1);Native.NativeSlot(1);
            foreign=Native.Receiver(1);
            Check(!observe.Poll(70,false) && Native.Receiver(0)==Native.Originals[0] &&
                Native.Receiver(2)==Native.Originals[2] && Native.Receiver(1)==foreign &&
                Native.Handles==0,"retain externally replaced native group on detach");
            observe=Open();
            Native.NativeSlot(1);
            Check(!observe.Poll(70,false) && Native.Receiver(0)==Native.Originals[0] &&
                Native.Receiver(2)==Native.Originals[2] && Native.Receiver(1)!=Native.Originals[1] &&
                Native.Handles==0 && status.Contains("detached=False"),"an ambiguous leaf does not prevent cleanup of other roots");
            observe=Open();
            Native.ReplaceGroup(1);
            Native.Tick();
            Check(!observe.Poll(70,false) && Native.Receiver(1)!=Native.Originals[1] && Counts(1,0,1) &&
                Native.Handles==0 && status.Contains("detached=False"),"no stale group update or restoration");
            observe=Open();
            Native.ReplaceWorld(); Native.Tick();
            Check(!observe.Poll(70,false) && Native.Sets==1 && Counts(0,0,0) && Native.Handles==0,
                "new world with same sequence receives no old calls");
            observe=Open();
            Native.Sequence++; Native.Tick();
            Check(!observe.Poll(70,false) && Native.Sets==1 && Counts(0,0,0) && Native.Handles==0,
                "same world pointer with changed sequence rejected");
            observe=Open();
            P init=Native.Receiver(0);
            var thread=new Thread(()=>Native.Call(init,"Invoke"));thread.Start();thread.Join();
            Check(observe.Faulted && Counts(0,0,0) && !observe.Poll(70,false) && Native.Restored(),
                "foreign thread never enters original");
            observe=Open("update");
            Native.Tick();
            Check(observe.Faulted && Counts(1,1,1) && !observe.Poll(70,false) && Native.Restored(),
                "original error contained, no double invocation");
            observe=Open();
            Native.OnUpdate=()=>Native.Call(Native.Receiver(0),"Invoke");
            Native.Tick();
            Check(observe.Faulted && Counts(1,1,1) && !observe.Poll(70,false) && Native.Restored(),"recursive entry refused");

            Native.Reset();
            using(var world=new NativeWorldBinding())
            {
                string sequence="";
                var gate=RootDispatch.Control(world,
                    group=>{sequence+="B"+(int)group;return group!=Root.Simulation;},
                    (group,ran)=>sequence+="A"+(int)group+(ran?"Y":"N"),Log);
                Native.Tick();
                Check(gate.Ready && Counts(1,0,1) && sequence=="B0A0YB1A1NB2A2Y","explicit control decides before each root, after reports run or skip");
                gate.Dispose();
                Check(Native.Restored() && Native.Handles==1 && world.Matches(),"borrowed binding remains live");
                gate=RootDispatch.Control(world,group=>{throw new Exception();},(group,ran)=>{},Log);
                Native.Tick();Native.Tick();
                Check(gate.Faulted && !gate.Ready && gate.Poll(100,false) && Counts(1,0,1),
                    "faulted controlled simulation stays shut until cancellation");
                gate.Dispose();
                Check(Native.Restored() && Native.Handles==1,"explicit release after controlled failure");
                gate=RootDispatch.Control(world,group=>{Native.Sequence++;return true;},(group,ran)=>{},Log);
                Native.Tick();
                Check(gate.Faulted && Counts(1,0,1) && !gate.Poll(100,true),"identity rechecked after before callback");
            }
            Check(Native.Handles==0,"all IL2CPP roots released");
            Native.Reset();
            Native.Delay=true;
            using(var world=new NativeWorldBinding())
            {
                var gate=RootDispatch.Control(world,group=>true,(group,ran)=>{},Log);
                Check(gate.Poll(1,true) && gate.Poll(2,true) && !gate.Ready && Native.Handles>1,
                    "cancel before publication retains control delegates");
                Native.Publish(); Native.Tick();
                Check(Counts(0,0,0) && gate.Poll(3,true),"late control stays closed during delayed restore");
                Native.Publish();
                Check(!gate.Poll(4,true) && Native.Restored() && Native.Handles==1,
                    "both delayed writes are retired before release");
            }
            Native.Reset();
            Native.Delay=true;
            using(var world=new NativeWorldBinding())
            {
                var gate=RootDispatch.Control(world,group=>false,(group,ran)=>{},Log);
                Native.Publish();Native.Tick();
                Check(gate.Poll(50,false) && gate.Ready && Counts(0,0,0),"unverified control is closed until readback");
                Native.Tick();
                Check(gate.Poll(60,true),"wait for delayed cancellation of control");
                Native.Tick();
                Check(Counts(0,0,0),"no uncontrolled step while closing");
                Native.Publish();
                Check(!gate.Poll(80,true) && Native.Restored() && Native.Handles==1,"retire after controlled cancellation");
            }
            ManualStep();
            Console.WriteLine("Checks passed "+count);
        }

        static void Audit(string path)
        {
            var expected=new HashSet<string>{
                "UnityEngine.LowLevel.PlayerLoop.SetPlayerLoop static method System.Void UnityEngine.LowLevel.PlayerLoopSystem",
                "UnityEngine.LowLevel.PlayerLoop.GetCurrentPlayerLoop static method UnityEngine.LowLevel.PlayerLoopSystem",
                "UnityEngine.LowLevel.PlayerLoopSystem.updateDelegate field UnityEngine.LowLevel.PlayerLoopSystem/UpdateFunction",
                "UnityEngine.LowLevel.PlayerLoopSystem.updateFunction field System.IntPtr",
                "UnityEngine.LowLevel.PlayerLoopSystem.loopConditionFunction field System.IntPtr",
                "UnityEngine.LowLevel.PlayerLoopSystem/UpdateFunction.Invoke method System.Void",
                "Unity.Entities.ScriptBehaviourUpdateOrder.IsInCurrentPlayerLoop static method System.Boolean UnityEngine.LowLevel.PlayerLoopSystem/UpdateFunction",
                "System.Runtime.InteropServices.Marshal.GetDelegateForFunctionPointer static method System.Delegate System.IntPtr System.Type",
                "System.Array.SetValueImpl method System.Void System.Object System.Int32",
                "System.Array.Clone method System.Object",
                "System.IntPtr.ToString method System.String"
            };
            foreach(string line in File.ReadLines(path))
            {
                string[] p=line.Split('\t');
                if(p.Length<6 || (p[0]!="UnityEngine.CoreModule" && p[0]!="Unity.Entities" && p[0]!="mscorlib"))continue;
                string key=p[1]+"."+p[3]+" "+p[2]+" "+p[5];
                if(p[2]!="field" && p[4]!="0" && p.Length>6)
                    foreach(var part in p[6].Split(','))key+=" "+part.Trim().Split(' ')[0];
                expected.Remove(key);
            }
            Check(expected.Count==0,"11 static metadata declarations "+string.Join(", ",expected));
        }
    }
}
