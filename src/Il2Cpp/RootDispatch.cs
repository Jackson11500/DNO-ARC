using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using P = System.IntPtr;
using N = DnoCoop.Il2Cpp.Native;

namespace DnoCoop.Il2Cpp
{
    // Change only the three managed ECS leaves in a private copy of the
    // current PlayerLoop. Never install a saved tree over a newer loop.
    internal sealed class RootDispatch : IDisposable
    {
        internal enum Root { Initialization, Simulation, Presentation }
        const string Loop = "UnityEngine.LowLevel.PlayerLoop", Node = Loop+"System";
        const string Order = "Unity.Entities.ScriptBehaviourUpdateOrder";
        const string MarshalType = "System.Runtime.InteropServices.Marshal";
        static readonly string[] groups = {
            "Unity.Entities.InitializationSystemGroup", "Unity.Entities.SimulationSystemGroup",
            "Unity.Entities.PresentationSystemGroup"
        };
        static readonly string[] parents = {
            "UnityEngine.PlayerLoop.Initialization", "UnityEngine.PlayerLoop.Update",
            "UnityEngine.PlayerLoop.PreLateUpdate"
        };

        // Unity can still have a local copy of a previous loop. A late call
        // must never be routed to a new game. Retired thunks hold no N.Ref.
        sealed class Relay
        {
            internal RootDispatch Target;
            internal readonly int Index;
            internal Relay(RootDispatch target,int index) { Target=target; Index=index; }
            internal void Run()
            {
                var current=Volatile.Read(ref Target);
                if(current==null)return;
                try { current.Dispatch(Index); }
                catch { current.Fault("dispatch"); }
            }
        }
        static readonly List<FrameProbe.Pulse> thunks=new List<FrameProbe.Pulse>();
        static RootDispatch active;

        readonly NativeWorldBinding binding;
        readonly int thread=Thread.CurrentThread.ManagedThreadId;
        readonly Action<string> log;
        readonly Func<Root,bool> before;
        readonly Action<Root,bool> after;
        readonly long deadline;
        readonly Relay[] relays=new Relay[3];
        readonly N.Ref[] originals=new N.Ref[3], wrappers=new N.Ref[3], systems=new N.Ref[3];
        readonly P[] labels=new P[3];
        int next, cycles, echoes, inCallback;
        string failure;
        bool started, published, installed, finished, inSimulationGate, ranSimulation;
        volatile bool closing;
        bool Observing { get { return before==null; } }
        internal bool Faulted { get { return Volatile.Read(ref failure)!=null; } }
        internal bool Ready { get { return installed && !closing && !finished && !Faulted; } }

        RootDispatch(NativeWorldBinding world, Func<Root,bool> allow,Action<Root,bool> completed,
            Action<string> report,long now)
        {
            binding=world;
            before=allow;
            after=completed;
            log=report;
            deadline=now+2500;
        }

        internal static RootDispatch Observe(long now,Action<string> log)
        {
            if(active!=null)return null;
            NativeWorldBinding world;
            try { world=new NativeWorldBinding(); }
            catch(Exception ex) { Report(log,"unavailable stage=bind-world "+ex.GetType().Name); return null; }
            return new RootDispatch(world,null,null,log,now).Begin();
        }

        // The caller owns the binding and keeps it through detachment. A
        // failed control gate stays shut until explicit cancellation.
        internal static RootDispatch Control(NativeWorldBinding binding,Func<Root,bool> before,
            Action<Root,bool> after,Action<string> log)
        {
            if(binding==null || before==null || after==null)throw new ArgumentNullException();
            if(active!=null)return null;
            return new RootDispatch(binding,before,after,log,0).Begin();
        }

        static void Report(Action<string> log,string text)
        {
            try { if(log!=null)log("ECS root dispatch "+text); }
            catch { }
        }
        static void Require(bool ok,string text)
        {
            if(!ok)throw new InvalidOperationException(text);
        }
        void Fault(string text) { Interlocked.CompareExchange(ref failure,text,null); }
        bool SameGroup(int i)
        {
            return binding.Matches() && systems[i]!=null &&
                N.Call(binding.Root.Value,"GetExistingSystemManaged",labels[i])==systems[i].Value &&
                N.Call(systems[i].Value,"get_World")==binding.Root.Value;
        }
        void CheckWorld()
        {
            for(int i=0;i<3;i++)Require(SameGroup(i),"world or group changed");
        }

        // The host must learn that the update completed before advancing
        // its logical tick. Its before(Simulation) callback then returns false.
        internal void RunSimulationOnce()
        {
            Require(thread==Thread.CurrentThread.ManagedThreadId && active==this && Ready &&
                !Observing && inSimulationGate && Volatile.Read(ref inCallback)==1,
                "outside controlled simulation boundary");
            if(ranSimulation)
            {
                Fault("duplicate host step");
                throw new InvalidOperationException("simulation already dispatched");
            }
            ranSimulation=true;
            try
            {
                CheckWorld();
                Require(Ready,"lost simulation gate");
                N.Call(originals[(int)Root.Simulation].Value,"Invoke");
                CheckWorld();
                Require(Ready,"simulation gate invalidated");
            }
            catch { Fault("host step failed"); throw; }
        }

        // No exception may cross the callback boundary. During observation
        // the only reasons to suppress an update are a foreign thread,
        // a stale native receiver or a recursive invocation.
        void Dispatch(int i)
        {
            if(thread!=Thread.CurrentThread.ManagedThreadId) { Fault("wrong thread"); return; }
            if(!published) { echoes=echoes==0 ? 1<<i : -1; return; }
            if(finished || Interlocked.Exchange(ref inCallback,1)!=0) { Fault("reentry"); return; }
            try
            {
                bool gate=!Observing;
                // Closing or awaiting readback is still a closed control
                // gate, even if a deferred loop calls our wrapper again.
                if(gate && !Ready)return;
                if(!SameGroup(i)) { Fault("stale group"); return; }
                if(!closing && !Faulted)
                {
                    if(!started && i==0)started=true;
                    if((started || !Observing) && i!=next)Fault("order");
                }
                if(gate && !Ready)return;
                ranSimulation=false;
                inSimulationGate=gate && i==(int)Root.Simulation;
                bool allow;
                try { allow=!gate || before((Root)i); }
                finally { inSimulationGate=false; }
                if(ranSimulation && allow) { Fault("duplicate host step"); return; }
                if(gate && (!Ready || !SameGroup(i))) { Fault("gate invalidated"); return; }
                if(allow)N.Call(originals[i].Value,"Invoke");
                if(!SameGroup(i)) { Fault("group changed during update"); return; }
                if(gate && Ready)after((Root)i,allow || ranSimulation);
                if(started && !Faulted && !closing)
                {
                    next=(i+1)%3;
                    if(next==0)cycles++;
                }
            }
            finally { Volatile.Write(ref inCallback,0); }
        }

        unsafe void Wrap(P type)
        {
            P method=N.ExactMethod(N.Class(Order),"IsInCurrentPlayerLoop",true,
                "System.Boolean",Node+"/UpdateFunction");
            P klass=N.ParameterClass(method,0);
            N.ExactMethod(klass,"Invoke",false,"System.Void");
            N.ExactMethod(N.Class(MarshalType),"GetDelegateForFunctionPointer",true,
                "System.Delegate","System.IntPtr","System.Type");
            for(int i=0;i<3;i++)
            {
                relays[i]=new Relay(this,i);
                FrameProbe.Pulse pulse=relays[i].Run;
                thunks.Add(pulse);
                P ptr=Marshal.GetFunctionPointerForDelegate(pulse);
                P callback=N.Static(MarshalType,"GetDelegateForFunctionPointer",(P)(&ptr),type);
                wrappers[i]=new N.Ref(N.ExactObject(callback,klass));
                Require(N.Call(callback,"GetType")==type,"wrong delegate type");
                for(int j=0;j<i;j++)Require(wrappers[j].Value!=callback,"duplicate wrapper");
                echoes=0;
                N.Call(callback,"Invoke");
                Require(echoes==(1<<i) && !Faulted,"callback roundtrip");
            }
        }
        sealed class Row
        {
            internal P Type, Callback;
            internal int Parent, Index, Count;
            // Opaque native values. Never write, invoke or log these.
            internal string Function, Condition;
        }

        // Hold the managed tree while comparing identities. Array elements
        // are boxed copies. Clone every array on the path we write back.
        sealed class Tree : IDisposable
        {
            readonly N.Ref root;
            readonly List<Row> rows=new List<Row>();
            readonly int[] positions={ -1,-1,-1 };
            readonly RootDispatch owner;
            internal bool Orphan { get; private set; }

            internal Tree(RootDispatch value)
            {
                owner=value;
                root=new N.Ref(N.ExactObject(N.Static(Loop,"GetCurrentPlayerLoop"),N.Class(Node)));
                try { Visit(root.Value,-1,-1,0); }
                catch { root.Dispose(); throw; }
            }
            static unsafe N.Ref Item(P array,int index)
            {
                return new N.Ref(N.ExactObject(N.Call(array,"GetValueImpl",(P)(&index)),N.Class(Node)));
            }
            void Visit(P node,int parent,int index,int depth)
            {
                Require(depth<=16 && rows.Count<4096,"loop traversal limit");
                var row=new Row { Parent=parent, Index=index, Type=N.Field(node,"type"),
                    Callback=N.Field(node,"updateDelegate"),
                    Function=N.Text(N.ValueCall(N.Field(node,"updateFunction"),"ToString")),
                    Condition=N.Text(N.ValueCall(N.Field(node,"loopConditionFunction"),"ToString")) };
                int position=rows.Count;
                rows.Add(row);
                P children=N.Field(node,"subSystemList");
                row.Count=children==P.Zero ? 0 : N.Int(N.Call(children,"get_Length"));
                Require(row.Count>=0 && row.Count<=4096-rows.Count,"loop node count");
                int i=Array.IndexOf(owner.labels,row.Type);
                // A new owner can change its own delegate, native function
                // and layout. On detach, touch only our original leaf slots.
                int ours=-1;
                for(int k=0;k<3;k++)if(row.Callback==owner.wrappers[k].Value)ours=k;
                if(ours>=0 && i!=ours)
                {
                    Require(owner.closing,"relocated wrapper");
                    Orphan=true;
                }
                if(i>=0 && (!owner.closing || i==ours))
                {
                    bool valid=positions[i]==-1 && row.Count==0 && parent>=0 &&
                        rows[parent].Type!=P.Zero && N.Text(N.Call(rows[parent].Type,"get_FullName"))==parents[i] &&
                        row.Function=="0" && row.Condition=="0";
                    Require(valid || owner.closing,"unexpected ECS leaf");
                    if(!valid)Orphan=true;
                    positions[i]=valid ? position : -2;
                }
                for(int j=0;j<row.Count;j++)
                    using(var child=Item(children,j)) Visit(child.Value,position,j,depth+1);
            }

            internal P Receiver(int slot)
            {
                return positions[slot]<0 ? P.Zero : rows[positions[slot]].Callback;
            }

            internal void Capture()
            {
                Require(positions[0]>=0 && positions[0]<positions[1] && positions[1]<positions[2],
                    "missing or unordered ECS groups");
                for(int i=0;i<3;i++)
                {
                    P receiver=Receiver(i);
                    owner.originals[i]=new N.Ref(receiver);
                    using(var list=new N.Ref(N.Call(receiver,"GetInvocationList")))
                        Require(N.Int(N.Call(list.Value,"get_Length"))==1,"multicast ECS group");
                    using(var target=new N.Ref(N.Call(receiver,"get_Target")))
                    using(var method=new N.Ref(N.Call(receiver,"get_Method")))
                    {
                        P type=N.Call(target.Value,"GetType");
                        Require(N.Call(receiver,"GetType")==N.Call(owner.wrappers[i].Value,"GetType") &&
                            N.Text(N.Call(type,"get_FullName")).Replace('+','/')==Order+"/DummyDelegateWrapper" &&
                            N.Call(type,"get_DeclaringType")==N.TypeOf(Order) &&
                            N.Call(method.Value,"get_DeclaringType")==type &&
                            N.Text(N.Call(method.Value,"get_Name"))=="TriggerUpdate" &&
                            N.Call(target.Value,"get_System")==owner.systems[i].Value,
                            "ECS receiver changed");
                    }
                }
            }

            internal bool Same(Tree other)
            {
                if(rows.Count!=other.rows.Count)return false;
                for(int i=0;i<rows.Count;i++)
                {
                    var a=rows[i]; var b=other.rows[i];
                    if(a.Type!=b.Type || a.Callback!=b.Callback || a.Function!=b.Function ||
                        a.Condition!=b.Condition || a.Parent!=b.Parent ||
                        a.Index!=b.Index || a.Count!=b.Count)return false;
                }
                return true;
            }

            internal int Mask()
            {
                int mask=0;
                for(int i=0;i<3;i++)if(Receiver(i)==owner.wrappers[i].Value)mask|=1<<i;
                return mask;
            }

            // Scan every slot, including foreign groups and multicast lists.
            // Retirement is read-only, never repair a replacement world's loop.
            internal unsafe bool ClearOfOldDelegates()
            {
                if (Orphan || Mask()!=0) return false;
                foreach (var row in rows)
                {
                    if (row.Callback==P.Zero) continue;
                    using (var list=new N.Ref(N.Call(row.Callback,"GetInvocationList")))
                    {
                        int count=N.Int(N.Call(list.Value,"get_Length"));
                        if (count<1 || count>4096) return false;
                        for (int j=0;j<count;j++)
                        {
                            P item=N.Call(list.Value,"GetValueImpl",(P)(&j));
                            if (item==P.Zero) return false;
                            P target=N.Call(item,"get_Target");
                            for (int i=0;i<3;i++)
                            {
                                if (item==owner.wrappers[i].Value || item==owner.originals[i].Value) return false;
                                if (target==P.Zero) continue;
                                P old=N.Call(owner.originals[i].Value,"get_Target");
                                if (target==old || (N.Call(target,"GetType")==N.Call(old,"GetType") &&
                                    N.Call(target,"get_System")==owner.systems[i].Value)) return false;
                            }
                        }
                    }
                }
                return true;
            }

            static unsafe void Replace(P node,int[] path,int depth,P previous,P next)
            {
                if(depth==path.Length)
                {
                    Require(N.Field(node,"updateDelegate")==previous,"stale leaf");
                    N.PutReference(node,"updateDelegate",next);
                    Require(N.Field(node,"updateDelegate")==next,"delegate write failed");
                    return;
                }
                P source=N.Field(node,"subSystemList");
                using(var copy=new N.Ref(N.Call(source,"Clone")))
                {
                    Require(copy.Value!=source,"loop array aliases original");
                    int slot=path[depth];
                    using(var child=Item(copy.Value,slot))
                    {
                        Replace(child.Value,path,depth+1,previous,next);
                        N.Call(copy.Value,"SetValueImpl",child.Value,(P)(&slot));
                        using(var written=Item(copy.Value,slot))
                            Require(N.Field(written.Value,"updateDelegate")==N.Field(child.Value,"updateDelegate") &&
                                N.Field(written.Value,"subSystemList")==N.Field(child.Value,"subSystemList"),
                                "PlayerLoopSystem array write failed");
                    }
                    N.PutReference(node,"subSystemList",copy.Value);
                    Require(N.Field(node,"subSystemList")==copy.Value,"loop child array write failed");
                }
            }

            internal void Change(int slot,P next)
            {
                int at=positions[slot];
                var path=new List<int>();
                for(int p=at;rows[p].Parent>=0;p=rows[p].Parent)path.Add(rows[p].Index);
                path.Reverse();
                Replace(root.Value,path.ToArray(),0,rows[at].Callback,next);
                rows[at].Callback=next;
            }

            internal void Set()
            {
                N.Static(Loop,"SetPlayerLoop",N.Unbox(root.Value));
            }

            public void Dispose() { root.Dispose(); }
        }

        Tree pending;
        bool waitingForControl;
        RootDispatch Begin()
        {
            if(Interlocked.CompareExchange(ref active,this,null)!=null)
            {
                if(Observing)binding.Dispose();
                return null;
            }
            string stage="binding";
            try
            {
                Require(binding.Matches(),"inactive binding");
                stage="contracts";
                N.ExactMethod(N.Class(Loop),"SetPlayerLoop",true,"System.Void",Node);
                N.ExactMethod(N.Class("System.Array"),"SetValueImpl",false,"System.Void","System.Object","System.Int32");
                N.ExactMethod(N.Class("System.Array"),"Clone",false,"System.Object");
                N.ExactMethod(N.Class("System.IntPtr"),"ToString",false,"System.String");
                Require(N.FieldShape(Node,"updateFunction")=="System.IntPtr" &&
                    N.FieldShape(Node,"loopConditionFunction")=="System.IntPtr","loop function layout");
                stage="root-groups";
                for(int i=0;i<3;i++)
                {
                    labels[i]=N.TypeOf(groups[i]);
                    systems[i]=new N.Ref(N.ExactObject(
                        N.Call(binding.Root.Value,"GetExistingSystemManaged",labels[i]),N.Class(groups[i])));
                }
                stage="schedule";
                FrameSchedule.Read(type=>{stage="delegate-conversion";Wrap(type);});
                stage="read-current";
                CheckWorld();
                pending=new Tree(this);
                stage="verify-receivers";
                pending.Capture();
                stage="compare-current";
                using(var baseline=new Tree(this))
                {
                    Require(baseline.Same(pending),"changed loop before install");
                    stage="copy-and-write";
                    for(int i=0;i<3;i++)pending.Change(i,wrappers[i].Value);
                    stage="verify-original";
                    using(var verify=new Tree(this))
                        Require(baseline.Same(verify),"changed loop during preparation");
                    CheckWorld();
                    stage="set-loop";
                    published=true;
                    pending.Set();
                    stage="readback";
                    using(var current=new Tree(this))
                    {
                        if(pending.Same(current))Confirm();
                        else
                        {
                            Require(baseline.Same(current),"loop changed during registration");
                            waitingForControl=!Observing;
                        }
                    }
                    CheckWorld();
                }
                Report(log,(Observing?"observe":"control")+" requested generation="+binding.Generation+
                    " native="+binding.RawSequence+" active="+installed);
                return this;
            }
            catch(Exception ex)
            {
                Fault("setup stage="+stage+" "+ex.GetType().Name);
                if(!published) { Finish(true); return null; }
                return Poll(0,true) ? this : null;
            }
        }

        void Confirm()
        {
            waitingForControl=false;
            pending.Dispose();
            pending=null;
            installed=true;
        }

        // Poll outside a root callback. Unity may defer publishing its new
        // loop until the next frame. Never modify another owner's delegate.
        internal bool Poll(long now,bool cancel)
        {
            if(finished)return false;
            if(thread!=Thread.CurrentThread.ManagedThreadId || Volatile.Read(ref inCallback)!=0)
            {
                if(cancel)closing=true;
                return true;
            }
            try
            {
                if(!N.Bool(N.Static("UnityEngine.Object","CurrentThreadIsMainThread")))return true;
                if(!published) { Finish(true); return false; }
                if(!closing && !cancel && !Faulted)
                {
                    CheckWorld();
                    using(var current=new Tree(this))
                    {
                        if(pending!=null)
                        {
                            if(pending.Same(current))Confirm();
                            else if(current.Mask()!=0)Fault("partial install");
                        }
                        else if(current.Mask()!=7)Fault("registration changed");
                    }
                    if(Observing && cycles<4 && now>=deadline)Fault("timeout");
                }
            }
            catch(Exception ex) { Fault("check "+ex.GetType().Name); }
            if(!cancel && !closing && (!Observing || (!Faulted && cycles<4)))return true;
            closing=true;
            try { return Restore(); }
            catch(Exception ex)
            {
                // SetPlayerLoop can report an error after publication. Keep
                // the thunks rooted until readback succeeds.
                Fault("restore "+ex.GetType().Name);
                return true;
            }
        }

        // A default-world switch alone is never proof of destruction. Keep
        // the original strong pin until a live, distinct replacement exists.
        internal bool OriginDestroyed()
        {
            if (thread!=Thread.CurrentThread.ManagedThreadId || active!=this || Observing ||
                finished || Volatile.Read(ref inCallback)!=0 ||
                !N.Bool(N.Static("UnityEngine.Object","CurrentThreadIsMainThread"))) return false;
            P old=binding.Root.Value;
            const string world="Unity.Entities.World", get="get_DefaultGameObjectInjectionWorld";
            P current=N.Static(world,get);
            return old!=P.Zero && current!=P.Zero && current!=old &&
                !N.Bool(N.Call(old,"get_IsCreated")) && N.Bool(N.Call(current,"get_IsCreated")) &&
                current==N.Static(world,get);
        }

        // GetCurrentPlayerLoop cannot certify a queued write. The adapter
        // must independently attest an empty queue and lifecycle completion.
        internal bool RetireDestroyed(Func<bool> verified)
        {
            if (verified==null || !published || pending!=null || !OriginDestroyed()) return false;
            try
            {
                if (!verified()) return false;
                using (var first=new Tree(this))
                using (var second=new Tree(this))
                {
                    if (!first.ClearOfOldDelegates() || !second.ClearOfOldDelegates() ||
                        !first.Same(second) || !verified() || !OriginDestroyed()) return false;
                }
                closing=true;
                Finish(true);
                return true;
            }
            catch (Exception) { Fault("retirement check"); return false; }
        }

        bool Restore()
        {
            if(!binding.Matches())
            {
                if(waitingForControl)return true;
                Finish(false);
                return false;
            }
            using(var current=new Tree(this))
            {
                int mask=current.Mask();
                // A synchronous SetPlayerLoop may leave an earlier queued
                // install outstanding. Seeing the original tree once does
                // not prove that our closed control delegates are retired.
                if(waitingForControl)
                {
                    if(!pending.Same(current))return true;
                    Confirm();
                }
                if(mask==0 && pending==null)
                {
                    Finish(!current.Orphan);
                    return false;
                }
                int restore=0;
                for(int i=0;i<3;i++)
                {
                    if((mask & (1<<i))==0 || !SameGroup(i))continue;
                    restore|=1<<i;
                }
                if(mask!=0 && restore==0) { Finish(false); return false; }
                using(var copy=new Tree(this))
                {
                    Require(copy.Same(current),"changed loop before removal");
                    for(int i=0;i<3;i++)
                        if((restore & (1<<i))!=0)copy.Change(i,originals[i].Value);
                    using(var verify=new Tree(this))
                        Require(current.Same(verify),"changed loop during removal");
                    Require(binding.Matches(),"changed world during removal");
                    for(int i=0;i<3;i++)
                        if((restore & (1<<i))!=0)Require(SameGroup(i),"changed group during removal");
                    // An outstanding delayed install may still be invisible.
                    // Publish the current tree to cancel that queued change.
                    copy.Set();
                    using(var actual=new Tree(this))
                    {
                        if(!copy.Same(actual))
                        {
                            if(actual.Mask()!=0)return true;
                            Fault("loop changed during removal");
                        }
                    }
                    Finish(mask==restore && !current.Orphan);
                    return false;
                }
            }
        }

        void Finish(bool detached)
        {
            finished=true;
            if(pending!=null) { pending.Dispose(); pending=null; }
            for(int i=0;i<3;i++)
            {
                if(relays[i]!=null)Volatile.Write(ref relays[i].Target,null);
                if(wrappers[i]!=null)wrappers[i].Dispose();
                if(originals[i]!=null)originals[i].Dispose();
                if(systems[i]!=null)systems[i].Dispose();
            }
            if(Observing)binding.Dispose();
            Interlocked.CompareExchange(ref active,null,this);
            Report(log,(failure??(Observing && cycles>=4?"observed":"cancelled"))+
                " cycles="+cycles+" detached="+detached);
        }

        public void Dispose() { Poll(0,true); }
    }
}
