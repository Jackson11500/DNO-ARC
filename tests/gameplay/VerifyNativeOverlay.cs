using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

class VerifyNativeOverlay
{
    static IEnumerable<TypeDefinition> Types(TypeDefinition t) { yield return t; foreach (var child in t.NestedTypes) foreach (var item in Types(child)) yield return item; }
    static string Body(MethodDefinition method)
    {
        if (!method.HasBody) return "";
        var list = method.Body.Instructions;
        return String.Join("\n", list.Select(i => { string op = i.OpCode.Name; if (i.OpCode.OperandType == OperandType.ShortInlineBrTarget) op = op.Substring(0, op.Length - 2); object arg = i.Operand; if (arg is Instruction) arg = list.IndexOf((Instruction)arg); if (arg is Instruction[]) arg = String.Join(",", ((Instruction[])arg).Select(x => list.IndexOf(x))); return op + " " + arg; }));
    }
    static void Check(bool ok, string message) { if (!ok) throw new Exception(message); }
    static bool Calls(MethodDefinition method, string type, string name) { return method.HasBody && method.Body.Instructions.Any(i => i.Operand is MethodReference && ((MethodReference)i.Operand).DeclaringType.Name == type && ((MethodReference)i.Operand).Name == name); }
    static void Main(string[] args) { try { Run(args); } catch (Exception e) { Console.WriteLine(e); Environment.ExitCode = 1; } }
    static void Run(string[] args)
    {
        var resolver = new DefaultAssemblyResolver(); foreach (string directory in args.Skip(2)) resolver.AddSearchDirectory(directory);
        resolver.AddSearchDirectory(Path.GetDirectoryName(Path.GetFullPath(args[1])));
        var parameters = new ReaderParameters { AssemblyResolver = resolver };
        using (var old = AssemblyDefinition.ReadAssembly(args[0], parameters))
        using (var current = AssemblyDefinition.ReadAssembly(args[1], parameters))
        {
            var methods = current.MainModule.Types.SelectMany(Types).SelectMany(t => t.Methods).ToArray();
            var original = old.MainModule.Types.SelectMany(Types).SelectMany(t => t.Methods).ToArray();
            var allowed = new HashSet<string> { "LocalConstructionPreview.Draw", "LocalConstructionPreview.Cancel" };
            foreach (var method in original) {
                var changed = methods.Single(m => m.FullName == method.FullName);
                if (Body(method) != Body(changed)) Check(allowed.Remove(method.DeclaringType.Name + "." + method.Name), "Unexpected method changed: " + method.FullName);
            }
            Check(allowed.Count == 0, "Missing preview lifecycle hook");
            var draw = methods.Single(m => m.DeclaringType.Name == "LocalConstructionPreview" && m.Name == "Draw");
            var cancel = methods.Single(m => m.DeclaringType.Name == "LocalConstructionPreview" && m.Name == "Cancel");
            Check(Calls(draw, "NativeConstructionOverlay", "Draw") && Calls(cancel, "NativeConstructionOverlay", "Release"), "Missing render/release");
            Check(!Calls(draw, "RestrictedPlacementOverlay", "Draw"), "Old resource placement custom mesh remains");
            var helper = current.MainModule.Types.Single(t => t.Name == "NativeConstructionOverlay");
            Check(Calls(helper.Methods.Single(m => m.Name == "GenerateMask"), "GenerateConstructionOverlayMaskJob", "Schedule"), "Native mask job missing");
            Check(Calls(helper.Methods.Single(m => m.Name == "Upload"), "Texture2D", "LoadRawTextureData"), "Original overlay texture upload missing");
            Check(Types(helper).SelectMany(t => t.Methods).Any(m => m.HasBody && m.Body.Instructions.Any(i => i.OpCode == OpCodes.Ldstr && (string)i.Operand == "UpdateOverlay")), "Original selection overlay restore missing");
            var generate = helper.Methods.Single(m => m.Name == "GenerateMask");
            var cleanup = generate.Body.ExceptionHandlers.Single(h => h.HandlerType == ExceptionHandlerType.Finally && generate.Body.Instructions.SkipWhile(i => i != h.HandlerStart).TakeWhile(i => i != h.HandlerEnd).Count(i => i.OpCode == OpCodes.Stsfld && i.Operand is FieldReference && ((FieldReference)i.Operand).DeclaringType.Name == "GameState") == 3);
            Check(cleanup != null, "Temporary native buffers are not restored in finally");
            var safeDraw = helper.Methods.Single(m => m.Name == "Draw");
            Check(safeDraw.Body.ExceptionHandlers.Any(h => h.HandlerType == ExceptionHandlerType.Catch) && !safeDraw.Body.Instructions.Any(i => i.OpCode == OpCodes.Throw || i.OpCode == OpCodes.Rethrow), "Cosmetic display failure must not stop the session");
            int references = 0;
            foreach (var method in methods.Where(m => !original.Any(o => o.FullName == m.FullName)).Concat(new[] { draw, cancel }).Where(m => m.HasBody))
            {
                foreach (var instruction in method.Body.Instructions) {
                    if (instruction.Operand is Instruction) Check(method.Body.Instructions.Contains((Instruction)instruction.Operand), "Invalid branch");
                    if (instruction.Operand is Instruction[]) foreach (var target in (Instruction[])instruction.Operand) Check(method.Body.Instructions.Contains(target), "Invalid switch");
                    var call = instruction.Operand as MethodReference;
                    var field = instruction.Operand as FieldReference;
                    if (call != null) {
                        Check(call.Resolve() != null, "Unresolved method " + call); references++;
                        if (method.DeclaringType == helper || method.DeclaringType.DeclaringType == helper) {
                            Check(!(call.DeclaringType.Name == "EntityManager" && new[] { "CreateEntity", "Instantiate", "DestroyEntity", "AddComponent", "AddComponentData", "SetComponentData" }.Contains(call.Name)), "Simulation write from overlay");
                            Check(!(call.Name == ".ctor" && new[] { "Material", "Texture2D", "GameObject", "Mesh" }.Contains(call.DeclaringType.Name)), "Custom render resources replace native appearance");
                            Check(!(call.DeclaringType.Name == "ConstructionSystem" && call.Name == "Update"), "Guest construction simulation enabled");
                        }
                    }
                    if (field != null) { Check(field.Resolve() != null, "Unresolved field " + field); references++; }
                }
                foreach (var handler in method.Body.ExceptionHandlers) Check(method.Body.Instructions.Contains(handler.TryStart) && method.Body.Instructions.Contains(handler.HandlerStart) && (handler.TryEnd == null || method.Body.Instructions.Contains(handler.TryEnd)) && (handler.HandlerEnd == null || method.Body.Instructions.Contains(handler.HandlerEnd)), "Invalid exception region");
            }
            Check(!current.MainModule.GetTypeReferences().Any(t => t.Scope.Name == "NativeConstructionOverlay"), "External helper dependency remains");
            Console.WriteLine("PASS native overlay IL: 2 preview hooks; original mask/texture/selection restore; no simulation writes or custom material; " + references + " references resolved.");
        }
    }
}
