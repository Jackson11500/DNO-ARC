using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

public static partial class PatchAdapter
{
    static TypeDefinition T(ModuleDefinition m, string name) { return m.Types.Single(t => t.Name == name); }
    static MethodDefinition M(TypeDefinition t, string name) { return t.Methods.Single(m => m.Name == name); }
    static FieldDefinition F(TypeDefinition t, string name) { return t.Fields.Single(f => f.Name == name); }
    static void Before(MethodDefinition m, Instruction point, params Instruction[] list)
    { foreach (var i in list) m.Body.GetILProcessor().InsertBefore(point, i); }
    static void After(MethodDefinition m, Instruction point, params Instruction[] list)
    { foreach (var i in list) { m.Body.GetILProcessor().InsertAfter(point, i); point = i; } }
    static bool Calls(Instruction i, string type, string name)
    { var m = i.Operand as MethodReference; return m != null && m.DeclaringType.Name == type && m.Name == name; }
    static void Main(string[] args) { try { Run(args); } catch (Exception e) { Console.WriteLine(e); Environment.ExitCode = 1; } }

    // input GameAdapter, helper DLL, output directory, resolver directories...
    static void Run(string[] args)
    {
        var resolver = new DefaultAssemblyResolver();
        resolver.AddSearchDirectory(Path.GetDirectoryName(Path.GetFullPath(args[0])));
        foreach (var path in args.Skip(3)) resolver.AddSearchDirectory(path);
        var rp = new ReaderParameters { AssemblyResolver = resolver };
        var assembly = AssemblyDefinition.ReadAssembly(args[0], rp); target = assembly.MainModule;
        var helper = AssemblyDefinition.ReadAssembly(args[1], rp);
        Merge(T(helper.MainModule, "ConstructionRollback"));
        PatchConstructor();
        PatchWaveDuplicateGuard();
        foreach (var t in target.Types.SelectMany(AllTypes)) foreach (var m in t.Methods) if (m.HasBody)
        { LongBranches(m); m.Body.MaxStackSize = Math.Max(16, m.Body.MaxStackSize); }
        Directory.CreateDirectory(args[2]); target.Mvid = Guid.NewGuid();
        assembly.Write(Path.Combine(args[2], Path.GetFileName(args[0])));
        Console.WriteLine("Recovery updated: " + assembly.Name.Name);
    }

    static void PatchConstructor()
    {
        var world = T(target, "NetworkWorld"); var ctor = M(world, ".ctor");
        var scopeType = types["DnoCoop.GameAdapter.ConstructionRollback"];
        var scope = new VariableDefinition(scopeType); ctor.Body.Variables.Add(scope);
        var previousActive = new VariableDefinition(target.TypeSystem.Boolean); ctor.Body.Variables.Add(previousActive);
        var repaired = new VariableDefinition(target.TypeSystem.Int32); ctor.Body.Variables.Add(repaired);
        ctor.Body.InitLocals = true;
        var first = ctor.Body.Instructions.Single(i => Calls(i, "Object", ".ctor")).Next;
        var repair = ctor.Body.Instructions.Single(i => Calls(i, "CrewReferences", "RestoreLoadedOwners"));
        if (repair.Previous.OpCode != OpCodes.Ldfld || ((FieldReference)repair.Previous.Operand).Name != "manager" || repair.Previous.Previous.OpCode != OpCodes.Ldarg_0)
            throw new InvalidOperationException("Crew repair load shape changed");
        var restore = (MethodReference)repair.Operand;
        repair.Previous.Previous.OpCode = OpCodes.Nop; repair.Previous.Previous.Operand = null;
        repair.Previous.OpCode = OpCodes.Nop; repair.Previous.Operand = null;
        repair.OpCode = OpCodes.Ldloc; repair.Operand = repaired;
        var getManager = (MethodReference)ctor.Body.Instructions.First(i => Calls(i, "World", "get_EntityManager")).Operand;

        // Validate/restore existing ownership before registering any presentation
        // modules. Keep the original audit at its original successful location.
        var tryStart = Instruction.Create(OpCodes.Ldarg_1);
        Before(ctor, first, Instruction.Create(OpCodes.Newobj, M(scopeType, ".ctor")), Instruction.Create(OpCodes.Stloc, scope),
            Instruction.Create(OpCodes.Ldsfld, F(world, "active")), Instruction.Create(OpCodes.Stloc, previousActive),
            tryStart, Instruction.Create(OpCodes.Callvirt, getManager), Instruction.Create(OpCodes.Call, restore), Instruction.Create(OpCodes.Stloc, repaired));

        // Derive ownership from the existing Dispose method. In particular, the
        // game's World is passed through but must never enter the rollback list.
        var owned = new HashSet<string>(M(world, "Dispose").Body.Instructions
            .Where(i => i.OpCode == OpCodes.Ldfld || i.OpCode == OpCodes.Ldflda)
            .Select(i => (FieldReference)i.Operand).Where(f => f.DeclaringType.FullName == world.FullName && f.Name != "world")
            .Select(f => f.Name));
        int tracked = 0;
        foreach (var store in ctor.Body.Instructions.Where(i => i.OpCode == OpCodes.Stfld).ToArray())
        {
            var field = (FieldReference)store.Operand;
            if (!owned.Contains(field.Name) || field.DeclaringType.FullName != world.FullName) continue;
            var type = field.FieldType.Resolve();
            if (!type.Interfaces.Any(i => i.InterfaceType.FullName == "System.IDisposable"))
                throw new InvalidOperationException("Owned construction field is not disposable: " + field.FullName);
            var list = new List<Instruction> { Instruction.Create(OpCodes.Ldloc, scope), Instruction.Create(OpCodes.Ldstr, field.Name),
                Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldfld, field) };
            if (field.FieldType.IsValueType) list.Add(Instruction.Create(OpCodes.Box, field.FieldType));
            list.Add(Instruction.Create(OpCodes.Callvirt, M(scopeType, "Track"))); After(ctor, store, list.ToArray()); tracked++;
        }
        if (tracked != 25) throw new InvalidOperationException("Expected 25 constructor-owned resources, found " + tracked);
        var actionCtor = target.ImportReference(typeof(Action).GetConstructor(new[] { typeof(object), typeof(IntPtr) }));
        foreach (string name in new[] { "WorkerPriorityUi", "SandboxUi" })
        {
            var enable = ctor.Body.Instructions.Single(i => Calls(i, name, "Enable"));
            // Track before Enable: even a partially failed UI enable is reset.
            Before(ctor, enable, Instruction.Create(OpCodes.Ldloc, scope), Instruction.Create(OpCodes.Ldstr, name),
                Instruction.Create(OpCodes.Ldnull), Instruction.Create(OpCodes.Ldftn, M(T(target, name), "Reset")),
                Instruction.Create(OpCodes.Newobj, actionCtor), Instruction.Create(OpCodes.Callvirt, M(scopeType, "TrackReset")));
        }
        var returns = ctor.Body.Instructions.Where(i => i.OpCode == OpCodes.Ret).ToArray();
        if (returns.Length != 1) throw new InvalidOperationException("Constructor return shape changed");
        var handler = Instruction.Create(OpCodes.Pop); var finish = Instruction.Create(OpCodes.Ret);
        returns[0].OpCode = OpCodes.Leave; returns[0].Operand = finish;
        var il = ctor.Body.GetILProcessor(); il.Append(handler);
        il.Append(Instruction.Create(OpCodes.Ldloc, scope)); il.Append(Instruction.Create(OpCodes.Ldarg_2));
        il.Append(Instruction.Create(OpCodes.Callvirt, M(scopeType, "Rollback")));
        il.Append(Instruction.Create(OpCodes.Ldloc, previousActive)); il.Append(Instruction.Create(OpCodes.Stsfld, F(world, "active")));
        il.Append(Instruction.Create(OpCodes.Rethrow)); il.Append(finish);
        ctor.Body.ExceptionHandlers.Add(new ExceptionHandler(ExceptionHandlerType.Catch) {
            CatchType = target.ImportReference(typeof(Exception)), TryStart = tryStart, TryEnd = handler,
            HandlerStart = handler, HandlerEnd = finish });
        Console.WriteLine("NetworkWorld: early crew validation, " + tracked + " resources and 2 UI resets tracked; original failure rethrown");
    }

    static void PatchWaveDuplicateGuard()
    {
        var wave = T(target, "WavePresentationWorld"); var ctor = M(wave, ".ctor");
        var query = ctor.Body.Instructions.Single(i => Calls(i, "EntityManager", "CreateEntityQuery"));
        // Start immediately after Object..ctor, before fields/query allocation.
        var first = ctor.Body.Instructions.Single(i => Calls(i, "Object", ".ctor")).Next;
        var add = (MethodReference)ctor.Body.Instructions.Single(i => Calls(i, "Dictionary`2", "Add")).Operand;
        var contains = new MethodReference("ContainsKey", target.TypeSystem.Boolean, add.DeclaringType) { HasThis = true };
        contains.Parameters.Add(new ParameterDefinition(add.Parameters[0].ParameterType));
        Before(ctor, first, Instruction.Create(OpCodes.Ldsfld, F(wave, "instances")), Instruction.Create(OpCodes.Ldarg_1),
            Instruction.Create(OpCodes.Callvirt, contains), Instruction.Create(OpCodes.Brfalse, first),
            Instruction.Create(OpCodes.Ldstr, "A wave presentation is already registered for this world"),
            Instruction.Create(OpCodes.Newobj, target.ImportReference(typeof(ArgumentException).GetConstructor(new[] { typeof(string) }))),
            Instruction.Create(OpCodes.Throw));
        if (ctor.Body.Instructions.IndexOf(first) >= ctor.Body.Instructions.IndexOf(query))
            throw new InvalidOperationException("Wave registration preflight is too late");
    }
}
