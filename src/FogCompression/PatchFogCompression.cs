using System;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

public static partial class PatchAdapter
{
    static void Check(bool ok, string what)
    {
        if (!ok) throw new InvalidOperationException("Fog wire IL changed: " + what);
    }

    static bool Is(Instruction i, string type, string name)
    {
        var member = i.Operand as MemberReference;
        return member != null && member.DeclaringType != null &&
            member.DeclaringType.FullName == type && member.Name == name;
    }

    static void PatchCells(bool write)
    {
        const string fog = "DnoCoop.Core.FogRecord";
        var name = write ? "Encode" : "Decode";
        var method = target.GetType("DnoCoop.Core.Protocol").Methods.Single(m =>
            m.Name == name && m.Parameters.Count == 2 && m.Parameters[1].ParameterType.FullName == "System.Int32");
        var code = method.Body.Instructions;
        var version = code.Single(i => Is(i, fog, "Version"));
        var validate = code.Single(i => Is(i, fog, "Validate"));
        var record = validate.Previous.Operand as VariableDefinition;
        var io = write ? "System.IO.BinaryWriter" : "System.IO.BinaryReader";
        Check(record != null && record.VariableType.FullName == fog &&
            method.Body.Variables[1].VariableType.FullName == io, name + " locals");

        // Only replace the count and two interleaved Int32 arrays. Keep the
        // original switch, all header fields, FogRecord.Validate and EOF check.
        var start = version.Next.Next;
        Check(start.OpCode == OpCodes.Ldloc_1, name + " stream");
        Instruction end;
        if (write)
        {
            Check(version.OpCode == OpCodes.Ldfld && Is(version.Next, io, "Write") &&
                validate.Offset < version.Offset && start.Next.Operand == record &&
                Is(start.Next.Next, fog, "Explored"), "writer");
            end = code.First(i => i.Offset > start.Offset && i.OpCode == OpCodes.Blt).Next;
            Check(end.OpCode == OpCodes.Br, "writer exit");
        }
        else
        {
            Check(version.OpCode == OpCodes.Stfld && version.Next.Operand == record &&
                validate.Offset > version.Offset && start.Next.OpCode == OpCodes.Ldc_I4_S &&
                Convert.ToInt32(start.Next.Operand) == 112 &&
                Is(start.Next.Next, "DnoCoop.Core.Protocol", "ReadCount"), "reader");
            end = validate.Previous;
            Check(end.Previous.OpCode == OpCodes.Blt, "reader exit");
        }
        var old = code.Where(i => i.Offset > start.Offset && i.Offset < end.Offset).ToArray();
        Check(old.Count(i => Is(i, fog, "Explored")) == (write ? 3 : 2) &&
            old.Count(i => Is(i, fog, "Visible")) == (write ? 1 : 2) &&
            old.Count(i => Is(i, io, write ? "Write" : "ReadInt32")) == (write ? 3 : 2), name + " cell loop");
        Check(!code.Except(old).Any(i => old.Contains(i.Operand as Instruction) ||
            (i.Operand is Instruction[] && ((Instruction[])i.Operand).Any(old.Contains))), name + " incoming branch");
        var il = method.Body.GetILProcessor();
        foreach (var i in old) il.Remove(i);
        il.InsertBefore(end, Instruction.Create(OpCodes.Ldloc, record));
        var helper = types["DnoCoop.Core.FogWire"].Methods.Single(m => m.Name == (write ? "WriteCells" : "ReadCells"));
        il.InsertBefore(end, Instruction.Create(OpCodes.Call, helper));
    }

    public static void Main(string[] args)
    {
        using (var resolver = new DefaultAssemblyResolver())
        {
            foreach (string path in args.Skip(3)) resolver.AddSearchDirectory(path);
            var rp = new ReaderParameters { AssemblyResolver = resolver };
            using (var core = AssemblyDefinition.ReadAssembly(args[0], rp))
            using (var helper = AssemblyDefinition.ReadAssembly(args[1], rp))
            {
                target = core.MainModule;
                Check(core.Name.Name == "DnoCoop.Core" && target.GetType("DnoCoop.Core.FogWire") == null, "input assembly");
                Merge(helper.MainModule.GetType("DnoCoop.Core.FogWire"));
                PatchCells(true);
                PatchCells(false);
                Check(!target.AssemblyReferences.Any(a => a.Name == helper.Name.Name), "helper dependency");
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(args[2])));
                target.Mvid = Guid.NewGuid();
                core.Write(args[2]);
            }
        }
    }
}
