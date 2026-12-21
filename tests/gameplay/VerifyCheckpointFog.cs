using System;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

static class VerifyCheckpointFog
{
    const string Prefix = "DnoCoop.GameAdapter.";
    static void Assert(bool ok, string name) { if (!ok) throw new Exception(name); }
    static string Body(MethodDefinition m)
    {
        if (!m.HasBody) return "";
        var code = m.Body.Instructions;
        return String.Join("\n", code.Select(i => i.OpCode.Name + " " + (i.Operand is Instruction ?
            code.IndexOf((Instruction)i.Operand).ToString() : i.Operand is Instruction[] ?
            String.Join(",", ((Instruction[])i.Operand).Select(b => code.IndexOf(b))) : Convert.ToString(i.Operand))));
    }
    static void Run(string[] args)
    {
        const string file = "DnoCoop.GameAdapter.dll";
        using (var input = ModuleDefinition.ReadModule(Path.Combine(args[0],file)))
        using (var stage = ModuleDefinition.ReadModule(Path.Combine(args[1],file)))
        using (var final = ModuleDefinition.ReadModule(Path.Combine(args[2],file)))
        {
            var patched = stage.GetTypes().SelectMany(t => t.Methods).ToDictionary(m => m.FullName);
            var shipped = final.GetTypes().SelectMany(t => t.Methods).ToDictionary(m => m.FullName);
            int changes = 0;
            foreach (var old in input.GetTypes().SelectMany(t => t.Methods))
            {
                var now = patched[old.FullName];
                if (Body(old) == Body(now)) continue;
                Assert(old.DeclaringType.FullName == Prefix+"PreparedCheckpoint" && old.Name == "Commit","scope "+old);
                Assert(Body(now) == Body(shipped[old.FullName]), "commit changed later");
                var left = old.Body.Instructions;
                var right = now.Body.Instructions;
                Assert(left.Count == right.Count, "extra changes");
                var call = left.Single(i => Convert.ToString(i.Operand).Contains("ReplicaWireValidator::Parse"));
                int index = left.IndexOf(call);
                Assert(call.Next.OpCode == OpCodes.Pop && right[index].OpCode == OpCodes.Call &&
                    Convert.ToString(right[index].Operand).Contains("CheckpointFog::ValidateCommit") &&
                    right[index+1].OpCode == OpCodes.Nop, "discard-only validation");
                for (int i=0; i<left.Count; i++)
                    if (i!=index && i!=index+1)
                        Assert(left[i].OpCode == right[i].OpCode && Convert.ToString(left[i].Operand) ==
                            Convert.ToString(right[i].Operand), "hash, original bytes and storage path");
                changes++;
            }
            Assert(changes == 1, "commit site");
            var validate = final.GetType(Prefix+"CheckpointFog").Methods.Single(m=>m.Name=="ValidateCommit");
            Assert(validate.ReturnType.MetadataType == MetadataType.Void &&
                validate.Body.Instructions.Any(i => Convert.ToString(i.Operand).Contains("ReplicaWireValidator::Parse")),
                "strict parser retained");
            var callers = shipped.Values.Where(m=>m.HasBody &&
                m.Body.Instructions.Any(i=>i.Operand==validate)).ToArray();
            Assert(callers.Length == 1 && callers[0].DeclaringType.Name=="PreparedCheckpoint", "commit-only");
            foreach (var method in final.GetType(Prefix+"CheckpointFog").Methods)
            {
                Assert(Body(method)==Body(patched[method.FullName]),"helper changed");
                Assert(method.Body.Instructions.All(i=>i.OpCode!=OpCodes.Stfld && i.OpCode!=OpCodes.Stsfld &&
                    i.OpCode!=OpCodes.Stelem_I1), "no input or state writes");
            }
        }
    }
    public static void Main(string[] args)
    {
        try { Run(args); Console.WriteLine("PASS commit-only validation, original Parse/load, hash and storage unchanged."); }
        catch (Exception e) { Console.WriteLine(e); Environment.ExitCode=1; }
    }
}
