using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Mono.Cecil;
using Mono.Cecil.Cil;

public static partial class PatchAdapter
{
    static MethodDefinition H(string name) { return types["DnoCoop.GameAdapter.CampaignMenuExtension"].Methods.Single(m => m.Name == name); }
    static TypeDefinition T(string name) { return target.Types.Single(t => t.Name == name); }
    static MethodDefinition M(string type, string name) { return T(type).Methods.Single(m => m.Name == name); }
    static void Replace(MethodDefinition method, params Instruction[] code)
    {
        method.Body = new MethodBody(method) { MaxStackSize = 8 };
        foreach (var i in code) method.Body.Instructions.Add(i);
    }
    static Instruction Call(MethodReference method) { return Instruction.Create(OpCodes.Call, method); }
    static Instruction Arg(int n) { return Instruction.Create(n == 0 ? OpCodes.Ldarg_0 : n == 1 ? OpCodes.Ldarg_1 : n == 2 ? OpCodes.Ldarg_2 : OpCodes.Ldarg_3); }
    static void Tail(MethodDefinition method, Func<Instruction[]> code)
    {
        var il = method.Body.GetILProcessor();
        foreach (var ret in method.Body.Instructions.Where(i => i.OpCode == OpCodes.Ret).ToArray())
        {
            var extra = code(); ret.OpCode = extra[0].OpCode; ret.Operand = extra[0].Operand;
            var previous = ret;
            foreach (var i in extra.Skip(1).Concat(new[] { Instruction.Create(OpCodes.Ret) })) { il.InsertAfter(previous, i); previous = i; }
        }
    }
    public static void Main(string[] args)
    {
        try { RunCampaign(args); }
        catch (Exception ex) { Console.WriteLine(ex); Environment.ExitCode = 1; }
    }
    static void RunCampaign(string[] args)
    {
        string actual; using (var sha = SHA256.Create()) actual = BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(args[0]))).Replace("-", "");
        // Input is the preceding stage of the unified build; upstream hashes are locked centrally.
        var resolver = new DefaultAssemblyResolver(); resolver.AddSearchDirectory(args[3]); resolver.AddSearchDirectory(args[4]); resolver.AddSearchDirectory(Path.GetDirectoryName(args[0]));
        var asm = AssemblyDefinition.ReadAssembly(args[0], new ReaderParameters { AssemblyResolver = resolver }); target = asm.MainModule;
        var helper = AssemblyDefinition.ReadAssembly(args[1]); Merge(helper.MainModule.Types.Single(t => t.Name == "CampaignMenuExtension"));
        var common = M("CampaignProfileAdapter", "get_Common");
        var ret = OpCodes.Ret;

        Replace(M("CampaignProfileAdapter", "EntryRoutes"), Call(common), Call(H("EntryRoutes")), Instruction.Create(ret));
        Replace(M("CampaignProfileAdapter", "PrepareEntry"), Call(common), Arg(0), Call(H("PrepareEntry")), Instruction.Create(ret));
        Tail(M("HumanMapCatalog", "EnumerateOfficial"), () => new[] { Arg(0), Arg(1), Call(H("AppendDlc")) });
        // Avoid the original empty-menu return: it must not require a loaded profile.
        var maps = M("CooperativeMenu", "Maps");
        var mapsRet = maps.Body.Instructions.Last(i => i.OpCode == ret);
        mapsRet.OpCode = OpCodes.Call; mapsRet.Operand = common;
        var mapsIl = maps.Body.GetILProcessor();
        var decorate = Call(H("DecorateMaps")); mapsIl.InsertAfter(mapsRet, decorate); mapsIl.InsertAfter(decorate, Instruction.Create(ret));
        Replace(M("CampaignCatalogMigration", "RebindKnownLocal"), Arg(0), Arg(1), Call(H("Migrate")), Instruction.Create(ret));
        Tail(M("CampaignProfileAdapter", "ProjectProfile"), () => new[] { Arg(0), Call(common), Call(H("ProjectDlc")) });

        Replace(T("CampaignNodePlayback").Methods.Single(m => m.Name == "Resolve" && m.Parameters.Count == 3), Arg(0), Arg(1), Arg(2), Call(H("ResolveCinematic")), Instruction.Create(ret));
        var commit = M("CampaignNodePlayback", "CommitProgress");
        var segment = commit.Body.Instructions.Where(i => i.Offset >= 0x23 && i.Offset < 0x67).ToArray();
        if (segment.First().OpCode != OpCodes.Ldarg_0 || !segment.Any(i => i.Operand is MethodReference && ((MethodReference)i.Operand).Name == "GetNodeByMissionId")) throw new Exception("Cinematic IL shape changed");
        var replacement = new[] { Arg(0), Instruction.Create(OpCodes.Ldfld, T("CampaignNodePlayback").Fields.Single(f => f.Name == "common")), Arg(0), Instruction.Create(OpCodes.Ldfld, T("CampaignNodePlayback").Fields.Single(f => f.Name == "mission")), Instruction.Create(OpCodes.Ldfld, (FieldReference)segment.Single(i => i.Operand is FieldReference && ((FieldReference)i.Operand).Name == "missionId").Operand), Call(H("AlreadyCompleted")) };
        for (int i = 0; i < segment.Length; i++) { segment[i].OpCode = i < replacement.Length ? replacement[i].OpCode : OpCodes.Nop; segment[i].Operand = i < replacement.Length ? replacement[i].Operand : null; }
        Tail(M("CinematicContentCatalog", "AddInner"), () => new[] { Arg(0), Arg(1), Arg(2), Arg(3), Call(H("AppendDlcCinematics")) });
        Tail(M("DialogueContentCatalog", "AddFields"), () => new[] { Arg(0), Arg(1), Arg(2), Arg(3), Call(H("AppendDlcDialogue")) });
        var cinematicCtor = M("CinematicContentCatalog", ".ctor");
        var enumerateCall = cinematicCtor.Body.Instructions.Single(i => i.Operand is MethodReference && ((MethodReference)i.Operand).DeclaringType.Name == "HumanMapCatalog" && ((MethodReference)i.Operand).Name == "Enumerate");
        enumerateCall.Operand = H("CinematicMaps");

        // Expand branches only in modified or injected methods to keep comparison precise.
        string[] changed = { "CampaignProfileAdapter", "HumanMapCatalog", "CooperativeMenu", "CampaignCatalogMigration", "CampaignNodePlayback", "CinematicContentCatalog", "DialogueContentCatalog" };
        foreach (var t in target.Types.SelectMany(AllTypes)) foreach (var m in t.Methods)
            if (m.HasBody && (types.ContainsKey(t.FullName) || (changed.Contains(t.Name) && m.Body.Instructions.Any(i => i.Operand is MethodReference && ((MethodReference)i.Operand).DeclaringType.FullName == H("Migrate").DeclaringType.FullName)))) LongBranches(m);
        foreach (var r in target.AssemblyReferences.Where(r => r.Name == helper.Name.Name || r.Name == target.Assembly.Name.Name).ToArray()) target.AssemblyReferences.Remove(r);
        target.Mvid = Guid.NewGuid(); asm.Write(args[2]);
        Console.WriteLine("Campaign extension written: " + args[2]);
    }
}
