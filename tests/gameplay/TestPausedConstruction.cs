using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Serialization;
using System.Runtime.CompilerServices;
using System.Threading;
using Mono.Cecil;
using Mono.Cecil.Cil;

public class TestPausedConstruction
{
    const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    static int checks, updates, audits, depth;
    static bool nested, throwUpdate, movie;
    static object nativeWorld, lookupCleanup, outerCleanup, innerCleanup, session, success;
    static Type sceneType;
    static DefaultAssemblyResolver resolver;
    static Dictionary<string, Assembly> loaded = new Dictionary<string, Assembly>();
    static void Check(bool ok, string message) { checks++; if (!ok) throw new Exception(message); }
    static object New(Type type) { var value = FormatterServices.GetUninitializedObject(type); GC.SuppressFinalize(value); return value; }
    static void Set(object owner, string name, object value) { owner.GetType().GetField(name, All).SetValue(owner, value); }
    static object Get(object owner, string name) { return owner.GetType().GetField(name, All).GetValue(owner); }
    static object Call(object owner, string method, params object[] args) { return owner.GetType().GetMethod(method, All).Invoke(owner, args); }
    static bool Scoped(object value) { return (bool)sceneType.GetMethod("IsConstructionCleanup", All).Invoke(null, new[] { value }); }
    static object Cleanup(object result) { return sceneType.GetMethod("CleanupConstruction", All).Invoke(null, new object[] { result, null, new Action<object>(x => audits++) }); }
    public static object NativeWorld(object system) { return nativeWorld; }
    public static object NativeCleanup() { return lookupCleanup; }
    public static bool NativeMovie() { return movie; }
    public static void NativeCache() { }
    public static void NativeUpdate(object system)
    {
        updates++;
        Check(Scoped(system), "only the executing instance has scope");
        Check(!Scoped(ReferenceEquals(system, outerCleanup) ? innerCleanup : outerCleanup), "another cleanup instance is denied");
        Check((bool)Call(session, "AllowPausedConstruction", system), "scoped cleanup admitted for ordinary host pause");
        Exception failure = null;
        var thread = new Thread(() => { try { Check(!Scoped(system), "scope does not cross threads"); Check(!(bool)Call(session, "AllowPausedConstruction", system), "other thread cannot bypass gate"); } catch (Exception e) { failure = e; } });
        thread.Start(); thread.Join(); if (failure != null) throw failure;
        if (nested && depth == 0)
        {
            depth++; lookupCleanup = innerCleanup;
            try { Cleanup(success); } finally { lookupCleanup = outerCleanup; depth--; }
            Check(Scoped(outerCleanup) && !Scoped(innerCleanup), "nested scope restored outer instance");
        }
        if (throwUpdate) throw new InvalidOperationException("native-cleanup-fixture");
    }
    static MethodDefinition Method(ModuleDefinition m, string t, string name) { return m.Types.Single(x => x.Name == t).Methods.Single(x => x.Name == name); }
    static bool Calls(Instruction i, string name) { var m = i.Operand as MethodReference; return m != null && m.Name == name; }
    static void Stub(MethodDefinition m, string callback)
    {
        m.Body = new Mono.Cecil.Cil.MethodBody(m);
        if (callback != null) m.Body.Instructions.Add(Instruction.Create(OpCodes.Call, m.Module.ImportReference(typeof(TestPausedConstruction).GetMethod(callback))));
        m.Body.Instructions.Add(Instruction.Create(OpCodes.Ret));
    }
    static Assembly Fixture(string path, bool adapter)
    {
        using (var a = AssemblyDefinition.ReadAssembly(path, new ReaderParameters { AssemblyResolver = resolver }))
        {
            var m = a.MainModule;
            if (adapter)
            {
                var cleanup = Method(m, "SceneWorld", "CleanupConstruction");
                var acquire = cleanup.Body.Instructions.Single(i => Calls(i, "GetExistingSystem"));
                var lookupType = ((GenericInstanceMethod)acquire.Operand).GenericArguments[0];
                var store = acquire.Next; var first = cleanup.Body.Instructions.Single(i => Calls(i, "get_World")).Previous;
                var storeCode = store.OpCode; var storeOperand = store.Operand;
                // Substitute only Unity system lookup/job completion, then run
                // the production result guard, scope writes and finally body.
                for (var i = first; i != store.Next; i = i.Next) { i.OpCode = OpCodes.Nop; i.Operand = null; }
                first.OpCode = OpCodes.Call; first.Operand = m.ImportReference(typeof(TestPausedConstruction).GetMethod("NativeCleanup"));
                first.Next.OpCode = OpCodes.Castclass; first.Next.Operand = lookupType;
                first.Next.Next.OpCode = storeCode; first.Next.Next.Operand = storeOperand;
                var update = cleanup.Body.Instructions.Single(i => Calls(i, "Update"));
                update.OpCode = OpCodes.Call; update.Operand = m.ImportReference(typeof(TestPausedConstruction).GetMethod("NativeUpdate"));
                Stub(Method(m, "NetworkWorld", "get_CinematicGameplayFrozen"), "NativeMovie");
                foreach (var cctor in m.Types.Single(t => t.Name == "NetworkWorld").Methods.Where(x => x.Name == ".cctor")) Stub(cctor, null);
            }
            else
            {
                var helper = Method(m, "NetworkSession", "AllowPausedConstruction");
                var getWorld = helper.Body.Instructions.Single(i => Calls(i, "get_World"));
                var returnType = ((MethodReference)getWorld.Operand).ReturnType;
                getWorld.OpCode = OpCodes.Call; getWorld.Operand = m.ImportReference(typeof(TestPausedConstruction).GetMethod("NativeWorld"));
                helper.Body.GetILProcessor().InsertAfter(getWorld, Instruction.Create(OpCodes.Castclass, returnType));
                Stub(Method(m, "NetworkSession", "CacheUnmanagedForFreeze"), "NativeCache");
            }
            using (var stream = new MemoryStream()) { a.Write(stream); var result = Assembly.Load(stream.ToArray()); loaded[a.Name.Name] = result; return result; }
        }
    }
    static void Run(string[] args)
    {
        if (args.Length < 2) throw new ArgumentException("Expected adapter directory, runtime directory, resolver directories");
        resolver = new DefaultAssemblyResolver(); foreach (var dir in args) resolver.AddSearchDirectory(dir);
        AppDomain.CurrentDomain.AssemblyResolve += (s, e) => {
            string name = new AssemblyName(e.Name).Name; Assembly value; if (loaded.TryGetValue(name, out value)) return value;
            foreach (var dir in args) { string file = Path.Combine(dir, name + ".dll"); if (File.Exists(file)) { value = Assembly.LoadFrom(file); loaded[name] = value; return value; } } return null;
        };
        var adapter = Fixture(Path.Combine(args[0], "DnoCoop.GameAdapter.dll"), true);
        var runtime = Fixture(Path.Combine(args[1], "DnoCoop.Runtime.dll"), false);
        sceneType = adapter.GetType("DnoCoop.GameAdapter.SceneWorld", true);
        Check(sceneType.GetField("constructionCleanup", All).IsDefined(typeof(ThreadStaticAttribute), false), "final merged scope is thread static");
        var bridge = New(adapter.GetType("DnoCoop.GameAdapter.NetworkWorld", true));
        nativeWorld = New(bridge.GetType().GetField("world", All).FieldType); Set(bridge, "world", nativeWorld);
        session = New(runtime.GetType("DnoCoop.Runtime.NetworkSession", true));
        Set(session, "host", true); Set(session, "<Running>k__BackingField", true); Set(session, "bridge", bridge);
        foreach (var name in new[] { "sessionExit", "mapTransition" }) Set(session, name, New(session.GetType().GetField(name, All).FieldType));
        var time = Activator.CreateInstance(session.GetType().GetField("timeState", All).FieldType); Set(time, "Speed", (byte)0); Set(session, "timeState", time);
        var native = Assembly.LoadFrom(Path.Combine(args.First(d => File.Exists(Path.Combine(d, "DNO.Main.dll"))), "DNO.Main.dll"));
        var helper = New(native.GetType("Systems.ConstructionHelpersTrackSystem", true));
        outerCleanup = New(native.GetType("Systems.TreeCleanupSystem", true)); innerCleanup = New(outerCleanup.GetType()); lookupCleanup = outerCleanup;
        var damage = New(native.GetType("Systems.SessionTimeUpdateSystem", true));
        Func<object, bool> allowed = system => (bool)Call(session, "AllowPausedConstruction", system);
        Check(allowed(helper), "ordinary host pause permits construction visuals");
        Check(!allowed(outerCleanup), "unscoped native cleanup remains denied"); Check(!allowed(damage), "native simulation remains denied"); Check(!allowed(null), "null system denied");
        foreach (var name in new[] { "nativeMenuExitRequested", "recovering", "recoveryConnectionPending", "<Failed>k__BackingField", "<PeerUnavailable>k__BackingField" })
        { Set(session, name, true); Check(!allowed(helper), "blocked state: " + name); Set(session, name, false); }
        foreach (var name in new[] { "host", "<Running>k__BackingField" }) { Set(session, name, false); Check(!allowed(helper), "required state: " + name); Set(session, name, true); }
        Set(session, "recoveryFrozenWorld", nativeWorld); Check(!allowed(helper), "recovery world frozen"); Set(session, "recoveryFrozenWorld", null);
        foreach (var name in new[] { "pendingDisconnect", "pendingFailure" }) { Set(session, name, "pending"); Check(!allowed(helper), "pending terminal transition: " + name); Set(session, name, null); }
        Set(time, "Speed", (byte)1); Set(session, "timeState", time); Check(!allowed(helper), "exception unnecessary when time runs"); Set(time, "Speed", (byte)0); Set(session, "timeState", time);
        var currentWorld = nativeWorld; nativeWorld = New(currentWorld.GetType()); Check(!allowed(helper), "unrelated world denied"); nativeWorld = currentWorld;
        movie = true; Check(!allowed(helper), "movie blocks construction visuals"); movie = false;
        Set(session, "bridge", null); Check(!allowed(helper), "missing authority bridge denied"); Set(session, "bridge", bridge);
        foreach (var name in new[] { "sessionExit", "mapTransition" })
        {
            var state = Get(session, name); var phase = state.GetType().GetField("<Phase>k__BackingField", All);
            phase.SetValue(state, Enum.ToObject(phase.FieldType, 1)); Check(!allowed(helper), "active transition denied: " + name);
            phase.SetValue(state, Enum.ToObject(phase.FieldType, 0));
        }
        Set(session, "campaignNode", New(session.GetType().GetField("campaignNode", All).FieldType)); Check(!allowed(helper), "campaign node denied"); Set(session, "campaignNode", null);
        var waveType = Nullable.GetUnderlyingType(session.GetType().GetField("waveSave", All).FieldType);
        Set(session, "waveSave", Activator.CreateInstance(waveType)); Check(!allowed(helper), "sandbox wave-save barrier denied"); Set(session, "waveSave", null);
        success = Activator.CreateInstance(adapter.GetType("DnoCoop.GameAdapter.SceneWorld").GetMethod("CleanupConstruction").GetParameters()[0].ParameterType);
        Set(success, "Applied", 1); var codeType = success.GetType().GetField("Code").FieldType; Set(success, "Code", Enum.Parse(codeType, "Committed"));
        foreach (var name in new[] { "requestedCheckpoint", "checkpointWrite", "preparingCheckpointLoad", "pendingCheckpointLoad", "coldRejoin" })
        {
            var type = session.GetType().GetField(name, All).FieldType; Set(session, name, type == typeof(string) ? (object)"pending" : New(type));
            Check(allowed(helper), "background work does not freeze visuals: " + name); Cleanup(success);
            Check(!Scoped(outerCleanup), "background cleanup scope released: " + name); Set(session, name, null);
        }
        updates = 0; audits = 0;
        Check(ReferenceEquals(Cleanup(success), success) && updates == 1 && audits == 1 && !Scoped(outerCleanup), "successful cleanup returns same result and leaves no scope");
        nested = true; Cleanup(success); nested = false; Check(updates == 3 && audits == 3 && !Scoped(outerCleanup) && !Scoped(innerCleanup), "nested cleanup restored and cleared scopes");
        throwUpdate = true; bool thrown = false; try { Cleanup(success); } catch (TargetInvocationException e) { thrown = e.InnerException is InvalidOperationException; } finally { throwUpdate = false; }
        Check(thrown && audits == 3 && !Scoped(outerCleanup), "exception propagates, does not audit success and clears scope");
        Set(success, "Code", Enum.Parse(codeType, "Partial")); Cleanup(success); Check(updates == 5 && audits == 4, "partial successful build cleans vegetation");
        Set(success, "Applied", 0); Cleanup(success); Check(updates == 5, "zero-applied result never enters native cleanup"); Cleanup(null); Check(updates == 5, "null result has no cleanup");
        foreach (var method in new[] { sceneType.GetMethod("IsConstructionCleanup"), session.GetType().GetMethod("AllowPausedConstruction", All) }) RuntimeHelpers.PrepareMethod(method.MethodHandle);
        Console.WriteLine("PASS paused construction managed fixture: " + checks + " assertions; production scope/finally, thread isolation and runtime guards executed; only native lookup/update/cache/visibility substituted in memory. No Unity/game run.");
    }
    static void Main(string[] args) { try { Run(args); } catch (Exception e) { Console.WriteLine(e); Environment.ExitCode = 1; } }
}
