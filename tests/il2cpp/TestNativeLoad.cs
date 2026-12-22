using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using DnoCoop.Core;
using P = System.IntPtr;

namespace DnoCoop.Il2Cpp
{
    internal static class NativeStart
    {
        internal static bool PendingStart;
        internal static void Preflight(P menu, LobbySelection selection)
        {
            if (Native.Fault == "catalog" || menu != Native.Menu || selection.Map != -59)
                throw new InvalidDataException("catalog");
        }
    }

    // The actual CLR closes and invokes these overloads. This verifies
    // overload selection, boxing and the transaction, not IL2CPP AOT code.
    struct Entity { internal Type Type; }
    struct Clock { internal byte Speed,Last;internal float Seconds; }
    struct DisplayHealth { internal float Hp,Timer; }
    struct DisplayBar { internal float Value; }
    struct UnitVisibility { internal float Value; }
    struct DisplayTransform { internal float X,Scale; }
    struct LoadData { internal Wrapper Value; }
    struct LoadSceneData { internal int Index, Mode; }
    sealed class Wrapper { internal P Save; }
    struct ObjectRef { internal Wrapper Value; }
    sealed class FakeManager
    {
        public void SetComponentData<T>(int system, T data) { throw new Exception("SystemHandle overload"); }
        public void SetComponentData<T>(Entity entity, T data)
        {
            if(typeof(T)==typeof(Clock))
            {
                var clock=(Clock)(object)data;
                if(entity.Type!=typeof(T) || clock.Speed!=0 || clock.Last!=4 || clock.Seconds!=5.75f ||
                    Native.State!=8 || Native.Loading || !Native.Fenced)throw new Exception("unsafe clock write");
                Native.Events+="c";
                return;
            }
            if(typeof(T)==typeof(UnitVisibility))
            {
                if(entity.Type!=typeof(T) || ((UnitVisibility)(object)data).Value!=.75f ||
                    Native.State!=8 || Native.Loading || !Native.Fenced)throw new Exception("unsafe unit fog write");
                Native.Events+="v";
                return;
            }
            if(typeof(T)==typeof(DisplayHealth))
            {
                var copy=(DisplayHealth)(object)data;
                if(entity.Type!=typeof(T) || copy.Hp!=100 || copy.Timer!=7.25f ||
                    Native.State!=8 || Native.Loading || !Native.Fenced)throw new Exception("unsafe health write");
                Native.Events+="h";
                return;
            }
            if(typeof(T)==typeof(DisplayBar))
            {
                if(entity.Type!=typeof(T) || ((DisplayBar)(object)data).Value!=.625f ||
                    Native.State!=8 || Native.Loading || !Native.Fenced)throw new Exception("unsafe bar write");
                Native.Events+="b";
                return;
            }
            if(typeof(T)==typeof(DisplayTransform))
            {
                var copy=(DisplayTransform)(object)data;
                if(entity.Type!=typeof(T) || copy.X!=14.5f || copy.Scale!=.25f ||
                    Native.State!=8 || Native.Loading || !Native.Fenced)throw new Exception("unsafe transform write");
                Native.Events+="t";
                if(Native.Fault=="transform invoke")throw new InvalidDataException("setter failure");
                return;
            }
            if (entity.Type != typeof(T) || Native.State != 4 || !Native.Fenced)
                throw new Exception("Unexpected ECS target or time");
            if (typeof(T) == typeof(LoadData))
            {
                if (((LoadData)(object)data).Value.Save != Native.Save) throw new Exception("Wrong payload");
                Native.Payload=(LoadData)(object)data;
                Native.Events += "d";
                Native.Boundary("payload");
                if (Native.Fault == "first setter") throw new InvalidDataException("missing AOT");
            }
            else
            {
                var scene = (LoadSceneData)(object)data;
                if (scene.Index != 17 || scene.Mode != 6 || Native.Events != "d")
                    throw new Exception("Scene published before payload or with a hardcoded index");
                Native.Scene=scene;
                Native.Events += "s";
                if(Native.Fault=="payload replaced on scene")
                    Native.Payload=new LoadData{Value=new Wrapper{Save=Native.Save}};
                Native.Boundary("scene");
                if (Native.Fault == "scene setter") throw new InvalidDataException("missing AOT");
            }
        }
    }

    internal static unsafe partial class Native
    {
        const string Raw = "Components.RawComponents.";
        const string WrapperName = Raw + "LoadDataManagedWrapper";
        const string Growth = "ScriptableObjectDefinitions.ConfigOverrides.EndlessOverrideSaveData";
        static readonly Dictionary<string, string> fields = new Dictionary<string, string>();
        static readonly HashSet<string> methods = new HashSet<string>();
        static readonly List<object> objects = new List<object> { null };
        internal static readonly P Menu = Box("menu"), Save = Box("save"), World = Box("world"),
            Options = Box("options"), Manager = Box(new FakeManager()), Loader = Box("loader"),
            Replacement = Box("replacement"), OtherManager = Box(new FakeManager());
        internal static P DefaultWorld, ManagerWorld, MenuManager;
        internal static ulong Sequence;
        internal static bool Retired;
        internal static Action<string> Boundary;
        internal static int Pins, State, Destroyed, Mutations;
        internal static bool Fenced, Loading;
        internal static string Fault, Events;
        internal static Wrapper Wrapper;
        internal static LoadData Payload;
        internal static LoadSceneData Scene;
        static int readVersion;
        internal static P ReadOnlyComponent(string type){return TypeOf(type);}
        internal static P ComponentCall(P method,P receiver,P entity,P component)
        {
            Type type=((Entity)Get(entity)).Type;
            if(!Fenced || !Entities.Contains(type) || type!=(Type)Get(component) || ManagerWorld!=World)
                throw new Exception("foreign request readback");
            if(Text(method)=="HasComponent" && receiver==Manager)
                return Box(Fault!="detached request");
            if(Text(method)!="GetComponentBoxed" || Text(receiver)!="debug")throw new Exception("wrong reader");
            if(Fault=="request revision")++readVersion;
            if(type==typeof(LoadData))
                return Box(Fault=="different wrapper"?new LoadData{Value=new Wrapper{Save=Save}}:Payload);
            var value=Scene;
            if(Fault=="different index")++value.Index;
            if(Fault=="different mode")++value.Mode;
            return Box(value);
        }
        internal static readonly HashSet<Type> Entities = new HashSet<Type>();
        static P Box(object value)
        {
            if (value == null) return P.Zero;
            if (value is Type || value is Wrapper)
            {
                int index = objects.IndexOf(value);
                if (index >= 0) return (P)index;
            }
            objects.Add(value);
            return (P)(objects.Count - 1);
        }
        static object Get(P value) { return objects[(int)value]; }
        internal static void VerifyClock(Action guard)
        {
            using(var setter=NativeLoad.TimeSetter())
                NativeLoad.WriteTime(setter,Manager,Box(new Entity{Type=typeof(Clock)}),
                    Box(new Clock{Speed=0,Last=4,Seconds=5.75f}),guard);
        }
        internal static void VerifyVisibility(Action guard)
        {
            using(var setter=NativeLoad.UnitFogSetter())
                NativeLoad.WriteUnitFog(setter,Manager,Box(new Entity{Type=typeof(UnitVisibility)}),
                    Box(new UnitVisibility{Value=.75f}),guard);
        }
        internal static void VerifyHealth(Action guard)
        {
            using(var setter=NativeLoad.HealthSetter())
                NativeLoad.WriteHealth(setter,Manager,Box(new Entity{Type=typeof(DisplayHealth)}),
                    Box(new DisplayHealth{Hp=100,Timer=7.25f}),guard);
        }
        internal static void VerifyBar(Action guard)
        {
            using(var setter=NativeLoad.BarSetter())
            {
                P entity=Box(new Entity{Type=typeof(DisplayBar)});
                P fill=Box(new DisplayBar{Value=.625f});
                NativeLoad.WriteBar(setter,Manager,entity,fill,guard);
            }
        }
        internal static void VerifyTransform(Action guard)
        {
            using(var setter=NativeLoad.TransformSetter())
            {
                P entity=Box(new Entity{Type=typeof(DisplayTransform)});
                P transform=Box(new DisplayTransform{X=14.5f,Scale=.25f});
                NativeLoad.WriteTransform(setter,Manager,entity,transform,guard);
            }
        }
        internal static void Reset(string fault)
        {
            if (Pins != 0 || Entities.Count != 0) throw new Exception("Leaked fixture state");
            Fault = fault;
            State = 8;
            Mutations = Destroyed = 0;
            Loading = Fenced = false;
            DefaultWorld = ManagerWorld = World;
            MenuManager = Manager;
            Sequence = 1UL << 42;
            Retired = false;
            Boundary = phase => { };
            Events = "";
            Wrapper = null;
        }
        internal sealed class Ref : IDisposable
        {
            public P Value;
            internal Ref(P value) { Value = Need(value, "reference"); ++Pins; }
            public void Dispose() { if (Value != P.Zero) --Pins; Value = P.Zero; }
        }
        internal static P Need(P p, string what)
        {
            if (p == P.Zero) throw new InvalidDataException("No " + what);
            return p;
        }
        internal static string Text(P p) { return (string)Get(p); }
        internal static int Int(P p) { return (int)Get(p); }
        internal static ulong ReadUInt64(P p) { return (ulong)Get(p); }
        internal static bool Bool(P p) { return (bool)Get(p); }
        internal static bool Alive(P p) { return p != P.Zero; }
        internal static P Class(string name) { return Box(name); }
        internal static P TypeOf(string name)
        {
            switch (name)
            {
                case "Unity.Entities.EntityManager": return Box(typeof(FakeManager));
                case "Unity.Entities.Entity": return Box(typeof(Entity));
                case "Components.SingletonComponents.CurrentSessionTimeSingleton":return Box(typeof(Clock));
                case "Components.RawComponents.HideUnitInFog": return Box(typeof(UnitVisibility));
                case "Components.Health": return Box(typeof(DisplayHealth));
                case "Components.BarFillPercent": return Box(typeof(DisplayBar));
                case "Unity.Transforms.LocalTransform": return Box(typeof(DisplayTransform));
                case Raw + "LoadData": return Box(typeof(LoadData));
                case Raw + "LoadSceneData": return Box(typeof(LoadSceneData));
                case "System.Void": return Box(typeof(void));
                default: return Box(name);
            }
        }
        internal static P ExactObject(P value, P type) { return Need(value, Text(type)); }
        internal static void ValueClass(P type) { Need(type, "type"); }
        internal static P Unbox(P value) { return value; }
        internal static P EmptyBox(P type)
        {
            if (Text(type) == Raw + "LoadData") return Box(new LoadData());
            if (Text(type) == Raw + "LoadSceneData") return Box(new LoadSceneData());
            throw new Exception(Text(type));
        }
        static P il2cpp_array_new(P type, UIntPtr size)
        {
            int n = (int)(uint)size;
            return Text(type) == "System.Type" ? Box(new Type[n]) : Box(new object[n]);
        }
        static P il2cpp_runtime_invoke(P method, P instance, P* args, out P error)
        {
            error = P.Zero;
            if (Text(method) == "ReadWrite") return *args;
            if (instance != Manager || !Fenced) throw new Exception("Invalid ECS invocation");
            if (Text(method) == "CreateEntity")
            {
                Type type = (Type)((object[])Get(*args))[0];
                if (!Entities.Add(type)) throw new Exception("Duplicate entity");
                Boundary(type == typeof(LoadData) ? "create payload" : "create scene");
                return Box(new Entity { Type = type });
            }
            if (Text(method) == "DestroyEntity")
            {
                Type type = ((Entity)Get(*args)).Type;
                if (!Entities.Remove(type)) throw new Exception("Destroying a borrowed entity");
                Events += type == typeof(LoadData) ? "D" : "S";
                Boundary("undo");
                return P.Zero;
            }
            throw new Exception(Text(method));
        }
        internal static P ExactMethod(P type, string name, bool isStatic, string result, params string[] args)
        {
            methods.Add(Text(type) + "\t" + (isStatic ? "static method" : "method") + "\t" + name + "\t" +
                args.Length + "\t" + result + "\t" + string.Join(", ", args));
            return Box(name);
        }
        internal static string FieldShape(string type, string member)
        {
            string result;
            switch (member)
            {
                case "entityManager": result = "Unity.Entities.EntityManager"; break;
                case "Data": result = "Unity.Entities.UnityObjectRef`1<" + WrapperName + ">"; break;
                case "LoadedData": result = Fault == "ABI" ? "System.String" : "Utility.SaveContainer"; break;
                case "_loadData": result = WrapperName; break;
                case "sceneLoadMode": result = "UnityEngine.SceneManagement.LoadSceneMode"; break;
                case "currentMissionOpenState": result = "UI.MainMenuScripts.MissionOpenState"; break;
                case "serializedMissionConfig": result = "System.String"; break;
                case "sandboxOverrideSaveData": result = "System.Nullable`1<ScriptableObjectDefinitions.ConfigOverrides.SandboxOverrideSaveData>"; break;
                case "endlessOverrideSaveData": result = "System.Nullable`1<" + Growth + ">"; break;
                case "waveUnitsHealthIncrease": result = "System.Boolean"; break;
                case "fogMapStatic": case "activePerks": result = "System.Int32[]"; break;
                default: result = "System.Int32"; break;
            }
            fields[type + "\tfield\t" + member + "\t\t"] = result;
            return result;
        }
        internal static void Verify(string path)
        {
            var required = new HashSet<string>(methods);
            foreach (var pair in fields) required.Add(pair.Key + pair.Value + "\t");
            required.Add("Unity.Entities.EntityManager\tmethod\tSetComponentData\t2\tSystem.Void\tUnity.Entities.Entity, #935");
            required.Add("Unity.Entities.UnityObjectRef`1\tmethod\tset_Value\t1\tSystem.Void\t#4344");
            required.Add("Unity.Entities.UnityObjectRef`1\tmethod\tget_Value\t0\t#4344\t");
            int total = required.Count;
            foreach (string line in File.ReadLines(path))
            {
                string[] p = line.Split('\t');
                if (p.Length != 7) continue;
                var args = p[6].Split(new[] { ", " }, StringSplitOptions.RemoveEmptyEntries);
                required.Remove(string.Join("\t", p.Skip(1).Take(5)) + "\t" + string.Join(", ", args.Select(a => a.Split(' ')[0])));
            }
            if (required.Count != 0) throw new Exception("Missing metadata " + string.Join("\n", required));
            Console.WriteLine("PASS offline metadata " + total + " declarations including open methods");
        }

        internal sealed class SingletonReader
        {
            internal int Count(P manager, string name)
            {
                if (manager == OtherManager && DefaultWorld == Replacement) return 0;
                if (manager != Manager || ManagerWorld != World || DefaultWorld != World || Retired)
                    throw new Exception("Stale manager query");
                if(Fault=="changing menu")++readVersion;
                if (Fault == name) return 1;
                return Entities.Contains(Get(TypeOf(name)) as Type) ? 1 : 0;
            }
        }
        internal static P Static(string type, string name, params P[] args)
        {
            switch (name)
            {
                case "CurrentThreadIsMainThread": return Box(Fault != "thread");
                case "get_Instance": return Fault=="no menu"?P.Zero:Menu;
                case "GetSceneByBuildIndex":
                    if(type!="UnityEngine.SceneManagement.SceneManager" || args.Length!=1 || *(int*)args[0]!=17 ||
                        Entities.Contains(typeof(LoadSceneData)) || Fault=="Components.RawComponents.LoadSceneInProgress")
                        throw new Exception("invalid loader scene lookup");
                    return Box(Fault=="invalid scene"?0:Fault=="replacement scene"?318:317);
                case "GetActiveScene":
                    if(Fault=="scene not loaded")throw new Exception("polled active scene before the loader finished");
                    if(Fault=="activation drift")++readVersion;
                    if(Fault=="activation payload")Payload=new LoadData{Value=new Wrapper{Save=Save}};
                    return Box(Fault=="wrong scene"?118:317);
                case "get_DefaultGameObjectInjectionWorld": return Fault == "world" ? P.Zero : DefaultWorld;
                case "CreateInstance": ++Mutations; Wrapper = new Wrapper(); return Box(Wrapper);
                case "Destroy":
                    if (Get(args[0]) != Wrapper || Entities.Count != 0 || Loading) throw new Exception("Unsafe destruction");
                    ++Destroyed;
                    return P.Zero;
            }
            throw new Exception(name);
        }
        internal static P StaticField(string type, string name)
        {
            switch (name)
            {
                case "Instance": return Options;
                case "Menu": return Box(8);
                case "Load": return Box(4);
                case "GameWorldLoaderSceneIndex": return Box(Fault == "index" ? 0 : 17);
                case "Single": return Box(6);
            }
            throw new Exception(name);
        }
        internal static P Field(P obj, string name)
        {
            switch (name)
            {
                case "sceneIndex": return Box(((LoadSceneData)Get(obj)).Index);
                case "sceneLoadMode": return Box(((LoadSceneData)Get(obj)).Mode);
                case "inGame": return Box(Fault == "game");
                case "inMapEditor": return Box(Fault == "editor");
                case "defaultSettings": case "\u0441ommonConfiguration": case "mapGenerator": case "data": return Box(name);
                case "missionIndex": return Box(Fault == "map" ? 12 : -59);
                case "difficultyIndex": return Box(Fault == "difficulty" ? 0 : 1);
                case "currentSavesVersion": return Box(31);
                case "saveVersion": return Box(Fault == "version" ? 27 : 31);
                case "serializedMissionConfig": return Fault == "embedded" ? Box("{}") : P.Zero;
                case "sandboxOverrideSaveData": return Fault == "sandbox" ? Box(name) : P.Zero;
                case "endlessMissions": return Box(new[] { "mission" });
                case "missionId": return Box(-59);
                case "difficulties": return Box(new[] { "easy", "selected" });
                case "fogMapStatic": return Box(new int[Fault == "grid" ? 8 : 9]);
                case "mapSeed": return Box(Fault == "seed" ? 12 : 17);
                case "seedOverride": return Box(Fault == "preset" ? 5 : 0);
                case "activePerks": return Box(new[] { Fault == "perks" ? 3 : 2 });
                case "endlessOverrideSaveData": return Box(name);
                case "waveUnitsHealthIncrease": return Box(Fault != "growth");
                case "entityManager": return MenuManager;
                case "currentMissionOpenState": return Box(State);
                case "LoadedData": return Wrapper.Save;
                case "Data": return Box(new ObjectRef { Value = ((LoadData)Get(obj)).Value });
                case "_loadData": return Loading ? Box(Wrapper) : P.Zero;
            }
            throw new Exception(name);
        }
        internal static void PutInt(P obj, string name, int value)
        {
            if (name != "sceneIndex") throw new Exception("Unexpected scalar write");
            objects[(int)obj] = new LoadSceneData { Index = value };
        }
        internal static void PutValue(P obj, string name, P value)
        {
            if (name == "sceneLoadMode")
                objects[(int)obj] = new LoadSceneData { Index = ((LoadSceneData)Get(obj)).Index, Mode = Int(value) };
            else if (name == "currentMissionOpenState" && obj == Options) State = Int(value);
            else if (name == "Data") objects[(int)obj] = new LoadData { Value = ((ObjectRef)Get(value)).Value };
            else throw new Exception("Unexpected write " + name);
        }
        internal static void PutReference(P obj, string name, P value)
        {
            if (Get(obj) != Wrapper || name != "LoadedData") throw new Exception(name);
            Wrapper.Save = value;
        }
        internal static P ValueCall(P obj, string name, params P[] args)
        {
            switch (name)
            {
                case "IsValid": return Box(Int(obj)!=0 && !(Int(obj)==317 && Fault=="scene retired"));
                case "get_isLoaded": return Box(Int(obj)!=0 && Fault!="scene not loaded");
                case "Equals": return Box(Int(obj)==Int(args[0]));
                case "get_Version": return Box(readVersion);
                case "get_Debug": return Box("debug");
                case "get_World": return obj == OtherManager ? Replacement : ManagerWorld;
                case "CompleteAllJobs": Fenced = true; Boundary("jobs"); return P.Zero;
                case "set_Value": objects[(int)obj] = new ObjectRef { Value = Wrapper }; return P.Zero;
                case "get_Value": return Fault == "reference" ? P.Zero : Box(((ObjectRef)Get(obj)).Value);
                case "Exists":
                    if (ManagerWorld != World || DefaultWorld != World || MenuManager != Manager || Retired)
                        throw new Exception("Stale manager access");
                    return Box(Entities.Contains(((Entity)Get(args[0])).Type));
            }
            throw new Exception(name);
        }
        internal static P Call(P obj, string name, params P[] args)
        {
            object value = Get(obj);
            switch (name)
            {
                case "IsSubclassOf": return Box(true);
                case "get_GlobalFieldSizeSqr": return Box(Text(obj) == "selected" ? 9 : 4);
                case "get_SequenceNumber": return Box(Sequence);
                case "get_IsCreated": return Box(obj != World || !Retired);
                case "get_EntityManager": return Manager;
                case "GetExistingSystemManaged": return Loader;
                case "GetValueImpl": return Box(((Array)value).GetValue(*(int*)args[0]));
                case "SetValueImpl": ((Array)value).SetValue(Get(args[0]), *(int*)args[1]); return P.Zero;
                case "get_Length": return Box(((Array)value).Length);
                case "GetMethods": return Box(((Type)value).GetMethods());
                case "get_Name": return Box(((MethodInfo)value).Name);
                case "get_IsStatic": return Box(((MethodInfo)value).IsStatic);
                case "get_ReturnType": return Box(((MethodInfo)value).ReturnType);
                case "get_IsGenericMethodDefinition": return Box(((MethodInfo)value).IsGenericMethodDefinition);
                case "get_ContainsGenericParameters": return Box(((MethodInfo)value).ContainsGenericParameters);
                case "GetParameters": return Box(((MethodInfo)value).GetParameters());
                case "GetGenericArguments": return Box(((MethodInfo)value).GetGenericArguments());
                case "get_ParameterType": return Box(((ParameterInfo)value).ParameterType);
                case "MakeGenericMethod":
                    if (Fault == "AOT") throw new InvalidDataException("AOT");
                    return Box(((MethodInfo)value).MakeGenericMethod((Type[])Get(args[0])));
                case "Invoke":
                    try { return Box(((MethodInfo)value).Invoke(Get(args[0]), (object[])Get(args[1]))); }
                    catch (TargetInvocationException ex) { throw ex.InnerException; }
            }
            throw new Exception(name);
        }
    }

    static class TestNativeLoad
    {
        static int checks,verified;
        static bool? ScenePending(P world,ulong sequence,bool dispatched)
        {
            return NativeLoad.ScenePending(world,sequence,dispatched,save=>{
                if(save!=Native.Save)throw new Exception("unexpected saved world");
                ++verified;
            });
        }
        static LobbySelection Selection()
        {
            return new LobbySelection { Epoch = 3, Revision = 2, Kind = LobbyEntryKind.Map, Map = -59, Difficulty = 1,
                Options = new GameStartOptions { Seed = 17, Perks = new[] { 2 }, EndlessHealth = EndlessHealthRule.Growing } };
        }
        static void Check(bool ok, string name)
        {
            if (!ok) throw new Exception(name);
            Console.WriteLine("PASS " + name);
            ++checks;
        }
        static void Reject(string fault, int lostAt = -1, string events = "", string lostAfter = null)
        {
            Native.Reset(fault);
            var selection = Selection();
            if (fault == "rejoin") { selection.Rejoin = true; selection.Options = new GameStartOptions(); }
            int calls = 0;
            try
            {
                NativeLoad.Begin(Native.Menu, Native.Save, selection, () => {
                    ++calls;
                    if (fault == "changed" && calls == 2) selection.Revision++;
                    return calls != lostAt && Native.Events != lostAfter;
                });
            }
            catch (InvalidDataException)
            {
                Check(!NativeLoad.PendingSubmission && Native.Entities.Count == 0 && Native.Pins == 0 && Native.State == 8 &&
                    Native.Mutations == Native.Destroyed && Native.Events == events, fault);
                return;
            }
            throw new Exception("Expected failure " + fault);
        }
        static void Drift(string phase, string cause, string expected, int entities)
        {
            Native.Reset(phase == "undo" ? "scene setter" : "");
            Native.Sequence = 0;
            Native.Boundary = at => {
                if (at != phase) return;
                if (cause == "sequence") Native.Sequence++;
                else if (cause == "manager") Native.ManagerWorld = Native.Replacement;
                else if (cause == "menu manager") Native.MenuManager = Native.OtherManager;
                else if (cause == "replacement")
                {
                    Native.DefaultWorld = Native.Replacement;
                    Native.MenuManager = Native.OtherManager;
                }
                else throw new Exception(cause);
            };
            bool failed = false;
            try { NativeLoad.Begin(Native.Menu, Native.Save, Selection(), () => true); }
            catch (InvalidDataException) { failed = true; }
            string reason = phase + " " + cause;
            Check(failed && NativeLoad.PendingSubmission==(entities!=0) && Native.Events == expected && Native.Entities.Count == entities &&
                Native.State == (entities == 0 ? 8 : 4), "reject drift without foreign rollback " + reason);
            if (entities == 0)
            {
                Check(Native.Pins == 0 && Native.Mutations == 0, "no allocation after jobs drift " + reason);
                return;
            }
            Check(Native.Pins == 2 && Native.Destroyed == 0 && !NativeLoad.ReleaseAfterUnload(Native.Menu),
                "retain original world and wrapper on drift " + reason);
            // Simulate verified engine unload. An empty replacement must not
            // free the payload while its original world might still be alive.
            Native.Entities.Clear();
            Native.State = 8;
            Check(!NativeLoad.ReleaseAfterUnload(Native.Menu), "empty scene cannot mask drift " + reason);
            Native.DefaultWorld = Native.Replacement;
            Native.MenuManager = Native.OtherManager;
            Native.Retired = true;
            Check(NativeLoad.ReleaseAfterUnload(Native.Menu) && Native.Pins == 0 && Native.Destroyed == 1,
                "release once original world is disposed " + reason);
        }
        static void LoaderTookPayload()
        {
            Native.Reset("");
            Native.Sequence = 0;
            Native.Boundary = at => {
                if (at != "scene") return;
                Native.Entities.Remove(typeof(LoadData));
                Native.Loading = true;
            };
            bool failed = false;
            try { NativeLoad.Begin(Native.Menu, Native.Save, Selection(), () => true); }
            catch (InvalidDataException) { failed = true; }
            Check(failed && NativeLoad.PendingSubmission && Native.Events == "dsS" && Native.Entities.Count == 0 && Native.State == 8,
                "missing payload after scene submission aborts the handoff");
            Check(Native.Pins == 2 && Native.Destroyed == 0 && !NativeLoad.ReleaseAfterUnload(Native.Menu),
                "rollback must not destroy a loader-owned wrapper");
            Native.Loading = false;
            Check(NativeLoad.ReleaseAfterUnload(Native.Menu) && !NativeLoad.PendingSubmission &&
                Native.Destroyed == 1 && Native.Pins == 0,
                "release only after loader drops the borrowed reference");
        }
        static void Main(string[] args)
        {
            Console.WriteLine("Runtime " + Environment.Version);
            Native.Reset("");
            Check(NativeLoad.CanSubmit(Native.Menu,Native.World,Native.Sequence) &&
                !NativeLoad.CanSubmit(Native.Menu,Native.World,Native.Sequence+1),"menu bound to live world sequence");
            Check(NativeLoad.IdleMenu(Native.Menu,Native.World,Native.Sequence) && Native.Pins==0,
                "idle menu proof uses the original manager");
            foreach(string cause in new[]{"thread","game","editor","no menu"})
            {
                Native.Reset(cause);
                Check(NativeLoad.CurrentMenu()==P.Zero && !NativeLoad.ReturnedMenu(Native.World,Native.Sequence) &&
                    Native.Pins==0,"ignore unavailable or foreign menu "+cause);
            }
            Native.Reset("changing menu");
            Check(!NativeLoad.IdleMenu(Native.Menu,Native.World,Native.Sequence) &&
                !NativeLoad.ReturnedMenu(Native.World,Native.Sequence) && Native.Pins==0,"reject structural drift during menu check");
            Native.Reset("");
            NativeStart.PendingStart=true;
            Check(NativeLoad.CurrentMenu()==Native.Menu && NativeLoad.ReturnedMenu(Native.World,Native.Sequence) &&
                !NativeLoad.ReturnedMenu(Native.World,Native.Sequence+1) && NativeStart.PendingStart && Native.Pins==0,
                "observe original menu without freeing pending settings");
            Check(!NativeLoad.IdleMenu(Native.Menu,Native.World,Native.Sequence),"pending host settings retain the gate");
            NativeStart.PendingStart=false;
            Native.State=4;
            Check(!NativeLoad.IdleMenu(Native.Menu,Native.World,Native.Sequence) &&
                !NativeLoad.ReturnedMenu(Native.World,Native.Sequence),"mission transition is not idle");
            foreach(var marker in new[]{"Components.RawComponents.LoadSceneData","Components.RawComponents.UnloadSceneInProgress",
                "Components.RawComponents.LoadData","Components.RawComponents.LoadSceneInProgress",
                "Components.RawComponents.UnloadSceneData","Components.SingletonComponents.BeginGameWorldUnloadingSingleton",
                "Components.SingletonComponents.GameRunningSingleton"})
            {
                Native.Reset(marker);
                Check(!NativeLoad.IdleMenu(Native.Menu,Native.World,Native.Sequence) && Native.Pins==0 &&
                    !NativeLoad.ReturnedMenu(Native.World,Native.Sequence) && Native.Mutations==0,"busy scene cannot be retired "+marker);
            }
            Native.Reset("");
            Native.MenuManager=Native.OtherManager;
            Check(!NativeLoad.CanSubmit(Native.Menu,Native.World,Native.Sequence) && Native.Pins==0,
                "menu manager cannot transfer to a different world");
            Check(!NativeLoad.ReturnedMenu(Native.World,Native.Sequence),"reject foreign menu manager");
            Native.DefaultWorld=Native.Replacement;
            Check(!NativeLoad.ReturnedMenu(Native.World,Native.Sequence),"new menu cannot retire a live world");
            Native.Retired=true;
            Check(NativeLoad.ReturnedMenu(Native.World,Native.Sequence) && Native.Pins==0,
                "allow replacement after original world retirement");
            Native.Reset("");
            string message = null;
            NativeLoad.Inspect(s => message = s);
            Check(message.Contains("matched") && Native.Mutations == 0 && !Native.Fenced && Native.Pins == 0, "read-only inspection");
            if (args.Length != 0) Native.Verify(args[0]);
            Native.Reset("");
            Native.Fenced=true;
            int timeChecks=0;
            Native.VerifyClock(()=>++timeChecks);
            Check(timeChecks==2 && Native.Pins==0 && Native.Mutations==0 && Native.Events=="c",
                "clock setter uses the singleton entity overload and preserves elapsed time");
            Native.Reset("");
            Native.Fenced=true;
            int visibilityChecks=0;
            Native.VerifyVisibility(()=>++visibilityChecks);
            Check(visibilityChecks==2 && Native.Pins==0 && Native.Mutations==0 && Native.Events=="v",
                "unit fog setter uses only the existing unit entity and original float");
            Native.Reset("");
            Native.Fenced=true;
            int healthChecks=0;
            Native.VerifyHealth(()=>++healthChecks);
            Check(healthChecks==2 && Native.Pins==0 && Native.Mutations==0 && Native.Events=="h",
                "health setter copies the existing HP with the host attack display timer");
            Native.Reset("");
            Native.Fenced=true;
            int barChecks=0;
            Native.VerifyBar(()=>++barChecks);
            Check(barChecks==2 && Native.Pins==0 && Native.Mutations==0 && Native.Events=="b",
                "health bar setter only updates the intended value");
            foreach(string fault in new[]{"ok","AOT","transform invoke","before","after"})
            {
                Native.Reset(fault);
                Native.Fenced=true;
                bool success=false;
                int fences=0;
                try
                {
                    Native.VerifyTransform(()=>{
                        ++fences;
                        if(fault=="before" || fault=="after" && fences==2)throw new InvalidDataException("lost guest guard");
                    });
                    success=true;
                }
                catch(InvalidDataException){}
                Check(success==(fault=="ok") && Native.Events==(fault=="before" || fault=="AOT"?"":"t") &&
                    fences==(fault=="AOT"?0:fault=="before" || fault=="transform invoke"?1:2) &&
                    Native.Pins==0 && Native.Mutations==0 && Native.Entities.Count==0,"exact transform setter and guard "+fault);
            }
            foreach (string fault in new[] { "catalog", "rejoin", "thread", "game", "editor", "ABI", "AOT", "world",
                "version", "map", "difficulty", "embedded", "sandbox", "grid", "seed", "preset", "growth", "perks",
                "index", "reference", "changed", "Components.RawComponents.LoadData", "Components.RawComponents.LoadSceneData",
                "Components.RawComponents.LoadSceneInProgress", "Components.RawComponents.UnloadSceneData",
                "Components.RawComponents.UnloadSceneInProgress", "Components.SingletonComponents.BeginGameWorldUnloadingSingleton",
                "Components.SingletonComponents.GameRunningSingleton" })
                Reject(fault);
            Reject("isolation not armed", 1);
            Reject("lost ownership during preparation", 2);
            Reject("lost isolation after jobs", 3);
            Reject("lost isolation before scene", -1, "dD", "d");
            Reject("lost isolation after scene", -1, "dsSD", "ds");
            Reject("first setter", -1, "dD");
            Reject("payload replaced on scene", -1, "dsSD");
            Reject("scene setter", -1, "dsSD");
            foreach(var fault in new[]{"detached request","different wrapper","request revision"})
                Reject(fault,-1,"dD");
            foreach(var fault in new[]{"different mode","different index"})Reject(fault,-1,"dsSD");
            foreach (var cause in new[] { "replacement", "sequence", "manager", "menu manager" })
                Drift("jobs", cause, "", 0);
            Drift("create payload", "replacement", "", 1);
            Drift("payload", "sequence", "d", 1);
            Drift("create scene", "manager", "d", 2);
            Drift("scene", "menu manager", "ds", 2);
            Drift("scene", "replacement", "ds", 2);
            Drift("undo", "replacement", "dsS", 1);
            LoaderTookPayload();
            Native.Reset("scene setter");
            Native.Boundary=at=>{
                if(at=="undo")Native.Fault="Components.RawComponents.LoadSceneInProgress";
            };
            bool retained=false;
            try {NativeLoad.Begin(Native.Menu,Native.Save,Selection(),()=>true);}
            catch(InvalidDataException){retained=NativeLoad.PendingSubmission;}
            Check(retained && Native.Entities.Count==0 && Native.Events=="dsSD" && Native.State==8 &&
                !NativeLoad.IdleMenu(Native.Menu,Native.World,Native.Sequence) &&
                !NativeLoad.ReleaseAfterUnload(Native.Menu) && Native.Destroyed==0 && Native.Pins==2,
                "rollback waits for concurrent scene activity after both requests are gone");
            Native.Fault="";
            Check(NativeLoad.ReleaseAfterUnload(Native.Menu) && !NativeLoad.PendingSubmission &&
                Native.Destroyed==1 && Native.Pins==0,"release only when rollback scene retires");
            Native.Reset("");
            Native.Sequence = 0;
            NativeLoad.Begin(Native.Menu, Native.Save, Selection(), () => true);
            Check(NativeLoad.PendingSubmission && Native.Events == "ds" && Native.Entities.Count == 2 && Native.Pins == 5 &&
                Native.State == 4, "first Unity world with raw sequence zero");
            Native.Entities.Clear();
            Check(NativeLoad.ReleaseAfterUnload(Native.Menu) && Native.Pins == 0, "zero sequence unload");
            Native.Reset("");
            NativeLoad.Begin(Native.Menu,Native.Save,Selection(),()=>true);
            Check(ScenePending(Native.World,Native.Sequence,false)==true,"start before cancelled activation");
            Native.Entities.Remove(typeof(LoadSceneData));
            Native.Fault="scene not loaded";
            Check(!ScenePending(Native.World,Native.Sequence,true).HasValue &&
                NativeLoad.PendingSubmission && !NativeLoad.ReleaseAfterUnload(Native.Menu) && Native.Pins==6,"hold pending activation while leaving");
            Native.Fault="";
            Native.Entities.Clear();
            Native.State=8;
            foreach(var state in new[]{"scene not loaded","replacement scene",""})
            {
                Native.Fault=state;
                Check(!NativeLoad.ReturnedMenu(Native.World,Native.Sequence) &&
                    !NativeLoad.ReleaseAfterUnload(Native.Menu) && Native.Pins==6 && Native.Destroyed==0,
                    "empty menu cannot retire the pending original scene "+state);
            }
            Native.Fault="scene retired";
            Check(NativeLoad.ReturnedMenu(Native.World,Native.Sequence) && Native.Pins==6,
                "original scene invalidation allows a verified menu return");
            Check(NativeLoad.ReleaseAfterUnload(Native.Menu) && Native.Pins==0 && Native.Destroyed==1,
                "cancelled activation releases scene and payload only after unload");
            Native.Reset("");
            NativeLoad.Begin(Native.Menu, Native.Save, Selection(), () => true);
            Check(Native.Events == "ds" && Native.Entities.Count == 2 && Native.State == 4 &&
                Native.Pins == 5 && Native.Destroyed == 0, "exact setter, native index and payload before scene");
            Native.Loading=true;
            Check(!NativeLoad.ReadingSubmission(Native.World,Native.Sequence,Native.Loader),"no mapping while scene pending");
            Native.Loading=false;
            Check(ScenePending(Native.World,Native.Sequence,false)==true,
                "submitted scene and payload still belong to the original world");
            foreach(var fault in new[]{"different index","different mode","different wrapper","detached request","request revision"})
            {
                Native.Fault=fault;
                bool blocked=false;
                try {ScenePending(Native.World,Native.Sequence,false);}
                catch(InvalidDataException){blocked=true;}
                Check(blocked && Native.Pins==5 && Native.Entities.Count==2 && Native.Destroyed==0,
                    "never dispatch a changed request "+fault);
            }
            Native.Fault="";
            Native.Entities.Remove(typeof(LoadSceneData));
            foreach(var issue in new[]{"initial","payload","origin","unload","repeat"})
            {
                Native.Fault=issue=="unload"?"Components.RawComponents.UnloadSceneData":"";
                if(issue=="payload")Native.Entities.Remove(typeof(LoadData));
                if(issue=="repeat")
                {
                    Native.Fault="Components.RawComponents.LoadSceneInProgress";
                    Check(ScenePending(Native.World,Native.Sequence,true)==true,"wait for the asynchronous scene");
                    Native.Fault="";
                    Native.Entities.Add(typeof(LoadSceneData));
                }
                bool rejected=false;
                try {ScenePending(Native.World,Native.Sequence+(issue=="origin"?1UL:0),issue!="initial");}
                catch(InvalidDataException){rejected=true;}
                Check(rejected && Native.Pins==5,"hold scene references on "+issue);
                Native.Entities.Add(typeof(LoadData));
                Native.Entities.Remove(typeof(LoadSceneData));
                Native.Fault="";
            }
            foreach(var fault in new[]{"wrong scene","invalid scene","activation drift"})
            {
                Native.Fault=fault;
                bool rejected=false;
                try {ScenePending(Native.World,Native.Sequence,true);}
                catch(InvalidDataException){rejected=true;}
                Check(rejected && Native.Pins==5 && !NativeLoad.ReadingSubmission(Native.World,Native.Sequence,Native.Loader),
                    "never enter world loader with "+fault);
            }
            Native.Fault="scene not loaded";
            for(int i=0;i<3;++i)
                Check(!ScenePending(Native.World,Native.Sequence,true).HasValue && Native.Pins==6 &&
                    Native.Events=="ds" && !NativeLoad.ReadingSubmission(Native.World,Native.Sequence,Native.Loader),
                    "wait without a second scene dispatch or early world load "+i);
            foreach(string issue in new[]{"replacement scene","Components.RawComponents.LoadSceneInProgress",
                "Components.RawComponents.LoadSceneData","different wrapper","activation payload"})
            {
                Native.Fault=issue;
                var original=Native.Payload;
                bool rejected=false;
                try {ScenePending(Native.World,Native.Sequence,true);}
                catch(InvalidDataException){rejected=true;}
                finally {Native.Payload=original;}
                Check(rejected && Native.Pins==6 && Native.Events=="ds" && Native.Destroyed==0,
                    "retain submission and reject changes during activation "+issue);
            }
            Native.Fault="";
            Check(verified==0,"no content validation on stale or pending requests");
            bool denied=false;
            try {NativeLoad.ScenePending(Native.World,Native.Sequence,true,save=>{
                if(save!=Native.Save)throw new Exception("foreign map");
                throw new InvalidDataException("changed map");});}
            catch(InvalidDataException){denied=true;}
            Check(denied && Native.Pins==6 && Native.Destroyed==0 &&
                !NativeLoad.ReadingSubmission(Native.World,Native.Sequence,Native.Loader),
                "failed map identity check keeps the load isolated");
            var savedRequest=Native.Payload;
            bool replaced=false;
            try {NativeLoad.ScenePending(Native.World,Native.Sequence,true,save=>{
                Native.Payload=new LoadData{Value=new Wrapper{Save=save}};});}
            catch(InvalidDataException){replaced=true;}
            finally {Native.Payload=savedRequest;}
            Check(replaced && Native.Pins==6 && Native.Destroyed==0,
                "binding replaced during final payload validation cannot enter loader");
            Check(ScenePending(Native.World,Native.Sequence,true)==false && verified==1 && Native.Pins==3,
                "scene complete retains original world, load wrapper and save");
            Func<bool> reads=()=>NativeLoad.ReadingSubmission(Native.World,Native.Sequence,Native.Loader);
            Check(!reads(),"loader has not taken the submitted wrapper yet");
            Native.Loading=true;
            Check(reads() && !NativeLoad.ReadingSubmission(Native.World,Native.Sequence,Native.Replacement) &&
                !NativeLoad.ReadingSubmission(Native.World,Native.Sequence+1,Native.Loader),"exact loader and generation");
            var wrapper=Native.Wrapper;
            Native.Wrapper=new Wrapper{Save=Native.Save};
            Check(!reads(),"another wrapper referencing the same save is not this request");
            Native.Wrapper=wrapper;
            wrapper.Save=Native.Replacement;
            Check(!reads(),"same wrapper cannot substitute another save");
            wrapper.Save=Native.Save;
            Check(reads() && Native.Pins==3,"callbacks retain the verified payload until unload");
            Native.Loading=false;
            bool duplicate = false;
            try { NativeLoad.Begin(Native.Menu, Native.Save, Selection(), () => true); }
            catch (InvalidDataException) { duplicate = true; }
            Check(duplicate && Native.Events == "ds", "duplicate start blocked");
            Check(!NativeLoad.ReleaseAfterUnload(Native.Menu), "live component retained");
            Native.Entities.Clear();
            Native.Fault = "Components.RawComponents.LoadSceneInProgress";
            Check(!NativeLoad.ReleaseAfterUnload(Native.Menu), "wrapper retained during scene transfer");
            Native.Fault = "Components.SingletonComponents.GameRunningSingleton";
            Check(!NativeLoad.ReleaseAfterUnload(Native.Menu), "wrapper retained in active world");
            Native.Fault = "";
            Native.Loading = true;
            Native.State=8;
            Check(!NativeLoad.ReturnedMenu(Native.World,Native.Sequence) &&
                !NativeLoad.ReleaseAfterUnload(Native.Menu), "loader-owned wrapper retained");
            Native.Loading = false;
            Check(NativeLoad.ReturnedMenu(Native.World,Native.Sequence) && Native.Pins==3 && Native.Destroyed==0,
                "menu return check retains owned payload until release");
            Check(NativeLoad.ReleaseAfterUnload(Native.Menu) && NativeLoad.ReleaseAfterUnload(Native.Menu) &&
                Native.Destroyed == 1 && Native.Pins == 0, "only release once after unload");
            Console.WriteLine("Checks passed " + checks);
        }
    }
}
