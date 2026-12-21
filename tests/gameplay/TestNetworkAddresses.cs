using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using DnoCoop.Core;
using DnoCoop.Transport;

class TestNetworkAddresses
{
    static int checks;
    static void Check(bool condition, string label) { if (!condition) throw new Exception(label); checks++; Console.WriteLine("PASS " + label); }
    static IPAddress Ip(string value) { return IPAddress.Parse(value); }
    static void Poll(Action action, Func<bool> done)
    {
        var watch = Stopwatch.StartNew();
        while (!done() && watch.ElapsedMilliseconds < 6000) { action(); Thread.Sleep(5); }
        if (!done()) throw new Exception("Connection timed out");
    }
    static List<IPAddress> LocalAddresses()
    {
        var result = new List<IPAddress>();
        foreach (var adapter in NetworkInterface.GetAllNetworkInterfaces())
            if (adapter.OperationalStatus == OperationalStatus.Up)
                foreach (var item in adapter.GetIPProperties().UnicastAddresses)
                    if (LocalIpv4.Preference(item.Address, false) >= 0 && !result.Contains(item.Address)) result.Add(item.Address);
        return result;
    }
    static int FreePort()
    {
        using (var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp))
        { socket.ExclusiveAddressUse = true; socket.Bind(new IPEndPoint(IPAddress.Any, 0)); return ((IPEndPoint)socket.LocalEndPoint).Port; }
    }
    static IPEndPoint Endpoint(UdpTransport transport)
    {
        // NetManager exposes LocalPort but not the bound address; inspect the actual socket.
        var manager = typeof(UdpTransport).GetField("manager", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(transport);
        for (Type type = manager.GetType(); type != null; type = type.BaseType)
            foreach (var field in type.GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly))
                if (typeof(Socket).IsAssignableFrom(field.FieldType))
                {
                    var socket = field.GetValue(manager) as Socket;
                    if (socket != null && socket.AddressFamily == AddressFamily.InterNetwork) return (IPEndPoint)socket.LocalEndPoint;
                }
        throw new Exception("IPv4 transport socket not found");
    }
    static void Network()
    {
        var addresses = LocalAddresses();
        Check(addresses.Count >= 2, "at least two assigned IPv4 addresses available for multihomed test");
        string preferred = LocalIpv4.DefaultAddress();
        Check(addresses.Any(a => a.ToString() == preferred), "preferred address belongs to this machine: " + preferred);
        int port = FreePort(); UdpTransport.ConfiguredMaxPlayers = 6; UdpTransport.ConfiguredRequireJoinCode = false;
        using (var host = new LobbyConnection(true, new string('A', 64), preferred, "", port, "123456", s => s.Validate(), "Host", true))
        {
            host.Select(new LobbySelection { Revision = 1, Epoch = 1, Kind = LobbyEntryKind.Map, Map = 0 });
            var transport = (UdpTransport)typeof(LobbyConnection).GetField("transport", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(host);
            Check(Endpoint(transport).Address.Equals(IPAddress.Any), "real IP host socket binds all IPv4 interfaces");
            var clients = new List<LobbyConnection>();
            try
            {
                foreach (var address in addresses.Take(5))
                {
                    string expected = NetworkAddressPolicy.ClientBind(preferred, address.ToString());
                    var client = new LobbyConnection(false, new string('A', 64), preferred, address.ToString(), port, "", s => s.Validate(), "Guest" + clients.Count);
                    clients.Add(client);
                    Poll(() => { host.Poll(); foreach (var c in clients) c.Poll(); }, () => clients.All(c => c.State.Validated && c.State.Selection != null));
                    var ct = (UdpTransport)typeof(LobbyConnection).GetField("transport", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(client);
                    Check(Endpoint(ct).Address.ToString() == expected, "client uses target route for " + address + ": " + expected);
                    Check(host.Roster != null && host.Roster.Names.Contains("Guest" + (clients.Count - 1)), "guest appears in host roster through " + address);
                }
                Check(transport.PartyCount == clients.Count, "one room accepts guests through distinct local addresses simultaneously");
                foreach (var client in clients) client.SetReady(true);
                Action pump = () => { host.Poll(); foreach (var c in clients) c.Poll(); };
                Poll(pump, () => host.State.Ready);
                host.Start(); Poll(pump, () => clients.All(c => c.State.Started));
                host.HostWorldReady(); Poll(pump, () => clients.All(c => c.State.HandedOff));
                var transferred = host.Detach();
                try { Check(Object.ReferenceEquals(transferred.Transport, transport) && Endpoint(transport).Address.Equals(IPAddress.Any), "handoff retains same all-interface transport"); }
                finally { transferred.Transport.Dispose(); }
            }
            finally { foreach (var client in clients) client.Dispose(); }
        }
        port = FreePort();
        using (var host = new UdpTransport(true)) using (var client = new UdpTransport())
        {
            host.StartHost("127.0.0.1", port, "123456");
            Check(Endpoint(host).Address.Equals(IPAddress.Loopback), "Steam-style loopback host socket stays isolated");
            client.Connect(preferred, "127.0.0.1", port, "");
            Poll(() => { host.Poll(5); client.Poll(5); }, () => host.PartyCount == 1 && client.Connected);
            Check(Endpoint(client).Address.Equals(IPAddress.Loopback), "loopback destination overrides stale external bind");
            host.RemoveMember(1); Poll(() => { host.Poll(5); client.Poll(5); }, () => !client.Connected && host.PartyCount == 0);
            client.Reconnect(); Poll(() => { host.Poll(5); client.Poll(5); }, () => client.Connected && host.PartyCount == 1);
            Check(client.Connected, "loopback reconnect retains its endpoint");
        }
        Console.WriteLine("Local assigned-interface sockets only; no remote EasyTier peer or game tested.");
    }
    static void Main(string[] args)
    {
        try
        {
            Check(NetworkAddressPolicy.Priority("etgame", "Tunnel", Ip("10.42.20.2"), false) > NetworkAddressPolicy.Priority("WLAN", "Wi-Fi", Ip("192.168.42.7"), true), "ET without gateway outranks Wi-Fi gateway");
            Check(NetworkAddressPolicy.Priority("custom", "EasyTier Adapter", Ip("10.1.1.2"), false) > 100, "EasyTier description recognized");
            Check(NetworkAddressPolicy.Priority("easytier", "", IPAddress.Loopback, false) < 0, "ET label cannot make loopback a public candidate");
            Check(NetworkAddressPolicy.HostBind(Ip("10.42.20.2"), true).Equals(IPAddress.Any), "ET host accepts all local IPv4");
            Check(NetworkAddressPolicy.HostBind(Ip("192.168.42.7"), true).Equals(IPAddress.Any), "ordinary LAN host accepts all local IPv4");
            Check(NetworkAddressPolicy.HostBind(Ip("127.0.0.2"), true).Equals(Ip("127.0.0.2")), "explicit loopback alias preserved");
            Check(NetworkAddressPolicy.HostBind(Ip("10.42.20.2"), false).Equals(Ip("10.42.20.2")), "client socket keeps selected route");
            Check(NetworkAddressPolicy.ClientBind("127.0.0.2", "127.0.0.1") == "127.0.0.2", "loopback source alias preserved");
            Check(NetworkAddressPolicy.ClientBind("10.42.20.2", "127.0.0.1") == "127.0.0.1", "loopback target stays loopback");
            foreach (string invalid in new[] { "", "bad", "::1", "0.0.0.0", "255.255.255.255" })
            { bool rejected = false; try { NetworkAddressPolicy.ClientBind("127.0.0.1", invalid); } catch (ArgumentException) { rejected = true; } Check(rejected, "invalid destination rejected: " + invalid); }
            Check(NetworkAddressPolicy.InSubnet(Ip("10.42.20.2"), Ip("255.255.255.0"), Ip("10.42.20.3")), "ET discovery subnet accepted");
            Check(!NetworkAddressPolicy.InSubnet(Ip("10.42.20.2"), Ip("255.255.255.0"), Ip("10.42.21.3")), "unrelated discovery subnet rejected");
            Check(!NetworkAddressPolicy.InSubnet(Ip("10.42.20.2"), IPAddress.Any, Ip("8.8.8.8")), "empty discovery mask never opens Internet discovery");
            Check(!NetworkAddressPolicy.InSubnet(Ip("10.42.20.2"), Ip("255.255.255.0"), Ip("10.42.20.2")), "discovery rejects self");
            int jit = 0;
            foreach (var type in new[] { typeof(NetworkAddressPolicy) }.Concat(typeof(NetworkAddressPolicy).GetNestedTypes(BindingFlags.NonPublic | BindingFlags.Public)))
                foreach (var method in type.GetMethods(BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                { RuntimeHelpers.PrepareMethod(method.MethodHandle); jit++; }
            Check(jit > 0, jit + " merged address-policy methods JIT");
            if (args.Contains("network")) Network();
            Console.WriteLine("PASS " + checks + " address-policy checks.");
        }
        catch (Exception error) { Console.WriteLine(error); Environment.ExitCode = 1; }
    }
}
