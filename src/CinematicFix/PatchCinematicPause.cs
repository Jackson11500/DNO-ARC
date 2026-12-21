using System;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

public static partial class PatchAdapter
{
    static FieldDefinition F(TypeDefinition type, string name) { return type.Fields.Single(f => f.Name == name); }
    static MethodDefinition NewBool(TypeDefinition owner, string name, bool exposed)
    {
        var method = new MethodDefinition(name, (exposed ? MethodAttributes.Public : MethodAttributes.Private) | MethodAttributes.HideBySig, target.TypeSystem.Boolean);
        owner.Methods.Add(method); method.Body.MaxStackSize = 8; return method;
    }
    static void Emit(MethodDefinition method, params Instruction[] code) { foreach (var instruction in code) method.Body.Instructions.Add(instruction); }
    static void AddPauseAdapter()
    {
        var cinematic = T(target, "CinematicWorld"); var play = F(cinematic, "playback"); var playbackType = play.FieldType.Resolve();
        var visible = playbackType.Fields.Single(f => f.Name == "View").FieldType.Resolve().Methods.Single(m => m.Name == "get_InPlay");
        var movie = NewBool(cinematic, "get_GameplayFrozen", true); var noMovie = Instruction.Create(OpCodes.Ldc_I4_0);
        // Current-map playback and the native view's active state define the
        // overlay. Waiting for a peer, movie pause, credits and fade all freeze
        // gameplay; Hidden, disposal and old-map state release it immediately.
        Emit(movie,
            Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldfld, F(cinematic, "retiring")), Instruction.Create(OpCodes.Brtrue, noMovie),
            Instruction.Create(OpCodes.Ldsfld, F(cinematic, "current")), Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Bne_Un, noMovie),
            Instruction.Create(OpCodes.Ldsfld, play), Instruction.Create(OpCodes.Brfalse, noMovie),
            Instruction.Create(OpCodes.Ldsfld, play), Instruction.Create(OpCodes.Ldfld, F(playbackType, "Map")),
            Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldfld, F(cinematic, "map")), Instruction.Create(OpCodes.Bne_Un, noMovie),
            Instruction.Create(OpCodes.Ldsfld, play), Instruction.Create(OpCodes.Ldfld, F(playbackType, "Phase")), Instruction.Create(OpCodes.Brfalse, noMovie),
            Instruction.Create(OpCodes.Call, target.ImportReference(visible)), Instruction.Create(OpCodes.Ret), noMovie, Instruction.Create(OpCodes.Ret));

        var world = T(target, "NetworkWorld"); var hasMovie = NewBool(world, "get_CinematicGameplayFrozen", true); var noWorldMovie = Instruction.Create(OpCodes.Ldc_I4_0);
        Emit(hasMovie,
            Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldfld, F(world, "cinematics")), Instruction.Create(OpCodes.Brfalse, noWorldMovie),
            Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldfld, F(world, "cinematics")), Instruction.Create(OpCodes.Call, movie), Instruction.Create(OpCodes.Ret),
            noWorldMovie, Instruction.Create(OpCodes.Ret));

        var speed = new MethodDefinition("get_CinematicPresentationSpeed", MethodAttributes.Private | MethodAttributes.HideBySig, F(world, "sessionSpeed").FieldType);
        world.Methods.Add(speed); var originalSpeed = Instruction.Create(OpCodes.Ldarg_0);
        Emit(speed, Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Call, hasMovie), Instruction.Create(OpCodes.Brfalse, originalSpeed),
            Instruction.Create(OpCodes.Ldc_I4_0), Instruction.Create(OpCodes.Ret), originalSpeed,
            Instruction.Create(OpCodes.Ldfld, F(world, "sessionSpeed")), Instruction.Create(OpCodes.Ret));
        var render = M(world, "Render");
        var reads = render.Body.Instructions.Where(i => i.OpCode == OpCodes.Ldfld && i.Operand == F(world, "sessionSpeed")).ToArray();
        if (reads.Length != 5 || !render.Body.Instructions.Any(i => i.Operand is MethodReference && ((MethodReference)i.Operand).Name == "NativeSpeed"))
            throw new InvalidOperationException("Unexpected replica clock shape; cinematic speed overlay not applied");
        // The first read is the visual clock's extrapolation; the last is the
        // native UI speed. Keep metrics denominators and the saved speed intact.
        foreach (var read in new[] { reads.First(), reads.Last() }) { read.OpCode = OpCodes.Call; read.Operand = speed; }
    }
    static void AddPauseRuntime(ModuleDefinition adapter)
    {
        var session = T(target, "NetworkSession"); var bridge = F(session, "bridge");
        var worldType = M(session, "AuthorityFrozen").Parameters[0].ParameterType;
        var cachedWorld = new FieldDefinition("cinematicFrozenWorld", FieldAttributes.Private, worldType); session.Fields.Add(cachedWorld);
        var freeze = NewBool(session, "CinematicGameplayFrozen", false); freeze.Parameters.Add(new ParameterDefinition("world", ParameterAttributes.None, worldType));
        var noFreeze = Instruction.Create(OpCodes.Ldc_I4_0); var release = Instruction.Create(OpCodes.Ldarg_0); var yesFreeze = Instruction.Create(OpCodes.Ldc_I4_1);
        var adapterWorld = T(adapter, "NetworkWorld");
        Emit(freeze,
            Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldfld, F(session, "host")), Instruction.Create(OpCodes.Brfalse, noFreeze),
            Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Call, M(session, "get_Running")), Instruction.Create(OpCodes.Brfalse, noFreeze),
            Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldfld, F(session, "nativeMenuExitRequested")), Instruction.Create(OpCodes.Brtrue, noFreeze),
            Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldfld, bridge), Instruction.Create(OpCodes.Brfalse, noFreeze),
            Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldfld, bridge), Instruction.Create(OpCodes.Ldarg_1),
            Instruction.Create(OpCodes.Callvirt, target.ImportReference(M(adapterWorld, "OwnsWorld"))), Instruction.Create(OpCodes.Brfalse, noFreeze),
            Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldfld, bridge),
            Instruction.Create(OpCodes.Callvirt, target.ImportReference(M(adapterWorld, "get_CinematicGameplayFrozen"))), Instruction.Create(OpCodes.Brfalse, release),
            Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldfld, cachedWorld), Instruction.Create(OpCodes.Ldarg_1), Instruction.Create(OpCodes.Beq, yesFreeze),
            Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldarg_1), Instruction.Create(OpCodes.Call, M(session, "CacheUnmanagedForFreeze")),
            Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldarg_1), Instruction.Create(OpCodes.Stfld, cachedWorld), yesFreeze, Instruction.Create(OpCodes.Ret),
            release, Instruction.Create(OpCodes.Ldnull), Instruction.Create(OpCodes.Stfld, cachedWorld), noFreeze, Instruction.Create(OpCodes.Ret));
        var authority = M(session, "AuthorityFrozen"); var original = authority.Body.Instructions[0];
        Before(authority, original, Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldarg_1), Instruction.Create(OpCodes.Call, freeze),
            Instruction.Create(OpCodes.Brfalse, original), Instruction.Create(OpCodes.Ldc_I4_1), Instruction.Create(OpCodes.Ret));

        var commandPause = NewBool(session, "GameplayCommandsPaused", false); commandPause.Parameters.Add(new ParameterDefinition("world", ParameterAttributes.None, worldType));
        var yesPause = Instruction.Create(OpCodes.Ldc_I4_1);
        Emit(commandPause, Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Call, M(session, "get_Paused")), Instruction.Create(OpCodes.Brtrue, yesPause),
            Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldarg_1), Instruction.Create(OpCodes.Call, freeze), Instruction.Create(OpCodes.Ret), yesPause, Instruction.Create(OpCodes.Ret));
        var boundary = M(session, "Boundary");
        var pausedReads = boundary.Body.Instructions.Where(i => i.Operand is MethodReference && ((MethodReference)i.Operand).Name == "get_Paused").ToArray();
        if (pausedReads.Length != 3) throw new InvalidOperationException("Unexpected Boundary pause guards");
        // The first Paused read controls profiling only; leave it unchanged.
        foreach (var read in pausedReads.Skip(1))
        {
            // Rewrite in place: any incoming branch now also pushes the World.
            read.OpCode = OpCodes.Ldarg_1; read.Operand = null;
            boundary.Body.GetILProcessor().InsertAfter(read, Instruction.Create(OpCodes.Call, commandPause));
        }
    }
}
