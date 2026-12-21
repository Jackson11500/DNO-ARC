using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using Mono.Cecil;
using Def = Metadata112.Definition;

internal static class Audit
{
    static readonly string[] Modules = { "DnoCoop.GameAdapter", "DnoCoop.Runtime", "DnoCoop.Diagnostics" };
    static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);

    static string Hash(byte[] input)
    {
        using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(input)).Replace("-", "");
    }

    static string Row(params string[] fields)
    {
        return String.Join("\t", fields.Select(s=>s.Replace("\r","\\r").Replace("\n","\\n").Replace("\t","\\t")));
    }

    // Include game, engine and third-party gameplay libraries (e.g. Steamworks).
    // Loader packages and framework/own assembly references are out of scope.
    static bool External(string scope)
    {
        return scope!="netstandard" && scope!="mscorlib" && scope!="System" && scope!="BepInEx" &&
               scope!="0Harmony" && !scope.StartsWith("System.",StringComparison.Ordinal) &&
               !scope.StartsWith("DnoCoop.",StringComparison.Ordinal);
    }

    static string Match(string scope, Def[] sameFull, Def[] sameShort, out Def[] candidates)
    {
        candidates = sameFull.Where(t=>t.Assembly==scope).ToArray();
        if (candidates.Length==1) return "SameQualifiedName";
        if (candidates.Length>1) return "Ambiguous";
        candidates = sameFull;
        if (candidates.Length==1) return "AssemblyCandidate";
        if (candidates.Length>1) return "Ambiguous";
        candidates = sameShort;
        if (candidates.Length==0) return "Missing";
        return candidates.Length==1 ? "SimpleNameCandidate" : "Ambiguous";
    }

    static void Run(string[] args)
    {
        if(args.Length<3)throw new ArgumentException("Usage: Audit.exe global-metadata.dat mod-directory report-directory [type ...]");
        var payload = File.ReadAllBytes(args[0]);
        var meta = new Metadata112(payload);
        var definitions = meta.Definitions;
        var full = definitions.ToLookup(t=>t.FullName, StringComparer.Ordinal);
        var leaf = definitions.ToLookup(t=>t.Name, StringComparer.Ordinal);
        var summary = new List<object>();
        var rows = new List<string>{Row("Module","OldAssembly","OldType","NameMatch","MetadataCandidates")};
        foreach(string module in Modules)
        {
            var bytes = File.ReadAllBytes(Path.Combine(args[1],module+".dll"));
            var totals = new SortedDictionary<string,int>(StringComparer.Ordinal);
            using(var stream = new MemoryStream(bytes,false))
            using(var dll = ModuleDefinition.ReadModule(stream))
            {
                if (dll.Assembly.Name.Name != module) throw new InvalidDataException("Unexpected module " + module);
                foreach(var t in dll.GetTypeReferences().Where(t=>External(t.Scope.Name))
                    .OrderBy(t=>t.Scope.Name,StringComparer.Ordinal).ThenBy(t=>t.FullName,StringComparer.Ordinal))
                {
                    Def[] candidates;
                    string status = Match(t.Scope.Name,full[t.FullName].ToArray(),leaf[t.Name].ToArray(),out candidates);
                    int count;
                    totals.TryGetValue(status,out count);
                    totals[status] = count + 1;
                    rows.Add(Row(module,t.Scope.Name,t.FullName,status,String.Join(" | ",candidates.Select(x=>x.Key))));
                }
            }
            summary.Add(new {Module=module, SHA256=Hash(bytes), TypeRefs=totals.Values.Sum(), Matches=totals});
            Console.WriteLine(module+"  "+totals.Values.Sum()+" TypeRefs  "+String.Join("  ",totals.Select(i=>i.Key+"="+i.Value)));
        }

        var members = new List<string>{Row("Assembly","Type","Kind","Name","Arity","FieldOrReturnHint","ParameterHints")};
        var selected = new SortedSet<int>();
        var notFound = new List<string>();
        foreach(string selector in args.Skip(3).Distinct(StringComparer.Ordinal))
        {
            var hits = definitions.Where(t=>selector==t.Key || selector==t.FullName || selector==t.Name).ToList();
            if(hits.Count==0)notFound.Add(selector);
            foreach(var hit in hits)selected.Add(hit.Id);
        }
        foreach(int id in selected) members.AddRange(meta.Members(definitions[id]).Select(row=>Row(row)));
        var result = new {
            Scope="Static type names and selected member hints only. No ABI, loading, hook or gameplay compatibility implied. #N is an unresolved runtime type index.",
            MetadataVersion=112, MetadataSHA256=Hash(payload),
            Images=meta.ImageCount, TypeDefs=definitions.Length, Methods=meta.MethodCount,
            Fields=meta.FieldCount, Signatures=meta.SignatureCount, Modules=summary,
            Inspected=selected.Select(i=>definitions[i].Key).ToArray(), NotFound=notFound, ListedMembers=members.Count-1
        };
        string report=Path.GetFullPath(args[2]);
        Directory.CreateDirectory(report);
        File.WriteAllLines(Path.Combine(report,"dependencies.tsv"),rows,Utf8);
        File.WriteAllLines(Path.Combine(report,"members.tsv"),members,Utf8);
        File.WriteAllText(Path.Combine(report,"summary.json"),new JavaScriptSerializer().Serialize(result)+Environment.NewLine,Utf8);
        Console.WriteLine("Metadata v112  images="+meta.ImageCount+"  types="+definitions.Length+
            "  methods="+meta.MethodCount+"  fields="+meta.FieldCount+"  signatures="+meta.SignatureCount);
        Console.WriteLine("Listed "+(members.Count-1)+" members of "+selected.Count+" selected types");
        if(notFound.Count>0) Console.WriteLine("Unmatched selectors: "+String.Join(", ",notFound));
        Console.WriteLine("Name checks only. Binary compatibility and gameplay remain untested.");
    }

    public static int Main(string[] args)
    {
        try { Run(args); return 0; }
        catch(Exception ex) { Console.Error.WriteLine(ex.Message); return 1; }
    }
}
