using System;
using System.IO.Compression;
using System.Security.Cryptography;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Threading.Tasks;
using DnoCoop.Core;

// Use separate processes for the pre-optimization Core and the final Core.
// Stream one case at a time so the complete wire corpus never resides in memory.
static class TestPacketBuffers
{
    static Func<long> allocated;
    static int valid, rejected, controls;
    static BinaryReader before;
    static BinaryWriter save;
    static SHA256 digest;
    static void Check(bool ok, string reason = "case mismatch")
    {
        if (!ok)
            throw new InvalidDataException(reason + " after " + valid + " valid, " + rejected + " invalid");
    }

    static Packet Fog(int n, int index)
    {
        var f = new FogRecord
        {
            TotalCells = 224 + n,
            Offset = 224,
            Version = ulong.MaxValue - (ulong)index,
            Explored = new int[n],
            Visible = new int[n]
        };
        for (int i = 0; i < n; i++)
        {
            f.Explored[i] = (i + index) & 1;
            f.Visible[i] = ((i + index) >> 1) & 1;
        }

        return new Packet
        {
            Kind = MessageKind.Fog,
            Fog = f,
            Epoch = uint.MaxValue - (uint)index
        };
    }

    static void Emit(Packet p, int cap, bool shouldFail = false)
    {
        byte[] result = null;
        try
        {
            result = Protocol.Encode(p, cap);
        }
        catch (Exception e)
        {
            Check(shouldFail && (e is InvalidDataException || e is ArgumentOutOfRangeException));
            string error = e.GetType().Name + " " + e.Message;
            if (save != null)
            {
                save.Write(-1);
                save.Write(error);
            }
            else
                Check(before.ReadInt32() == -1 && before.ReadString() == error);
            ++rejected;
            return;
        }

        Check(!shouldFail);
        digest.TransformBlock(result, 0, result.Length, null, 0);
        if (save != null)
        {
            save.Write(result.Length);
            save.Write(result);
        }
        else
            Check(result.Length == before.ReadInt32() && result.SequenceEqual(before.ReadBytes(result.Length)));
        var read = Protocol.Decode(result, cap);
        Check(read.Kind == p.Kind && read.Epoch == p.Epoch);
        if (p.Kind == MessageKind.Fog)
        {
            Check(p.Fog.TotalCells == read.Fog.TotalCells && p.Fog.Offset == read.Fog.Offset && p.Fog.Version == read.Fog.Version && p.Fog.Explored.SequenceEqual(read.Fog.Explored) && p.Fog.Visible.SequenceEqual(read.Fog.Visible));
        }
        else
        {
            Check(Protocol.Encode(read, cap).SequenceEqual(result));
            ++controls;
        }

        ++valid;
    }

    static Packet States(int n)
    {
        var states = new StateRecord[n];
        for (int i = 0; i < n; i++)
            states[i] = new StateRecord
            {
                RotationW = 1,
                Id = (ulong)i + 1,
                Version = 12,
                AnimationTime = 0.25f,
                X = i * 17,
                Y = -1.5f
            };
        return new Packet
        {
            Kind = MessageKind.States,
            Epoch = 52,
            States = states
        };
    }

    static void Cases()
    {
        for (int c = 2; c <= 6; c++)
        {
            for (int n = 1; n <= 112; n++)
            {
                for (int i = 0; i < 4; i++)
                    Emit(Fog(n, i), c);
                var f = Fog(n, n);
                for (int k = 0; k < n; k++)
                {
                    int a = f.Fog.Explored[k], b = f.Fog.Visible[k];
                    f.Fog.Explored[k] = int.MinValue;
                    Emit(f, c);
                    f.Fog.Explored[k] = a;
                    f.Fog.Visible[k] = int.MaxValue;
                    Emit(f, c);
                    f.Fog.Visible[k] = b;
                    f.Fog.Explored[k] = 2;
                    f.Fog.Visible[k] = -1;
                    Emit(f, c);
                    f.Fog.Explored[k] = a;
                    f.Fog.Visible[k] = b;
                }

                var invalid = Fog(n, 1);
                invalid.Fog.Visible = new int[n - 1];
                Emit(invalid, c, true);
                invalid = Fog(n, 1);
                invalid.Fog.Offset = 223;
                Emit(invalid, c, true);
                invalid = Fog(n, 1);
                invalid.Fog.Version = 0;
                Emit(invalid, c, true);
                invalid = Fog(n, 1);
                invalid.Fog.TotalCells = 4194305;
                Emit(invalid, c, true);
                invalid = Fog(n, 1);
                invalid.Fog.Explored = null;
                Emit(invalid, c, true);
                Emit(Fog(n, 0), 1, true);
                Emit(Fog(n, 0), 7, true);
            }

            var max = Fog(16, 1);
            max.Fog.Offset = 4194288;
            max.Fog.TotalCells = 4194304;
            Emit(max, c);
            Emit(new Packet { Kind = MessageKind.Fog }, c, true);
            Emit(Fog(0, 0), c, true);
            Emit(Fog(113, 0), c, true);
            for (int n = 1; n <= 9; n++)
            {
                var p = States(n);
                Emit(p, c);
                for (int i = 0; i < n; i++)
                {
                    p.States[i].SpeedLimited = true;
                    Emit(p, c);
                }
            }

            Emit(States(10), c, true);
            var bad = States(1);
            bad.States[0].Health = float.NaN;
            Emit(bad, c, true);
            Emit(new Packet { Kind = MessageKind.Ready, Epoch = 1 }, c);
            Emit(new Packet { Kind = MessageKind.Heartbeat, Epoch = 3 }, c);
            Emit(new Packet { Kind = MessageKind.Delete, Epoch = 4, Id = 7, Version = 8 }, c);
            Emit(new Packet { Kind = MessageKind.Clock, Epoch = 5, Clock = 1.2f, UnscaledClock = 0.8f }, c);
            Emit(new Packet { Kind = (MessageKind)91, Epoch = 6, Scene = new SceneSync.Record { Action = 1, Version = 1 } }, c);
            Emit(new Packet { Kind = (MessageKind)255 }, c, true);
        }

        Check(valid == 97460 && controls == 295 && rejected == 3950, "coverage");
        digest.TransformFinalBlock(new byte[0], 0, 0);
        if (save != null)
            save.Write(digest.Hash);
        else
            Check(digest.Hash.SequenceEqual(before.ReadBytes(32)), "wire digest");
        Console.WriteLine("PASS valid={0} controls={1} rejected={2} SHA256={3}", valid, controls, rejected, BitConverter.ToString(digest.Hash).Replace("-", ""));
    }

    static Packet ParallelSample(int i)
    {
        var packet = Fog(i % 3 == 0 ? 112 : 1 + i % 112, i);
        if ((i & 1) == 1)
            packet.Fog.Explored[0] = -123456789;
        return packet;
    }

    static void Retain()
    {
        const int keep = 8192;
        var retained = new byte[keep][];
        var expected = new byte[keep][];
        // A serial reference catches corruption inside Encode as well as later reuse.
        for (int i = 0; i < keep; ++i)
            expected[i] = (byte[])Protocol.Encode(ParallelSample(i), 2 + i % 5).Clone();
        Parallel.For(0, keep, i =>
        {
            var input = ParallelSample(i);
            retained[i] = Protocol.Encode(input, 2 + i % 5);
            input.Fog.Visible[0] ^= 1;
            input.Epoch = 0;
        });
        Check(retained.Distinct().Count() == keep, "output ownership");
        for (int i = keep - 1; i >= 0; --i)
        {
            Check(expected[i].SequenceEqual(retained[i]), "retained output " + i);
            retained[i][0] ^= 127;
        }

        Console.WriteLine("PASS parallel independent outputs={0} and retained bytes", keep);
    }

    static void Bytes(string name, Func<byte[]> sample, bool reduce = false)
    {
        const int loops = 8192;
        byte[] result = sample();
        var clock = new Stopwatch();
        var ns = new double[5];
        long min = long.MaxValue;
        for (int k = 0; k < ns.Length; ++k)
        {
            long start = allocated();
            clock.Restart();
            for (int i = 0; i < loops; ++i)
                result = sample();
            clock.Stop();
            min = Math.Min(min, allocated() - start);
            ns[k] = clock.Elapsed.TotalMilliseconds * 1000000.0 / loops;
        }

        Array.Sort(ns);
        Console.WriteLine("{0} wire={1} allocated={2:F1} median_ns={3:F1}", name, result.Length, min / (double)loops, ns[2]);
        GC.KeepAlive(result);
        // Compare thread allocations in the same CLR. Timings are observations only.
        if (save != null)
        {
            save.Write(name);
            save.Write(min);
        }
        else
        {
            Check(before.ReadString() == name, "allocation case");
            long baseline = before.ReadInt64();
            Check(reduce ? min < baseline : min <= baseline, name + " allocations");
        }
    }

    static void Run()
    {
        allocated = (Func<long>)Delegate.CreateDelegate(typeof(Func<long>), typeof(GC).GetMethod("GetAllocatedBytesForCurrentThread"));
        using (digest = SHA256.Create())
            Cases();
        Retain();
        var pack = Fog(112, 0);
        var raw = Fog(112, 1);
        raw.Fog.Visible[111] = -1;
        var tail = Fog(3, 0);
        var state = States(9);
        var list = state.States.ToList();
        Bytes("states9_encode", () => Protocol.Encode(state, 6));
        Bytes("states9_snapshot_packet_encode", () => Protocol.Encode(new Packet { Kind = MessageKind.States, Epoch = 52, States = list.ToArray() }, 6));
        Bytes("packed112", () => Protocol.Encode(pack, 6), true);
        Bytes("raw112", () => Protocol.Encode(raw, 6), true);
        Bytes("packed3", () => Protocol.Encode(tail, 6), true);
        var clock = new Packet
        {
            Kind = MessageKind.Clock,
            Epoch = 5,
            Clock = 1.2f,
            UnscaledClock = 0.8f
        };
        Bytes("clock", () => Protocol.Encode(clock, 6));
    }

    static int Main(string[] args)
    {
        try
        {
            if (args.Length != 2 || (args[0] != "record" && args[0] != "compare"))
                throw new ArgumentException("TestPacketBuffers record|compare <corpus.gz>");
            if (args[0] == "record")
            {
                using (var file = File.Create(args[1]))
                using (var stream = new GZipStream(file, CompressionMode.Compress))
                using (save = new BinaryWriter(stream))
                    Run();
            }
            else
            {
                using (var file = File.OpenRead(args[1]))
                using (var stream = new GZipStream(file, CompressionMode.Decompress))
                using (before = new BinaryReader(stream))
                {
                    Run();
                    Check(stream.ReadByte() == -1, "unexpected trailing case");
                }
            }

            Console.WriteLine("PASS packet buffers " + args[0]);
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
    }
}
