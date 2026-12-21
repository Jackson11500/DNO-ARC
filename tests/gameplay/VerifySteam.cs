using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using Mono.Cecil;
using Mono.Cecil.Cil;

class VerifySteam
{
    static IEnumerable<TypeDefinition> Types(TypeDefinition t) { yield return t; foreach (var n in t.NestedTypes) foreach (var x in Types(n)) yield return x; }
    static string Body(MethodDefinition m)
    {
        if (!m.HasBody) return "";
        var list = m.Body.Instructions;
        return String.Join("\n", list.Select(i => {
            string op = i.OpCode.Name; if (i.OpCode.OperandType == OperandType.ShortInlineBrTarget) op = op.Substring(0, op.Length - 2);
            object arg = i.Operand;
            if (arg is Instruction) arg = list.IndexOf((Instruction)arg);
            if (arg is Instruction[]) arg = String.Join(",", ((Instruction[])arg).Select(x => list.IndexOf(x)));
            return op + " " + arg;
        }));
    }
    static void Check(bool ok, string label) { if (!ok) throw new Exception(label); }
    static void Main(string[] args) { try { Run(args); } catch (Exception e) { Console.WriteLine(e); Environment.ExitCode = 1; } }
    static void Run(string[] args)
    {
        var resolver = new DefaultAssemblyResolver(); foreach (var path in args.Skip(1)) resolver.AddSearchDirectory(path);
        var rp = new ReaderParameters { AssemblyResolver = resolver };
        var old = AssemblyDefinition.ReadAssembly(Path.Combine(args[0], "DnoCoop.Runtime.dll"), rp);
        var updated = AssemblyDefinition.ReadAssembly(Path.Combine(args[1], "DnoCoop.Runtime.dll"), rp);
        var all = updated.MainModule.Types.SelectMany(Types).SelectMany(t => t.Methods).ToArray();
        var allowed = new HashSet<string> { "Update", "DrawNativeLobby", "DrawHostConnectionDetails", "TickDiscovery", "TickInternetDirectory", "ResetLobby", "OnDestroy" };
        var changed = new HashSet<MethodDefinition>(all);
        int compared = 0, refs = 0;
        foreach (var m in old.MainModule.Types.SelectMany(Types).SelectMany(t => t.Methods))
        {
            var n = all.Single(x => x.FullName == m.FullName);
            if (Body(m) == Body(n)) changed.Remove(n);
            else { Check(m.DeclaringType.Name == "Plugin" && allowed.Remove(m.Name), "Unexpected change: " + m.FullName); Console.WriteLine("CHANGED Plugin." + m.Name); }
            compared++;
        }
        Check(allowed.Count == 0, "Missing hooks");
        foreach (var m in changed.Where(m => m.HasBody))
        {
            var body = m.Body.Instructions;
            foreach (var i in body)
            {
                if (i.Operand is Instruction) Check(body.Contains((Instruction)i.Operand), "Invalid branch: " + m.FullName);
                if (i.Operand is Instruction[]) Check(((Instruction[])i.Operand).All(body.Contains), "Invalid switch");
                var mr = i.Operand as MethodReference; var fr = i.Operand as FieldReference;
                if (mr != null)
                {
                    Check(mr.Resolve() != null, "Unresolved method: " + mr); refs++;
                    Check(mr.DeclaringType.Name != "SteamAPI" || (mr.Name != "Init" && mr.Name != "Shutdown" && mr.Name != "RunCallbacks"), "Must reuse game's Steam lifecycle");
                }
                if (fr != null) { try { Check(fr.Resolve() != null, "Unresolved field: " + fr); } catch (Exception e) { throw new Exception(m.FullName + " -> " + fr.FullName, e); } refs++; }
            }
            foreach (var eh in m.Body.ExceptionHandlers)
                Check(body.Contains(eh.TryStart) && body.Contains(eh.HandlerStart) && (eh.TryEnd == null || body.Contains(eh.TryEnd)) && (eh.HandlerEnd == null || body.Contains(eh.HandlerEnd)), "Invalid EH");
        }
        Check(!updated.MainModule.GetTypeReferences().Any(t => t.Scope.Name == "SteamFriendsBridge"), "Leaked build-only helper DLL");
        var plugin = updated.MainModule.Types.Single(t => t.Name == "Plugin");
        foreach (var name in new[] { "interactiveActive", "menuSession", "networkSession", "lobby", "lobbyBind", "lobbyPort", "lobbyAddress", "lobbyToken", "nativePageDirty", "lobbyOpen", "nativeRoomTab", "lobbyBuild", "lobbyError" }) Check(plugin.Fields.Any(f => f.Name == name), "Reflection field missing: " + name);
        foreach (var name in new[] { "StartLobby", "StopDiscovery", "ResetLobby" }) Check(plugin.Methods.Count(m => m.Name == name) == 1, "Reflection method ambiguous: " + name);
        foreach (var name in new[] { "NetworkSession", "CinematicMenuSession" })
        {
            var session = updated.MainModule.Types.Single(t => t.Name == name);
            Check(session.Fields.Any(f => f.Name == "transport") && session.Properties.Any(p => p.Name == "AdvertiseLiveJoin") && session.Properties.Any(p => p.Name == "LiveJoinCode"), "Session reflection binding missing: " + name);
        }
        Check(File.ReadAllBytes(Path.Combine(args[0], "DnoCoop.GameAdapter.dll")).SequenceEqual(File.ReadAllBytes(Path.Combine(args[1], "DnoCoop.GameAdapter.dll"))), "Steam changed GameAdapter");
        // Compare each assembly to its actual pre-Steam stage. LobbyEditing now
        // extends Transport and SessionControls changes Core; Steam must leave both byte-identical.
        Check(File.ReadAllBytes(Path.Combine(args[4], "DnoCoop.Core.dll")).SequenceEqual(File.ReadAllBytes(Path.Combine(args[1], "DnoCoop.Core.dll"))), "Steam changed session protocol: DnoCoop.Core.dll");
        Check(File.ReadAllBytes(Path.Combine(args[5], "DnoCoop.Transport.dll")).SequenceEqual(File.ReadAllBytes(Path.Combine(args[1], "DnoCoop.Transport.dll"))), "Steam changed pre-Steam Transport");
        Console.WriteLine("PASS Steam boundary: " + compared + " existing methods, exactly 7 hooks, " + refs + " references resolved; Core/Transport/Adapter unchanged.");
    }
}
