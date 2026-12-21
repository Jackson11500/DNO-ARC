using System;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

public static partial class PatchAdapter
{
    static void Check(bool ok, string name)
    {
        if (!ok) throw new InvalidOperationException("Checkpoint validation IL changed: " + name);
    }
    public static void Main(string[] args)
    {
        using (var resolver = new DefaultAssemblyResolver())
        {
            foreach (var path in args.Skip(3)) resolver.AddSearchDirectory(path);
            var rp = new ReaderParameters { AssemblyResolver = resolver };
            using (var asm = AssemblyDefinition.ReadAssembly(args[0], rp))
            using (var helper = AssemblyDefinition.ReadAssembly(args[1], rp))
            {
                const string ns = "DnoCoop.GameAdapter.";
                target = asm.MainModule;
                Check(asm.Name.Name == "DnoCoop.GameAdapter" && target.GetType(ns + "CheckpointFog") == null, "input");
                var commit = target.GetType(ns + "PreparedCheckpoint").Methods.Single(m => m.Name == "Commit");
                var parse = target.GetType(ns + "ReplicaWireValidator").Methods.Single(m => m.Name == "Parse");
                var call = commit.Body.Instructions.Single(i => i.Operand == parse);
                Check(call.OpCode == OpCodes.Call && call.Next.OpCode == OpCodes.Pop &&
                    call.Previous.Operand.ToString().Contains("BootstrapWorkflow::Hash") &&
                    commit.Body.Instructions.Any(i => i.Offset < call.Offset && i.Operand is MethodReference &&
                        i.Operand.ToString().Contains("BootstrapCodec::Decode")) &&
                    commit.Body.Instructions.Any(i => i.Offset > call.Offset && i.Operand is MethodReference &&
                        i.Operand.ToString().Contains("CheckpointStorage::Commit")), "discarded Parse result");
                Merge(helper.MainModule.GetType(ns + "CheckpointFog"));
                call.Operand = types[ns + "CheckpointFog"].Methods.Single(m => m.Name == "ValidateCommit");
                call.Next.OpCode = OpCodes.Nop;
                Check(!target.AssemblyReferences.Any(r => r.Name == helper.Name.Name), "helper dependency");
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(args[2])));
                target.Mvid = Guid.NewGuid();
                asm.Write(args[2]);
            }
        }
    }
}
