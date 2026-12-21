using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DnoCoop.Il2Cpp;
using Kind = DnoCoop.Il2Cpp.WorldContract.Kind;
using Node = DnoCoop.Il2Cpp.WorldContract.Node;

internal static class TestWorldContract
{
    static int checks;
    static readonly List<string> shapes = new List<string>();
    static readonly HashSet<Node> reachable = new HashSet<Node>();
    static readonly string[] formatters = {
        "Door407.DOTS.Core.Runtime.Components.ObjectId",
        "Unity.Mathematics.float2", "Unity.Mathematics.bool4", "Unity.Mathematics.float3",
        "Unity.Mathematics.float4", "Unity.Mathematics.int2", "Unity.Mathematics.int4",
        "Unity.Mathematics.float2x3", "Unity.Collections.FixedString64Bytes",
        "Unity.Mathematics.quaternion", "Unity.Mathematics.int3"
    };

    static void Check(bool ok,string test)
    {
        if (!ok) throw new InvalidDataException(test);
        checks++;
    }

    // Independently fold only the wire shapes. Two records sharing a shape
    // must remain distinct when walking the actual native declaration graph.
    static string Shape(Node n,int depth)
    {
        if (depth > 12) throw new InvalidDataException("Cyclic or unexpectedly deep declaration");
        reachable.Add(n);
        switch (n.Kind)
        {
            case Kind.Array: case Kind.List: return "a" + Shape(n.Element,depth+1);
            case Kind.Nullable: return "?" + Shape(n.Element,depth+1);
            case Kind.Enum: return "e" + Shape(n.Element,depth+1);
            case Kind.String: return "t";
            case Kind.Opaque: return "!" + n.Formatter;
            case Kind.Record:
                var items = new string[n.Count];
                for (int i=0; i<items.Length; ++i) items[i] = Shape(n[i].Type,depth+1);
                string row = String.Join(" ",items);
                if (!shapes.Contains(row)) shapes.Add(row);
                return (n.IsClass && depth > 0 ? "?" : "") + "#" + shapes.IndexOf(row);
            case Kind.Scalar:
                switch (n.Name)
                {
                    case "System.Boolean": return "b";
                    case "System.Byte": return "u";
                    case "System.Int16": return "s";
                    case "System.Int32": return "i";
                    case "System.Single": return "f";
                }
                break;
        }
        throw new InvalidDataException("Unresolved declaration on the wire: " + n.Name);
    }

    static void Validate()
    {
        var root = WorldContract.Root;
        Check(root == WorldContract.Get("Utility.SaveContainer") && root.Count == 83 && root.IsClass,"root");
        Check(WorldContract.Count == 275 && Shape(root,0) == "#106" && shapes.Count == 107 &&
            String.Join(";",shapes) == WorldSchemaCheck.Shapes,"wire shape projection");
        int keys = 0, records = 0, classes = 0, nested = 0, nestedKeys = 0;
        int arrays = 0, lists = 0, nullable = 0, enums = 0, opaque = 0, optional = 0, canBeNull = 0;
        for (int id=0; id<WorldContract.Count; ++id)
        {
            var n = WorldContract.Get(id);
            Check(n.Id == id && n == WorldContract.Get(n.Name) && !String.IsNullOrEmpty(n.Assembly),"lookup " + id);
            Check(reachable.Contains(n) == (n.Kind != Kind.Unresolved && n.Name != "System.UInt16"),"graph " + n.Name);
            Check((n.Kind == Kind.Record) == (n.Count > 0) && (!n.IsClass || n.Kind == Kind.Record),"record " + n.Name);
            Check(n.Formatter == Array.IndexOf(formatters,n.Name) && (n.Formatter >= 0) == (n.Kind == Kind.Opaque),
                "formatter " + n.Name);
            bool wrapped = n.Kind == Kind.Array || n.Kind == Kind.List || n.Kind == Kind.Nullable || n.Kind == Kind.Enum;
            Check(wrapped == (n.Element != null),"element " + n.Name);
            switch (n.Kind)
            {
                case Kind.Record:
                    records++;
                    if (n.IsClass) classes++;
                    if (n.Name.Contains("/")) { nested++; nestedKeys += n.Count; }
                    var members = new HashSet<string>(StringComparer.Ordinal);
                    for (int k=0; k<n.Count; ++k)
                    {
                        var field = n[k];
                        Check(field.Key == k && members.Add(field.Name) && field.Type == WorldContract.Get(field.Type.Name),
                            "invalid key or member " + n.Name + "." + k);
                        keys++;
                        if (field.Attributes.Contains("OptionalField")) optional++;
                        if (field.Attributes.Contains("CanBeNull")) canBeNull++;
                    }
                    break;
                case Kind.Array:
                    arrays++;
                    Check(n.Name == n.Element.Name + "[]" && n.Assembly == n.Element.Assembly,n.Name);
                    break;
                case Kind.List:
                    lists++;
                    Check(n.Name == "System.Collections.Generic.List`1<" + n.Element.Name + ">",n.Name);
                    break;
                case Kind.Nullable:
                    nullable++;
                    Check(n.Name == "System.Nullable`1<" + n.Element.Name + ">" && !n.Element.IsClass,n.Name);
                    break;
                case Kind.Enum:
                    enums++;
                    Check(n.Element.Kind == Kind.Scalar,n.Name);
                    break;
                case Kind.Opaque: opaque++; break;
            }
        }
        Check(keys == 811 && records == 137 && classes == 13 && nested == 8 && nestedKeys == 61,"record counts");
        Check(arrays == 59 && lists == 1 && nullable == 32 && enums == 26 && opaque == 11,"declared types");
        Check(optional == 34 && canBeNull == 18,"field attributes");
        Check(root[22].Type != root[23].Type && root[22].Type.Name == "Components.RawComponents.CurrentFood" &&
            root[23].Type.Name == "Components.RawComponents.CurrentMoney","distinct records with matching shape");
        Check(root[40].Type.Element[1].Type.Element[1].Type.Formatter == 9,"market / flight / rotation");
        Check(root[15].Type.Element[87].Type.Formatter == 8,"unit / Twitch fixed string");
        Check(root[65].Type.IsClass && root[65].Attributes == "OptionalField,CanBeNull","nullable class metadata");
        bool refused = false;
        try { WorldContract.Get("utility.SaveContainer"); }
        catch (KeyNotFoundException) { refused = true; }
        Check(refused,"type names must match case");
        Console.WriteLine("PASS 275 types, 137 records (13 classes), 811 fields, 107 wire shapes, 11 formatter IDs");
        Console.WriteLine("PASS all 8 nested records (61 keys), 59 arrays, 32 nullable wrappers, 1 list, 26 enums");
    }

    // Optional audit compares the compiled declarations to every input row.
    static void Audit(string directory)
    {
        int count = 0, keys = 0;
        foreach (string row in File.ReadLines(Path.Combine(directory,"types.tsv")).Skip(1))
        {
            var c = row.Split('\t');
            var n = WorldContract.Get(c[0]);
            string kind = c[3] == "keyed" ? "record" : c[3];
            Check(n.Id == count++ && (c[1].Length == 0 || n.Assembly == c[1]) && n.IsClass == (c[2] == "class") &&
                n.Kind.ToString().ToLowerInvariant() == kind && n.Count == Int32.Parse(c[4]) &&
                (n.Element == null ? "" : n.Element.Name) == c[6],c[0]);
        }
        foreach (string row in File.ReadLines(Path.Combine(directory,"fields.tsv")).Skip(1))
        {
            var c = row.Split('\t');
            var f = WorldContract.Get(c[0])[Int32.Parse(c[1])];
            Check(f.Name == c[2] && f.Type == WorldContract.Get(c[3]) && f.Attributes == c[5],c[0] + "." + c[2]);
            keys++;
        }
        Check(count == 275 && keys == 811,"incomplete input tables");
        Console.WriteLine("PASS compiled graph matches every audited type, key, field and attribute");
    }

    static int Main(string[] args)
    {
        Console.WriteLine("Runtime " + Environment.Version);
        try
        {
            Validate();
            if (args.Length > 0) Audit(args[0]);
            Console.WriteLine("Checks passed " + checks);
            return 0;
        }
        catch (Exception ex) { Console.WriteLine(ex); return 1; }
    }
}
