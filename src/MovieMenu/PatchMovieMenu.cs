using System;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

public static partial class PatchAdapter
{
    static TypeDefinition T(string name) { return target.GetType("DnoCoop.GameAdapter." + name); }
    static FieldDefinition F(TypeDefinition t, string name) { return t.Fields.Single(f => f.Name == name); }
    static MethodDefinition M(TypeDefinition t, string name) { return t.Methods.Single(m => m.Name == name); }
    static Instruction Call(TypeDefinition t, string name) { return Instruction.Create(OpCodes.Call, M(t, name)); }
    static Instruction Load(int n)
    { return Instruction.Create(new[] { OpCodes.Ldarg_0, OpCodes.Ldarg_1, OpCodes.Ldarg_2, OpCodes.Ldarg_3 }[n]); }
    static Instruction Field(FieldDefinition field) { return Instruction.Create(OpCodes.Ldfld, field); }
    static Instruction Ret() { return Instruction.Create(OpCodes.Ret); }
    static void Insert(MethodDefinition method, Instruction point, params Instruction[] code)
    {
        foreach (var i in code) method.Body.GetILProcessor().InsertBefore(point, i);
        LongBranches(method);
        method.Body.MaxStackSize = Math.Max(12, method.Body.MaxStackSize);
    }
    static Instruction MethodCall(MethodDefinition method, string type, string name)
    {
        return method.Body.Instructions.Single(i => i.Operand is MethodReference &&
            ((MethodReference)i.Operand).DeclaringType.Name == type && ((MethodReference)i.Operand).Name == name);
    }
    static void Guard(MethodDefinition method, FieldDefinition replay, params Instruction[] code)
    {
        var old = method.Body.Instructions[0];
        Insert(method, old, Load(0), Field(replay), Instruction.Create(OpCodes.Brfalse, old));
        Insert(method, old, code);
    }

    // Only gallery selections construct this overload. The ordinary constructor,
    // entry validation, native Prepare/Tick and in-world campaign all stay intact.
    static MethodDefinition ReplayNode(TypeDefinition node, TypeDefinition entry)
    {
        var original = M(node, ".ctor");
        var ctor = new MethodDefinition(".ctor", MethodAttributes.Assembly | MethodAttributes.SpecialName |
            MethodAttributes.RTSpecialName | MethodAttributes.HideBySig, target.TypeSystem.Void);
        ctor.Parameters.Add(new ParameterDefinition("item", ParameterAttributes.None, entry));
        ctor.Parameters.Add(new ParameterDefinition("log", ParameterAttributes.None, F(node,"log").FieldType));
        node.Methods.Add(ctor);
        var until = MethodCall(original, "Object", ".ctor");
        CopyBody(original, ctor, original.Body.Instructions.TakeWhile(i => i != until.Next));
        var il = ctor.Body.GetILProcessor();
        il.Append(Load(0)); il.Append(Call(T("CampaignProfileAdapter"),"get_Common")); il.Emit(OpCodes.Stfld, F(node,"common"));
        foreach (var pair in new[] { new[] {"Mission","mission"}, new[] {"Difficulty","difficulty"}, new[] {"Data","movie"} })
        {
            il.Append(Load(0)); il.Append(Load(1)); il.Append(Field(F(entry,pair[0]))); il.Emit(OpCodes.Stfld,F(node,pair[1]));
        }
        il.Append(Load(0)); il.Append(Load(2)); il.Emit(OpCodes.Stfld,F(node,"log")); il.Append(Ret());
        return ctor;
    }

    static void PatchView(TypeDefinition helper)
    {
        var entry = helper.NestedTypes.Single(t => t.Name == "Entry");
        var view = T("MenuCampaignPresentation");
        var movie = T("CinematicWorld");
        var node = T("CampaignNodePlayback");
        var ctor = M(view,".ctor");
        var replay = new FieldDefinition("galleryReplay", FieldAttributes.Private | FieldAttributes.InitOnly, entry);
        view.Fields.Add(replay);
        var prepare = MethodCall(ctor, "CampaignProfileAdapter", "PrepareEntry");
        var host = prepare.Previous.Previous.Previous;
        var initMovie = MethodCall(ctor,"CampaignNodePlayback",".ctor").Next.Next;
        if (host.OpCode != OpCodes.Ldarg_1 || host.Next.OpCode != OpCodes.Brfalse || initMovie.OpCode != OpCodes.Ldarg_0)
            throw new Exception("Menu campaign entry shape changed");
        var first = host.Next;
        var normal = Load(1);
        host.OpCode = OpCodes.Ldarg_0;
        // Resolve only the menu id. Use the actual mission / difficulty in the
        // movie catalog so all original clip identity and timeline audits run.
        Insert(ctor, first, Load(2), Load(3), Call(helper,"Resolve"), Instruction.Create(OpCodes.Stfld,replay),
            Load(0), Field(replay), Instruction.Create(OpCodes.Brfalse, normal),
            Load(0), Load(0), Field(replay), Instruction.Create(OpCodes.Ldarg,ctor.Parameters[3]),
            Instruction.Create(OpCodes.Newobj, ReplayNode(node,entry)), Instruction.Create(OpCodes.Stfld,F(view,"node")),
            Load(0), Field(replay), Field(F(entry,"Source")), Instruction.Create(OpCodes.Starg,ctor.Parameters[1]),
            Load(0), Field(replay), Field(F(entry,"Difficulty")), Instruction.Create(OpCodes.Starg,ctor.Parameters[2]),
            Instruction.Create(OpCodes.Br,initMovie), normal);

        // A movie-only session never publishes or applies campaign bytes. It
        // still needs its reliable movie baseline and the original peer Ready.
        var player = F(view,"movie");
        Guard(M(view,"InitialState"), replay, Load(0), Field(player), Load(1), Call(movie,"Baseline"), Call(helper,"Pack"), Ret());
        Guard(M(view,"Capture"), replay, Load(0), Field(player), Load(1), Load(2), Call(movie,"Capture"), Call(helper,"Pack"), Ret());
        Guard(M(view,"get_BaselineApplied"), replay, Load(0), Field(player), Call(movie,"get_HasBaseline"), Ret());
        Guard(M(view,"get_CampaignSynchronized"), replay, Instruction.Create(OpCodes.Ldc_I4_1), Ret());
        Guard(M(view,"Persist"), replay, Ret());
        Guard(M(view,"Audit"), replay, Ret());
        var apply = M(view,"Apply");
        Insert(apply, apply.Body.Instructions[0], Load(0), Field(replay), Instruction.Create(OpCodes.Brfalse,apply.Body.Instructions[0]),
            Load(1), Call(helper,"CheckMovie"));
        var tick = M(view,"TickAuthority");
        var afterBoundary = MethodCall(tick, "CinematicWorld", "Boundary").Next;
        Insert(tick, afterBoundary, Load(0), Field(replay), Instruction.Create(OpCodes.Brfalse,afterBoundary), Ret());
    }

    static void Main(string[] args)
    {
        var resolver = new DefaultAssemblyResolver();
        resolver.AddSearchDirectory(Path.GetDirectoryName(Path.GetFullPath(args[0])));
        foreach (var path in args.Skip(3)) resolver.AddSearchDirectory(path);
        var rp = new ReaderParameters { AssemblyResolver = resolver };
        using(var a = AssemblyDefinition.ReadAssembly(args[0],rp))
        using(var source = AssemblyDefinition.ReadAssembly(args[1],rp))
        {
            target = a.MainModule;
            if (T("MovieGallery") != null) throw new Exception("Movie gallery already applied");
            Merge(source.MainModule.Types.Single(t => t.Name == "MovieGallery"));
            var h = T("MovieGallery");
            var common = M(h,"Common");
            common.Body = new MethodBody(common);
            common.Body.GetILProcessor().Append(Call(T("CampaignProfileAdapter"),"get_Common"));
            common.Body.GetILProcessor().Append(Ret());
            var validate = M(T("CooperativeMenu"),"ValidateSelection");
            Insert(validate, validate.Body.Instructions[0], Load(0), Call(h,"Validate"),
                Instruction.Create(OpCodes.Brfalse,validate.Body.Instructions[0]), Ret());
            PatchView(h);
            foreach (var r in target.AssemblyReferences.Where(r => r.Name == a.Name.Name || r.Name == source.Name.Name).ToArray())
                target.AssemblyReferences.Remove(r);
            Directory.CreateDirectory(Path.GetDirectoryName(args[2]));
            target.Mvid = Guid.NewGuid();
            a.Write(args[2]);
            Console.WriteLine("Merged official CG gallery and movie-only session path.");
        }
    }
}
