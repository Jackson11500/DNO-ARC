using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Serialization;
using DnoCoop.Core;
using Newtonsoft.Json.Linq;

class TestStartSettingsAudit
{
    static int checks;
    static Type audit;
    static string fixtures;
    const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    sealed class State { public LobbySelection Selection { get; set; } }
    sealed class Lobby { public State State { get; set; } public string Token = "PRIVATE-LOBBY-TOKEN"; }
    sealed class Plugin
    {
        public bool interactiveHost = true;
        public LobbySelection interactiveSelection;
        public Lobby lobby;
        public string lobbyToken = "PRIVATE-ROOM-CREDENTIAL";
        public string password = "PRIVATE-PASSWORD";
    }
    static void Check(bool ok, string message) { if (!ok) throw new Exception(message); checks++; }
    static void Set(string name, object value) { audit.GetField(name, All).SetValue(null, value); }
    static object Get(string name) { return audit.GetField(name, All).GetValue(null); }
    static void Invoke(string name, params object[] values) { audit.GetMethod(name, All).Invoke(null, values); }
    static string Reset(string name, bool create = true)
    {
        string dir = Path.Combine(fixtures, name + "-" + Guid.NewGuid().ToString("N"));
        if (create) Directory.CreateDirectory(dir);
        Environment.SetEnvironmentVariable("DNO_COOP_DIAGNOSTICS_ROOT", dir);
        Set("count", 0); Set("disabled", false); Set("waitingForCapture", false); Set("epoch", (uint)0);
        return Path.Combine(dir, "start-settings.jsonl");
    }
    static Plugin Selected()
    {
        var selected = new LobbySelection { Revision = 7, Epoch = 19, Map = -226492927, Difficulty = 5,
            Kind = LobbyEntryKind.Map, Options = new GameStartOptions { Seed = 12345, Perks = new[] { 9, 16, 26 } } };
        return new Plugin { interactiveSelection = selected, lobby = new Lobby { State = new State { Selection = selected } } };
    }
    static JObject Read(string path, int line = 0) { return JObject.Parse(File.ReadAllLines(path)[line]); }
    static object Blank(Type type) { return type.IsValueType ? Activator.CreateInstance(type) : FormatterServices.GetUninitializedObject(type); }
    static object NativeFixture()
    {
        // Plain field fixtures: no ScriptableObject.CreateInstance, Unity constructor,
        // world, EntityManager or game initialization is invoked.
        object settings = Blank(audit.GetMethod("Native").GetParameters()[0].ParameterType);
        var missionField = settings.GetType().GetField("missionConfiguration");
        object mission = Blank(missionField.FieldType);
        var difficultiesField = mission.GetType().GetField("difficulties");
        object difficulty = Blank(difficultiesField.FieldType.GetElementType());
        var generatorField = difficulty.GetType().GetField("mapGenerator");
        object generator = Blank(generatorField.FieldType);
        var dataField = generator.GetType().GetField("data");
        object data = Blank(dataField.FieldType);
        data.GetType().GetField("seedOverride").SetValue(data, 777);
        dataField.SetValue(generator, data); generatorField.SetValue(difficulty, generator);
        difficulty.GetType().GetField("difficultyName").SetValue(difficulty, "native_test_difficulty");
        Array levels = Array.CreateInstance(difficulty.GetType(), 2); levels.SetValue(difficulty, 1);
        difficultiesField.SetValue(mission, levels);
        mission.GetType().GetField("missionId").SetValue(mission, -226492927);
        mission.GetType().GetField("orderOfDifficulties").SetValue(mission, new[] { 1, 0 });
        missionField.SetValue(settings, mission);
        settings.GetType().GetField("difficultyIndex").SetValue(settings, 1);
        settings.GetType().GetField("activePerks").SetValue(settings, new[] { 9, 16, 26 });
        settings.GetType().GetField("isNewGame").SetValue(settings, true);
        return settings;
    }
    static void Keys(JObject record, params string[] names)
    { Check(record.Properties().Select(p => p.Name).OrderBy(x => x).SequenceEqual(names.OrderBy(x => x)), "exact record whitelist"); }
    static void Run(string[] args)
    {
        fixtures = args[1]; Directory.CreateDirectory(fixtures);
        var adapter = Assembly.LoadFrom(Path.Combine(args[0], "DnoCoop.GameAdapter.dll"));
        audit = adapter.GetType("DnoCoop.GameAdapter.StartSettingsAudit", true);
        string path = Reset("selection"); var p = Selected();
        Invoke("Selection", p, "mapSelectionResult");
        var record = Read(path);
        Keys(record, "host", "revision", "map", "difficultyIndex", "kind", "options", "stage", "utc", "epoch");
        Check((uint)record["epoch"] == 19 && (uint)record["revision"] == 7 && (int)record["difficultyIndex"] == 5, "selected identity retained");
        Check((int)record["options"]["Seed"] == 12345 && record["options"]["Perks"].Values<int>().SequenceEqual(new[] { 9, 16, 26 }), "options recorded");
        string first = File.ReadAllText(path);
        Check(!first.Contains("PRIVATE-") && !first.Contains("lobbyToken") && !first.Contains("password"), "plugin/lobby credentials never serialized");
        p.interactiveSelection.Options.Seed = 54321; p.interactiveSelection.Options.Perks[0] = 10;
        Check(File.ReadAllText(path) == first, "later option mutation cannot change a recorded snapshot");
        Invoke("Selection", p, "optionsSelectionResult");
        Check((int)Read(path, 1)["options"]["Seed"] == 54321, "later selection has its own snapshot");
        Check(p.interactiveSelection.Options.Seed == 54321 && p.interactiveSelection.Options.Perks[0] == 10, "audit leaves options untouched");
        p.interactiveHost = false; Invoke("Selection", p, "optionsSelectionResult");
        Check(File.ReadAllLines(path).Length == 2, "guest selection callbacks do not duplicate host decisions");
        Set("waitingForCapture", true); Invoke("Selection", p, "start");
        Check(File.ReadAllLines(path).Length == 3 && !(bool)Get("waitingForCapture") && !(bool)Read(path, 2)["host"], "guest start records selection and resets stale capture");
        Invoke("Selection", new object(), "start"); Invoke("Selection", null, "start");
        Check(File.ReadAllLines(path).Length == 3, "optional reflection failure and null plugin are harmless");

        path = Reset("count"); p = Selected();
        for (int i = 0; i < 300; i++) Invoke("Selection", p, "start");
        Check(File.ReadAllLines(path).Length == 256 && (int)Get("count") == 256, "hard 256 record limit");
        path = Reset("bytes");
        using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write)) file.SetLength(2097152);
        Invoke("Selection", p, "start");
        Check(new FileInfo(path).Length == 2097152 && (int)Get("count") == 0, "existing 2 MiB log cannot grow");
        path = Reset("near-bytes");
        using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write)) file.SetLength(2097151);
        Invoke("Selection", p, "start");
        Check(new FileInfo(path).Length == 2097151 && (int)Get("count") == 0, "whole UTF-8 record must fit byte budget");
        path = Reset("absent", false); Invoke("Selection", p, "start");
        Check(!Directory.Exists(Path.GetDirectoryName(path)) && !(bool)Get("disabled"), "missing diagnostic directory is not created and does not affect caller");
        path = Reset("locked");
        using (var locked = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None)) Invoke("Selection", p, "start");
        Check((bool)Get("disabled") && new FileInfo(path).Length == 0, "I/O failure disables only diagnostics");
        Invoke("Selection", p, "start"); Check(new FileInfo(path).Length == 0, "disabled diagnostics remain inert");

        path = Reset("native");
        object settings = NativeFixture(); Invoke("Native", settings);
        record = Read(path);
        Keys(record, "map", "difficultyIndex", "difficultyNameKey", "difficultyOrder", "seedOverride", "activePerks", "endlessGrowth", "isNewGame", "stage", "utc", "epoch");
        Check((string)record["difficultyNameKey"] == "native_test_difficulty" && record["difficultyOrder"].Values<int>().SequenceEqual(new[] { 1, 0 }), "actual native name and order retained independently of array index");
        Check((int)record["difficultyIndex"] == 1 && (int)record["seedOverride"] == 777 && (bool)Get("waitingForCapture"), "native settings record arms first capture");
        Check((int)settings.GetType().GetField("difficultyIndex").GetValue(settings) == 1, "native logging leaves settings untouched");
        Invoke("Native", new object[] { null });
        Check(File.ReadAllLines(path).Length == 1, "null native diagnostic input does not escape");

        path = Reset("capture");
        var containerType = audit.GetMethod("Captured").GetParameters()[0].ParameterType;
        object payload = FormatterServices.GetUninitializedObject(containerType);
        foreach (var pair in new Dictionary<string, object> { { "missionIndex", -226492927 }, { "difficultyIndex", 5 }, { "mapSeed", 12345 }, { "activePerks", new[] { 9, 16, 26 } } })
            containerType.GetField(pair.Key, All).SetValue(payload, pair.Value);
        Invoke("Captured", payload); Check(!File.Exists(path), "ordinary saves without a new start are not logged");
        Invoke("Native", settings); Set("epoch", (uint)19);
        Invoke("Captured", payload); Invoke("Captured", payload);
        Check(File.ReadAllLines(path).Length == 2 && !(bool)Get("waitingForCapture"), "only first bootstrap is recorded per new start");
        record = Read(path, 1);
        Keys(record, "map", "difficultyIndex", "mapSeed", "activePerks", "freeBuildings", "endlessGrowth", "sandbox", "stage", "utc", "epoch");
        Check((int)record["mapSeed"] == 12345 && record["activePerks"].Values<int>().SequenceEqual(new[] { 9, 16, 26 }), "captured native payload values retained");
        Check((int)containerType.GetField("mapSeed", All).GetValue(payload) == 12345, "capture audit does not mutate save payload");
        Set("waitingForCapture", true); Invoke("Captured", new object[] { null });
        Check(!(bool)Get("waitingForCapture") && File.ReadAllLines(path).Length == 2, "bad optional capture cannot repeat or escape");

        int compiled = 0, unity = 0;
        foreach (string entry in new[] { "DnoCoop.GameAdapter:NativeStartConfiguration:Begin", "DnoCoop.GameAdapter:BootstrapWorkflow:CaptureToFile",
            "DnoCoop.Runtime:Plugin:SelectLobbyMap", "DnoCoop.Runtime:Plugin:SelectStartOptions", "DnoCoop.Runtime:Plugin:StartInteractiveWorld" })
        {
            string[] part = entry.Split(':');
            var asm = Assembly.LoadFrom(Path.Combine(args[0], part[0] + ".dll"));
            var method = asm.GetType(part[0] + "." + part[1], true).GetMethod(part[2], All);
            try { RuntimeHelpers.PrepareMethod(method.MethodHandle); compiled++; }
            catch (System.Security.SecurityException e) { if (!e.Message.Contains("ECall")) throw; unity++; Console.WriteLine("UNITY RUNTIME REQUIRED, not validated/executed: " + entry); }
        }
        Check(compiled + unity == 5, "all five modified final methods attempted");
        Console.WriteLine("PASS StartSettingsAudit: " + checks + " managed checks; " + compiled + " final methods JIT-validated; " + unity + " require Unity runtime. Game not executed.");
    }
    public static void Main(string[] args)
    {
        string previous = Environment.GetEnvironmentVariable("DNO_COOP_DIAGNOSTICS_ROOT");
        try
        {
            if (args.Length < 2) throw new ArgumentException("patched directory, fixture directory, dependency directories...");
            AppDomain.CurrentDomain.AssemblyResolve += delegate(object sender, ResolveEventArgs e) {
                foreach (string dir in args) { string file = Path.Combine(dir, new AssemblyName(e.Name).Name + ".dll"); if (File.Exists(file)) return Assembly.LoadFrom(file); }
                return null;
            };
            Run(args);
        }
        catch (Exception error) { Console.WriteLine(error); Environment.ExitCode = 1; }
        finally { Environment.SetEnvironmentVariable("DNO_COOP_DIAGNOSTICS_ROOT", previous); }
    }
}
