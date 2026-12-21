using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

// Declaration inventory only. No game references, method execution, attribute
// keys, field offsets, wire order, inferred array positions or decode policy.
internal sealed class WorldSchema
{
    const string Root = "Utility.SaveContainer";
    const string Namespace = "Utility.SaveSerialization.";
    const string Generated = Namespace + "SaveMessagePackResolver/";
    const string Writer = "MessagePack.MessagePackWriter&";
    const string Reader = "MessagePack.MessagePackReader&";
    const string Options = "MessagePack.MessagePackSerializerOptions";
    static readonly StringComparer Ord = StringComparer.Ordinal;
    static readonly HashSet<string> Integers = new HashSet<string>(new[] {
        "System.Byte", "System.SByte", "System.Int16", "System.UInt16", "System.Int32",
        "System.UInt32", "System.Int64", "System.UInt64"
    }, Ord);

    sealed class Definition
    {
        internal string Assembly, Parent;
        internal readonly List<Edge> Fields = new List<Edge>();
    }

    sealed class Edge
    {
        internal string Field, Target, Role;
    }

    sealed class Formatter
    {
        internal string Name, Family;
        internal readonly List<string> Read = new List<string>(), Write = new List<string>();
        internal bool Paired { get { return Read.Count == 1 && Write.Count == 1 && Read[0] == Write[0]; } }
    }

    sealed class Node
    {
        internal string Name, Assembly = "", Parent = "", Path, Kind, Family = "", Formatters = "", Finding = "";
        internal readonly List<Edge> Edges = new List<Edge>();
    }

    readonly Dictionary<string, Definition> definitions = new Dictionary<string, Definition>(Ord);
    readonly HashSet<string> ambiguous = new HashSet<string>(Ord);
    readonly SortedDictionary<string, Formatter> formatters = new SortedDictionary<string, Formatter>(Ord);
    readonly SortedDictionary<string, Node> nodes = new SortedDictionary<string, Node>(Ord);
    readonly List<string> tree = new List<string>();
    readonly SortedSet<string> cycles = new SortedSet<string>(Ord);
    readonly Dictionary<string, string> stack = new Dictionary<string, string>(Ord);
    int maxDepth;

    static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidDataException(message);
    }

    void Parent(string line)
    {
        string[] parts = line.Split('\t');
        int colon = parts[0].IndexOf(':');
        Require(parts.Length == 2 && colon > 0 && colon < parts[0].Length - 1, "Invalid parent declaration");
        string name = parts[0].Substring(colon + 1);
        if (definitions.ContainsKey(name)) { ambiguous.Add(name); return; }
        definitions.Add(name, new Definition { Assembly = parts[0].Substring(0, colon), Parent = parts[1] });
    }

    // Strip parameter names only. A closed generic may itself contain commas.
    static string[] Parameters(string arguments)
    {
        var parts = new List<string>();
        int begin = 0, depth = 0;
        for (int i = 0; i <= arguments.Length; ++i)
        {
            if (i == arguments.Length || (depth == 0 && arguments[i] == ','))
            {
                string parameter = arguments.Substring(begin, i - begin).Trim();
                int space = parameter.LastIndexOf(' ');
                parts.Add(space < 0 ? parameter : parameter.Substring(0, space));
                begin = i + 1;
            }
            else if (arguments[i] == '<') ++depth;
            else if (arguments[i] == '>') --depth;
            Require(depth >= 0 && depth <= 64, "Malformed formatter signature");
        }
        Require(depth == 0, "Unclosed formatter signature");
        return parts.ToArray();
    }

    void Member(string line)
    {
        if (!line.Contains("\tfield\t") && !line.Contains("\tSerialize\t") && !line.Contains("\tDeserialize\t")) return;
        string[] p = line.Split('\t');
        Require(p.Length == 7, "Malformed member row");
        string name = p[1];
        if (p[2] == "field")
        {
            Definition def;
            Require(definitions.TryGetValue(name, out def) && (def.Assembly == p[0] || ambiguous.Contains(name)),
                "Field has no matching declaring type");
            if (!ambiguous.Contains(name)) def.Fields.Add(new Edge { Field = p[3], Target = p[5], Role = "declaration" });
            return;
        }
        if (p[2] != "method" || !name.EndsWith("Formatter", StringComparison.Ordinal) ||
            p[0] != "DNO.Main" || !name.StartsWith(Namespace, StringComparison.Ordinal)) return;
        Formatter f;
        if (!formatters.TryGetValue(name, out f))
        {
            f = new Formatter { Name = name, Family = name.StartsWith(Generated, StringComparison.Ordinal) ?
                "SaveMessagePackResolver" : "custom" };
            formatters.Add(name, f);
        }
        string[] args = Parameters(p[6]);
        if (p[3] == "Serialize" && p[4] == "3" && p[5] == "System.Void" &&
            args.Length == 3 && args[0] == Writer && args[2] == Options) f.Write.Add(args[1]);
        if (p[3] == "Deserialize" && p[4] == "2" && args.Length == 2 &&
            args[0] == Reader && args[1] == Options) f.Read.Add(p[5]);
    }

    static bool Scalar(string type)
    {
        return Integers.Contains(type) || type == "System.Boolean" || type == "System.String" ||
            type == "System.Single" || type == "System.Double";
    }

    static bool Denied(string name)
    {
        return name == "System.Object" || name == "System.Type" || name == "System.RuntimeType" ||
            name == "System.IntPtr" || name == "System.UIntPtr" || name == "System.Delegate" ||
            name == "System.MulticastDelegate" || name == "UnityEngine.Object" ||
            name.StartsWith("System.Reflection.", StringComparison.Ordinal) ||
            name.IndexOfAny(new[] { '*', '&' }) >= 0;
    }

    bool UnsafeBase(Definition def)
    {
        var visited = new HashSet<string>(Ord);
        while (def.Parent != "" && def.Parent != "System.Object" && def.Parent != "System.ValueType")
        {
            if (Denied(def.Parent) || !visited.Add(def.Parent)) return true;
            if (!definitions.TryGetValue(def.Parent, out def)) break;
        }
        return false;
    }

    static bool Container(Node node, string kind, string item)
    {
        if (item.Length == 0) return false;
        node.Kind = kind;
        node.Family = "container";
        node.Finding = "element declaration only, closed formatter unverified";
        node.Edges.Add(new Edge { Field = "[" + kind + "]", Target = item, Role = "element" });
        return true;
    }

    static bool Generic(Node node, string prefix, string kind)
    {
        string name = node.Name;
        if (!name.StartsWith(prefix, StringComparison.Ordinal) || !name.EndsWith(">", StringComparison.Ordinal)) return false;
        string item = name.Substring(prefix.Length, name.Length - prefix.Length - 1);
        int depth = 0;
        foreach (char c in item)
        {
            if (c == '<') ++depth;
            if (c == '>' && --depth < 0) return false;
            if (c == ',' && depth == 0) return false;
        }
        return depth == 0 && Container(node, kind, item);
    }

    Node Resolve(string name, string path)
    {
        var node = new Node { Name = name, Path = path };
        nodes.Add(name, node);
        if (Scalar(name)) { node.Kind = "scalar"; node.Family = "primitive"; return node; }
        if (name.EndsWith("[]", StringComparison.Ordinal) && Container(node, "array", name.Substring(0, name.Length - 2)))
            return node;
        if (Generic(node, "System.Nullable`1<", "nullable") ||
            Generic(node, "System.Collections.Generic.List`1<", "list")) return node;
        Definition def;
        if (Denied(name)) node.Kind = "forbidden";
        else if (name.Contains("<") || name.Contains("`") || name.Contains("[")) node.Kind = "unsupported-container";
        else if (ambiguous.Contains(name)) node.Kind = "ambiguous";
        else if (name.StartsWith("#", StringComparison.Ordinal) || !definitions.TryGetValue(name, out def))
            node.Kind = "unresolved";
        else
        {
            node.Assembly = def.Assembly;
            node.Parent = def.Parent;
            if (UnsafeBase(def)) { node.Kind = "forbidden-base"; return node; }
            // The v112 table represents an enum by its underlying numeric
            // type in the parent column. Confirm value__ before classifying.
            bool enumeration = def.Fields.Any(e => e.Field == "value__" && Integers.Contains(e.Target) &&
                (def.Parent == e.Target || def.Parent == "System.Enum"));
            node.Kind = enumeration ? "enum" : def.Parent == "System.ValueType" ? "struct" : "class";
            var matches = formatters.Values.Where(f => f.Paired && f.Read[0] == name).ToList();
            node.Formatters = string.Join("|", matches.Select(f => f.Name));
            if (matches.Count == 1) node.Family = matches[0].Family;
            else node.Finding = matches.Count == 0 ? "no direct paired save formatter" : "multiple paired save formatters";
            foreach (var edge in def.Fields.OrderBy(e => e.Field, Ord))
            {
                if (enumeration && edge.Target == name) edge.Role = "enum-symbol";
                // Value types cannot embed themselves inline. Keep names like
                // float3.zero visible without claiming to know static flags.
                if (node.Kind == "struct" && edge.Target == name) edge.Role = "value-self-declaration";
                node.Edges.Add(edge);
            }
        }
        return node;
    }

    void Visit(string name, string path, int depth, string via)
    {
        Require(depth <= 128 && path.Length <= 8192 && tree.Count < 100000 && nodes.Count < 10000,
            "Declaration graph exceeds audit bounds");
        Node node;
        if (!nodes.TryGetValue(name, out node)) node = Resolve(name, path);
        maxDepth = Math.Max(maxDepth, depth);
        string ancestor;
        if (stack.TryGetValue(name, out ancestor))
        {
            cycles.Add(path + "\t" + name + "\t" + ancestor);
            tree.Add(depth + "\t" + path + "\t" + name + "\tcycle\t" + ancestor);
            return;
        }
        tree.Add(depth + "\t" + path + "\t" + name + "\t" + via + "\t" + node.Kind);
        stack.Add(name, path);
        foreach (var e in node.Edges)
        {
            if (e.Role == "enum-symbol" || e.Role == "value-self-declaration") continue;
            Visit(e.Target, path + (e.Role == "element" ? "" : ".") + e.Field, depth + 1, e.Role);
        }
        stack.Remove(name);
    }

    static void Write(string folder, string file, string columns, IEnumerable<string> rows)
    {
        using (var output = new StreamWriter(Path.Combine(folder, file + ".tsv"), false, new UTF8Encoding(false)))
        {
            output.WriteLine(columns.Replace('|', '\t'));
            foreach (string row in rows) output.WriteLine(row);
        }
    }

    void Report(string folder)
    {
        var all = nodes.Values;
        var declarations = all.SelectMany(n => n.Edges.Where(e => e.Role != "element"),
            (n, e) => new { Owner = n.Name, Edge = e }).ToList();
        Write(folder, "types", "Type|Assembly|ParentHint|Shape|FormatterFamily|PairedFormatter|Finding|FirstPath",
            all.Select(n => string.Join("\t", n.Name, n.Assembly, n.Parent, n.Kind, n.Family, n.Formatters, n.Finding, n.Path)));
        Write(folder, "fields", "Owner|Member|DeclaredType|Role",
            declarations.Select(d => string.Join("\t", d.Owner, d.Edge.Field, d.Edge.Target, d.Edge.Role)));
        Write(folder, "tree", "Depth|Path|DeclaredType|Role|ShapeOrCycleTarget", tree);
        Write(folder, "cycles", "Path|RepeatedType|Ancestor", cycles);
        Write(folder, "formatters", "Family|Formatter|WriteTarget|ReadTarget|Paired|ReachableTarget",
            formatters.Values.Select(f => string.Join("\t", f.Family, f.Name, string.Join("|", f.Write),
                string.Join("|", f.Read), f.Paired.ToString(), (f.Paired && nodes.ContainsKey(f.Read[0])).ToString())));
        var counts = new SortedDictionary<string, int>(Ord) {
            { "RootFields", nodes[Root].Edges.Count }, { "ReachableTypes", all.Count },
            { "FieldDeclarations", declarations.Count }, { "TreeRows", tree.Count }, { "MaxDepth", maxDepth },
            { "Cycles", cycles.Count }, { "EnumSymbols", declarations.Count(d => d.Edge.Role == "enum-symbol") },
            { "ValueSelfDeclarations", declarations.Count(d => d.Edge.Role == "value-self-declaration") },
            { "NoDirectPair", all.Count(n => n.Finding == "no direct paired save formatter") },
            { "MultiplePairs", all.Count(n => n.Finding == "multiple paired save formatters") },
            { "UnpairedFormatters", formatters.Values.Count(f => !f.Paired) }
        };
        foreach (var g in all.GroupBy(n => n.Kind)) counts["Shape." + g.Key] = g.Count();
        foreach (var g in formatters.Values.GroupBy(f => f.Family))
        {
            counts["Declared." + g.Key] = g.Count();
            counts["Reachable." + g.Key] = g.Count(f => f.Paired && nodes.ContainsKey(f.Read[0]));
        }
        Write(folder, "counts", "Metric|Count", counts.Select(p => p.Key + "\t" + p.Value));
        foreach (var item in counts) Console.WriteLine(item.Key + "=" + item.Value);
    }

    static void Test()
    {
        var x = new WorldSchema();
        x.Parent("DNO.Main:A\tSystem.Object");
        x.Parent("DNO.Main:B\tSystem.ValueType");
        x.Parent("DNO.Main:C\tSystem.Int32");
        foreach (string field in new[] { "A z A", "A first B[]", "B next System.Nullable`1<A>", "B zero B",
            "A flag C", "C value__ System.Int32", "C Yes C", "A unknown #47", "A blocked System.Type",
            "A unhandled Other`1<B>", "A list System.Collections.Generic.List`1<B[]>" })
        {
            string[] parts = field.Split(' ');
            x.Member("DNO.Main\t" + parts[0] + "\tfield\t" + parts[1] + "\t\t" + parts[2] + "\t");
        }
        foreach (string type in new[] { "A", "B" })
        {
            string head = "DNO.Main\t" + Generated + type + "Formatter\tmethod\t";
            x.Member(head + "Serialize\t3\tSystem.Void\t" + Writer + " writer, " + type + " value, " + Options + " options");
            x.Member(head + "Deserialize\t2\tA\t" + Reader + " reader, " + Options + " options");
        }
        x.Visit("A", "A", 0, "root");
        Require(x.cycles.Count == 3 && x.nodes["A"].Family == "SaveMessagePackResolver" &&
            x.nodes["B"].Family == "" && x.nodes["C"].Kind == "enum" && x.nodes["#47"].Kind == "unresolved" &&
            x.nodes["System.Type"].Kind == "forbidden" && x.nodes["Other`1<B>"].Kind == "unsupported-container" &&
            x.nodes["A"].Edges[0].Field == "blocked", "Graph fixture failed");
        Console.WriteLine("PASS sorted declarations, enum and struct self fields, nested containers, direct and indirect cycles, blocked and unresolved types, mismatched formatter pair");
    }

    public static void Main(string[] args)
    {
        Test();
        Require(args.Length == 3, "Expected members, parents and report directory");
        var audit = new WorldSchema();
        foreach (string row in File.ReadLines(args[1])) audit.Parent(row);
        foreach (string row in File.ReadLines(args[0])) audit.Member(row);
        audit.Visit(Root, Root, 0, "root");
        Require(audit.nodes[Root].Assembly == "DNO.Main" && audit.nodes[Root].Edges.Count > 0 &&
            audit.nodes[Root].Family == "SaveMessagePackResolver", "Save root or its formatter does not match");
        audit.Report(args[2]);
    }
}
