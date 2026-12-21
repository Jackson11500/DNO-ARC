using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using Mono.Cecil;
using Mono.Cecil.Cil;

class VerifyStartSettingsAudit
{
    static int checks;
    static void Check(bool ok, string why) { if (!ok) throw new Exception(why); checks++; }
    static IEnumerable<TypeDefinition> Types(TypeDefinition t) { yield return t; foreach (var n in t.NestedTypes) foreach (var x in Types(n)) yield return x; }
    static bool Call(Instruction i, string type, string name) { var m = i.Operand as MethodReference; return m != null && m.DeclaringType.Name == type && m.Name == name; }
    static string Body(MethodDefinition method)
    {
        if (!method.HasBody) return "";
        var code = method.Body.Instructions;
        return String.Join("\n", code.Select(i => {
            string op = i.OpCode.Name;
            if (i.OpCode.OperandType == OperandType.ShortInlineBrTarget) op = op.Substring(0, op.Length - 2);
            object value = i.Operand;
            if (value is Instruction) value = code.IndexOf((Instruction)value);
            if (value is Instruction[]) value = String.Join(",", ((Instruction[])value).Select(v => code.IndexOf(v)));
            return op + " " + value;
        }));
    }
    static MethodDefinition M(AssemblyDefinition a, string type, string name) { return a.MainModule.Types.Single(t => t.Name == type).Methods.Single(m => m.Name == name); }
    static void Compare(AssemblyDefinition before, AssemblyDefinition after, params string[] changed)
    {
        var expected = new HashSet<string>(changed);
        var newer = after.MainModule.Types.SelectMany(Types).SelectMany(t => t.Methods).ToDictionary(m => m.FullName);
        foreach (var old in before.MainModule.Types.SelectMany(Types).SelectMany(t => t.Methods))
        {
            Check(newer.ContainsKey(old.FullName), "original method retained");
            var current = newer[old.FullName]; newer.Remove(old.FullName);
            if (Body(old) == Body(current)) continue;
            Check(expected.Remove(old.DeclaringType.Name + "." + old.Name), "unexpected changed method " + old.FullName);
        }
        Check(expected.Count == 0, "all expected hooks installed");
        Check(newer.Keys.All(k => k.Contains("DnoCoop.GameAdapter.StartSettingsAudit")), "only audit helper methods added");
        foreach (var method in after.MainModule.Types.SelectMany(Types).SelectMany(t => t.Methods).Where(m => m.HasBody))
        {
            bool relevant = changed.Contains(method.DeclaringType.Name + "." + method.Name) || method.DeclaringType.FullName.Contains("DnoCoop.GameAdapter.StartSettingsAudit");
            if (!relevant) continue;
            foreach (var i in method.Body.Instructions)
            {
                if (i.Operand is Instruction) Check(method.Body.Instructions.Contains((Instruction)i.Operand), "branch stays in body");
                var called = i.Operand as MethodReference; if (called != null) Check(called.Resolve() != null, "method resolves");
                var field = i.Operand as FieldReference; if (field != null) Check(field.Resolve() != null, "field resolves");
            }
            foreach (var h in method.Body.ExceptionHandlers)
                Check(method.Body.Instructions.Contains(h.TryStart) && method.Body.Instructions.Contains(h.HandlerStart) && (h.TryEnd == null || method.Body.Instructions.Contains(h.TryEnd)) && (h.HandlerEnd == null || method.Body.Instructions.Contains(h.HandlerEnd)), "exception boundaries retained");
        }
    }
    static void Run(string[] args)
    {
        if (args.Length < 3) throw new ArgumentException("original adapter, original runtime, patched directory, dependency directories...");
        var resolver = new DefaultAssemblyResolver(); resolver.AddSearchDirectory(args[2]);
        foreach (string dir in args.Skip(3)) resolver.AddSearchDirectory(dir);
        resolver.AddSearchDirectory(Path.GetDirectoryName(Path.GetFullPath(args[0]))); resolver.AddSearchDirectory(Path.GetDirectoryName(Path.GetFullPath(args[1])));
        var read = new ReaderParameters { AssemblyResolver = resolver };
        using (var a = AssemblyDefinition.ReadAssembly(args[0], read))
        using (var r = AssemblyDefinition.ReadAssembly(args[1], read))
        using (var b = AssemblyDefinition.ReadAssembly(Path.Combine(args[2], "DnoCoop.GameAdapter.dll"), read))
        using (var s = AssemblyDefinition.ReadAssembly(Path.Combine(args[2], "DnoCoop.Runtime.dll"), read))
        {
            Compare(a, b, "NativeStartConfiguration.Begin", "BootstrapWorkflow.CaptureToFile");
            Compare(r, s, "Plugin.SelectLobbyMap", "Plugin.SelectStartOptions", "Plugin.StartInteractiveWorld");
            var begin = M(b, "NativeStartConfiguration", "Begin");
            var start = begin.Body.Instructions.Single(i => Call(i, "MainMenu", "StartNewGame"));
            Check(Call(start.Previous, "StartSettingsAudit", "Native") && start.Previous.Previous.OpCode == OpCodes.Dup, "native settings duplicated without consuming original start arguments");
            var capture = M(b, "BootstrapWorkflow", "CaptureToFile");
            var ret = capture.Body.Instructions.Single(i => i.OpCode == OpCodes.Ret);
            Check(Call(ret.Previous, "StartSettingsAudit", "Captured") && ret.Previous.Previous.OpCode == OpCodes.Ldloc, "capture logs payload beneath original return object");
            Check(((VariableDefinition)ret.Previous.Previous.Operand).VariableType.Name == "SaveContainer", "capture hook uses actual save payload");
            foreach (string name in new[] { "WriteAllBytes", "Move" })
                Check(capture.Body.Instructions.Count(i => Call(i, "File", name)) == M(a, "BootstrapWorkflow", "CaptureToFile").Body.Instructions.Count(i => Call(i, "File", name)), "original file persistence retained: " + name);
            Check(capture.Body.Instructions.Any(i => Call(i, "BootstrapReferenceValidator", "ValidateReplicaPair")), "bootstrap validation retained");
            var entry = M(s, "Plugin", "StartInteractiveWorld");
            var prepare = entry.Body.Instructions.Single(i => Call(i, "Plugin", "PrepareInteractiveRole"));
            Check(Call(prepare.Previous, "StartSettingsAudit", "Selection") && prepare.Previous.Previous.OpCode == OpCodes.Ldstr && (string)prepare.Previous.Previous.Operand == "start", "start selection is logged before role preparation");
            foreach (string name in new[] { "SelectLobbyMap", "SelectStartOptions" })
            {
                var method = M(s, "Plugin", name);
                Check(method.Body.Instructions.Where(i => i.OpCode == OpCodes.Ret).All(i => Call(i.Previous, "StartSettingsAudit", "Selection")), "selection return hooks are complete");
                Check(method.Body.Instructions.Any(i => Call(i, "LobbyConnection", "Select")), "authoritative selection retained");
            }
            foreach (var assembly in new[] { b, s })
                Check(!assembly.MainModule.GetTypeReferences().Any(t => t.Scope.Name == "StartSettingsAudit" || t.Scope.Name == "StartSettingsAuditHelper"), "no helper DLL runtime dependency");
        }
        Console.WriteLine("PASS StartSettingsAudit IL: " + checks + " checks; exactly two adapter and three runtime methods changed; native start, authoritative selection and bootstrap persistence retained.");
    }
    public static void Main(string[] args) { try { Run(args); } catch (Exception e) { Console.WriteLine(e); Environment.ExitCode = 1; } }
}
