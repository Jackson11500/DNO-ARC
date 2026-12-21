using System;
using System.IO;
using System.Linq;
using System.Text;
using Mono.Cecil;
using Mono.Cecil.Cil;

public static partial class PatchAdapter
{
    static TypeDefinition T(ModuleDefinition m, string n) { return m.Types.Single(t => t.Name == n); }
    static MethodDefinition M(TypeDefinition t, string n) { return t.Methods.Single(m => m.Name == n); }
    static FieldDefinition F(TypeDefinition t, string n) { return t.Fields.Single(f => f.Name == n); }
    static void Before(MethodDefinition m, params Instruction[] code)
    { var first = m.Body.Instructions[0]; foreach (var i in code) m.Body.GetILProcessor().InsertBefore(first, i); }
    public static void Main(string[] args) { try { Run(args); } catch (Exception e) { Console.WriteLine(e); Environment.ExitCode = 1; } }
    static void Run(string[] args)
    {
        // core|adapter input.dll helper.dll output-directory resolver-directories...
        var resolver = new DefaultAssemblyResolver();
        resolver.AddSearchDirectory(Path.GetDirectoryName(Path.GetFullPath(args[1])));
        foreach (string dir in args.Skip(4)) resolver.AddSearchDirectory(dir);
        var rp = new ReaderParameters { AssemblyResolver = resolver };
        using (var assembly = AssemblyDefinition.ReadAssembly(args[1], rp))
        using (var helper = AssemblyDefinition.ReadAssembly(args[2], rp))
        {
            target = assembly.MainModule;
            if (args[0] == "core") Core(helper.MainModule);
            else if (args[0] == "adapter") Adapter(helper.MainModule);
            else throw new ArgumentException("Expected core or adapter");
            foreach (var t in target.Types.SelectMany(AllTypes)) foreach (var m in t.Methods)
                if (m.HasBody) { LongBranches(m); m.Body.MaxStackSize = Math.Max(20, m.Body.MaxStackSize); }
            // Cecil may retain an unused reference while importing generic
            // List<Plan> signatures before remapping Plan to the merged type.
            foreach (var reference in target.AssemblyReferences.Where(r => r.Name == helper.Name.Name).ToArray())
                target.AssemblyReferences.Remove(reference);
            Directory.CreateDirectory(args[3]); target.Mvid = Guid.NewGuid();
            assembly.Write(Path.Combine(args[3], Path.GetFileName(args[1])));
            Console.WriteLine("Ground attack " + args[0] + " patched; authority, transport and fingerprint checks retained.");
        }
    }

    static void Core(ModuleDefinition helper)
    {
        var operation = T(target, "Operation");
        if (operation.Fields.Any(f => f.HasConstant && Convert.ToInt32(f.Constant) >= 30))
            throw new InvalidOperationException("Operation 30 is no longer unassigned");
        operation.Fields.Add(new FieldDefinition("AttackPoint", FieldAttributes.Public | FieldAttributes.Static | FieldAttributes.Literal | FieldAttributes.HasDefault,
            operation) { Constant = (byte)30 });
        Merge(T(helper, "GroundAttackProtocol"));
        var validation = M(T(target, "Protocol"), "ValidateCommand");
        var ceiling = validation.Body.Instructions.Single(i => i.OpCode == OpCodes.Ldc_I4_S && Convert.ToInt32(i.Operand) == 29 &&
            i.Previous.Operand is FieldReference && ((FieldReference)i.Previous.Operand).Name == "Operation" && i.Next.OpCode == OpCodes.Bgt);
        ceiling.Operand = (sbyte)30;
        // Original validation still handles finite coordinates, target count/IDs,
        // all payload exclusivity, mode range, epoch/sequence and formation.
        Before(validation, Instruction.Create(OpCodes.Ldarg_0),
            Instruction.Create(OpCodes.Call, M(types["DnoCoop.Core.GroundAttackProtocol"], "Validate")));
    }

    static MethodReference DelegateCtor(TypeReference type)
    {
        var ctor = new MethodReference(".ctor", target.TypeSystem.Void, type) { HasThis = true };
        ctor.Parameters.Add(new ParameterDefinition(target.TypeSystem.Object));
        ctor.Parameters.Add(new ParameterDefinition(target.TypeSystem.IntPtr));
        return ctor;
    }
    static void Adapter(ModuleDefinition helper)
    {
        Merge(T(helper, "GroundAttack")); var ground = types["DnoCoop.GameAdapter.GroundAttack"];
        var unit = T(target, "UnitCommandAdapter"); var commit = M(unit, "Commit"); var call = M(ground, "Commit");
        var first = commit.Body.Instructions[0]; var operation = target.ImportReference(T(target.AssemblyResolver.Resolve(new AssemblyNameReference("DnoCoop.Core", new Version(1, 0, 0, 0))).MainModule, "CommandEnvelope").Fields.Single(f => f.Name == "Operation"));
        var pickup = F(unit, "pickups"); var cancel = M(pickup.FieldType.Resolve(), "Cancel");
        Before(commit,
            Instruction.Create(OpCodes.Ldarg_1), Instruction.Create(OpCodes.Ldfld, operation), Instruction.Create(OpCodes.Ldc_I4, 30), Instruction.Create(OpCodes.Bne_Un, first),
            Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldfld, F(unit, "native")),
            Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldfld, F(unit, "resolve")),
            Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldftn, M(unit, "ValidUnit")), Instruction.Create(OpCodes.Newobj, DelegateCtor(call.Parameters[2].ParameterType)),
            Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldfld, pickup), Instruction.Create(OpCodes.Ldftn, cancel), Instruction.Create(OpCodes.Newobj, DelegateCtor(call.Parameters[3].ParameterType)),
            Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldftn, M(unit, "SetState")), Instruction.Create(OpCodes.Newobj, DelegateCtor(call.Parameters[4].ParameterType)),
            Instruction.Create(OpCodes.Ldarg_1), Instruction.Create(OpCodes.Call, call), Instruction.Create(OpCodes.Ret));

        // This method already runs inside CaptureInput's ordered command loop,
        // which destroys a successfully consumed command exactly once.
        var world = T(target, "NetworkWorld"); var capture = M(world, "CaptureTowerCombatInput"); var old = capture.Body.Instructions[0];
        Before(capture,
            Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldfld, F(world, "manager")),
            Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldfld, F(world, "ids")),
            Instruction.Create(OpCodes.Ldarg_1), Instruction.Create(OpCodes.Ldarg_2),
            Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldflda, F(world, "sequence")),
            Instruction.Create(OpCodes.Ldarg_3),
            Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldfld, F(world, "notify")),
            Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldfld, F(world, "audit")),
            Instruction.Create(OpCodes.Call, M(ground, "Capture")), Instruction.Create(OpCodes.Brfalse, old),
            Instruction.Create(OpCodes.Ldc_I4_1), Instruction.Create(OpCodes.Ret));

        var filter = M(T(target, "ReplicaGate"), "FilterInput");
        var getParameter = filter.Body.Instructions.First(i => i.Operand is GenericInstanceMethod &&
            ((GenericInstanceMethod)i.Operand).Name == "GetComponentData" && ((GenericInstanceMethod)i.Operand).GenericArguments[0].Name == "CommandParameterData");
        var store = getParameter.Next.Next;
        if (getParameter.Next.OpCode != OpCodes.Ldfld || store.OpCode != OpCodes.Stloc_S) throw new InvalidOperationException("Action parameter shape changed");
        var start = store.Next; var cursor = start;
        while (cursor != null && cursor.OpCode != OpCodes.Stloc_S) cursor = cursor.Next;
        if (cursor == null || !filter.Body.Instructions.Skip(filter.Body.Instructions.IndexOf(start)).Take(filter.Body.Instructions.IndexOf(cursor) - filter.Body.Instructions.IndexOf(start)).Any(i => i.OpCode == OpCodes.Ldc_I4_3))
            throw new InvalidOperationException("Native action whitelist changed");
        var keepLoad = start; var next = start.Next;
        while (next != cursor) { var removed = next; next = next.Next; removed.OpCode = OpCodes.Nop; removed.Operand = null; }
        filter.Body.GetILProcessor().InsertAfter(keepLoad, Instruction.Create(OpCodes.Call, M(ground, "AllowAction")));

        // Pure original cursor material/transform presentation; never allow the
        // native AttackPointTrackSystem or any damage/simulation system on guests.
        var resource = target.Resources.OfType<EmbeddedResource>().Single(r => r.Name == "DnoCoop.GameAdapter.engine-systems.txt");
        string policy; using (var reader = new StreamReader(resource.GetResourceStream())) policy = reader.ReadToEnd();
        const string cursorSystem = "Systems.DrawSystems.AttackPointCursorDrawSystem";
        if (policy.Split('\r', '\n').Contains(cursorSystem)) throw new InvalidOperationException("Ground cursor already in policy");
        target.Resources.Remove(resource);
        target.Resources.Add(new EmbeddedResource(resource.Name, resource.Attributes, Encoding.UTF8.GetBytes(policy.TrimEnd() + "\n" + cursorSystem + "\n")));
    }
}
