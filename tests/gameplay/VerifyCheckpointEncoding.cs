using System;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

static class VerifyCheckpointEncoding
{
    const string Helper = "DnoCoop.GameAdapter.CheckpointEncoding";
    const string Adapter = "DnoCoop.GameAdapter.dll";

    static void Check(bool ok, string reason) { if (!ok) throw new Exception(reason); }

    static bool Calls(Instruction i, string type, string name)
    {
        var method = i.Operand as MethodReference;
        return method != null && method.DeclaringType.FullName == type && method.Name == name;
    }

    static string Body(MethodDefinition method)
    {
        if (!method.HasBody) return "";
        var code = method.Body.Instructions;
        return String.Join("\n", code.Select(i => i.OpCode.Name + " " + (i.Operand is Instruction ?
            code.IndexOf((Instruction)i.Operand).ToString() : i.Operand is Instruction[] ?
            String.Join(",", ((Instruction[])i.Operand).Select(b => code.IndexOf(b))) : Convert.ToString(i.Operand))));
    }

    static void CheckSite(MethodDefinition before, MethodDefinition after, string name)
    {
        var old = before.Body.Instructions;
        var get = old.Single(i => Calls(i, "System.Text.Encoding", "get_UTF8"));
        var bytes = old.Single(i => Calls(i, "System.Text.Encoding", "GetBytes"));
        var hook = after.Body.Instructions.Single(i => Calls(i, Helper, name));
        Check(hook.OpCode == OpCodes.Call && hook.Previous.OpCode == get.Next.OpCode, name + " input");
        // Normalize only the old conversion to the new call in this in-memory
        // reference. The load, remaining control flow and validation must match.
        var il = before.Body.GetILProcessor();
        var input = get.Next;
        Check(old.IndexOf(bytes) - old.IndexOf(input) == (name == "Bootstrap" ? 4 : 2), name + " conversion");
        il.Remove(get);
        while (input.Next != bytes) il.Remove(input.Next);
        bytes.OpCode = hook.OpCode;
        bytes.Operand = hook.Operand;
        Check(Body(before) == Body(after), name + " unrelated capture changes");
    }

    static void Run(string[] args)
    {
        using (var old = ModuleDefinition.ReadModule(Path.Combine(args[2], Adapter)))
        using (var stage = ModuleDefinition.ReadModule(Path.Combine(args[3], Adapter)))
        using (var final = ModuleDefinition.ReadModule(Path.Combine(args[0], Adapter)))
        {
            Check(old.GetType(Helper) == null && stage.GetType(Helper) != null && final.GetType(Helper) != null,
                "checkpoint writer must be merged exactly at this stage");
            Check(!stage.AssemblyReferences.Select(r => r.FullName).Except(old.AssemblyReferences.Select(r => r.FullName)).Any(),
                "new reference");
            var methods = stage.GetTypes().SelectMany(t => t.Methods).ToDictionary(m => m.FullName);
            var published = final.GetTypes().SelectMany(t => t.Methods).ToDictionary(m => m.FullName);
            int changes = 0;
            foreach (var previous in old.GetTypes().SelectMany(t => t.Methods))
            {
                var current = methods[previous.FullName];
                if (Body(previous) == Body(current)) continue;
                string site = previous.DeclaringType.Name + "." + previous.Name;
                Check(site == "BootstrapCodec.Encode" || site == "CoopCheckpoint.Capture", "changed " + site);
                CheckSite(previous, current, site == "BootstrapCodec.Encode" ? "Bootstrap" : "Replica");
                Check(Body(current) == Body(published[current.FullName]), "lost hook " + site);
                changes++;
            }
            Check(changes == 2, "expected exactly two encoding sites");
            var replica = stage.GetType(Helper).Methods.Single(m => m.Name == "Replica").Body.Instructions;
            Check(replica.Any(i => Calls(i, "Newtonsoft.Json.JsonConvert", "get_DefaultSettings")) &&
                replica.Any(i => Calls(i, "Newtonsoft.Json.JsonSerializer", "CreateDefault")) &&
                replica.Any(i => Calls(i, "Newtonsoft.Json.JsonSerializer", "Create")), "serializer gates");
            var write = stage.GetType(Helper).NestedTypes.Single(t => t.Name == "FogCells")
                .Methods.Single(m => m.Name == "WriteJson").Body.Instructions;
            Check(write.Any(i => i.Operand is FieldReference && ((FieldReference)i.Operand).Name == "Explored") &&
                write.Any(i => i.Operand is FieldReference && ((FieldReference)i.Operand).Name == "Visible") &&
                write.Any(i => Calls(i, "Newtonsoft.Json.JsonWriter", "WriteValue") &&
                    ((MethodReference)i.Operand).Parameters.Single().ParameterType.FullName == "System.Int32") &&
                !write.Any(i => i.OpCode == OpCodes.Box), "two signed Int32 fog arrays without boxing");
            foreach (var method in methods.Values.Where(m => m.DeclaringType.FullName.StartsWith(Helper)))
            {
                Check(Body(method) == Body(published[method.FullName]), "writer changed later");
                foreach (var call in method.Body.Instructions.Select(i => i.Operand).OfType<MethodReference>())
                    Check(!call.DeclaringType.FullName.StartsWith("Unity") &&
                        !call.DeclaringType.FullName.StartsWith("System.Threading") &&
                        !call.DeclaringType.FullName.StartsWith("System.IO.File") &&
                        call.DeclaringType.FullName != "System.IO.MemoryStream" &&
                        (call.DeclaringType.FullName != "Newtonsoft.Json.JsonConvert" ||
                            call.Name == "get_DefaultSettings"),
                        "unexpected writer call " + call.FullName);
            }
        }
    }

    static void Main(string[] args)
    {
        try { Run(args); Console.WriteLine("PASS two checkpoint JSON encoding sites. Capture, native files and decode retained."); }
        catch (Exception e) { Console.WriteLine(e); Environment.ExitCode = 1; }
    }
}
