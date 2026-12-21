using System;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

// Inspect the three edited guards and the unchanged native/adapter contracts.
// No Unity process, entity manager or construction job is run by this test.
static class VerifySoulMine
{
    static int checks;
    static void Check(bool valid, string why)
    {
        if (!valid) throw new InvalidOperationException(why);
        checks++;
    }

    static MethodDefinition Method(TypeDefinition type, string name)
    {
        return type.Methods.Single(m => m.Name == name);
    }

    static bool Is(Instruction i, string name)
    {
        return i.Operand is MemberReference && ((MemberReference)i.Operand).Name == name;
    }

    static Instruction Unique(MethodDefinition method, string name)
    {
        return method.Body.Instructions.Single(i => Is(i, name));
    }

    static Instruction Mine(MethodDefinition method)
    {
        return method.Body.Instructions.Single(i => Is(i, "HasComponent") &&
            ((GenericInstanceMethod)i.Operand).GenericArguments.Single().FullName == "Components.SoulMine");
    }

    static string Body(MethodDefinition method)
    {
        if (!method.HasBody) return "";
        var code = method.Body.Instructions;
        return method.Body.InitLocals + "/" + method.Body.MaxStackSize + "/" +
            String.Join(",", method.Body.Variables.Select(v => v.VariableType.FullName)) + "\n" +
            String.Join("\n", code.Select(i => i.OpCode.Name + " " +
                (i.Operand is Instruction ? code.IndexOf((Instruction)i.Operand).ToString() :
                 i.Operand is Instruction[] ? String.Join(",", ((Instruction[])i.Operand).Select(v => code.IndexOf(v))) :
                 Convert.ToString(i.Operand)))) + "\n" +
            String.Join("\n", method.Body.ExceptionHandlers.Select(h => h.HandlerType + "/" + h.CatchType + "/" +
                code.IndexOf(h.TryStart) + "/" + code.IndexOf(h.TryEnd) + "/" +
                code.IndexOf(h.HandlerStart) + "/" + code.IndexOf(h.HandlerEnd) + "/" + code.IndexOf(h.FilterStart)));
    }

    // Evaluate the actual HasComponent branches for all prefab combinations.
    static bool Geometry(MethodDefinition method, int mask)
    {
        string[] names = { "BuildingBase", "Orientation", "PriceBase", "LinkedEntityGroup", "FarmField", "SoulMine" };
        var pc = method.Body.Instructions.First();
        bool value = false;
        for (int steps = 0; steps < 100; steps++)
        {
            switch (pc.OpCode.Code)
            {
                case Code.Ldarg_0: case Code.Ldarg_1: case Code.Ldfld:
                case Code.Stloc_0: case Code.Ldloca_S: break;
                case Code.Call:
                    var methodRef = (GenericInstanceMethod)pc.Operand;
                    int index = Array.IndexOf(names, methodRef.GenericArguments.Single().Name);
                    if (index < 0 || methodRef.Name != "HasComponent") throw new Exception("Unexpected guard " + pc);
                    value = (mask & (1 << index)) != 0;
                    break;
                case Code.Brtrue: case Code.Brfalse:
                    if (value == (pc.OpCode.Code == Code.Brtrue)) { pc = (Instruction)pc.Operand; continue; }
                    break;
                case Code.Ldc_I4_0:
                    if (pc.Next.OpCode == OpCodes.Ceq) { value = !value; pc = pc.Next; }
                    else value = false;
                    break;
                case Code.Ret: return value;
                default: throw new Exception("Unexpected geometry opcode " + pc);
            }
            pc = pc.Next;
        }
        throw new Exception("Geometry guard did not terminate");
    }

    static void CheckDispatch(MethodDefinition resolve, TypeDefinition native)
    {
        var init = Method(native, "InitializeConstruction");
        var nativeMine = Mine(init);
        var mode = native.NestedTypes.Single(t => t.Name == "ConstructionModeType").Fields.Single(f => f.Name == "PlacementCells");
        Check(Unique(init, "HasPlacementForObjectId").Next.Operand == nativeMine.Next.Next &&
            nativeMine.Next.OpCode == OpCodes.Brfalse_S && nativeMine.Next.Next.Next.OpCode == OpCodes.Ldc_I4_5 &&
            Convert.ToInt32(mode.Constant) == 5, "pinned native fixed-placement rule");

        var map = Unique(resolve, "HasPlacementForObjectId");
        var mine = Mine(resolve);
        var fixedSite = Unique(resolve, "CheckFixedPlacement");
        var firstFixed = mine.Next.Next;
        var ordinary = Unique(resolve, "get_HasPlacementRestriction").Previous;
        var manager = map.Next.Next;
        Check(map.Next.OpCode == OpCodes.Brtrue && map.Next.Operand == firstFixed && firstFixed.OpCode == OpCodes.Ldarg_0 &&
            mine.Next.OpCode == OpCodes.Brfalse && mine.Next.Operand == ordinary && fixedSite.Next.OpCode == OpCodes.Ret &&
            fixedSite.Next.Next == ordinary, "mapped prefabs and unmapped SoulMine use fixed validator with direct return");
        Check(manager.OpCode == OpCodes.Ldloca_S && ((VariableDefinition)manager.Operand).VariableType.FullName == "Unity.Entities.EntityManager" &&
            manager.Next.OpCode == OpCodes.Ldarg_S && manager.Next.Operand == resolve.Parameters.Single(p => p.Name == "prefab") &&
            manager.Next.Next.OpCode == OpCodes.Ldobj && ((TypeReference)manager.Next.Next.Operand).FullName == "Unity.Entities.Entity" &&
            manager.Next.Next.Next == mine && ((MethodReference)mine.Operand).Resolve() != null, "read checked prefab from EntityManager");
        var loaded = resolve.Body.Instructions.Last(i => i.Offset < map.Offset && i.Operand == manager.Operand);
        Check(loaded.OpCode == OpCodes.Ldloca_S && loaded.Previous.OpCode == OpCodes.Stloc_S &&
            loaded.Previous.Operand == loaded.Operand && Is(loaded.Previous.Previous, "manager"), "initialized EntityManager");
        foreach (bool hasSite in new[] { false, true }) foreach (bool isMine in new[] { false, true })
        {
            var next = hasSite ? (Instruction)map.Next.Operand : (isMine ? mine.Next.Next : (Instruction)mine.Next.Operand);
            Check(next == (hasSite || isMine ? firstFixed : ordinary), "original placement mode truth table");
        }
    }

    static void CheckSites(TypeDefinition adapter, TypeDefinition nativeMap)
    {
        var site = Method(adapter, "CheckFixedPlacement");
        var first = Unique(site, "TryGetPlacementByObjectId");
        var loop = (Instruction)first.Next.Next.Operand;
        Check(first.Next.OpCode == OpCodes.Stloc_2 && loop.OpCode == OpCodes.Ldloc_2 &&
            loop.Next.OpCode == OpCodes.Brtrue && loop.Next.Next.OpCode == OpCodes.Ldc_I4_3 &&
            loop.Next.Next.Next.OpCode == OpCodes.Ret && Unique(site, "TryGetNextPlacement").Next.Next == loop,
            "empty or exhausted map placements return InvalidPosition");
        Check(Is(Unique(Method(nativeMap, "HasPlacementForObjectId"), "_mapPlacements").Next.Next, "ContainsKey") &&
            Is(Unique(Method(nativeMap, "TryGetPlacementByObjectId"), "_mapPlacements").Next.Next.Next.Next, "TryGetFirstValue"),
            "validator and commit use the same map placement table");
        var pending = Unique(site, "OverlapsPendingConstruction");
        var cells = Unique(site, "TryFootprintCells");
        Check(pending.Next.OpCode == OpCodes.Brtrue && pending.Next.Operand == cells.Next.Next &&
            cells.Next.Next.OpCode == OpCodes.Ldc_I4_3 && cells.Next.Next.Next.OpCode == OpCodes.Ret,
            "overlapping pending construction and invalid footprint reject");
        Check(Unique(site, "orientation").Offset < Unique(site, "WorldToLocalBound").Offset &&
            site.Body.Instructions.Count(i => i.OpCode == OpCodes.Blt || i.OpCode == OpCodes.Bgt) >= 4,
            "mapped rotation and bounds cover the selected cell");
        var flags = site.Body.Instructions.Where(i => Is(i, "HasFlag")).ToArray();
        Check(flags.Length == 2 && Unique(site, "CheckCells").Offset < flags[0].Offset &&
            flags[0].Previous.OpCode == OpCodes.Ldc_I4_1 && flags[0].Next.Operand == flags[1].Next.Next &&
            flags[1].Previous.OpCode == OpCodes.Ldc_I4_4 && flags[1].Next.OpCode == OpCodes.Brtrue &&
            flags[1].Next.Next.OpCode == OpCodes.Ldc_I4_3 && flags[1].Next.Next.Next.OpCode == OpCodes.Ret,
            "InFog or unavailable cells reject");
        Check(site.Body.Instructions.Any(i => Is(i, "Add") && i.Previous.OpCode == OpCodes.Ldc_I4_S && Convert.ToInt32(i.Previous.Operand) == 32) &&
            site.Body.Instructions.Any(i => i.OpCode == OpCodes.Ret && i.Previous.OpCode == OpCodes.Ldc_I4_0), "valid footprint records HasPlacement");
    }

    static void CheckHost(TypeDefinition adapter)
    {
        var module = adapter.Module;
        var preview = module.GetType("DnoCoop.GameAdapter.LocalConstructionPreview");
        var overlay = Method(module.GetType("DnoCoop.GameAdapter.NativeConstructionOverlay"), "Update");
        var jobs = module.GetType("DnoCoop.GameAdapter.NativeConstructionJobs");
        var recipe = Method(adapter, "CheckRecipe");
        var commit = Method(adapter, "Commit");
        Check(Unique(Method(preview, "Consume"), "SupportsGeometry").Next.OpCode == OpCodes.Brtrue &&
            Unique(Method(preview, "CheckPlacement"), "CheckPreview") != null &&
            Mine(overlay).Offset < Unique(overlay, "FillPlacements").Offset, "entry, placement preview and native overlay");
        foreach (string name in new[] { "SupportsGeometry", "recipes", "DisabledInShopBuildingsSet", "ResearchLocksByObjectID",
            "townHallLevelRestriction", "BuildingsMaxCountsByType", "FreeBuildingMap" })
            Check(recipe.Body.Instructions.Any(i => Is(i, name)), "host recipe retains " + name);
        var validation = Unique(commit, "CheckResolved");
        var spend = Unique(commit, "SpentCurrent");
        Check(validation.Previous.Previous.OpCode == OpCodes.Initobj && validation.Next.Next.Next.OpCode == OpCodes.Brfalse &&
            commit.Body.Instructions.Any(i => i.Offset > validation.Offset && i.Offset < spend.Offset && i.OpCode == OpCodes.Ret) &&
            spend.Offset < Unique(commit, "Prepare").Offset && Unique(commit, "Prepare").Offset < Unique(commit, "Spend").Offset,
            "host checks fresh recipe and position before spending and native creation");
        var site = Unique(commit, "HasPlacementForObjectId");
        var invoke = Unique(commit, "Commit");
        var pass = commit.Body.Instructions.Single(i => i.OpCode == OpCodes.Ldloc_S && i.Operand == site.Next.Operand && i.Offset < invoke.Offset);
        Check(pass.Next.OpCode == OpCodes.Stloc_S && pass.Next.Operand == invoke.Previous.Operand &&
            ((MethodReference)invoke.Operand).DeclaringType.FullName == jobs.FullName, "commit forwards map mode to native jobs");
        var mode = Method(jobs, "Commit").Body.Instructions.Single(i => i.Operand is ParameterDefinition &&
            ((ParameterDefinition)i.Operand).Name == "fixedPlacement");
        Check(mode.Next.OpCode == OpCodes.Brtrue && Is((Instruction)mode.Next.Operand, "placementMode") &&
            Unique(Method(jobs, ".cctor"), "placementMode").Previous.Previous.Operand as string == "PlacementCells",
            "native job receives PlacementCells for validated sites");
    }

    static void CheckPreview(TypeDefinition adapter)
    {
        var preview = Method(adapter, "CheckPreview");
        var check = Unique(preview, "Check");
        var exists = Unique(preview, "Exists");
        var result = (Instruction)exists.Next.Operand;
        var mine = Mine(preview);
        var snap = Unique(preview, "SnapBounds");
        Check(check.Next.OpCode == OpCodes.Stloc_0 && check.Next.Next.OpCode == OpCodes.Ldloc_0 &&
            check.Next.Next.Next.OpCode == OpCodes.Ldc_I4_3 && check.Next.Next.Next.Next.OpCode == OpCodes.Bne_Un &&
            check.Next.Next.Next.Next.Operand == result && exists.Next.OpCode == OpCodes.Brfalse &&
            exists.Next.Next.Operand == exists.Previous.Previous.Operand && exists.Next.Next.Next.OpCode == OpCodes.Ldloc_1 &&
            exists.Next.Next.Next.Next == mine && mine.Next.OpCode == OpCodes.Brfalse &&
            mine.Next.Operand == snap.Next.Next.Next, "fallback only after InvalidPosition for an existing SoulMine prefab");
        var pc = mine.Next.Next;
        foreach (string name in new[] { "x", "y", "z", "w" })
        {
            Check(pc.OpCode == OpCodes.Ldarg_S && ((ParameterDefinition)pc.Operand).Name == "bound" &&
                Is(pc.Next, name) && pc.Next.OpCode == OpCodes.Ldfld && pc.Next.Next.OpCode == OpCodes.Brtrue &&
                pc.Next.Next.Operand == result, "non-empty footprint keeps map placement " + name);
            pc = pc.Next.Next.Next;
        }
        Check(preview.Body.Instructions.SkipWhile(i => i != pc).Take(9).Select(i => i.OpCode.Code).SequenceEqual(new[] {
            Code.Ldarg_0, Code.Ldloc_1, Code.Ldarg_2, Code.Ldarg_3, Code.Ldarg_1, Code.Ldfld, Code.Ldarg_S, Code.Ldarg_S, Code.Call }) &&
            Is(snap.Previous.Previous.Previous, "Orientation") && ((ParameterDefinition)snap.Previous.Previous.Operand).Name == "position" &&
            ((ParameterDefinition)snap.Previous.Operand).Name == "bound" && ((MethodReference)snap.Operand).Resolve() == Method(adapter, "SnapBounds"),
            "missing footprint snaps the cursor with the preview orientation, only visual position and bound outputs");
        Check(snap.Next.OpCode == OpCodes.Pop && snap.Next.Next.OpCode == OpCodes.Br && snap.Next.Next.Operand == result &&
            result.OpCode == OpCodes.Ldloc_0 && result.Next.OpCode == OpCodes.Ret,
            "discard SnapBounds status and return original rejection");
    }

    static void Verify(ModuleDefinition before, ModuleDefinition after, ModuleDefinition game)
    {
        var adapter = after.GetType("DnoCoop.GameAdapter.ConstructionCommandAdapter");
        var geometry = Method(adapter, "SupportsGeometry");
        var original = Method(before.GetType(adapter.FullName), "SupportsGeometry");
        for (int mask = 0; mask < 64; mask++)
        {
            Check(Geometry(original, mask) == (mask == 15), "original geometry " + mask);
            Check(Geometry(geometry, mask) == ((mask & 31) == 15), "new geometry " + mask);
        }
        var resolve = Method(adapter, "CheckResolved");
        CheckDispatch(resolve, game.GetType("Systems.ConstructionSystems.ConstructionSystem"));
        CheckSites(adapter, game.GetType("Utility.NativeContainers.GlobalMap"));
        CheckHost(adapter);
        CheckPreview(adapter);

        // Remove only the known changed ranges in memory and compare every method body.
        var cut = original.Body.Instructions.Single(i => i.Operand is GenericInstanceMethod &&
            ((GenericInstanceMethod)i.Operand).GenericArguments.Single().Name == "FarmField");
        var tail = original.Body.Instructions.Skip(original.Body.Instructions.IndexOf(cut) + 1).ToArray();
        foreach (var i in tail.Take(7).Concat(tail.Skip(10))) original.Body.Instructions.Remove(i);
        var map = Unique(resolve, "HasPlacementForObjectId");
        for (int i = 0; i < 5; i++) resolve.Body.Instructions.Remove(map.Next);
        var preview = Method(adapter, "CheckPreview");
        var gate = Unique(preview, "Exists").Next;
        for (int i = 0; i < 27; i++) preview.Body.Instructions.Remove(gate.Next);
        var methods = after.GetTypes().SelectMany(t => t.Methods).ToDictionary(m => m.FullName);
        var old = before.GetTypes().SelectMany(t => t.Methods).ToArray();
        Check(methods.Count == old.Length, "method inventory retained");
        foreach (var m in old) Check(Body(m) == Body(methods[m.FullName]), "unexpected change " + m.FullName);
        Console.WriteLine("PASS SoulMine " + checks + " checks, 64 prefab combinations, 4 placement cases, " +
            old.Length + " method bodies compared. Preview fallback, native placement, fog, pending occupancy and host validation IL only.");
    }

    public static int Main(string[] args)
    {
        try
        {
            if (args.Length != 4) throw new ArgumentException("inputAdapter.dll outputAdapter.dll refsDir coreDir");
            using (var resolver = new DefaultAssemblyResolver())
            {
                resolver.AddSearchDirectory(args[3]);
                resolver.AddSearchDirectory(args[2]);
                var read = new ReaderParameters { AssemblyResolver = resolver };
                using (var before = ModuleDefinition.ReadModule(args[0], read))
                using (var after = ModuleDefinition.ReadModule(args[1], read))
                using (var game = ModuleDefinition.ReadModule(Path.Combine(args[2], "DNO.Main.dll"), read))
                    Verify(before, after, game);
            }
            return 0;
        }
        catch (Exception error) { Console.WriteLine(error); return 1; }
    }
}
