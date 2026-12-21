using System;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

public static partial class PatchAdapter
{
    const string Prefix = "DnoCoop.GameAdapter.";
    static void Check(bool ok, string name)
    {
        if (!ok) throw new InvalidOperationException("Finale infantry IL changed: " + name);
    }
    static bool Member(Instruction i, string type, string name)
    {
        var r = i.Operand as MemberReference;
        return r != null && r.DeclaringType != null && r.DeclaringType.Name == type && r.Name == name;
    }
    static void Before(MethodDefinition method, Instruction anchor, params Instruction[] code)
    {
        var il = method.Body.GetILProcessor();
        foreach (var i in code) il.InsertBefore(anchor, i);
    }

    // Borrow the per-world outcome already maintained by MissionProgressWorld.
    // No per-actor query, static cache, or additional world ownership.
    static FieldDefinition BindProgress(TypeDefinition infantry)
    {
        var world = target.GetType(Prefix + "NetworkWorld");
        var progress = world.Fields.Single(f => f.Name == "missionProgress");
        var lifecycle = world.Fields.Single(f => f.Name == "lifecycle");
        var ctor = world.Methods.Single(m => m.IsConstructor && !m.IsStatic);
        var code = ctor.Body.Instructions;
        var store = code.Single(i => i.OpCode == OpCodes.Stfld && i.Operand == lifecycle);
        Check(store.Previous.OpCode == OpCodes.Newobj && Member(store.Previous, "InfantryReplica", ".ctor") &&
            code.Single(i => i.OpCode == OpCodes.Stfld && i.Operand == progress).Offset < store.Offset, "world binding");
        var field = new FieldDefinition("finaleProgress", FieldAttributes.Assembly, progress.FieldType);
        infantry.Fields.Add(field);
        Before(ctor, store.Next, Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldfld, lifecycle),
            Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldfld, progress), Instruction.Create(OpCodes.Stfld, field));
        LongBranches(ctor);
        return field;
    }

    static void Patch()
    {
        var infantry = target.GetType(Prefix + "InfantryReplica");
        var manager = infantry.Fields.Single(f => f.Name == "manager");
        var validate = infantry.Methods.Single(m => m.Name == "ValidateFaction");
        var capture = infantry.Methods.Single(m => m.Name == "Capture");
        var create = infantry.Methods.Single(m => m.Name == "Create");
        var progress = BindProgress(infantry);
        var host = capture.Body.Instructions.Single(i => i.Operand == validate);
        var client = create.Body.Instructions.Single(i => i.Operand == validate);
        Check(validate.IsPrivate && validate.Parameters.Count == 2 &&
            validate.Parameters[0].ParameterType.FullName == "Unity.Entities.Entity" &&
            capture.Parameters[0].ParameterType.FullName == "Unity.Entities.Entity" &&
            client.Previous.Previous.OpCode == OpCodes.Ldloc_0 &&
            create.Body.Variables[0].VariableType.FullName == "Unity.Entities.Entity", "subject");
        validate.Parameters.Add(new ParameterDefinition("subject", ParameterAttributes.None, validate.Parameters[0].ParameterType));
        Before(capture, host, Instruction.Create(OpCodes.Ldarg_1));
        Before(create, client, Instruction.Create(OpCodes.Ldloc_0));

        var code = validate.Body.Instructions;
        var flags = code.Single(i => Member(i, "StateRecord", "Flags"));
        var present = flags.Next.Next.Next;
        var reject = present.Next;
        var approved = present.Operand as Instruction;
        Check(flags.Next.OpCode == OpCodes.Ldc_I4_4 && flags.Next.Next.OpCode == OpCodes.And &&
            present.OpCode == OpCodes.Brtrue && reject.OpCode == OpCodes.Ldstr &&
            code.Single(i => Member(i, "SpawnRecord", "Citizen") && i.Offset < flags.Offset).Next.Operand == reject &&
            approved != null && Member(approved.Next, "SpawnRecord", "CrewCount"), "enemy, citizen and crew guards");
        // The citizen branch still jumps directly to the original exception.
        Before(validate, reject, Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldfld, manager),
            Instruction.Create(OpCodes.Ldarg_1), Instruction.Create(OpCodes.Ldarg_3), Instruction.Create(OpCodes.Ldarg_2),
            Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldfld, progress),
            Instruction.Create(OpCodes.Call, types[Prefix + "FinaleInfantry"].Methods.Single(m => m.Name == "Allows")),
            Instruction.Create(OpCodes.Brtrue, approved));

        // Only a validated finale enemy can reach this point without flag 4.
        // Preserve the component's absence, rather than inventing a fog value.
        var enemy = create.Body.Instructions.Single(i => i.OpCode == OpCodes.Call &&
            i.Operand.ToString().Contains("HasComponent<Components.Enemy>"));
        var skip = enemy.Next.Operand as Instruction;
        Check(enemy.Next.OpCode == OpCodes.Brfalse && skip != null &&
            Member(skip.Next, "SpawnRecord", "Citizen") && Member(skip.Previous, "InfantryReplica", "Set") &&
            skip.Previous.Operand.ToString().Contains("HideUnitInFog"), "replica fog setter");
        Before(create, enemy.Next.Next, Instruction.Create(OpCodes.Ldarg_1),
            Instruction.Create(OpCodes.Ldflda, (FieldReference)flags.Previous.Operand),
            Instruction.Create(OpCodes.Ldfld, (FieldReference)flags.Operand), Instruction.Create(OpCodes.Ldc_I4_4),
            Instruction.Create(OpCodes.And), Instruction.Create(OpCodes.Brfalse, skip));
        LongBranches(capture); LongBranches(create); LongBranches(validate);
    }

    public static void Main(string[] args)
    {
        using (var resolver = new DefaultAssemblyResolver())
        {
            foreach (var path in args.Skip(3)) resolver.AddSearchDirectory(path);
            var rp = new ReaderParameters { AssemblyResolver = resolver };
            using (var assembly = AssemblyDefinition.ReadAssembly(args[0], rp))
            using (var helper = AssemblyDefinition.ReadAssembly(args[1], rp))
            {
                target = assembly.MainModule;
                Check(assembly.Name.Name == "DnoCoop.GameAdapter" && target.GetType(Prefix + "FinaleInfantry") == null, "assembly");
                Merge(helper.MainModule.GetType(Prefix + "FinaleInfantry"));
                Patch();
                Check(!target.AssemblyReferences.Any(r => r.Name == helper.Name.Name), "helper dependency");
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(args[2])));
                target.Mvid = Guid.NewGuid();
                assembly.Write(args[2]);
            }
        }
    }
}
