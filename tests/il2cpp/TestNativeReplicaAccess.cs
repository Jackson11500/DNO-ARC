using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using P = System.IntPtr;
using N = DnoCoop.Il2Cpp.Native;

namespace DnoCoop.Il2Cpp
{
    // Local boxed values for the production binding, inventory and adapter.
    // Managed list order 1,2,3 differs from the full inventory 2,1,4,3.
    internal static unsafe partial class Native
    {
        const string S = "Unity.Entities.SystemState", Wrapper="System.Reflection.Pointer";
        const string W = "Unity.Entities.World", U = "Unity.Entities.WorldUnmanaged";
        const string B = "Unity.Entities.ComponentSystemBase", H = "Unity.Entities.SystemHandle";
        const string A = "Unity.Collections.AllocatorManager/AllocatorHandle";
        const string List = W + "/NoAllocReadOnlyCollection`1<" + B + ">";
        const string Array = "Unity.Collections.NativeArray`1<" + H + ">";
        static readonly List<string> names = new List<string>();
        static readonly HashSet<string> declarations = new HashSet<string>();
        internal static int NativeWrites,Resolves;
        internal static int Live, Jobs, Writes, Released, Reads, Version;
        internal static bool Game, Editor, Matrix;
        internal static Action MatrixUpdate;
        internal static Action<int> InputUpdate;
        internal static string Fault;
        internal static bool[] Enabled;
        internal const ulong High = 1UL << 40;
        internal static readonly string[] Types = { "", "Systems.CameraControllerSystem",
            "Systems.DeadProcessorSystem", "Systems.FoodProductionSystem", "Systems.EnemySimulation" };
        internal static void Reset()
        {
            if (Live != 0) throw new Exception("Leaked roots");
            NativeWrites=Resolves=0;
            Jobs = Writes = Released = Reads = 0;
            Version = 23;
            Matrix=false;MatrixUpdate=null;InputUpdate=null;
            Game = true;
            Editor = false;
            Enabled = new[] { false, true, true, false, true };
            Fault = "";
        }
        internal sealed class Ref : IDisposable
        {
            internal P Value;
            internal Ref(P value)
            {
                if (value == P.Zero) throw new InvalidOperationException("missing reference");
                Value = value;
                Live++;
            }
            public void Dispose() { if (Value != P.Zero) { Value = P.Zero; Live--; } }
        }
        internal static P Class(string name)
        {
            if (!names.Contains(name)) names.Add(name);
            return (P)(100 + names.IndexOf(name));
        }
        internal static string Text(P value) { return names[(int)value - 100]; }
        internal static P ExactMethod(P type, string name, bool isStatic, string result, params string[] args)
        {
            string owner = Text(type);
            if (owner == List || owner == Array)
            {
                if (name == "get_Item")
                {
                    if (result != (owner == List ? B : H)) throw new Exception("bad closed item type");
                    result = "#T";
                }
                owner = owner.Split('<')[0];
            }
            declarations.Add(owner + "\t" + (isStatic ? "static method" : "method") + "\t" + name + "\t" +
                args.Length + "\t" + result + "\t" + String.Join(", ",args));
            if (Fault == "no-setter" && name == "set_Enabled") throw new InvalidOperationException();
            return Class(owner + ":" + name);
        }
        internal static string FieldShape(string type, string field)
        {
            string kind=type==Wrapper?(field=="_ptr"?"System.Void*":"System.Type"):"System.Boolean";
            declarations.Add(type + "\tfield\t" + field + "\t\t"+kind+"\t");
            return kind;
        }
        internal static void Members(string path)
        {
            var missing = new HashSet<string>(declarations);
            foreach (var line in File.ReadLines(path))
            {
                var p = line.Split('\t');
                if (p.Length != 7) continue;
                if (p[3] == "get_Item" && p[5].StartsWith("#")) p[5] = "#T";
                var args = p[6].Split(new[] { ", " },StringSplitOptions.RemoveEmptyEntries);
                missing.Remove(String.Join("\t",p.Skip(1).Take(5)) + "\t" +
                    String.Join(", ",args.Select(a => a.Split(' ')[0])));
            }
            if (missing.Count > 0) throw new Exception("Missing static ABI: " + String.Join("\n",missing));
            Console.WriteLine("PASS offline metadata " + declarations.Count + " declarations");
        }
        internal static P ReturnClass(P method) { return Class(Text(method) == W + ":get_Systems" ? List : Array); }
        internal static P ParameterClass(P method, uint i) { return Class(A); }
        internal static void ValueClass(P type) { }
        internal static P ExactObject(P obj, P type)
        {
            int n = (int)obj;
            string expected = n == 2 ? U : n == 3 ? List : n == 4 ? A : n == 5 ? "Unity.Entities.EntityManager" :
                n == 7 || n == 8 ? Array : n >= 21 && n <= 24 ? H : n==50 ? Wrapper :
                n==8101 || n==8100?"System.Boolean":null;
            if (Text(type) != expected) throw new InvalidOperationException("wrong boxed type");
            return obj;
        }
        internal static P Unbox(P value) { return value; }
        internal static bool Alive(P value) { return value == (P)6; }
        internal static int Int(P value) { return (int)value; }
        internal static ulong ReadUInt64(P value) { return (ulong)(long)value; }
        internal static bool Bool(P value) { return value != P.Zero && value!=(P)8100; }
        internal static P TypeOf(string name){return Class(name);}
        static P StatePointer(P box)
        {
            if(box!=(P)50)throw new Exception("untyped pointer");
            if(Fault=="state-empty")return P.Zero;
            return (P)(Fault=="state-replaced" && Resolves>1?801:800);
        }
        static P Flag(bool ok) { return ok ? (P)1 : P.Zero; }
        internal static P Static(string type, string name)
        {
            if (name == "get_DefaultGameObjectInjectionWorld") return (P)(Fault == "world" ? 9 : 1);
            if (name == "CurrentThreadIsMainThread") return Flag(Fault != "thread");
            if (name == "get_Instance") return Fault=="no-menu"?P.Zero:(P)6;
            throw new Exception(name);
        }
        internal static P StaticField(string type, string name)
        {
            if (name != "Temp") throw new Exception(name);
            return (P)4;
        }
        internal static P Field(P obj, string name)
        {
            if(obj==(P)50 && name=="_ptrType")return Fault=="state-no-type"?P.Zero:(P)51;
            if (obj != (P)6 || (name != "inGame" && name != "inMapEditor")) throw new Exception(name);
            return Flag(name == "inGame" ? Game : Editor);
        }
        internal static P Call(P obj, string name, params P[] args)
        {
            int i = (int)obj;
            switch (name)
            {
                case "Update":
                    if(i<11 || i>13 || InputUpdate==null)throw new Exception("unexpected managed dispatch");
                    InputUpdate(i);
                    return P.Zero;
                case "get_IsPointer":return Flag(i==51 && Fault!="state-value");
                case "GetElementType":return Class(Fault=="state-other"?"System.Byte":S);
                case "get_IsCreated": return Flag(Fault != "disposed");
                case "get_SequenceNumber": return Flag(Fault == "sequence");
                case "get_Version": return (P)Version;
                case "get_Unmanaged": return (P)2;
                case "get_Systems": return (P)3;
                case "get_EntityManager": return (P)5;
                case "get_World": return (P)(Fault == "owner" ? 9 : 1);
                case "get_SystemHandle": return (P)(Fault == "handle" && i == 12 ? 23 : i + 10);
                case "GetType": return (P)(Fault == "type" && i == 12 ? 33 : i + 20);
                case "get_Assembly": return (P)(Matrix && i==34?42:41);
                case "get_FullName":
                    if (i == 42) return Class("Unity.Transforms, Version=1");
                    if (i == 34 && Matrix) return Class("Unity.Transforms.LocalToWorldSystem");
                    if (i == 41) return Class(Fault == "assembly" ? "Other" : "DNO.Main, Version=1");
                    return Class(Fault == "name" ? "Unknown" : Types[i-30]);
            }
            throw new Exception("unexpected method " + name);
        }
        internal static P ValueCall(P obj, string name, params P[] args)
        {
            int n = (int)obj;
            switch (name)
            {
                case "get_World": return (P)(Fault == "manager" ? 9 : 1);
                case "CompleteAllTrackedJobs":
                    if (n != 5) throw new Exception("wrong manager");
                    Jobs++;
                    if (Fault == "jobs-world") Fault = "world";
                    if (Fault == "jobs-manager") Fault = "manager";
                    if (Fault == "jobs-version") Version++;
                    return P.Zero;
                case "get_IsCreated": return Flag(Fault != "uw-disposed");
                case "get_SequenceNumber": return Flag(Fault == "uw-sequence");
                case "get_Version": return (P)(Fault == "uw-version" ? Version+1 : Version);
                case "get_Count": return (P)(Fault == "count" ? 2 : 3);
                case "get_Item":
                    int i = *(int*)args[0];
                    if (n == 3) return (P)(Fault=="swapped-list" && i==1 ? 13 : i+11);
                    if (n == 7) return (P)24;
                    return (P)(new[] { 22,21,24,Fault == "alias" ? 22 : 23 })[i];
                case "IsSystemValid": return Flag(Fault != "invalid");
                case "ToUlong": return (P)((long)(Fault == "truncated" ? 0UL : High) + n);
                case "GetTypeOfSystem": return (P)((int)args[0]+10);
                case "Update":
                    if(n!=24 || args.Length!=1 || args[0]!=(P)2 || !Matrix || !Enabled[4])
                        throw new Exception("foreign transform update");
                    MatrixUpdate();
                    return P.Zero;
                case "GetAllUnmanagedSystems": return (P)7;
                case "GetAllSystems": return (P)8;
                case "get_Length": return (P)(n == 7 ? 1 : Fault == "missing" ? 3 : 4);
                case "Dispose": Released++; return P.Zero;
            }
            throw new Exception(name);
        }
        static P ObjectClass(P obj) { return Class(Fault == "bad-base" ? "Other" : B); }
        static byte il2cpp_class_is_assignable_from(P wanted, P actual) { return (byte)(wanted == actual ? 1 : 0); }
        static P il2cpp_runtime_invoke(P method, P obj, P* args, out P error)
        {
            error = P.Zero;
            int i = (int)obj - 10;
            switch (Text(method))
            {
                case U + ":ResolveSystemStateChecked":
                    if(obj!=(P)2 || args[0]!=(P)24)throw new Exception("wrong resolver");
                    ++Resolves;
                    if(Fault=="state-error")error=(P)1;
                    if(Fault=="state-epoch")Version++;
                    if(Fault=="state-null")return P.Zero;
                    if(Fault=="state-untyped")return (P)24;
                    return (P)50;
                case S + ":get_World":return (P)(Fault=="state-world"?9:1);
                case S + ":get_ManagedSystem":return Fault=="state-managed"?(P)12:P.Zero;
                case S + ":get_SystemHandle":return (P)(Fault=="state-foreign"?22:24);
                case S + ":get_Enabled":
                    if(obj!=(P)800)throw new Exception("foreign state");
                    if(Fault=="late-read" && Writes>0){Fault="";error=(P)1;}
                    if(Fault=="state-after-read")Fault="state-foreign";
                    return Enabled[4]?(P)8101:(P)8100;
                case S + ":set_Enabled":
                    if(obj!=(P)800 || *(byte*)args[0]>1)throw new Exception("wrong system write");
                    ++NativeWrites;
                    if(Fault!="state-ignored")Enabled[4]=*(byte*)args[0]==1;
                    if(Fault=="native-setter"){Fault="";error=(P)1;}
                    if(Fault=="state-after-write")Fault="state-world";
                    return P.Zero;
                case B + ":get_World": return Call(obj,"get_World");
                case B + ":get_SystemHandle": return Call(obj,"get_SystemHandle");
                case B + ":get_Enabled":
                    Reads++;
                    if (Fault == "read-world") Fault = "world";
                    if (Fault == "read-handle") Fault = "handle";
                    return Flag(Enabled[i]);
                case B + ":set_Enabled":
                    byte value = *(byte*)args[0];
                    if (value > 1) throw new Exception("non-Boolean flag");
                    Writes++;
                    if (Fault != "ignored") Enabled[i] = value == 1;
                    if (Fault == "setter") { Fault = ""; error = (P)1; }
                    if (Fault == "write-world") Fault = "world";
                    return P.Zero;
            }
            throw new Exception(Text(method));
        }
    }

    internal sealed class Fixture : IReplicaAccessFence, IUnmanagedReplicaAccess, IDisposable
    {
        public NativeWorldBinding Binding { get; set; }
        public bool IsReplica { get; set; }
        public bool InputFiltered { get; set; }
        public bool ManagedHookReady { get; set; }
        public bool HookReady { get; set; }
        public ulong BoundaryId { get; set; }
        internal ulong Confirmed,Mapped;
        public bool OwnsMappedGame(ulong generation){return Mapped==generation;}
        internal int Resolutions;
        internal int NativeWrites {get{return N.NativeWrites;}}
        internal IReplicaWorld Access;
        internal ReplicaGuard Guard;
        public bool Unloaded(ulong generation) { return Confirmed == generation; }
        internal Fixture()
        {
            N.Reset();
            Binding = new NativeWorldBinding();
            IsReplica = InputFiltered = ManagedHookReady = HookReady = true;
            BoundaryId = 1;
            Access = new NativeReplicaAccess(Binding,this,this);
            Guard = new ReplicaGuard(Access);
        }
        void Match(ReplicaSystem system, int version, ulong boundary)
        {
            if (system.Managed || system.World != Binding.Generation || system.Handle != N.High + 24 ||
                version != N.Version || boundary != BoundaryId || !HookReady) throw new InvalidOperationException("unmanaged identity");
        }
        public N.Ref Resolve(ReplicaSystem system, int version, ulong boundary)
        {
            Match(system,version,boundary);
            if (N.Fault == "bad-resolve") return new N.Ref((P)21);
            ++Resolutions;
            return ((NativeReplicaAccess)Access).ResolveHandle(system,version,boundary);
        }
        public void VerifyBoundary(ReplicaSystem system,int version,ulong boundary)
        {
            Match(system,version,boundary);
        }
        public void Dispose()
        {
            Binding.Dispose();
            if (N.Live != 0) throw new Exception("Leaked handles");
        }
    }

    internal static class TestNativeReplicaAccess
    {
        static int checks;
        static void Check(bool ok, string message)
        {
            if (!ok) throw new Exception(message);
            checks++;
        }
        static void Reject(Action operation, string message)
        {
            try { operation(); }
            catch (InvalidOperationException) { Check(N.Live == 1,"leak after " + message); return; }
            throw new Exception("Accepted " + message);
        }
        static void Timeline()
        {
            using (var f = new Fixture())
            {
                var w = f.Access;
                Check(f.Binding.RawSequence == 0 && w.SequenceNumber > 0,"zero Unity sequence");
                Reject(() => w.Snapshot(),"inventory before job barrier");
                f.Guard.Arm();
                var rows = w.Snapshot();
                Check(w.ManagedCount == 3 && w.UnmanagedCount == 1 && rows.Length == 4 &&
                    rows[0].Handle == N.High + 22 && !rows[2].Managed,"mixed complete inventory");
                Check(f.Guard.Armed && f.Guard.DisabledCount == 3 && N.Enabled[1] && !N.Enabled[2] &&
                    !N.Enabled[3] && !N.Enabled[4] && N.Writes == 1 && f.NativeWrites == 1,"selective suppression");
                Check(f.Guard.AllowUpdate(rows[1]) && !f.Guard.AllowUpdate(rows[0]) &&
                    !f.Guard.AllowUpdate(rows[2]),"dispatch requires allowlist");
                Reject(() => w.WriteEnabled(rows[0],true),"undo a successful suppression in the same pass");
                rows[1] = rows[0];
                Check(w.Snapshot()[1].Handle == N.High + 21,"snapshot copy");
                f.BoundaryId++;
                Reject(() => w.ReadEnabled(rows[0]),"stale boundary");
                N.Enabled[2] = N.Enabled[3] = true;
                f.Guard.Enforce();
                Check(!N.Enabled[2] && !N.Enabled[3] && N.Writes == 3,"native reactivation blocked");
                f.BoundaryId++;
                N.Version++;
                Check(!f.Guard.AllowUpdate(Wanted(f,21)),"version drift denies dispatch");
                f.Guard.Enforce();
                Reject(() => w.WriteEnabled(rows[0],true),"unsolicited enable");
                N.Game = false;
                f.BoundaryId++;
                f.Confirmed = w.SequenceNumber + 1;
                Reject(w.CompleteAllTrackedJobs,"foreign unload confirmation");
                f.Confirmed = w.SequenceNumber;
                f.Guard.Restore();
                Check(!f.Guard.Armed && N.Enabled[1] && N.Enabled[2] && !N.Enabled[3] && N.Enabled[4],
                    "restore only original enabled states after confirmed unload");
                Check(N.Jobs == 4 && f.Resolutions > 0 && N.Released == 8 + 2 * f.Resolutions && N.Live == 1,"complete barriers and release native arrays");
                Reject(() => w.WriteEnabled(rows[3],true),"enable originally disabled system");
                Reject(() => w.WriteEnabled(rows[0],false),"new menu mutation");
            }
        }
        static ReplicaSystem Wanted(Fixture f, int id)
        {
            return new ReplicaSystem(f.Binding.Generation,N.High+(ulong)id,id != 24,"DNO.Main",N.Types[id-20]);
        }
        static void Isolation()
        {
            using (var f = new Fixture())
            {
                var w = f.Access;
                Reject(() => new NativeReplicaAccess(f.Binding,f,null),"no unmanaged interceptor");
                N.Fault = "no-setter";
                Reject(() => new NativeReplicaAccess(f.Binding,f,f),"missing managed setter");
                N.Fault = "";
                f.IsReplica = false; Reject(w.CompleteAllTrackedJobs,"host"); f.IsReplica = true;
                f.HookReady = false; Reject(w.CompleteAllTrackedJobs,"missing unmanaged hook"); f.HookReady = true;
                f.ManagedHookReady = false; Reject(w.CompleteAllTrackedJobs,"missing managed hook"); f.ManagedHookReady = true;
                f.InputFiltered = false; Reject(w.CompleteAllTrackedJobs,"input unfiltered"); f.InputFiltered = true;
                f.BoundaryId = 0; Reject(w.CompleteAllTrackedJobs,"no boundary"); f.BoundaryId = 7;
                f.Mapped=w.SequenceNumber;
                N.Game = false; Reject(w.CompleteAllTrackedJobs,"menu despite mapped game");
                f.Confirmed = w.SequenceNumber; Reject(w.CompleteAllTrackedJobs,"unload before isolation");
                f.Confirmed = 0; N.Game = true;
                N.Editor = true; Reject(w.CompleteAllTrackedJobs,"editor despite mapped game"); N.Editor = false;
                N.Fault="no-menu";
                f.Mapped=w.SequenceNumber+1;
                Reject(w.CompleteAllTrackedJobs,"missing menu with another map");
                f.Mapped=w.SequenceNumber;
                bool blocked = false;
                var thread = new Thread(() => {
                    try { w.CompleteAllTrackedJobs(); }
                    catch (InvalidOperationException) { blocked = true; }
                });
                thread.Start(); thread.Join();
                Check(blocked && N.Jobs == 0 && N.Writes == 0,"no jobs outside approved boundary");
                w.CompleteAllTrackedJobs();
                var s = Wanted(f,22);
                f.Mapped=0;
                Reject(()=>w.ReadEnabled(s),"lost mapping after menu destruction");
                N.Fault="";
                Reject(() => w.WriteEnabled(new ReplicaSystem(s.World+1,s.Handle,true,s.Assembly,s.FullName),false),"foreign generation");
                Reject(() => w.WriteEnabled(new ReplicaSystem(s.World,s.Handle,false,s.Assembly,s.FullName),false),"wrong system kind");
                Reject(() => w.ReadEnabled(new ReplicaSystem(s.World,s.Handle,true,"Other",s.FullName)),"foreign assembly");
                Reject(() => w.ReadEnabled(new ReplicaSystem(s.World,s.Handle,true,s.Assembly,"Other")),"foreign class");
                Reject(() => w.ReadEnabled(new ReplicaSystem(s.World,22,true,s.Assembly,s.FullName)),"truncated handle");
                Reject(() => w.WriteEnabled(Wanted(f,21),false),"allowlisted system");
                Reject(() => w.WriteEnabled(Wanted(f,23),true),"enable disabled system");
                f.InputFiltered = false;
                Reject(() => w.WriteEnabled(s,false),"lost input filtering");
                f.InputFiltered = true;
                N.Game = false;
                Reject(() => w.WriteEnabled(s,false),"back in menu");
                N.Game = true;
                f.BoundaryId--;
                Reject(w.CompleteAllTrackedJobs,"replayed boundary");
                Check(N.Writes == 0 && f.NativeWrites == 0,"no unexpected writes");
            }
        }
        static void DispatchIdentity()
        {
            using(var f=new Fixture())
            {
                var access=(NativeReplicaAccess)f.Access;
                Action update=()=>access.IdentifyUpdate((P)1,(P)12,true);
                Reject(update,"dispatch without inventory");
                f.Guard.Arm();
                Reject(update,"dispatch in a mutation boundary");
                f.BoundaryId=0;
                int writes=N.Writes+N.NativeWrites,jobs=N.Jobs,resolves=N.Resolves;
                var camera=access.IdentifyUpdate((P)1,(P)11,true);
                Check(camera.Same(Wanted(f,21)) && f.Guard.AllowUpdate(camera),"real managed camera is eligible");
                N.Enabled[2]=N.Enabled[4]=true;
                var dead=access.IdentifyUpdate((P)1,(P)12,true);
                var enemy=access.IdentifyUpdate((P)1,(P)24,false);
                Check(dead.Same(Wanted(f,22)) && enemy.Same(Wanted(f,24)) &&
                    !f.Guard.AllowUpdate(dead) && !f.Guard.AllowUpdate(enemy),"same-frame reactivation cannot bypass filtering");
                Reject(()=>access.IdentifyUpdate((P)9,(P)11,true),"foreign dispatch world");
                Reject(()=>access.IdentifyUpdate((P)1,P.Zero,true),"missing instance");
                Reject(()=>access.IdentifyUpdate((P)1,(P)21,false),"managed handle via unmanaged hook");
                Reject(()=>access.IdentifyUpdate((P)1,(P)14,true),"unmanaged handle via managed hook");
                foreach(string fault in new[]{"world","sequence","thread","disposed","uw-disposed","uw-version",
                    "uw-sequence","owner","handle","type","name","assembly","count","invalid","truncated",
                    "swapped-list","bad-base"})
                {
                    N.Fault=fault;
                    Reject(update,"display "+fault);
                }
                N.Fault="";
                bool blocked=false;
                var worker=new Thread(()=>{try{update();}catch(InvalidOperationException){blocked=true;}});
                worker.Start(); worker.Join();
                Check(blocked,"worker cannot dispatch");
                N.Fault="no-menu";
                Reject(update,"no menu or mapped world");
                f.Mapped=f.Binding.Generation;
                update();
                N.Fault="";
                N.Editor=true; Reject(update,"editor"); N.Editor=false;
                N.Game=false; Reject(update,"menu"); N.Game=true;
                f.InputFiltered=false; Reject(update,"input filter lost"); f.InputFiltered=true;
                f.HookReady=false; Reject(update,"unmanaged interceptor lost"); f.HookReady=true;
                f.ManagedHookReady=false; Reject(update,"managed interceptor lost"); f.ManagedHookReady=true;
                f.Confirmed=f.Binding.Generation; Reject(update,"confirmed unload"); f.Confirmed=0;
                Check(N.Writes+N.NativeWrites==writes && N.Jobs==jobs && N.Resolves==resolves &&
                    N.Enabled[2] && N.Enabled[4] && N.Live==1,"no state write, job drain or state pointer during presentation");
                f.BoundaryId=2;
                f.Guard.Enforce();
                Check(!N.Enabled[2] && !N.Enabled[4],"only the next boundary can repair enable bits");
                f.BoundaryId=0;
                N.Version++;
                Reject(update,"revision changed before callback");
            }
        }
        static void LocalHud()
        {
            string previous=N.Types[1];
            try
            {
                N.Types[1]="Systems.GameStateSystems.UIUpdateHandler";
                foreach(string fault in new[]{"ok","disabled","missing","foreign","nested","drift"})
                using(var f=new Fixture())
                {
                    N.Enabled[1]=fault!="disabled";
                    f.Guard.Arm();
                    var access=(NativeReplicaAccess)f.Access;
                    var row=Array.Find(access.Snapshot(),s=>s.FullName==N.Types[1]);
                    int calls=0;
                    N.InputUpdate=i=>{
                        if(++calls!=1 || i!=11 || access.InsideInput)throw new Exception("bad HUD window");
                        if(fault=="missing")return;
                        if(access.AdmitInput((P)(fault=="foreign"?2:1),(P)i)!=(fault!="foreign") ||
                            access.InsideInput || access.OwnsConfirmation((P)i))
                            throw new Exception("HUD accepted command");
                        if(fault=="nested" && access.AdmitInput((P)1,(P)i))throw new Exception("nested HUD");
                        if(fault=="drift")++N.Version;
                    };
                    Reject(()=>access.UpdateInput(row),"HUD is not an input producer");
                    if(fault=="ok" || fault=="disabled")
                    {
                        Check(access.RefreshUi(row)==(fault=="ok") && calls==(fault=="ok"?1:0),
                            "refresh only enabled HUD "+fault);
                        Reject(()=>access.RefreshUi(row),"no repeated HUD refresh");
                    }
                    else Reject(()=>access.RefreshUi(row),"reject invalid original HUD "+fault);
                    Check(!access.InsideInput && !access.AdmitInput((P)1,(P)11) && N.Live==1,
                        "HUD releases callback and handles "+fault);
                }
            }
            finally {N.Types[1]=previous;}
        }

        static void LocalInput()
        {
            var saved=(string[])N.Types.Clone();
            try
            {
                N.Types[1]="Systems.InputSystems.PlayerInputSystem";
                N.Types[2]="Systems.GameStateSystems.UIInputHandler";
                N.Types[3]="Systems.ObjectSelectionSystem";
                foreach(string fault in new[]{"ok","disabled","foreign","nested","swap","missing","drift","lost"})
                using(var f=new Fixture())
                {
                    N.Enabled[3]=fault!="disabled";
                    f.Guard.Arm();
                    var access=(NativeReplicaAccess)f.Access;
                    int calls=0;
                    N.InputUpdate=i=>{
                        ++calls;
                        if(access.InsideInput || i!=10+calls)throw new Exception("early or unordered guest input");
                        if(fault=="missing")return;
                        bool granted=access.AdmitInput((P)(fault=="foreign"?9:1),(P)(fault=="swap"?12:i));
                        if(granted!=access.InsideInput || granted!=(fault!="foreign" && fault!="swap"))
                            throw new Exception("bad player input dispatch");
                        if(access.OwnsConfirmation((P)i)!=(granted && i==12) ||
                            access.OwnsConfirmation((P)(i+1)) || access.OwnsConfirmation(P.Zero))
                            throw new Exception("only the active UI producer can confirm");
                        if(fault=="nested" && access.AdmitInput((P)1,(P)i))throw new Exception("nested input");
                        if(fault=="drift")++N.Version;
                        if(fault=="lost")N.Fault="owner";
                    };
                    var raw=RowForInput(access,0);
                    var ui=RowForInput(access,1);
                    var select=RowForInput(access,2);
                    Check(!access.AdmitInput((P)1,(P)11),"no early input "+fault);
                    Reject(()=>access.UpdateInput(ui),"no conversion before local input");
                    if(fault=="ok" || fault=="disabled")
                    {
                        Check(access.UpdateInput(raw) && access.UpdateInput(ui) &&
                            access.UpdateInput(select)==(fault=="ok") && calls==(fault=="ok"?3:2),
                            "guest local input respects enabled state "+fault);
                        Reject(()=>access.UpdateInput(raw),"no duplicate input");
                        calls=0;
                        ++f.BoundaryId;
                        f.Guard.Enforce();
                        Check(access.UpdateInput(raw) && calls==1,"new input boundary");
                    }
                    else Reject(()=>access.UpdateInput(raw),"reject invalid input dispatch "+fault);
                    Check(!access.InsideInput && !access.OwnsConfirmation((P)12) &&
                        !access.AdmitInput((P)1,(P)11) && N.Live==1,
                        "guest input scope closed "+fault);
                }
            }
            finally {Array.Copy(saved,N.Types,saved.Length);}
        }

        static ReplicaSystem RowForInput(NativeReplicaAccess access,int stage)
        {
            return Array.Find(access.Snapshot(),s=>ReplicaGuard.InputStage(s)==stage);
        }

        static void TransformBatches()
        {
            foreach(string fault in new[]{"ok","origin","swapped","nested","missing","drift","disabled","damage"})
            using(var f=new Fixture())
            {
                N.Matrix=fault!="damage";
                N.Enabled[4]=fault!="disabled";
                f.Guard.Arm();
                var access=(NativeReplicaAccess)f.Access;
                var matrix=Array.Find(access.Snapshot(),s=>!s.Managed);
                Check(matrix.Handle==N.High+24 && f.Guard.AllowUpdate(matrix)==N.Matrix,
                    "native display identity "+fault);
                int calls=0;
                N.MatrixUpdate=()=>{
                    ++calls;
                    if(fault=="missing")return;
                    bool allow=access.AdmitTransform((P)(fault=="origin"?9:1),(P)(fault=="swapped"?21:24));
                    if(allow!=(fault!="origin" && fault!="swapped"))throw new Exception("wrong transform identity");
                    if(fault=="nested" && access.AdmitTransform((P)1,(P)24))throw new Exception("double grant");
                    if(fault=="drift")++N.Version;
                };
                Check(!access.AdmitTransform((P)1,(P)24),"no early transform "+fault);
                if(fault=="ok")
                {
                    access.RefreshTransforms(matrix);
                    Reject(()=>access.RefreshTransforms(matrix),"same boundary twice");
                    ++f.BoundaryId;
                    f.Guard.Enforce();
                    access.RefreshTransforms(matrix);
                    Check(calls==2 && N.NativeWrites==0 && N.Live==1,"one enabled transform refresh per boundary");
                }
                else
                {
                    Reject(()=>access.RefreshTransforms(matrix),"invalid transform refresh "+fault);
                    Check(calls==(fault=="disabled" || fault=="damage"?0:1),"only original transform system "+fault);
                }
                Check(!access.AdmitTransform((P)1,(P)24),"closed update "+fault);
            }
        }

        static void Failures()
        {
            foreach (var fault in new[] { "jobs-world", "jobs-manager", "jobs-version", "manager", "missing", "alias" })
            using (var f = new Fixture())
            {
                N.Fault = fault;
                Reject(f.Guard.Arm,fault);
                Check(!f.Guard.Armed && f.Guard.Faulted && N.Writes == 0 && f.NativeWrites == 0,fault);
            }
            foreach (var fault in new[] { "world", "sequence", "thread", "disposed", "owner", "handle", "type",
                "assembly", "name", "uw-disposed", "uw-sequence", "uw-version", "count", "invalid", "truncated",
                "bad-base", "read-world", "read-handle", "bad-resolve" })
            using (var f = new Fixture())
            {
                f.Access.CompleteAllTrackedJobs();
                N.Fault = fault;
                Reject(() => f.Access.WriteEnabled(Wanted(f,fault == "bad-resolve" ? 24 : 22),false),fault);
                Check(N.Writes == 0 && f.NativeWrites == 0,"mutation after " + fault);
            }
            foreach(var fault in new[]{"state-null","state-empty","state-untyped","state-no-type","state-value",
                "state-other","state-world","state-foreign","state-managed","state-replaced","state-error",
                "state-after-read","state-epoch"})
            using(var f=new Fixture())
            {
                f.Access.CompleteAllTrackedJobs();
                N.Fault=fault;
                Reject(()=>f.Access.WriteEnabled(Wanted(f,24),false),fault);
                Check(N.NativeWrites==0 && N.Enabled[4],"unverified state changed "+fault);
            }
            using(var f=new Fixture())
            {
                f.Access.CompleteAllTrackedJobs();
                N.Fault="state-after-write";
                Reject(()=>f.Access.WriteEnabled(Wanted(f,24),false),"changed state after write");
                Check(N.NativeWrites==1 && !N.Enabled[4],"no second write into replaced state");
            }
            foreach (var fault in new[] { "ignored", "setter", "native-setter", "late-read", "state-ignored" })
            using (var f = new Fixture())
            {
                N.Fault = fault;
                Reject(f.Guard.Arm,fault);
                Check(f.Guard.Faulted && !f.Guard.Armed && N.Enabled[2] && !N.Enabled[3] && N.Enabled[4],
                    "guard rollback after " + fault);
            }
            using (var f = new Fixture())
            {
                f.Guard.Arm();
                N.Game = false;
                f.Confirmed = f.Binding.Generation;
                f.BoundaryId++;
                N.Fault = "native-setter";
                Reject(f.Guard.Restore,"interrupted restoration");
                Check(!N.Enabled[2] && !N.Enabled[4] && !f.Guard.Armed,"restore failure returns to isolated state");
                f.BoundaryId++;
                f.Guard.Restore();
                Check(N.Enabled[2] && !N.Enabled[3] && N.Enabled[4],"confirmed restore retry");
            }
            using (var f = new Fixture())
            {
                N.Fault = "write-world";
                bool failed = false;
                try { f.Guard.Arm(); }
                catch (AggregateException) { failed = true; }
                Check(failed && f.Guard.Faulted && !f.Guard.Armed && N.Writes == 1 && !N.Enabled[2],
                    "no rollback into replacement world");
            }
        }
        static int Main(string[] args)
        {
            Console.WriteLine("Runtime " + Environment.Version);
            try
            {
                Timeline();
                DispatchIdentity();
                LocalInput();
                LocalHud();
                TransformBatches();
                Isolation();
                Failures();
                if (args.Length != 0) N.Members(args[0]);
                Console.WriteLine("Checks passed " + checks);
                return 0;
            }
            catch (Exception ex) { Console.WriteLine(ex); return 1; }
        }
    }
}
