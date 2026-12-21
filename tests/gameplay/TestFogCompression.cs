using System;
using System.IO;
using System.Linq;
using DnoCoop.Core;

static class TestFogCompression
{
    static int checks;
    static readonly Random rng = new Random(20261216);
    static void Check(bool ok, string label)
    {
        if (!ok) throw new Exception(label);
        checks++;
    }

    static void Reject(Action action, string label)
    {
        try { action(); }
        catch (InvalidDataException) { checks++; return; }
        catch (EndOfStreamException) { checks++; return; }
        throw new Exception("Accepted " + label);
    }

    static void BadCapacity(Action action)
    {
        try { action(); }
        catch (ArgumentOutOfRangeException) { checks++; return; }
        throw new Exception("Accepted invalid player capacity");
    }

    static Packet PacketFor(FogRecord record)
    {
        return new Packet { Kind = MessageKind.Fog, Epoch = 0xFCADE102U, Fog = record };
    }

    static FogRecord Region(int n)
    {
        return new FogRecord {
            TotalCells = 224 + n, Offset = 224, Version = ulong.MaxValue,
            Explored = new int[n], Visible = new int[n]
        };
    }

    // Independent p103 fixture, including the shared packet header.
    static byte[] Legacy(Packet packet)
    {
        var f = packet.Fog;
        using (var stream = new MemoryStream())
        using (var writer = new BinaryWriter(stream))
        {
            writer.Write(1129270852U); writer.Write((ushort)103); writer.Write((byte)13);
            writer.Write(packet.Epoch); writer.Write(f.TotalCells); writer.Write(f.Offset);
            writer.Write(f.Version); writer.Write((byte)f.Explored.Length);
            for (int i = 0; i < f.Explored.Length; ++i)
            {
                writer.Write(f.Explored[i]); writer.Write(f.Visible[i]);
            }
            return stream.ToArray();
        }
    }

    static void Same(Packet expected, Packet actual)
    {
        Check(actual.Kind == MessageKind.Fog && actual.Epoch == expected.Epoch &&
            actual.Fog.Version == expected.Fog.Version && actual.Fog.TotalCells == expected.Fog.TotalCells &&
            actual.Fog.Offset == expected.Fog.Offset && actual.Fog.Explored.SequenceEqual(expected.Fog.Explored) &&
            actual.Fog.Visible.SequenceEqual(expected.Fog.Visible), "region and metadata");
    }

    static void RoundTrip(Packet p, int capacity, bool packed)
    {
        int n = p.Fog.Explored.Length;
        byte[] old = Legacy(p);
        byte[] bytes = Protocol.Encode(p, capacity);
        Check(old.SequenceEqual(Legacy(p)), "input unchanged");
        if (packed)
        {
            Check(bytes.Length == 28 + (n + 3) / 4 && bytes[27] == (128 | n) &&
                old.Take(27).SequenceEqual(bytes.Take(27)), "packed header and length");
        }
        else Check(bytes.SequenceEqual(old), "legacy raw bytes");
        Same(p, Protocol.Decode(old, capacity));
        var copy = Protocol.Decode(bytes, capacity);
        Same(p, copy);
        Check(Protocol.Encode(copy, capacity).SequenceEqual(bytes), "deterministic re-encode");
    }

    static void Data()
    {
        for (int n = 1; n <= 112; n++)
        for (int capacity = 2; capacity <= 6; ++capacity)
        {
            var f = Region(n);
            var p = PacketFor(f);
            for (int i = 0; i < n; ++i)
            {
                f.Explored[i] = rng.Next(2); f.Visible[i] = rng.Next(2);
            }
            RoundTrip(p, capacity, true);
            int last = n - 1;
            int old = f.Explored[last];
            f.Explored[last] = int.MinValue;
            RoundTrip(p, capacity, false);
            f.Explored[last] = old; f.Visible[last] = 2;
            RoundTrip(p, capacity, false);
            for (int i = 0; i < n; ++i)
            {
                f.Explored[i] = rng.Next() ^ int.MinValue; f.Visible[i] = rng.Next();
            }
            f.Visible[0] = int.MaxValue;
            RoundTrip(p, capacity, false);
        }
        var golden = Region(5);
        golden.Explored = new int[] { 0, 1, 0, 1, 1 };
        golden.Visible = new int[] { 0, 0, 1, 1, 0 };
        var bits = Protocol.Encode(PacketFor(golden));
        Check(bits[27] == 0x85 && bits[28] == 0xe4 && bits[29] == 1, "pair order and padding");
        var full = PacketFor(Region(112));
        Check(Protocol.Encode(full).Length == 56 && Legacy(full).Length == 924, "full region");
        full.Fog.Explored = full.Fog.Visible = Enumerable.Repeat(1,112).ToArray();
        RoundTrip(full, 6, true);
        var tail = Region(FogRecord.MaxCells % 112);
        tail.TotalCells = FogRecord.MaxCells; tail.Offset = tail.TotalCells - tail.Visible.Length;
        RoundTrip(PacketFor(tail), 2, true);
    }

    static byte[] Change(byte[] bytes, int index, byte value)
    {
        var copy = (byte[])bytes.Clone(); copy[index] = value; return copy;
    }

    static void Malformed()
    {
        var p = PacketFor(Region(112));
        foreach (var bytes in new[] { Legacy(p), Protocol.Encode(p) })
        {
            for (int length = 0; length < bytes.Length; ++length)
            {
                var truncated = bytes.Take(length).ToArray();
                Reject(() => Protocol.Decode(truncated), "truncated");
            }
            Reject(() => Protocol.Decode(bytes.Concat(new byte[] { 0 }).ToArray()), "trailing data");
            Reject(() => Protocol.Decode(Change(bytes, 0, 0)), "bad magic");
            Reject(() => Protocol.Decode(Change(bytes, 4, 0)), "bad protocol");
            Reject(() => Protocol.Decode(Change(bytes, 15, 1)), "misaligned offset");
            Reject(() => Protocol.Decode(Change(bytes, 18, 1)), "offset outside map");
            Reject(() => Protocol.Decode(Change(bytes, 14, 1)), "oversize grid");
            var zeroVersion = (byte[])bytes.Clone(); Array.Clear(zeroVersion, 19, 8);
            Reject(() => Protocol.Decode(zeroVersion), "zero version");
            foreach (byte tag in new byte[] { 0, 113, 127, 128, 241, 255, (byte)(bytes[27] ^ 128) })
                Reject(() => Protocol.Decode(Change(bytes, 27, tag)), "count or format");
            foreach (int capacity in new[] { 1, 7 })
            {
                BadCapacity(() => Protocol.Encode(p, capacity));
                BadCapacity(() => Protocol.Decode(bytes, capacity));
            }
        }
        for (int n = 1; n < 112; ++n)
        {
            var bytes = Protocol.Encode(PacketFor(Region(n)));
            if (n % 4 != 0)
            {
                Reject(() => Protocol.Decode(Change(bytes, bytes.Length - 1, 128)), "nonzero padding");
                Reject(() => Protocol.Decode(Change(bytes, 27, (byte)(128 | (n + 1)))), "map length mismatch");
            }
        }
        p.Fog.Visible = new int[111];
        Reject(() => Protocol.Encode(p), "inconsistent layers");
        p.Fog = null;
        Reject(() => Protocol.Encode(p), "no region");
    }

    static void Stream()
    {
        var explored = new int[225]; var visible = new int[225];
        var sender = new FogSender(explored, visible);
        var versions = new FogVersions(explored.Length);
        explored[11] = 1; visible[134] = -7; visible[224] = 1;
        var changes = sender.Capture(explored, visible, 16);
        Check(changes.Count == 3 && sender.Capture(explored, visible, 16).Count == 0, "unchanged scan rule");
        var targetE = new int[225]; var targetV = new int[225];
        foreach (var f in changes.Reverse())
        {
            var copy = Protocol.Decode(Protocol.Encode(PacketFor(f))).Fog;
            Check(versions.Accept(copy) && !versions.Accept(copy), "per-region deduplication");
            copy.Explored.CopyTo(targetE, copy.Offset); copy.Visible.CopyTo(targetV, copy.Offset);
        }
        Check(explored.SequenceEqual(targetE) && visible.SequenceEqual(targetV), "mixed-format map reconstruction");
        visible[134] = 0;
        var next = sender.Capture(explored, visible, 16).Single();
        Check(versions.Accept(Protocol.Decode(Protocol.Encode(PacketFor(next))).Fog) &&
            !versions.Accept(Protocol.Decode(Legacy(PacketFor(changes[1]))).Fog), "packed after raw and stale rejection");
        Reject(() => versions.Accept(Region(1 + 1)), "other map");

        var ready = new Packet { Kind = MessageKind.Ready, Epoch = 4 };
        var original = Protocol.Encode(ready);
        Check(original.Length == 11 && Protocol.Decode(original).Kind == MessageKind.Ready, "non-fog path");
        var gate = new ManifestHandshake(new SessionManifest { AdapterHash = new string('A', 64) });
        Reject(() => gate.ReceiveHello(new SessionManifest { AdapterHash = new string('B', 64) }), "different build");
        Check(!gate.Validated && !gate.CanSendCatalog, "mixed versions stay blocked");
    }

    public static void Main()
    {
        Data();
        Malformed();
        Stream();
        Console.WriteLine("PASS fog wire checks={0}, counts=1..112, capacity=2..6, binary 924->56 B, Int32 legacy exact, mixed map, versions and malformed bodies", checks);
    }
}
