using System;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

public static partial class PatchAdapter
{
    static void Check(bool ok, string reason)
    {
        if (!ok) throw new InvalidOperationException("Resident capture IL changed: " + reason);
    }

    static bool Uses(Instruction i, string type, string name)
    {
        var member = i.Operand as MemberReference;
        return member != null && member.DeclaringType != null &&
            member.DeclaringType.Name == type && member.Name == name;
    }

    static MethodDefinition Scratch(string name)
    {
        return types["DnoCoop.GameAdapter.ResidentScratch"].Methods.Single(m => m.Name == name);
    }

    // Clone only the private reader, keeping the public overload, all callers
    // outside this one hot loop, and the original constructor path untouched.
    static MethodDefinition Reader(TypeDefinition replica)
    {
        var original = replica.Methods.Single(m => m.Name == "Capture" && m.Parameters.Count == 4);
        var outer = replica.Methods.Single(m => m.Name == "Capture" && m.Parameters.Count == 3);
        var code = outer.Body.Instructions;
        Check(original.HasThis && original.Parameters[3].ParameterType.MetadataType == MetadataType.Boolean &&
            code.Count == 7 && code[4].OpCode == OpCodes.Ldc_I4_0 && code[5].Operand == original, "reservation flag");
        string[] written = { "Kind", "Citizen", "Male", "ObjectId", "Parent", "State",
            "ViewId", "ViewLayer", "ResidentFlags", "CrewOwner" };
        var spawn = original.ReturnType.Resolve();
        Check(spawn.FullName == "DnoCoop.Core.SpawnRecord" &&
            spawn.Fields.Where(f => !f.IsStatic).Select(f => f.Name).OrderBy(x => x).SequenceEqual(
                written.Concat(new[] { "CrewCount", "Mission", "Indicator" }).OrderBy(x => x)), "field coverage");
        Check(original.Body.Instructions.Where(i => i.OpCode == OpCodes.Stfld)
            .Select(i => (FieldReference)i.Operand).Where(f => f.DeclaringType.FullName == spawn.FullName)
            .Select(f => f.Name).SequenceEqual(written), "resident initializer");

        var reader = new MethodDefinition("CaptureMetadataCandidate", MethodAttributes.Assembly | MethodAttributes.HideBySig,
            original.ReturnType);
        replica.Methods.Add(reader);
        foreach (var p in original.Parameters) reader.Parameters.Add(new ParameterDefinition(p.Name, p.Attributes, p.ParameterType));
        var spare = new ParameterDefinition("spare", ParameterAttributes.None, new ByReferenceType(original.ReturnType));
        reader.Parameters.Add(spare);
        CopyBody(original, reader, original.Body.Instructions);
        // Some crew paths branch straight to newobj. Preserve its identity as
        // the target and acquire the candidate only after validation succeeds.
        var acquire = reader.Body.Instructions.Single(i => i.OpCode == OpCodes.Newobj && Uses(i, "SpawnRecord", ".ctor"));
        acquire.OpCode = OpCodes.Ldarg;
        acquire.Operand = spare;
        reader.Body.GetILProcessor().InsertAfter(acquire, Instruction.Create(OpCodes.Call, Scratch("Take")));
        return reader;
    }

    static void Patch()
    {
        var state = target.GetType("DnoCoop.GameAdapter.NetworkWorld").NestedTypes.Single(t => t.Name.StartsWith("<CaptureSlice>"));
        var move = state.Methods.Single(m => m.Name == "MoveNext");
        var code = move.Body.Instructions;
        var captures = code.Where(i => Uses(i, "ResidentReplica", "Capture")).ToArray();
        var compare = code.Single(i => Uses(i, "SpawnRecord", "SameMetadata"));
        var capture = captures.Last();
        var found = compare.Previous.Previous.Previous;
        Check(captures.Length == 3 && capture.OpCode == OpCodes.Callvirt &&
            compare.OpCode == OpCodes.Callvirt && compare.Next.OpCode == OpCodes.Brtrue &&
            found.OpCode == OpCodes.Brfalse && found.Operand == compare.Next.Next &&
            found.Previous.Operand is MethodReference && ((MethodReference)found.Previous.Operand).Name == "TryGetValue" &&
            capture.Next.OpCode == OpCodes.Stloc_S && capture.Next.Operand == compare.Previous.Previous.Operand &&
            Uses(capture.Next.Next.Next, "NetworkWorld", "residentMetadata") &&
            ((FieldReference)compare.Next.Next.Next.Operand).Name.StartsWith("<metadataBudget>"), "metadata branch");
        var reader = Reader(target.GetType("DnoCoop.GameAdapter.ResidentReplica"));
        var slot = new FieldDefinition("residentCandidate", FieldAttributes.Private, reader.ReturnType);
        state.Fields.Add(slot);
        var il = move.Body.GetILProcessor();
        il.InsertBefore(capture, Instruction.Create(OpCodes.Ldc_I4_0)); // existing reservation flag
        foreach (var call in new[] { capture, compare })
        {
            il.InsertBefore(call, Instruction.Create(OpCodes.Ldarg_0));
            il.InsertBefore(call, Instruction.Create(OpCodes.Ldflda, slot));
        }
        capture.Operand = reader;
        compare.OpCode = OpCodes.Call;
        compare.Operand = Scratch("Compare");
    }

    public static void Main(string[] args)
    {
        using (var resolver = new DefaultAssemblyResolver())
        {
            foreach (string dir in args.Skip(3)) resolver.AddSearchDirectory(dir);
            var rp = new ReaderParameters { AssemblyResolver = resolver };
            using (var adapter = AssemblyDefinition.ReadAssembly(args[0], rp))
            using (var helper = AssemblyDefinition.ReadAssembly(args[1], rp))
            {
                target = adapter.MainModule;
                Check(adapter.Name.Name == "DnoCoop.GameAdapter" &&
                    target.GetType("DnoCoop.GameAdapter.ResidentScratch") == null, "input");
                Merge(helper.MainModule.GetType("DnoCoop.GameAdapter.ResidentScratch"));
                Patch();
                Check(!target.AssemblyReferences.Any(a => a.Name == helper.Name.Name), "helper dependency");
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(args[2])));
                target.Mvid = Guid.NewGuid();
                adapter.Write(args[2]);
            }
        }
    }
}
