using System;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

static class VerifyFinaleInfantry
{
    static void Check(bool ok, string name) { if (!ok) throw new Exception(name); }
    static bool Has(Instruction i, string name) { return i.Operand is MemberReference && ((MemberReference)i.Operand).Name == name; }
    static string Body(MethodDefinition m)
    {
        if (!m.HasBody) return "";
        var code = m.Body.Instructions;
        return String.Join("\n", code.Select(i => i.OpCode.Name + " " + (i.Operand is Instruction ?
            code.IndexOf((Instruction)i.Operand).ToString() : i.Operand is Instruction[] ?
            String.Join(",", ((Instruction[])i.Operand).Select(b => code.IndexOf(b))) : Convert.ToString(i.Operand))));
    }

    static void Boundary(string before, string after, string dll, string[] expected)
    {
        using (var old = ModuleDefinition.ReadModule(Path.Combine(before, dll)))
        using (var next = ModuleDefinition.ReadModule(Path.Combine(after, dll)))
        {
            var methods = next.GetTypes().SelectMany(t => t.Methods).ToDictionary(m => m.FullName);
            foreach (var m in old.GetTypes().SelectMany(t => t.Methods))
            {
                string key = m.DeclaringType.Name + "." + m.Name;
                if (expected.Contains(key)) continue;
                Check(Body(m) == Body(methods[m.FullName]), "unexpected change " + m.FullName);
            }
            Check(!next.AssemblyReferences.Any(r => r.Name == "FogWire" || r.Name == "FinaleInfantryHelper") &&
                !next.AssemblyReferences.Select(r => r.FullName).Except(old.AssemblyReferences.Select(r => r.FullName)).Any(),
                "unexpected dependency " + dll);
        }
    }

    static void Run(string[] args)
    {
        const string adapter = "DnoCoop.GameAdapter.dll";
        // VerifyPacketBuffers checks the remaining Core stage through to the final binary.
        Boundary(args[2], args[4], "DnoCoop.Core.dll", new[] { "Protocol.Encode", "Protocol.Decode" });
        Boundary(args[2], args[3], adapter, new[] { "InfantryReplica.Capture", "InfantryReplica.Create",
            "InfantryReplica.ValidateFaction", "NetworkWorld..ctor" });
        using (var resolver = new DefaultAssemblyResolver())
        {
            resolver.AddSearchDirectory(args[0]); resolver.AddSearchDirectory(args[1]);
            var rp = new ReaderParameters { AssemblyResolver = resolver };
            using (var mod = ModuleDefinition.ReadModule(Path.Combine(args[0], adapter), rp))
            using (var game = ModuleDefinition.ReadModule(Path.Combine(args[1], "DNO.Main.dll"), rp))
            {
                var mission = game.GetType("Systems.MissionEventsSystems.InnerMissionEventSystem");
                var source = mission.Methods.Single(m => m.Name == "Mission6Update").Body.Instructions;
                Check(source.Any(i => Has(i, "isWin")) && source.Any(i => Has(i, "mission6EnemyForSpawn")) &&
                    source.Any(i => Has(i, "mission6CountForSpawn")) &&
                    source.Any(i => Convert.ToString(i.Operand).Contains("AddComponent<Components.InnerMissionEventObject>")) &&
                    !source.Any(i => Convert.ToString(i.Operand).Contains("HideUnitInFog")), "native event shape");
                var world = mod.GetType("DnoCoop.GameAdapter.NetworkWorld");
                var bind = world.Methods.Single(m => m.IsConstructor && !m.IsStatic).Body.Instructions.Single(i => Has(i,"finaleProgress"));
                Check(bind.OpCode == OpCodes.Stfld && Has(bind.Previous,"missionProgress"), "world outcome binding");
                var infantry = mod.GetType("DnoCoop.GameAdapter.InfantryReplica");
                var capture = infantry.Methods.Single(m => m.Name == "Capture").Body.Instructions;
                var create = infantry.Methods.Single(m => m.Name == "Create").Body.Instructions;
                var validate = infantry.Methods.Single(m => m.Name == "ValidateFaction").Body.Instructions;
                Check(capture.Single(i => Has(i,"ValidateFaction")).Previous.OpCode == OpCodes.Ldarg_1, "live actor");
                var guard = create.Single(i => Has(i,"ValidateFaction"));
                Check(guard.Previous.OpCode == OpCodes.Ldloc_0 && guard.Offset < create.First(i => Has(i,"Instantiate")).Offset, "prefab checked before instantiate");
                var allow = validate.Single(i => Has(i,"Allows"));
                var citizen = validate.First(i => Has(i,"Citizen")).Next;
                var normal = validate.Single(i => Has(i,"Flags")).Next.Next.Next;
                Check(citizen.OpCode == OpCodes.Brtrue && citizen.Operand == allow.Next.Next &&
                    allow.Next.Next.OpCode == OpCodes.Ldstr && allow.Next.Next.Next.Next.OpCode == OpCodes.Throw,
                    "citizen still fails and unknown missing fog still throws");
                Check(normal.OpCode == OpCodes.Brtrue && allow.Next.OpCode == OpCodes.Brtrue &&
                    normal.Operand == allow.Next.Operand && Has(((Instruction)normal.Operand).Next,"CrewCount"), "normal and finale retain crew gate");
                var setter = create.Single(i => Convert.ToString(i.Operand).Contains("Set<Components.RawComponents.HideUnitInFog>"));
                Check(create.Any(i => i.OpCode == OpCodes.Brfalse && i.Operand == setter.Next && i.Previous.OpCode == OpCodes.And &&
                    i.Previous.Previous.OpCode == OpCodes.Ldc_I4_4 && Has(i.Previous.Previous.Previous, "Flags")), "absent fog preserved");
                var helper = mod.GetType("DnoCoop.GameAdapter.FinaleInfantry");
                var calls = helper.Methods.SelectMany(m => m.Body.Instructions).Select(i => i.Operand).OfType<MethodReference>().ToArray();
                Check(calls.Any(m => m.Name == "get_CurrentOutcome") && calls.Any(m => m.DeclaringType.Name == "MissionActorComponents" && m.Name == "Capture"), "effective outcome and live markers");
                foreach (var call in calls)
                {
                    Check(call.Resolve() != null, "unresolved " + call);
                    if (call.DeclaringType.Name == "EntityManager") Check(call.Name == "HasComponent", "ECS write");
                }
                Check(!helper.Methods.SelectMany(m => m.Body.Instructions).Any(i => i.OpCode == OpCodes.Stfld || i.OpCode == OpCodes.Stsfld), "no field mutation");
            }
        }
        Console.WriteLine("PASS native Mission6 event, host and replica guards, crew/citizen rejection, conditional fog, read-only helper, protocol and adapter scope.");
    }
    static void Main(string[] args) { try { Run(args); } catch (Exception e) { Console.WriteLine(e); Environment.ExitCode = 1; } }
}
