using System;
using System.IO;
using System.Collections.Generic;
using P=System.IntPtr;

namespace DnoCoop.Il2Cpp
{
    // Minimal boxes and collections. Unexpected calls, including setting any
    // Enabled flag, abort the test.
    static class Native
    {
        public static int Case, Disposed, Live, Version, Defaults;
        static int Sequence { get { return Case>=14 ? 0 : 4; } }
        static readonly Dictionary<P,string> Texts=new Dictionary<P,string>();
        static P Id(int id) { return new P(id); }
        static P Str(string text)
        {
            P id=Id(1000+Texts.Count);
            Texts.Add(id,text);
            return id;
        }
        public static P Class(string name){return Str(name);}
        public static P ExactMethod(P klass,string name,bool isStatic,string result,params string[] args)
        {
            if(Case==12 && name=="GetTypeOfSystem") throw new MissingMethodException();
            return Str(name);
        }
        public static P ReturnClass(P method){return method;}
        public static P ParameterClass(P method,uint index){return method;}
        public static void ValueClass(P type){}
        public static P ExactObject(P obj,P type){return obj;}
        public static P Unbox(P value){return value;}
        public static int Int(P value){return value.ToInt32();}
        public static ulong ReadUInt64(P value){return (ulong)value.ToInt64();}
        public static string Text(P value){return Texts[value];}
        public static bool Bool(P value){return value!=P.Zero;}
        public static P StaticField(string type,string field)
        {
            if(field!="Temp")throw new Exception("allocator");
            return Id(50);
        }
        public static P Static(string type,string method)
        {
            if(method=="CurrentThreadIsMainThread")return Id(Case==1?0:1);
            if(method=="get_DefaultGameObjectInjectionWorld")
            {
                Defaults++;
                if(Case==13)return P.Zero;
                if((Case==15 && Defaults>1) || (Case==16 && Disposed>0) || (Case==24 && Disposed==2))return Id(8);
                return Id(9);
            }
            throw new Exception(method);
        }
        public static P Call(P obj,string method,params P[] args)
        {
            switch(method)
            {
                case "get_IsCreated":return Id(Case==2 || (Case==22 && Disposed==2)?0:1);
                case "get_SequenceNumber":return Id(Case==17 && Disposed==2?1:Sequence);
                case "get_Version":return Id(Version);
                case "get_Unmanaged":return Id(10);
                case "get_Systems":return Id(11);
                case "get_World":return Id(Case==3?8:9);
                case "get_SystemHandle":return Id(21);
                case "GetType":return Id(Case==4?32:31);
                case "get_Assembly":return Id(55);
                case "get_FullName":return Str(Int(obj)==55?"DNO.Main, Version=1.0.0.0":
                    Int(obj)==31?"Systems.CameraControllerSystem":"Systems.DeadProcessorSystem");
            }
            throw new Exception(method);
        }
        public static unsafe P ValueCall(P obj,string method,params P[] args)
        {
            int value=Int(obj);
            switch(method)
            {
                case "get_IsCreated":return Id(Case==21 && Disposed==1?0:1);
                case "get_Version":return Id(Case==19 || (Case==25 && Disposed==1)?Version+1:Version);
                case "get_SequenceNumber":return Id(Case==5 || Case==18 || (Case==20 && Disposed==2)?8:Sequence);
                case "get_Count":return Id(Case==6?16385:1);
                case "get_Item":
                    int i=*(int*)args[0];
                    if(value==11)return Id(20);
                    if(value==12)return Id(Case==7?21:22);
                    return Id(i==0 ? 21 : Case==8 ? 21 : 22);
                case "IsSystemValid":return Id((Case==9 && Int(args[0])==22) || (Case==29 && Disposed==2) ? 0 : 1);
                case "ToUlong":return Case==31 && value==22 ? new P((1L<<40)+22) : obj;
                case "GetAllUnmanagedSystems":return Id(12);
                case "GetAllSystems":return Id(13);
                case "get_Length":return Id(value==12 ? (Case==26?2:1) : Case==10?1:Case==27?3:2);
                case "GetTypeOfSystem":
                    if(Case==32 && Disposed==2)Version++;
                    return Id(Case==30 && Disposed==2 ? 31 : Int(args[0])+10);
                case "Dispose":
                    Disposed++;
                    if(Case==11)Version++;
                    if(Case==28 && Disposed==2)throw new InvalidOperationException("array release failed");
                    return P.Zero;
            }
            throw new Exception(method);
        }
        internal sealed class Ref:IDisposable
        {
            public P Value;
            public Ref(P p){if(p==P.Zero)throw new Exception("null ref");Value=p;Live++;}
            public void Dispose(){if(Value!=P.Zero){Live--;Value=P.Zero;}}
        }
    }

    class TestSystems
    {
        static int count;
        static void Check(bool ok,string message)
        {
            if(!ok)throw new InvalidDataException(message);
            Console.WriteLine("PASS "+message);count++;
        }

        const ulong Local=(1UL<<40)+9;

        static void PinnedSuccess(int scenario,ulong sequence)
        {
            Native.Case=scenario; Native.Version=17; Native.Disposed=Native.Defaults=0;
            var reader=new NativeSystems();
            using(var pin=new Native.Ref(new P(9)))
            {
                var rows=reader.Snapshot(pin,sequence,Local,17);
                Check(rows.Length==2 && rows[0].Managed && !rows[1].Managed &&
                    rows[0].World==Local && rows[1].World==Local &&
                    rows[0].Handle==21 && rows[1].Handle==22,"local identity for native sequence "+sequence);
                var later=reader.Snapshot(pin,sequence,Local+1,17);
                Check(later.Length==2 && later[0].World==Local+1 && later[1].World==Local+1 &&
                    !rows[0].Same(later[0]) && !rows[1].Same(later[1]) && Native.Live==1 &&
                    pin.Value==new P(9),"same Unity World, distinct map lifetime and borrowed pin "+sequence);
            }
            Check(Native.Live==0 && Native.Disposed==4,"release pinned inventory resources "+sequence);
        }

        static void PinnedReject(int scenario,ulong sequence,ulong generation,string reason,int disposals,int pointer=9)
        {
            Native.Case=scenario; Native.Version=17; Native.Disposed=Native.Defaults=0;
            var reader=new NativeSystems();
            using(var pin=pointer==0 ? null : new Native.Ref(new P(pointer)))
            {
                if(pointer<0)pin.Dispose();
                string result=null;
                try { reader.Snapshot(pin,sequence,generation,17); }
                catch(InvalidOperationException ex) { result=ex.Message; }
                Check(result!=null && result.Contains(reason) && (pointer<=0 || pin.Value==new P(pointer)),
                    "pinned inventory rejected "+reason);
            }
            Check(Native.Live==0 && Native.Disposed==disposals,"pinned cleanup for "+reason);
        }

        static void BindingLifecycle()
        {
            Native.Case=14; Native.Version=17; Native.Disposed=Native.Defaults=0;
            var first=new NativeWorldBinding();
            Check(first.Matches() && first.RawSequence==0 && first.Generation!=0 && Native.Live==1,
                "Unity zero receives a nonzero map generation");
            int defaults=Native.Defaults;
            bool allowed=true;
            var other=new System.Threading.Thread(()=>{ allowed=first.Matches(); });
            other.Start(); other.Join();
            Check(!allowed && defaults==Native.Defaults,"foreign thread does not query native objects");
            Native.Case=15;
            Check(!first.Matches(),"identical raw sequence cannot mask changed default instance");
            Native.Case=0;
            Check(!first.Matches(),"same pointer cannot mask native generation change");
            Native.Case=14;
            first.Dispose(); first.Dispose();
            Check(!first.Matches() && Native.Live==0,"released generation never revives");
            using(var second=new NativeWorldBinding())
                Check(second.Generation>first.Generation && second.RawSequence==0 && second.Matches(),
                    "rebinding one native world never reuses the previous map identity");
            Native.Case=1;
            bool refused=false;
            try { using(var unexpected=new NativeWorldBinding()){} }
            catch(InvalidOperationException){ refused=true; }
            Check(refused && Native.Live==0,"off-thread acquisition cannot retain a world");
        }

        static void ResolveSuccess(int scenario,ulong key)
        {
            Native.Case=scenario; Native.Version=17; Native.Disposed=Native.Defaults=0;
            using(var binding=new NativeWorldBinding())
            {
                var system=new ReplicaSystem(binding.Generation,key,false,"DNO.Main","Systems.DeadProcessorSystem");
                using(var result=new NativeSystems().ResolveUnmanaged(binding,system,17))
                    Check(result.Value==new P(22) && Native.Live==2 && Native.Disposed==2 && binding.Matches(),
                        "independent boxed handle after complete inventory "+scenario);
                Check(Native.Live==1 && binding.Matches(),"resolution borrows binding "+scenario);
            }
            Check(Native.Live==0,"released resolved handle "+scenario);
        }

        static void ResolveFailure(int scenario,string reason,int disposed,ulong key=22,bool managed=false,
            string assembly="DNO.Main",string name="Systems.DeadProcessorSystem",bool stale=false,int version=17)
        {
            Native.Case=scenario; Native.Version=17; Native.Disposed=Native.Defaults=0;
            using(var binding=new NativeWorldBinding())
            {
                var system=new ReplicaSystem(binding.Generation+(stale?1UL:0UL),key,managed,assembly,name);
                string error=null;
                try { using(var result=new NativeSystems().ResolveUnmanaged(binding,system,version)){} }
                catch(InvalidOperationException ex) { error=ex.Message; }
                Check(error!=null && error.Contains(reason),"resolution refused "+scenario+" "+reason+" actual="+error);
                Check(Native.Live==1 && Native.Disposed==disposed,"no dangling handle on failure "+scenario);
            }
        }

        static void Resolution()
        {
            ResolveSuccess(0,22);
            ResolveSuccess(14,22);
            ResolveSuccess(31,(1UL<<40)+22);
            ResolveFailure(14,"invalid unmanaged request",0,stale:true);
            ResolveFailure(14,"invalid unmanaged request",0,key:0);
            ResolveFailure(14,"invalid unmanaged request",0,managed:true);
            ResolveFailure(14,"before enumeration world version",0,version:16);
            ResolveFailure(14,"unmanaged identity mismatch",2,key:21,name:"Systems.CameraControllerSystem");
            ResolveFailure(14,"unmanaged identity mismatch",2,assembly:"Other");
            ResolveFailure(14,"unmanaged identity mismatch",2,name:"Other");
            ResolveFailure(31,"missing unmanaged system",2);
            ResolveFailure(26,"ambiguous unmanaged handle",1);
            ResolveFailure(27,"unexpected handle",2);
            ResolveFailure(28,"array release failed",2);
            ResolveFailure(29,"dead system",2);
            ResolveFailure(30,"resolved unmanaged identity changed",2);
            ResolveFailure(32,"after resolution unmanaged version",2);
            ResolveFailure(24,"after enumeration default world replaced",2);
            ResolveFailure(17,"after enumeration world sequence",2);
            ResolveFailure(20,"after enumeration unmanaged sequence",2);
            ResolveFailure(22,"after enumeration world disposed",2);
            ResolveFailure(11,"between passes world version",1);
            Native.Case=14; Native.Version=17; Native.Disposed=Native.Defaults=0;
            using(var binding=new NativeWorldBinding())
            {
                var reader=new NativeSystems();
                var system=new ReplicaSystem(binding.Generation,22,false,"DNO.Main","Systems.DeadProcessorSystem");
                bool refused=false;
                int before=Native.Defaults;
                var worker=new System.Threading.Thread(()=>{
                    try { using(var value=reader.ResolveUnmanaged(binding,system,17)){} }
                    catch(InvalidOperationException){ refused=true; }
                });
                worker.Start(); worker.Join();
                Check(refused && Native.Defaults==before && Native.Disposed==0 && Native.Live==1,
                    "foreign resolution rejected before touching native objects");
            }
        }

        public static void Main()
        {
            BindingLifecycle();
            Resolution();
            string[] expected={
                "managed=1 unmanaged=1 policyMatches=1 sequence=4 version=17",
                "inspection off main thread", "no menu world (not created)", "foreign managed system", "wrong managed type",
                "unmanaged sequence=8 expected=4", "unexpected count", "ambiguous unmanaged handle",
                "unexpected handle", "dead system", "incomplete inventory", "between passes world version=18 expected=17",
                "System inventory unavailable:", "no menu world (no default instance)",
                "managed=1 unmanaged=1 policyMatches=1 sequence=0 version=17",
                "No live default world", "between passes default world replaced",
                "after enumeration world sequence=1 expected=0", "before enumeration unmanaged sequence=8 expected=0",
                "before enumeration unmanaged version=18 expected=17", "after enumeration unmanaged sequence=8 expected=0",
                "between passes unmanaged world disposed", "after enumeration world disposed",
                "zero generation outside menu diagnostics"
            };
            int[] disposals={2,0,0,0,2,0,0,1,2,1,2,1,0,0,2,0,1,2,0,0,2,1,2,0};
            for(int i=0;i<expected.Length;i++)
            {
                Native.Case=i; Native.Version=17; Native.Disposed=Native.Defaults=0;
                string result=null;
                if(i==23)
                {
                    try { new NativeSystems().Snapshot(new P(9),0,17); }
                    catch(InvalidOperationException ex) { result=ex.Message; }
                }
                else NativeSystems.Inspect(s=>result=s);
                Check(result!=null && result.Contains(expected[i]) && (i!=1 || Native.Defaults==0),
                    "inventory case "+i+" "+result);
                Check(Native.Live==0,"no handles remain "+i);
                Check(Native.Disposed==disposals[i],"release arrays "+i);
            }
            PinnedSuccess(14,0);
            PinnedSuccess(0,4);
            PinnedReject(14,0,0,"missing local generation",0);
            PinnedReject(14,0,Local,"missing world reference",0,0);
            PinnedReject(14,0,Local,"before enumeration missing world",0,-1);
            PinnedReject(1,4,Local,"snapshot off main thread",0);
            PinnedReject(14,0,Local,"before enumeration default world replaced",0,8);
            PinnedReject(16,0,Local,"between passes default world replaced",1);
            PinnedReject(24,0,Local,"after enumeration default world replaced",2);
            PinnedReject(14,4,Local,"before enumeration world sequence=0 expected=4",0);
            PinnedReject(17,0,Local,"after enumeration world sequence=1 expected=0",2);
            PinnedReject(11,4,Local,"between passes world version=18 expected=17",1);
            PinnedReject(18,0,Local,"before enumeration unmanaged sequence=8 expected=0",0);
            PinnedReject(20,0,Local,"after enumeration unmanaged sequence=8 expected=0",2);
            PinnedReject(25,0,Local,"between passes unmanaged version=18 expected=17",1);
            PinnedReject(21,0,Local,"between passes unmanaged world disposed",1);
            PinnedReject(22,0,Local,"after enumeration world disposed",2);
            Console.WriteLine("Checks passed "+count);
        }
    }
}
