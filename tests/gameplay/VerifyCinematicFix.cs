using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

class VerifyCinematicFix
{
    static int references, changed;
    static void Check(bool value, string message) { if (!value) throw new Exception(message); }
    static IEnumerable<TypeDefinition> Types(TypeDefinition type) { yield return type; foreach (var child in type.NestedTypes) foreach (var t in Types(child)) yield return t; }
    static string Body(MethodDefinition m)
    {
        if (!m.HasBody) return ""; var list = m.Body.Instructions;
        return String.Join("\n", list.Select(i => { string op = i.OpCode.Name;
            if (i.OpCode.OperandType == OperandType.ShortInlineBrTarget) op = op.Substring(0, op.Length - 2);
            object operand = i.Operand; if (operand is Instruction) operand = list.IndexOf((Instruction)operand);
            if (operand is Instruction[]) operand = String.Join(",", ((Instruction[])operand).Select(x => list.IndexOf(x))); return op + " " + operand; }));
    }
    static bool Calls(Instruction i, string name) { var m = i.Operand as MethodReference; return m != null && m.Name == name; }
    static MethodDefinition M(AssemblyDefinition a, string type, string method) { return a.MainModule.Types.Single(t => t.Name == type).Methods.Single(m => m.Name == method); }
    static void Inspect(AssemblyDefinition old, AssemblyDefinition current, string[] expected)
    {
        var permitted = new HashSet<string>(expected); var now = current.MainModule.Types.SelectMany(Types).SelectMany(t => t.Methods).ToArray();
        var changedMethods = new HashSet<MethodDefinition>(now);
        foreach (var m in old.MainModule.Types.SelectMany(Types).SelectMany(t => t.Methods))
        {
            var n = now.Single(x => x.FullName == m.FullName);
            if (Body(m) == Body(n)) changedMethods.Remove(n);
            else { Check(permitted.Remove(m.DeclaringType.Name + "." + m.Name), "unexpected edit: " + m.FullName); changed++; }
        }
        Check(permitted.Count == 0, "missing edit: " + String.Join(", ", permitted));
        foreach (var m in changedMethods.Where(m => m.HasBody)) foreach (var i in m.Body.Instructions)
        {
            if (i.Operand is Instruction) Check(m.Body.Instructions.Contains((Instruction)i.Operand), "invalid branch: " + m);
            if (i.Operand is Instruction[]) foreach (var x in (Instruction[])i.Operand) Check(m.Body.Instructions.Contains(x), "invalid switch");
            var method = i.Operand as MethodReference; if (method != null) { Check(method.Resolve() != null, "missing method " + method); references++; }
            var field = i.Operand as FieldReference; if (field != null) { Check(field.Resolve() != null, "missing field " + field); references++; }
        }
        Check(!current.MainModule.GetTypeReferences().Any(t => t.Scope.Name == "CinematicDiagnostics"), "helper DLL leaked into runtime dependency");
    }
    static void Main(string[] args) { try { Run(args); } catch (Exception e) { Console.WriteLine(e); Environment.ExitCode = 1; } }
    static void Run(string[] args)
    {
        var resolver = new DefaultAssemblyResolver(); resolver.AddSearchDirectory(Path.GetDirectoryName(Path.GetFullPath(args[1])));
        foreach (var p in args.Skip(4)) resolver.AddSearchDirectory(p); var read = new ReaderParameters { AssemblyResolver = resolver };
        var oldAdapter = AssemblyDefinition.ReadAssembly(args[0], read); var adapter = AssemblyDefinition.ReadAssembly(args[1], read);
        var oldRuntime = AssemblyDefinition.ReadAssembly(args[2], read); var runtime = AssemblyDefinition.ReadAssembly(args[3], read);
        Inspect(oldAdapter, adapter, new[] { "CinematicWorld.BeforeCreate", "CinematicWorld.BeforeShow", "CinematicWorld.AfterShow", "CinematicWorld.CaptureNative", "CinematicWorld.Apply", "NetworkWorld.Render" });
        Inspect(oldRuntime, runtime, new[] { "Plugin.Awake", "Plugin.CinematicFrame", "Plugin.CinematicError", "NetworkSession.AuthorityFrozen", "NetworkSession.Boundary" });
        var render = M(adapter, "NetworkWorld", "Render");
        Check(render.Body.Instructions.Count(i => Calls(i, "get_CinematicPresentationSpeed")) == 2, "replica extrapolation/UI overlay missing");
        Check(render.Body.Instructions.Count(i => i.OpCode == OpCodes.Ldfld && i.Operand is FieldReference && ((FieldReference)i.Operand).Name == "sessionSpeed") == 3, "metrics speed was changed");
        var boundary = M(runtime, "NetworkSession", "Boundary");
        Check(boundary.Body.Instructions.Count(i => Calls(i, "GameplayCommandsPaused")) == 2, "gameplay command guard missing");
        Check(boundary.Body.Instructions.Count(i => Calls(i, "TickCinematics")) == 1, "cinematic network tick must remain live");
        Check(M(runtime, "NetworkSession", "AuthorityFrozen").Body.Instructions.Any(i => Calls(i, "CinematicGameplayFrozen")), "native simulation freeze missing");
        var getter = M(adapter, "CinematicWorld", "get_GameplayFrozen");
        Check(getter.Body.Instructions.Any(i => Calls(i, "get_InPlay")), "native view visibility must govern release");
        Check(!M(runtime, "NetworkSession", "CinematicGameplayFrozen").Body.Instructions.Any(i => i.OpCode == OpCodes.Stfld && ((FieldReference)i.Operand).Name == "timeState"), "movie must not overwrite room time state");
        Check(Body(M(oldRuntime, "NetworkSession", "ApplyTimeState")) == Body(M(runtime, "NetworkSession", "ApplyTimeState")), "manual pause/speed changed");
        Check(Body(M(oldAdapter, "CinematicWorld", "Frame")) == Body(M(adapter, "CinematicWorld", "Frame")), "movie clock/Ready changed");
        Check(Body(M(oldAdapter, "CinematicWorld", "CanAdvance")) == Body(M(adapter, "CinematicWorld", "CanAdvance")), "movie readiness changed");
        Console.WriteLine("PASS cinematic IL: " + changed + " scoped edits; " + references + " references; movie protocol, frame clock and room time state unchanged.");
    }
}
