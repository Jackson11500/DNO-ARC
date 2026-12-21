using System;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

public static partial class PatchAdapter
{
    static void AttachInput(TypeDefinition rotation)
    {
        var awake = target.Types.Single(t => t.Name == "Plugin").Methods.Single(m => m.Name == "Awake");
        var code = awake.Body.Instructions;
        var name = code.Single(i => (i.Operand as string) == "ReplicaInputPostfix");
        var getType = name.Previous;
        var prefix = getType.Previous.Previous;
        var ctor = name.Next.Next;
        if (prefix.OpCode != OpCodes.Ldnull || getType.OpCode != OpCodes.Call ||
            ((MethodReference)getType.Operand).Name != "GetTypeFromHandle" ||
            !code.Take(code.IndexOf(prefix)).Reverse().Take(7).Any(i => (i.Operand as string) == "Systems.GameStateSystems.UIInputHandler") ||
            ctor.OpCode != OpCodes.Newobj || ((MethodReference)ctor.Operand).DeclaringType.FullName != "HarmonyLib.HarmonyMethod")
            throw new InvalidOperationException("Unexpected UIInputHandler hook");
        var before = rotation.Methods.Single(m => m.Name == "BeforeInput" && m.IsPublic && m.IsStatic && !m.HasParameters);
        var il = awake.Body.GetILProcessor();
        il.InsertBefore(prefix, Instruction.Create(OpCodes.Ldtoken, target.ImportReference(rotation)));
        il.InsertBefore(prefix, Instruction.Create(OpCodes.Call, (MethodReference)getType.Operand));
        il.InsertBefore(prefix, Instruction.Create(OpCodes.Ldstr, before.Name));
        il.InsertBefore(prefix, Instruction.Create(OpCodes.Ldnull));
        prefix.OpCode = OpCodes.Newobj;
        prefix.Operand = ctor.Operand;
        LongBranches(awake);
    }

    public static int Main(string[] args)
    {
        try
        {
            using (var resolver = new DefaultAssemblyResolver())
            {
                foreach (string path in args.Take(2)) resolver.AddSearchDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
                foreach (string dir in args.Skip(4)) resolver.AddSearchDirectory(dir);
                var rp = new ReaderParameters { AssemblyResolver = resolver };
                using (var adapter = AssemblyDefinition.ReadAssembly(args[0], rp))
                using (var runtime = AssemblyDefinition.ReadAssembly(args[1], rp))
                using (var helper = AssemblyDefinition.ReadAssembly(args[2], rp))
                {
                    target = adapter.MainModule;
                    Merge(helper.MainModule.Types.Single(t => t.Name == "ConstructionRotation"));
                    var rotation = types["DnoCoop.GameAdapter.ConstructionRotation"];
                    var preview = target.Types.Single(t => t.Name == "LocalConstructionPreview");
                    var begin = preview.Methods.Single(m => m.Name == "BeginInputFrame");
                    var il = begin.Body.GetILProcessor();
                    var start = begin.Body.Instructions[0];
                    il.InsertBefore(start, Instruction.Create(OpCodes.Ldarg_0));
                    il.InsertBefore(start, Instruction.Create(OpCodes.Ldfld, preview.Fields.Single(f => f.Name == "manager")));
                    il.InsertBefore(start, Instruction.Create(OpCodes.Ldarg_1));
                    il.InsertBefore(start, Instruction.Create(OpCodes.Call, rotation.Methods.Single(m => m.Name == "OrderPreview")));
                    if (target.AssemblyReferences.Any(r => r.Name == helper.Name.Name))
                        throw new InvalidOperationException("Rotation helper reference escaped merge");
                    target = runtime.MainModule;
                    AttachInput(rotation);
                    Directory.CreateDirectory(args[3]);
                    adapter.MainModule.Mvid = Guid.NewGuid();
                    runtime.MainModule.Mvid = Guid.NewGuid();
                    adapter.Write(Path.Combine(args[3], Path.GetFileName(args[0])));
                    runtime.Write(Path.Combine(args[3], Path.GetFileName(args[1])));
                }
            }
            Console.WriteLine("Construction rotation: native grid tap routed before UI filtering and placement.");
            return 0;
        }
        catch (Exception error) { Console.WriteLine(error); return 1; }
    }
}
