using System;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

// Native rally flags are available while a trainer is under construction.
// Keep the authoritative SetRally path and all of its other validation.
public static class PatchRallyControls
{
    static bool Has(Instruction instruction, string component)
    {
        var method = instruction.Operand as GenericInstanceMethod;
        return method != null && method.Name == "HasComponent" &&
            method.DeclaringType.FullName == "Unity.Entities.EntityManager" &&
            method.GenericArguments.Count == 1 && method.GenericArguments[0].FullName == component;
    }

    public static void Main(string[] args)
    {
        try { Run(args); }
        catch (Exception error) { Console.WriteLine(error); Environment.ExitCode = 1; }
    }

    static void Run(string[] args)
    {
        if (args.Length < 2) throw new ArgumentException("input.dll output.dll [dependency directories...]");
        var resolver = new DefaultAssemblyResolver();
        resolver.AddSearchDirectory(Path.GetDirectoryName(Path.GetFullPath(args[0])));
        foreach (var path in args.Skip(2)) resolver.AddSearchDirectory(path);
        using (var assembly = AssemblyDefinition.ReadAssembly(args[0], new ReaderParameters { AssemblyResolver = resolver }))
        {
            var adapter = assembly.MainModule.Types.Single(t => t.FullName == "DnoCoop.GameAdapter.TrainingCommandAdapter");
            var method = adapter.Methods.Single(m => m.Name == "SetRally");
            var code = method.Body.Instructions;
            var construction = code.Single(i => Has(i, "Components.RawComponents.InConstruction"));
            var disabled = code.Single(i => Has(i, "Unity.Entities.Disabled"));
            var undead = code.Single(i => Has(i, "Components.RawComponents.UndeadDisabled"));
            var check = (GenericInstanceMethod)construction.Operand;
            if (construction.OpCode != OpCodes.Call || !check.HasThis || check.Parameters.Count != 1 ||
                check.Parameters[0].ParameterType.FullName != "Unity.Entities.Entity" ||
                check.ReturnType.FullName != "System.Boolean" || construction.Next.OpCode != OpCodes.Brfalse ||
                disabled.Next.OpCode != OpCodes.Brtrue || undead.Next.OpCode != OpCodes.Brtrue ||
                !Object.ReferenceEquals(disabled.Next.Operand, undead.Next.Operand) ||
                !Object.ReferenceEquals(disabled.Next.Operand, construction.Next.Next))
                throw new InvalidOperationException("Authoritative SetRally state-check shape changed");
            var rejected = construction.Next.Next;
            if (rejected.OpCode != OpCodes.Newobj || ((MethodReference)rejected.Operand).DeclaringType.FullName != "DnoCoop.Core.CommandResult" ||
                rejected.Next.OpCode != OpCodes.Dup || rejected.Next.Next.OpCode != OpCodes.Ldc_I4_2)
                throw new InvalidOperationException("Expected UnsupportedState result after rally state checks");
            if (!adapter.Methods.Single(m => m.Name == "Train").Body.Instructions.Any(i => Has(i, "Components.RawComponents.InConstruction")))
                throw new InvalidOperationException("Training construction restriction missing");

            // The original call consumes the manager address and target entity.
            // Consume exactly those operands and replace only its result with false.
            // Existing branch targets and the Disabled/UndeadDisabled OR arms survive.
            construction.OpCode = OpCodes.Pop;
            construction.Operand = null;
            var popManager = Instruction.Create(OpCodes.Pop);
            var allowed = Instruction.Create(OpCodes.Ldc_I4_0);
            var il = method.Body.GetILProcessor();
            il.InsertAfter(construction, popManager);
            il.InsertAfter(popManager, allowed);

            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(args[1])));
            assembly.MainModule.Mvid = Guid.NewGuid();
            assembly.Write(args[1]);
            Console.WriteLine("Rally flags allowed during construction; authoritative validation, disabled states and training restrictions retained.");
        }
    }
}
