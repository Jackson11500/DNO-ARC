using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

class VerifyTargeting
{
    static int checks;
    static void Check(bool value, string why) { if (!value) throw new Exception(why); checks++; }
    static IEnumerable<TypeDefinition> Types(TypeDefinition t)
    {
        yield return t;
        foreach (var nested in t.NestedTypes) foreach (var child in Types(nested)) yield return child;
    }
    static MethodDefinition Method(ModuleDefinition module, string type, string name)
    { return module.Types.Single(t => t.Name == type).Methods.Single(m => m.Name == name); }
    static bool Reference(Instruction i, string type, string name)
    {
        var m = i.Operand as MemberReference;
        return m != null && m.DeclaringType != null && m.DeclaringType.Name == type && m.Name == name;
    }
    static bool Generic(Instruction i, string method, string arg)
    {
        var m = i.Operand as GenericInstanceMethod;
        return m != null && m.Name == method && m.GenericArguments.Count == 1 && m.GenericArguments[0].Name == arg;
    }
    // Compare bodies by instruction indices so branch widening and Cecil token reordering are harmless.
    static string Body(MethodDefinition m)
    {
        if (!m.HasBody) return "";
        var code = m.Body.Instructions;
        Func<Instruction, int> index = i => i == null ? code.Count : code.IndexOf(i);
        var body = code.Select(i => {
            string op = i.OpCode.Name;
            if (i.OpCode.OperandType == OperandType.ShortInlineBrTarget) op = op.Substring(0, op.Length - 2);
            object v = i.Operand;
            if (v is Instruction) v = index((Instruction)v);
            if (v is Instruction[]) v = String.Join(",", ((Instruction[])v).Select(index));
            return op + " " + v;
        });
        var handlers = m.Body.ExceptionHandlers.Select(h =>
            String.Join(",", h.HandlerType, h.CatchType, index(h.TryStart), index(h.TryEnd),
                        index(h.HandlerStart), index(h.HandlerEnd), index(h.FilterStart)));
        return String.Join("\n", body.Concat(handlers));
    }
    static void Capture(ModuleDefinition before, ModuleDefinition after)
    {
        var d = Method(after, "NetworkWorld", "CaptureDefenseInput").Body.Instructions;
        Check(d.Count == 15 && d[0].OpCode == OpCodes.Ldarg_0 && Reference(d[1], "NetworkWorld", "manager") &&
              d[2].OpCode == OpCodes.Ldarg_0 && Reference(d[3], "NetworkWorld", "ids") &&
              d[4].OpCode == OpCodes.Ldarg_1 && d[5].OpCode == OpCodes.Ldarg_2 && d[6].OpCode == OpCodes.Ldarg_0 &&
              d[7].OpCode == OpCodes.Ldflda && Reference(d[7], "NetworkWorld", "sequence") && d[8].OpCode == OpCodes.Ldarg_3 &&
              d[9].OpCode == OpCodes.Ldarg_0 && Reference(d[10], "NetworkWorld", "notify") &&
              d[11].OpCode == OpCodes.Ldarg_0 && Reference(d[12], "NetworkWorld", "audit") &&
              d[13].OpCode == OpCodes.Call && Reference(d[13], "UnitTargeting", "CaptureDefense") && d[14].OpCode == OpCodes.Ret,
              "same entity, epoch, by-ref sequence, request queue and callbacks");

        var original = Method(before, "NetworkWorld", "CaptureInput");
        var capture = Method(after, "NetworkWorld", "CaptureInput");
        var code = capture.Body.Instructions;
        var bridge = code.Single(i => Reference(i, "UnitTargeting", "SelectedForOrder"));
        Check(bridge.OpCode == OpCodes.Call && bridge.Previous.OpCode == OpCodes.Ldloc &&
              ((VariableDefinition)bridge.Previous.Operand).VariableType.FullName == "DnoCoop.Core.Operation" &&
              Generic(bridge.Previous.Previous.Previous, "ReadOnly", "UnitBase"), "original selection receives current operation");
        Check(code.Single(i => Reference(i, "NetworkWorld", "CaptureDefenseInput")).Next.OpCode == OpCodes.Brfalse &&
              code.Any(i => Reference(i, "NetworkWorld", "CaptureStopInput")) &&
              code.Any(i => Reference(i, "NetworkWorld", "CaptureTowerCombatInput")) &&
              code.Any(i => Reference(i, "NetworkWorld", "FreezeFormation")), "original capture chain and formation snapshot");
        // Remove just the new operation argument and restore the query for a full comparison.
        code.Remove(bridge.Previous);
        var query = original.Body.Instructions[code.IndexOf(bridge)];
        Check(Reference(query, "EntityManager", "CreateEntityQuery") && query.OpCode == bridge.OpCode, "original query anchor");
        bridge.Operand = query.Operand;
        Check(Body(capture) == Body(original), "capture order, one-time destruction and unrelated input unchanged");
    }
    static void Commit(ModuleDefinition before, ModuleDefinition after)
    {
        var original = Method(before, "NetworkWorld", "Commit");
        var commit = Method(after, "NetworkWorld", "Commit");
        var code = commit.Body.Instructions;
        var calls = code.Where(i => Reference(i, "UnitTargeting", "Dispatch")).ToArray();
        Check(calls.Length == 2, "one defense and one unit dispatcher");
        foreach (var call in calls)
        {
            var entry = code.Skip(code.IndexOf(call) - 7).Take(7).ToArray();
            var prior = original.Body.Instructions[code.IndexOf(call) - 5];
            Check(entry[0].OpCode == OpCodes.Ldftn && entry[0].Operand.ToString() == prior.Operand.ToString() &&
                  (call == calls[0] ? Reference(prior, "NetworkWorld", "CommitDefense") : Reference(prior, "UnitCommandAdapter", "Commit")),
                  "delegate bound to original authority receiver and method");
            Check(entry[1].OpCode == OpCodes.Newobj &&
                  ((MethodReference)entry[1].Operand).DeclaringType.FullName == "System.Func`2<DnoCoop.Core.CommandEnvelope,DnoCoop.Core.CommandResult>" &&
                  entry[2].OpCode == OpCodes.Ldloc_0 && entry[3].OpCode == OpCodes.Ldfld &&
                  entry[4].OpCode == OpCodes.Ldarg_0 && entry[5].OpCode == OpCodes.Ldarg_0 &&
                  Reference(entry[6], "NetworkWorld", "world") && call.OpCode == OpCodes.Call, "original order and host world supplied");
            foreach (int n in new[] { 0, 1, 4, 5, 6 }) code.Remove(entry[n]);
            call.OpCode = prior.OpCode; call.Operand = prior.Operand;
        }
        Check(Body(commit) == Body(original), "mission guard, role checks, authority, unrelated operations and result paths unchanged");
        var defense = Method(after, "NetworkWorld", "CommitDefense").Body.Instructions;
        Check(defense.Any(i => Reference(i, "Protocol", "ValidateCommand")) &&
              defense.Any(i => Generic(i, "SetComponentData", "UnitSearchFilterState")) &&
              defense.Any(i => Generic(i, "AddComponent", "UpdateUnitTargetTask")) &&
              defense.Count(i => Reference(i, "GameStateUpdateTasksUtility", "UpdateGameState")) == 2,
              "existing filter write, native retarget trigger and both HUD refreshes remain");
    }
    static void Helper(ModuleDefinition module)
    {
        var helper = module.GetType("DnoCoop.GameAdapter.UnitTargeting");
        var all = Types(helper).SelectMany(t => t.Methods).SelectMany(m => m.Body.Instructions).ToArray();
        foreach (var method in Types(helper).SelectMany(t => t.Methods))
        {
            var body = method.Body.Instructions;
            foreach (var i in body)
            {
                if (i.Operand is Instruction) Check(body.Contains((Instruction)i.Operand), "valid helper branch");
                var field = i.Operand as FieldReference;
                if (field != null) Check(field.Resolve() != null, "resolved field " + field.FullName);
                var call = i.Operand as MethodReference;
                if (call == null) continue;
                Check(call.Resolve() != null, "resolved method " + call.FullName);
                Check(call.DeclaringType.Name != "Input" && call.Name != "Update" && call.Name != "Send" &&
                      call.Name != "Submit" && call.Name != "Commit" && call.Name != "CommitDefense" &&
                      call.Name != "SetComponentData" && call.Name != "AddComponent" && call.Name != "RemoveComponent" &&
                      call.Name != "DestroyEntity", "no keyboard polling, extra submission, direct state mutation or simulation tick");
            }
        }
        var capture = Method(module, "UnitTargeting", "CaptureDefense").Body.Instructions;
        foreach (string component in new[] { "UnitSwitchStateCommand", "CommandParameterData", "CommandViewUpdateTag",
                                              "InConstruction", "TowerPlaceReference", "PlaceElement", "UnitSearchFilterState" })
            Check(capture.Any(i => Generic(i, "HasComponent", component)), "input and eligibility guard " + component);
        foreach (string component in new[] { "Selected", "TowerPlace", "UnitSearchFilterState" })
            Check(capture.Any(i => Generic(i, "ReadOnly", component)), "selection includes " + component);
        Check(capture.Any(i => Generic(i, "GetBuffer", "PlaceElement")) &&
              capture.Any(i => Reference(i, "DynamicBuffer`1", "get_Item")) &&
              capture.Any(i => Reference(i, "HashSet`1", "Add")), "indexed garrison read and selection deduplication");
        var validate = capture.Single(i => Reference(i, "Protocol", "ValidateCommand"));
        var enqueue = capture.Single(i => Reference(i, "List`1", "Add") && ((MethodReference)i.Operand).DeclaringType.FullName.Contains("CommandEnvelope"));
        Check(validate.Offset < enqueue.Offset && capture.Any(i => i.OpCode == OpCodes.Stind_I8 && i.Offset > validate.Offset &&
              i.Offset < enqueue.Offset), "one validated request advances one sequence");
        var selection = Method(module, "UnitTargeting", "SelectedForOrder").Body.Instructions;
        Check(selection.Count(i => Reference(i, "EntityManager", "CreateEntityQuery")) == 2 &&
              selection.Any(i => Generic(i, "ReadOnly", "UnitOnTower")) &&
              selection.Any(i => Reference(i, "EntityQueryDesc", "None")), "ground formation exclusions and original query fallback");
        foreach (string component in new[] { "Enemy", "Dead", "DelayedDestroy", "Disabled", "BuildingDestroyRequest", "Health", "UnitBase", "UnitOnTower" })
            Check(all.Any(i => Generic(i, "HasComponent", component)), "eligibility check " + component);
        Check(all.Any(i => Reference(i, "NetworkWorld", "Resolve")) && all.Any(i => Reference(i, "CommandFormationContext", "Group")) &&
              all.Any(i => Reference(i, "Protocol", "IsDefense")) && all.Any(i => Reference(i, "UnitTargeting", "WithSurvivors")),
              "host resolves identities and canonical groups");
        var reduce = Method(module, "UnitTargeting", "WithSurvivors").Body.Instructions;
        Check(reduce.Any(i => Reference(i, "Protocol", "ValidateCommand")) && reduce.Any(i => Reference(i, "CommandEnvelope", "Freeze")) &&
              reduce.Any(i => Reference(i, "FormationPlan", "Groups") && i.OpCode == OpCodes.Stfld),
              "host validates and freezes before filtering formation");
    }
    static void Verify(ModuleDefinition before, ModuleDefinition after)
    {
        var old = before.Types.SelectMany(Types).SelectMany(t => t.Methods).ToDictionary(m => m.FullName);
        var current = after.Types.SelectMany(Types).SelectMany(t => t.Methods).ToDictionary(m => m.FullName);
        var allowed = new HashSet<string> { "CaptureInput", "CaptureDefenseInput", "Commit" };
        foreach (var m in old.Values)
        {
            Check(current.ContainsKey(m.FullName), "retained " + m.FullName);
            if (Body(m) != Body(current[m.FullName]))
                Check(m.DeclaringType.Name == "NetworkWorld" && allowed.Remove(m.Name), "unexpected modification " + m.FullName);
        }
        Check(allowed.Count == 0, "exactly three NetworkWorld methods changed");
        var added = new HashSet<TypeDefinition>(Types(after.GetType("DnoCoop.GameAdapter.UnitTargeting")));
        foreach (var method in current.Values.Where(m => !old.ContainsKey(m.FullName)))
            Check(added.Contains(method.DeclaringType), "new code stays in targeting helper");
        Check(!after.AssemblyReferences.Select(r => r.FullName).Except(before.AssemblyReferences.Select(r => r.FullName)).Any(),
              "no new runtime assembly dependency");
        Check(before.Resources.Count == after.Resources.Count, "embedded policy count unchanged");
        foreach (var resource in before.Resources.OfType<EmbeddedResource>())
            Check(resource.GetResourceData().SequenceEqual(after.Resources.OfType<EmbeddedResource>().Single(r => r.Name == resource.Name).GetResourceData()),
                  "unchanged resource " + resource.Name);
        Helper(after);
        Capture(before, after);
        Commit(before, after);
    }
    static void Main(string[] args)
    {
        try
        {
            if (args.Length != 4) throw new ArgumentException("input adapter, output adapter, core directory, references directory");
            using (var resolver = new DefaultAssemblyResolver())
            {
                resolver.AddSearchDirectory(Path.GetDirectoryName(Path.GetFullPath(args[1])));
                resolver.AddSearchDirectory(args[2]);
                resolver.AddSearchDirectory(args[3]);
                var rp = new ReaderParameters { AssemblyResolver = resolver };
                using (var input = AssemblyDefinition.ReadAssembly(args[0], rp))
                using (var output = AssemblyDefinition.ReadAssembly(args[1], rp))
                    Verify(input.MainModule, output.MainModule);
            }
            Console.WriteLine("PASS targeting IL. " + checks + " checks, three bounded NetworkWorld changes, native commit and replica policy retained.");
        }
        catch (Exception e) { Console.WriteLine(e); Environment.ExitCode = 1; }
    }
}
