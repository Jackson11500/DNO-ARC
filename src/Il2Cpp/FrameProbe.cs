using System;
using System.Runtime.InteropServices;
using System.Threading;
using P = System.IntPtr;
using N = DnoCoop.Il2Cpp.Native;

namespace DnoCoop.Il2Cpp
{
    // A bounded observation, never an update gate. No PlayerLoop replacement,
    // world changes or invocation of an existing game delegate.
    internal sealed class FrameProbe
    {
        const string App = "Unity.Entities.RuntimeApplication";
        const string Marshaller = "System.Runtime.InteropServices.Marshal";
        const string Pre = "PreFrameUpdate", Post = "PostFrameUpdate";
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        internal delegate void Pulse();

        // Only these no-argument callbacks cross the boundary. Root the thunks
        // for the entire process, including in the event of failed cleanup.
        static readonly Pulse test = Test, enter = Enter, leave = Leave;
        static int echoes;
        static FrameProbe active;
        static void Test() { Interlocked.Increment(ref echoes); }
        static void Enter() { Signal(true); }
        static void Leave() { Signal(false); }
        static void Signal(bool before)
        {
            var owner = Volatile.Read(ref active);
            if (owner == null) return;
            try
            {
                if (owner.thread != Thread.CurrentThread.ManagedThreadId)
                { Interlocked.Exchange(ref owner.wrongThread,1); return; }
                if (owner.failed || owner.pairs >= 4) return;
                // A subscription from the menu can land between the two events.
                if (!before && !owner.started && owner.pairs == 0 && !owner.skipped)
                { owner.skipped=true; return; }
                if (owner.started == before) { owner.failed=true; return; }
                owner.started=before;
                if (!before) owner.pairs++;
            }
            catch { owner.failed=true; }
        }

        readonly int thread = Thread.CurrentThread.ManagedThreadId;
        readonly Action<string> log;
        readonly long deadline;
        N.Ref pre, post;
        bool started, failed, skipped, finished;
        int pairs, wrongThread;
        bool loopVerified;
        internal bool CanObserveRoots { get; private set; }
        FrameProbe(long now,Action<string> log) { this.log=log; deadline=now+2500; }

        static void Require(bool ok, string reason)
        {
            if (!ok) throw new InvalidOperationException(reason);
        }

        static unsafe N.Ref Wrap(P type,P klass,Pulse callback)
        {
            P ptr=Marshal.GetFunctionPointerForDelegate(callback);
            P result=N.Static(Marshaller,"GetDelegateForFunctionPointer",(P)(&ptr),type);
            // Verify exact type before using the parameterless delegate.
            Require(result!=P.Zero && N.Call(result,"GetType")==type,"delegate conversion");
            N.ExactObject(result,klass);
            return new N.Ref(result);
        }

        static void Echo(P type,P klass)
        {
            using(var sample=Wrap(type,klass,test))
            {
                int before=Volatile.Read(ref echoes);
                N.Call(sample.Value,"Invoke");
                Require(Volatile.Read(ref echoes)==before+1,"callback did not return exactly once");
            }
        }

        internal static FrameProbe Begin(long now,Action<string> log)
        {
            if (Volatile.Read(ref active)!=null) return null;
            var probe=new FrameProbe(now,log);
            try
            {
                Require(N.Bool(N.Static("UnityEngine.Object","CurrentThreadIsMainThread")),"off Unity thread");
                N.ExactMethod(N.Class(Marshaller),"GetDelegateForFunctionPointer",true,
                    "System.Delegate","System.IntPtr","System.Type");
                P klass=N.Class("System.Action"), action=N.TypeOf("System.Action");
                N.ExactMethod(klass,"Invoke",false,"System.Void");
                try
                {
                    string counter="matched";
                    string info=FrameSchedule.Read(type=>{
                        try
                        {
                            P check=N.ExactMethod(N.Class("Unity.Entities.ScriptBehaviourUpdateOrder"),
                                "IsInCurrentPlayerLoop",true,"System.Boolean",
                                "UnityEngine.LowLevel.PlayerLoopSystem/UpdateFunction");
                            P update=N.ParameterClass(check,0);
                            N.ExactMethod(update,"Invoke",false,"System.Void");
                            Echo(type,update);
                        }
                        catch(Exception ex) { counter="unavailable: "+ex.Message; }
                    });
                    log("Unity PlayerLoop registration "+info);
                    log("PlayerLoop UpdateFunction counter "+counter);
                    probe.loopVerified=counter=="matched";
                }
                catch(Exception ex) { log("PlayerLoop probe unavailable: "+ex.Message); }
                Echo(action,klass);
                log("System.Action counter matched");
                foreach(string name in new[]{Pre,Post})
                {
                    Require(N.FieldShape(App,name)=="System.Action","event type");
                    N.ExactMethod(N.Class(App),"add_"+name,true,"System.Void","System.Action");
                    N.ExactMethod(N.Class(App),"remove_"+name,true,"System.Void","System.Action");
                    Require(N.StaticField(App,name)==P.Zero,"existing subscriber, skipped "+name);
                }
                probe.pre=Wrap(action,klass,enter);
                probe.post=Wrap(action,klass,leave);
                Require(probe.pre.Value!=probe.post.Value,"identical event receivers");
                Volatile.Write(ref active,probe);
                probe.Subscribe(Pre,probe.pre);
                probe.Subscribe(Post,probe.post);
                return probe;
            }
            catch(Exception ex)
            {
                probe.Finish("unavailable: "+ex.Message);
                return null;
            }
        }

        void Subscribe(string name,N.Ref receiver)
        {
            Require(N.StaticField(App,name)==P.Zero,"event changed");
            N.Static(App,"add_"+name,receiver.Value);
            Require(N.StaticField(App,name)==receiver.Value,"subscription mismatch "+name);
        }

        bool Release(string name,ref N.Ref receiver)
        {
            if(receiver==null) return true;
            try
            {
                P current=N.StaticField(App,name);
                if(current==P.Zero) return true;
                // Never remove another subscriber or overwrite a delegate list.
                if(current!=receiver.Value) return false;
                N.Static(App,"remove_"+name,receiver.Value);
                return N.StaticField(App,name)==P.Zero;
            }
            catch { return false; }
            finally { receiver.Dispose(); receiver=null; }
        }

        void Finish(string status)
        {
            if(finished) return;
            finished=true;
            Interlocked.CompareExchange(ref active,null,this);
            bool removed=Release(Post,ref post) & Release(Pre,ref pre);
            CanObserveRoots=removed && loopVerified && status=="paired";
            log("ECS frame observation "+status+" pairs="+pairs+" detached="+removed);
        }

        internal bool Poll(long now,bool cancel)
        {
            if(!finished)
            {
                if(cancel) Finish("cancelled");
                else if(failed || Volatile.Read(ref wrongThread)!=0) Finish("invalid sequence or thread");
                else if(pairs>=4) Finish("paired");
                else if(now>=deadline) Finish("timeout");
            }
            return !finished;
        }
    }
}
