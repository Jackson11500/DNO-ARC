using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

class VerifyCheckpointValidation
{
    static IEnumerable<TypeDefinition> Types(TypeDefinition type) { yield return type; foreach (var child in type.NestedTypes) foreach (var t in Types(child)) yield return t; }
    static string Body(MethodDefinition method)
    {
        if (!method.HasBody) return "";
        var list = method.Body.Instructions;
        return String.Join("\n", list.Select(i => {
            string op = i.OpCode.Name;
            if (i.OpCode.OperandType == OperandType.ShortInlineBrTarget) op = op.Substring(0, op.Length - 2);
            object operand = i.Operand;
            if (operand is Instruction) operand = list.IndexOf((Instruction)operand);
            if (operand is Instruction[]) operand = String.Join(",", ((Instruction[])operand).Select(x => list.IndexOf(x)));
            return op + " " + operand;
        }));
    }
    static void Check(bool value, string message) { if (!value) throw new Exception(message); }
    static bool Calls(MethodDefinition method, string type, string name)
    {
        return method.HasBody && method.Body.Instructions.Any(i => i.Operand is MethodReference && ((MethodReference)i.Operand).DeclaringType.Name == type && ((MethodReference)i.Operand).Name == name);
    }
    static void Main(string[] args)
    {
        try { Run(args); }
        catch (Exception e) { Console.WriteLine(e); Environment.ExitCode = 1; }
    }
    static void Run(string[] args)
    {
        var resolver = new DefaultAssemblyResolver();
        foreach (string directory in args.Skip(2)) resolver.AddSearchDirectory(directory);
        resolver.AddSearchDirectory(Path.GetDirectoryName(Path.GetFullPath(args[1])));
        var parameters = new ReaderParameters { AssemblyResolver = resolver };
        using (var original = AssemblyDefinition.ReadAssembly(args[0], parameters))
        using (var current = AssemblyDefinition.ReadAssembly(args[1], parameters))
        {
            var oldMethods = original.MainModule.Types.SelectMany(Types).SelectMany(t => t.Methods).ToArray();
            var methods = current.MainModule.Types.SelectMany(Types).SelectMany(t => t.Methods).ToArray();
            int changed = 0;
            foreach (var old in oldMethods)
            {
                var now = methods.Single(m => m.FullName == old.FullName);
                if (Body(now) == Body(old)) continue;
                Check(old.DeclaringType.Name == "BootstrapReferenceValidator" && old.Name == "Validate", "Unexpected existing method change: " + old.FullName);
                var retained = methods.Single(m => m.DeclaringType.Name == "BootstrapReferenceValidator" && m.Name == "ValidateBeforeCrewCheck");
                Check(Body(retained) == Body(old), "Original reference validation changed");
                Check(Calls(now, "BootstrapReferenceValidator", "ValidateBeforeCrewCheck") && Calls(now, "CheckpointCrewValidation", "Validate"), "Validation wrapper incomplete");
                changed++;
            }
            Check(changed == 1, "Expected one existing method wrapper");
            var decode = methods.Single(m => m.DeclaringType.Name == "BootstrapCodec" && m.Name == "Decode");
            var commit = methods.Single(m => m.DeclaringType.Name == "PreparedCheckpoint" && m.Name == "Commit");
            Check(Calls(decode, "BootstrapReferenceValidator", "Validate"), "Decode must validate before loading");
            Check(Calls(commit, "BootstrapCodec", "Decode"), "Checkpoint commit must validate before disk commit");
            var added = methods.Where(m => !oldMethods.Any(o => o.FullName == m.FullName)).ToArray();
            int references = 0;
            foreach (var method in added.Where(m => m.HasBody)) foreach (var instruction in method.Body.Instructions)
            {
                if (instruction.Operand is Instruction) Check(method.Body.Instructions.Contains((Instruction)instruction.Operand), "Invalid branch");
                var target = instruction.Operand as MethodReference;
                var field = instruction.Operand as FieldReference;
                if (target != null) { Check(target.Resolve() != null, "Unresolved method " + target); references++; }
                if (field != null) { Check(field.Resolve() != null, "Unresolved field " + field); references++; }
            }
            Check(!current.MainModule.GetTypeReferences().Any(t => t.Scope.Name == "CheckpointCrewValidation"), "External helper dependency remains");
            Console.WriteLine("PASS checkpoint validation IL: one wrapper; original checks and runtime ownership unchanged; Decode/Commit hooks retained; " + references + " references resolved.");
        }
    }
}
