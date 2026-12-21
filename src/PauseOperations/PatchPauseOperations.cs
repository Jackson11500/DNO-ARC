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
        // adapter input.dll helper.dll output-directory resolver-directories...
        if (args.Length < 4 || args[0] != "adapter") throw new ArgumentException("adapter input.dll helper.dll output-directory dependencies...");
        var resolver = new DefaultAssemblyResolver();
        resolver.AddSearchDirectory(Path.GetDirectoryName(Path.GetFullPath(args[1])));
        foreach (var dir in args.Skip(4)) resolver.AddSearchDirectory(dir);
        var rp = new ReaderParameters { AssemblyResolver = resolver };
        using (var assembly = AssemblyDefinition.ReadAssembly(args[1], rp))
        using (var helper = AssemblyDefinition.ReadAssembly(args[2], rp))
        {
            target = assembly.MainModule;
            Merge(T(helper.MainModule, "NativeLimitedJob"));
            Merge(T(helper.MainModule, "PauseOperations"));
            var world = T(target, "NetworkWorld"); var commit = M(world, "Commit");
            var call = commit.Body.Instructions.Single(i => i.Operand is MethodReference &&
                ((MethodReference)i.Operand).DeclaringType.Name == "BuildingManagementCommands" && ((MethodReference)i.Operand).Name == "Commit");
            var hook = M(types["DnoCoop.GameAdapter.PauseOperations"], "Commit");
            var delegateType = hook.Parameters[4].ParameterType;
            var ctor = new MethodReference(".ctor", target.TypeSystem.Void, delegateType) { HasThis = true };
            ctor.Parameters.Add(new ParameterDefinition(target.TypeSystem.Object)); ctor.Parameters.Add(new ParameterDefinition(target.TypeSystem.IntPtr));
            var il = commit.Body.GetILProcessor();
            foreach (var ins in new[] {
                Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldfld, F(world, "sessionSpeed")),
                Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldfld, F(world, "world")),
                Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldftn, M(world, "Resolve")), Instruction.Create(OpCodes.Newobj, ctor) })
                il.InsertBefore(call, ins);
            call.OpCode = OpCodes.Call; call.Operand = hook;
            foreach (var type in target.Types.SelectMany(AllTypes)) foreach (var method in type.Methods)
                if (method.HasBody) { LongBranches(method); method.Body.MaxStackSize = Math.Max(24, method.Body.MaxStackSize); }
            foreach (var reference in target.AssemblyReferences.Where(r => r.Name == helper.Name.Name).ToArray())
                target.AssemblyReferences.Remove(reference);
            Directory.CreateDirectory(args[3]); target.Mvid = Guid.NewGuid();
            assembly.Write(Path.Combine(args[3], Path.GetFileName(args[1])));
            Console.WriteLine("PauseOperations: one host management dispatch; twelve exact-entity native jobs, no Update or replica gate changes.");
        }
    }
}
