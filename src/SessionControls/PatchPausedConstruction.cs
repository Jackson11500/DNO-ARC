using System;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

public static partial class PatchSessionControls
{
    // The global replica policy stays unchanged. This is an authority-only
    // exception for native construction visuals and the explicitly scoped
    // vegetation cleanup after an accepted construction command.
    static void PausedConstruction(ModuleDefinition module)
    {
        var allow = Method(module, "NetworkSession", "AllowManagedUpdate");
        var session = allow.DeclaringType;
        var adapter = module.AssemblyResolver.Resolve(module.AssemblyReferences.Single(a => a.Name == "DnoCoop.GameAdapter")).MainModule;
        var native = module.AssemblyResolver.Resolve(module.AssemblyReferences.Single(a => a.Name == "DNO.Main")).MainModule;
        var helperType = native.Types.Single(t => t.FullName == "Systems.ConstructionHelpersTrackSystem");
        var cleanup = Method(adapter, "SceneWorld", "IsConstructionCleanup");
        var owns = Method(adapter, "NetworkWorld", "OwnsWorld");
        var systemType = allow.Parameters[0].ParameterType;
        var getWorld = allow.Body.Instructions.Select(i => i.Operand as MethodReference).First(m => m != null && m.Name == "get_World");
        var method = new MethodDefinition("AllowPausedConstruction", MethodAttributes.Private | MethodAttributes.HideBySig, module.TypeSystem.Boolean);
        method.Parameters.Add(new ParameterDefinition("system", ParameterAttributes.None, systemType));
        session.Methods.Add(method);
        var body = method.Body; body.MaxStackSize = 3;
        var world = new VariableDefinition(getWorld.ReturnType); body.Variables.Add(world); body.InitLocals = true;
        var no = Instruction.Create(OpCodes.Ldc_I4_0);
        var candidate = Instruction.Create(OpCodes.Ldarg_0);
        Action<Instruction[]> emit = code => { foreach (var i in code) body.Instructions.Add(i); };
        Action<string, bool> fieldGuard = (name, required) => emit(new[] {
            Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldfld, session.Fields.Single(f => f.Name == name)),
            Instruction.Create(required ? OpCodes.Brfalse : OpCodes.Brtrue, no) });
        Action<string, bool> propertyGuard = (name, required) => emit(new[] {
            Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Call, Method(module, "NetworkSession", "get_" + name)),
            Instruction.Create(required ? OpCodes.Brfalse : OpCodes.Brtrue, no) });

        // Reject unrelated systems before any native world access. The cleanup
        // scope requires reference identity, not a global type allowlist.
        emit(new[] { Instruction.Create(OpCodes.Ldarg_1), Instruction.Create(OpCodes.Brfalse, no),
            Instruction.Create(OpCodes.Ldarg_1), Instruction.Create(OpCodes.Isinst, module.ImportReference(helperType)),
            Instruction.Create(OpCodes.Brtrue, candidate), Instruction.Create(OpCodes.Ldarg_1),
            Instruction.Create(OpCodes.Call, module.ImportReference(cleanup)), Instruction.Create(OpCodes.Brfalse, no), candidate });
        // candidate already pushes this for the first field guard.
        emit(new[] { Instruction.Create(OpCodes.Ldfld, session.Fields.Single(f => f.Name == "host")), Instruction.Create(OpCodes.Brfalse, no) });
        propertyGuard("Running", true); propertyGuard("Paused", true); propertyGuard("Failed", false);
        fieldGuard("nativeMenuExitRequested", false); fieldGuard("bridge", true);
        fieldGuard("recoveryFrozenWorld", false); fieldGuard("recovering", false); fieldGuard("recoveryConnectionPending", false);
        fieldGuard("pendingDisconnect", false); fieldGuard("pendingFailure", false);
        propertyGuard("PeerUnavailable", false); propertyGuard("ClosingSession", false); propertyGuard("InCampaignNode", false);
        propertyGuard("SandboxSaveFreezesWorld", false);
        // Background checkpoint read/write does not freeze Boundary commits.
        // Do not suppress the cleanup of an already accepted build during it.
        // Actual map/load transitions are covered by Running, recovery and this
        // transition state; the sandbox save barrier remains explicit above.
        propertyGuard("MapTransitionActive", false);
        emit(new[] { Instruction.Create(OpCodes.Ldarg_1), Instruction.Create(OpCodes.Callvirt, getWorld), Instruction.Create(OpCodes.Stloc, world),
            Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldfld, session.Fields.Single(f => f.Name == "bridge")),
            Instruction.Create(OpCodes.Ldloc, world), Instruction.Create(OpCodes.Callvirt, module.ImportReference(owns)), Instruction.Create(OpCodes.Brfalse, no),
            Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldloc, world),
            Instruction.Create(OpCodes.Call, Method(module, "NetworkSession", "CinematicGameplayFrozen")), Instruction.Create(OpCodes.Brtrue, no),
            Instruction.Create(OpCodes.Ldc_I4_1), Instruction.Create(OpCodes.Ret), no, Instruction.Create(OpCodes.Ret) });

        var original = allow.Body.Instructions[0]; var il = allow.Body.GetILProcessor();
        foreach (var i in new[] { Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldarg_1), Instruction.Create(OpCodes.Call, method),
            Instruction.Create(OpCodes.Brfalse, original), Instruction.Create(OpCodes.Ldc_I4_1), Instruction.Create(OpCodes.Ret) }) il.InsertBefore(original, i);
        LongBranches(method); LongBranches(allow);
    }
}
