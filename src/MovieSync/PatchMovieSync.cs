using System;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

public static partial class PatchAdapter
{
    static MethodDefinition M(TypeDefinition t, string name) { return t.Methods.Single(m => m.Name == name); }
    static FieldDefinition F(TypeDefinition t, string name) { return t.Fields.Single(f => f.Name == name); }
    static bool Is(Instruction i, string owner, string name)
    {
        var member = i.Operand as MemberReference;
        return member != null && member.DeclaringType != null && member.DeclaringType.Name == owner && member.Name == name;
    }
    static void Check(bool ok, string name)
    {
        if (!ok) throw new InvalidOperationException("Movie sync IL changed: " + name);
    }
    static void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
        target.Mvid = Guid.NewGuid();
        target.Assembly.Write(path);
    }
    static void Core()
    {
        var scheduler = target.GetType("DnoCoop.Core.InterestScheduler");
        var method = M(scheduler, "ShouldSend");
        var threshold = method.Body.Instructions.Single(i => i.OpCode == OpCodes.Ldc_R8 && (double)i.Operand == 0.999);
        Check(method.Parameters.Count == 2 && method.Body.Instructions.Any(i => Is(i, "InterestScheduler", "SameState")), "refresh policy");
        // Reuse exactly the old scheduler and time base. Expose only its
        // unconditional refresh interval to this world's cinematic capture.
        var original = new MethodDefinition(method.Name, method.Attributes, method.ReturnType);
        foreach (var p in method.Parameters) original.Parameters.Add(new ParameterDefinition(p.Name, p.Attributes, p.ParameterType));
        scheduler.Methods.Add(original);
        method.Name = "ShouldSendForCapture";
        method.Parameters.Add(new ParameterDefinition("refresh", ParameterAttributes.None, target.TypeSystem.Double));
        threshold.OpCode = OpCodes.Ldarg_3;
        threshold.Operand = null;
        var il = original.Body.GetILProcessor();
        il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldarg_1); il.Emit(OpCodes.Ldarg_2);
        il.Emit(OpCodes.Ldc_R8, 0.999); il.Emit(OpCodes.Call, method); il.Emit(OpCodes.Ret);
    }

    static MethodDefinition MovieId()
    {
        var movie = target.GetType("DnoCoop.GameAdapter.CinematicWorld");
        var playback = F(movie, "playback");
        var active = playback.FieldType.Resolve();
        var gate = new MethodDefinition("ActiveTrafficMovie", MethodAttributes.Assembly | MethodAttributes.HideBySig, target.TypeSystem.UInt64);
        movie.Methods.Add(gate);
        var il = gate.Body.GetILProcessor();
        var normal = Instruction.Create(OpCodes.Ldc_I4_0);
        var ready = Instruction.Create(OpCodes.Ldsfld, playback);
        il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Call, M(movie, "get_GameplayFrozen")); il.Emit(OpCodes.Brfalse, normal);
        il.Emit(OpCodes.Call, M(movie, "CanAdvance")); il.Emit(OpCodes.Brfalse, normal);
        foreach (string name in new[] { "Playing", "Credits" })
        {
            var phase = F(active, "Phase");
            il.Emit(OpCodes.Ldsfld, playback); il.Emit(OpCodes.Ldfld, phase);
            il.Emit(OpCodes.Ldc_I4, Convert.ToInt32(F(phase.FieldType.Resolve(), name).Constant)); il.Emit(OpCodes.Beq, ready);
        }
        il.Append(normal); il.Emit(OpCodes.Conv_U8); il.Emit(OpCodes.Ret);
        il.Append(ready); il.Emit(OpCodes.Ldfld, F(active, "Id")); il.Emit(OpCodes.Ret);
        return gate;
    }

    static void Host(TypeDefinition world, FieldDefinition budget, MethodDefinition gate)
    {
        var traffic = budget.FieldType.Resolve();
        var state = world.NestedTypes.Single(t => t.Name.StartsWith("<CaptureSlice>"));
        var move = M(state, "MoveNext");
        var code = move.Body.Instructions;
        var il = move.Body.GetILProcessor();
        var contains = code.Single(i => Is(i, "ActorCaptureSlice", "Contains"));
        var send = code.Single(i => Is(i, "InterestScheduler", "ShouldSend"));
        var begin = code.Single(i => Is(i, "SkillWorld", "BeginRead"));
        var dictionary = code.First(i => i.Offset > begin.Offset && Is(i, "NetworkWorld", "objects"));
        var enter = dictionary.Previous.Previous;
        var end = code.First(i => i.Offset > send.Offset && i.OpCode == OpCodes.Ldfld &&
            ((FieldReference)i.Operand).Name.StartsWith("<readerCompared>")).Previous;
        Check(enter.OpCode == OpCodes.Ldarg_0 && dictionary.Previous.OpCode == OpCodes.Ldloc_2 &&
            ((MethodReference)dictionary.Next.Operand).Name == "GetEnumerator" && end.Previous.OpCode == OpCodes.Initobj &&
            end.OpCode == OpCodes.Ldarg_0 && move.Body.Variables[2].VariableType == world &&
            dictionary.Offset < contains.Offset && contains.Offset < send.Offset, "actor-only enumeration");
        Action<Instruction> add = i => il.InsertBefore(enter, i);
        Action<string> iterator = name => { add(Instruction.Create(OpCodes.Ldarg_0)); add(Instruction.Create(OpCodes.Ldfld, F(state, name))); };
        Action<string> field = name => { add(Instruction.Create(OpCodes.Ldloc_2)); add(Instruction.Create(OpCodes.Ldfld, F(world, name))); };
        Action<string> count = name => {
            field(name);
            var getter = new MethodReference("get_Count", target.TypeSystem.Int32, F(world, name).FieldType) { HasThis = true };
            add(Instruction.Create(OpCodes.Callvirt, getter));
        };
        add(Instruction.Create(OpCodes.Ldloc_2)); add(Instruction.Create(OpCodes.Ldflda, budget));
        iterator("epoch"); field("cinematics"); add(Instruction.Create(OpCodes.Callvirt, gate));
        iterator("realSeconds"); iterator("slice"); field("nextId");
        count("objects"); count("birthBarrier"); count("missingCrewOwners");
        var clock = code.First(i => Is(i, "CurrentSessionTimeSingleton", "elapsedTime"));
        add(Instruction.Create(OpCodes.Ldarg_0));
        add(Instruction.Create(OpCodes.Ldflda, (FieldReference)clock.Previous.Operand));
        add(Instruction.Create(OpCodes.Ldfld, (FieldReference)clock.Operand));
        add(Instruction.Create(OpCodes.Call, M(traffic, "Begin")));
        add(Instruction.Create(OpCodes.Brfalse, end));
        foreach (var site in new[] { contains, send })
        {
            il.InsertBefore(site, Instruction.Create(OpCodes.Ldloc_2));
            il.InsertBefore(site, Instruction.Create(OpCodes.Ldflda, budget));
            site.OpCode = OpCodes.Call;
            site.Operand = M(traffic, site == contains ? "Includes" : "Send");
        }
        LongBranches(move);
        move.Body.MaxStackSize = Math.Max(20, move.Body.MaxStackSize);
    }

    static void Replica(TypeDefinition world, FieldDefinition budget, MethodDefinition gate)
    {
        var render = M(world, "Render");
        var code = render.Body.Instructions;
        var il = render.Body.GetILProcessor();
        var enter = code.Single(i => i.Operand == F(world, "interpolation")).Previous;
        var end = render.Body.ExceptionHandlers.Single(h => h.HandlerType == ExceptionHandlerType.Finally &&
            h.TryStart.Offset > enter.Offset && h.TryStart.Offset < enter.Offset + 32).HandlerEnd;
        var time = code.Single(i => Is(i, "Time", "get_realtimeSinceStartupAsDouble"));
        Check(time.Next.OpCode == OpCodes.Stloc_1 && time.Offset < enter.Offset && enter.OpCode == OpCodes.Ldarg_0 &&
            Is(end.Next, "NetworkWorld", "manager") && code.Count(i => i.Offset < enter.Offset &&
            i.Operand is MethodReference && ((MethodReference)i.Operand).Name == "CheckDeadline") == 2, "replica interpolation");
        foreach (var i in new[] {
            Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldflda, budget),
            Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldfld, F(world, "cinematics")),
            Instruction.Create(OpCodes.Callvirt, gate), Instruction.Create(OpCodes.Ldloc_1),
            Instruction.Create(OpCodes.Call, M(budget.FieldType.Resolve(), "Interpolate")), Instruction.Create(OpCodes.Brfalse, end)
        }) il.InsertBefore(enter, i);
        LongBranches(render);
    }

    public static void Main(string[] args)
    {
        using (var resolver = new DefaultAssemblyResolver())
        {
            foreach (string path in args.Skip(4)) resolver.AddSearchDirectory(path);
            var rp = new ReaderParameters { AssemblyResolver = resolver };
            using (var assembly = AssemblyDefinition.ReadAssembly(args[1], rp))
            {
                target = assembly.MainModule;
                if (args[0] == "core") Core();
                else if (args[0] == "adapter")
                {
                    using (var helper = AssemblyDefinition.ReadAssembly(args[2], rp))
                    {
                        Merge(helper.MainModule.Types.Single(t => t.Name == "MovieTraffic"));
                        var world = target.GetType("DnoCoop.GameAdapter.NetworkWorld");
                        var budget = new FieldDefinition("movieTraffic", FieldAttributes.Private, types["DnoCoop.GameAdapter.MovieTraffic"]);
                        world.Fields.Add(budget);
                        var gate = MovieId();
                        Host(world, budget, gate);
                        Replica(world, budget, gate);
                        Check(!target.AssemblyReferences.Any(a => a.Name == helper.Name.Name), "helper leaked");
                    }
                }
                else throw new ArgumentException("Unknown mode");
                Save(args[3]);
            }
        }
    }
}
