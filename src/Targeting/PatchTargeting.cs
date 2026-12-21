using System;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

public static partial class PatchAdapter
{
    static MethodDefinition M(TypeDefinition t, string name) { return t.Methods.Single(m => m.Name == name); }
    static FieldDefinition F(TypeDefinition t, string name) { return t.Fields.Single(f => f.Name == name); }
    static bool Call(Instruction i, string type, string method)
    {
        var call = i.Operand as MethodReference;
        return call != null && call.DeclaringType.Name == type && call.Name == method;
    }

    static void Capture(TypeDefinition world, TypeDefinition helper)
    {
        var defense = M(world, "CaptureDefenseInput");
        if (defense.Parameters.Count != 3 || !defense.Body.Instructions.Any(i => (i.Operand as string) == "defenseInputFrozen"))
            throw new InvalidOperationException("Unexpected defense input shape");
        defense.Body = new MethodBody(defense);
        var il = defense.Body.GetILProcessor();
        il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldfld, F(world, "manager"));
        il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldfld, F(world, "ids"));
        il.Emit(OpCodes.Ldarg_1); il.Emit(OpCodes.Ldarg_2);
        il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldflda, F(world, "sequence"));
        il.Emit(OpCodes.Ldarg_3);
        il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldfld, F(world, "notify"));
        il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldfld, F(world, "audit"));
        il.Emit(OpCodes.Call, M(helper, "CaptureDefense")); il.Emit(OpCodes.Ret);

        // Keep the original parameter normalization, formation snapshot,
        // target selection, cursor feedback and single command consumption.
        var capture = M(world, "CaptureInput");
        var code = capture.Body.Instructions;
        var unit = code.Single(i => Call(i, "ComponentType", "ReadOnly") &&
            ((GenericInstanceMethod)i.Operand).GenericArguments[0].FullName == "Components.UnitBase");
        var query = unit.Next.Next;
        var op = capture.Body.Variables.Single(v => v.VariableType.FullName == "DnoCoop.Core.Operation");
        if (!Call(query, "EntityManager", "CreateEntityQuery") || unit.Next.OpCode != OpCodes.Stelem_Any ||
            !code.Take(code.IndexOf(unit)).Reverse().Take(5).Any(i => Call(i, "ComponentType", "ReadOnly") &&
                ((GenericInstanceMethod)i.Operand).GenericArguments[0].Name == "Selected"))
            throw new InvalidOperationException("Unexpected formation selection");
        capture.Body.GetILProcessor().InsertBefore(query, Instruction.Create(OpCodes.Ldloc, op));
        query.Operand = M(helper, "SelectedForOrder");
    }

    static void Wrap(MethodDefinition method, MethodDefinition dispatch, string type, string name)
    {
        var call = method.Body.Instructions.Single(i => Call(i, type, name));
        var original = (MethodReference)call.Operand;
        var loadOrder = call.Previous.Previous;
        if (loadOrder.OpCode != OpCodes.Ldloc_0 || call.Previous.OpCode != OpCodes.Ldfld ||
            ((FieldReference)call.Previous.Operand).FieldType.Name != "CommandEnvelope" ||
            original.Parameters.Count != 1 || original.ReturnType.Name != "CommandResult" || !original.HasThis)
            throw new InvalidOperationException("Unexpected command dispatch");
        var ctor = new MethodReference(".ctor", target.TypeSystem.Void, dispatch.Parameters[0].ParameterType) { HasThis = true };
        ctor.Parameters.Add(new ParameterDefinition(target.TypeSystem.Object));
        ctor.Parameters.Add(new ParameterDefinition(target.TypeSystem.IntPtr));
        var il = method.Body.GetILProcessor();
        // The original receiver is on the stack. Bind it without changing the
        // host's mission gate or capturing a second order in the sequencer.
        il.InsertBefore(loadOrder, Instruction.Create(OpCodes.Ldftn, original));
        il.InsertBefore(loadOrder, Instruction.Create(OpCodes.Newobj, ctor));
        il.InsertBefore(call, Instruction.Create(OpCodes.Ldarg_0));
        il.InsertBefore(call, Instruction.Create(OpCodes.Ldarg_0));
        il.InsertBefore(call, Instruction.Create(OpCodes.Ldfld, F(method.DeclaringType, "world")));
        call.OpCode = OpCodes.Call;
        call.Operand = dispatch;
    }

    public static int Main(string[] args)
    {
        try
        {
            using (var resolver = new DefaultAssemblyResolver())
            {
                resolver.AddSearchDirectory(Path.GetDirectoryName(Path.GetFullPath(args[0])));
                foreach (string dir in args.Skip(3)) resolver.AddSearchDirectory(dir);
                var rp = new ReaderParameters { AssemblyResolver = resolver };
                using (var adapter = AssemblyDefinition.ReadAssembly(args[0], rp))
                using (var helper = AssemblyDefinition.ReadAssembly(args[1], rp))
                {
                    target = adapter.MainModule;
                    Merge(helper.MainModule.Types.Single(t => t.Name == "UnitTargeting"));
                    var targeting = types["DnoCoop.GameAdapter.UnitTargeting"];
                    var world = target.Types.Single(t => t.Name == "NetworkWorld");
                    Capture(world, targeting);
                    Wrap(M(world, "Commit"), M(targeting, "Dispatch"), "NetworkWorld", "CommitDefense");
                    Wrap(M(world, "Commit"), M(targeting, "Dispatch"), "UnitCommandAdapter", "Commit");
                    foreach (var m in world.Methods.Where(m => m.Name == "CaptureInput" || m.Name == "Commit"))
                        LongBranches(m);
                    if (target.AssemblyReferences.Any(r => r.Name == helper.Name.Name))
                        throw new InvalidOperationException("Targeting helper reference escaped merge");
                    Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(args[2])));
                    target.Mvid = Guid.NewGuid();
                    adapter.Write(args[2]);
                }
            }
            Console.WriteLine("Unit targeting: native grid orders, live selection and host revalidation integrated.");
            return 0;
        }
        catch (Exception e) { Console.WriteLine(e); return 1; }
    }
}
