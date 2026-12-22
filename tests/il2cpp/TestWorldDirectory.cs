using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DnoCoop.Il2Cpp;
using Entity = DnoCoop.Il2Cpp.NativeSaveFacts.Entity;

// Synthetic v112 byte strings. The fixture fills just the directory fields.
// No sample in this suite is a playable world or suitable for a native load.
static class TestWorldDirectory
{
    static int checks;
    static readonly byte[] Float = { 0xca, 0x3f, 0x80, 0, 0 };
    static readonly byte[] TooBig = { 0xce, 128, 0, 0, 0 };

    static void Check(bool ok, string name)
    {
        if (!ok) throw new Exception("FAIL " + name);
        ++checks;
        Console.WriteLine("PASS " + name);
    }

    static void Word(List<byte> output, int value, int width)
    {
        for (int i = width - 1; i >= 0; --i) output.Add((byte)((value >> (i * 8)) & 255));
    }

    static void Value(List<byte> output, object field)
    {
        if (field == null) output.Add(0xc0);
        else if (field is byte[]) output.AddRange((byte[])field); // explicit token(s)
        else if (field is bool) output.Add((bool)field ? (byte)0xc3 : (byte)0xc2);
        else if (field is int)
        {
            int n = (int)field;
            if (n >= -32 && n < 128) output.Add((byte)(n & 255));
            else { output.Add(0xd2); Word(output, n, 4); }
        }
        else
        {
            var fields = (object[])field;
            if (fields.Length < 16) output.Add((byte)(0x90 + fields.Length));
            else if (fields.Length < 65536) { output.Add(0xdc); Word(output, fields.Length, 2); }
            else { output.Add(0xdd); Word(output, fields.Length, 4); }
            foreach (object child in fields) Value(output, child);
        }
    }

    // One literal-only block in a complete envelope, without game codecs.
    static byte[] Frame(object[] fields)
    {
        var plain = new List<byte>();
        Value(plain, fields);
        int size = plain.Count;
        var bytes = new List<byte> { 68, 78, 79, 83, 65, 86, 69, 0, 1, 1, 0x92 };
        if (size <= 127) bytes.AddRange(new byte[] { 0xd4, 98, (byte)size });
        else if (size <= 255) bytes.AddRange(new byte[] { 0xd5, 98, 0xcc, (byte)size });
        else if (size <= 65535) { bytes.AddRange(new byte[] { 0xc7, 3, 98, 0xcd }); Word(bytes, size, 2); }
        else { bytes.AddRange(new byte[] { 0xc7, 5, 98, 0xce }); Word(bytes, size, 4); }
        bytes.Add(0xc6);
        Word(bytes, size + 2 + (size - 15) / 255, 4);
        bytes.Add(0xf0);
        for (int i = size - 15; i >= 255; i -= 255) bytes.Add(255);
        bytes.Add((byte)((size - 15) % 255));
        bytes.AddRange(plain);
        return bytes.ToArray();
    }

    static object[] Basic()
    {
        var fields = new object[83];
        fields[0] = 16;
        fields[1] = int.MaxValue;
        fields[2] = int.MinValue;
        fields[3] = 255;
        fields[9] = new object[] { 0, 1 };
        fields[32] = new object[] { new object[] { 8, null, null, 71 } };
        fields[41] = new object[0];
        return fields;
    }

    static void Reject(object[] fields, string name)
    {
        try { WorldDirectory.Read(Frame(fields)); }
        catch (InvalidDataException) { Check(true, "reject " + name); return; }
        throw new Exception("Accepted " + name);
    }

    static void RejectKey(int key, object value, string name)
    {
        var fields = Basic();
        fields[key] = value;
        Reject(fields, name);
    }

    static void Directory()
    {
        var fields = Basic();
        var facts = WorldDirectory.Read(Frame(fields));
        Check(facts.SaveVersion == 16 && facts.Map == int.MinValue && facts.Seed == int.MaxValue &&
            facts.Difficulty == 255 && facts.FogCells == 2 && !facts.Growth.HasValue &&
            facts.Perks.Count == 0 && facts.PickableCount == 0 && facts.References.Count == 1,
            "minimal directory and Int32 boundaries");
        fields[1] = 0;
        fields[2] = -2001413388;
        fields[3] = 4;
        fields[4] = new byte[] { 0x81, 0xa1, 65, 0x92, 0xc4, 2, 0xc1, 0xd4, 0x90 };
        fields[9] = new object[] { 0, 1, 1, 0 };
        fields[13] = new object[] { Record(42, 0, 371, 1, 21, 25, int.MinValue) };
        fields[15] = new object[] { Record(90, 0, 372, 1, 22, 2, true, 17, 0),
            Record(90, 0, 373, 1, 23, 2, false, 17, 42) };
        fields[16] = new object[] { Record(32, 0, 374, 1, 24, 29, true, 30, 23) };
        fields[17] = new object[] { Record(5,0,383,1,33,2,new object[]{Float,Float},4,21) };
        fields[33] = new object[] { Record(6, 0, 25, 3, 375) };
        fields[34] = new object[] { Record(5, 0, 376, 1, 26) };
        fields[41] = new object[] { Record(4, 0, 8), Record(4, 0, 2), Record(4, 0, 8) };
        fields[47] = new object[] { Record(6, 0, 27) };
        fields[55] = new object[] { Record(6, 0, 378, 1, 28) };
        fields[57] = new object[] { Record(5, 0, 29, 1, 379) };
        fields[59] = new object[] { true };
        fields[60] = new object[] { Record(4, 0, 0, 1, -1), Record(4, 0, 380, 1, 30), Record(4, 0, 0, 1, 0) };
        fields[62] = new object[] { Record(7, 0, 31, 3, 381) };
        fields[63] = new object[] { Record(7, 0, 32, 3, 382) };
        fields[80] = new object[] { 0, 37, int.MaxValue };
        var expected = new NativeSaveFacts(16, -2001413388, 4, 0, 4, true, new[] { 0, 37, int.MaxValue },
            new[] { 8, 2, 8 }, new[] {
                new Entity(8, "treeSaveData", 71),
                new Entity(21, "buildings", 371, null, int.MinValue),
                new Entity(22, "units", 372, true, 0),
                new Entity(23, "units", 373, false, 42),
                new Entity(24, "citizens", 374, null, null, true, 23),
                new Entity(33,"farms",383,field:new NativeSaveFacts.FarmPose(21,1,1)),
                new Entity(25, "berryBushSaveData", 375),
                new Entity(26, "corpsesSaveData", 376),
                new Entity(27, "waveHolderSaveData", null),
                new Entity(28, "resourcesSourcesSaveData", 378),
                new Entity(29, "enemyCitizenInterestPointsSaveData", 379),
                new Entity(30, "decorationsSaveData", 380),
                new Entity(31, "enemyCitizensSaveData", 381),
                new Entity(32, "caravansSaveDataSaveData", 382)
            });
        var bytes = Frame(fields);
        facts = WorldDirectory.Read(bytes);
        Array.Clear(bytes, 0, bytes.Length);
        Check(facts.Same(expected), "all 13 entity groups, anonymous decorations, ordered pickups and perks");
        foreach (int key in new[] { 13, 15, 16, 17, 32, 33, 34, 41, 47, 55, 57, 60, 62, 63 })
        {
            var record = (object[])((object[])fields[key])[0];
            RejectKey(key, new object[] { record.Take(record.Length - 1).ToArray() }, "short record " + key);
            RejectKey(key, new object[] { record.Concat(new object[] { null }).ToArray() }, "long record " + key);
        }
        fields[59] = new object[] { false };
        fields[80] = Enumerable.Range(0, 128).Cast<object>().ToArray();
        facts = WorldDirectory.Read(Frame(fields));
        Check(facts.Growth == false && facts.Perks.Count == 128 && facts.Perks[127] == 127, "fixed health and 128 perks");
    }

    static object[] Record(int size, params object[] pairs)
    {
        var row = new object[size];
        for (int i = 0; i < pairs.Length; i += 2) row[(int)pairs[i]] = pairs[i + 1];
        return row;
    }

    static void Integers()
    {
        var fields = Basic();
        fields[80] = new object[] {
            -32, -1, 0, 127, new byte[] { 0xcc, 255 }, new byte[] { 0xcd, 255, 255 },
            new byte[] { 0xce, 127, 255, 255, 255 }, new byte[] { 0xcf, 0, 0, 0, 0, 127, 255, 255, 255 },
            new byte[] { 0xd0, 128 }, new byte[] { 0xd1, 128, 0 }, int.MinValue,
            new byte[] { 0xd3, 255, 255, 255, 255, 128, 0, 0, 0 },
            new byte[] { 0xd3, 0, 0, 0, 0, 127, 255, 255, 255 }
        };
        Check(WorldDirectory.Read(Frame(fields)).Perks.SequenceEqual(new[] {
            -32, -1, 0, 127, 255, 65535, int.MaxValue, int.MaxValue, -128, -32768,
            int.MinValue, int.MinValue, int.MaxValue }), "all integer widths and sign extension");
        RejectKey(1, TooBig, "uint32 greater than Int32.MaxValue");
        RejectKey(2, new byte[] { 0xcf, 0, 0, 0, 0, 128, 0, 0, 0 }, "uint64 high low word");
        RejectKey(2, new byte[] { 0xcf, 0, 0, 0, 1, 0, 0, 0, 0 }, "uint64 high word");
        RejectKey(2, new byte[] { 0xd3, 255, 255, 255, 255, 127, 255, 255, 255 }, "int64 below minimum");
        RejectKey(2, new byte[] { 0xd3, 0, 0, 0, 0, 128, 0, 0, 0 }, "int64 above maximum");
        for (int key = 0; key <= 3; ++key) RejectKey(key, Float, "float in integer slot " + key);
    }

    static void InvalidFields()
    {
        Reject(new object[82], "82 slots");
        Reject(new object[84], "84 slots");
        RejectKey(0, -1, "negative version");
        RejectKey(3, -1, "negative difficulty");
        RejectKey(3, 256, "oversized difficulty");
        RejectKey(9, null, "missing fog");
        RejectKey(9, new object[0], "empty fog");
        RejectKey(9, new object[] { 1, true }, "Boolean fog cell");
        RejectKey(9, new object[] { TooBig }, "overflowing fog cell");
        RejectKey(41, null, "missing pickup list");
        RejectKey(41, new object[] { null }, "nil pickup");
        RejectKey(41, new object[] { Record(4, 0, Float) }, "float prefab");
        RejectKey(41, new object[100001], "pickup count beyond limit");
        RejectKey(58, new object[0], "sandbox settings");
        RejectKey(59, true, "unwrapped health flag");
        RejectKey(59, new object[] { 1 }, "integer health flag");
        RejectKey(59, new object[] { false, true }, "extra health flag");
        RejectKey(80, new object[] { Float }, "float perk");
        RejectKey(80, Enumerable.Range(0, 129).Cast<object>().ToArray(), "129 perks");
        RejectKey(17,new object[]{Record(5,0,383,1,8,2,new object[]{Float,Float},4,21)},"field aliases a tree");
        RejectKey(17,new object[]{Record(5,0,383,1,33,2,new object[]{Float},4,21)},"short field position");
        RejectKey(17,new object[]{Record(5,0,383,1,33,2,new object[]{Float,Float},4,0)},"zero farm parent");
        RejectKey(32, null, "missing entities");
        RejectKey(32, new object[0], "empty entities");
        RejectKey(32, new object[] { Record(4, 0, 0, 3, 9) }, "nonpositive tree reference");
        RejectKey(32, new object[] { Record(4, 0, 9, 3, 1), Record(4, 0, 9, 3, 2) }, "duplicate within group");
        RejectKey(34, new object[] { Record(5, 1, 8, 0, 56) }, "corpse collides with tree");
        RejectKey(34, new object[] { Record(5, 1, 12, 0, Float) }, "float object ID");
        RejectKey(47, new object[] { Record(6, 0, TooBig) }, "oversized wave reference");
        RejectKey(60, new object[] { Record(4, 0, null, 1, 0) }, "malformed anonymous decoration");
        RejectKey(13, new object[] { Record(42, 0, 11, 1, 14, 25, false) }, "invalid building mask");
        RejectKey(15, new object[] { Record(90, 0, 23, 1, 4, 2, 0, 17, 1) }, "integer enemy flag");
        RejectKey(16, new object[] { Record(32, 0, 23, 1, 4, 29, 1, 30, 0) }, "integer ghost flag");
        RejectKey(16, new object[] { Record(32, 0, 23, 1, 4, 29, false, 30, Float) }, "float root unit");
        RejectKey(82, new byte[] { 0xd4, 100, 0 }, "typeless metadata in skipped field");
        RejectKey(82, new byte[] { 0x82, 0xa1, 65, 0, 0xa1, 65, 1 }, "duplicate keys in skipped map");
    }

    static void Main()
    {
        Console.WriteLine("Runtime " + Environment.Version);
        Directory();
        Integers();
        InvalidFields();
        Console.WriteLine("Checks passed " + checks);
    }
}
