using System;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

public static partial class PatchAdapter
{
    static TypeDefinition T(ModuleDefinition module, string name) { return module.Types.Single(t => t.Name == name); }
    static MethodDefinition M(TypeDefinition type, string name) { return type.Methods.Single(m => m.Name == name); }
    static void Before(MethodDefinition m, Instruction point, params Instruction[] code) { foreach (var i in code) m.Body.GetILProcessor().InsertBefore(point, i); }
    static void Tail(MethodDefinition m, Func<Instruction[]> factory)
    {
        foreach (var ret in m.Body.Instructions.Where(i => i.OpCode == OpCodes.Ret).ToArray())
        {
            var code = factory(); ret.OpCode = code[0].OpCode; ret.Operand = code[0].Operand; var prior = ret;
            foreach (var i in code.Skip(1).Concat(new[] { Instruction.Create(OpCodes.Ret) })) { m.Body.GetILProcessor().InsertAfter(prior, i); prior = i; }
        }
    }
    static void Main(string[] args) { try { Run(args); } catch (Exception error) { Console.WriteLine(error); Environment.ExitCode = 1; } }
    // adapter/runtime, input DLL, helper or patched-adapter DLL, output directory, resolver directories...
    static void Run(string[] args)
    {
        var resolver = new DefaultAssemblyResolver(); foreach (var p in args.Skip(3)) resolver.AddSearchDirectory(p);
        var read = new ReaderParameters { AssemblyResolver = resolver };
        var assembly = AssemblyDefinition.ReadAssembly(args[1], read); target = assembly.MainModule;
        var helper = AssemblyDefinition.ReadAssembly(args[2], read); TypeDefinition diagnostic;
        if (args[0] == "adapter")
        {
            Merge(T(helper.MainModule, "CinematicDiagnostics")); diagnostic = types["DnoCoop.GameAdapter.CinematicDiagnostics"];
            var cinematic = T(target, "CinematicWorld");
            foreach (string name in new[] { "BeforeCreate", "BeforeShow" })
            {
                string stage = name;
                Tail(M(cinematic, name), delegate { return new[] { Instruction.Create(OpCodes.Ldstr, "cinematic" + stage), Instruction.Create(OpCodes.Call, M(diagnostic, "Decision")) }; });
            }
            Tail(M(cinematic, "AfterShow"), delegate { return new[] { Instruction.Create(OpCodes.Call, M(diagnostic, "Shown")) }; });
            Tail(M(cinematic, "CaptureNative"), delegate { return new[] { Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Call, M(diagnostic, "Capture")) }; });
            Tail(M(cinematic, "Apply"), delegate { return new[] { Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldarg_1), Instruction.Create(OpCodes.Call, M(diagnostic, "Applied")) }; });
            AddPauseAdapter();
        }
        else if (args[0] == "runtime")
        {
            diagnostic = T(helper.MainModule, "CinematicDiagnostics"); var plugin = T(target, "Plugin");
            Tail(M(plugin, "Awake"), delegate { return new[] { Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Call, target.ImportReference(M(diagnostic, "Install"))) }; });
            var frame = M(plugin, "CinematicFrame");
            // Log after the original Frame has set the adapter's allowed/solo flags.
            Tail(frame, delegate { return new[] { Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldarg_1), Instruction.Create(OpCodes.Call, target.ImportReference(M(diagnostic, "Frame"))) }; });
            var error = M(plugin, "CinematicError"); Before(error, error.Body.Instructions[0], Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Call, target.ImportReference(M(diagnostic, "Error"))));
            AddPauseRuntime(helper.MainModule);
        }
        else throw new ArgumentException("Expected adapter or runtime");
        foreach (var type in target.Types.SelectMany(AllTypes)) foreach (var m in type.Methods.Where(m => m.HasBody)) { LongBranches(m); m.Body.MaxStackSize = Math.Max(16, m.Body.MaxStackSize); }
        Directory.CreateDirectory(args[3]); target.Mvid = Guid.NewGuid(); assembly.Write(Path.Combine(args[3], Path.GetFileName(args[1])));
        Console.WriteLine("Cinematic gameplay freeze and passive diagnostics added: " + assembly.Name.Name + "; playback protocol and configured room speed preserved");
    }
}
