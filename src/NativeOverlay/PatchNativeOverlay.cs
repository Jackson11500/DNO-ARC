using System;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

public static partial class PatchAdapter
{
    static void Main(string[] args) { try { Run(args); } catch (Exception e) { Console.WriteLine(e); Environment.ExitCode = 1; } }
    static FieldDefinition F(TypeDefinition type, string name) { return type.Fields.Single(f => f.Name == name); }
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
            Merge(helper.MainModule.Types.Single(t => t.FullName == "DnoCoop.GameAdapter.NativeConstructionOverlay"));
            var overlay = types["DnoCoop.GameAdapter.NativeConstructionOverlay"];
            var preview = target.Types.Single(t => t.Name == "LocalConstructionPreview");
            if (preview.Fields.Any(f => f.Name == "nativeOverlay")) throw new InvalidOperationException("Native overlay already applied");
            var field = new FieldDefinition("nativeOverlay", FieldAttributes.Private, overlay);
            preview.Fields.Add(field);
            var disabled = new FieldDefinition("disabledNativeOverlayRequest", FieldAttributes.Private, F(preview, "request").FieldType);
            preview.Fields.Add(disabled);
            var draw = preview.Methods.Single(m => m.Name == "Draw");
            // Replace the former custom resource-placement mesh with the native mask.
            var oldMesh = draw.Body.Instructions.Single(i => i.Operand is MethodReference && ((MethodReference)i.Operand).DeclaringType.Name == "RestrictedPlacementOverlay" && ((MethodReference)i.Operand).Name == "Draw");
            oldMesh.OpCode = OpCodes.Pop; oldMesh.Operand = null;
            var il = draw.Body.GetILProcessor();
            foreach (var exit in draw.Body.Instructions.Where(i => i.OpCode == OpCodes.Ret).ToArray())
            {
                // Mutating the existing ret preserves any incoming branch/EH targets.
                exit.OpCode = OpCodes.Ldarg_0; exit.Operand = null;
                var cursor = exit;
                Action<Instruction> emit = instruction => { il.InsertAfter(cursor, instruction); cursor = instruction; };
                emit(Instruction.Create(OpCodes.Ldflda, field));
                emit(Instruction.Create(OpCodes.Ldarg_0)); emit(Instruction.Create(OpCodes.Ldflda, disabled));
                foreach (string name in new[] { "manager", "placement", "request", "farmRoot", "farmFields", "visualPosition", "previewOrientation", "routePreview" }) {
                    emit(Instruction.Create(OpCodes.Ldarg_0)); emit(Instruction.Create(OpCodes.Ldfld, F(preview, name)));
                }
                emit(Instruction.Create(OpCodes.Call, overlay.Methods.Single(m => m.Name == "Draw")));
                emit(Instruction.Create(OpCodes.Ret));
            }
            var cancel = preview.Methods.Single(m => m.Name == "Cancel");
            il = cancel.Body.GetILProcessor();
            foreach (var exit in cancel.Body.Instructions.Where(i => i.OpCode == OpCodes.Ret).ToArray()) {
                exit.OpCode = OpCodes.Ldarg_0; exit.Operand = null;
                var address = Instruction.Create(OpCodes.Ldflda, field); il.InsertAfter(exit, address);
                var release = Instruction.Create(OpCodes.Call, overlay.Methods.Single(m => m.Name == "Release")); il.InsertAfter(address, release);
                il.InsertAfter(release, Instruction.Create(OpCodes.Ret));
            }
            foreach (var type in target.Types.SelectMany(AllTypes)) foreach (var method in type.Methods.Where(m => m.HasBody)) {
                LongBranches(method); method.Body.MaxStackSize = Math.Max(16, method.Body.MaxStackSize);
            }
            target.Mvid = Guid.NewGuid();
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(args[2])));
            assembly.Write(args[2]);
            Console.WriteLine("Native construction overlay: original cell jobs, mask/material and selection restore; no simulation preview entities.");
        }
    }
}
