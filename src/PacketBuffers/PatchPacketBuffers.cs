using System;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

public static partial class PatchAdapter
{
    const string Buffers = "DnoCoop.Core.PacketBuffers";

    static void Require(bool ok, string what)
    {
        if (!ok) throw new InvalidDataException("Packet buffer layout mismatch: " + what);
    }

    static MethodDefinition BuffersMethod(string name)
    {
        return types[Buffers].Methods.Single(m => m.Name == name);
    }

    static bool Targets(MethodDefinition method, Instruction dest)
    {
        return method.Body.Instructions.Any(i => i.Operand == dest ||
            (i.Operand is Instruction[] && ((Instruction[])i.Operand).Contains(dest)));
    }

    static void Streams(bool bootstrap)
    {
        var type = target.GetType(bootstrap ? "DnoCoop.Core.BootstrapWire" : "DnoCoop.Core.Protocol");
        var encode = type.Methods.Single(m => m.Name == "Encode" && m.Parameters.Count == (bootstrap ? 1 : 2));
        var code = encode.Body.Instructions;
        var create = code.Single(i => i.OpCode == OpCodes.Newobj &&
            i.Operand.ToString() == "System.Void System.IO.MemoryStream::.ctor()");
        var copy = code.Single(i => i.OpCode == OpCodes.Callvirt &&
            i.Operand.ToString() == "System.Byte[] System.IO.MemoryStream::ToArray()");
        var factory = BuffersMethod(bootstrap ? "ForBootstrap" : "ForPacket");
        var finish = BuffersMethod(bootstrap ? "BootstrapBytes" : "PacketBytes");
        Require(encode.IsStatic && encode.Parameters[0].ParameterType.FullName == factory.Parameters[0].ParameterType.FullName &&
            encode.Body.Variables[0].VariableType.FullName == "System.IO.MemoryStream" &&
            create.Next.OpCode == OpCodes.Stloc_0 && Targets(encode, create) &&
            copy.Previous.OpCode == OpCodes.Ldloc_0 && !Targets(encode, copy) &&
            create.Offset < copy.Offset && encode.Body.ExceptionHandlers.Count == 2, type.Name);
        var il = encode.Body.GetILProcessor();
        // Preserve existing incoming branches to the allocation site.
        create.OpCode = OpCodes.Ldarg_0;
        create.Operand = null;
        il.InsertAfter(create, il.Create(OpCodes.Call, factory));
        il.InsertBefore(copy, il.Create(OpCodes.Ldarg_0));
        copy.OpCode = OpCodes.Call;
        copy.Operand = finish;
    }

    static void RawFog()
    {
        var cells = target.GetType("DnoCoop.Core.FogWire").Methods.Single(m => m.Name == "WriteCells");
        var code = cells.Body.Instructions;
        var writes = code.Where(i => i.OpCode == OpCodes.Callvirt &&
            i.Operand.ToString() == "System.Void System.IO.BinaryWriter::Write(System.Byte)").ToArray();
        // On the non-binary path the original writer and validated cell count
        // are loaded immediately after the bit test. Do not scan either layer twice.
        Require(writes.Length == 3 && cells.Body.Variables[0].VariableType.FullName == "System.Int32", "cell count");
        var raw = writes[0].Previous.Previous.Previous;
        Require(raw.OpCode == OpCodes.Ldarg_0 && raw.Next.OpCode == OpCodes.Ldloc_0 &&
            raw.Next.Next.OpCode == OpCodes.Conv_U1 && raw.Previous.OpCode == OpCodes.Brfalse_S &&
            raw.Previous.Previous.OpCode == OpCodes.And && !Targets(cells, raw), "raw branch");
        var il = cells.Body.GetILProcessor();
        il.InsertBefore(raw, il.Create(OpCodes.Ldarg_0));
        il.InsertBefore(raw, il.Create(OpCodes.Ldloc_0));
        il.InsertBefore(raw, il.Create(OpCodes.Call, BuffersMethod("ReserveRaw")));
    }

    public static void Main(string[] args)
    {
        using (var resolver = new DefaultAssemblyResolver())
        {
            foreach (var path in args.Skip(3)) resolver.AddSearchDirectory(path);
            var rp = new ReaderParameters { AssemblyResolver = resolver };
            using (var core = AssemblyDefinition.ReadAssembly(args[0], rp))
            using (var helper = AssemblyDefinition.ReadAssembly(args[1], rp))
            {
                target = core.MainModule;
                Require(core.Name.Name == "DnoCoop.Core" && target.GetType(Buffers) == null, "input or duplicate stage");
                Require(Convert.ToInt32(target.GetType("DnoCoop.Core.FogRecord").Fields.Single(f =>
                    f.Name == "CellsPerRegion").Constant) == 112 &&
                    Convert.ToInt32(target.GetType("DnoCoop.Core.BootstrapWire").Fields.Single(f =>
                    f.Name == "ChunkBytes").Constant) == 880, "wire limits");
                Merge(helper.MainModule.GetType(Buffers));
                Streams(false);
                Streams(true);
                RawFog();
                Require(!target.AssemblyReferences.Any(r => r.Name == helper.Name.Name), "helper dependency");
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(args[2])));
                target.Mvid = Guid.NewGuid();
                core.Write(args[2]);
            }
        }
    }
}
