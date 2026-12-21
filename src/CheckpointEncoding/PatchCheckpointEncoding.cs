using System;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

public static partial class PatchAdapter
{
    const string Prefix = "DnoCoop.GameAdapter.";
    const string HelperType = Prefix + "CheckpointEncoding";

    static void Require(bool ok, string name)
    {
        if (!ok) throw new InvalidDataException("Checkpoint encoding hook changed: " + name);
    }

    static bool Is(Instruction i, string signature)
    {
        return i != null && i.Operand is MethodReference && ((MethodReference)i.Operand).FullName == signature;
    }

    static void Replace(MethodDefinition method, bool bootstrap)
    {
        var body = method.Body;
        var il = body.GetILProcessor();
        var get = body.Instructions.Single(i => Is(i, "System.Text.Encoding System.Text.Encoding::get_UTF8()"));
        var value = get.Next;
        var bytes = body.Instructions.Single(i => Is(i, "System.Byte[] System.Text.Encoding::GetBytes(System.String)"));
        if (bootstrap)
        {
            var empty = value.Next.Next.Operand as GenericInstanceMethod;
            Require(get.Previous.OpCode == OpCodes.Stloc_1 && value.OpCode == OpCodes.Ldloc_1 &&
                body.Variables[1].VariableType.FullName == "Newtonsoft.Json.Linq.JObject" &&
                value.Next.OpCode == OpCodes.Ldc_I4_0 && empty != null && empty.Name == "Empty" &&
                empty.DeclaringType.FullName == "System.Array" &&
                empty.GenericArguments.Single().FullName == "Newtonsoft.Json.JsonConverter" &&
                Is(value.Next.Next.Next, "System.String Newtonsoft.Json.Linq.JToken::ToString(Newtonsoft.Json.Formatting,Newtonsoft.Json.JsonConverter[])") &&
                value.Next.Next.Next.Next == bytes && bytes.Next.OpCode == OpCodes.Dup &&
                bytes.Next.Next.OpCode == OpCodes.Ldlen, method.FullName);
        }
        else
        {
            var local = value.Operand as VariableDefinition;
            Require(get.Previous.OpCode == OpCodes.Stloc_S && value.OpCode == OpCodes.Ldloc_S &&
                local != null && local == get.Previous.Operand && local.VariableType.FullName == Prefix + "ReplicaBaseline" &&
                Is(value.Next, "System.String Newtonsoft.Json.JsonConvert::SerializeObject(System.Object)") &&
                value.Next.Next == bytes, method.FullName);
        }

        // Keep the original load and result consumer, including the bootstrap
        // byte limit. No changes to the source object, hash, capture or decoding.
        il.Remove(get);
        while (value.Next != bytes) il.Remove(value.Next);
        bytes.OpCode = OpCodes.Call;
        bytes.Operand = types[HelperType].Methods.Single(m => m.Name == (bootstrap ? "Bootstrap" : "Replica"));
    }

    static void Main(string[] args)
    {
        using (var resolver = new DefaultAssemblyResolver())
        {
            foreach (var path in args.Skip(3)) resolver.AddSearchDirectory(path);
            var rp = new ReaderParameters { AssemblyResolver = resolver };
            using (var input = AssemblyDefinition.ReadAssembly(args[0], rp))
            using (var helper = AssemblyDefinition.ReadAssembly(args[1], rp))
            {
                target = input.MainModule;
                Require(input.Name.Name == "DnoCoop.GameAdapter" && target.GetType(HelperType) == null, "assembly");
                var references = target.AssemblyReferences.Select(r => r.FullName).ToArray();
                Merge(helper.MainModule.GetType(HelperType));
                Replace(target.GetType(Prefix + "BootstrapCodec").Methods.Single(m => m.Name == "Encode"), true);
                Replace(target.GetType(Prefix + "CoopCheckpoint").Methods.Single(m => m.Name == "Capture"), false);
                Require(!target.AssemblyReferences.Any(r => !references.Contains(r.FullName)), "new dependency");
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(args[2])));
                target.Mvid = Guid.NewGuid();
                input.Write(args[2]);
            }
        }
    }
}
