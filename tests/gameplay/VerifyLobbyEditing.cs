using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using Mono.Cecil;
using Mono.Cecil.Cil;
class VerifyLobbyEditing
{
    static IEnumerable<TypeDefinition> Types(TypeDefinition t) { yield return t; foreach (var n in t.NestedTypes) foreach (var x in Types(n)) yield return x; }
    static string Body(MethodDefinition m)
    {
        if (!m.HasBody) return ""; var list = m.Body.Instructions;
        return String.Join("\n", list.Select(i => { string op = i.OpCode.Name; if (i.OpCode.OperandType == OperandType.ShortInlineBrTarget) op = op.Substring(0, op.Length - 2); object a = i.Operand; if (a is Instruction) a = list.IndexOf((Instruction)a); if (a is Instruction[]) a = String.Join(",", ((Instruction[])a).Select(x => list.IndexOf(x))); return op + " " + a; }));
    }
    static bool Calls(MethodDefinition m, string t, string n) { return m.HasBody && m.Body.Instructions.Any(i => i.Operand is MethodReference && ((MethodReference)i.Operand).DeclaringType.Name == t && ((MethodReference)i.Operand).Name == n); }
    static void Check(bool b, string n) { if (!b) throw new Exception(n); }
    static void Main(string[] args) { try { Run(args); } catch (Exception e) { Console.WriteLine(e); Environment.ExitCode = 1; } }
    // old transport file, old runtime file, output directory, dependency dirs...
    static void Run(string[] args)
    {
        var resolver = new DefaultAssemblyResolver(); resolver.AddSearchDirectory(args[2]);
        foreach (var p in args.Skip(3)) resolver.AddSearchDirectory(p);
        // Prefer the downstream adapter that includes MovieGallery over the
        // earlier lobby-difficulty sibling of the original runtime.
        resolver.AddSearchDirectory(Path.GetDirectoryName(args[1])); resolver.AddSearchDirectory(Path.GetDirectoryName(args[0]));
        var rp = new ReaderParameters { AssemblyResolver = resolver }; int changed = 0, cas = 0, entries = 0, refs = 0;
        var expected = new HashSet<string> { "LobbyConnection.Receive", "LobbyConnection.Dispose", "LobbyConnection.Detach", "LobbyConnection.PartyLeft", "UdpTransport.Deliver", "UdpTransport.Dispose", "Plugin.Update", "Plugin.ResetLobby", "Plugin.OnDestroy", "Plugin.SelectLobbyMap", "Plugin.SelectStartOptions", "Plugin.DrawNativeLobby" };
        expected.Add("Plugin.PrepareInteractiveRole");
        foreach (var pair in new[] { new[] { args[0], "DnoCoop.Transport.dll" }, new[] { args[1], "DnoCoop.Runtime.dll" } })
        {
            var old = AssemblyDefinition.ReadAssembly(pair[0], rp); var current = AssemblyDefinition.ReadAssembly(Path.Combine(args[2], pair[1]), rp);
            var all = current.MainModule.Types.SelectMany(Types).SelectMany(t => t.Methods).ToArray(); var added = new HashSet<MethodDefinition>(all);
            foreach (var m in old.MainModule.Types.SelectMany(Types).SelectMany(t => t.Methods))
            {
                var n = all.Single(x => x.FullName == m.FullName);
                if (Body(m) == Body(n)) { added.Remove(n); continue; }
                string key = m.DeclaringType.Name + "." + m.Name;
                if (Calls(m, "Plugin", "SelectStartOptions") && Calls(n, "LobbyEditingRuntime", "CommitOptions")) cas++;
                else if (Calls(m, "Plugin", "SelectLobbyMap") && Calls(n, "LobbyEditingRuntime", "SelectMapEntry") &&
                    (m.Name.StartsWith("<DrawLobby>", StringComparison.Ordinal) || m.Name.StartsWith("<DrawNativeLobby>", StringComparison.Ordinal))) entries++;
                else Check(expected.Remove(key), "unexpected changed method " + key);
                changed++;
            }
            foreach (var m in added.Where(x => x.HasBody)) foreach (var i in m.Body.Instructions)
            {
                if (i.Operand is Instruction) Check(m.Body.Instructions.Contains((Instruction)i.Operand), "branch target");
                if (i.Operand is Instruction[]) foreach (var b in (Instruction[])i.Operand) Check(m.Body.Instructions.Contains(b), "switch target");
                var mr = i.Operand as MethodReference; var fr = i.Operand as FieldReference;
                if (mr != null) { Check(mr.Resolve() != null, "method " + mr); refs++; }
                if (fr != null) { Check(fr.Resolve() != null, "field " + fr); refs++; }
            }
            Check(!current.MainModule.GetTypeReferences().Any(t => t.Scope.Name == "LobbyEditingRuntime" || t.Scope.Name == "LobbyEditingTransport"), "external helper dependency");
            if (pair[1].Contains("Transport"))
            {
                foreach (string name in new[] { "Select", "Start", "StartAlone", "HostWorldReady", "SetReady" })
                { var a = old.MainModule.Types.Single(t => t.Name == "LobbyConnection").Methods.Single(m => m.Name == name); var b = all.Single(m => m.DeclaringType.Name == "LobbyConnection" && m.Name == name); Check(Body(a) == Body(b), "original authority or readiness changed " + name); }
                var receive = all.Single(m => m.DeclaringType.Name == "LobbyEditingTransport" && m.Name == "Receive");
                Check(Calls(receive, "UdpTransport", "get_SourceSlot") && Calls(receive, "LobbyEditingTransport", "Authenticated"), "source authentication missing");
                var wire = all.Single(m => m.DeclaringType.Name == "LobbyEditWire" && m.Name == "Decode"); Check(Calls(wire, "LobbyWire", "Decode"), "original schema decoder not used");
            }
            else
            {
                foreach (string name in new[] { "SelectLobbySave", "StartInteractiveWorld" })
                { var a = old.MainModule.Types.Single(t => t.Name == "Plugin").Methods.Single(m => m.Name == name); var b = all.Single(m => m.DeclaringType.Name == "Plugin" && m.Name == name); Check(Body(a) == Body(b), "host management changed " + name); }
                var plugin = current.MainModule.Types.Single(t => t.Name == "Plugin");
                var oldRole = old.MainModule.Types.Single(t => t.Name == "Plugin").Methods.Single(m => m.Name == "PrepareInteractiveRole");
                var role = plugin.Methods.Single(m => m.Name == "PrepareInteractiveRole");
                var guard = role.Body.Instructions.Single(i => i.Operand is MethodReference && ((MethodReference)i.Operand).Name == "ReplayOnly");
                Check(guard.Previous.Previous.OpCode == OpCodes.Ldarg_0 && ((FieldReference)guard.Previous.Operand).Name == "interactiveSelection" &&
                    guard.Next.OpCode == OpCodes.Brfalse && guard.Next.Operand == guard.Next.Next.Next &&
                    guard.Next.Next.OpCode == OpCodes.Ret, "replay guard must read selected movie and retain normal session initialization");
                int offset = role.Body.Instructions.IndexOf(guard) - 2;
                Check(offset == 9 && Body(role).Split('\n').Where((line,i) => i < offset || i >= offset + 5).SequenceEqual(Body(oldRole).Split('\n')),
                    "no other role preparation change");
                foreach (string field in new[] { "interactiveHost", "interactiveActive", "lobby", "lobbyMaps", "lobbyError", "nativePageDirty", "nativeRoomTab", "nativeMapMode", "lobbyFilter" }) Check(plugin.Fields.Any(f => f.Name == field), "runtime binding " + field);
                Check(added.Where(m => m.DeclaringType.FullName.Contains("LobbyEditingRuntime")).Any(m => Calls(m, "CooperativeMenu", "ValidateSelection")), "host map prevalidation missing");
                Check(Calls(plugin.Methods.Single(m => m.Name == "SelectLobbyMap"), "LobbyEditingRuntime", "MapOptions"), "original selector must use preserved options");
                var helper = current.MainModule.Types.Single(t => t.Name == "LobbyEditingRuntime");
                var map = helper.Methods.Single(m => m.Name == "SelectMap");
                Check(Calls(map, "LobbyState", "get_Started") && Calls(map, "LobbyState", "get_HandedOff") && Calls(map, "LobbyEditingRuntime", "Active"), "map no-op must retain launch guards");
                Check(Calls(map, "LobbyEditingRuntime", "CurrentPage") && Calls(map, "CooperativeMenu", "ValidateSelection"), "page freshness and native host validation retained");
                var guest = helper.Methods.Single(m => m.Name == "DrawGuest");
                Check(Calls(guest, "LobbyDifficulty", "Name") && Calls(guest, "LobbyDifficulty", "DrawChoices"), "guest must use native difficulty labels and order");
            }
        }
        Check(expected.Count == 0 && cas == 7 && entries == 2 && changed == 22, "expected 13 hooks, seven captured-selection CAS paths and two map entries");
        Console.WriteLine("PASS lobby editing IL: " + changed + " limited methods, " + cas + " captured-selection CAS paths, " + entries + " preserving map entries, " + refs + " references; original host launch/save/selection authority retained.");
    }
}
