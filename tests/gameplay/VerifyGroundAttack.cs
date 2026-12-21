using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

class VerifyGroundAttack
{
    static int checks;
    static void Check(bool ok, string why) { if (!ok) throw new Exception(why); checks++; }
    static IEnumerable<TypeDefinition> Types(TypeDefinition t)
    { yield return t; foreach (var child in t.NestedTypes) foreach (var item in Types(child)) yield return item; }
    static MethodDefinition M(AssemblyDefinition a, string type, string method)
    { return a.MainModule.Types.Single(t => t.Name == type).Methods.Single(m => m.Name == method); }
    static bool Call(Instruction i, string type, string name)
    { var m = i.Operand as MethodReference; return m != null && m.DeclaringType.Name == type && m.Name == name; }
    static string Body(MethodDefinition m)
    {
        if (!m.HasBody) return ""; var code = m.Body.Instructions;
        return String.Join("\n", code.Select(i => {
            string op = i.OpCode.Name; if (i.OpCode.OperandType == OperandType.ShortInlineBrTarget) op = op.Substring(0, op.Length - 2);
            object v = i.Operand;
            if (v is Instruction) v = code.IndexOf((Instruction)v);
            if (v is Instruction[]) v = String.Join(",", ((Instruction[])v).Select(x => code.IndexOf(x)));
            return op + " " + v;
        }));
    }
    static void Inspect(AssemblyDefinition before, AssemblyDefinition after, string helper, params string[] changes)
    {
        var oldMethods = before.MainModule.Types.SelectMany(Types).SelectMany(t => t.Methods).ToDictionary(m => m.FullName);
        var newMethods = after.MainModule.Types.SelectMany(Types).SelectMany(t => t.Methods).ToDictionary(m => m.FullName);
        var expected = new HashSet<string>(changes);
        foreach (var prior in oldMethods.Values)
        {
            Check(newMethods.ContainsKey(prior.FullName), "existing method retained " + prior.FullName);
            if (Body(prior) == Body(newMethods[prior.FullName])) continue;
            Check(expected.Remove(prior.DeclaringType.Name + "." + prior.Name), "only scoped methods change " + prior.FullName);
        }
        Check(expected.Count == 0, "all declared changes applied");
        foreach (var method in newMethods.Values)
        {
            if (!oldMethods.ContainsKey(method.FullName)) Check(method.DeclaringType.FullName.Contains(helper), "only new module methods added");
            if (!method.HasBody || (oldMethods.ContainsKey(method.FullName) && Body(oldMethods[method.FullName]) == Body(method))) continue;
            foreach (var i in method.Body.Instructions)
            {
                if (i.Operand is Instruction) Check(method.Body.Instructions.Contains((Instruction)i.Operand), "valid branch");
                if (i.Operand is Instruction[]) foreach (var t in (Instruction[])i.Operand) Check(method.Body.Instructions.Contains(t), "valid switch");
                var call = i.Operand as MethodReference; if (call != null) Check(call.Resolve() != null, "resolved " + call.FullName);
                var field = i.Operand as FieldReference; if (field != null) Check(field.Resolve() != null, "resolved " + field.FullName);
            }
        }
        Check(!after.MainModule.AssemblyReferences.Any(a => a.Name.StartsWith("GroundAttack")), "no development helper DLL dependency");
    }
    static string Resource(AssemblyDefinition a, string name)
    { using (var r = new StreamReader(a.MainModule.Resources.OfType<EmbeddedResource>().Single(x => x.Name == name).GetResourceStream())) return r.ReadToEnd(); }
    static void PrefixOnly(MethodDefinition old, MethodDefinition now, string gate)
    {
        var branch = now.Body.Instructions.First(i => i.OpCode.Name == gate);
        var original = (Instruction)branch.Operand;
        while (now.Body.Instructions[0] != original) now.Body.Instructions.RemoveAt(0);
        Check(Body(old) == Body(now), "original " + old.DeclaringType.Name + "." + old.Name + " follows unchanged after new-operation prefix");
    }
    public static void Main(string[] args) { try { Run(args); } catch (Exception e) { Console.WriteLine(e); Environment.ExitCode = 1; } }
    static void Run(string[] args)
    {
        if (args.Length < 3) throw new ArgumentException("original core, original adapter, ground-attack directory, resolver directories...");
        var resolver = new DefaultAssemblyResolver(); resolver.AddSearchDirectory(args[2]);
        foreach (string dir in args.Skip(3)) resolver.AddSearchDirectory(dir);
        resolver.AddSearchDirectory(Path.GetDirectoryName(Path.GetFullPath(args[0])));
        resolver.AddSearchDirectory(Path.GetDirectoryName(Path.GetFullPath(args[1])));
        var rp = new ReaderParameters { AssemblyResolver = resolver };
        using (var oldCore = AssemblyDefinition.ReadAssembly(args[0], rp))
        using (var oldAdapter = AssemblyDefinition.ReadAssembly(args[1], rp))
        using (var core = AssemblyDefinition.ReadAssembly(Path.Combine(args[2], "DnoCoop.Core.dll"), rp))
        using (var adapter = AssemblyDefinition.ReadAssembly(Path.Combine(args[2], "DnoCoop.GameAdapter.dll"), rp))
        {
            Inspect(oldCore, core, "GroundAttackProtocol", "Protocol.ValidateCommand");
            Inspect(oldAdapter, adapter, "GroundAttack", "UnitCommandAdapter.Commit", "NetworkWorld.CaptureTowerCombatInput", "ReplicaGate.FilterInput");
            var op = core.MainModule.Types.Single(t => t.Name == "Operation");
            Check(op.Fields.Single(f => f.Name == "AttackPoint").Constant.Equals((byte)30), "explicit free operation 30");
            var validation = M(core, "Protocol", "ValidateCommand");
            Check(validation.Body.Instructions.Count(i => Call(i, "GroundAttackProtocol", "Validate")) == 1, "extra constraints run once");
            validation.Body.Instructions.RemoveAt(0); validation.Body.Instructions.RemoveAt(0);
            var ceiling = validation.Body.Instructions.Single(i => i.OpCode == OpCodes.Ldc_I4_S && Convert.ToInt32(i.Operand) == 30 && i.Next.OpCode == OpCodes.Bgt);
            ceiling.Operand = (sbyte)29;
            Check(Body(M(oldCore, "Protocol", "ValidateCommand")) == Body(validation), "original protocol validation intact except operation ceiling");
            PrefixOnly(M(oldAdapter, "UnitCommandAdapter", "Commit"), M(adapter, "UnitCommandAdapter", "Commit"), "bne.un");
            PrefixOnly(M(oldAdapter, "NetworkWorld", "CaptureTowerCombatInput"), M(adapter, "NetworkWorld", "CaptureTowerCombatInput"), "brfalse");
            var ground = adapter.MainModule.Types.Single(t => t.Name == "GroundAttack");
            var commit = ground.Methods.Single(m => m.Name == "Commit");
            foreach (string name in new[] { "IsInAttackRange", "IsAttackAvailable" })
                Check(commit.Body.Instructions.Any(i => Call(i, "UnitAttackUtility", name)), "native range/navigation utility reused " + name);
            Check(commit.Body.Instructions.Count(i => i.Operand is MethodReference && ((MethodReference)i.Operand).DeclaringType.Name == "ResearchAffectUtility`3" && ((MethodReference)i.Operand).Name == "GetData") == 2, "native unit and tower research applied");
            Check(commit.Body.Instructions.Any(i => Call(i, "GlobalMap", "GetPlayableMapRealCellIndex")), "actual map bounds checked before native index usage");
            foreach (var m in ground.Methods.Where(m => m.HasBody)) foreach (var i in m.Body.Instructions)
            {
                var field = i.Operand as FieldReference;
                Check(field == null || (field.Name != "UnitAreaMap" && field.Name != "RayState"), "no host mouse-derived execution state");
                var call = i.Operand as MethodReference;
                Check(call == null || !(call.Name == "Update" && call.DeclaringType.Name.Contains("System")), "no native simulation update bypass");
            }
            const string namePolicy = "DnoCoop.GameAdapter.engine-systems.txt";
            var before = Resource(oldAdapter, namePolicy).Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            var after = Resource(adapter, namePolicy).Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            Check(after.Except(before).SequenceEqual(new[] { "Systems.DrawSystems.AttackPointCursorDrawSystem" }) && !before.Except(after).Any(), "only original display cursor added to policy");
            Check(!after.Contains("Systems.FightSystems.AttackPointTrackSystem"), "guest native ground attack simulation stays disabled");
            foreach (var resource in oldAdapter.MainModule.Resources.OfType<EmbeddedResource>().Where(r => r.Name != namePolicy))
                Check(Resource(oldAdapter, resource.Name) == Resource(adapter, resource.Name), "existing resource unchanged " + resource.Name);
        }
        Console.WriteLine("PASS GroundAttack IL: " + checks + " checks; one protocol and three adapter method changes, display-only policy addition.");
    }
}
