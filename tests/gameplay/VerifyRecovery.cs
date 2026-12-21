using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

class VerifyRecovery
{
    static IEnumerable<TypeDefinition> Types(TypeDefinition t) { yield return t; foreach (var n in t.NestedTypes) foreach (var x in Types(n)) yield return x; }
    static void Check(bool value, string message) { if (!value) throw new Exception(message); }
    static bool Calls(Instruction i, string type, string name) { var m = i.Operand as MethodReference; return m != null && m.DeclaringType.Name == type && m.Name == name; }
    static string Body(MethodDefinition m)
    {
        if (!m.HasBody) return ""; var list = m.Body.Instructions;
        return String.Join("\n", list.Select(i => { string op = i.OpCode.Name; if (i.OpCode.OperandType == OperandType.ShortInlineBrTarget) op = op.Substring(0, op.Length - 2);
            object operand = i.Operand; if (operand is Instruction) operand = list.IndexOf((Instruction)operand);
            if (operand is Instruction[]) operand = String.Join(",", ((Instruction[])operand).Select(x => list.IndexOf(x))); return op + " " + operand; }));
    }
    static void Main(string[] args) { try { Run(args); } catch (Exception e) { Console.WriteLine(e); Environment.ExitCode = 1; } }
    static void Run(string[] args)
    {
        var resolver = new DefaultAssemblyResolver(); foreach (var path in args.Skip(2)) resolver.AddSearchDirectory(path);
        resolver.AddSearchDirectory(Path.GetDirectoryName(Path.GetFullPath(args[1])));
        var rp = new ReaderParameters { AssemblyResolver = resolver };
        var old = AssemblyDefinition.ReadAssembly(args[0], rp); var current = AssemblyDefinition.ReadAssembly(args[1], rp);
        var all = current.MainModule.Types.SelectMany(Types).SelectMany(t => t.Methods).ToArray(); var inspect = new HashSet<MethodDefinition>(all);
        var allowed = new HashSet<string> { "NetworkWorld..ctor", "WavePresentationWorld..ctor" }; int changed = 0, references = 0;
        foreach (var method in old.MainModule.Types.SelectMany(Types).SelectMany(t => t.Methods))
        {
            var n = all.Single(m => m.FullName == method.FullName);
            if (Body(method) == Body(n)) inspect.Remove(n);
            else { Check(allowed.Remove(method.DeclaringType.Name + "." + method.Name), "unexpected edit " + method.FullName); changed++; }
        }
        Check(allowed.Count == 0, "missing constructor hook");
        foreach (var method in inspect.Where(m => m.HasBody))
        {
            foreach (var instruction in method.Body.Instructions)
            {
                if (instruction.Operand is Instruction) Check(method.Body.Instructions.Contains((Instruction)instruction.Operand), "invalid branch");
                if (instruction.Operand is Instruction[]) foreach (var i in (Instruction[])instruction.Operand) Check(method.Body.Instructions.Contains(i), "invalid switch");
                var mr = instruction.Operand as MethodReference; if (mr != null) { Check(mr.Resolve() != null, "missing method " + mr); references++; }
                var fr = instruction.Operand as FieldReference; if (fr != null) { Check(fr.Resolve() != null, "missing field " + fr); references++; }
            }
            foreach (var handler in method.Body.ExceptionHandlers)
            {
                var list = method.Body.Instructions;
                Check(list.Contains(handler.TryStart) && list.Contains(handler.HandlerStart), "invalid exception start");
                Check(handler.TryEnd == null || list.Contains(handler.TryEnd), "invalid try end");
                Check(handler.HandlerEnd == null || list.Contains(handler.HandlerEnd), "invalid handler end");
                Check(list.IndexOf(handler.TryStart) < list.IndexOf(handler.TryEnd), "empty try");
                Check(list.IndexOf(handler.HandlerStart) < list.IndexOf(handler.HandlerEnd), "empty handler");
            }
        }
        Check(!current.MainModule.GetTypeReferences().Any(t => t.Scope.Name == "ConstructionRollback"), "external helper dependency");
        var ctor = all.Single(m => m.DeclaringType.Name == "NetworkWorld" && m.Name == ".ctor"); var code = ctor.Body.Instructions;
        var repair = code.Single(i => Calls(i, "CrewReferences", "RestoreLoadedOwners"));
        Check(code.IndexOf(repair) < code.IndexOf(code.First(i => Calls(i, "ResearchWorld", ".ctor"))), "crew check is after resource construction");
        Check(code.Count(i => Calls(i, "ConstructionRollback", "Track")) == 25, "construction resource ownership changed");
        Check(code.Count(i => Calls(i, "ConstructionRollback", "TrackReset")) == 2, "UI rollback hooks changed");
        Check(code.Any(i => i.OpCode == OpCodes.Rethrow), "original exception is swallowed or replaced");
        Check(ctor.Body.ExceptionHandlers.Last().HandlerType == ExceptionHandlerType.Catch, "outer rollback handler missing");
        foreach (var track in code.Where(i => Calls(i, "ConstructionRollback", "Track")))
        {
            var load = track.Previous; if (load.OpCode == OpCodes.Box) load = load.Previous;
            Check(load.OpCode == OpCodes.Ldfld && ((FieldReference)load.Operand).Name != "world", "game-owned World must not be disposed");
        }
        var wave = all.Single(m => m.DeclaringType.Name == "WavePresentationWorld" && m.Name == ".ctor");
        Check(wave.Body.Instructions.IndexOf(wave.Body.Instructions.Single(i => Calls(i, "Dictionary`2", "ContainsKey"))) <
            wave.Body.Instructions.IndexOf(wave.Body.Instructions.Single(i => Calls(i, "EntityManager", "CreateEntityQuery"))), "duplicate guard allocated query first");
        Console.WriteLine("PASS recovery boundary: " + changed + " constructor edits; " + references + " references; 25 owned resources, 2 UI resets; ownership validator and normal Dispose unchanged.");
    }
}
