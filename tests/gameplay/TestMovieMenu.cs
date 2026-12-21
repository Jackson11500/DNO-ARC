using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Collections.Generic;
using DnoCoop.Core;
using DnoCoop.GameAdapter;

class TestMovieMenu
{
    static int checks, jit, unity;
    static void Check(bool test, string claim)
    { if (!test) throw new Exception(claim); checks++; }
    static void Reject(Action attempted, string claim)
    {
        try { attempted(); }
        catch (InvalidDataException) { checks++; return; }
        throw new Exception(claim);
    }

    static void Main(string[] args)
    {
        AppDomain.CurrentDomain.AssemblyResolve += delegate(object sender, ResolveEventArgs e) {
            foreach (string dir in args) {
                var path = Path.Combine(dir, new AssemblyName(e.Name).Name + ".dll");
                if (File.Exists(path)) return Assembly.LoadFrom(path);
            }
            return null;
        };
        try { Run(args); }
        catch(Exception e) { Console.WriteLine(e); Environment.ExitCode=1; }
    }
    static IEnumerable<Type> All(Type root)
    { yield return root; foreach (var n in root.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic)) foreach(var t in All(n)) yield return t; }
    const BindingFlags Members = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
    static void Prepare(Type type, params string[] methods)
    {
        foreach (var m in type.GetMethods(Members).Cast<MethodBase>().Concat(type.GetConstructors(Members)))
        {
            if (methods.Length>0 && !methods.Contains(m.Name)) continue;
            try { RuntimeHelpers.PrepareMethod(m.MethodHandle); jit++; }
            catch (System.Security.SecurityException x) { if (!x.Message.Contains("ECall")) throw; unity++; }
        }
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Run(string[] args)
    {
        const string clip = "film-0001";
        var hash = MovieGallery.Identity(-18,0,clip,false,false);
        Check(hash.Length==64,"selection carries a full hash");
        foreach (string other in new[] {
            MovieGallery.Identity(-17,0,clip,false,false), MovieGallery.Identity(-18,1,clip,false,false),
            MovieGallery.Identity(-18,0,clip,true,false), MovieGallery.Identity(-18,0,clip,false,true),
            MovieGallery.Identity(-18,0,"film-0002",false,false)
        }) Check(hash!=other,"film identity includes context, flags and GUID");
        Reject(delegate { MovieGallery.Identity(1,0,"",false,false); }, "empty clip");
        Reject(delegate { MovieGallery.Identity(1,256,clip,false,false); }, "difficulty overflow");
        Check(MovieGallery.BranchName("mission5aChangeMissionBranchData").Contains("5A"),"branch name");
        Check(MovieGallery.BranchName("someOtherField")==null,"unknown branch hidden");

        var ids = new HashSet<int>();
        for (int n=0;n<96;n++)
        {
            string fingerprint = MovieGallery.Identity(-18+n,n%6,clip+n,false,n%2!=0);
            var row = MovieGallery.Row("回放 "+n, fingerprint);
            Check(row.Id == MovieGallery.Row("Alternative language", fingerprint).Id,"locale independent");
            Check(ids.Add(row.Id),"unique fixture ids");
            Check(row.Mode=="CG" && row.Difficulties==1 && row.DefaultOptions.Single().IsEmpty && !row.CampaignCurrent,"read-only movie options");
            var selected=new LobbySelection { Kind=LobbyEntryKind.Cinematic, Difficulty=0, Map=row.Id,
                Revision=(uint)n+1, Epoch=(uint)n+2, MapContentHash=row.MapContentHash };
            var round=LobbyWire.Decode(LobbyWire.Encode(new LobbyPacket { Kind=LobbyMessage.Selection,Selection=selected })).Selection;
            Check(selected.Same(round) && MovieGallery.Matches(round,row),"standard selection round trip");
            round.MapContentHash=new string('0',64);
            Check(!MovieGallery.Matches(round,row),"no fresh unverified entry");
            round.Rejoin=true;
            Check(MovieGallery.Matches(round,row),"standard rejoin identity");
            round.MapContentHash=new string('A',64);
            Check(!MovieGallery.Matches(round,row),"rejoin hash mismatch");
            round=selected.Freeze(); round.Map++;
            Check(!MovieGallery.Matches(round,row),"wrong clip");
            round=selected.Freeze(); round.Difficulty=1;
            Check(!MovieGallery.Matches(round,row),"invalid difficulty");
            round=selected.Freeze(); round.Kind=LobbyEntryKind.Map;
            Check(!MovieGallery.Matches(round,row) && !MovieGallery.Validate(round),"ordinary map delegated");
            round=selected.Freeze(); round.Options.Seed=1;
            Reject(delegate { round.Validate(); },"cinematic may not carry gameplay options");
        }

        var packet=new Packet { Kind=MessageKind.CinematicState };
        Check(MovieGallery.Pack(null).Length==0 && MovieGallery.Pack(packet).Single()==packet,"no empty state flood");
        MovieGallery.CheckMovie(packet);
        foreach (var kind in new[] {MessageKind.CampaignBegin,MessageKind.CampaignPart,MessageKind.CampaignCommit})
        {
            var other=new Packet {Kind=kind};
            Reject(delegate {MovieGallery.CheckMovie(other);},"disallow progress");
        }
        var a=typeof(MovieGallery).Assembly;
        foreach(var t in All(typeof(MovieGallery))) Prepare(t);
        Prepare(a.GetType("DnoCoop.GameAdapter.CooperativeMenu",true),"ValidateSelection");
        Prepare(a.GetType("DnoCoop.GameAdapter.MenuCampaignPresentation",true),".ctor","InitialState","Capture","Apply",
            "get_BaselineApplied","get_CampaignSynchronized","Persist","Audit","TickAuthority");
        Prepare(a.GetType("DnoCoop.GameAdapter.CampaignNodePlayback",true),".ctor");
        var r=Assembly.LoadFrom(Path.Combine(args[0],"DnoCoop.Runtime.dll"));
        Prepare(r.GetType("DnoCoop.Runtime.Plugin",true),"DrawNativeLobby","PrepareInteractiveRole");
        Prepare(r.GetType("DnoCoop.Runtime.LobbyEditingRuntime",true),"DrawGallery","DrawGuest","SummarySource","ChoiceLabel","Movies");
        Console.WriteLine("PASS MovieMenu: "+checks+" checks, 96 lobby roundtrips, "+jit+" JIT, "+unity+" Unity boundaries. No real assets, GUI or network playback.");
    }
}
