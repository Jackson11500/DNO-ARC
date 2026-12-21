using System;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

public static partial class PatchAdapter
{
    static TypeDefinition T(ModuleDefinition m, string n) { return m.Types.Single(t => t.Name == n); }
    static MethodDefinition M(TypeDefinition t, string n) { return t.Methods.Single(m => m.Name == n); }
    static void Before(MethodDefinition m, Instruction point, params Instruction[] list) { foreach (var i in list) m.Body.GetILProcessor().InsertBefore(point, i); }
    static Instruction Clone(Instruction i) { var n = Instruction.Create(OpCodes.Nop); n.OpCode = i.OpCode; n.Operand = i.Operand; return n; }
    // Rewrite ret in place so incoming branches also execute the appended transform.
    static void Tail(MethodDefinition m, params Instruction[] instructions)
    {
        foreach (var ret in m.Body.Instructions.Where(i => i.OpCode == OpCodes.Ret).ToArray())
        {
            ret.OpCode = OpCodes.Nop; var at = ret;
            foreach (var original in instructions.Concat(new[] { Instruction.Create(OpCodes.Ret) }))
            { var i = Clone(original); m.Body.GetILProcessor().InsertAfter(at, i); at = i; }
        }
    }
    public static void Main(string[] args) { try { Run(args); } catch (Exception e) { Console.WriteLine(e); Environment.ExitCode = 1; } }
    static void Run(string[] args)
    {
        var resolver = new DefaultAssemblyResolver(); foreach (string dir in args.Skip(3)) resolver.AddSearchDirectory(dir);
        var rp = new ReaderParameters { AssemblyResolver = resolver };
        var a = AssemblyDefinition.ReadAssembly(args[1], rp); target = a.MainModule;
        var helper = AssemblyDefinition.ReadAssembly(args[2], rp);
        if (args[0] == "adapter")
        {
            Merge(T(helper.MainModule, "LocalPresentation"));
            var local = types["DnoCoop.GameAdapter.LocalPresentation"];
            var gate = T(target, "ReplicaGate"); var filter = M(gate, "FilterInput");
            var contains = filter.Body.Instructions.Single(i => i.Operand is MethodReference &&
                ((MethodReference)i.Operand).Name == "Contains" && ((MethodReference)i.Operand).DeclaringType.Name == "HashSet`1");
            Before(filter, contains, Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Call, M(gate, "get_Armed")));
            contains.OpCode = OpCodes.Call; contains.Operand = M(local, "AllowNativeCommand");
            var world = T(target, "NetworkWorld"); var capture = M(world, "CaptureInput");
            var marker = capture.Body.Instructions.Single(i => i.OpCode == OpCodes.Ldstr && (string)i.Operand == "inputFrozen");
            var add = capture.Body.Instructions.Skip(capture.Body.Instructions.IndexOf(marker)).First(i => i.Operand is MethodReference && ((MethodReference)i.Operand).Name == "Add");
            var load = add.Previous;
            if (load.OpCode != OpCodes.Ldloc && load.OpCode != OpCodes.Ldloc_S) throw new Exception("Local command variable shape changed");
            Before(capture, add.Next, Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldfld, world.Fields.Single(f => f.Name == "manager")), Clone(load), Instruction.Create(OpCodes.Call, M(local, "ShowOrder")));
            Tail(M(T(target, "ReplicaPresentation"), "ApplyVisibility"), Instruction.Create(OpCodes.Call, M(local, "VisibilityApplied")));
            Tail(M(T(target, "CampaignMenuExtension"), "DecorateMaps"), Instruction.Create(OpCodes.Ldarg_1), Instruction.Create(OpCodes.Call, M(local, "SortMaps")));
        }
        else
        {
            // helper is the already-merged adapter, so Runtime references only the shipped DLL.
            var local = T(helper.MainModule, "LocalPresentation");
            var plugin = T(target, "Plugin"); var prefix = M(plugin, "ReplicaFogPrefix");
            prefix.Parameters.Add(new ParameterDefinition("__instance", ParameterAttributes.None, target.ImportReference(M(local, "FogUpdate").Parameters[1].ParameterType)));
            Tail(prefix, Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Call, target.ImportReference(M(local, "FogUpdate"))));
            var draw = M(plugin, "DrawNativeLobby"); int count = 0;
            foreach (var i in draw.Body.Instructions)
            {
                var call = i.Operand as GenericInstanceMethod;
                if (call == null || call.DeclaringType.FullName != "System.Linq.Enumerable" ||
                    (call.Name != "OrderByDescending" && call.Name != "ThenByDescending") || call.GenericArguments[0].Name != "CooperativeMapEntry") continue;
                i.Operand = target.ImportReference(M(local, "KeepMapOrder")); count++;
            }
            if (count != 2) throw new Exception("Lobby campaign priority sort shape changed: " + count);
        }
        foreach (var t in target.Types.SelectMany(AllTypes)) foreach (var m in t.Methods) if (m.HasBody) { LongBranches(m); m.Body.MaxStackSize = Math.Max(16, m.Body.MaxStackSize); }
        target.Mvid = Guid.NewGuid(); a.Write(Path.Combine(args[3], Path.GetFileName(args[1])));
        Console.WriteLine("Presentation updated: " + a.Name.Name);
    }
}
