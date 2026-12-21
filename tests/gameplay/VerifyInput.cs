using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using Mono.Cecil;
using Mono.Cecil.Cil;

class VerifyInput
{
    static IEnumerable<TypeDefinition> Types(TypeDefinition type)
    { yield return type; foreach (var child in type.NestedTypes) foreach (var item in Types(child)) yield return item; }
    static string Body(MethodDefinition method)
    {
        if (!method.HasBody) return "";
        var code = method.Body.Instructions;
        return String.Join("\n", code.Select(i =>
        {
            string op = i.OpCode.Name;
            if (i.OpCode.OperandType == OperandType.ShortInlineBrTarget) op = op.Substring(0, op.Length - 2);
            string arg = i.Operand == null ? "" : i.Operand.ToString();
            if (i.Operand is Instruction) arg = code.IndexOf((Instruction)i.Operand).ToString();
            if (i.Operand is Instruction[]) arg = String.Join(",", ((Instruction[])i.Operand).Select(x => code.IndexOf(x)));
            return op + " " + arg;
        }));
    }
    static void Check(bool value, string message) { if (!value) throw new Exception(message); }
    static void Main(string[] args)
    {
        try
        {
            var resolver = new DefaultAssemblyResolver();
            foreach (string dir in args.Skip(1)) resolver.AddSearchDirectory(dir);
            var rp = new ReaderParameters { AssemblyResolver = resolver };
            var expected = new HashSet<string> { "ReplicaGate.FilterInput", "LocalConstructionPreview.Consume", "NetworkSession.NotifyResult" };
            int count = 0, references = 0;
            foreach (string name in new[] { "Core", "Transport", "GameAdapter", "Runtime" })
            using (var before = AssemblyDefinition.ReadAssembly(Path.Combine(args[0], "DnoCoop." + name + ".dll"), rp))
            using (var after = AssemblyDefinition.ReadAssembly(Path.Combine(args[1], "DnoCoop." + name + ".dll"), rp))
            {
                Check(!after.MainModule.AssemblyReferences.Any(a => a.Name == "InputSupport"), "Leaked helper dependency");
                foreach (var resource in before.MainModule.Resources.OfType<EmbeddedResource>())
                {
                    var match = after.MainModule.Resources.OfType<EmbeddedResource>().Single(r => r.Name == resource.Name);
                    Check(resource.GetResourceData().SequenceEqual(match.GetResourceData()), "Changed resource/policy: " + resource.Name);
                }
                var methods = after.MainModule.Types.SelectMany(Types).SelectMany(t => t.Methods).ToDictionary(m => m.FullName);
                var changed = new HashSet<string>();
                foreach (var method in before.MainModule.Types.SelectMany(Types).SelectMany(t => t.Methods))
                {
                    count++;
                    Check(methods.ContainsKey(method.FullName), "Lost method: " + method.FullName);
                    if (Body(method) != Body(methods[method.FullName]))
                    {
                        string label = method.DeclaringType.Name + "." + method.Name;
                        Check(expected.Remove(label), "Unexpected change: " + label);
                        changed.Add(method.FullName);
                        Console.WriteLine("CHANGED " + label);
                    }
                    else methods.Remove(method.FullName);
                }
                foreach (var method in methods.Values.Where(m => m.HasBody))
                {
                    if (!changed.Contains(method.FullName))
                        Check(method.DeclaringType.FullName.StartsWith("DnoCoop.GameAdapter.InputSupport", StringComparison.Ordinal), "Unexpected added method");
                    var code = new HashSet<Instruction>(method.Body.Instructions);
                    foreach (var instruction in code)
                    {
                        if (instruction.Operand is Instruction) Check(code.Contains((Instruction)instruction.Operand), "Invalid branch");
                        if (instruction.Operand is Instruction[]) Check(((Instruction[])instruction.Operand).All(code.Contains), "Invalid switch");
                        var call = instruction.Operand as MethodReference;
                        var field = instruction.Operand as FieldReference;
                        if (call != null) { Check(call.Resolve() != null, "Unresolved method: " + call); references++; }
                        if (field != null) { Check(field.Resolve() != null, "Unresolved field: " + field); references++; }
                    }
                    foreach (var handler in method.Body.ExceptionHandlers)
                        Check(code.Contains(handler.TryStart) && code.Contains(handler.HandlerStart), "Invalid exception block");
                }
                if (name == "GameAdapter")
                {
                    var helper = after.MainModule.Types.Single(t => t.Name == "InputSupport");
                    var calls = helper.Methods.Where(m => m.HasBody).SelectMany(m => m.Body.Instructions)
                        .Select(i => i.Operand as MethodReference).Where(m => m != null).ToArray();
                    // The new handler is a local command translation, never a construction
                    // executor, transport sender, or switch that enables native systems.
                    Check(!calls.Any(m => m.Name == "Commit" || m.Name == "set_Enabled" || m.DeclaringType.Name == "ConstructionSystem" ||
                        m.DeclaringType.Namespace.StartsWith("DnoCoop.Transport", StringComparison.Ordinal)), "Input bypassed authority");
                    var consume = after.MainModule.Types.Single(t => t.Name == "LocalConstructionPreview").Methods.Single(m => m.Name == "Consume");
                    Check(consume.Body.Instructions.Count(i => i.Operand is MethodReference && ((MethodReference)i.Operand).Name == "PrepareCopy") == 1,
                        "Copy handler missing or duplicated");
                    // Existing host recipe/resource checks and all network execution methods
                    // are covered by the strict before/after comparison above.
                }
            }
            Check(expected.Count == 0, "Missing intended changes: " + String.Join(",", expected));
            Console.WriteLine("PASS " + count + " existing methods compared; exactly 3 entry points changed; " + references + " references resolved.");
            Console.WriteLine("PASS native system policy, protocol, host commit paths and guest HUD handler unchanged.");
        }
        catch (Exception e) { Console.WriteLine(e); Environment.ExitCode = 1; }
    }
}
