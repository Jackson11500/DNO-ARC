using System;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using DnoCoop.Core;
using DnoCoop.Transport;

static class TestFogUdp
{
    static void Check(bool ok, string label)
    {
        if (!ok) throw new Exception(label);
    }

    static void Pump(UdpTransport host, UdpTransport client, Func<bool> done)
    {
        var clock = Stopwatch.StartNew();
        while (!done() && clock.ElapsedMilliseconds < 8000)
        {
            host.Poll(5);
            client.Poll(5);
            Thread.Sleep(5);
        }
        Check(done(), "Fog loopback timeout");
    }

    static void Run()
    {
        // Two full regions plus a three-cell tail. The second scan swaps
        // raw and packed encodings on the same per-region version histories.
        const int cells = 227;
        var explored = new int[cells];
        var visible = new int[cells];
        var sender = new FogSender(explored, visible);
        explored[0] = 1; visible[111] = 1;
        explored[112] = int.MinValue; visible[223] = int.MaxValue;
        explored[225] = 1; visible[226] = 1;
        var first = sender.Capture(explored, visible, 16);
        explored[0] = -23; visible[111] = 42;
        explored[112] = 0; visible[223] = 1;
        explored[225] = 0; visible[224] = 1;
        var second = sender.Capture(explored, visible, 16);
        Check(first.Count == 3 && second.Count == 3, "two scans");
        var records = new[] {
            first[0], first[1], first[2], first[2],
            second[0], second[1], second[2],
            first[0], first[1], first[2], second[1]
        };
        var lengths = new[] { 56, 924, 29, 29, 924, 56, 29, 56, 924, 29, 56 };
        var apply = new[] { true, true, true, false, true, true, true, false, false, false, false };
        var versions = new FogVersions(cells);
        var gotExplored = new int[cells];
        var gotVisible = new int[cells];
        int port;
        using (var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp))
        {
            socket.Bind(new IPEndPoint(IPAddress.Loopback, 0));
            port = ((IPEndPoint)socket.LocalEndPoint).Port;
        }
        UdpTransport.ConfiguredMaxPlayers = 6;
        UdpTransport.ConfiguredRequireJoinCode = false;
        using (var host = new UdpTransport())
        using (var client = new UdpTransport())
        {
            int received = 0;
            client.Received += (channel, bytes) =>
            {
                int i = received++;
                var packet = Protocol.Decode(bytes, 6);
                Check(channel == Channel.Bootstrap && packet.Kind == MessageKind.Fog &&
                    packet.Epoch == 789 && bytes.Length == lengths[i], "channel, header, length");
                var f = packet.Fog;
                var expected = records[i];
                Check(f.Version == expected.Version && f.Offset == expected.Offset &&
                    f.Explored.SequenceEqual(expected.Explored) && f.Visible.SequenceEqual(expected.Visible),
                    "ordered region and layers");
                bool accepted = versions.Accept(f);
                Check(accepted == apply[i], "region duplicate or stale version");
                if (!accepted) return;
                f.Explored.CopyTo(gotExplored, f.Offset);
                f.Visible.CopyTo(gotVisible, f.Offset);
            };
            host.StartHost("127.0.0.1", port, "123456");
            client.Connect("127.0.0.1", "127.0.0.1", port, "");
            Pump(host, client, () => host.Connected && client.Connected);
            host.Poll(5);
            client.Poll(5);
            foreach (var region in records)
            {
                var p = new Packet { Kind = MessageKind.Fog, Epoch = 789, Fog = region };
                Check(PacketChannels.Expected(p) == Channel.Bootstrap, "fog channel");
                host.Send(PacketChannels.Expected(p), Protocol.Encode(p, 6));
            }
            Pump(host, client, () => received == records.Length);
            Check(gotExplored.SequenceEqual(explored) && gotVisible.SequenceEqual(visible), "final map");
        }
        Console.WriteLine("PASS real loopback UDP Bootstrap fog, ordered packed/raw/tail, 6 updates, 2 duplicates and 3 stale rejected, both layers exact");
    }

    public static void Main()
    {
        try { Run(); }
        catch (Exception e) { Console.WriteLine(e); Environment.ExitCode = 1; }
    }
}
