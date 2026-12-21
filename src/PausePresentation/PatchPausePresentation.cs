using System;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

public static partial class PatchAdapter
{
    static TypeDefinition T(ModuleDefinition m, string name) { return m.Types.Single(t => t.Name == name); }
    static MethodDefinition M(TypeDefinition t, string name) { return t.Methods.Single(m => m.Name == name); }
    static FieldDefinition F(TypeDefinition t, string name) { return t.Fields.Single(f => f.Name == name); }
    public static void Main(string[] args) { try { Run(args); } catch (Exception e) { Console.WriteLine(e); Environment.ExitCode = 1; } }
    static void Run(string[] args)
    {
        // input adapter, helper, output adapter, resolver directories...
        var resolver = new DefaultAssemblyResolver();
        resolver.AddSearchDirectory(Path.GetDirectoryName(Path.GetFullPath(args[0])));
        foreach (string dir in args.Skip(3)) resolver.AddSearchDirectory(dir);
        var rp = new ReaderParameters { AssemblyResolver = resolver };
        using (var assembly = AssemblyDefinition.ReadAssembly(args[0], rp))
        using (var helper = AssemblyDefinition.ReadAssembly(args[1], rp))
        {
            target = assembly.MainModule; Merge(T(helper.MainModule, "PausedHudInput"));
            BindRows();
            var world = T(target, "NetworkWorld"); var capture = M(world, "CaptureInput");
            var original = capture.Body.Instructions.Single(i => i.Operand is MethodReference &&
                ((MethodReference)i.Operand).DeclaringType.Name == "HudIndicatorsWorld" && ((MethodReference)i.Operand).Name == "Consume");
            var input = original.Previous;
            if ((input.OpCode != OpCodes.Ldloc && input.OpCode != OpCodes.Ldloc_S) ||
                original.Next.OpCode != OpCodes.Brfalse || input.Previous.OpCode != OpCodes.Ldfld ||
                ((FieldReference)input.Previous.Operand).Name != "hudIndicators")
                throw new InvalidOperationException("HUD consume branch shape changed");
            var point = original; var il = capture.Body.GetILProcessor();
            Action<Instruction> append = i => { il.InsertAfter(point, i); point = i; };
            // The original guest bool result stays first on the stack. All
            // original capture guards, filter and one-time destruction remain.
            append(Instruction.Create(OpCodes.Ldarg_0)); append(Instruction.Create(OpCodes.Ldfld, F(world, "manager")));
            append(Instruction.Create(OpCodes.Ldarg_0)); append(Instruction.Create(OpCodes.Ldfld, F(world, "commands")));
            append(Instruction.Create(OpCodes.Ldnull)); append(Instruction.Create(OpCodes.Cgt_Un));
            append(Instruction.Create(OpCodes.Ldarg_0)); append(Instruction.Create(OpCodes.Call, M(world, "get_CinematicGameplayFrozen")));
            append(Instruction.Create(input.OpCode, (VariableDefinition)input.Operand));
            append(Instruction.Create(OpCodes.Ldarg_0)); append(Instruction.Create(OpCodes.Ldfld, F(world, "audit")));
            append(Instruction.Create(OpCodes.Call, M(types["DnoCoop.GameAdapter.PausedHudInput"], "Consume")));
            foreach (var t in target.Types.SelectMany(AllTypes)) foreach (var m in t.Methods)
                if (m.HasBody) { LongBranches(m); m.Body.MaxStackSize = Math.Max(20, m.Body.MaxStackSize); }
            foreach (var reference in target.AssemblyReferences.Where(r => r.Name == helper.Name.Name).ToArray()) target.AssemblyReferences.Remove(reference);
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(args[2])));
            target.Mvid = Guid.NewGuid(); assembly.Write(args[2]);
            Console.WriteLine("Pause presentation patched: host city-status clicks use local native rows; guest snapshots and movie freeze retained.");
        }
    }
    static void BindRows()
    {
        var helper = types["DnoCoop.GameAdapter.PausedHudInput"];
        var source = M(T(target, "HudIndicatorsWorld"), "Capture");
        foreach (string[] pair in new[] { new[] { "Reference", "references", "Entity" }, new[] { "Position", "positions", "float2" } })
        {
            var method = M(helper, pair[0]); var row = method.Parameters[0].ParameterType.GetElementType().Resolve();
            var field = target.ImportReference(F(row, pair[1]));
            var item = source.Body.Instructions.Select(i => i.Operand as MethodReference).Where(m => m != null &&
                m.Name == "get_Item" && m.DeclaringType is GenericInstanceType && m.DeclaringType.Name == "UnsafeList`1" &&
                ((GenericInstanceType)m.DeclaringType).GenericArguments[0].Name == pair[2]).First();
            method.Body = new MethodBody(method); var il = method.Body.GetILProcessor();
            il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldflda, field); il.Emit(OpCodes.Ldarg_1);
            il.Emit(OpCodes.Call, item); il.Emit(OpCodes.Ret);
        }
    }
}
