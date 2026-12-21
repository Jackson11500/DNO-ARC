using System;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

public static partial class PatchAdapter
{
    static TypeDefinition T(ModuleDefinition module, string name) { return module.Types.Single(t => t.Name == name); }
    static MethodDefinition M(TypeDefinition type, string name) { return type.Methods.Single(m => m.Name == name); }
    static bool Call(Instruction i, string type, string name) { var m = i.Operand as MethodReference; return m != null && m.DeclaringType.Name == type && m.Name == name; }
    static void Before(MethodDefinition method, Instruction point, params Instruction[] code) { foreach (var instruction in code) method.Body.GetILProcessor().InsertBefore(point, instruction); }
    static void Result(MethodDefinition method, MethodReference audit, string stage)
    {
        foreach(var ret in method.Body.Instructions.Where(i => i.OpCode == OpCodes.Ret).ToArray())
        {
            ret.OpCode = OpCodes.Ldarg_0;
            var text = Instruction.Create(OpCodes.Ldstr, stage);
            var call = Instruction.Create(OpCodes.Call, audit);
            var end = Instruction.Create(OpCodes.Ret);
            var il = method.Body.GetILProcessor(); il.InsertAfter(ret, text); il.InsertAfter(text, call); il.InsertAfter(call, end);
        }
    }
    public static void Main(string[] args)
    {
        try
        {
            if (args.Length < 4) throw new ArgumentException("adapter/runtime input.dll helper.dll/patched-adapter.dll output-directory [resolver directories...]");
            var resolver = new DefaultAssemblyResolver(); foreach(var dir in args.Skip(3)) resolver.AddSearchDirectory(dir);
            resolver.AddSearchDirectory(Path.GetDirectoryName(Path.GetFullPath(args[1])));
            var read = new ReaderParameters { AssemblyResolver = resolver };
            using(var assembly = AssemblyDefinition.ReadAssembly(args[1], read))
            using(var helper = AssemblyDefinition.ReadAssembly(args[2], read))
            {
                target = assembly.MainModule;
                if(args[0] == "adapter")
                {
                    Merge(T(helper.MainModule, "StartSettingsAudit"));
                    var audit = T(target, "StartSettingsAudit");
                    var begin = M(T(target, "NativeStartConfiguration"), "Begin");
                    var start = begin.Body.Instructions.Single(i => Call(i, "MainMenu", "StartNewGame"));
                    Before(begin, start, Instruction.Create(OpCodes.Dup), Instruction.Create(OpCodes.Call, M(audit, "Native")));
                    var capture = M(T(target, "BootstrapWorkflow"), "CaptureToFile");
                    var saved = capture.Body.Variables.First(v => v.VariableType.Name == "SaveContainer");
                    var ret = capture.Body.Instructions.Single(i => i.OpCode == OpCodes.Ret);
                    // The original return object remains on the stack. Log only after
                    // codec validation and both world files were successfully written.
                    Before(capture, ret, Instruction.Create(OpCodes.Ldloc, saved), Instruction.Create(OpCodes.Call, M(audit, "Captured")));
                }
                else if(args[0] == "runtime")
                {
                    var audit = target.ImportReference(M(T(helper.MainModule, "StartSettingsAudit"), "Selection"));
                    var plugin = T(target, "Plugin");
                    Result(M(plugin, "SelectLobbyMap"), audit, "mapSelectionResult");
                    Result(M(plugin, "SelectStartOptions"), audit, "optionsSelectionResult");
                    var start = M(plugin, "StartInteractiveWorld");
                    var prepare = start.Body.Instructions.Single(i => Call(i, "Plugin", "PrepareInteractiveRole"));
                    Before(start, prepare, Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldstr, "start"), Instruction.Create(OpCodes.Call, audit));
                }
                else throw new ArgumentException("Unknown stage");
                foreach(var type in target.Types.SelectMany(AllTypes)) foreach(var method in type.Methods.Where(m => m.HasBody)) { LongBranches(method); method.Body.MaxStackSize = Math.Max(16, method.Body.MaxStackSize); }
                Directory.CreateDirectory(args[3]); target.Mvid = Guid.NewGuid(); assembly.Write(Path.Combine(args[3], Path.GetFileName(args[1])));
                Console.WriteLine("StartSettingsAudit: passive selection/native/initial-bootstrap evidence; startup and save semantics unchanged.");
            }
        }
        catch(Exception error) { Console.WriteLine(error); Environment.ExitCode = 1; }
    }
}
