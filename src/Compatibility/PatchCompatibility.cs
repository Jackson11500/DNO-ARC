using System;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

// Game-version admission checks are disabled at the user's request.
// Old checkpoint game/mod fingerprints are also ignored at the user's request.
// Peer identity, save format/content/integrity and normal command protocol remain checked.
public static class PatchCompatibility
{
    public static void Main(string[] args)
    {
        try
        {
            var resolver = new DefaultAssemblyResolver();
            resolver.AddSearchDirectory(Path.GetDirectoryName(Path.GetFullPath(args[0])));
            foreach (string dir in args.Skip(2)) resolver.AddSearchDirectory(dir);
            using (var assembly = AssemblyDefinition.ReadAssembly(args[0], new ReaderParameters { AssemblyResolver = resolver }))
            {
                var module = assembly.MainModule;
                if (assembly.Name.Name == "DnoCoop.GameAdapter")
                {
                    var method = module.Types.Single(t => t.Name == "BuildCompatibility").Methods.Single(m => m.Name == "Validate");
                    method.Body = new MethodBody(method);
                    method.Body.Instructions.Add(Instruction.Create(OpCodes.Ret));
                    var storage = module.Types.Single(t => t.Name == "CheckpointStorage");
                    var compatible = storage.Methods.Single(m => m.Name == "Compatible");
                    var equality = compatible.Body.Instructions.Select(i => i.Operand).OfType<MethodReference>()
                        .First(m => m.DeclaringType.FullName == "System.String" && m.Name == "op_Equality");
                    var oldFields = compatible.Body.Instructions.Select(i => i.Operand).OfType<FieldReference>().Select(f => f.Name).ToArray();
                    if (!new[] { "GameHash", "AdapterHash", "SchemaHash", "ContentHash" }.All(oldFields.Contains))
                        throw new InvalidOperationException("Checkpoint compatibility shape changed");
                    var saved = compatible.Parameters[0].ParameterType.Resolve();
                    var current = compatible.Parameters[1].ParameterType.Resolve();
                    compatible.Body = new MethodBody(compatible);
                    var body = compatible.Body.Instructions;
                    var rejected = Instruction.Create(OpCodes.Ldc_I4_0);
                    body.Add(Instruction.Create(OpCodes.Ldarg_0));
                    body.Add(Instruction.Create(OpCodes.Call, storage.Methods.Single(m => m.Name == "SupportedVersion")));
                    body.Add(Instruction.Create(OpCodes.Brfalse, rejected));
                    foreach (string field in new[] { "SchemaHash", "ContentHash" })
                    {
                        body.Add(Instruction.Create(OpCodes.Ldarg_0));
                        body.Add(Instruction.Create(OpCodes.Ldfld, module.ImportReference(saved.Fields.Single(f => f.Name == field))));
                        body.Add(Instruction.Create(OpCodes.Ldarg_1));
                        body.Add(Instruction.Create(OpCodes.Ldfld, module.ImportReference(current.Fields.Single(f => f.Name == field))));
                        body.Add(Instruction.Create(OpCodes.Call, equality));
                        body.Add(Instruction.Create(OpCodes.Brfalse, rejected));
                    }
                    body.Add(Instruction.Create(OpCodes.Ldc_I4_1));
                    body.Add(Instruction.Create(OpCodes.Ret));
                    body.Add(rejected);body.Add(Instruction.Create(OpCodes.Ret));
                    Console.WriteLine("Removed checkpoint game/mod fingerprint gate; protocol/schema/content and file integrity retained.");
                }
                else
                {
                    var plugin = module.Types.Single(t => t.Name == "Plugin");
                    var selectSave = plugin.Methods.Single(m => m.Name == "SelectLobbySave");
                    selectSave.Body.Instructions.Single(i => i.OpCode == OpCodes.Ldstr && (string)i.Operand ==
                        "该存档与当前游戏或模组版本不匹配").Operand = "该存档的数据格式或游戏内容与当前环境不匹配";
                    var awake = plugin.Methods.Single(m => m.Name == "Awake");
                    var code = awake.Body.Instructions;
                    var validate = code.Single(i => i.Operand is MethodReference && ((MethodReference)i.Operand).DeclaringType.Name == "BuildCompatibility");
                    var catchBlock = awake.Body.ExceptionHandlers.Single(h => h.HandlerType == ExceptionHandlerType.Catch &&
                        code.IndexOf(h.TryStart) <= code.IndexOf(validate) && code.IndexOf(h.TryEnd) > code.IndexOf(validate));
                    int start = code.IndexOf(catchBlock.TryStart);
                    var hash = code.First(i => i.OpCode == OpCodes.Ldstr && (string)i.Operand == "A97E2B7E97A751060B5CC2F0730E2D77D6B2444474D52B9A88BA9F9B39D38785");
                    int at = code.IndexOf(hash);
                    // End of the outer FileStream using block, before Harmony installation.
                    int end = awake.Body.ExceptionHandlers.Where(h => h.HandlerType == ExceptionHandlerType.Finally &&
                        code.IndexOf(h.TryStart) <= at && code.IndexOf(h.TryEnd) > at).Max(h => code.IndexOf(h.HandlerEnd));
                    foreach (var handler in awake.Body.ExceptionHandlers.Where(h => code.IndexOf(h.TryStart) >= start &&
                        code.IndexOf(h.HandlerEnd) <= end).ToArray()) awake.Body.ExceptionHandlers.Remove(handler);
                    // Keep existing instruction identities for incoming branch/EH boundaries.
                    for (int i = start; i < end; i++) { code[i].OpCode = OpCodes.Nop; code[i].Operand = null; }
                    // Remaining literal is diagnostic metadata, not an admission check.
                    foreach (var i in code.Where(i => i.OpCode == OpCodes.Ldstr && (string)i.Operand ==
                        "A97E2B7E97A751060B5CC2F0730E2D77D6B2444474D52B9A88BA9F9B39D38785")) i.Operand = "unchecked";
                }
                module.Mvid = Guid.NewGuid();
                assembly.Write(Path.Combine(args[1], Path.GetFileName(args[0])));
                Console.WriteLine("Removed game-version admission: " + assembly.Name.Name);
            }
        }
        catch (Exception e) { Console.WriteLine(e); Environment.ExitCode = 1; }
    }
}
