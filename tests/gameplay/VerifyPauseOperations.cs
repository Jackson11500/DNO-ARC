using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

class VerifyPauseOperations
{
    static int checks;
    static void Check(bool ok, string why) { if (!ok) throw new Exception(why); checks++; }
    static IEnumerable<TypeDefinition> Types(TypeDefinition t) { yield return t; foreach (var n in t.NestedTypes) foreach (var c in Types(n)) yield return c; }
    static string Body(MethodDefinition m)
    {
        if (!m.HasBody) return ""; var code = m.Body.Instructions;
        return String.Join("\n", code.Select(i => {
            string name = i.OpCode.Name; if (i.OpCode.OperandType == OperandType.ShortInlineBrTarget) name = name.Substring(0, name.Length - 2);
            object value = i.Operand;
            if (value is Instruction) value = code.IndexOf((Instruction)value);
            if (value is Instruction[]) value = String.Join(",", ((Instruction[])value).Select(v => code.IndexOf(v)));
            return name + " " + value;
        }));
    }
    static bool Call(Instruction i, string type, string name)
    { var method = i.Operand as MethodReference; return method != null && method.DeclaringType.Name == type && method.Name == name; }
    public static void Main(string[] args) { try { Run(args); } catch (Exception e) { Console.WriteLine(e); Environment.ExitCode = 1; } }
    static void Run(string[] args)
    {
        var resolver = new DefaultAssemblyResolver(); resolver.AddSearchDirectory(Path.GetDirectoryName(Path.GetFullPath(args[1])));
        foreach (string dir in args.Skip(2)) resolver.AddSearchDirectory(dir);
        var rp = new ReaderParameters { AssemblyResolver = resolver };
        using (var old = AssemblyDefinition.ReadAssembly(args[0], rp))
        using (var output = AssemblyDefinition.ReadAssembly(args[1], rp))
        {
            var prior = old.MainModule.Types.SelectMany(Types).SelectMany(t => t.Methods).ToDictionary(m => m.FullName);
            var after = output.MainModule.Types.SelectMany(Types).SelectMany(t => t.Methods).ToDictionary(m => m.FullName);
            int changed = 0;
            foreach (var entry in prior)
            {
                Check(after.ContainsKey(entry.Key), "existing method retained");
                if (Body(entry.Value) != Body(after[entry.Key]))
                { Check(entry.Value.DeclaringType.Name == "NetworkWorld" && entry.Value.Name == "Commit", "only authoritative dispatch changed"); changed++; }
            }
            Check(changed == 1, "single dispatch change");
            var beforeCommit = prior.Values.Single(m => m.DeclaringType.Name == "NetworkWorld" && m.Name == "Commit");
            var commit = after[beforeCommit.FullName]; var code = commit.Body.Instructions;
            var hook = code.Single(i => Call(i, "PauseOperations", "Commit")); int pos = code.IndexOf(hook);
            Check(code[pos - 6].OpCode == OpCodes.Ldfld && ((FieldReference)code[pos - 6].Operand).Name == "sessionSpeed", "room speed read at authoritative dispatch");
            Check(code[pos - 4].OpCode == OpCodes.Ldfld && ((FieldReference)code[pos - 4].Operand).Name == "world", "same native world");
            Check(code[pos - 2].OpCode == OpCodes.Ldftn && ((MethodReference)code[pos - 2].Operand).Name == "Resolve", "same network identity resolver");
            hook.OpCode = OpCodes.Callvirt;
            hook.Operand = beforeCommit.Body.Instructions.Single(i => Call(i, "BuildingManagementCommands", "Commit")).Operand;
            for (int i = 0; i < 7; i++) code.RemoveAt(pos - 7);
            Check(Body(beforeCommit) == Body(commit), "all original authority/failure/FIFO dispatch is preserved");
            foreach (var entry in after.Where(e => !prior.ContainsKey(e.Key)))
            {
                var m = entry.Value; var root = m.DeclaringType;
                while (root.IsNested) root = root.DeclaringType;
                Check(root.Name == "PauseOperations" || root.Name == "NativeLimitedJob", "helpers limited to two type trees");
                if (!m.HasBody) continue;
                foreach (var i in m.Body.Instructions)
                {
                    if (i.Operand is Instruction) Check(m.Body.Instructions.Contains((Instruction)i.Operand), "branch inside method");
                    var target = i.Operand as MethodReference;
                    if (target != null)
                    {
                        Check(target.Resolve() != null, "helper target resolves: " + target);
                        Check(!(target.Name == "Update" && target.DeclaringType.Namespace.StartsWith("Systems")), "no native system update");
                        Check(target.DeclaringType.Name != "DeadProcessor" && target.Name != "Send" && target.Name != "Submit", "no replica simulation or new protocol");
                    }
                    var field = i.Operand as FieldReference; if (field != null) Check(field.Resolve() != null, "field resolves");
                }
            }
            var context = output.MainModule.Types.Single(t => t.Name == "PauseOperations").NestedTypes.Single(t => t.Name == "Context");
            var finish = context.Methods.Single(m => m.Name == "Finish");
            var ordered = finish.Body.Instructions.Select(i => i.Operand as MethodReference).Where(m => m != null && m.DeclaringType.Name == "Context").Select(m => m.Name).ToArray();
            var phases = new[] { "CancelTraining", "ReleaseResidents", "ReleaseWorkers", "ClearModifiers", "ReleaseMarket", "Destroy", "RecalculateModifiers" };
            Check(ordered.Where(phases.Contains).SequenceEqual(phases), "native pre-cleanup, destruction and recalculation order");
            var manual = context.Methods.Single(m => m.Name == "ManualRequest");
            Check(manual.Body.Instructions.Any(i => i.Operand is FieldReference && ((FieldReference)i.Operand).Name == "FromDamage"), "combat destroy requests excluded");
            Check(!output.MainModule.AssemblyReferences.Any(a => a.Name == "PauseOperationsHelper"), "no external helper DLL dependency");
            Check(old.MainModule.Resources.Count == output.MainModule.Resources.Count, "no simulation policy added");
            foreach (var resource in old.MainModule.Resources.OfType<EmbeddedResource>())
                Check(resource.GetResourceData().SequenceEqual(output.MainModule.Resources.OfType<EmbeddedResource>().Single(r => r.Name == resource.Name).GetResourceData()), "policy/schema resource unchanged");
        }
        Console.WriteLine("PASS PauseOperations IL: " + checks + " checks, one host dispatch changed; input, replica and simulation policy unchanged.");
    }
}
