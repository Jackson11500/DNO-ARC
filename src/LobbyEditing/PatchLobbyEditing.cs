using System;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

public static partial class PatchAdapter
{
    static TypeDefinition T(ModuleDefinition m, string n) { return m.Types.Single(t => t.Name == n); }
    static MethodDefinition M(TypeDefinition t, string n) { return t.Methods.Single(m => m.Name == n); }
    static void Before(MethodDefinition m, params Instruction[] code) { var p = m.Body.Instructions[0]; foreach (var i in code) m.Body.GetILProcessor().InsertBefore(p, i); }
    static void Guard(MethodDefinition m, MethodDefinition hook, params Instruction[] args)
    { var start = m.Body.Instructions[0]; Before(m, args.Concat(new[] { Instruction.Create(OpCodes.Call, hook), Instruction.Create(OpCodes.Brfalse, start), Instruction.Create(OpCodes.Ret) }).ToArray()); }
    static void PatchGallery(TypeDefinition plugin, TypeDefinition helper)
    {
        var role = M(plugin, "PrepareInteractiveRole");
        var install = role.Body.Instructions.Single(i => i.Operand is MethodReference &&
            ((MethodReference)i.Operand).DeclaringType.Name == "CampaignProfileAdapter" && ((MethodReference)i.Operand).Name == "Install");
        var host = install.Previous.Previous;
        if (host.OpCode != OpCodes.Ldarg_0 || install.Previous.OpCode != OpCodes.Ldfld ||
            ((FieldReference)install.Previous.Operand).Name != "interactiveHost" ||
            !(install.Next.Operand is MethodReference) || ((MethodReference)install.Next.Operand).Name != "EnsureProfile" ||
            install.Next.Next.OpCode != OpCodes.Ret) throw new InvalidOperationException("Unexpected campaign role initialization");
        var selection = plugin.Fields.Single(f => f.Name == "interactiveSelection");
        foreach (var i in new[] { Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldfld, selection),
            Instruction.Create(OpCodes.Call, M(helper,"ReplayOnly")), Instruction.Create(OpCodes.Brfalse,host),
            Instruction.Create(OpCodes.Ret) }) role.Body.GetILProcessor().InsertBefore(host, i);

        var draw = M(plugin, "DrawNativeLobby");
        var code = draw.Body.Instructions;
        var all = code.Single(i => i.OpCode == OpCodes.Ldstr && (string)i.Operand == "全部" &&
            i.Previous.Previous.Previous.OpCode == OpCodes.Newarr && i.Previous.Previous.Previous.Previous.OpCode == OpCodes.Ldc_I4_7);
        var page = all.Previous.Previous.Previous.Previous.Previous;
        if (page.OpCode != OpCodes.Ldarg_1) throw new InvalidOperationException("Map filter page shape changed");
        var il = draw.Body.GetILProcessor();
        var start = Instruction.Create(OpCodes.Ldarg_1);
        // Retain the original branch landing point. A closed gallery falls
        // through to the untouched seven filters, sorted maps and difficulty UI.
        page.OpCode = OpCodes.Ldarg_0;
        var first = page.Next;
        foreach (var i in new[] { Instruction.Create(OpCodes.Ldarg_1), Instruction.Create(OpCodes.Ldarg_2),
            Instruction.Create(OpCodes.Call, M(helper,"DrawGallery")), Instruction.Create(OpCodes.Brfalse,start),
            Instruction.Create(OpCodes.Ret), start }) il.InsertBefore(first, i);
        var summaryMaps = code.First(i => i.OpCode == OpCodes.Ldfld && ((FieldReference)i.Operand).Name == "lobbyMaps");
        var next = summaryMaps.Next;
        il.InsertBefore(next, Instruction.Create(OpCodes.Ldarg_2));
        il.InsertBefore(next, Instruction.Create(OpCodes.Call,M(helper,"SummarySource")));
        var labels = code.Where(i => i.Operand is MethodReference && ((MethodReference)i.Operand).Name == "SelectionName" &&
            ((MethodReference)i.Operand).DeclaringType.Name == "LobbyDifficulty").ToArray();
        if (labels.Length != 2) throw new InvalidOperationException("Expected two host selection summaries");
        foreach (var i in labels) i.Operand = M(helper,"ChoiceLabel");
    }
    static FieldDefinition[] SelectionPath(TypeDefinition t, TypeDefinition plugin, int depth)
    {
        if (depth > 5) return null;
        var own = t.Fields.Where(f => f.FieldType.FullName == "DnoCoop.Core.LobbySelection").ToArray();
        if (own.Length > 1) throw new Exception("Ambiguous captured lobby selection: " + t.FullName);
        if (own.Length == 1) return new[] { own[0] };
        foreach (var f in t.Fields.Where(f => f.FieldType.FullName.StartsWith(plugin.FullName + "/") && f.FieldType.FullName != t.FullName))
        {
            var path = SelectionPath(f.FieldType.Resolve(), plugin, depth + 1);
            if (path != null) return new[] { f }.Concat(path).ToArray();
        }
        return null;
    }
    static void PatchOptionCallbacks(TypeDefinition plugin, MethodDefinition commit)
    {
        int count = 0;
        foreach (var method in AllTypes(plugin).SelectMany(t => t.Methods).Where(m => m.HasBody).ToArray())
        foreach (var call in method.Body.Instructions.Where(i => i.Operand is MethodReference && ((MethodReference)i.Operand).DeclaringType.FullName == plugin.FullName && ((MethodReference)i.Operand).Name == "SelectStartOptions").ToArray())
        {
            FieldDefinition[] path = null; bool argument = method.DeclaringType == plugin && method.Name == "ApplySandboxDraft";
            if (!argument && method.DeclaringType == plugin)
            {
                if (method.Name != "ConfigureEndlessProbe" && method.Name != "ConfigureCampaignPerk") throw new Exception("Unclassified options caller: " + method.FullName);
                continue;
            }
            if (!argument) path = SelectionPath(method.DeclaringType, plugin, 0);
            if (!argument && (path == null || method.IsStatic)) throw new Exception("Missing captured UI selection: " + method.FullName);
            if (argument && (method.Parameters.Count != 1 || method.Parameters[0].ParameterType.FullName != "DnoCoop.Core.LobbySelection")) throw new Exception("Sandbox selection shape changed");
            call.OpCode = argument ? OpCodes.Ldarg_1 : OpCodes.Ldarg_0; call.Operand = null; var last = call;
            if (path != null) foreach (var f in path) { var load = Instruction.Create(OpCodes.Ldfld, f); method.Body.GetILProcessor().InsertAfter(last, load); last = load; }
            method.Body.GetILProcessor().InsertAfter(last, Instruction.Create(OpCodes.Call, commit)); count++;
        }
        if (count != 7) throw new Exception("Expected seven UI option commit paths, found " + count);
        Console.WriteLine("Lobby option callback CAS hooks: " + count);
    }
    static void PatchMapSelection(TypeDefinition plugin, TypeDefinition helper)
    {
        var select = M(plugin, "SelectLobbyMap");
        var defaults = select.Body.Instructions.Single(i => i.OpCode == OpCodes.Ldfld && i.Operand is FieldReference &&
            ((FieldReference)i.Operand).DeclaringType.Name == "CooperativeMapEntry" && ((FieldReference)i.Operand).Name == "DefaultOptions" &&
            i.Next.OpCode == OpCodes.Ldarg_2 && i.Next.Next.OpCode == OpCodes.Ldelem_Ref);
        var freeze = defaults.Next.Next.Next;
        if (defaults.Previous.OpCode != OpCodes.Ldarg_1 || freeze.OpCode != OpCodes.Callvirt ||
            !(freeze.Operand is MethodReference) || ((MethodReference)freeze.Operand).Name != "Freeze")
            throw new Exception("Unexpected default starting option selection");
        // Replace only map.DefaultOptions[difficulty].Freeze(). The original
        // selector still owns Epoch/Revision/Select and resets Ready on change.
        defaults.Previous.OpCode = OpCodes.Ldarg_0;
        defaults.OpCode = OpCodes.Ldarg_1; defaults.Operand = null;
        defaults.Next.Next.OpCode = OpCodes.Nop; defaults.Next.Next.Operand = null;
        freeze.OpCode = OpCodes.Call; freeze.Operand = M(helper, "MapOptions");

        int entries = 0;
        foreach (var method in AllTypes(plugin).SelectMany(t => t.Methods).Where(m => m.HasBody &&
            (m.Name.StartsWith("<DrawLobby>", StringComparison.Ordinal) || m.Name.StartsWith("<DrawNativeLobby>", StringComparison.Ordinal))))
        foreach (var call in method.Body.Instructions.Where(i => i.Operand is MethodReference &&
            ((MethodReference)i.Operand).DeclaringType.FullName == plugin.FullName && ((MethodReference)i.Operand).Name == "SelectLobbyMap" && i.Previous.OpCode == OpCodes.Ldc_I4_0).ToArray())
        {
            call.Previous.OpCode = OpCodes.Nop; call.Previous.Operand = null;
            call.OpCode = OpCodes.Call; call.Operand = M(helper, "SelectMapEntry"); entries++;
        }
        if (entries != 2) throw new Exception("Expected two host map-entry callbacks, found " + entries);
        Console.WriteLine("Lobby map-entry preservation hooks: " + entries);
    }
    public static void Main(string[] args)
    {
        try
        {
            var resolver = new DefaultAssemblyResolver(); foreach (var p in args.Skip(4)) resolver.AddSearchDirectory(p); resolver.AddSearchDirectory(Path.GetDirectoryName(args[1]));
            var rp = new ReaderParameters { AssemblyResolver = resolver };
            var asm = AssemblyDefinition.ReadAssembly(args[1], rp); target = asm.MainModule;
            var helper = AssemblyDefinition.ReadAssembly(args[2], rp);
            if (args[0] == "transport")
            {
                Merge(T(helper.MainModule, "LobbyEditWire")); Merge(T(helper.MainModule, "LobbyEditingTransport"));
                var h = types["DnoCoop.Transport.LobbyEditingTransport"]; var c = T(target, "LobbyConnection");
                Guard(M(c, "Receive"), M(h, "Receive"), Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldarg_1), Instruction.Create(OpCodes.Ldarg_2));
                // Preserve the existing null check and its branch target.
                var receive = M(c, "Receive");
                var reset = receive.Body.Instructions.Single(i => i.OpCode == OpCodes.Call &&
                    i.Operand is MethodReference && ((MethodReference)i.Operand).DeclaringType.Name == "UdpTransport" &&
                    ((MethodReference)i.Operand).Name == "Disconnect");
                reset.OpCode = OpCodes.Ldarg_0;
                reset.Operand = null;
                receive.Body.GetILProcessor().InsertAfter(reset, Instruction.Create(OpCodes.Call, M(h, "AbortReceive")));
                Before(M(c, "Dispose"), Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Call, M(h, "Release")));
                Before(M(c, "Detach"), Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Call, M(h, "Detach")));
                Before(M(c, "PartyLeft"), Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldarg_1), Instruction.Create(OpCodes.Call, M(h, "ForgetMember")));
                var udp = T(target, "UdpTransport"); var deliver = M(udp, "Deliver");
                var data = deliver.Parameters[0].ParameterType.Resolve().Fields.Single(f => f.Name == "Data");
                Guard(deliver, M(h, "IgnoreRetired"), Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldarg_1), Instruction.Create(OpCodes.Ldfld, data));
                Before(M(udp, "Dispose"), Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Call, M(h, "ReleaseTransport")));
            }
            else
            {
                Merge(T(helper.MainModule, "LobbyEditingRuntime")); var h = types["DnoCoop.Runtime.LobbyEditingRuntime"]; var p = T(target, "Plugin");
                PatchOptionCallbacks(p, M(h, "CommitOptions"));
                PatchMapSelection(p, h);
                PatchGallery(p, h);
                Before(M(p, "Update"), Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Call, M(h, "Tick")));
                Before(M(p, "ResetLobby"), Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Call, M(h, "Release")));
                Before(M(p, "OnDestroy"), Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Call, M(h, "Release")));
                Guard(M(p, "SelectLobbyMap"), M(h, "SelectMap"), Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldarg_1), Instruction.Create(OpCodes.Ldarg_2));
                Guard(M(p, "SelectStartOptions"), M(h, "SelectOptions"), Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldarg_1));
                Guard(M(p, "DrawNativeLobby"), M(h, "DrawGuest"), Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldarg_1), Instruction.Create(OpCodes.Ldarg_2));
            }
            foreach (var t in target.Types.SelectMany(AllTypes)) foreach (var m in t.Methods) if (m.HasBody) { LongBranches(m); m.Body.MaxStackSize = Math.Max(16, m.Body.MaxStackSize); }
            Directory.CreateDirectory(Path.GetDirectoryName(args[3])); target.Mvid = Guid.NewGuid(); asm.Write(args[3]); Console.WriteLine("LobbyEditing merged: " + args[0]);
        }
        catch (Exception e) { Console.WriteLine(e); Environment.ExitCode = 1; }
    }
}
