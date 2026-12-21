using System;
using System.IO;
using System.Linq;
using System.Text;
using Pack = DnoCoop.Il2Cpp.WorldPackLimits;

static class TestWorldPackLimits
{
    static int checks;

    static void Check(bool ok, string name)
    {
        if (!ok) throw new Exception(name);
        ++checks;
        Console.WriteLine("PASS " + name);
    }

    static bool Rejected(Action action, string reason)
    {
        try { action(); }
        catch (InvalidDataException ex)
        {
            return ex.InnerException == null && ex.Message.Length < 120 && ex.Message.Contains(reason);
        }
        return false;
    }

    static void Reject(byte[] data, string reason, string name)
    {
        Check(Rejected(() => Pack.Inspect(data), reason), name);
    }

    static int Header(byte[] data, int offset, byte tag, int length)
    {
        data[offset++] = tag;
        for (int i = 24; i >= 0; i -= 8) data[offset++] = (byte)((length >> i) & 255);
        return offset;
    }

    static byte[] Single(int tag)
    {
        // Independently construct a minimally framed value for every prefix.
        // Ext and fixext have a payload and a type, including typeless code 100.
        int extra = 0;
        if (tag >= 0x80 && tag < 0x90) extra = (tag - 0x80) * 3;
        if (tag >= 0x90 && tag < 0xa0) extra = tag - 0x90;
        if (tag >= 0xa0 && tag < 0xc0) extra = tag - 0xa0;
        if (tag >= 0xc4 && tag <= 0xdf)
        {
            int[] lengths = { 1,2,4, 2,3,5, 4,8, 1,2,4,8, 1,2,4,8, 2,3,5,9,17, 1,2,4, 2,4,2,4 };
            extra = lengths[tag - 0xc4];
        }
        byte[] value = new byte[extra + 1];
        value[0] = (byte)tag;
        if (tag >= 0x80 && tag < 0x90)
            for (int i = 1; i < value.Length; i += 3)
            {
                value[i] = 0xa1;
                value[i + 1] = (byte)(65 + i);
            }
        if (tag >= 0xc7 && tag <= 0xc9) value[extra] = 100;
        if (tag >= 0xd4 && tag <= 0xd8) value[1] = 100;
        return value;
    }

    static void Prefixes()
    {
        int allowed = 0, refused = 0, truncated = 0;
        for (int tag = 0; tag <= 255; ++tag)
        {
            var value = Single(tag);
            if (tag == 0xc1 || (tag >= 0xc7 && tag <= 0xc9) || (tag >= 0xd4 && tag <= 0xd8))
            {
                if (!Rejected(() => Pack.Inspect(value), tag == 0xc1 ? "reserved" : "extensions"))
                    throw new Exception("Unsupported tag accepted");
                ++refused;
                continue;
            }
            if (Pack.Inspect(value).Bytes != value.Length) throw new Exception("Invalid frame length");
            ++allowed;
            for (int n = 0; n < value.Length; ++n)
            {
                if (!Rejected(() => Pack.Inspect(value, 0, n), "MessagePack")) throw new Exception("Truncated value accepted");
                ++truncated;
            }
            if (!Rejected(() => Pack.Inspect(value.Concat(new byte[] { 0xc0 }).ToArray()), "trailing"))
                throw new Exception("Trailing value accepted");
        }
        Check(allowed == 247 && refused == 9, "all 256 prefixes, including all 8 extension forms");
        Check(truncated > 1000, "all " + truncated + " short prefixes rejected");
        Check(allowed == 247, "trailing second root rejected for every supported tag");
        Reject(new byte[] { 0xd6, 0xff, 0, 0, 0, 1 }, "extensions", "timestamp extension");
        Reject(new byte[] { 0x91, 0xc7, 1, 100, 0 }, "extensions", "nested typeless extension");
        Reject(new byte[] { 0xc7, 2, 98, 0, 0 }, "extensions", "compression extension");
    }

    static void Structure()
    {
        byte[] one = { 0xc1, 0x82, 0xa1, 65, 0x92, 0xc4, 3, 0xff, 0xc1, 0, 0xc3,
            0xd9, 1, 66, 0xa4, 0xf0, 0x9f, 0x8c, 0x9f, 0xc1 };
        byte[] original = (byte[])one.Clone();
        var f = Pack.Inspect(one, 1, one.Length - 2);
        Check(f.Root == Pack.Kind.Map && f.Bytes == 18 && f.Nodes == 7 && f.Depth == 3 &&
            f.Arrays == 1 && f.Maps == 1 && f.Pairs == 2 && f.Strings == 3 && f.Binaries == 1 &&
            f.KeyBytes == 2 && f.StringBytes == 6 && f.BinaryBytes == 3 && f.LargestArray == 2 &&
            f.LargestMap == 2 && f.LargestString == 4 && f.LargestBinary == 3, "bounded slice stats include keys");
        Check(one.SequenceEqual(original), "input unchanged, binary opaque");
        Reject(null, "slice", "null input");
        Reject(new byte[0], "slice", "empty input");
        Check(Rejected(() => Pack.Inspect(one, -1, 1), "slice") &&
            Rejected(() => Pack.Inspect(one, 1, -1), "slice") &&
            Rejected(() => Pack.Inspect(one, int.MaxValue, 1), "slice") &&
            Rejected(() => Pack.Inspect(one, 1, int.MaxValue), "slice") &&
            Rejected(() => Pack.Inspect(one, 1, one.Length), "slice"), "slice arithmetic cannot wrap");
        Check(Rejected(() => Pack.Inspect(one, 1, one.Length - 3), "truncated"), "cannot read outside the frame");
        Reject(new byte[] { 0xdd, 255, 255, 255, 255 }, "array limit", "uint32 array length");
        Reject(new byte[] { 0xdf, 128, 0, 0, 0 }, "map limit", "uint32 map length");
        Reject(new byte[] { 0xdb, 255, 255, 255, 255 }, "string limit", "uint32 string length");
        Reject(new byte[] { 0xc6, 255, 255, 255, 255 }, "binary limit", "uint32 binary length");
        Reject(new byte[] { 0xc5, 0, 2, 0 }, "truncated", "short bin16");
        Reject(new byte[] { 0xda, 0, 2, 65 }, "truncated", "short str16");
        Check(Pack.Inspect(new byte[] { 0xdc, 0, 1, 0xde, 0, 1, 0xda, 0, 1, 65, 0xc5, 0, 1, 1 }).Nodes == 4,
            "nonempty big-endian 16-bit containers and payloads");
        var chain = Enumerable.Repeat((byte)0x91, Pack.MaxDepth + 1).ToArray();
        chain[Pack.MaxDepth - 1] = 0x90;
        Check(Pack.Inspect(chain, 0, Pack.MaxDepth).Depth == Pack.MaxDepth, "empty array at depth boundary");
        chain[Pack.MaxDepth - 1] = 0x91;
        chain[Pack.MaxDepth] = 0xc0;
        Reject(chain, "depth", "one level too deep");
    }

    static byte[] MapKey(string name)
    {
        var key = Encoding.UTF8.GetBytes(name);
        return new byte[] { 0x81, 0xda, (byte)(key.Length >> 8), (byte)(key.Length & 255) }.Concat(key)
            .Concat(new byte[] { 0xc0 }).ToArray();
    }

    static void KeysAndScalars()
    {
        foreach (string name in new[] { "", "$type", "$ref", "__Type", "__types", "a\nb", "a\0b" })
            if (!Rejected(() => Pack.Inspect(MapKey(name)), "reserved map key"))
                throw new Exception("Reserved map key accepted");
        Check(true, "empty, control and dynamic type metadata keys rejected");
        foreach (byte tag in new byte[] { 0, 0xff, 0xc0, 0x90, 0x80, 0xc3, 0xc4, 0xca, 0xd6 })
            if (!Rejected(() => Pack.Inspect(new byte[] { 0x81, tag, 0xc0 }), "non-string"))
                throw new Exception("Non-string key accepted");
        Check(true, "map keys must be strings");
        Reject(new byte[] { 0x82, 0xa1, 65, 0, 0xd9, 1, 65, 0 }, "duplicate", "same key with different headers");
        Reject(new byte[] { 0x82, 0xa2, 0xc3, 0xa9, 0, 0xa2, 0xc3, 0xa9, 0 }, "duplicate", "duplicate multibyte key");
        Check(Pack.Inspect(new byte[] { 0x82, 0xa1, 65, 0x81, 0xa1, 65, 0, 0xa1, 97, 1 }).Pairs == 3,
            "same key in different maps, ordinal case distinction");
        Check(Pack.Inspect(MapKey(new string('a', Pack.MaxKeyBytes))).KeyBytes == Pack.MaxKeyBytes, "maximum key length");
        Reject(MapKey(new string('a', Pack.MaxKeyBytes + 1)), "string limit", "excess key length");
        foreach (var invalid in new[] { new byte[] { 0x80 }, new byte[] { 0xc0, 0x80 }, new byte[] { 0xc2, 0x20 },
            new byte[] { 0xed, 0xa0, 0x80 }, new byte[] { 0xf4, 0x90, 0x80, 0x80 }, new byte[] { 0xf0, 0x90 } })
        {
            var value = new byte[] { (byte)(0xa0 + invalid.Length) }.Concat(invalid).ToArray();
            if (!Rejected(() => Pack.Inspect(value), "UTF-8") ||
                !Rejected(() => Pack.Inspect(new byte[] { 0x81 }.Concat(value).Concat(new byte[] { 0 }).ToArray()), "UTF-8"))
                throw new Exception("Invalid UTF-8 accepted");
        }
        Check(true, "malformed, incomplete, overlong, surrogate and out-of-range UTF-8");
        foreach (int width in new[] { 4, 8 })
        {
            byte[] value = new byte[1 + width];
            value[0] = width == 4 ? (byte)0xca : (byte)0xcb;
            value[1] = 0x7f;
            value[2] = width == 4 ? (byte)0x80 : (byte)0xf0;
            Reject(value, "non-finite", "positive infinity " + width);
            value[1] = 0xff;
            Reject(value, "non-finite", "negative infinity " + width);
            value[width] = 1;
            Reject(value, "non-finite", "NaN with low mantissa bit " + width);
            --value[2];
            Check(Pack.Inspect(value).Root == Pack.Kind.Float, "large finite negative " + width);
        }
    }

    static void Bytes()
    {
        // One reusable large buffer. Check a full 64 MiB frame with no
        // per-blob copies, then an otherwise valid frame one byte larger.
        byte[] data = new byte[Pack.MaxBytes + 1];
        data[0] = 0x94;
        int index = 1;
        for (int i = 0; i < 3; ++i)
            index = Header(data, index, 0xc6, Pack.MaxBinaryBytes) + Pack.MaxBinaryBytes;
        int tail = Pack.MaxBytes - index - 5;
        Header(data, index, 0xc6, tail);
        long start = GC.GetAllocatedBytesForCurrentThread();
        var result = Pack.Inspect(data, 0, Pack.MaxBytes);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - start;
        Check(result.BinaryBytes == Pack.MaxBytes - 21 && result.LargestBinary == Pack.MaxBinaryBytes &&
            allocated < 65536, "byte and binary ceilings, opaque scan allocation under 64 KiB");
        Header(data, index, 0xc6, tail + 1);
        Reject(data, "byte budget", "frame over budget");
        Header(data, 0, 0xc6, Pack.MaxBinaryBytes + 1);
        Check(Rejected(() => Pack.Inspect(data, 0, Pack.MaxBinaryBytes + 6), "binary limit"), "binary over limit");
        int offset = 64;
        Header(data, offset, 0xdb, Pack.MaxStringBytes);
        Check(Pack.Inspect(data, offset, Pack.MaxStringBytes + 5).StringBytes == Pack.MaxStringBytes, "maximum string");
        Header(data, offset, 0xdb, Pack.MaxStringBytes + 1);
        Check(Rejected(() => Pack.Inspect(data, offset, Pack.MaxStringBytes + 6), "string limit"), "string over limit");
    }

    static void Nodes()
    {
        byte[] data = new byte[Pack.MaxNodes + 17];
        data[0] = 0x94;
        int index = 1;
        for (int i = 0; i < 3; ++i)
            index = Header(data, index, 0xdd, Pack.MaxArrayItems) + Pack.MaxArrayItems;
        int tail = Pack.MaxNodes - 5 - 3 * Pack.MaxArrayItems;
        Header(data, index, 0xdd, tail);
        var result = Pack.Inspect(data, 0, data.Length - 1);
        Check(result.Nodes == Pack.MaxNodes && result.LargestArray == Pack.MaxArrayItems, "node and array ceilings");
        Header(data, index, 0xdd, tail + 1);
        Reject(data, "node limit", "aggregate nodes over limit");
        Header(data, 0, 0xdd, Pack.MaxArrayItems + 1);
        Reject(data, "array limit", "array over limit");
    }

    static void Maps()
    {
        var data = new byte[5 + 6 * Pack.MaxMapPairs];
        int index = Header(data, 0, 0xdf, Pack.MaxMapPairs);
        for (int i = 0; i < Pack.MaxMapPairs; ++i)
        {
            data[index++] = 0xa4;
            for (int k = 12; k >= 0; k -= 4) data[index++] = (byte)(65 + ((i >> k) & 15));
            data[index++] = 0;
        }
        Check(Pack.Inspect(data).LargestMap == Pack.MaxMapPairs, "maximum distinct keys in sorted order");
        Header(data, 0, 0xdf, Pack.MaxMapPairs + 1);
        Reject(data, "map limit", "map over limit");
        int length = Pack.MaxTotalKeyBytes / Pack.MaxTotalPairs;
        data = new byte[5 + (length + 4) * (Pack.MaxTotalPairs + 1)];
        index = Header(data, 0, 0xdd, Pack.MaxTotalPairs);
        for (int i = 0; i <= Pack.MaxTotalPairs; ++i)
        {
            data[index++] = 0x81;
            data[index++] = 0xd9;
            data[index++] = (byte)length;
            for (int j = 0; j < length; ++j) data[index++] = 65;
            data[index++] = 0;
        }
        index -= length + 4;
        var summary = Pack.Inspect(data, 0, index);
        Check(summary.KeyBytes == Pack.MaxTotalKeyBytes && summary.Pairs == Pack.MaxTotalPairs, "total key and pair ceilings");
        Header(data, 0, 0xdd, Pack.MaxTotalPairs + 1);
        Reject(data, "total pair limit", "aggregate pairs over limit");
        Header(data, 0, 0xdd, Pack.MaxTotalPairs);
        ++data[index - length - 2];
        data[index - 1] = 65;
        data[index] = 0;
        Check(Rejected(() => Pack.Inspect(data, 0, index + 1), "key byte budget"), "aggregate key bytes over limit");
    }

    static void Main()
    {
        Console.WriteLine("Runtime " + Environment.Version);
        Prefixes();
        Structure();
        KeysAndScalars();
        Nodes();
        Maps();
        Bytes();
        var random = new Random(103);
        int accepted = 0;
        for (int i = 0; i < 10000; ++i)
        {
            var input = new byte[random.Next(1, 96)];
            random.NextBytes(input);
            try
            {
                var result = Pack.Inspect(input);
                if (result.Bytes != input.Length || result.Nodes < 1 || result.Nodes > result.Bytes)
                    throw new Exception("Inconsistent scanner totals");
                ++accepted;
            }
            catch (InvalidDataException) { }
        }
        Check(accepted > 0 && accepted < 10000, "10000 deterministic arbitrary frames with bounded outcomes");
        Console.WriteLine("Checks passed " + checks);
    }
}
