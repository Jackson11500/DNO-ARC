using System;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

public static partial class PatchAdapter
{
    static TypeDefinition T(ModuleDefinition m, string name) { return m.Types.Single(t => t.Name == name); }
    static MethodDefinition M(TypeDefinition t, string name) { return t.Methods.Single(m => m.Name == name); }
    static void Before(MethodDefinition m, Instruction point, params Instruction[] instructions)
    { foreach (var i in instructions) m.Body.GetILProcessor().InsertBefore(point, i); }
    static Instruction Copy(Instruction original) { var i = Instruction.Create(OpCodes.Nop); i.OpCode = original.OpCode; i.Operand = original.Operand; return i; }
    static bool Call(Instruction i, string type, string method)
    { var m = i.Operand as MethodReference; return m != null && m.DeclaringType.Name == type && m.Name == method; }
    static void Main(string[] args) { try { Run(args); } catch (Exception e) { Console.WriteLine(e); Environment.ExitCode = 1; } }
    static void Run(string[] args)
    {
        // mode, input assembly, helper (adapter mode) / patched adapter (runtime), output directory, references...
        var resolver = new DefaultAssemblyResolver(); foreach (var dir in args.Skip(3)) resolver.AddSearchDirectory(dir);
        var rp = new ReaderParameters { AssemblyResolver = resolver };
        var assembly = AssemblyDefinition.ReadAssembly(args[1], rp); target = assembly.MainModule;
        var helper = AssemblyDefinition.ReadAssembly(args[2], rp);
        if (args[0] == "adapter")
        {
            if (target.Types.Any(t => t.Name == "LobbyPerkPresentation")) throw new InvalidOperationException("Lobby presentation already applied");
            Merge(T(helper.MainModule, "LobbyPerkPresentation"));
            var entry = T(target, "CooperativeMenu").NestedTypes.SelectMany(AllTypes).SelectMany(t => t.Methods)
                .Single(m => m.ReturnType.Name == "CooperativePerkEntry" && m.Parameters.Count == 1 && m.Parameters[0].ParameterType.Name == "PerkData");
            if (!entry.Body.Instructions.Any(i => i.OpCode == OpCodes.Newobj && ((MethodReference)i.Operand).DeclaringType.Name == "CooperativePerkEntry"))
                throw new InvalidOperationException("Perk catalog mapping shape changed");
            entry.Body = new MethodBody(entry);
            var il = entry.Body.GetILProcessor(); il.Emit(entry.IsStatic ? OpCodes.Ldarg_0 : OpCodes.Ldarg_1);
            il.Emit(OpCodes.Call, M(types["DnoCoop.GameAdapter.LobbyPerkPresentation"], "CreateEntry")); il.Emit(OpCodes.Ret);
        }
        else if (args[0] == "runtime")
        {
            var method = M(T(target, "Plugin"), "DrawNativeStartOptions");
            if (method.Body.Instructions.Any(i => Call(i, "LobbyPerkPresentation", "DrawCard"))) throw new InvalidOperationException("Lobby presentation already applied");
            var buttons = method.Body.Instructions.Where(i => Call(i, "CooperativeNativePage", "Button")).ToArray();
            if (buttons.Length != 3) throw new InvalidOperationException("Expected seed/endless/perk buttons");
            var button = buttons.Last();
            var description = method.Body.Instructions.Single(i => i.OpCode == OpCodes.Ldfld && ((FieldReference)i.Operand).DeclaringType.Name == "CooperativePerkEntry" && ((FieldReference)i.Operand).Name == "Description");
            // Reuse the exact compiler-generated closure path from the existing description.
            var perk = description.Previous;
            var owner = perk.Previous;
            var load = owner.Previous;
            if (perk.OpCode != OpCodes.Ldfld || ((FieldReference)perk.Operand).Name != "perk" || owner.OpCode != OpCodes.Ldfld || !(load.Operand is VariableDefinition))
                throw new InvalidOperationException("Perk closure shape changed");
            var closure = ((VariableDefinition)load.Operand).VariableType.Resolve();
            var active = closure.Fields.Single(f => f.Name == "active" && f.FieldType.MetadataType == MetadataType.Boolean);
            Before(method, button, Copy(load), Copy(owner), Copy(perk), Copy(load), Instruction.Create(OpCodes.Ldfld, active));
            var view = T(helper.MainModule, "LobbyPerkPresentation");
            button.OpCode = OpCodes.Call; button.Operand = target.ImportReference(M(view, "DrawCard"));
            var label = method.Body.Instructions.Skip(method.Body.Instructions.IndexOf(description)).First(i => Call(i, "CooperativeNativePage", "Label"));
            label.OpCode = OpCodes.Call; label.Operand = target.ImportReference(M(view, "CardDescription"));
        }
        else throw new ArgumentException("mode");
        foreach (var t in target.Types.SelectMany(AllTypes)) foreach (var m in t.Methods) if (m.HasBody) { LongBranches(m); m.Body.MaxStackSize = Math.Max(16, m.Body.MaxStackSize); }
        Directory.CreateDirectory(args[3]); target.Mvid = Guid.NewGuid(); assembly.Write(Path.Combine(args[3], Path.GetFileName(args[1])));
        Console.WriteLine("Lobby presentation updated: " + assembly.Name.Name);
    }
}
