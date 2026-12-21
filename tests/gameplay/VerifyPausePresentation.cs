using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

class VerifyPausePresentation
{
    static int checks;
    static void Check(bool ok, string why) { if (!ok) throw new Exception(why); checks++; }
    static IEnumerable<TypeDefinition> Types(TypeDefinition t)
    { yield return t; foreach (var child in t.NestedTypes) foreach (var item in Types(child)) yield return item; }
    static MethodDefinition M(AssemblyDefinition a, string type, string method)
    { return a.MainModule.Types.Single(t => t.Name == type).Methods.Single(m => m.Name == method); }
    static bool Call(Instruction i, string type, string name)
    { var m = i.Operand as MethodReference; return m != null && m.DeclaringType.Name == type && m.Name == name; }
    static string Body(MethodDefinition m)
    {
        if (!m.HasBody) return ""; var code = m.Body.Instructions;
        return String.Join("\n", code.Select(i => {
            string op = i.OpCode.Name; if (i.OpCode.OperandType == OperandType.ShortInlineBrTarget) op = op.Substring(0, op.Length - 2);
            object v = i.Operand;
            if (v is Instruction) v = code.IndexOf((Instruction)v);
            if (v is Instruction[]) v = String.Join(",", ((Instruction[])v).Select(x => code.IndexOf(x)));
            return op + " " + v;
        }));
    }
    public static void Main(string[] args) { try { Run(args); } catch (Exception e) { Console.WriteLine(e); Environment.ExitCode = 1; } }
    static void Run(string[] args)
    {
        if (args.Length < 2) throw new ArgumentException("original adapter, patched adapter, resolver directories...");
        var resolver = new DefaultAssemblyResolver(); resolver.AddSearchDirectory(Path.GetDirectoryName(Path.GetFullPath(args[1])));
        foreach (string dir in args.Skip(2)) resolver.AddSearchDirectory(dir);
        var rp = new ReaderParameters { AssemblyResolver = resolver };
        using (var before = AssemblyDefinition.ReadAssembly(args[0], rp))
        using (var after = AssemblyDefinition.ReadAssembly(args[1], rp))
        {
            var prior = before.MainModule.Types.SelectMany(Types).SelectMany(t => t.Methods).ToDictionary(m => m.FullName);
            var current = after.MainModule.Types.SelectMany(Types).SelectMany(t => t.Methods).ToDictionary(m => m.FullName);
            int modified = 0;
            foreach (var method in prior.Values)
            {
                Check(current.ContainsKey(method.FullName), "existing method remains");
                if (Body(method) != Body(current[method.FullName]))
                { Check(method.DeclaringType.Name == "NetworkWorld" && method.Name == "CaptureInput", "only capture bridge changed"); modified++; }
            }
            Check(modified == 1, "exactly one existing method changed");
            foreach (var method in current.Values.Where(m => !prior.ContainsKey(m.FullName)))
            {
                Check(method.DeclaringType.Name == "PausedHudInput", "new code stays in dedicated helper");
                foreach (var i in method.Body.Instructions)
                {
                    if (i.Operand is Instruction) Check(method.Body.Instructions.Contains((Instruction)i.Operand), "helper branch target valid");
                    var call = i.Operand as MethodReference;
                    if (call != null)
                    {
                        Check(call.Resolve() != null, "resolved helper method " + call.FullName);
                        Check(call.Name != "Update" && call.Name != "Send" && call.Name != "Submit" && call.DeclaringType.Name != "Protocol", "no native simulation tick or shared request");
                    }
                    var field = i.Operand as FieldReference; if (field != null) Check(field.Resolve() != null, "resolved helper field");
                }
            }
            var capture = M(after, "NetworkWorld", "CaptureInput");
            var original = capture.Body.Instructions.Single(i => Call(i, "HudIndicatorsWorld", "Consume"));
            var fallback = capture.Body.Instructions.Single(i => Call(i, "PausedHudInput", "Consume"));
            Check(capture.Body.Instructions.IndexOf(original) < capture.Body.Instructions.IndexOf(fallback), "guest snapshot handling always precedes host fallback");
            Check(fallback.Next.OpCode == OpCodes.Brfalse, "same original consume-and-destroy branch");
            var inserted = capture.Body.Instructions.Skip(capture.Body.Instructions.IndexOf(original) + 1).Take(capture.Body.Instructions.IndexOf(fallback) - capture.Body.Instructions.IndexOf(original)).ToArray();
            Check(inserted.Count(i => Call(i, "NetworkWorld", "get_CinematicGameplayFrozen")) == 1, "movie state supplied to local fallback");
            Check(inserted.Count(i => i.Operand is FieldReference && ((FieldReference)i.Operand).Name == "commands") == 1 && inserted.Any(i => i.OpCode == OpCodes.Cgt_Un), "authoritative adapter presence supplied as host role");
            foreach (var i in inserted) capture.Body.Instructions.Remove(i);
            Check(Body(M(before, "NetworkWorld", "CaptureInput")) == Body(capture), "capture ordering, native filter and one-time destruction otherwise byte-for-byte IL equivalent");
            var helper = after.MainModule.Types.Single(t => t.Name == "PausedHudInput");
            var consume = helper.Methods.Single(m => m.Name == "Consume");
            var recognized = consume.Body.Instructions.Select(i => i.Operand as GenericInstanceMethod).Where(m => m != null && m.Name == "HasComponent" && m.GenericArguments[0].Name.StartsWith("ClickUI")).Select(m => m.GenericArguments[0].Name).ToArray();
            Check(recognized.OrderBy(n => n).SequenceEqual(new[] { "ClickUIIndicatorLeftCommand", "ClickUIIndicatorRightCommand" }), "only city status clicks are consumed");
            Check(consume.Body.Instructions.Any(i => Call(i, "UiIndicatorsBufferSingleton", "InnerEventsCount")), "native row kind/count decides available destinations");
            Check(consume.Body.Instructions.Any(i => i.Operand is FieldReference && ((FieldReference)i.Operand).Name == "lastClickedIndex" && i.OpCode == OpCodes.Stfld), "native cursor persists across normal/pause clicks");
            foreach (string[] pair in new[] { new[] { "Reference", "references", "Entity" }, new[] { "Position", "positions", "float2" } })
            {
                var read = helper.Methods.Single(m => m.Name == pair[0]); var code = read.Body.Instructions;
                Check(code.Count == 5 && code[0].OpCode == OpCodes.Ldarg_0 && code[1].OpCode == OpCodes.Ldflda &&
                    ((FieldReference)code[1].Operand).Name == pair[1] && code[2].OpCode == OpCodes.Ldarg_1 &&
                    code[3].OpCode == OpCodes.Call && code[4].OpCode == OpCodes.Ret, "narrow native row read binding " + pair[0]);
                var item = (MethodReference)code[3].Operand;
                Check(item.Name == "get_Item" && item.DeclaringType.Name == "UnsafeList`1" && ((GenericInstanceType)item.DeclaringType).GenericArguments[0].Name == pair[2], "same original generic get_Item " + pair[0]);
            }
            Check(before.MainModule.Resources.Count == after.MainModule.Resources.Count, "no policy resources added");
            foreach (var resource in before.MainModule.Resources.OfType<EmbeddedResource>())
                Check(resource.GetResourceData().SequenceEqual(after.MainModule.Resources.OfType<EmbeddedResource>().Single(r => r.Name == resource.Name).GetResourceData()), "system/policy/schema resource unchanged " + resource.Name);
            Check(!after.MainModule.AssemblyReferences.Any(a => a.Name == "PausedHudInput"), "no build-helper dependency");
        }
        Console.WriteLine("PASS PausePresentation IL: " + checks + " checks; only CaptureInput bridge changed, native simulation and policy unchanged.");
    }
}
