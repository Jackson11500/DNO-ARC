using System;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

static class VerifyResidentCapture
{
    static void Check(bool ok, string why) { if (!ok) throw new Exception(why); }
    static bool Uses(Instruction i, string type, string name)
    {
        var member = i.Operand as MemberReference;
        return member != null && member.DeclaringType != null &&
            member.DeclaringType.Name == type && member.Name == name;
    }
    static string Body(MethodDefinition m)
    {
        if (!m.HasBody) return "";
        var code = m.Body.Instructions;
        Func<Instruction,int> index = i => i == null ? -1 : code.IndexOf(i);
        return String.Join("\n", code.Select(i => i.OpCode.Name + " " +
            (i.Operand is Instruction ? index((Instruction)i.Operand).ToString() :
            i.Operand is Instruction[] ? String.Join(",", ((Instruction[])i.Operand).Select(index)) : Convert.ToString(i.Operand)))
            .Concat(m.Body.ExceptionHandlers.Select(h => String.Join(",", h.HandlerType, h.CatchType,
                index(h.TryStart), index(h.TryEnd), index(h.HandlerStart), index(h.HandlerEnd), index(h.FilterStart)))));
    }
    static void Run(string[] args)
    {
        const string dll = "DnoCoop.GameAdapter.dll";
        using (var old = ModuleDefinition.ReadModule(Path.Combine(args[0], dll)))
        using (var next = ModuleDefinition.ReadModule(Path.Combine(args[1], dll)))
        using (var final = ModuleDefinition.ReadModule(Path.Combine(args[2], dll)))
        {
            var iterator = next.GetType("DnoCoop.GameAdapter.NetworkWorld").NestedTypes.Single(t => t.Name.StartsWith("<CaptureSlice>"));
            var move = iterator.Methods.Single(m => m.Name == "MoveNext");
            var slot = iterator.Fields.Single(f => f.Name == "residentCandidate");
            var helper = next.GetType("DnoCoop.GameAdapter.ResidentScratch");
            Check(slot.IsPrivate && !slot.IsStatic && slot.FieldType.Name == "SpawnRecord" && helper.Fields.Count == 0, "slot ownership");
            var reader = next.GetType("DnoCoop.GameAdapter.ResidentReplica").Methods.Single(m => m.Name == "CaptureMetadataCandidate");
            var original = reader.DeclaringType.Methods.Single(m => m.Name == "Capture" && m.Parameters.Count == 4);
            var methods = next.GetTypes().SelectMany(t => t.Methods).ToDictionary(m => m.FullName);
            var output = final.GetTypes().SelectMany(t => t.Methods).ToDictionary(m => m.FullName);
            foreach (var m in helper.Methods.Concat(new[] { reader, move, original }))
                Check(Body(m) == Body(output[m.FullName]), "final method changed " + m.FullName);
            Check(!final.AssemblyReferences.Any(a => a.Name == "ResidentScratch") &&
                helper.Methods.Single(m => m.Name == "Compare").Body.Instructions.Count(i => Uses(i, "SpawnRecord", "SameMetadata")) == 1,
                "inline helper and original comparison");

            // Undo the two call substitutions in memory, then compare all
            // branches, calls, stores, yields and exception boundaries.
            var code = move.Body.Instructions;
            var previous = old.GetTypes().SelectMany(t => t.Methods).Single(m => m.FullName == move.FullName).Body.Instructions;
            var capture = code.Single(i => i.Operand == reader);
            var compare = code.Single(i => Uses(i, "ResidentScratch", "Compare"));
            Check(code.Count(i => i.Operand == slot) == 2 && capture.OpCode == OpCodes.Callvirt &&
                compare.OpCode == OpCodes.Call && capture.Previous.Previous.Previous.OpCode == OpCodes.Ldc_I4_0 &&
                Uses(capture.Next.Next.Next, "NetworkWorld", "residentMetadata") && compare.Next.OpCode == OpCodes.Brtrue,
                "metadata capture and compare");
            foreach (var call in new[] { capture, compare })
            {
                Check(call.Previous.OpCode == OpCodes.Ldflda && call.Previous.Operand == slot &&
                    call.Previous.Previous.OpCode == OpCodes.Ldarg_0, "same iterator by reference");
                code.Remove(call.Previous); code.Remove(call.Previous);
            }
            code.Remove(capture.Previous);
            capture.Operand = previous.Last(i => Uses(i, "ResidentReplica", "Capture")).Operand;
            compare.OpCode = OpCodes.Callvirt;
            compare.Operand = previous.Single(i => Uses(i, "SpawnRecord", "SameMetadata")).Operand;
            var take = reader.Body.Instructions.Single(i => Uses(i, "ResidentScratch", "Take"));
            Check(take.Previous.OpCode == OpCodes.Ldarg && take.Previous.Operand == reader.Parameters[4] &&
                reader.Parameters[4].ParameterType.IsByReference, "candidate acquisition");
            take.Previous.OpCode = OpCodes.Newobj;
            take.Previous.Operand = original.Body.Instructions.Single(i => Uses(i, "SpawnRecord", ".ctor")).Operand;
            reader.Body.Instructions.Remove(take);
            Check(Body(reader) == Body(original), "resident validation or initialization changed");
            foreach (var m in old.GetTypes().SelectMany(t => t.Methods))
            {
                Check(Body(m) == Body(methods[m.FullName]), "unexpected change " + m.FullName);
                methods.Remove(m.FullName);
            }
            Check(methods.Count == 3 && methods.Values.All(m => m == reader || m.DeclaringType == helper), "unexpected method");
        }
        Console.WriteLine("PASS resident capture IL: isolated metadata calls, per-iterator slot, original construction and comparison, other methods unchanged.");
    }
    static void Main(string[] args) { try { Run(args); } catch (Exception e) { Console.WriteLine(e); Environment.ExitCode = 1; } }
}
