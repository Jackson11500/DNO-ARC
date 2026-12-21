using System;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

// Uses the same Cecil merger as the Scene module; no extra runtime DLL is shipped.
public static partial class PatchAdapter
{
    static TypeDefinition T(string name) { return target.Types.Single(t => t.Name == name); }
    static MethodDefinition M(TypeDefinition type, string name) { return type.Methods.Single(m => m.Name == name); }
    static FieldDefinition F(TypeDefinition type, string name) { return type.Fields.Single(f => f.Name == name); }
    static void Before(MethodDefinition method, Instruction point, params Instruction[] code)
    { foreach (var instruction in code) method.Body.GetILProcessor().InsertBefore(point, instruction); }
    public static void Main(string[] args)
    {
        try
        {
            var resolver = new DefaultAssemblyResolver();
            foreach (string dir in args.Skip(3)) resolver.AddSearchDirectory(dir);
            var rp = new ReaderParameters { AssemblyResolver = resolver };
            using (var assembly = AssemblyDefinition.ReadAssembly(args[1], rp))
            {
                target = assembly.MainModule;
                if (args[0] == "adapter")
                {
                    using (var helper = AssemblyDefinition.ReadAssembly(args[2], rp))
                    {
                        Merge(helper.MainModule.Types.Single(t => t.Name == "InputSupport"));
                        PatchGate();
                        PatchCopy();
                    }
                }
                else if (args[0] == "runtime")
                {
                    var method = M(T("NetworkSession"), "NotifyResult");
                    var message = method.Body.Instructions.Single(i => i.OpCode == OpCodes.Ldstr &&
                        (string)i.Operand == "该操作或目标状态尚未接入当前合作版本。");
                    message.Operand = "当前状态不支持此操作，指令未执行。";
                }
                else throw new ArgumentException("Unknown stage");
                foreach (var type in target.Types.SelectMany(AllTypes))
                    foreach (var method in type.Methods.Where(m => m.HasBody))
                    { LongBranches(method); method.Body.MaxStackSize = Math.Max(16, method.Body.MaxStackSize); }
                target.Mvid = Guid.NewGuid();
                assembly.Write(Path.Combine(args[3], Path.GetFileName(args[1])));
                Console.WriteLine("Patched input: " + assembly.Name.Name);
            }
        }
        catch (Exception e) { Console.WriteLine(e); Environment.ExitCode = 1; }
    }

    static void PatchGate()
    {
        var gate = T("ReplicaGate");
        var method = M(gate, "FilterInput");
        var contains = method.Body.Instructions.Single(i => i.Operand is MethodReference &&
            ((MethodReference)i.Operand).Name == "Contains" && ((MethodReference)i.Operand).DeclaringType.Name == "HashSet`1");
        // Existing stack is (localCommands, fullName). Retain the exact original list.
        Before(method, contains, Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Call, M(gate, "get_Armed")));
        contains.OpCode = OpCodes.Call;
        contains.Operand = M(types["DnoCoop.GameAdapter.InputSupport"], "AllowNativeCommand");
    }

    static void PatchCopy()
    {
        var preview = T("LocalConstructionPreview");
        var support = types["DnoCoop.GameAdapter.InputSupport"];
        var method = M(preview, "Consume");
        var first = method.Body.Instructions[0];
        Before(method, first,
            Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldfld, F(preview, "manager")),
            Instruction.Create(OpCodes.Ldarg_1),
            Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldfld, F(preview, "notify")),
            Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldfld, F(preview, "audit")),
            Instruction.Create(OpCodes.Call, M(support, "PrepareCopy")), Instruction.Create(OpCodes.Brfalse, first),
            Instruction.Create(OpCodes.Ldarg_2), Instruction.Create(OpCodes.Ldnull), Instruction.Create(OpCodes.Stind_Ref),
            Instruction.Create(OpCodes.Ldc_I4_1), Instruction.Create(OpCodes.Ret));
        var reset = method.Body.Instructions.First(i => i.OpCode == OpCodes.Stfld && i.Operand == F(preview, "previewOrientation"));
        if (reset.Previous.OpCode != OpCodes.Ldc_I4_0) throw new Exception("Preview orientation initializer changed");
        var zero = reset.Previous;
        zero.OpCode = OpCodes.Ldarg_0; zero.Operand = null;
        Before(method, reset, Instruction.Create(OpCodes.Ldfld, F(preview, "manager")), Instruction.Create(OpCodes.Ldarg_1),
            Instruction.Create(OpCodes.Call, M(support, "SelectionOrientation")));
        var request = F(preview, "request");
        var orientation = target.ImportReference(request.FieldType.Resolve().Fields.Single(f => f.Name == "Orientation"));
        Before(method, reset.Next, Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldfld, request),
            Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldfld, F(preview, "previewOrientation")),
            Instruction.Create(OpCodes.Stfld, orientation));
    }
}
