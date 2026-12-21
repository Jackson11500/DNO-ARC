using System;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

public static partial class PatchAdapter
{
    static void Main(string[] args)
    {
        try { Run(args); }
        catch (Exception e) { Console.WriteLine(e); Environment.ExitCode = 1; }
    }

    static void Run(string[] args)
    {
        if (args.Length < 3) throw new ArgumentException("input-adapter helper-dll output-adapter [reference-directory ...]");
        var resolver = new DefaultAssemblyResolver();
        resolver.AddSearchDirectory(Path.GetDirectoryName(Path.GetFullPath(args[0])));
        foreach (string directory in args.Skip(3)) resolver.AddSearchDirectory(directory);
        var parameters = new ReaderParameters { AssemblyResolver = resolver };
        using (var assembly = AssemblyDefinition.ReadAssembly(args[0], parameters))
        using (var helper = AssemblyDefinition.ReadAssembly(args[1], parameters))
        {
            target = assembly.MainModule;
            if (assembly.Name.Name != "DnoCoop.GameAdapter") throw new InvalidOperationException("Checkpoint validation requires GameAdapter");
            var validator = target.Types.Single(t => t.FullName == "DnoCoop.GameAdapter.BootstrapReferenceValidator");
            var validate = validator.Methods.Single(m => m.Name == "Validate");
            if (!validate.IsStatic || validate.Parameters.Count != 1 || validate.Parameters[0].ParameterType.FullName != "Newtonsoft.Json.Linq.JObject" ||
                validate.ReturnType.FullName != "System.Int32" || validator.Methods.Any(m => m.Name == "ValidateBeforeCrewCheck"))
                throw new InvalidOperationException("Bootstrap reference validator shape changed or patch already applied");
            Merge(helper.MainModule.Types.Single(t => t.FullName == "DnoCoop.GameAdapter.CheckpointCrewValidation"));
            var original = CloneOriginal(validate, "ValidateBeforeCrewCheck");
            validate.Body = new MethodBody(validate) { InitLocals = true, MaxStackSize = 2 };
            var result = new VariableDefinition(target.TypeSystem.Int32);
            validate.Body.Variables.Add(result);
            var il = validate.Body.GetILProcessor();
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Call, original);
            il.Emit(OpCodes.Stloc, result);
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Call, types["DnoCoop.GameAdapter.CheckpointCrewValidation"].Methods.Single(m => m.Name == "Validate"));
            il.Emit(OpCodes.Ldloc, result);
            il.Emit(OpCodes.Ret);
            foreach (var type in target.Types.SelectMany(AllTypes))
                foreach (var method in type.Methods.Where(m => m.HasBody)) LongBranches(method);
            target.Mvid = Guid.NewGuid();
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(args[2])));
            assembly.Write(args[2]);
            Console.WriteLine("Checkpoint crew preflight added; original reference and runtime ownership checks retained.");
        }
    }
}
