using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Collections.Generic;
using DnoCoop.Core;
using DnoCoop.Transport;
using Bridge = DnoCoop.Runtime.SteamFriendsBridge;

class TestSteam
{
    static int checks;
    static void Check(bool ok, string label) { if (!ok) throw new Exception(label); checks++; }
    static void Reject(Action action, string label) { bool reject = false; try { action(); } catch (ArgumentException) { reject = true; } catch (InvalidOperationException) { reject = true; } catch (InvalidDataException) { reject = true; } Check(reject, label); }
    static void Main(string[] args)
    {
        AppDomain.CurrentDomain.AssemblyResolve += (s, e) => { foreach (var dir in args.Take(2)) { string path = Path.Combine(dir, new AssemblyName(e.Name).Name + ".dll"); if (File.Exists(path)) return Assembly.LoadFrom(path); } return null; };
        try { Run(args); } catch (Exception e) { Console.WriteLine(e); Environment.ExitCode = 1; }
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Run(string[] args)
    {
        string session = Guid.NewGuid().ToString("N"); byte kind;
        var bytes = Enumerable.Range(0, 1200).Select(i => (byte)i).ToArray();
        var frame = Bridge.Wire.Pack(2, session, bytes);
        Check(Bridge.Wire.Unpack(frame, session, out kind).SequenceEqual(bytes) && kind == 2, "MTU datagram round trip");
        Check(Bridge.Wire.Unpack(frame, Guid.NewGuid().ToString("N"), out kind) == null, "Old session rejected");
        for (int i = 0; i < 5; i++) { var bad = (byte[])frame.Clone(); bad[i] = 0; Check(Bridge.Wire.Unpack(bad, session, out kind) == null, "Invalid header rejected"); }
        Check(Bridge.Wire.Unpack(new byte[21], session, out kind) == null, "Empty body rejected");
        Reject(() => Bridge.Wire.Pack(2, session, new byte[1401]), "Oversize frame rejected");
        Check(Bridge.Wire.Token("001234") && Bridge.Wire.Token(new string('a', 64)) && !Bridge.Wire.Token("12x456") && !Bridge.Wire.Token("1234567"), "Private join credentials validated");
        Check(Bridge.Wire.JoinArgument("-x +connect_lobby 109775241000001234") == 109775241000001234UL, "Cold start argument");
        Check(Bridge.Wire.JoinArgument("+connect_lobby 1 +connect_lobby 2") == 0 && Bridge.Wire.JoinArgument("+connect_lobby -1") == 0 && Bridge.Wire.JoinArgument("+connect_lobby") == 0, "Ambiguous/invalid requests rejected");
        // Disabled mod must not initialize callbacks or require Steam/native runtime.
        Environment.SetEnvironmentVariable("DNO_COOP_ENABLED", "0"); Bridge.Tick(null); Check(!Bridge.Active(), "Disabled mod remains inert");
        int jit = 0, unity = 0;
        var types = new List<Type> { typeof(Bridge) };
        for (int i = 0; i < types.Count; i++) types.AddRange(types[i].GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic));
        foreach (var type in types)
            foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly).Cast<MethodBase>().Concat(type.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static)))
                if (!method.ContainsGenericParameters)
                    try { RuntimeHelpers.PrepareMethod(method.MethodHandle); jit++; }
                    catch (System.Security.SecurityException e) { if (!e.Message.Contains("ECall")) throw; Console.WriteLine("UNITY RUNTIME REQUIRED: " + method); unity++; }
        Console.WriteLine("PASS " + checks + " Steam wire/lifecycle assertions; " + jit + " merged methods JIT; " + unity + " require Unity runtime.");
        if (args.Contains("network")) { RelayBoundary(); SixPlayerCarrier(session); }
    }
    static Socket LocalSocket() { var s = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp); s.Bind(new IPEndPoint(IPAddress.Loopback, 0)); s.ReceiveTimeout = 1000; return s; }
    static int Port(Socket s) { return ((IPEndPoint)s.LocalEndPoint).Port; }
    static void RelayBoundary()
    {
        using (var source = LocalSocket()) using (var stranger = LocalSocket()) using (var relay = new Bridge.DatagramRelay(1))
        {
            int port = relay.Add(7, new IPEndPoint(IPAddress.Loopback, Port(source)));
            Reject(() => relay.Add(8, null), "Capacity enforced");
            Reject(() => relay.SetDestination(7, new IPEndPoint(IPAddress.Loopback, Port(stranger))), "Endpoint cannot change");
            Reject(() => relay.SetDestination(7, new IPEndPoint(IPAddress.Parse("192.0.2.1"), 10)), "Non-loopback endpoint rejected");
            var endpoint = new IPEndPoint(IPAddress.Loopback, port);
            stranger.SendTo(new byte[] { 9 }, endpoint); source.SendTo(new byte[4000], endpoint); source.SendTo(new byte[] { 3, 4 }, endpoint);
            int received = 0; var clock = Stopwatch.StartNew();
            while (received == 0 && clock.ElapsedMilliseconds < 1000) { relay.Poll((id, data) => { Check(id == 7 && data.SequenceEqual(new byte[] { 3, 4 }), "Only pinned source and valid datagram accepted"); received++; }); Thread.Sleep(2); }
            Check(received == 1, "Oversize packet did not kill carrier");
            relay.Deliver(7, new byte[] { 5, 6 }); byte[] result = new byte[8]; Check(source.Receive(result) == 2 && result[0] == 5, "Inbound datagram delivered");
            relay.Remove(7); relay.Add(8, null); Check(true, "Slot removed and reused");
        }
        Console.WriteLine("PASS carrier endpoint isolation, oversize recovery, capacity and cleanup.");
    }
    static UdpTransport Transport(LobbyConnection lobby) { return (UdpTransport)typeof(LobbyConnection).GetField("transport", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(lobby); }
    static int Port(UdpTransport transport) { var manager = typeof(UdpTransport).GetField("manager", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(transport); return (int)manager.GetType().GetProperty("LocalPort").GetValue(manager, null); }
    static void SixPlayerCarrier(string session)
    {
        int hostPort; using (var s = LocalSocket()) hostPort = Port(s);
        UdpTransport.ConfiguredMaxPlayers = 6; UdpTransport.ConfiguredRequireJoinCode = true;
        var clients = new List<LobbyConnection>(); var relays = new List<Bridge.DatagramRelay>(); var detached = new List<UdpTransport>();
        using (var relay = new Bridge.DatagramRelay(5))
        using (var host = new LobbyConnection(true, new string('A', 64), "127.0.0.1", "", hostPort, "123456", s => s.Validate(), "Host", true))
        {
            try
            {
                host.Select(new LobbySelection { Revision = 1, Epoch = 1, Kind = LobbyEntryKind.Map, Map = 0 });
                for (ulong id = 1; id <= 5; id++)
                {
                    relay.Add(id, new IPEndPoint(IPAddress.Loopback, hostPort));
                    var clientRelay = new Bridge.DatagramRelay(1); relays.Add(clientRelay); int port = clientRelay.Add(100, null);
                    var client = new LobbyConnection(false, new string('A', 64), "127.0.0.1", "127.0.0.1", port, "123456", s => s.Validate(), "Guest " + id); clients.Add(client);
                    clientRelay.SetDestination(100, new IPEndPoint(IPAddress.Loopback, Port(Transport(client))));
                }
                int packets = 0, lost = 0; var delayed = new List<Action>();
                Action<Bridge.DatagramRelay, ulong, byte[]> link = (destination, id, data) => {
                    var frame = Bridge.Wire.Pack(2, session, data); byte kind; var body = Bridge.Wire.Unpack(frame, session, out kind);
                    if (++packets % 17 == 0) { lost++; return; }
                    if (packets % 7 == 0) { delayed.Add(() => destination.Deliver(id, body)); return; }
                    destination.Deliver(id, body);
                };
                Action route = () => {
                    var old = delayed.ToArray(); delayed.Clear();
                    relay.Poll((id, data) => link(relays[(int)id - 1], 100, data));
                    for (int i = 0; i < relays.Count; i++) { ulong id = (ulong)i + 1; relays[i].Poll((_, data) => link(relay, id, data)); }
                    foreach (var action in old.Reverse()) action();
                };
                Action pollLobby = () => { host.Poll(); foreach (var c in clients) c.Poll(); if (host.Error.Length > 0 || clients.Any(c => c.Error.Length > 0)) throw new Exception(host.Error + " / " + String.Join(" / ", clients.Select(c => c.Error))); };
                Pump(route, pollLobby, () => host.Roster != null && host.Roster.OccupiedMask == 63 && clients.All(c => c.Roster != null && c.Roster.OccupiedMask == 63 && c.State.Selection != null && c.State.Validated), "Six seats over carrier");
                Check(clients.Select(c => c.Roster.Recipient).Distinct().Count() == 5 && !host.CanJoin, "Unique slots and room full");
                foreach (var c in clients) c.SetReady(true);
                Pump(route, pollLobby, () => host.State.Ready && host.Roster.ReadyMask == 63, "Ready barrier");
                host.Start(); Pump(route, pollLobby, () => clients.All(c => c.State.Started), "Start barrier");
                host.HostWorldReady(); Pump(route, pollLobby, () => clients.All(c => c.State.HandedOff), "Handoff barrier");
                detached.Add(host.Detach().Transport); foreach (var c in clients) detached.Add(c.Detach().Transport);
                var counts = new int[5];
                for (int i = 0; i < 5; i++) { int slot = i; detached[i + 1].Received += (channel, data) => { Check(channel == Channel.World && BitConverter.ToInt32(data, 0) == counts[slot], "Reliable world stream remains ordered"); counts[slot]++; }; }
                for (int n = 0; n < 100; n++) { var packet = new byte[990]; Buffer.BlockCopy(BitConverter.GetBytes(n), 0, packet, 0, 4); detached[0].Send(Channel.World, packet); }
                Pump(route, () => { foreach (var t in detached) t.Poll(5); }, () => counts.All(n => n == 100), "Reliable stream after handoff");
                Check(lost > 0, "Loss actually injected");
                Console.WriteLine("PASS six-player carrier: roster/ready/start/handoff, 500 ordered 990-byte packets with " + lost + " datagrams dropped and reordering. This does not exercise Steam services.");
            }
            finally { foreach (var t in detached) t.Dispose(); foreach (var c in clients) c.Dispose(); foreach (var r in relays) r.Dispose(); }
        }
    }
    static void Pump(Action route, Action poll, Func<bool> done, string label)
    {
        var clock = Stopwatch.StartNew(); while (!done() && clock.ElapsedMilliseconds < 15000) { route(); poll(); Thread.Sleep(3); }
        Check(done(), "Timed out: " + label);
    }
}
