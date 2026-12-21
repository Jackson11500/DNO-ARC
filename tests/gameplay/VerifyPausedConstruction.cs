using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using Mono.Cecil;
using Mono.Cecil.Cil;

class VerifyPausedConstruction
{
    static int checks;
    static void Check(bool value, string message) { checks++; if (!value) throw new Exception(message); }
    static IEnumerable<TypeDefinition> Types(TypeDefinition t) { yield return t; foreach (var c in t.NestedTypes) foreach (var x in Types(c)) yield return x; }
    static MethodDefinition Method(ModuleDefinition m, string t, string name) { return m.Types.Single(x => x.Name == t).Methods.Single(x => x.Name == name); }
    static bool Call(Instruction i, string name) { var m = i.Operand as MethodReference; return m != null && m.Name == name; }
    static bool Field(Instruction i, string name) { var f = i.Operand as FieldReference; return f != null && f.Name == name; }
    static string Body(MethodDefinition m)
    {
        return String.Join("\n", m.Body.Instructions.Select(i => {
            string op = i.OpCode.Name; if (i.OpCode.OperandType == OperandType.ShortInlineBrTarget) op = op.Substring(0, op.Length - 2);
            object value = i.Operand; if (value is Instruction) value = m.Body.Instructions.IndexOf((Instruction)value);
            if (value is Instruction[]) value = String.Join(",", ((Instruction[])value).Select(x => m.Body.Instructions.IndexOf(x)));
            return op + " " + value;
        }));
    }
    static void Run(string[] args)
    {
        if (args.Length < 3) throw new ArgumentException("Expected adapter.dll, runtime.dll, original runtime.dll, resolver directories");
        var resolver = new DefaultAssemblyResolver(); foreach (var d in args.Skip(3)) resolver.AddSearchDirectory(d);
        foreach (var p in args.Take(3)) resolver.AddSearchDirectory(Path.GetDirectoryName(Path.GetFullPath(p)));
        var read = new ReaderParameters { AssemblyResolver = resolver };
        using (var adapter = AssemblyDefinition.ReadAssembly(args[0], read))
        using (var runtime = AssemblyDefinition.ReadAssembly(args[1], read))
        using (var original = AssemblyDefinition.ReadAssembly(args[2], read))
        {
            var scene = adapter.MainModule.Types.Single(t => t.Name == "SceneWorld");
            var scope = scene.Fields.Single(f => f.Name == "constructionCleanup");
            Check(scope.IsStatic && scope.IsPrivate && scope.FieldType.FullName == "Unity.Entities.ComponentSystemBase", "scope is one private native system reference");
            Check(scope.CustomAttributes.Count(a => a.AttributeType.FullName == "System.ThreadStaticAttribute") == 1, "merged scope retains ThreadStatic");
            var checkScope = Method(adapter.MainModule, "SceneWorld", "IsConstructionCleanup");
            Check(checkScope.Body.Instructions.Any(i => Call(i, "ReferenceEquals")), "scope checks reference identity");
            var cleanup = Method(adapter.MainModule, "SceneWorld", "CleanupConstruction");
            Check(cleanup.Body.Instructions.Any(i => Call(i, "NeedsConstructionCleanup")), "successful applied result required");
            var final = cleanup.Body.ExceptionHandlers.Single(e => e.HandlerType == ExceptionHandlerType.Finally);
            var update = cleanup.Body.Instructions.Single(i => Call(i, "Update"));
            var code = cleanup.Body.Instructions;
            Check(code.IndexOf(update) >= code.IndexOf(final.TryStart) && code.IndexOf(update) < code.IndexOf(final.TryEnd), "native update protected by finally");
            Check(code.Skip(code.IndexOf(final.HandlerStart)).Take(code.IndexOf(final.HandlerEnd) - code.IndexOf(final.HandlerStart)).Any(i => i.OpCode == OpCodes.Stsfld && Field(i, "constructionCleanup")), "finally restores cleanup scope");
            var allAdapter = adapter.MainModule.Types.SelectMany(Types).SelectMany(t => t.Methods).Where(m => m.HasBody).ToArray();
            var callers = allAdapter.Where(m => m.Body.Instructions.Any(i => Call(i, "CleanupConstruction"))).ToArray();
            Check(callers.Length == 1 && callers[0].DeclaringType.Name == "ConstructionCommandAdapter" && callers[0].Name == "Commit", "only authority construction commit enters cleanup scope");
            Check(allAdapter.Where(m => m.Body.Instructions.Any(i => i.OpCode == OpCodes.Stsfld && Field(i, "constructionCleanup"))).SequenceEqual(new[] { cleanup }), "no other production writer can authorize cleanup");
            var policy = adapter.MainModule.Resources.OfType<EmbeddedResource>().Single(r => r.Name.EndsWith("engine-systems.txt"));
            string policyText = System.Text.Encoding.UTF8.GetString(policy.GetResourceData());
            foreach (var denied in new[] { "TreeCleanupSystem", "ConstructionHelpersTrackSystem", "DeadProcessor", "ArmyTrainingSystem", "ResearchSystem" })
                Check(!policyText.Contains(denied), "global policy not expanded: " + denied);
            var allow = Method(runtime.MainModule, "NetworkSession", "AllowManagedUpdate");
            var helper = Method(runtime.MainModule, "NetworkSession", "AllowPausedConstruction");
            var prefix = allow.Body.Instructions.Take(6).ToArray();
            Check(prefix[0].OpCode == OpCodes.Ldarg_0 && prefix[1].OpCode == OpCodes.Ldarg_1 && Call(prefix[2], helper.Name) &&
                prefix[3].Operand == allow.Body.Instructions[6] && prefix[4].OpCode == OpCodes.Ldc_I4_1 && prefix[5].OpCode == OpCodes.Ret, "narrow true-only gate prefix");
            foreach (var i in prefix) allow.Body.Instructions.Remove(i);
            Check(Body(allow) == Body(Method(original.MainModule, "NetworkSession", "AllowManagedUpdate")), "original frozen gate preserved byte-for-byte after prefix");
            foreach (var property in new[] { "Running", "Paused", "Failed", "PeerUnavailable", "ClosingSession", "InCampaignNode", "SandboxSaveFreezesWorld", "MapTransitionActive" })
                Check(helper.Body.Instructions.Count(i => Call(i, "get_" + property)) == 1, "guard retained: " + property);
            foreach (var field in new[] { "host", "nativeMenuExitRequested", "recoveryFrozenWorld", "recovering", "recoveryConnectionPending", "pendingDisconnect", "pendingFailure" })
                Check(helper.Body.Instructions.Count(i => Field(i, field)) == 1, "field guard retained: " + field);
            Check(helper.Body.Instructions.Count(i => Call(i, "OwnsWorld")) == 1 && helper.Body.Instructions.Count(i => Call(i, "CinematicGameplayFrozen")) == 1, "world ownership and movie freeze required");
            Check(!helper.Body.Instructions.Any(i => Call(i, "get_SavingCheckpoint") || Call(i, "get_PreparingCheckpointLoad") || Call(i, "get_ColdLobbyNegotiating")), "background checkpoint/lobby work does not skip cleanup of accepted builds");
            Check(helper.Body.Instructions.Count(i => i.OpCode == OpCodes.Isinst && ((TypeReference)i.Operand).FullName == "Systems.ConstructionHelpersTrackSystem") == 1 &&
                helper.Body.Instructions.Count(i => Call(i, "IsConstructionCleanup")) == 1, "only visual helper and exact scoped cleanup admitted");
            foreach (var m in new[] { helper, checkScope, cleanup }) foreach (var i in m.Body.Instructions)
            {
                if (i.Operand is Instruction) Check(m.Body.Instructions.Contains((Instruction)i.Operand), "valid branch");
                var mr = i.Operand as MethodReference; if (mr != null) Check(mr.Resolve() != null, "resolved method " + mr);
                var fr = i.Operand as FieldReference; if (fr != null) Check(fr.Resolve() != null, "resolved field " + fr);
            }
        }
        Console.WriteLine("PASS paused construction IL: " + checks + " checks; authority scope and original freeze gate preserved; replica allowlist unchanged.");
    }
    static void Main(string[] args) { try { Run(args); } catch (Exception e) { Console.WriteLine(e); Environment.ExitCode = 1; } }
}
