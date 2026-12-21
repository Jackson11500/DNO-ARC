using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

// Evidence for v112 only. Walk the checked declaration graph by explicit
// KeyAttribute identity. Never interpret save data or invoke a formatter.
static class WorldAllowlist
{
    const string Root = "Utility.SaveContainer";
    const int MaxTypes = 512, MaxFields = 4096, MaxKeys = 256, MaxDepth = 32, MaxVisits = 65536;
    static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);
    static readonly StringComparer Ord = StringComparer.Ordinal;

    static void Check(bool ok, string detail)
    {
        if (!ok) throw new InvalidDataException(detail);
    }

    static IEnumerable<string[]> Read(string path, int columns, int limit)
    {
        Check(new FileInfo(path).Length <= 4194304, "oversize declaration file");
        int count = 0;
        foreach (string line in File.ReadLines(path, Utf8))
        {
            string[] parts = line.Split('\t');
            Check(++count <= limit && line.Length <= 16384 && parts.Length == columns, "invalid declaration row");
            yield return parts;
        }
    }

    static void Write(string path, string header, IEnumerable<string> values)
    {
        File.WriteAllLines(path, new[] { header.Replace('|', '\t') }.Concat(values), Utf8);
    }

    sealed class Field
    {
        internal int Key;
        internal string Name, Type, Notes;
    }

    sealed class Node
    {
        internal string Name, Shape, Family, Formatter, Assembly, Item, Category, FirstPath;
        internal readonly List<Field> Fields = new List<Field>();
        internal readonly SortedSet<int> Roots = new SortedSet<int>();
    }

    // The observed v112 attribute table uses method tokens, then argument
    // records. Resolve each constructor by exact signature, never a fixed ID.
    sealed class Attributes
    {
        readonly byte[] data;
        readonly int offset;
        readonly Dictionary<int,int> ranges = new Dictionary<int,int>();
        readonly Dictionary<int,string> tags = new Dictionary<int,string>();
        readonly Metadata112 metadata;

        int Number(int p) { return BitConverter.ToInt32(data, p); }

        void Register(string name, string assembly, string type, string signature)
        {
            var t = metadata.Definitions.Single(d => d.Assembly == assembly && d.FullName == type);
            var ms = metadata.Members(t).Skip(t.FieldCount).ToArray();
            int i = Enumerable.Range(0, ms.Length).Single(x => ms[x][2] == "method" &&
                ms[x][3] == ".ctor" && ms[x][5] == "System.Void" && ms[x][6] == signature);
            tags.Add(0x40000001 | ((t.Methods + i) << 1), name);
        }

        internal Attributes(byte[] data, Metadata112 metadata)
        {
            this.data = data;
            this.metadata = metadata;
            int image = Number(8 + 12 * 23), table = Number(8 + 12 * 28), rows = Number(16 + 12 * 28);
            offset = Number(8 + 12 * 27);
            int size = Number(12 + 12 * 27), count = Number(image + 32);
            Check(metadata.Definitions[0].Assembly == "DNO.Main" && Number(image + 28) == 0 &&
                rows * 8L == Number(12 + 12 * 28) && count > 0 && count < rows && count <= 1000000, "attribute image");
            for (int i = 0; i < count; ++i)
            {
                int row = table + i * 8, token = Number(row), start = Number(row + 4), end = Number(row + 12);
                Check(start >= 0 && start <= end && end <= size, "attribute range");
                if ((token >> 24) == 4) ranges.Add(token, row);
            }
            Register("Key", "MessagePack.Annotations", "MessagePack.KeyAttribute", "System.Int32 x");
            Register("OptionalField", "mscorlib", "System.Runtime.Serialization.OptionalFieldAttribute", "");
            Register("CanBeNull", "UnityEngine.CoreModule", "JetBrains.Annotations.CanBeNullAttribute", "");
            Register("EventTriggerObjectTagSet", "DNO.Main", "Attributes.EventTriggerObjectTagSetAttribute", "");
            Register("Range", "UnityEngine.CoreModule", "UnityEngine.RangeAttribute", "System.Single min, System.Single max");
            Register("Tooltip", "UnityEngine.CoreModule", "UnityEngine.TooltipAttribute", "System.String tooltip");
        }

        static void Expect(BinaryReader r, params byte[] bytes)
        {
            foreach (byte b in bytes) Check(r.ReadByte() == b, "attribute signature");
        }

        static int SmallNonnegative(BinaryReader r)
        {
            int value = r.ReadByte();
            if (value >= 128)
            {
                Check(value < 192, "integer width");
                value = ((value & 63) << 8) | r.ReadByte();
                Check(value >= 128, "noncanonical integer");
            }
            Check((value & 1) == 0, "negative attribute value");
            return value >> 1;
        }

        internal static int Parse(byte[] bytes, Dictionary<int,string> tags, out string notes)
        {
            Check(bytes.Length >= 10 && bytes.Length <= 512, "attribute size");
            using (var r = new BinaryReader(new MemoryStream(bytes, false)))
            {
                int count = r.ReadByte();
                Check(count >= 1 && count <= 3, "attribute count");
                var list = new List<string>();
                for (int i = 0; i < count; ++i)
                {
                    string tag;
                    Check(tags.TryGetValue(r.ReadInt32(), out tag) && !list.Contains(tag), "unsupported or duplicate attribute");
                    list.Add(tag);
                }
                Check(list[0] == "Key", "expected integer key");
                Expect(r, 1, 0, 0, 8);
                int key = SmallNonnegative(r);
                Check(key < MaxKeys, "key exceeds audit budget");
                foreach (string tag in list.Skip(1))
                {
                    if (tag == "Range")
                    {
                        Expect(r, 2, 0, 0, 12);
                        float min = r.ReadSingle();
                        Expect(r, 12);
                        float max = r.ReadSingle();
                        Check(min <= max && !float.IsInfinity(min) && !float.IsInfinity(max), "invalid editor range");
                    }
                    else if (tag == "Tooltip")
                    {
                        Expect(r, 1, 0, 0, 14);
                        int length = SmallNonnegative(r);
                        Check(length <= r.BaseStream.Length - r.BaseStream.Position, "tooltip size");
                        Utf8.GetCharCount(r.ReadBytes(length));
                    }
                    else Expect(r, 0, 0, 0);
                }
                Check(r.BaseStream.Position == bytes.Length, "trailing attribute data");
                notes = string.Join(",", list.Skip(1));
                return key;
            }
        }

        internal void Populate(Node node, Dictionary<string,string> declarations)
        {
            var t = metadata.Definitions.Single(d => d.Assembly == "DNO.Main" && d.FullName == node.Name);
            Check(t.FieldCount > 0 && t.FieldCount <= MaxKeys && t.FieldCount == declarations.Count, node.Name + " field count");
            int index = 0;
            foreach (var row in metadata.Members(t).Take(t.FieldCount))
            {
                // The declaration ordinal identifies only the metadata token.
                int token = 0x04000001 + t.Fields + index++;
                int range;
                Check(ranges.TryGetValue(token, out range), node.Name + " missing KeyAttribute record");
                int start = Number(range + 4), length = Number(range + 12) - start;
                Check(length >= 10 && length <= 512, "field attribute record size");
                var record = new byte[length];
                Buffer.BlockCopy(data, offset + start, record, 0, length);
                var field = new Field { Name = row[3], Type = declarations[row[3]] };
                Check(row[5].StartsWith("#", StringComparison.Ordinal) || row[5] == field.Type, "field type mismatch");
                field.Key = Parse(record, tags, out field.Notes);
                node.Fields.Add(field);
            }
            ValidateKeys(node);
        }
    }

    static void ValidateKeys(Node node)
    {
        Check(node.Fields.Select(f => f.Name).Distinct(Ord).Count() == node.Fields.Count, "duplicate member");
        node.Fields.Sort((a,b) => a.Key.CompareTo(b.Key));
        for (int i = 0; i < node.Fields.Count; ++i)
            Check(node.Fields[i].Key == i, "duplicate or missing integer key in " + node.Name);
    }

    static readonly string[] Scalars = { "System.Byte", "System.Boolean", "System.Int16", "System.UInt16",
        "System.Int32", "System.Single", "System.String" };

    static void Classify(Node n)
    {
        if (n.Family == "SaveMessagePackResolver")
        {
            Check(n.Assembly == "DNO.Main" && n.Formatter.StartsWith("Utility.SaveSerialization.SaveMessagePackResolver/", StringComparison.Ordinal) &&
                (n.Shape == "class" || n.Shape == "struct" || n.Shape == "enum"), "unexpected generated type");
            n.Category = n.Shape == "enum" ? "enum" : "keyed";
        }
        else if (n.Family == "custom" && n.Formatter.Length > 0) n.Category = "opaque";
        else if (n.Family == "primitive" && Scalars.Contains(n.Name)) n.Category = n.Name == "System.String" ? "string" : "scalar";
        else if (n.Family == "container")
        {
            n.Category = n.Shape;
            if (n.Shape == "array" && n.Name.EndsWith("[]", StringComparison.Ordinal))
                n.Item = n.Name.Substring(0, n.Name.Length - 2);
            else
            {
                string prefix = n.Shape == "list" ? "System.Collections.Generic.List`1<" : "System.Nullable`1<";
                Check((n.Shape == "list" || n.Shape == "nullable") && n.Name.StartsWith(prefix, StringComparison.Ordinal) &&
                    n.Name.EndsWith(">", StringComparison.Ordinal), "unrecognized wrapper");
                n.Item = n.Name.Substring(prefix.Length, n.Name.Length - prefix.Length - 1);
            }
        }
        else n.Category = "unresolved";
    }

    static readonly Dictionary<string,string> Gaps = new Dictionary<string,string>(Ord) {
        { "opaque", "Custom formatter encoding unknown. Storage members excluded." },
        { "enum", "Numeric domain and formatter encoding unverified." },
        { "array", "Element budget and wire representation unverified." },
        { "list", "Item budget, wire representation and AOT binding unverified." },
        { "nullable", "Null encoding and AOT binding unverified." },
        { "string", "String byte budget and null policy unverified." },
        { "unresolved", "No direct formatter pair. Storage declaration only." }
    };

    static int visits;
    static int Visit(SortedDictionary<string,Node> nodes, string name, int rootKey, int depth, HashSet<string> active)
    {
        Check(++visits <= MaxVisits && depth <= MaxDepth && active.Add(name), "cycle or graph budget");
        Node n = nodes[name];
        Check(n.Category != "unresolved", "unresolved type outside opaque storage");
        n.Roots.Add(rootKey);
        int deepest = depth;
        if (n.Item != null && n.Category != "enum") deepest = Visit(nodes, n.Item, rootKey, depth+1, active);
        foreach (Field field in n.Fields)
            deepest = Math.Max(deepest, Visit(nodes, field.Type, rootKey, depth+1, active));
        active.Remove(name);
        return deepest;
    }

    static void Run(string[] args)
    {
        Check(args.Length == 4 && new FileInfo(args[0]).Length <= 134217728, "metadata budget or arguments");
        var data = File.ReadAllBytes(args[0]);
        var meta = new Metadata112(data);
        var attributes = new Attributes(data, meta);
        var nodes = new SortedDictionary<string,Node>(Ord);
        foreach (var row in Read(Path.Combine(args[1], "types.tsv"), 8, MaxTypes+1).Skip(1))
        {
            var node = new Node { Name = row[0], Assembly = row[1], Shape = row[3], Family = row[4], Formatter = row[5], FirstPath = row[7] };
            Classify(node);
            nodes.Add(node.Name, node);
        }
        var decl = Read(Path.Combine(args[1], "fields.tsv"), 4, MaxFields+1).Skip(1).ToLookup(r => r[0], Ord);
        foreach (var node in nodes.Values)
        {
            if (node.Category == "keyed")
            {
                Check(decl[node.Name].All(r => r[3] == "declaration"), "non-field declaration");
                attributes.Populate(node, decl[node.Name].ToDictionary(r => r[1], r => r[2], Ord));
            }
            else if (node.Category == "enum")
            {
                node.Item = decl[node.Name].Single(r => r[1] == "value__" && r[3] == "declaration")[2];
                Check(new[] { "System.Byte", "System.Int16", "System.Int32" }.Contains(node.Item), "enum storage");
            }
        }
        var root = nodes[Root];
        Check(root.Fields.Count == 83 && root.Fields.Select(f => f.Key + "\t" + f.Name).SequenceEqual(
            Read(args[2], 2, MaxKeys).Select(r => string.Join("\t", r))), "root keys do not match Inspect-WorldKeys");
        int maxDepth = 0, dependent = 0;
        var roots = new List<string>();
        foreach (var f in root.Fields)
        {
            int depth = Visit(nodes, f.Type, f.Key, 1, new HashSet<string>(Ord) { Root });
            maxDepth = Math.Max(depth, maxDepth);
            var children = nodes.Values.Where(n => n.Roots.Contains(f.Key)).ToList();
            string flags = string.Join(",", children.Select(n => n.Category).Where(Gaps.ContainsKey).Distinct().OrderBy(x => x, Ord));
            string opaque = string.Join(",", children.Where(n => n.Category == "opaque").Select(n => n.Name));
            if (opaque.Length != 0) ++dependent;
            roots.Add(string.Join("\t", f.Key, f.Name, f.Type, depth, flags, opaque));
        }

        string dir = args[3];
        var all = nodes.Values.ToList();
        var objects = all.Where(n => n.Category == "keyed").ToList();
        Check(objects.All(n => n == root || n.Roots.Count > 0), "keyed type reachable only under opaque storage");
        Write(Path.Combine(dir, "fields.tsv"), "Owner|Key|Member|DeclaredType|Category|OtherAttributes",
            objects.SelectMany(n => n.Fields.Select(f => string.Join("\t", n.Name, f.Key, f.Name, f.Type, nodes[f.Type].Category, f.Notes))));
        Write(Path.Combine(dir, "types.tsv"), "Type|Assembly|Shape|Category|Keys|MaxKey|ElementOrEnumStorage|Formatter",
            all.Select(n => string.Join("\t", n.Name, n.Assembly, n.Shape, n.Category, n.Fields.Count,
                n.Fields.Count > 0 ? n.Fields.Last().Key.ToString() : "", n.Item, n.Formatter)));
        Write(Path.Combine(dir, "roots.tsv"), "RootKey|Member|DeclaredType|Depth|AdditionalGaps|OpaqueDependencies", roots);
        Write(Path.Combine(dir, "gaps.tsv"), "Category|Type|Formatter|AffectedRootKeys|Gap|DeclarationExample",
            all.Where(n => Gaps.ContainsKey(n.Category)).Select(n => string.Join("\t", n.Category, n.Name, n.Formatter,
                string.Join(",", n.Roots), Gaps[n.Category], n.FirstPath)));
        var counts = new SortedDictionary<string,int>(Ord) {
            {"Keys", objects.Sum(n => n.Fields.Count)}, {"RootKeys", root.Fields.Count},
            {"RootsWithOpaqueDependency", dependent}, {"MaxKeysPerObject", objects.Max(n => n.Fields.Count)},
            {"MaxGraphDepth", maxDepth}, {"GraphVisits", visits}, {"DeclaredTypes", all.Count},
            {"NestedKeys", objects.Where(n => n != root).Sum(n => n.Fields.Count)}
        };
        foreach (var g in all.GroupBy(n => n.Category)) counts.Add("Type." + g.Key, g.Count());
        foreach (var g in objects.SelectMany(n => n.Fields).SelectMany(f => f.Notes.Split(',')).Where(s => s != "").GroupBy(s => s))
            counts.Add("Attribute." + g.Key, g.Count());
        Write(Path.Combine(dir, "counts.tsv"), "Metric|Count", counts.Select(c => c.Key + "\t" + c.Value));
        Console.WriteLine("PASS {0} integer keys across {1} types, {2} root keys cross-checked, {3} roots depend on custom formatters. No payload decoded.",
            counts["Keys"], objects.Count, root.Fields.Count, dependent);
    }

    static void Reject(Action action)
    {
        try { action(); }
        catch (InvalidDataException) { return; }
        catch (EndOfStreamException) { return; }
        throw new Exception("invalid fixture was accepted");
    }

    static void Test()
    {
        var tags = new Dictionary<int,string> { { 1,"Key" }, { 2,"OptionalField" }, { 3,"Tooltip" } };
        string notes;
        var bytes = new byte[] { 2, 1,0,0,0, 2,0,0,0, 1,0,0,8, 128,128, 0,0,0 };
        Check(Attributes.Parse(bytes, tags, out notes) == 64 && notes == "OptionalField", "two-byte key");
        for (int i = 0; i < bytes.Length; ++i)
            Reject(() => Attributes.Parse(bytes.Take(i).ToArray(), tags, out notes));
        Reject(() => Attributes.Parse(bytes.Concat(new byte[] {0}).ToArray(), tags, out notes));
        foreach (int index in new[] {1,5,12,14,17})
        {
            var bad = (byte[])bytes.Clone();
            bad[index] ^= 1;
            Reject(() => Attributes.Parse(bad, tags, out notes));
        }
        bytes[13] = 130;
        Reject(() => Attributes.Parse(bytes, tags, out notes));
        bytes[13] = 128; bytes[14] = 126;
        Reject(() => Attributes.Parse(bytes, tags, out notes));
        Reject(() => Attributes.Parse(new byte[] { 2, 1,0,0,0, 3,0,0,0, 1,0,0,8, 0, 1,0,0,14, 4,65 }, tags, out notes));
        var node = new Node { Name = "A" };
        node.Fields.Add(new Field { Name = "a", Key = 1, Type = "A" });
        node.Fields.Add(new Field { Name = "z", Key = 0, Type = "A" });
        ValidateKeys(node);
        Check(node.Fields[0].Name == "z", "declaration order mistaken for KeyAttribute");
        node.Fields[1].Key = 2;
        Reject(() => ValidateKeys(node));
        node.Fields[1].Key = 0;
        Reject(() => ValidateKeys(node));
        Reject(() => Visit(new SortedDictionary<string,Node>{{ "A", node }}, "A", 0, 1, new HashSet<string>()));
        visits = 0;
        Console.WriteLine("PASS reordered keys, duplicates, holes, cycles, integer limits, malformed and truncated attributes");
    }

    static int Main(string[] args)
    {
        try { Test(); Run(args); return 0; }
        catch (Exception ex) { Console.Error.WriteLine(ex.GetType().Name + " " + ex.Message); return 1; }
    }
}
