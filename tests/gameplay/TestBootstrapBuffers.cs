// Run record next to the input Core, then compare next to the newly built Core.
// Arguments: record|compare, corpus file, scratch directory. All data is synthetic.
// The per-frame byte comparison stays separate from the managed allocation gate.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using DnoCoop.Core;

static class TestBootstrapBuffers
{
    const int MaxFile = 67108864;
    const int MaxChunk = 880;
    const int Header = 18;
    static BinaryReader expected;
    static BinaryWriter baseline;
    static string workspace;
    static int records, chunks, badEncode, badDecode, controls, transfers, frames;

    static void Check(bool ok, string name)
    {
        if (!ok) throw new InvalidDataException(name + " at record " + records);
    }

    // Write each unmodified frame or exact exception type and message. Comparison
    // also checks order, direction, channel, frame length and end of corpus.
    static void Compare(int type, byte[] bytes, string error)
    {
        records++;
        int length = bytes == null ? -1 : bytes.Length;
        if (baseline != null)
        {
            baseline.Write(type);
            baseline.Write(length);
            if (bytes == null) baseline.Write(error);
            else baseline.Write(bytes);
            return;
        }
        Check(expected.ReadInt32() == type && expected.ReadInt32() == length, "outcome or length changed");
        if (bytes == null) Check(expected.ReadString() == error, "exception changed to " + error);
        else Check(expected.ReadBytes(length).SequenceEqual(bytes), "wire bytes changed");
    }

    static string Failure(Action action)
    {
        try { action(); }
        catch (Exception ex) { return ex.GetType().FullName + "|" + ex.Message; }
        throw new Exception("Expected failure at record " + records);
    }

    static void Reject(BootstrapPacket p)
    {
        Compare(2, null, Failure(() => BootstrapWire.Encode(p)));
        badEncode++;
    }

    static void Reject(byte[] b)
    {
        Compare(3, null, Failure(() => BootstrapWire.Decode(b)));
        badDecode++;
    }

    static byte[] Bytes(int length, int seed)
    {
        var data = new byte[length];
        new Random(seed).NextBytes(data);
        return data;
    }

    static BootstrapPacket Chunk(int length, byte file, int offset, uint epoch)
    {
        return new BootstrapPacket {
            Kind = BootstrapMessage.Chunk, File = file, Offset = offset, Epoch = epoch,
            Data = length < 0 ? null : Bytes(length, unchecked(length * 1229 + file * 2389 + offset))
        };
    }

    static SessionManifest Manifest(uint epoch)
    {
        return new SessionManifest {
            Epoch = epoch, Map = -1286678774, Difficulty = 5,
            GameHash = new string('A', 64), AdapterHash = new string('B', 64),
            SchemaHash = new string('C', 64), BootstrapHash = new string('D', 64),
            ReplicaHash = new string('E', 64), ContentHash = new string('F', 64)
        };
    }

    static void Chunks()
    {
        var retained = new Dictionary<byte[], byte[]>();
        for (int n = 1; n <= MaxChunk; n++)
        {
            for (byte file = 0; file < 2; file++)
            {
                foreach (int offset in new[] { 0, 5001, MaxFile - n })
                {
                    uint epoch = offset == 0 ? 1u : offset == 5001 ? 2147483648u : uint.MaxValue;
                    var p = Chunk(n, file, offset, epoch);
                    var saved = (byte[])p.Data.Clone();
                    var first = BootstrapWire.Encode(p);
                    Check(first.Length == Header + n && BootstrapWire.IsBootstrap(first), "chunk framing");
                    Check(first.Skip(Header).SequenceEqual(saved), "chunk payload");
                    Compare(1, first, null);
                    chunks++;
                    var decoded = BootstrapWire.Decode(first);
                    Check(decoded.Kind == p.Kind && decoded.Epoch == epoch &&
                          decoded.Offset == offset && decoded.File == file &&
                          decoded.Data.SequenceEqual(saved) && p.Data.SequenceEqual(saved), "round trip");
                    var second = BootstrapWire.Encode(p);
                    Check(first != second && first.SequenceEqual(second), "shared output");
                    retained.Add(first, (byte[])first.Clone());
                    second[0] ^= 255;
                    second[second.Length - 1] ^= 255;
                    p.Data[0] ^= 255;
                    Check(decoded.Data.SequenceEqual(saved), "shared input");
                    decoded.Data[0] ^= 255;
                    if (offset == 0 && file == 0)
                    {
                        Reject(first.Take(first.Length - 1).ToArray());
                        Reject(first.Concat(new byte[] { 255 }).ToArray());
                        var zero = (byte[])first.Clone();
                        zero[16] = zero[17] = 0;
                        Reject(zero);
                    }
                }
                Reject(Chunk(n, file, MaxFile - n + 1, 123u));
            }
        }
        var queued = new byte[4096][];
        Parallel.For(0, queued.Length, i => {
            queued[i] = BootstrapWire.Encode(Chunk(1 + i % MaxChunk, (byte)(i % 2), i, (uint)(i + 1)));
        });
        Check(new HashSet<byte[]>(queued).Count == queued.Length, "concurrent outputs shared");
        for (int i = 0; i < queued.Length; i++)
        {
            var frame = BootstrapWire.Decode(queued[i]);
            Check(frame.Offset == i && frame.Epoch == (uint)(i + 1) &&
                  frame.Data.SequenceEqual(Chunk(1 + i % MaxChunk, (byte)(i % 2), i, (uint)(i + 1)).Data),
                  "parallel isolation");
        }
        foreach (var pair in retained) Check(pair.Key.SequenceEqual(pair.Value), "earlier output mutated");
    }

    static void Boundary()
    {
        // Invalid combinations exercise short-circuit ordering, especially a
        // null Data with invalid file/offset, or an epoch that fails first.
        Reject((BootstrapPacket)null);
        Reject((byte[])null);
        foreach (int n in new[] { -1, 0, 1, 879, 880, 881, 65536 })
        foreach (byte file in new byte[] { 0, 1, 2, 255 })
        foreach (int offset in new[] { int.MinValue, -1, 0, MaxFile - 1, MaxFile, MaxFile + 1, int.MaxValue })
        foreach (uint epoch in new[] { 0u, 1u })
        {
            if (epoch != 0 && file <= 1 && offset >= 0 && offset < MaxFile &&
                n >= 1 && n <= MaxChunk && n <= MaxFile - offset) continue;
            Reject(Chunk(n, file, offset, epoch));
        }
        for (int i = 0; i < 256; i++)
        {
            var p = new BootstrapPacket {
                Kind = (BootstrapMessage)i, Epoch = 123, Data = null,
                Manifest = Manifest(123), WorldBytes = MaxFile, ReplicaBytes = 1
            };
            if (p.Kind == BootstrapMessage.Chunk) continue;
            if (i < 1 || i > 7) { Reject(p); continue; }
            var wire = BootstrapWire.Encode(p);
            Compare(4, wire, null);
            controls++;
            Check(BootstrapWire.Encode(BootstrapWire.Decode(wire)).SequenceEqual(wire), "control round trip");
            p.Epoch = 0;
            Reject(p);
        }
        foreach (var kind in new[] { BootstrapMessage.Hello, BootstrapMessage.Offer })
        {
            var p = new BootstrapPacket { Kind = kind, Epoch = 234 };
            Reject(p);
            p.Manifest = Manifest(235);
            Reject(p);
            p.Manifest = Manifest(234);
            p.Manifest.GameHash = "x";
            Reject(p);
        }
        foreach (int size in new[] { int.MinValue, -1, 0, MaxFile + 1, int.MaxValue })
        {
            var p = new BootstrapPacket {
                Kind = BootstrapMessage.Offer, Epoch = 123, Manifest = Manifest(123),
                WorldBytes = size, ReplicaBytes = 1
            };
            Reject(p);
            p.WorldBytes = MaxFile;
            p.ReplicaBytes = size;
            Reject(p);
        }
        var raw = BootstrapWire.Encode(Chunk(MaxChunk, 1, MaxFile - MaxChunk, 1));
        foreach (int i in new[] { 0, 4, 6, 7, 11, 12, 16, 17 })
        {
            var b = (byte[])raw.Clone();
            b[i] = i == 7 ? (byte)0 : (byte)255;
            Reject(b);
        }
        Reject(new byte[1001]);
    }

    // Use the actual file-backed exchange on both ends. Hold byte[] references
    // in ordered queues across several sends, without transferring via a socket.
    static void Exchange(string label, int worldLength, int replicaLength, string defect)
    {
        string dir = Path.Combine(workspace, label);
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, "source");
        string destination = Path.Combine(dir, "target");
        byte[] world = Bytes(worldLength, 197), replica = Bytes(replicaLength, 311);
        File.WriteAllBytes(path, world);
        File.WriteAllBytes(path + ".replica.json", replica);
        var manifest = Manifest(56789);
        using (var stream = new MemoryStream(world)) manifest.BootstrapHash = BootstrapWire.Hash(stream);
        using (var stream = new MemoryStream(replica)) manifest.ReplicaHash = BootstrapWire.Hash(stream);
        var toClient = new Queue<Tuple<Channel, byte[]>>();
        var toHost = new Queue<Tuple<Channel, byte[]>>();
        int checkedPairs = 0, queued = 0, sent = 0, stops = 0;
        Action<string, SessionManifest> validate = (file, info) => {
            Check(info.Matches(manifest) && world.SequenceEqual(File.ReadAllBytes(file)) &&
                  replica.SequenceEqual(File.ReadAllBytes(file + ".replica.json")), "reassembled file pair");
            checkedPairs++;
        };
        Action<Channel, byte[]> sendHost = (channel, bytes) => {
            frames++;
            Compare(10 + (int)channel, bytes, null);
            if (channel == Channel.Bootstrap && ++sent == 1)
            {
                if (defect == "corrupt") bytes[bytes.Length - 1] ^= 1;
                if (defect == "channel") channel = Channel.Control;
                if (defect == "offset") bytes[12] ^= 1;
                if (defect == "duplicate") toClient.Enqueue(Tuple.Create(channel, bytes));
            }
            toClient.Enqueue(Tuple.Create(channel, bytes));
        };
        Action<Channel, byte[]> sendClient = (channel, bytes) => {
            frames++;
            Compare(20 + (int)channel, bytes, null);
            toHost.Enqueue(Tuple.Create(channel, bytes));
        };
        using (var host = new BootstrapExchange(true, manifest, path, validate, sendHost, () => queued))
        using (var client = new BootstrapExchange(false, Manifest(56789), destination, validate, sendClient, () => 0))
        {
            host.Connected(0);
            client.Connected(0);
            Action pump = () => {
                for (int tick = 1; tick <= 500 && !host.Complete; tick++)
                {
                    double now = tick * 0.15;
                    while (toHost.Count > 0)
                    {
                        var item = toHost.Dequeue();
                        host.Receive(item.Item1, item.Item2, now);
                    }
                    int last = sent;
                    queued = tick == 2 ? 128 : 0;
                    host.Tick(now);
                    client.Tick(now);
                    if (queued == 128 && host.Phase == "Sending")
                    {
                        Check(sent == last, "backlog not honored");
                        stops++;
                    }
                    Check(sent - last <= 64, "per-tick chunk limit");
                    while (toClient.Count > 0)
                    {
                        var item = toClient.Dequeue();
                        client.Receive(item.Item1, item.Item2, now);
                    }
                }
            };
            if (defect == "")
            {
                pump();
                Check(checkedPairs == 2 && host.Complete && client.Complete && stops == 1 &&
                      sent == (worldLength + 879) / 880 + (replicaLength + 879) / 880 &&
                      host.TransferredBytes == worldLength + replicaLength &&
                      client.TransferredBytes == host.TransferredBytes, "exchange result");
                string receipt = manifest.Epoch + "\n" + manifest.BootstrapHash + "\n" + manifest.ReplicaHash;
                Check(File.ReadAllText(destination + ".received") == receipt, "receipt");
                Compare(30, File.ReadAllBytes(destination), null);
                Compare(31, File.ReadAllBytes(destination + ".replica.json"), null);
                transfers++;
            }
            else
            {
                string error = Failure(pump);
                string reason = defect == "corrupt" ? "hash mismatch" :
                    defect == "channel" ? "channel mismatch" : "offset/length mismatch";
                Check(error.StartsWith("System.IO.InvalidDataException|") && error.Contains(reason),
                    "unexpected rejection " + error);
                Compare(40, null, error);
            }
        }
        if (defect != "") Check(Directory.GetFiles(dir, "target*").Length == 0, "failed exchange residue");
    }

    static void Measure(string label, int length, Func<object> test, Func<long> allocated)
    {
        object result = null;
        const int Count = 2000;
        for (int j = 0; j < 200; j++) result = test();
        long low = long.MaxValue;
        for (int i = 0; i < 3; i++)
        {
            long begin = allocated();
            for (int j = 0; j < Count; j++) result = test();
            low = Math.Min(low, allocated() - begin);
        }
        GC.KeepAlive(result);
        Check(low > 0, "allocation measurement unavailable");
        if (baseline != null)
        {
            baseline.Write(label);
            baseline.Write(length);
            baseline.Write(low);
            Console.WriteLine("{0} length={1} bytesPerCall={2}", label, length, low / Count);
        }
        else
        {
            Check(expected.ReadString() == label && expected.ReadInt32() == length, "allocation record mismatch");
            long previous = expected.ReadInt64();
            Console.WriteLine("{0} length={1} bytesPerCall={2}->{3}", label, length, previous / Count, low / Count);
            Check(low <= previous, "allocation regression");
            if (length == MaxChunk) Check(low < previous, "full chunk allocation unchanged");
        }
    }

    static void Run(string[] args)
    {
        if (args.Length != 3 || (args[0] != "record" && args[0] != "compare"))
            throw new ArgumentException("Usage: TestBootstrapBuffers record|compare corpusFile scratchDirectory");
        string corpus = Path.GetFullPath(args[1]);
        workspace = Path.Combine(Path.GetFullPath(args[2]), "bootstrap-" + args[0] + "-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(workspace);
        Console.WriteLine("Core MVID={0} CLR={1}", typeof(BootstrapWire).Assembly.ManifestModule.ModuleVersionId,
            Environment.Version);
        if (args[0] == "record")
        {
            Directory.CreateDirectory(Path.GetDirectoryName(corpus));
            baseline = new BinaryWriter(new FileStream(corpus, FileMode.CreateNew, FileAccess.Write));
        }
        else expected = new BinaryReader(File.OpenRead(corpus));
        try
        {
            Chunks();
            Boundary();
            Exchange("tiny", 1, 1, "");
            Exchange("full", MaxChunk, 2 * MaxChunk, "");
            Exchange("tails", MaxChunk * 257 + 1, MaxChunk * 131 + 879, "");
            foreach (string defect in new[] { "channel", "offset", "duplicate", "corrupt" })
                Exchange(defect, 881, 879, defect);
            // Decode also calls Encode to validate the decoded packet. Check both
            // paths around the old stream growth boundaries and on a full block.
            var allocated = (Func<long>)Delegate.CreateDelegate(typeof(Func<long>),
                typeof(GC).GetMethod("GetAllocatedBytesForCurrentThread", Type.EmptyTypes));
            foreach (int n in new[] { 1, 238, 239, 494, 495, 879, 880 })
            {
                var packet = Chunk(n, 1, 42, 2);
                var wire = BootstrapWire.Encode(packet);
                Measure("encode", n, () => BootstrapWire.Encode(packet), allocated);
                Measure("decode", n, () => BootstrapWire.Decode(wire), allocated);
            }
            if (expected != null)
                Check(expected.BaseStream.Position == expected.BaseStream.Length, "trailing corpus records");
        }
        finally
        {
            if (baseline != null) baseline.Dispose();
            if (expected != null) expected.Dispose();
        }
        Console.WriteLine("PASS bootstrap buffers {0}: records={1} chunks={2} badEncode={3} badDecode={4} " +
            "controls={5} retained={2} parallel=4096 exchangeSuccess={6} exchangeReject=4 exchangeFrames={7}",
            args[0], records, chunks, badEncode, badDecode, controls, transfers, frames);
        Console.WriteLine("Managed files and ordered callback queues only. No UDP, ECS or real save.");
    }

    static int Main(string[] args)
    {
        try { Run(args); return 0; }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
}
