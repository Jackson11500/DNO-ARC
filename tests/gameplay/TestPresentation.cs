using System;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Linq;
using System.Collections.Generic;
using DnoCoop.Core;
using DnoCoop.GameAdapter;

class TestPresentation
{
    static int passed;
    static void Check(bool condition, string message) { if (!condition) throw new Exception(message); passed++; }
    static void Main(string[] args)
    {
        AppDomain.CurrentDomain.AssemblyResolve += (s, e) => { foreach (string dir in args) { string path = Path.Combine(dir, new AssemblyName(e.Name).Name + ".dll"); if (File.Exists(path)) return Assembly.LoadFrom(path); } return null; };
        try { Run(args); } catch (Exception e) { Console.WriteLine(e); Environment.ExitCode = 1; }
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Run(string[] args)
    {
        Check(LocalPresentation.OrderIds(new[] { -8, 90, 4 }, new[] { new int[0], new[] { 4 }, new[] { -8 } }).SequenceEqual(new[] { 90, 4, -8 }), "Chronology must not follow signed IDs");
        Check(LocalPresentation.OrderIds(new[] { 1, 4, 3, 2 }, new[] { new[] { 3, 2 }, new int[0], new[] { 4 }, new[] { 4 } }).SequenceEqual(new[] { 1, 3, 2, 4 }), "Branch/join chronology");
        Check(LocalPresentation.OrderIds(new[] { 8, 2 }, new[] { new[] { 2, 999 }, new[] { 8 } }).SequenceEqual(new[] { 8, 2 }), "Cycle fallback must retain maps");
        Check(LocalPresentation.OrderIds(new int[0], new int[0][]).Length == 0, "Empty catalog");
        var entries = new[] {
            new CooperativeMapEntry { Id = -8, Mode = "Campaign", CampaignCurrent = true, CampaignAvailable = true },
            new CooperativeMapEntry { Id = 77, Mode = "Sandbox", CampaignAvailable = true },
            new CooperativeMapEntry { Id = 90, Mode = "Campaign" },
            new CooperativeMapEntry { Id = 99, Mode = "Campaign" },
            new CooperativeMapEntry { Id = 44, Mode = "Campaign", Title = "DLC" }
        };
        var sorted = LocalPresentation.OrderEntries(entries, new Dictionary<int, int> { { 90, 0 }, { -8, 1 }, { 44, 2 } });
        Check(sorted.Select(e => e.Id).SequenceEqual(new[] { 90, -8, 44, 77, 99 }), "Base/DLC order and stable fallback");
        Check(LocalPresentation.KeepMapOrder(LocalPresentation.KeepMapOrder(sorted, e => e.CampaignCurrent), e => e.CampaignAvailable).SequenceEqual(sorted), "Badges must not override chronology");
        Check(entries[0].CampaignCurrent && entries[0].CampaignAvailable && !entries[2].CampaignAvailable, "Display sort must preserve status flags");
        Check(LocalPresentation.KeepMapOrder(sorted.Where(e => e.Mode == "Campaign"), e => e.CampaignCurrent).Select(e => e.Id).SequenceEqual(new[] { 90, -8, 44, 99 }), "Filter preserves chronology");
        Check(LocalPresentation.CursorKind(Operation.Move) == 1 && LocalPresentation.CursorKind(Operation.Patrol) == 1 && LocalPresentation.CursorKind(Operation.AttackMove) == 2, "Movement cursor selection");
        Check(Enum.GetValues(typeof(Operation)).Cast<Operation>().Where(o => o != Operation.Move && o != Operation.Patrol && o != Operation.AttackMove).All(o => LocalPresentation.CursorKind(o) == 0), "No spurious cursor on other commands");
        var fog = typeof(LocalPresentation).GetMethod("FogUpdate");
        Check((bool)fog.Invoke(null, new object[] { true, null }), "Host must keep native fog update");
        Check(!(bool)fog.Invoke(null, new object[] { false, null }), "Replica must not fall back to native fog simulation");
        var allowed = new HashSet<string>(StringComparer.Ordinal) { "Components.Commands.CameraMoveCommandData" };
        foreach (bool replica in new[] { false, true })
        {
            Check(LocalPresentation.AllowNativeCommand(allowed, "Components.Commands.CameraMoveCommandData", replica), "Existing local command retained");
            Check(LocalPresentation.AllowNativeCommand(allowed, "Components.RawComponents.UIComponents.UIBridgeCommandShowGridButtonPress", replica), "Native grid press feedback");
            foreach (string order in new[] { "UnitSwitchStateCommand", "UnitMoveAttackCommand", "UnitAttackCommand", "UnitAttackPointCommand" })
                Check(!LocalPresentation.AllowNativeCommand(allowed, "Components.Commands.UnitCommands." + order, replica), "Combat stays authoritative: " + order);
            Check(LocalPresentation.AllowNativeCommand(allowed, "Components.RawComponents.UIComponents.UIBridgeCommandDisbandButtonHold", replica), "Hold-to-confirm UI works for host and replica");
            foreach (string name in new[] { "ClickUIIndicatorLeftCommand", "ClickUIIndicatorRightCommand" })
                Check(LocalPresentation.AllowNativeCommand(allowed, "Components.Commands." + name, replica) == !replica, "Native HUD only on host; replica uses snapshot: " + name);
            foreach (string name in new[] { "Components.Commands.BuildingDestroyCommand", "Components.Commands.UnitCommands.UnitDismissCommand",
                "Components.RawComponents.UIComponents.UIBridgeCommandCopyBuildingForConstructionCommand", "UnknownCommand" })
                Check(!LocalPresentation.AllowNativeCommand(allowed, name, replica), "Native gameplay/copy remains blocked: " + name);
        }
        Check(allowed.Count == 1, "Whitelist not mutated by UI exceptions");
        Console.WriteLine("PASS " + passed + " presentation behavior assertions.");
        int jit = 0, unity = 0;
        var methods = typeof(LocalPresentation).GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly).ToList();
        methods.Add(typeof(NetworkWorld).GetMethod("CaptureInput", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic));
        methods.Add(typeof(ReplicaGate).GetMethod("FilterInput", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic));
        var runtime = Assembly.LoadFrom(Path.Combine(args[0], "DnoCoop.Runtime.dll"));
        methods.Add(runtime.GetType("DnoCoop.Runtime.Plugin").GetMethod("ReplicaFogPrefix", BindingFlags.Static | BindingFlags.NonPublic));
        foreach (var m in methods)
        {
            try { RuntimeHelpers.PrepareMethod(m.MethodHandle); jit++; }
            catch (System.Security.SecurityException e) { if (!e.Message.Contains("ECall")) throw; unity++; Console.WriteLine("UNITY RUNTIME REQUIRED: " + m.Name); }
        }
        Console.WriteLine("PASS " + jit + " presentation methods JIT; " + unity + " require actual Unity runtime (not validated here).");
    }
}
