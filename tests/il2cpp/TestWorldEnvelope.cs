using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DnoCoop.Il2Cpp;

// Synthetic frames only. These helpers construct byte strings independently
// of WorldEnvelope. No game data or general-purpose deserializer is used.
static class TestWorldEnvelope
{
    static int checks;
    static readonly byte[] Header = { 68, 78, 79, 83, 65, 86, 69, 0, 1, 1 };
    static readonly byte[] Root = { 0xdc, 0, 83 };

    static void Check(bool ok, string name)
    {
        if (!ok) throw new Exception("FAIL " + name);
        ++checks;
        Console.WriteLine("PASS " + name);
    }

    static bool Rejected(byte[] data, string reason)
    {
        try { WorldEnvelope.Unpack(data); }
        catch (InvalidDataException ex) { return ex.Message.Contains(reason) && ex.Message.Length < 140; }
        return false;
    }

    static void Reject(byte[] data, string name, string reason = "")
    {
        Check(Rejected(data, reason), "reject " + name);
    }

    static byte[] Change(byte[] input, int at, params byte[] bytes)
    {
        var copy = (byte[])input.Clone();
        Array.Copy(bytes, 0, copy, at, bytes.Length);
        return copy;
    }

    static void Word(List<byte> bytes, int width, int value)
    {
        for (int i = width - 1; i >= 0; --i) bytes.Add((byte)((value >> (8 * i)) & 255));
    }

    static void Extra(List<byte> bytes, int length)
    {
        if (length < 15) return;
        length -= 15;
        while (length >= 255) { bytes.Add(255); length -= 255; }
        bytes.Add((byte)length);
    }

    static byte[] Literal(byte[] plain)
    {
        var bytes = new List<byte> { (byte)(Math.Min(plain.Length, 15) << 4) };
        Extra(bytes, plain.Length);
        bytes.AddRange(plain);
        return bytes.ToArray();
    }

    static byte[] Matched(byte[] prefix, int offset, int match, byte[] tail)
    {
        var bytes = new List<byte> { (byte)((Math.Min(prefix.Length, 15) << 4) | Math.Min(match - 4, 15)) };
        Extra(bytes, prefix.Length);
        bytes.AddRange(prefix);
        bytes.Add((byte)(offset & 255));
        bytes.Add((byte)(offset >> 8));
        Extra(bytes, match - 4);
        bytes.AddRange(Literal(tail));
        return bytes.ToArray();
    }

    static byte[] Frame(int[] sizes, params byte[][] blocks)
    {
        var lengths = new List<byte>();
        foreach (int n in sizes)
        {
            if (n <= 127) lengths.Add((byte)n);
            else if (n <= 255) { lengths.Add(0xcc); Word(lengths, 1, n); }
            else if (n <= 65535) { lengths.Add(0xcd); Word(lengths, 2, n); }
            else { lengths.Add(0xce); Word(lengths, 4, n); }
        }
        var bytes = new List<byte>(Header);
        int count = blocks.Length + 1;
        if (count < 16) bytes.Add((byte)(0x90 + count));
        else { bytes.Add(0xdc); Word(bytes, 2, count); }
        int fixedWidth = Array.IndexOf(new[] { 1, 2, 4, 8, 16 }, lengths.Count);
        if (fixedWidth >= 0) bytes.Add((byte)(0xd4 + fixedWidth));
        else if (lengths.Count < 256) { bytes.Add(0xc7); Word(bytes, 1, lengths.Count); }
        else if (lengths.Count < 65536) { bytes.Add(0xc8); Word(bytes, 2, lengths.Count); }
        else { bytes.Add(0xc9); Word(bytes, 4, lengths.Count); }
        bytes.Add(98);
        bytes.AddRange(lengths);
        foreach (var block in blocks) { bytes.Add(0xc6); Word(bytes, 4, block.Length); bytes.AddRange(block); }
        return bytes.ToArray();
    }

    static byte[] Whole(params byte[][] chunks)
    {
        return Frame(chunks.Select(b => b.Length).ToArray(), chunks.Select(Literal).ToArray());
    }

    static byte[] Nil(int n) { return Enumerable.Repeat((byte)0xc0, n).ToArray(); }

    static void Sample()
    {
        // Only the first 24 bytes and encoded length were logged in game.
        // The remaining bytes encode an invented binary field and 82 nils.
        byte[] plain = Change(Nil(221), 0, 0xdc, 0, 83, 0xc4, 134);
        for (int i = 5; i < 139; ++i) plain[i] = 0x65;
        var compressed = new List<byte> { 0x91 };
        compressed.AddRange(plain.Take(9));
        compressed.AddRange(new byte[] { 1, 0, 0x0f, 1, 0, 83, 0xf0, 90 });
        compressed.AddRange(plain.Skip(116));
        byte[] sample = Frame(new[] { 221 }, compressed.ToArray());
        string prefix = BitConverter.ToString(sample, 0, 24).Replace("-", "");
        Check(sample.Length == 143 && prefix == "444E4F5341564500010192D562CCDDC60000007B91DC0053",
            "synthetic sample matches observed size and 24-byte prefix");
        byte[] original = (byte[])sample.Clone();
        byte[] decoded = WorldEnvelope.Unpack(sample);
        Check(decoded.SequenceEqual(plain) && sample.SequenceEqual(original), "221 decoded bytes, input unchanged");
        decoded[0] = 0;
        Check(WorldEnvelope.Unpack(sample).SequenceEqual(plain), "returned arrays are independent");
        for (int n = 0; n < sample.Length; ++n)
            if (!Rejected(sample.Take(n).ToArray(), "")) throw new Exception("short sample " + n);
        Check(true, "all 143 incomplete sample prefixes");
        for (int n = 0; n < Header.Length; ++n)
            if (!Rejected(Change(sample, n, (byte)(sample[n] ^ 1)), "header")) throw new Exception("header byte " + n);
        Check(true, "all header bytes required");
        Reject(null, "null");
        Reject(plain, "bare container");
        Reject(Header.Concat(plain).ToArray(), "raw uncompressed payload");
        Reject(sample.Concat(new byte[] { 0 }).ToArray(), "trailing frame bytes", "trailing");
        Reject(Change(sample, 10, 0x91), "descriptor without blocks");
        Reject(Change(sample, 10, 0xdd), "array32 count");
        Reject(Change(sample, 10, 0xdc, 0, 2), "nonminimal array16");
        Reject(Change(sample, 11, 0xd6), "overlong descriptor");
        Reject(Change(sample, 11, 0xc7, 2, 98), "nonminimal extension");
        Reject(Change(sample, 12, 99), "plain LZ4 extension");
        Reject(Change(sample, 12, 100), "typeless extension");
        Reject(Change(sample, 13, 0xd0), "signed length");
        Reject(Change(sample, 13, 0xcf), "uint64 length");
        Reject(Change(sample, 14, 86), "nonminimal uint8");
        Reject(Change(sample, 14, 220), "small declared output");
        Reject(Change(sample, 14, 222), "large declared output");
        Reject(Change(sample, 15, 0xc4), "bin8");
        Reject(Change(sample, 15, 0xc5), "bin16");
        Reject(Change(sample, 15, 0x91), "nested block");
        Reject(Change(sample, 16, 0xff, 0xff, 0xff, 0xff), "unsigned block length overflow");
        Reject(Change(sample, 19, 0), "empty compressed block");
        Reject(Change(sample, 19, 124), "truncated compressed block");
        Reject(Change(sample, 30, 0, 0), "zero LZ4 offset", "offset");
        Reject(Change(sample, 30, 10, 0), "offset beyond prefix", "offset");
        Reject(Change(sample, 36, 0xf1), "noncanonical terminal token");
        Reject(Change(sample, 37, 255), "literal overflow");
        Reject(Change(sample, 35, 255), "match overflow");
    }

    static byte[] Payload(int length)
    {
        var bytes = new List<byte>(Root);
        bytes.Add(0xc6);
        Word(bytes, 4, length - 90);
        bytes.AddRange(new byte[length - 90]);
        bytes.AddRange(Nil(82));
        return bytes.ToArray();
    }

    static void Splits()
    {
        var plain = Root.Concat(Nil(83)).ToArray();
        for (int cut = 1; cut < plain.Length; ++cut)
        {
            var sample = Whole(plain.Take(cut).ToArray(), plain.Skip(cut).ToArray());
            if (!WorldEnvelope.Unpack(sample).SequenceEqual(plain)) throw new Exception("cut " + cut);
        }
        Check(true, "every nonempty split, including across array16");
        foreach (int n in new[] { 127, 128, 255, 256, 270, 65535, 65536 })
        {
            var data = Payload(n);
            Check(WorldEnvelope.Unpack(Whole(data)).SequenceEqual(data), "literal length " + n);
        }
        foreach (int n in new[] { 3, 4, 8, 14, 15, 16, 255, 256, WorldEnvelope.MaxBlocks })
        {
            byte[] data = Payload(Math.Max(90, n));
            var chunks = data.Take(n - 1).Select(b => new[] { b }).Concat(new[] { data.Skip(n - 1).ToArray() }).ToArray();
            Check(WorldEnvelope.Unpack(Whole(chunks)).SequenceEqual(data), "flat block count " + n);
        }
        var minimal = Whole(plain);
        Reject(Change(minimal, 10, 0xdc, 0x40, 2), "block count over limit");
        Reject(Change(minimal, 13, 0), "zero size");
        Reject(Change(minimal, 13, 0xff), "negative fixint");
        Reject(Frame(new[] { 1, 85 }, Literal(plain)), "extra size in descriptor");
        Reject(Frame(new[] { 86 }, Literal(plain), Literal(plain)), "missing size");
        Reject(Frame(new[] { 20, 66 }, Literal(plain.Take(20).ToArray()), Matched(new byte[0], 1, 61, Nil(5))),
            "match cannot use previous block as dictionary", "offset");
        Reject(Frame(new[] { 86 }, new byte[] { 0xf0, 3 }), "truncated literals", "literals");
        Reject(Frame(new[] { 86 }, new byte[] { 0xf0 }), "missing length continuation");
        Reject(Frame(new[] { 86 }, new byte[] { 0x10, 1, 1 }), "truncated offset");
        Reject(Frame(new[] { 86 }, new byte[] { 0x1f, 1, 1, 0 }), "missing match continuation");
        Reject(Frame(new[] { 86 }, Matched(plain.Take(74).ToArray(), 1, 8, Nil(4))), "four final literals");
        Reject(Frame(new[] { 86 }, Matched(plain.Take(75).ToArray(), 1, 6, Nil(5))), "late match");
        Check(WorldEnvelope.Unpack(Frame(new[] { 86 }, Matched(plain.Take(74).ToArray(), 1, 7, Nil(5))))
            .SequenceEqual(plain), "last legal match position");
        int combinations = 0;
        foreach (int offset in new[] { 1, 2, 3, 4, 255, 256, 471, 65535 })
            foreach (int match in new[] { 4, 18, 19, 20, 274, 65536 })
            {
                byte[] data = Payload(90 + offset + match);
                for (int i = 0; i < offset + match; ++i) data[8 + i] = (byte)((i % offset) % 251);
                var block = Matched(data.Take(8 + offset).ToArray(), offset, match, Nil(82));
                if (!WorldEnvelope.Unpack(Frame(new[] { data.Length }, block)).SequenceEqual(data))
                    throw new Exception("offset " + offset + " match " + match);
                ++combinations;
            }
        Check(combinations == 48, "overlap and little-endian offsets, extended matches");
    }

    static void Content()
    {
        Reject(Whole(Root.Concat(Nil(82)).ToArray()), "short array");
        Reject(Whole(new byte[] { 0xdc, 0, 82 }.Concat(Nil(83)).ToArray()), "wrong field count", "shape");
        Reject(Whole(new byte[] { 0xdd, 0, 0, 0, 83 }.Concat(Nil(83)).ToArray()), "nonminimal root");
        Reject(Whole(Root.Concat(Nil(84)).ToArray()), "second decoded root", "trailing");
        Reject(Whole(Root.Concat(Nil(82)).Concat(new byte[] { 0xd4, 98, 1 }).ToArray()),
            "nested extension", "extensions");
        Reject(Whole(Root.Concat(Nil(82)).Concat(new byte[] { 0xca, 0x7f, 0x80, 0, 0 }).ToArray()),
            "nonfinite number", "non-finite");
        Reject(Whole(Root.Concat(Nil(82)).Concat(new byte[] { 0xa1, 0xff }).ToArray()),
            "invalid UTF-8", "UTF-8");
        Reject(Whole(Root.Concat(Nil(82)).Concat(new byte[] { 0x82, 0xa1, 65, 0, 0xa1, 65, 0 }).ToArray()),
            "duplicate key", "duplicate");
    }

    static void Budgets()
    {
        const int max = WorldPackLimits.MaxBytes;
        Reject(new byte[max + 1], "input over limit", "input budget");
        Reject(Frame(new[] { max + 1 }, new byte[] { 0x10, 0 }), "one overlong block", "excessive length");
        Reject(Change(Frame(new[] { 65536 }, new byte[] { 0x10, 0 }), 15, 255, 255, 255, 255),
            "output uint32 overflow");
        // Four binary fields, 79 nils and a root header reach the exact limit.
        int count = max / 4;
        int[] sizes = { 3, count, count, count, count - 82, 79 };
        byte[][] blocks = new byte[6][];
        blocks[0] = Literal(Root);
        blocks[5] = Literal(Nil(79));
        for (int i = 1; i <= 4; ++i)
        {
            var prefix = new List<byte> { 0xc6 };
            Word(prefix, 4, sizes[i] - 5);
            prefix.Add(0);
            blocks[i] = Matched(prefix.ToArray(), 1, sizes[i] - 11, new byte[5]);
        }
        Check(WorldEnvelope.Unpack(Frame(sizes, blocks)).Length == max, "exact total output budget");
        ++sizes[5];
        Reject(Frame(sizes, blocks), "aggregate output over limit", "output budget");
    }

    static void Main()
    {
        Console.WriteLine("Runtime " + Environment.Version);
        Sample();
        Splits();
        Content();
        Budgets();
        Console.WriteLine("Checks passed " + checks);
    }
}
