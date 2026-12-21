using System;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

public static partial class PatchAdapter
{
    static TypeDefinition T(ModuleDefinition module, string name) { return module.Types.Single(t => t.Name == name); }
    static MethodDefinition M(TypeDefinition type, string name) { return type.Methods.Single(m => m.Name == name); }
    static FieldDefinition F(TypeDefinition type, string name) { return type.Fields.Single(f => f.Name == name); }
    static void Before(MethodDefinition method, params Instruction[] code)
    { var first = method.Body.Instructions[0]; foreach (var item in code) method.Body.GetILProcessor().InsertBefore(first, item); }
    public static void Main(string[] args) { try { Run(args); } catch (Exception e) { Console.WriteLine(e); Environment.ExitCode = 1; } }
    static void Run(string[] args)
    {
        if (args.Length < 4 || args[0] != "runtime") throw new ArgumentException("runtime inputRuntime helper outputRuntime resolverDirs...");
        var resolver = new DefaultAssemblyResolver(); resolver.AddSearchDirectory(Path.GetDirectoryName(Path.GetFullPath(args[1])));
        foreach (string dir in args.Skip(4)) resolver.AddSearchDirectory(dir);
        var rp = new ReaderParameters { AssemblyResolver = resolver };
        using (var assembly = AssemblyDefinition.ReadAssembly(args[1], rp)) using (var helper = AssemblyDefinition.ReadAssembly(args[2], rp))
        {
            target = assembly.MainModule;
            Merge(T(helper.MainModule, "PresenceWire")); Merge(T(helper.MainModule, "PresencePresentation")); Merge(T(helper.MainModule, "PresenceSession"));
            // Rebind all merged operands and signatures after every type has been registered.
            foreach (var type in types.Values)
            {
                foreach (var field in type.Fields) field.FieldType = TypeRef(field.FieldType);
                foreach (var method in type.Methods)
                {
                    method.ReturnType = TypeRef(method.ReturnType); foreach (var p in method.Parameters) p.ParameterType = TypeRef(p.ParameterType);
                    if (!method.HasBody) continue;
                    foreach (var v in method.Body.Variables) v.VariableType = TypeRef(v.VariableType);
                    foreach (var i in method.Body.Instructions)
                    {
                        if (i.Operand is MethodReference) i.Operand = MethodRef((MethodReference)i.Operand);
                        else if (i.Operand is FieldReference) i.Operand = FieldRef((FieldReference)i.Operand);
                        else if (i.Operand is TypeReference) i.Operand = TypeRef((TypeReference)i.Operand);
                    }
                }
            }
            var h = T(target, "PresenceSession"); var session = T(target, "NetworkSession"); var plugin = T(target, "Plugin");
            Before(M(session, "Boundary"), Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldarg_1), Instruction.Create(OpCodes.Call, M(h, "Boundary")));
            Before(M(session, "Dispose"), Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Call, M(h, "Release")));
            Before(M(session, "PartyMemberLeft"), Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldarg_1), Instruction.Create(OpCodes.Call, M(h, "Leave")));
            var update = M(plugin, "Update"); var updateStart = update.Body.Instructions[0];
            Before(update, Instruction.Create(OpCodes.Ldsfld, F(plugin, "Instance")), Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Bne_Un, updateStart), Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Call, M(h, "Tick")));
            var gui = M(plugin, "OnGUI"); var guiStart = gui.Body.Instructions[0];
            Before(gui, Instruction.Create(OpCodes.Ldsfld, F(plugin, "Instance")), Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Bne_Un, guiStart), Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Call, M(h, "Overlay")));
            var card = M(plugin, "DrawSessionCard");
            var label = card.Body.Instructions.Single(i => i.OpCode == OpCodes.Ldstr && (string)i.Operand == "F8 显示 / 隐藏合作面板");
            var endLabel = label;
            while (!(endLabel.Operand is MethodReference && ((MethodReference)endLabel.Operand).DeclaringType.Name == "GUILayout" && ((MethodReference)endLabel.Operand).Name == "Label")) endLabel = endLabel.Next;
            var il = card.Body.GetILProcessor();
            foreach (var i in new[] { Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldfld, F(plugin, "networkSession")), Instruction.Create(OpCodes.Call, M(h, "Rows")) }) { il.InsertAfter(endLabel, i); endLabel = i; }
            var rect = M(plugin, "SessionCardRect");
            foreach (var ret in rect.Body.Instructions.Where(i => i.OpCode == OpCodes.Ret).ToArray())
            { var rectIl = rect.Body.GetILProcessor(); rectIl.InsertBefore(ret, Instruction.Create(OpCodes.Ldarg_0)); rectIl.InsertBefore(ret, Instruction.Create(OpCodes.Ldfld, F(plugin, "networkSession"))); rectIl.InsertBefore(ret, Instruction.Create(OpCodes.Call, M(h, "CardRect"))); }
            var receive = AllTypes(session).SelectMany(t => t.Methods).Single(m => m.HasBody && m.Parameters.Count == 2 && m.Parameters[1].ParameterType.FullName == "System.Byte[]" && m.Body.Instructions.Any(i => i.Operand is MethodReference && ((MethodReference)i.Operand).DeclaringType.Name == "Protocol" && ((MethodReference)i.Operand).Name == "Decode"));
            var owner = receive.DeclaringType.Fields.Single(f => f.FieldType.FullName == session.FullName); var first = receive.Body.Instructions[0];
            Before(receive, Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldfld, owner), Instruction.Create(OpCodes.Ldarg_1), Instruction.Create(OpCodes.Ldarg_2), Instruction.Create(OpCodes.Call, M(h, "Receive")), Instruction.Create(OpCodes.Brfalse, first), Instruction.Create(OpCodes.Ret));
            foreach (var type in target.Types.SelectMany(AllTypes)) foreach (var method in type.Methods) if (method.HasBody) { LongBranches(method); method.Body.MaxStackSize = Math.Max(20, method.Body.MaxStackSize); }
            foreach (var reference in target.AssemblyReferences.Where(r => r.Name == helper.Name.Name).ToArray()) target.AssemblyReferences.Remove(reference);
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(args[3]))); target.Mvid = Guid.NewGuid(); assembly.Write(args[3]);
            Console.WriteLine("Presence merged into Runtime: original controls retained; authenticated presentation/roster and application RTT only.");
        }
    }
}
