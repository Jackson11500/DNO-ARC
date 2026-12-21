// Transport stress only: exercise both message encoders on a shared reliable
// channel without invoking or altering the live game's phase/permission rules.
using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Collections.Generic;
using System.Threading;
using System.Diagnostics;
using System.Security.Cryptography;
using DnoCoop.Core;
using DnoCoop.Transport;

static class TestMixedBuffersUdp
{
    const string ExpectedHash = "B3C376C6C617DE69B4FC972BC7C0B00ED6F40F8168B47DA43E0BD0C55301DB22";
    static void Must(bool x, string message = "mixed transport mismatch")
    {
        if (!x)
            throw new InvalidDataException(message);
    }

    static void Poll(UdpTransport host, UdpTransport client, Func<bool> complete)
    {
        var sw = Stopwatch.StartNew();
        while (!complete() && sw.ElapsedMilliseconds < 10000)
        {
            host.Poll(5);
            client.Poll(5);
            Thread.Sleep(2);
        }

        Must(complete(), "loopback timeout");
    }

    static void Run()
    {
        int port;
        using (var sock = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp))
        {
            sock.Bind(new IPEndPoint(IPAddress.Loopback, 0));
            port = ((IPEndPoint)sock.LocalEndPoint).Port;
        }

        UdpTransport.ConfiguredMaxPlayers = 6;
        UdpTransport.ConfiguredRequireJoinCode = false;
        var files = new[]
        {
            new byte[880 * 121 + 1],
            new byte[880 * 133 + 879]
        };
        var got = new[]
        {
            new MemoryStream(),
            new MemoryStream()
        };
        var random = new Random(679697);
        foreach (var f in files)
            random.NextBytes(f);
        var outputs = new List<byte[]>();
        var saved = new List<byte[]>();
        var recv = new List<byte[]>();
        var grid = new List<FogRecord>();
        for (int fi = 0; fi < 2; fi++)
        {
            int offset = 0;
            while (offset < files[fi].Length)
            {
                int n = Math.Min(880, files[fi].Length - offset);
                var temp = new byte[n];
                Array.Copy(files[fi], offset, temp, 0, n);
                var b = new BootstrapPacket
                {
                    Kind = BootstrapMessage.Chunk,
                    Epoch = 77,
                    Data = temp,
                    Offset = offset,
                    File = (byte)fi
                };
                var bytes = BootstrapWire.Encode(b);
                saved.Add((byte[])bytes.Clone());
                outputs.Add(bytes);
                Array.Clear(temp, 0, n);
                offset += n;
                int cells = grid.Count % 3 == 2 ? 3 : 112;
                var region = new FogRecord
                {
                    TotalCells = 227,
                    Offset = (grid.Count % 3) * 112,
                    Version = (ulong)grid.Count + 1,
                    Explored = new int[cells],
                    Visible = new int[cells]
                };
                for (int j = 0; j < cells; j++)
                {
                    region.Explored[j] = random.Next(0, 2);
                    region.Visible[j] = random.Next(0, 2);
                }

                if (grid.Count % 3 == 1)
                    region.Visible[111] = int.MinValue;
                grid.Add(region);
                bytes = Protocol.Encode(new Packet { Kind = MessageKind.Fog, Fog = region, Epoch = 77 }, 6);
                outputs.Add(bytes);
                saved.Add((byte[])bytes.Clone());
            }
        }

        Must(outputs.Count == 512 && outputs.Distinct().Count() == 512, "send buffer ownership");
        using (var host = new UdpTransport())
        using (var client = new UdpTransport())
        {
            client.Received += (channel, data) =>
            {
                Must(channel == Channel.Bootstrap);
                recv.Add(data);
            };
            host.StartHost("127.0.0.1", port, "123456");
            client.Connect("127.0.0.1", "127.0.0.1", port, "");
            Poll(host, client, () => host.Connected && client.Connected);
            host.Poll(5);
            client.Poll(5);
            for (int i = 0; i < outputs.Count; i++)
            {
                Must(outputs[i].SequenceEqual(saved[i]));
                host.Send(Channel.Bootstrap, outputs[i]);
                if ((i + 1) % 64 == 0 || i == outputs.Count - 1)
                    Poll(host, client, () => recv.Count >= i + 1);
            }

            for (int j = 0; j < 8; j++)
            {
                host.Poll(5);
                client.Poll(5);
                Thread.Sleep(2);
            }
        }

        Must(recv.Count == outputs.Count && recv.Distinct().Count() == outputs.Count);
        var versions = new FogVersions(227);
        using (var hash = SHA256.Create())
        {
            for (int i = 0; i < recv.Count; i++)
            {
                var bytes = recv[i];
                Must(bytes.SequenceEqual(saved[i]) && outputs[i].SequenceEqual(saved[i]), "retained data at " + i);
                hash.TransformBlock(bytes, 0, bytes.Length, null, 0);
                if ((i & 1) == 0)
                {
                    Must(BootstrapWire.IsBootstrap(bytes));
                    var b = BootstrapWire.Decode(bytes);
                    Must(b.Epoch == 77 && b.Kind == BootstrapMessage.Chunk);
                    Must(b.File < got.Length, "file index");
                    var stream = got[b.File];
                    Must(b.Offset == stream.Length);
                    stream.Write(b.Data, 0, b.Data.Length);
                }
                else
                {
                    Must(!BootstrapWire.IsBootstrap(bytes));
                    var p = Protocol.Decode(bytes, 6);
                    var r = p.Fog;
                    var expected = grid[i / 2];
                    Must(p.Epoch == 77 && p.Kind == MessageKind.Fog && versions.Accept(r) && !versions.Accept(r));
                    Must(r.Offset == expected.Offset && r.Version == expected.Version && expected.Explored.SequenceEqual(r.Explored) && expected.Visible.SequenceEqual(r.Visible));
                }
            }

            for (int j = 0; j < 2; j++)
                Must(files[j].SequenceEqual(got[j].ToArray()));
            hash.TransformFinalBlock(new byte[0], 0, 0);
            Must(BitConverter.ToString(hash.Hash).Replace("-", "") == ExpectedHash, "unexpected mixed wire SHA256");
            Console.WriteLine("PASS loopback UDP, 256 chunks and 256 interleaved fog regions in order, retained until disconnect, two files exact. SHA256=" + BitConverter.ToString(hash.Hash).Replace("-", ""));
        }
    }

    static int Main()
    {
        try
        {
            Run();
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
    }
}
