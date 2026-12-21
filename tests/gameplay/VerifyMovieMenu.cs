using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using Mono.Cecil;
using Mono.Cecil.Cil;

class VerifyMovieMenu
{
    static int checks, references, compared;
    static void Check(bool ok, string claim) { if (!ok) throw new Exception(claim); checks++; }
    static TypeDefinition T(ModuleDefinition module, string type)
    { return module.Types.Single(t => t.Name == type); }
    static MethodDefinition M(TypeDefinition t, string name) { return t.Methods.Single(m => m.Name == name); }
    static IEnumerable<TypeDefinition> Types(TypeDefinition root)
    { yield return root; foreach (var t in root.NestedTypes) foreach (var c in Types(t)) yield return c; }
    static bool Is(Instruction i,string type,string name)
    { var r=i.Operand as MemberReference; return r!=null && r.Name==name && r.DeclaringType!=null && r.DeclaringType.Name==type; }
    static Instruction Call(MethodDefinition m,string type,string name)
    { return m.Body.Instructions.Single(i=>Is(i,type,name)); }
    static bool Calls(MethodDefinition m,string type,string name)
    { return m.Body.Instructions.Any(i=>Is(i,type,name)); }
    static void Validate(MethodDefinition method)
    {
        foreach (var i in method.Body.Instructions)
        {
            if (i.Operand is Instruction) Check(method.Body.Instructions.Contains((Instruction)i.Operand),"invalid branch");
            var m=i.Operand as MethodReference;
            if(m!=null){Check(m.Resolve()!=null,"missing call "+m); references++;}
            var f=i.Operand as FieldReference;
            if(f!=null){Check(f.Resolve()!=null,"missing field "+f); references++;}
        }
    }
    static void CheckView(ModuleDefinition adapter)
    {
        var t=T(adapter,"MenuCampaignPresentation");
        var ctor=M(t,".ctor");
        var resolve=Call(ctor,"MovieGallery","Resolve");
        var normal=Call(ctor,"CampaignProfileAdapter","PrepareEntry");
        var alias=ctor.Body.Instructions.Single(i=>Is(i,"CampaignNodePlayback",".ctor") && ((MethodReference)i.Operand).Parameters.Count==2);
        var go=ctor.Body.Instructions.First(i=>i.Offset>alias.Offset && i.OpCode==OpCodes.Br);
        Check(resolve.Offset<alias.Offset && alias.Offset<normal.Offset && ((Instruction)go.Operand).Offset>normal.Offset &&
            ((Instruction)go.Operand).Offset<Call(ctor,"CinematicWorld",".ctor").Offset,"replay bypasses route mutation only");
        Check(Calls(ctor,"Entry","Source") && Calls(ctor,"Entry","Difficulty") &&
            Calls(ctor,"CinematicWorld","PrepareCampaignNode"),"use native catalog and expected movie");
        var node=T(adapter,"CampaignNodePlayback");
        var selected=node.Methods.Single(m=>m.IsConstructor && m.Parameters.Count==2);
        Check(Calls(selected,"Entry","Mission") && Calls(selected,"Entry","Data") && Calls(selected,"Entry","Difficulty"),"replay selects actual clip");
        Check(Calls(M(node,"Prepare"),"CinematicContentCatalog","Audit") &&
            Calls(M(node,"Tick"),"CutScene","CreateShowTask"),"native asset audit and presentation retained");
        var tick=M(t,"TickAuthority");
        var stop=Call(tick,"CinematicWorld","Boundary").Next;
        Check(Is(stop.Next,"MenuCampaignPresentation","galleryReplay") && stop.Next.Next.OpCode==OpCodes.Brfalse &&
            stop.Next.Next.Next.OpCode==OpCodes.Ret && Call(tick,"CampaignNodePlayback","CommitProgress").Offset>stop.Offset,
            "replay completes without campaign awards");
        Check(Calls(M(t,"Apply"),"MovieGallery","CheckMovie") && Calls(M(t,"Apply"),"CinematicWorld","Apply"),"reject campaign imports for replay");
        foreach (var name in new[]{"Capture","InitialState","get_BaselineApplied","get_CampaignSynchronized","Audit","Persist"})
        {
            var method=M(t,name);
            var code=method.Body.Instructions;
            Check(Is(code[1],"MenuCampaignPresentation","galleryReplay") && code[2].OpCode==OpCodes.Brfalse,"replay guard "+name);
            var end=(Instruction)code[2].Operand;
            Check(end.Previous.OpCode==OpCodes.Ret && !code.TakeWhile(i=>i!=end).Any(i=>i.Operand is MethodReference &&
                ((MethodReference)i.Operand).DeclaringType.Name=="CampaignWorld"),"no replay profile mutation "+name);
            if(name=="InitialState" || name=="Capture")
                Check(Call(method,"CinematicWorld",name=="InitialState"?"Baseline":"Capture").Offset<end.Offset,"movie-only "+name);
        }
        Check(Calls(M(t,"get_BaselineApplied"),"CinematicWorld","get_HasBaseline"),"guest waits for movie before readiness");
        Check(Call(M(T(adapter,"CooperativeMenu"),"ValidateSelection"),"MovieGallery","Validate").Next.OpCode==OpCodes.Brfalse,
            "non-replay selections use original validation");
        var gallery=T(adapter,"MovieGallery");
        Check(Calls(M(gallery,"Collect"),"CampaignMenuExtension","DlcInstalled") &&
            Calls(M(gallery,"Collect"),"HumanMapCatalog","Enumerate") &&
            Calls(M(gallery,"Validate"),"LobbySelection","Validate") &&
            Calls(M(gallery,"Validate"),"MovieGallery","Matches"),"installed content, selection and identity");
        foreach (var method in Types(gallery).SelectMany(x=>x.Methods).Where(m=>m.HasBody))
        {
            Check(!method.Body.Instructions.Any(i=>i.Operand is MethodReference &&
                new[]{"SaveProfileToJson","PrepareEntry","SetMissionCompleted","CommitProgress","Persist","LoadAssetAsync"}.Contains(((MethodReference)i.Operand).Name)),
                "no loading or progress mutation in gallery");
        }
        Check(!adapter.AssemblyReferences.Any(r=>r.Name=="MovieGalleryHelper") &&
            !adapter.GetTypeReferences().Any(type=>type.Scope.Name=="DnoCoop.GameAdapter" || type.Scope.Name=="MovieGalleryHelper"),
            "no helper or external self types");
    }

    static void CheckRuntime(ModuleDefinition runtime)
    {
        var plugin=T(runtime,"Plugin");
        var host=M(plugin,"DrawNativeLobby");
        var h=T(runtime,"LobbyEditingRuntime");
        var role=M(plugin,"PrepareInteractiveRole");
        var guard=Call(role,"LobbyEditingRuntime","ReplayOnly");
        Check(Calls(M(h,"ReplayOnly"),"MovieGallery","Validate") && Is(guard.Previous,"Plugin","interactiveSelection") &&
            guard.Next.OpCode==OpCodes.Brfalse && guard.Next.Next.OpCode==OpCodes.Ret &&
            guard.Next.Operand==guard.Next.Next.Next, "verify replay before campaign profile restore");
        foreach(var installed in new[] {"CinematicWorld","StoryChoiceWorld","MissionResultWorld"})
            Check(Call(role,installed,"Install").Offset<guard.Offset, "retain original role for "+installed);
        Check(Call(role,"CampaignProfileAdapter","Install").Offset>guard.Offset &&
            Call(role,"CooperativeMenu","EnsureProfile").Offset>guard.Offset,"ordinary campaign role still initialized");
        var guest=M(h,"DrawGuest");
        foreach (var m in new[]{host,guest})
        {
            Check(Calls(m,"LobbyEditingRuntime","DrawGallery") && Calls(m,"LobbyEditingRuntime","SummarySource") &&
                Calls(m,"CooperativeNativePage","ChoiceRow"),"map categories, selection and gallery");
        }
        var gallery=M(h,"DrawGallery");
        Check(Calls(gallery,"MovieGallery","Matches") && Calls(gallery,"CooperativeNativePage","Button"),"gallery buttons");
        var callbacks=Types(h).SelectMany(t=>t.Methods).Where(m=>m.HasBody).ToArray();
        Check(callbacks.Any(m=>Calls(m,"LobbyEditWire","SameBase") && Calls(m,"LobbyEditingRuntime","SelectMapEntry")),
            "stale movie selection must be rejected");
        Check(Calls(M(h,"SelectMap"),"LobbyEditingTransport","RequestMap") && Calls(M(h,"SelectMap"),"CooperativeMenu","ValidateSelection") &&
            Calls(M(plugin,"SelectLobbyMap"),"LobbyConnection","Select"),"shared selection paths");
        Check(!callbacks.Any(m=>Calls(m,"LobbyConnection","Start") || Calls(m,"LobbyConnection","StartAlone")),"no guest launch");
        Check(Calls(M(plugin,"AdoptCinematicLobby"),"CinematicMenuSession",".ctor") &&
            Calls(M(T(runtime,"CinematicMenuSession"),"Poll"),"MenuCampaignPresentation","get_BaselineApplied"),"native shared movie phase");
        Check(Calls(M(T(runtime,"CinematicMenuSession"),"RequestExit"),"MenuCampaignPresentation","Persist") &&
            Calls(M(plugin,"ResetLobby"),"CampaignProfileAdapter","Shutdown"),"exit routes through the guarded persist and common cleanup");
    }
    static void Main(string[] args)
    {
        try { Run(args); } catch(Exception e){Console.WriteLine(e); Environment.ExitCode=1;}
    }
    static void Run(string[] args)
    {
        var resolver=new DefaultAssemblyResolver();
        foreach(var path in args.Skip(3).Concat(args.Take(3).Reverse())) resolver.AddSearchDirectory(path);
        Func<int,string,ModuleDefinition> load=(n,name)=>ModuleDefinition.ReadModule(Path.Combine(args[n],"DnoCoop."+name+".dll"),
            new ReaderParameters{AssemblyResolver=resolver});
        var prior=load(0,"GameAdapter"); var adapter=load(1,"GameAdapter");
        Check(!adapter.AssemblyReferences.Any(r=>r.Name=="DnoCoop.GameAdapter"),"no added self reference in gallery stage");
        var allowed=new HashSet<string>(new[]{"CooperativeMenu.ValidateSelection","MenuCampaignPresentation..ctor",
            "MenuCampaignPresentation.InitialState","MenuCampaignPresentation.Capture","MenuCampaignPresentation.Apply",
            "MenuCampaignPresentation.Audit","MenuCampaignPresentation.Persist","MenuCampaignPresentation.TickAuthority",
            "MenuCampaignPresentation.get_CampaignSynchronized","MenuCampaignPresentation.get_BaselineApplied"});
        var current=adapter.Types.SelectMany(Types).SelectMany(t=>t.Methods).Where(m=>m.HasBody).ToDictionary(m=>m.FullName);
        foreach(var old in prior.Types.SelectMany(Types).SelectMany(t=>t.Methods).Where(m=>m.HasBody))
        {
            var method=current[old.FullName]; compared++;
            if(!old.Body.Instructions.Select(i=>i.ToString()).SequenceEqual(method.Body.Instructions.Select(i=>i.ToString())))
            {
                Check(allowed.Remove(method.DeclaringType.Name+"."+method.Name),"unexpected change "+method.FullName);
                Validate(method);
            }
            current.Remove(old.FullName);
        }
        Check(allowed.Count==0,"missing edits");
        foreach(var method in current.Values)
        {
            Check(method.DeclaringType.FullName.Contains("MovieGallery") ||
                (method.DeclaringType.Name=="CampaignNodePlayback" && method.IsConstructor && method.Parameters.Count==2),"unexpected addition");
            Validate(method);
        }
        CheckView(adapter); CheckView(load(3,"GameAdapter"));
        CheckRuntime(load(2,"Runtime")); CheckRuntime(load(3,"Runtime"));
        Console.WriteLine("PASS movie menu IL. "+checks+" checks, "+references+" references, "+compared+" original bodies compared. No Unity playback.");
    }
}
