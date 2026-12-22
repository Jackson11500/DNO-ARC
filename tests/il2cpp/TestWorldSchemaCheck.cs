using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using DnoCoop.Il2Cpp;

static class TestWorldSchemaCheck
{
    static int checks;
    static readonly string[][] Rows = WorldSchemaCheck.Shapes.Split(';').Select(r => r.Split(' ')).ToArray();
    static readonly string[] Root = Rows.Last();

    static void Assert(bool ok, string label)
    {
        if (!ok) throw new Exception(label);
        ++checks;
    }

    // Independently regenerate the anonymous rows from the pinned audit if
    // supplied. Audited fields are already sorted by integer key. IDs are
    // assigned on first encounter of a complete shape in key traversal order.
    sealed class Generator
    {
        readonly Dictionary<string,string[]> types = new Dictionary<string,string[]>();
        readonly Dictionary<string,List<string>> fields = new Dictionary<string,List<string>>();
        readonly Dictionary<string,string> visited = new Dictionary<string,string>();
        readonly List<string> rows = new List<string>(), opaque = new List<string>();
        const string Start = "Utility.SaveContainer";

        string Token(string name)
        {
            string[] t = types[name];
            switch (name)
            {
                case "System.Boolean": return "b";
                case "System.Byte": return "u";
                case "System.Int16": return "s";
                case "System.Int32": return "i";
                case "System.Single": return "f";
                case "System.String": return "t";
            }
            switch (t[3])
            {
                case "array": case "list": return "a" + Token(t[6]);
                case "nullable": return "?" + Token(t[6]);
                case "enum": return "e" + Token(t[6]);
                case "opaque":
                    if (!opaque.Contains(name)) opaque.Add(name);
                    return "!" + opaque.IndexOf(name);
                case "keyed":
                    string result;
                    if (visited.TryGetValue(name,out result)) return result;
                    if (t[2] != "struct" && t[2] != "class") throw new Exception("Unknown record layout");
                    if (fields[name].Count.ToString(CultureInfo.InvariantCulture) != t[4])
                        throw new Exception("Audit width mismatch");
                    string row = string.Join(" ",fields[name].Select(Token));
                    if (!rows.Contains(row)) rows.Add(row);
                    result = (t[2] == "class" && name != Start ? "?" : "") + "#" + rows.IndexOf(row);
                    visited.Add(name,result);
                    return result;
                default: throw new Exception("Unaccounted audit type");
            }
        }

        internal void Verify(string directory)
        {
            foreach (string line in File.ReadLines(Path.Combine(directory,"types.tsv")).Skip(1))
            {
                string[] t = line.Split('\t');
                types.Add(t[0],t);
            }
            int keys = 0;
            foreach (string line in File.ReadLines(Path.Combine(directory,"fields.tsv")).Skip(1))
            {
                string[] f = line.Split('\t');
                if (!fields.ContainsKey(f[0])) fields.Add(f[0],new List<string>());
                var list = fields[f[0]];
                if (f[1] != list.Count.ToString(CultureInfo.InvariantCulture)) throw new Exception("Audit key gap");
                list.Add(f[3]);
                ++keys;
            }
            Assert(Token(Start) == "#106","root index");
            Assert(keys == 811 && fields.Count == 137 && visited.Count == fields.Count,"audited fields and records");
            Assert(opaque.Count == 11 && rows.Count == 107,"audited opaque and distinct shapes");
            Assert(opaque.SequenceEqual(new[] {
                "Door407.DOTS.Core.Runtime.Components.ObjectId",
                "Unity.Mathematics.float2","Unity.Mathematics.bool4","Unity.Mathematics.float3",
                "Unity.Mathematics.float4","Unity.Mathematics.int2","Unity.Mathematics.int4",
                "Unity.Mathematics.float2x3","Unity.Collections.FixedString64Bytes",
                "Unity.Mathematics.quaternion","Unity.Mathematics.int3"
            }),"formatter IDs changed");
            Assert(WorldSchemaCheck.Shapes == string.Join(";",rows),"compiled schema differs from audit");
            Console.WriteLine("Audit matches 811 keys, 137 records, 107 shapes, 11 opaque types");
        }
    }

    static byte[] ArrayOf(params byte[][] values)
    {
        var data = new List<byte>();
        if (values.Length < 16) data.Add((byte)(0x90 + values.Length));
        else data.AddRange(new byte[] {0xdc,0,(byte)values.Length});
        foreach (byte[] value in values) data.AddRange(value);
        return data.ToArray();
    }

    static byte[] Nil = {0xc0}, Zero = {0}, Single = {0xca,0,0,0,0};

    // Diagnostic fixtures use an arbitrary placeholder. Strict fixtures below
    // supply the eleven layouts observed with the v112 writer.
    sealed class Fixture
    {
        readonly bool full;
        readonly int replace;
        readonly byte[] opaque;
        readonly Func<int,int,byte[]> custom;
        internal int Known, Custom;

        internal Fixture(bool full, int replace = -1, byte[] opaque = null, Func<int,int,byte[]> custom = null)
        {
            this.full = full;
            this.replace = replace;
            this.opaque = opaque ?? ArrayOf(Zero,Zero);
            this.custom = custom;
        }

        byte[] Sample(string token)
        {
            char code = token[0];
            if (code == '!') return custom == null ? opaque : custom(int.Parse(token.Substring(1)),Custom++);
            if (code == '?') return full ? Sample(token.Substring(1)) : Nil;
            if (code == 'e') return Sample(token.Substring(1));
            if (Known++ == replace) return new byte[]{0x80};
            switch (code)
            {
                case '#': return ArrayOf(Fields(Rows[int.Parse(token.Substring(1))]));
                case 'a': return full ? ArrayOf(Sample(token.Substring(1))) : Nil;
                case 'b': return new byte[] {0xc2};
                case 'f': return Single;
                case 't': return full ? new byte[] {0xa0} : Nil;
                case 'i': case 's': case 'u': return Zero;
                default: throw new Exception("Unknown sample token");
            }
        }

        internal byte[][] Fields(string[] row) { return row.Select(Sample).ToArray(); }
    }

    static byte[][] Fields(string[] row, bool full) { return new Fixture(full).Fields(row); }

    static readonly byte[] False = {0xc2}, True = {0xc3}, EmptyBin = {0xc4,0};
    static readonly byte[] Pair = ArrayOf(Single,Single), Four = ArrayOf(Single,Single,Single,Single);
    static readonly byte[][] NativeShapes = {
        Zero, Pair, ArrayOf(False,True,False,True), ArrayOf(Single,Single,Single), Four,
        ArrayOf(Zero,Zero), ArrayOf(Zero,Zero,Zero,Zero), ArrayOf(Pair,Pair,Pair), EmptyBin,
        ArrayOf(Four), ArrayOf(Zero,Zero,Zero)
    };

    static byte[] Native(int id, int index) { return NativeShapes[id]; }
    static byte[] WithFormatter(int id, byte[] replacement)
    {
        return ArrayOf(new Fixture(true,custom:(type,index) => type == id ? replacement : NativeShapes[type]).Fields(Root));
    }

    // An empty map is valid generic MessagePack, but is never a known v112
    // field. Verify rejection at every reachable node outside opaque values.
    static void ReplaceKnownNodes()
    {
        var all = new Fixture(true);
        all.Fields(Root);
        for (int i = 0; i < all.Known; ++i)
        {
            byte[] bytes = ArrayOf(new Fixture(true,i).Fields(Root));
            WorldPackLimits.Inspect(bytes);
            Bad("empty map at known node " + i,bytes);
        }
        Console.WriteLine("Known node replacements rejected " + all.Known);
    }

    static byte[] At(int key, params byte[] bytes)
    {
        var values = Fields(Root,false);
        values[key] = bytes;
        return ArrayOf(values);
    }

    static WorldSchemaCheck.Report Inspect(byte[] sample)
    {
        var r = WorldSchemaCheck.Inspect(sample);
        Assert(!r.DecodeAuthorized,"diagnostic must never authorize native decoding");
        return r;
    }

    static void Bad(string label, byte[] bytes)
    {
        try { WorldSchemaCheck.Inspect(bytes); }
        catch (InvalidDataException) { ++checks; return; }
        throw new Exception("Accepted invalid " + label);
    }

    // Root 70 is an array of type 3. The minimum root also contains type 5.
    static string Signatures(params byte[][] items)
    {
        return Inspect(At(70,ArrayOf(items))).Formatters;
    }

    static void FormatterChecks()
    {
        Assert(Signatures() == "5=a2[i,i]","absent types not logged");
        Assert(Signatures(Nil,Zero,Single) == "3=n|5=a2[i,i]","first shape only, sorted by ID");
        Assert(Signatures(Single,Nil) == "3=f|5=a2[i,i]","no cached shape across checks");
        Assert(Signatures(ArrayOf()) == "3=a0[]|5=a2[i,i]","empty opaque array");
        Assert(Signatures(ArrayOf(Single,Single,Single)) == "3=a3[f,f,f]|5=a2[i,i]","Single vector");

        // Path, bytes, key, Boolean and numeric values differ. Fixint and
        // fixstr tags contain data and cannot be copied into diagnostics.
        byte[] path = {0xa7,67,58,47,116,101,115,116};
        byte[] first = ArrayOf(new byte[]{0x7b},new byte[]{0xc3},Single,new byte[]{0xcb,0,0,0,0,0,0,0,0},
            path,new byte[]{0xc4,3,17,33,59},new byte[]{0x81,0xa3,107,101,121,0x42},Nil);
        byte[] second = ArrayOf(new byte[]{0xff},new byte[]{0xc2},new byte[]{0xca,0x40,0,0,0},
            new byte[]{0xcb,0x40,8,0,0,0,0,0,0},new byte[]{0xd9,1,120},new byte[]{0xc4,0},new byte[]{0x80},Nil);
        const string safe = "3=a8[i,b,f,d,t,x,m,n]|5=a2[i,i]";
        Assert(Signatures(first) == safe && Signatures(second) == safe,"payload independent shape");
        Assert(Signatures(new byte[]{0xcf,1,2,3,4,5,6,7,8}) == "3=i|5=a2[i,i]","wide integer hidden");
        Assert(Signatures(ArrayOf(ArrayOf(ArrayOf(path)))) == "3=a1[a1[a1[+]]]|5=a2[i,i]","depth cap");
        Assert(Signatures(ArrayOf(Enumerable.Repeat(Zero,16).ToArray())) ==
            "3=a16[i,i,i,i,i,i,i,i,+]|5=a2[i,i]","arity and width cap");
        byte[] row = ArrayOf(Enumerable.Repeat(Zero,8).ToArray());
        byte[] large = ArrayOf(Enumerable.Repeat(row,8).ToArray());
        var maximum = Inspect(ArrayOf(new Fixture(true,opaque:large).Fields(Root)));
        string[] items = maximum.Formatters.Split('|');
        Assert(items.Length == 11 && maximum.Formatters.Length == 890,"bounded report for all formatters");
        for (int i = 0; i < items.Length; ++i)
            Assert(items[i].StartsWith(i + "=",StringComparison.Ordinal) && items[i].Length == 80 &&
                items[i][79] == '~',"bounded item with truncation mark");

        byte[] forbidden = {0xd4,0,0};
        Bad("second opaque value",At(70,ArrayOf(Zero,forbidden)));
        Bad("omitted deep value",At(70,ArrayOf(ArrayOf(ArrayOf(ArrayOf(forbidden))))));
        Bad("omitted ninth value",At(70,ArrayOf(ArrayOf(Enumerable.Repeat(row,8).Concat(new[]{forbidden}).ToArray()))));
        Bad("opaque nonfinite Single",At(70,ArrayOf(new byte[]{0xca,0x7f,0x80,0,0})));
        Bad("opaque UTF-8",At(70,ArrayOf(new byte[]{0xa1,0xff})));
    }

    static void Verify(byte[] bytes)
    {
        var result = WorldSchemaCheck.Verify(bytes);
        Assert(!result.DecodeAuthorized && result.Formatters == "" && result.FirstBinaryLength == -1 &&
            result.OpaqueTypes == 0 && result.OpaqueValues == 0 && result.OpaqueRoots == 0,
            "strict verification is neither a decoder nor a diagnostic dump");
    }

    static void RejectStrict(byte[] bytes)
    {
        try { WorldSchemaCheck.Verify(bytes); }
        catch (InvalidDataException) { ++checks; return; }
        throw new Exception("Invalid v112 value passed strict verification");
    }

    static void StrictChecks()
    {
        var all = new Fixture(true,custom:Native);
        byte[] valid = ArrayOf(all.Fields(Root));
        var diagnostic = Inspect(valid);
        Assert(diagnostic.Formatters ==
            "0=i|1=a2[f,f]|2=a4[b,b,b,b]|3=a3[f,f,f]|4=a4[f,f,f,f]|5=a2[i,i]|6=a4[i,i,i,i]|" +
            "7=a3[a2[f,f],a2[f,f],a2[f,f]]|8=x|9=a1[a4[f,f,f,f]]|10=a3[i,i,i]" &&
            diagnostic.FirstBinaryLength == 0 && all.Custom == 123,"v112 native diagnostic layout");
        Verify(valid);
        RejectStrict(null);
        RejectStrict(new byte[0]);
        RejectStrict(valid.Concat(Zero).ToArray());
        RejectStrict(valid.Take(valid.Length-1).ToArray());
        RejectStrict(At(4,Zero));
        Verify(ArrayOf(new Fixture(false,custom:Native).Fields(Root)));
        Assert(Inspect(ArrayOf(Fields(Root,false))).FirstBinaryLength == -1,"absent fixed string");
        // All 123 occurrences are individually replaced with a valid generic
        // MessagePack value, including repetitions well past the first sample.
        for (int slot = 0; slot < all.Custom; ++slot)
        {
            byte[] changed = ArrayOf(new Fixture(true,custom:(id,index) =>
                index == slot ? Nil : NativeShapes[id]).Fields(Root));
            Inspect(changed);
            RejectStrict(changed);
        }
        Console.WriteLine("Custom node replacements rejected " + all.Custom);

        byte[] min = {0xd2,0x80,0,0,0}, max = {0xce,0x7f,0xff,0xff,0xff}, over = {0xce,0x80,0,0,0};
        byte[] real64 = {0xcb,0,0,0,0,0,0,0,0}, nan = {0xca,0x7f,0x80,0,1};
        Verify(WithFormatter(0,min));
        Verify(WithFormatter(0,max));
        Verify(WithFormatter(5,ArrayOf(min,max)));
        RejectStrict(WithFormatter(0,over));
        RejectStrict(WithFormatter(1,ArrayOf(Single,real64)));
        RejectStrict(WithFormatter(2,ArrayOf(True,False,True,Zero)));
        RejectStrict(WithFormatter(3,ArrayOf(Single,Single,nan)));
        RejectStrict(WithFormatter(4,ArrayOf(Single,Single,Single)));
        RejectStrict(WithFormatter(5,ArrayOf(Zero,over)));
        RejectStrict(WithFormatter(6,ArrayOf(Zero,Zero,Zero,Single)));
        RejectStrict(WithFormatter(7,ArrayOf(Pair,Pair,ArrayOf(Single,Zero))));
        RejectStrict(WithFormatter(7,ArrayOf(Pair,Pair,ArrayOf(Single))));
        RejectStrict(WithFormatter(7,ArrayOf(Pair,Pair,Pair,Pair)));
        RejectStrict(WithFormatter(8,new byte[]{0xa0}));
        RejectStrict(WithFormatter(9,Four));
        RejectStrict(WithFormatter(9,ArrayOf(ArrayOf(Single,Single,Single,real64))));
        RejectStrict(WithFormatter(10,ArrayOf(Zero,Zero,Zero,Zero)));
        foreach (byte[] binary in new[] {EmptyBin,new byte[]{0xc5,0,0},new byte[]{0xc6,0,0,0,0}})
            Verify(WithFormatter(8,binary));
        foreach (byte[] binary in new[] {new byte[]{0xc4,1,65},new byte[]{0xc5,0,2,65,66},
            new byte[]{0xc6,0,0,0,3,65,66,67}})
        {
            byte[] sample = WithFormatter(8,binary);
            Assert(Inspect(sample).FirstBinaryLength == binary[binary.Length-1]-64,"fixed string payload length");
            RejectStrict(sample);
        }
        Assert(Inspect(WithFormatter(8,ArrayOf(EmptyBin))).FirstBinaryLength == -1,
            "nested binary is not a direct fixed string");
        var localEmpty = new byte[66];
        localEmpty[0]=0xc4;
        localEmpty[1]=64;
        var padded=WithFormatter(8,localEmpty);
        Assert(WorldSchemaCheck.VerifyLocalSample(padded).Records>0,"all zero local storage-sized sample");
        RejectStrict(padded);
        localEmpty[65]=1;
        RejectTransfer(()=>WorldSchemaCheck.VerifyLocalSample(WithFormatter(8,localEmpty)));
        RejectTransfer(()=>WorldSchemaCheck.VerifyLocalSample(WithFormatter(8,new byte[]{0xc4,1,0})));
        var fields = new Fixture(false,custom:Native).Fields(Root);
        byte[][] unit = new Fixture(false,custom:Native).Fields(Rows.Single(row => row.Length == 90));
        byte[] first = ArrayOf(unit);
        unit[87] = new byte[]{0xc4,1,65};
        fields[15] = ArrayOf(first,ArrayOf(unit));
        var mixed = ArrayOf(fields);
        Assert(Inspect(mixed).FirstBinaryLength == 0,"first fixed string only in local diagnostics");
        RejectStrict(mixed);
    }

    static WorldPackLimits.Scanner Reader(params byte[] bytes)
    {
        return new WorldPackLimits.Scanner(bytes,0,bytes.Length);
    }

    static void ScalarChecks()
    {
        var input = Reader(0xca,0xbf,0xc0,0,0,0xa3,0xe4,0xb8,0xad,0xc4,2,0,1,0xc3);
        Assert(input.Single(1) == -1.5f && input.Offset == 5,"big-endian Single");
        Assert(input.String(1,3) == "\u4e2d" && input.Offset == 9,"UTF-8 byte count");
        Assert(input.BinaryLength(1,2) == 2 && input.Offset == 13 && input.Boolean(1),"bin consumption");
        input.Finish();
        Assert(Reader(0xa0).String(1,0) == "","empty string");
        Assert(Reader(0xda,0,1,65).String(1,1) == "A","str16");
        Assert(Reader(0xdb,0,0,0,1,66).String(1,1) == "B","str32");
        RejectTransfer(() => Reader(0xca,0xff,0x80,0,0).Single(1));
        RejectTransfer(() => Reader(0xca,0,0,0).Single(1));
        RejectTransfer(() => Reader(0xcb,0,0,0,0,0,0,0,0).Single(1));
        RejectTransfer(() => Reader(0).Single(1));
        RejectTransfer(() => Reader(0xa3,0xe4,0xb8,0xad).String(1,2));
        RejectTransfer(() => Reader(0xa1,0xff).String(1,1));
        RejectTransfer(() => Reader(0xa1,65).String(1,-1));
        RejectTransfer(() => Reader(0xa0).String(WorldPackLimits.MaxDepth+1,1));
        RejectTransfer(() => Reader(0xc0).String(1,1));
        RejectTransfer(() => Reader(0xc4,1,65).String(1,1));
        RejectTransfer(() => Reader(0xc4,1,65).BinaryLength(1,0));
        RejectTransfer(() => Reader(0xc4,0).BinaryLength(1,-1));
        RejectTransfer(() => Reader(0xc4,2,65).BinaryLength(1,2));
        RejectTransfer(() => Reader(0xa0).BinaryLength(1,0));
    }

    static byte[] Framed(byte[][] fields)
    {
        var plain = ArrayOf(fields);
        Assert(plain.Length >= 256 && plain.Length < 4096,"synthetic world size");
        var block = new List<byte> { 0xf0 };
        int left = plain.Length - 15;
        while (left >= 255) { block.Add(255); left -= 255; }
        block.Add((byte)left);
        block.AddRange(plain);
        byte[] prefix = { 68,78,79,83,65,86,69,0,1,1,0x92,0xc7,3,98,0xcd,
            (byte)(plain.Length >> 8),(byte)(plain.Length & 255),0xc6,0,0,
            (byte)(block.Count >> 8),(byte)(block.Count & 255) };
        return prefix.Concat(block).ToArray();
    }

    sealed class Chunked : MemoryStream
    {
        readonly bool early;
        internal Chunked(byte[] data, bool early) : base(data,false) { this.early = early; }
        public override int Read(byte[] buffer,int at,int count)
        {
            if (early && at >= 14) return 0;
            return base.Read(buffer,at,Math.Min(7,count));
        }
    }

    static void RejectTransfer(Action action)
    {
        try { action(); }
        catch (InvalidDataException) { ++checks; return; }
        throw new Exception("Transfer should have failed");
    }

    static void Transfers()
    {
        var fixture = new Fixture(false,custom:Native);
        byte[][] fields = fixture.Fields(Root);
        fields[0] = new byte[]{16};
        fields[1] = new byte[]{33};
        fields[2] = new byte[]{4};
        fields[3] = new byte[]{5};
        fields[7] = ArrayOf(Enumerable.Repeat(Single,16).ToArray());
        fields[9] = ArrayOf(Zero,Zero,Zero,Zero);
        byte[][] unit = fixture.Fields(Rows[int.Parse(Root[15].Substring(2))]);
        unit[0] = new byte[]{17};
        unit[1] = new byte[]{42};
        unit[17] = new byte[]{1};
        fields[15] = ArrayOf(ArrayOf(unit));
        fields[41] = ArrayOf();
        fields[59] = ArrayOf(new byte[]{0xc2});
        fields[80] = ArrayOf(new byte[]{12});
        var expected = new NativeSaveFacts(16,4,5,33,4,false,new[]{12},new int[0],
            new[]{new NativeSaveFacts.Entity(42,"units",17,false,1)});
        var frame = Framed(fields);
        WorldTransfer.Check(frame,expected);
        // The directory projection does not read unit key 87. Both framed
        // entry points must still fail before constructing any native value.
        var broken = (byte[][])fields.Clone();
        unit[87] = new byte[]{0xc4,1,65};
        broken[15] = ArrayOf(ArrayOf(unit));
        byte[] wrongName = Framed(broken);
        Assert(expected.Same(WorldDirectory.Read(wrongName)),"directory alone cannot see custom field");
        RejectTransfer(() => WorldTransfer.Check(wrongName,expected));
        RejectTransfer(() => WorldTransfer.Check(new Chunked(wrongName,false),expected));
        using (var data = new Chunked(frame,false))
        {
            WorldTransfer.Check(data,expected);
            Assert(data.Position == 0 && data.ReadByte() == 68,"successful stream rewound");
            RejectTransfer(() => WorldTransfer.Check(data,expected));
        }
        RejectTransfer(() => WorldTransfer.Check(frame,null));
        RejectTransfer(() => WorldTransfer.Check(new MemoryStream(frame),expected));
        RejectTransfer(() => WorldTransfer.Check(new Chunked(frame,true),expected));
        RejectTransfer(() => WorldTransfer.Check(new MemoryStream(new byte[0],false),expected));
        foreach(int key in new[] {0,1,2,3,4,9,15,41,58,59,80})
        {
            var changed = (byte[][])fields.Clone();
            // 4 is a Boolean outside the directory projection. A syntactically
            // valid integer there must fail the independent schema check.
            changed[key] = key == 9 || key == 80 ? ArrayOf(Zero) :
                key == 15 || key == 41 || key == 59 ? Nil : Zero;
            using(var data = new Chunked(Framed(changed),false))
            {
                RejectTransfer(() => WorldTransfer.Check(data,expected));
                Assert(data.Position > 0,"invalid payload not returned to materializer");
            }
        }
    }

    static void Cases()
    {
        Transfers();
        Assert(Root.Length == 83 && Rows.Length == 107,"schema dimensions");
        byte[] minimum = ArrayOf(Fields(Root,false));
        var r = Inspect(minimum);
        Assert(minimum.Length == 221 && r.Records == 33 && r.Arrays == 0 && r.EnumValues == 2,"minimum structure");
        Assert(r.OpaqueRoots == 1 && r.OpaqueTypes == 1 && r.OpaqueValues == 1,"minimum still incomplete");
        r = Inspect(ArrayOf(Fields(Root,true)));
        Assert(r.Records == 177 && r.Arrays == 79 && r.EnumValues == 52,"all 83 keys populated");
        Assert(r.OpaqueRoots == 39 && r.OpaqueTypes == 11 && r.OpaqueValues == 123,"all formatter gaps");
        r = Inspect(At(81,0x93,0,0xc0,0x90));
        Assert(r.OpaqueRoots == 2 && r.OpaqueTypes == 1 && r.OpaqueValues == 4,"repeated opaque counted");
        r = Inspect(minimum);
        Assert(r.OpaqueValues == 1,"no shared counters");

        Bad("null",null);
        Bad("empty",new byte[0]);
        Bad("nil root",Nil);
        Bad("82 keys",ArrayOf(Fields(Root,false).Take(82).ToArray()));
        Bad("84 keys",ArrayOf(Fields(Root,false).Concat(new[]{Nil}).ToArray()));
        Bad("trailing bytes",minimum.Concat(Nil).ToArray());
        for (int n = 0; n < minimum.Length; ++n) Bad("truncation",minimum.Take(n).ToArray());
        Bad("nil integer",At(0,Nil));
        Bad("Boolean integer",At(1,0xc3));
        Bad("Int32 overflow",At(2,0xce,0x80,0,0,0));
        Inspect(At(3,0xd2,0x80,0,0,0));
        Bad("integer as bool",At(4,0));
        Inspect(At(4,0xc3));
        Bad("enum overflow",At(5,0x91,0xce,0xff,0xff,0xff,0xff));
        Inspect(At(6,0x91,0xce,0x7f,0xff,0xff,0xff));
        Inspect(At(7,ArrayOf(Single,Single)));
        Bad("Double for Single",At(7,0x91,0xcb,0,0,0,0,0,0,0,0));
        Bad("integer for Single",At(7,0x91,0));
        Bad("nonfinite Single",At(7,0x91,0xca,0x7f,0x80,0,0));
        Bad("record array item nil",At(8,0x91,0xc0));
        Bad("array as map",At(9,0x80));
        Bad("array length",At(9,0xdd,0,0x40,0,1));
        Bad("bad last item",At(10,0x93,1,2,0xc2));
        Bad("missing nonnullable record",At(11,Nil));
        Bad("short building",At(13,0x91,0x91,1));
        var unit = Fields(Rows.Single(row => row.Length == 90),false);
        unit[19] = new byte[]{0xcc,0xff};
        Inspect(At(15,ArrayOf(ArrayOf(unit))));
        unit[19] = new byte[]{0xcd,1,0};
        Bad("unit byte overflow",At(15,ArrayOf(ArrayOf(unit))));
        unit[19] = new byte[]{0xff};
        Bad("negative byte",At(15,ArrayOf(ArrayOf(unit))));
        Bad("negative byte enum",At(36,0x91,0x91,0xff));
        Inspect(At(36,0x91,0x91,0xcc,0xff));
        Bad("nonnullable nested struct",At(37,0x91,0x90));
        Bad("wrong width class",At(48,0x90));
        Inspect(At(59,0x91,0xc3));
        Bad("nullable bool item",At(59,0x91,0));
        Bad("nullable record width",At(59,0x92,0xc3,0xc2));
        Inspect(At(74,ArrayOf(Single,Single,new byte[]{0x92,0xd1,0x80,0,0xd1,0x7f,0xff},Nil)));
        Bad("enum Int16 overflow",At(74,ArrayOf(Single,Single,new byte[]{0x91,0xcd,0x80,0},Nil)));
        Bad("enum Int16 underflow",At(74,ArrayOf(Single,Single,new byte[]{0x91,0xd2,0xff,0xff,0x7f,0xff},Nil)));
        Inspect(At(76,0xa1,65));
        Inspect(At(76,0xd9,3,0xe4,0xb8,0xad));
        Bad("malformed UTF-8",At(76,0xa1,0xff));
        Bad("binary as string",At(76,0xc4,1,65));
        Bad("oversized string",At(76,0xdb,0,0x10,0,1));
        Bad("string as array",At(80,0xa0));
        Bad("opaque extension",At(81,0x91,0xd4,0,0));
        Bad("opaque reserved key",At(81,0x91,0x81,0xa1,36,0));
        Bad("opaque duplicate keys",At(81,0x91,0x82,0xa1,65,0,0xa1,65,0));
        Bad("opaque depth",At(81,Enumerable.Repeat((byte)0x91,33).Concat(Zero).ToArray()));
        Bad("missing final field",At(82,new byte[0]));
        Bad("last record too wide",At(82,0x98,1,2,3,4,5,6,7,8));
    }

    static object[] Related()
    {
        var root=TestSessionMap.Root(20);
        var building=TestSessionMap.Entity(13); building[0]=33;building[1]=110;
        var tower=TestSessionMap.Entity(13); tower[0]=34;tower[1]=111;
        root[13]=new object[]{building,tower};
        root[10]=new object[]{110,111};
        var wave=TestSessionMap.Entity(47);wave[0]=700;
        root[47]=new object[]{wave};
        var unit=First(root,15);
        unit[5]=110;unit[6]=111;unit[13]=700;
        var resident=TestSessionMap.Entity(16);resident[0]=10;resident[1]=5;
        resident[4]=110;resident[5]=111;resident[29]=true;resident[30]=42;
        root[16]=new object[]{resident};
        var farm=TestSessionMap.Entity(17);farm[0]=35;farm[1]=112;farm[4]=110;root[17]=new object[]{farm};
        ((object[])root[19])[1]=42.75f;((object[])root[19])[2]=103f;
        var wall=TestSessionMap.Entity(35);wall[4]=110;wall[5]=111;root[35]=new object[]{wall};
        wall[0]=new object[]{4f,-3f};wall[2]=new object[]{0f,7f};wall[6]=1;wall[7]=3;
        var train=TestSessionMap.Entity(39);train[0]=110;train[1]=17;train[2]=5;root[39]=new object[]{train};
        var pair=TestSessionMap.Entity(52);pair[1]=42;pair[2]=5;root[52]=new object[]{pair};
        root[50]=new object[]{TestSessionMap.Orders(110)};
        var local=TestSessionMap.Entity(77);local[0]=42;root[77]=new object[]{local};
        return root;
    }

    static object[] First(object[] root,int i){return (object[])((object[])root[i])[0];}

    static void LinkedWorld()
    {
        byte[] frame=TestSessionMap.Frame(Related());
        byte[] plain;
        WorldTransfer.Order[] orders=null;
        float clock=0;
        int members=0;
        var walls=new List<WorldTransfer.Wall>();
        var facts=WorldTransfer.Read(new Chunked(frame,false),out plain,orders:(id,values)=>{
            Assert(id==42 && orders==null,"one queue in map order");
            orders=values;
        },wall:walls.Add,elapsed:v=>clock=v,crewOwner:(holder,citizen)=>{
            Assert(holder==42 && citizen==5,"unit crew maps to its original citizen reference");
            ++members;
        });
        Assert(members==1,"one crew member in the verified map");
        Assert(clock==42.75f,"scaled game seconds independent of unscaled clock");
        Assert(walls.Count==1 && walls[0].A==110 && walls[0].B==111 && walls[0].X==4 && walls[0].Z==-3 &&
            walls[0].Orientation==1 && walls[0].Extra && walls[0].ExtraX==0 && walls[0].ExtraZ==7 &&
            walls[0].ExtraOrientation==3,"frozen wall endpoints and both poses");
        Assert(orders.Length==2 && orders[0].Target==-1 && orders[0].Group==11 && orders[0].Kind==3 &&
            orders[0].X==7 && orders[0].Z==-3 && orders[0].DirectionX==.6f && orders[0].DirectionZ==-.8f &&
            orders[1].Skill==2 && orders[1].Target==110,"typed queue target, skill and movement fields");
        Assert(facts.References.Count==6 && facts.References[112].Field.Parent==110 && facts.References[5].RootUnitId==42,"v112 forward and crew references");
        Assert(WorldTransfer.VerifiedPlain(new Chunked(frame,false),facts,TestSessionMap.Explored)
            .SequenceEqual(WorldEnvelope.Unpack(frame)),"frozen terrain and crew verified");
        RejectTransfer(()=>WorldTransfer.VerifiedPlain(new Chunked(frame,false),facts,new int[4]));
        RejectTransfer(()=>WorldTransfer.VerifiedPlain(new Chunked(frame,false),facts,new int[3]));
        foreach(var change in new Action<object[]>[]{
            a=>First(a,13)[0]=0,a=>First(a,13)[6]=new object[]{10001f,0f},
            a=>First(a,13)[7]=4,a=>First(a,13)[8]=-1f,
            a=>a[10]=new object[]{42},a=>First(a,15)[5]=42,a=>First(a,15)[6]=5,
            a=>First(a,15)[13]=110,a=>First(a,16)[4]=42,a=>First(a,16)[5]=700,
            a=>First(a,16)[29]=false,a=>First(a,16)[30]=111,a=>First(a,16)[30]=222,
            a=>First(a,17)[4]=42,a=>First(a,35)[4]=42,a=>First(a,35)[5]=5,
            a=>((object[])a[19])[1]= -1f,
            a=>First(a,35)[5]=110,a=>First(a,35)[0]=new object[]{10001f,0f},
            a=>First(a,35)[2]=new object[]{0f,-10001f},a=>First(a,35)[6]=-1,a=>First(a,35)[7]=4,
            a=>a[35]=new object[]{First(a,35),First(a,35)},
            a=>{var r=(object[])First(a,35).Clone();r[4]=111;r[5]=110;a[35]=new object[]{First(a,35),r};},
            a=>First(a,39)[0]=42,a=>First(a,39)[2]=111,a=>First(a,52)[1]=5,
            a=>First(a,52)[2]=42,a=>First(a,52)[2]=700,a=>First(a,50)[0]=5,
            a=>First(a,50)[1]=null,a=>First(a,77)[0]=700,
            a=>a[50]=new object[]{TestSessionMap.Orders(-2)},a=>a[50]=new object[]{TestSessionMap.Orders(9000)},
            a=>First(First(a,50),1)[1]=new object[]{10001f,0f},
            a=>First(First(a,50),1)[5]=new object[]{0f,-10001f},
            a=>First(First(a,50),1)[3]=9,a=>First(First(a,50),1)[4]=1,
            a=>a[50]=new object[]{First(a,50),First(a,50)},
            a=>a[52]=new object[]{First(a,52),First(a,52)},
            a=>a[77]=new object[]{First(a,77),First(a,77)}
        })
        {
            var broken=Related();
            change(broken);
            var bytes=TestSessionMap.Frame(broken);
            // Valid shape and directory. The map's values or links are invalid.
            WorldSchemaCheck.Verify(WorldEnvelope.Unpack(bytes));
            var independent=WorldDirectory.Read(bytes);
            RejectTransfer(()=>WorldTransfer.Check(bytes,independent));
            RejectTransfer(()=>WorldTransfer.Read(new Chunked(bytes,false)));
        }
    }
    static void Main(string[] args)
    {
        Console.WriteLine("Runtime " + Environment.Version);
        if (args.Length == 1) new Generator().Verify(args[0]);
        Cases();
        FormatterChecks();
        ScalarChecks();
        StrictChecks();
        LinkedWorld();
        ReplaceKnownNodes();
        Console.WriteLine("Checks passed " + checks);
    }
}
