using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Serialization;
using Mono.Cecil;
using Mono.Cecil.Cil;

public class TestCinematicFix
{
    const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
    static int assertions, caches; static bool visible;
    static Dictionary<string, Assembly> loaded = new Dictionary<string, Assembly>();
    static DefaultAssemblyResolver resolver;
    static readonly List<string> committedCommands = new List<string>();
    public static bool NativeViewVisible() { return visible; }
    public static void NativeCache() { caches++; }
    public static object RecordCommand(object command)
    {
        committedCommands.Add(Get(command, "Operation") + ":" + Get(command, "Sequence"));
        var result = Activator.CreateInstance(command.GetType().Assembly.GetType("DnoCoop.Core.CommandResult", true));
        Set(result, "Applied", 1); return result;
    }
    static void Check(bool value, string message) { assertions++; if (!value) throw new Exception(message); }
    static object New(Type type) { var o = FormatterServices.GetUninitializedObject(type); GC.SuppressFinalize(o); return o; }
    static void Set(object owner, string field, object value) { owner.GetType().GetField(field, All).SetValue(owner, value); }
    static object Get(object owner, string field) { return owner.GetType().GetField(field, All).GetValue(owner); }
    static object Call(object owner, string name, params object[] args) { return owner.GetType().GetMethod(name, All).Invoke(owner, args); }
    static MethodDefinition Method(ModuleDefinition m, string type, string method) { return m.Types.Single(t => t.Name == type).Methods.Single(x => x.Name == method); }
    static void Stub(MethodDefinition m, string callback)
    {
        m.Body = new Mono.Cecil.Cil.MethodBody(m);
        if (callback != null) m.Body.Instructions.Add(Instruction.Create(OpCodes.Call, m.Module.ImportReference(typeof(TestCinematicFix).GetMethod(callback))));
        m.Body.Instructions.Add(Instruction.Create(OpCodes.Ret));
    }
    static Assembly LoadFixture(string file, bool adapter)
    {
        // Load only in memory. Production DLLs stay untouched. The native view
        // query and job/cache operation are substituted at their exact seams;
        // production gate IL and its field/branch semantics run unchanged.
        var a = AssemblyDefinition.ReadAssembly(file, new ReaderParameters { AssemblyResolver = resolver }); var m = a.MainModule;
        if (adapter)
        {
            var getter = Method(m, "CinematicWorld", "get_GameplayFrozen");
            var call = getter.Body.Instructions.Single(i => i.Operand is MethodReference && ((MethodReference)i.Operand).Name == "get_InPlay");
            call.Operand = m.ImportReference(typeof(TestCinematicFix).GetMethod("NativeViewVisible"));
            foreach (string type in new[] { "CinematicWorld", "NetworkWorld" })
                foreach (var cctor in m.Types.Single(t => t.Name == type).Methods.Where(x => x.Name == ".cctor")) Stub(cctor, null);
        }
        else
        {
            Stub(Method(m, "NetworkSession", "CacheUnmanagedForFreeze"), "NativeCache");
            var boundary = Method(m, "NetworkSession", "Boundary");
            var gates = boundary.Body.Instructions.Where(i => i.Operand is MethodReference &&
                new[] { "GameplayCommandsPaused", "CinematicGameplayFrozen" }.Contains(((MethodReference)i.Operand).Name)).ToArray();
            Check(gates.Length == 2, "production Boundary has separate reconciliation and queue gates");
            var queueGate = gates[1];
            Check(queueGate.Previous.OpCode == OpCodes.Ldarg_1 && queueGate.Next.OpCode.Code == Code.Brtrue &&
                queueGate.Next.Next.Next.Operand is FieldReference && ((FieldReference)queueGate.Next.Next.Next.Operand).Name == "commands",
                "queue fixture uses the production FIFO condition call");
            // Lift precisely the production queue's gate call, leaving both
            // gate bodies untouched. The large native Boundary is not run.
            var probe = new MethodDefinition("QueueGateFixture", Mono.Cecil.MethodAttributes.Public | Mono.Cecil.MethodAttributes.HideBySig, m.TypeSystem.Boolean);
            probe.Parameters.Add(new ParameterDefinition("world", Mono.Cecil.ParameterAttributes.None, boundary.Parameters[0].ParameterType));
            boundary.DeclaringType.Methods.Add(probe);
            probe.Body.Instructions.Add(Instruction.Create(OpCodes.Ldarg_0));
            probe.Body.Instructions.Add(Instruction.Create(OpCodes.Ldarg_1));
            probe.Body.Instructions.Add(Instruction.Create(OpCodes.Call, (MethodReference)queueGate.Operand));
            probe.Body.Instructions.Add(Instruction.Create(OpCodes.Ret));
        }
        using (var bytes = new MemoryStream()) { a.Write(bytes); var result = Assembly.Load(bytes.ToArray()); loaded[a.Name.Name] = result; return result; }
    }
    static void Main(string[] args)
    {
        AppDomain.CurrentDomain.AssemblyResolve += delegate(object sender, ResolveEventArgs e) {
            string name = new AssemblyName(e.Name).Name; Assembly a; if (loaded.TryGetValue(name, out a)) return a;
            foreach (var path in args) { string file = Path.Combine(path, name + ".dll"); if (File.Exists(file)) { a = Assembly.LoadFrom(file); loaded[name] = a; return a; } } return null;
        };
        try { Run(args); } catch (Exception e) { Console.WriteLine(e); Environment.ExitCode = 1; }
    }
    static void Run(string[] args)
    {
        var jitDomain = AppDomain.CreateDomain("CinematicActualJit");
        try { var worker = (CinematicJit)jitDomain.CreateInstanceFromAndUnwrap(typeof(TestCinematicFix).Assembly.Location, typeof(CinematicJit).FullName); worker.Run(args); }
        finally { AppDomain.Unload(jitDomain); }
        resolver = new DefaultAssemblyResolver(); foreach (var directory in args) resolver.AddSearchDirectory(directory);
        var adapter = LoadFixture(Path.Combine(args[0], "DnoCoop.GameAdapter.dll"), true);
        var runtime = LoadFixture(Path.Combine(args[1], "DnoCoop.Runtime.dll"), false);
        var cinematicType = adapter.GetType("DnoCoop.GameAdapter.CinematicWorld", true);
        var cinematic = New(cinematicType); var playbackType = cinematicType.GetNestedType("Playback", All); var playback = New(playbackType);
        Set(cinematic, "map", 42); Set(playback, "Map", 42);
        cinematicType.GetField("current", All).SetValue(null, cinematic); cinematicType.GetField("playback", All).SetValue(null, playback);
        var phaseType = playbackType.GetField("Phase").FieldType;
        Action<int> phase = delegate(int p) { Set(playback, "Phase", Enum.ToObject(phaseType, p)); };
        var bridge = New(adapter.GetType("DnoCoop.GameAdapter.NetworkWorld", true)); Set(bridge, "cinematics", cinematic); Set(bridge, "sessionSpeed", (byte)4);
        var world = New(bridge.GetType().GetField("world", All).FieldType); var otherWorld = New(world.GetType()); Set(bridge, "world", world);
        var session = New(runtime.GetType("DnoCoop.Runtime.NetworkSession", true)); Set(session, "host", true); Set(session, "<Running>k__BackingField", true); Set(session, "bridge", bridge);
        var timeState = Activator.CreateInstance(session.GetType().GetField("timeState", All).FieldType); Set(timeState, "Speed", (byte)4); Set(timeState, "LastSpeed", (byte)4); Set(session, "timeState", timeState);
        Func<bool> frozen = delegate { return (bool)Call(session, "CinematicGameplayFrozen", world); };
        visible = true;
        for (int p = 1; p <= 4; p++)
        {
            phase(p); Check(frozen(), "visible phase must freeze: " + p);
            Check((bool)Call(session, "AuthorityFrozen", world), "authority gate must freeze: " + p);
            Check((bool)Call(session, "GameplayCommandsPaused", world), "command gate must freeze: " + p);
            Check((bool)Call(session, "QueueGateFixture", world), "FIFO command dispatch remains frozen for movie phase: " + p);
            Check((byte)Call(bridge, "get_CinematicPresentationSpeed") == 0, "replica effective speed must freeze: " + p);
        }
        Check(caches == 1, "cache once per active movie/world");
        // Exercise the merged eligibility method with the original Ready
        // handshake. Only native visibility and unmanaged caching are stubbed.
        Func<ulong> traffic = delegate { return (ulong)Call(cinematic, "ActiveTrafficMovie"); };
        Set(playback, "Id", 19UL);
        cinematicType.GetField("host", All).SetValue(null, true);
        cinematicType.GetField("allowed", All).SetValue(null, true);
        phase(1);
        Check(traffic() == 0, "full traffic before Ready");
        Set(cinematic, "peerReady", 19UL);
        Check(traffic() == 19, "ready movie selects its own budget");
        Set(playback, "Paused", true); Check(traffic() == 0, "movie pause"); Set(playback, "Paused", false);
        phase(2); Check(traffic() == 0, "held");
        phase(3); Check(traffic() == 19, "credits");
        phase(4); Check(traffic() == 0, "fade resumes original updates");
        phase(1);
        cinematicType.GetField("allowed", All).SetValue(null, false);
        Check(traffic() == 0, "disconnect or transfer");
        cinematicType.GetField("allowed", All).SetValue(null, true);
        Set(playback, "Map", 41); Check(traffic() == 0, "stale map"); Set(playback, "Map", 42);
        Set(cinematic, "retiring", true); Check(traffic() == 0, "retiring"); Set(cinematic, "retiring", false);
        visible = false; Check(traffic() == 0, "dismissed"); visible = true;
        phase(4);
        Check(!(bool)Call(session, "CinematicGameplayFrozen", otherWorld), "unrelated world must stay untouched");
        Check(frozen() && caches == 1, "unrelated world must not invalidate cache");
        phase(0); Check(!frozen(), "Hidden releases overlay"); Check(!(bool)Call(session, "GameplayCommandsPaused", world), "commands resume after Hidden");
        Check((byte)Call(bridge, "get_CinematicPresentationSpeed") == 4 && (byte)Get(bridge, "sessionSpeed") == 4, "original user speed restored");
        phase(1); Check(frozen() && caches == 2, "new movie recaches unmanaged policy");
        visible = false; Check(!frozen(), "native view disappearance releases overlay"); visible = true;
        Set(cinematic, "retiring", true); Check(!frozen(), "retiring world must release"); Set(cinematic, "retiring", false);
        Set(playback, "Map", 41); Check(!frozen(), "old-map playback must not freeze new world"); Set(playback, "Map", 42);
        Set(session, "host", false); Check(!frozen(), "guest must not gain authoritative simulation gate"); Set(session, "host", true);
        Set(session, "<Running>k__BackingField", false); Check(!frozen(), "unstarted session must retain original lifecycle"); Set(session, "<Running>k__BackingField", true);
        Set(session, "nativeMenuExitRequested", true); Check(!frozen(), "native exit must retain original lifecycle"); Set(session, "nativeMenuExitRequested", false);
        Set(timeState, "Speed", (byte)0); Set(session, "timeState", timeState); phase(0);
        Check((bool)Call(session, "GameplayCommandsPaused", world), "manual pause remains after movie");
        Check((bool)Call(session, "AuthorityFrozen", world), "manual pause still freezes native simulation");
        Check(!(bool)Call(session, "QueueGateFixture", world), "manual pause accepts queued player orders immediately");
        Check((byte)Get(Get(session, "timeState"), "LastSpeed") == 4, "last configured room speed is preserved");
        CheckPausedQueue(session, world, timeState, phase);
        var policy = Activator.CreateInstance(adapter.GetType("DnoCoop.GameAdapter.ReplicaGate", true));
        Check(!(bool)Call(policy, "IsAllowed", "Systems.SessionTimeUpdateSystem"), "movie overlay must deny native battlefield clock");
        foreach (string name in new[] { "Systems.GameStateSystems.UIInputHandler", "Systems.GameStateSystems.UIBridge", "Systems.GameStateSystems.UIUpdateHandler", "Systems.GameStateSystems.GameStateUpdateHandler", "Systems.CameraControllerSystem", "Unity.Entities.UpdateWorldTimeSystem" })
            Check((bool)Call(policy, "IsAllowed", name), "presentation and movie UI must remain active: " + name);

        var gateType = adapter.GetType("DnoCoop.GameAdapter.CinematicDiagnostics+EventGate", true); var gate = Activator.CreateInstance(gateType);
        Check((bool)Call(gate, "Admit", "movie", "A", 0d, 10d), "first diagnostic event");
        Check(!(bool)Call(gate, "Admit", "movie", "A", 9d, 10d), "active heartbeat dedup");
        Check((bool)Call(gate, "Admit", "movie", "A", 10d, 10d), "active heartbeat");
        Check((bool)Call(gate, "Admit", "movie", "B", 10.1d, 10d), "phase transition immediate");
        Check(!(bool)Call(gate, "Admit", "movie", "B", 99999d, 0d), "hidden state has no heartbeat");
        var samplerType = adapter.GetType("DnoCoop.GameAdapter.CinematicDiagnostics+StateSampler", true); var sampler = Activator.CreateInstance(samplerType);
        var state = Activator.CreateInstance(samplerType.GetMethod("Inspect").GetParameters()[1].ParameterType); var token = new object();
        Check((bool)Call(sampler, "Inspect", token, state, 0d), "first sample");
        for (int i = 1; i < 100; i++) Check(!(bool)Call(sampler, "Inspect", token, state, i / 100d), "unchanged samples limited before reflection/JSON");
        Check((bool)Call(sampler, "Inspect", token, state, 1d), "one second sample");
        Set(state, "Phase", Enum.ToObject(phaseType, 1)); Check((bool)Call(sampler, "Inspect", token, state, 1.01d), "new phase bypasses sampling delay");
        Set(state, "Instance", (ulong)2); Check((bool)Call(sampler, "Inspect", token, state, 1.02d), "new instance bypasses sampling delay");
        Check((bool)Call(sampler, "Inspect", new object(), state, 1.03d), "new owner bypasses sampling delay");
        for (int i = 0; i < 2048; i++) Call(gate, "Admit", "limit", i.ToString(), (double)i, 0d);
        Check((int)Get(gate, "Count") == 2048 && !(bool)Call(gate, "Admit", "limit", "final", 99999d, 0d), "bounded nonrolling diagnostic log");
        int jit = 0;
        foreach (var type in new[] { cinematicType, bridge.GetType(), session.GetType() }) foreach (var method in type.GetMethods(All).Where(m =>
            new[] { "get_GameplayFrozen", "get_CinematicGameplayFrozen", "get_CinematicPresentationSpeed", "CinematicGameplayFrozen", "GameplayCommandsPaused", "AuthorityFrozen" }.Contains(m.Name)))
        { RuntimeHelpers.PrepareMethod(method.MethodHandle); jit++; }
        Console.WriteLine("PASS cinematic managed fixture: " + assertions + " assertions, " + jit + " gate methods JIT; native visibility/cache substituted only in memory; no Unity/game run.");
    }
    static object Command(Type type, ulong sequence, string operation)
    {
        var command = Activator.CreateInstance(type);
        Set(command, "Epoch", 7u); Set(command, "Sequence", sequence);
        Set(command, "Operation", Enum.Parse(type.GetField("Operation").FieldType, operation));
        if (operation == "Build")
        {
            var build = Activator.CreateInstance(type.GetField("Build").FieldType); Set(build, "ObjectId", 672); Set(command, "Build", build);
        }
        else if (operation == "ManageBuilding")
        {
            var management = Activator.CreateInstance(type.GetField("Management").FieldType);
            Set(management, "Action", Enum.Parse(management.GetType().GetField("Action").FieldType, "GlobalAutoRepair"));
            Set(management, "Value", 1); Set(command, "Management", management);
        }
        else Set(command, "Targets", new ulong[] { 1 });
        return command;
    }
    static void CheckPausedQueue(object session, object world, object timeState, Action<int> phase)
    {
        var core = Get(session, "timeState").GetType().Assembly;
        var commandType = core.GetType("DnoCoop.Core.CommandEnvelope", true);
        var resultType = core.GetType("DnoCoop.Core.CommandResult", true);
        var sequencer = Activator.CreateInstance(core.GetType("DnoCoop.Core.CommandSequencer", true), new object[] { 7u, 6 });
        var execute = sequencer.GetType().GetMethod("Execute");
        var parameter = Expression.Parameter(commandType, "command");
        var commit = Expression.Lambda(typeof(Func<,>).MakeGenericType(commandType, resultType),
            Expression.Convert(Expression.Call(typeof(TestCinematicFix).GetMethod("RecordCommand"), Expression.Convert(parameter, typeof(object))), resultType), parameter).Compile();
        var queue = new Queue<Tuple<byte, object>>(); var results = new List<object>();
        var first = Command(commandType, 1, "Build");
        queue.Enqueue(Tuple.Create((byte)0, first));
        queue.Enqueue(Tuple.Create((byte)1, Command(commandType, 1, "ManageBuilding")));
        queue.Enqueue(Tuple.Create((byte)0, Command(commandType, 2, "Stop")));
        queue.Enqueue(Tuple.Create((byte)5, Command(commandType, 1, "Build")));
        Action drain = delegate {
            while (!(bool)Call(session, "QueueGateFixture", world) && queue.Count > 0)
            {
                var entry = queue.Dequeue();
                results.Add(execute.Invoke(sequencer, new object[] { entry.Item1, entry.Item2, commit }));
            }
        };
        drain();
        Check(queue.Count == 0 && committedCommands.Count == 4, "manual pause commits all queued host and guest orders");
        Check(committedCommands.SequenceEqual(new[] { "Build:1", "ManageBuilding:1", "Stop:2", "Build:1" }), "paused mixed orders preserve FIFO across players");
        Check(results.Select(r => (ulong)Get(r, "HostOrder")).SequenceEqual(new ulong[] { 1, 2, 3, 4 }), "original sequencer assigns continuous host order during pause");
        Check(results.All(r => Get(r, "Code").ToString() == "Committed"), "original command validation and sequencer accepted fixture orders");
        Check((byte)Get(Get(session, "timeState"), "Speed") == 0 && (bool)Call(session, "AuthorityFrozen", world), "accepting orders does not resume the battlefield clock");
        phase(1);
        queue.Enqueue(Tuple.Create((byte)1, Command(commandType, 2, "Build")));
        queue.Enqueue(Tuple.Create((byte)0, Command(commandType, 3, "ManageBuilding")));
        drain();
        Check(queue.Count == 2 && committedCommands.Count == 4, "movie keeps pending orders without executing them");
        phase(0); drain();
        Check(queue.Count == 0 && committedCommands.Count == 6 && (byte)Get(Get(session, "timeState"), "Speed") == 0, "movie exit releases FIFO while room remains manually paused");
        Set(timeState, "Speed", (byte)4); Set(session, "timeState", timeState); drain();
        Check(committedCommands.Count == 6, "resuming time cannot replay already committed paused orders");
        var duplicate = execute.Invoke(sequencer, new object[] { (byte)0, first, commit });
        Check(committedCommands.Count == 6 && (ulong)Get(duplicate, "HostOrder") == 1, "duplicate request returns original result without applying it twice");
    }
}

public class CinematicJit : MarshalByRefObject
{
    public void Run(string[] directories)
    {
        AppDomain.CurrentDomain.AssemblyResolve += delegate(object sender, ResolveEventArgs e) {
            foreach (var d in directories) { var file = Path.Combine(d, new AssemblyName(e.Name).Name + ".dll"); if (File.Exists(file)) return Assembly.LoadFrom(file); } return null;
        };
        var adapter = Assembly.LoadFrom(Path.GetFullPath(Path.Combine(directories[0], "DnoCoop.GameAdapter.dll")));
        var runtime = Assembly.LoadFrom(Path.GetFullPath(Path.Combine(directories[1], "DnoCoop.Runtime.dll")));
        var methods = new List<MethodBase>();
        foreach (var assembly in new[] { adapter, runtime }) foreach (var type in assembly.GetTypes().Where(t =>
            t.FullName.StartsWith("DnoCoop.GameAdapter.CinematicDiagnostics") || new[] { "CinematicWorld", "NetworkWorld", "NetworkSession", "Plugin" }.Contains(t.Name)))
        {
            bool helper = type.FullName.StartsWith("DnoCoop.GameAdapter.CinematicDiagnostics");
            methods.AddRange(type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly).Where(m => helper ||
                new[] { "BeforeCreate", "BeforeShow", "AfterShow", "CaptureNative", "Apply", "get_GameplayFrozen", "get_CinematicGameplayFrozen", "get_CinematicPresentationSpeed", "CinematicGameplayFrozen", "GameplayCommandsPaused", "AuthorityFrozen", "CinematicFrame", "CinematicError", "Boundary", "Render" }.Contains(m.Name)));
            if (helper) methods.AddRange(type.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance));
        }
        int jit = 0, unity = 0;
        foreach (var method in methods)
        {
            try { RuntimeHelpers.PrepareMethod(method.MethodHandle); jit++; }
            catch (System.Security.SecurityException e) { if (!e.Message.Contains("ECall")) throw; unity++; }
        }
        Console.WriteLine("PASS original cinematic output JIT: " + jit + " methods; " + unity + " native Unity ECall boundaries require game runtime. No methods executed.");
    }
}
