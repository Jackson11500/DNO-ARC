using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Serialization;
using DnoCoop.Core;
using DnoCoop.Transport;
using DnoCoop.Runtime;
using DnoCoop.GameAdapter;
class TestLobbyEditing
{
    static int checks;
    static void Check(bool b, string n) { if (!b) throw new Exception(n); checks++; }
    static void Main(string[] args)
    {
        AppDomain.CurrentDomain.AssemblyResolve += (s, e) => { foreach (var dir in args) { var p = Path.Combine(dir, new AssemblyName(e.Name).Name + ".dll"); if (File.Exists(p)) return Assembly.LoadFrom(p); } return null; };
        try { Run(); } catch (Exception e) { Console.WriteLine(e); Environment.ExitCode = 1; }
    }
    class PluginFixture
    {
        private LobbyConnection lobby;
        private bool interactiveHost;
        private bool interactiveActive;
        public int Commits;
        public int MapCalls, MapDifficulty;
        public PluginFixture(LobbyConnection c, bool host = true, bool active = false) { lobby = c; interactiveHost = host; interactiveActive = active; }
        private void SelectStartOptions(GameStartOptions o) { Commits++; }
        private void SelectLobbyMap(CooperativeMapEntry map, int difficulty) { MapCalls++; MapDifficulty = difficulty; }
    }
    static void Reject(Action action, string message)
    {
        bool rejected = false; try { action(); } catch (InvalidOperationException) { rejected = true; } catch (InvalidDataException) { rejected = true; }
        Check(rejected, message);
    }
    static void CheckMapPreservation()
    {
        var original = new GameStartOptions { Seed = 12345, Perks = new[] { 12, 15 }, EndlessHealth = EndlessHealthRule.Fixed };
        var selection = new LobbySelection { Revision = 9, Epoch = 88, Map = 20, Difficulty = 5, Kind = LobbyEntryKind.Map, Options = original };
        var map = new CooperativeMapEntry { Id = 20, CampaignAvailable = true, Difficulties = 6,
            DefaultOptions = Enumerable.Range(0, 6).Select(i => new GameStartOptions { EndlessHealth = EndlessHealthRule.Growing }).ToArray(),
            HasWaves = new[] { true, true, true, true, true, true } };
        for (int difficulty = 0; difficulty < 6; difficulty++)
        {
            var preserved = LobbyEditingRuntime.OptionsForMap(selection, map, difficulty);
            Check(preserved.Same(original), "same map retains seed/perks/endless rules at difficulty " + difficulty);
            preserved.Perks[0] = 999; Check(original.Perks[0] == 12, "preserved options are deep frozen");
        }
        var other = new CooperativeMapEntry { Id = 21, CampaignAvailable = true, Difficulties = 1, DefaultOptions = new[] { new GameStartOptions { Seed = 998 } } };
        Check(LobbyEditingRuntime.OptionsForMap(selection, other, 0).Seed == 998 && LobbyEditingRuntime.OptionsForMap(selection, other, 0).Perks.Length == 0, "different map uses its own defaults");
        var saved = selection.Freeze(); saved.Kind = LobbyEntryKind.Checkpoint; saved.CheckpointHash = new string('A', 64);
        Check(LobbyEditingRuntime.OptionsForMap(saved, map, 1).Same(map.DefaultOptions[1]), "checkpoint is not treated as the active new-map selection");
        map.HasWaves[0] = false;
        var growing = selection.Freeze(); growing.Options.EndlessHealth = EndlessHealthRule.Growing;
        Reject(() => LobbyEditingRuntime.OptionsForMap(growing, map, 0), "incompatible growing rule rejected instead of resetting options");
        Check(growing.Options.EndlessHealth == EndlessHealthRule.Growing && growing.Options.Perks.SequenceEqual(original.Perks), "rejected difficulty preserves previous options");
        Reject(() => LobbyEditingRuntime.OptionsForMap(selection, map, 6), "out-of-range difficulty rejected");
        var invalid = selection.Freeze(); invalid.Options.Perks = new[] { 12, 12 };
        Reject(() => LobbyEditingRuntime.OptionsForMap(invalid, map, 1), "invalid options rejected instead of silently replaced");
        var sandboxMap = new CooperativeMapEntry { Id = 31, CampaignAvailable = true, Difficulties = 2,
            DefaultOptions = new[] { new GameStartOptions { Sandbox = new SandboxStartOptions() }, new GameStartOptions { Sandbox = new SandboxStartOptions() } } };
        var sandboxSelection = new LobbySelection { Revision = 1, Epoch = 1, Kind = LobbyEntryKind.Map, Map = 31, Options = new GameStartOptions { Seed = 17, Sandbox = new SandboxStartOptions { People = 55, Wood = 900 } } };
        Check(LobbyEditingRuntime.OptionsForMap(sandboxSelection, sandboxMap, 0).Same(sandboxSelection.Options), "current sandbox preserves its settings");
        Reject(() => LobbyEditingRuntime.OptionsForMap(sandboxSelection, sandboxMap, 1), "sandbox difficulty restriction retained");

        var state = new LobbyState(true, new string('C', 64)); state.Hello(new string('C', 64)); state.Select(selection); state.SetReady(selection.Revision, true);
        var connection = (LobbyConnection)FormatterServices.GetUninitializedObject(typeof(LobbyConnection));
        typeof(LobbyConnection).GetField("<State>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(connection, state);
        var host = new PluginFixture(connection);
        Check(LobbyEditingRuntime.SelectMap(host, map, 5), "host repeated difficulty consumed as no-op");
        Check(state.Ready && state.Selection.Same(selection), "host no-op preserves readiness/revision/epoch/options");
        LobbyEditingRuntime.SelectMapEntry(host, map);
        Check(host.MapCalls == 1 && host.MapDifficulty == 5 && state.Selection.Same(selection), "current map entry retains selected difficulty and options");
        LobbyEditingRuntime.SelectMapEntry(host, other); Check(host.MapDifficulty == 0, "different map entry starts at default difficulty");
        var guest = new PluginFixture(connection, false);
        typeof(LobbyEditingRuntime).GetField("rendered", BindingFlags.NonPublic | BindingFlags.Static).SetValue(null, selection.Freeze());
        Check(LobbyEditingRuntime.SelectMap(guest, map, 5) && state.Ready && state.Selection.Same(selection), "guest repeated difficulty does not send or clear readiness");
        Reject(() => LobbyEditingRuntime.SelectMap(new PluginFixture(connection, true, true), map, 5), "active session cannot use no-op to bypass guard");
        state.Start(selection.Revision);
        Reject(() => LobbyEditingRuntime.SelectMap(host, map, 5), "started lobby cannot use no-op to bypass guard");
        state.Handoff(selection.Revision);
        Reject(() => LobbyEditingRuntime.SelectMap(guest, map, 5), "handed-off lobby cannot use no-op to bypass guard");
        typeof(LobbyEditingRuntime).GetField("rendered", BindingFlags.NonPublic | BindingFlags.Static).SetValue(null, null);

        // Shared selection must retain all values through the actual protocol,
        // not merely produce the right UI labels.
        var wire = LobbyWire.Decode(LobbyWire.Encode(new LobbyPacket { Kind = LobbyMessage.Selection, Selection = selection }));
        Check(wire.Selection.Same(selection), "difficulty, seed, perks and endless rules survive shared selection wire");
    }
    [MethodImpl(MethodImplOptions.NoInlining)] static void Run()
    {
        var selection = new LobbySelection { Revision = 7, Epoch = 13056, Map = 0, Kind = LobbyEntryKind.Map };
        foreach (byte kind in new[] { LobbyEditWire.Map, LobbyEditWire.Options, LobbyEditWire.Result })
        {
            var m = new LobbyEditWire.Message { Kind = kind, Id = 1, Revision = 7, Epoch = 13056, MapId = 20, Difficulty = 2, Selection = selection, Code = 0 };
            var b = LobbyEditWire.Encode(m); LobbyEditWire.Message parsed;
            Check(b.Length <= 800 && b[6] == 93, "bounded envelope, distinct party discriminator");
            Check(LobbyEditWire.Decode(b, out parsed) && parsed.Kind == kind && parsed.Id == 1, "wire roundtrip");
            for (int i = 0; i < b.Length; i++) Check(!LobbyEditWire.Decode(b.Take(i).ToArray(), out parsed), "reject truncation");
            Check(!LobbyEditWire.Decode(b.Concat(new byte[] { 0 }).ToArray(), out parsed), "trailing bytes rejected");
            foreach (int offset in new[] { 0, 1, 2, 3, 4, 5, 6, 7 }) { var bad = (byte[])b.Clone(); bad[offset] = 255; Check(!LobbyEditWire.Decode(bad, out parsed), "bad header rejected"); }
        }
        LobbyEditWire.Message ignored;
        Check(!LobbyEditWire.Decode(new byte[801], out ignored), "oversize rejected");
        var copied = selection.Freeze(); Check(LobbyEditWire.SameBase(selection, copied), "same metadata");
        copied.Options.Seed = 12; Check(LobbyEditWire.SameBase(selection, copied), "options editable within same base");
        copied.Map++; Check(!LobbyEditWire.SameBase(selection, copied), "wrong map cannot masquerade as option edit"); copied = selection.Freeze();
        copied.Epoch++; Check(!LobbyEditWire.SameBase(selection, copied), "old epoch rejected"); copied = selection.Freeze();
        copied.Revision++; Check(!LobbyEditWire.SameBase(selection, copied), "old revision rejected");
        var c = (LobbyConnection)FormatterServices.GetUninitializedObject(typeof(LobbyConnection));
        var state = new LobbyState(true, new string('C', 64)); state.Select(selection);
        typeof(LobbyConnection).GetField("<State>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(c, state);
        var fixture = new PluginFixture(c);
        LobbyEditingRuntime.CommitOptions(fixture, new GameStartOptions(), selection); Check(fixture.Commits == 1, "rendered host callback accepted");
        var next = selection.Freeze(); next.Revision++; next.Epoch++; state.Select(next);
        bool stale = false; try { LobbyEditingRuntime.CommitOptions(fixture, new GameStartOptions(), selection); } catch (InvalidOperationException) { stale = true; }
        Check(stale && fixture.Commits == 1, "stale rendered callback cannot overwrite newer selection");
        CheckMapPreservation();
        int jit = 0, unity = 0;
        foreach (var t in new[] { typeof(LobbyEditWire), typeof(LobbyEditingTransport), typeof(LobbyEditingRuntime) }.SelectMany(Types))
            foreach (var method in t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly))
                try { RuntimeHelpers.PrepareMethod(method.MethodHandle); jit++; }
                catch (System.Security.SecurityException e) { if (!e.Message.Contains("ECall")) throw; unity++; }
        Console.WriteLine("PASS " + checks + " lobby editing assertions; " + jit + " JIT; " + unity + " require Unity runtime.");
    }
    static System.Collections.Generic.IEnumerable<Type> Types(Type t) { yield return t; foreach (var n in t.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic)) foreach (var x in Types(n)) yield return x; }
}
