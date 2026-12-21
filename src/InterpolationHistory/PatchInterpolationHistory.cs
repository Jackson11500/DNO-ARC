using System;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

static class PatchInterpolationHistory
{
    static void Check(bool ok, string why)
    {
        if (!ok) throw new InvalidOperationException("Interpolation history IL changed: " + why);
    }

    static void Patch(ModuleDefinition module)
    {
        var world = module.GetType("DnoCoop.GameAdapter.NetworkWorld");
        var apply = world.Methods.Single(m => m.Name == "Apply" && m.Parameters.Count == 1 &&
            m.Parameters[0].ParameterType.FullName == "DnoCoop.Core.Packet");
        var pair = world.NestedTypes.Single(t => t.Name == "Pair");
        var history = pair.Fields.Single(f => f.Name == "History");
        const string list = "System.Collections.Generic.List`1<DnoCoop.Core.StateRecord>";
        var ctor = pair.Methods.Single(m => m.Name == ".ctor").Body.Instructions;
        Check(pair.IsNestedPrivate && history.IsInitOnly && history.FieldType.FullName == list &&
            ctor[1].OpCode == OpCodes.Ldc_I4_4 && ctor[2].OpCode == OpCodes.Newobj &&
            ((MethodReference)ctor[2].Operand).DeclaringType.FullName == list &&
            ctor[3].OpCode == OpCodes.Stfld && ctor[3].Operand == history, "private List(4)");

        var code = apply.Body.Instructions;
        var access = code.Where(i => i.Operand == history).ToArray();
        Check(access.Length == 3, "history references");
        int start = code.IndexOf(access[0]) - 1;
        var s = code.Skip(start).Take(13).ToArray();
        Check(String.Join(" ", s.Select(i => i.OpCode.Name)) ==
            "ldloc.s ldfld ldloc.s callvirt ldloc.s ldfld callvirt ldc.i4.4 ble ldloc.s ldfld ldc.i4.0 callvirt",
            "expected original Add and trim");
        Check(s[0].Operand == s[4].Operand && s[0].Operand == s[9].Operand &&
            ((VariableDefinition)s[0].Operand).VariableType == pair &&
            ((VariableDefinition)s[2].Operand).VariableType.FullName == "DnoCoop.Core.StateRecord" &&
            s[5] == access[1] && s[10] == access[2] && s[8].Operand == s[12].Next, "locals and branch");
        var calls = s.Where(i => i.OpCode == OpCodes.Callvirt).Select(i => (MethodReference)i.Operand).ToArray();
        Check(calls.All(m => m.DeclaringType.FullName == list) &&
            String.Join(",", calls.Select(m => m.Name)) == "Add,get_Count,RemoveAt", "list calls");
        Func<Instruction,bool> inside = i => i != null && i != s[0] && s.Contains(i);
        Check(!code.Any(i => inside(i.Operand as Instruction) ||
            (i.Operand is Instruction[] && ((Instruction[])i.Operand).Any(inside))) &&
            !apply.Body.ExceptionHandlers.Any(h => inside(h.TryStart) || inside(h.TryEnd) ||
                inside(h.HandlerStart) || inside(h.HandlerEnd) || inside(h.FilterStart)), "interior target");

        // Keep instruction identities, including the branch target at the first load.
        // Remove the oldest sample before Add would grow the backing array to eight.
        var order = s.Skip(4).Concat(s.Take(4)).ToArray();
        var ops = order.Select(i => i.OpCode).ToArray();
        var operands = order.Select(i => i.Operand).ToArray();
        for (int j = 0; j < s.Length; ++j)
        {
            s[j].OpCode = ops[j];
            s[j].Operand = operands[j];
        }
        s[4].OpCode = OpCodes.Blt;
        s[4].Operand = s[9];
    }

    static void Run(string[] args)
    {
        Check(args.Length >= 2 && !String.Equals(Path.GetFullPath(args[0]), Path.GetFullPath(args[1]),
            StringComparison.OrdinalIgnoreCase), "distinct input/output required");
        using (var resolver = new DefaultAssemblyResolver())
        {
            foreach (var dir in args.Skip(2)) resolver.AddSearchDirectory(dir);
            using (var adapter = AssemblyDefinition.ReadAssembly(args[0], new ReaderParameters { AssemblyResolver = resolver }))
            {
                Check(adapter.Name.Name == "DnoCoop.GameAdapter", "input");
                Patch(adapter.MainModule);
                adapter.MainModule.Mvid = Guid.NewGuid();
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(args[1])));
                adapter.Write(args[1]);
            }
        }
    }

    public static int Main(string[] args)
    {
        try { Run(args); return 0; }
        catch (Exception error) { Console.Error.WriteLine(error.Message); return 1; }
    }
}
