using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace DnoCoop.Transport
{
    // Merged into Transport; no game/Steam API or persistent settings.
    public static class NetworkAddressPolicy
    {
        sealed class AddressEntry
        {
            public IPAddress Address, Mask;
            public int Priority;
        }

        public static int Priority(string name, string description, IPAddress address, bool gateway)
        {
            int priority = LocalIpv4.Preference(address, gateway);
            if (priority < 0) return priority;
            string adapter = ((name ?? "") + " " + (description ?? "")).ToLowerInvariant();
            if (adapter.Contains("easytier") || adapter.Contains("etgame")) priority += 100;
            return priority;
        }

        static List<AddressEntry> Addresses()
        {
            var result = new List<AddressEntry>();
            foreach (NetworkInterface adapter in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (adapter.OperationalStatus != OperationalStatus.Up || adapter.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                IPInterfaceProperties properties;
                try { properties = adapter.GetIPProperties(); }
                catch (NetworkInformationException) { continue; }
                bool gateway = false;
                foreach (GatewayIPAddressInformation item in properties.GatewayAddresses)
                    if (item.Address.AddressFamily == AddressFamily.InterNetwork && !item.Address.Equals(IPAddress.Any)) gateway = true;
                foreach (UnicastIPAddressInformation item in properties.UnicastAddresses)
                {
                    int priority = Priority(adapter.Name, adapter.Description, item.Address, gateway);
                    if (priority < 0) continue;
                    result.Add(new AddressEntry { Address = item.Address, Mask = item.IPv4Mask, Priority = priority });
                }
            }
            result.Sort(delegate(AddressEntry a, AddressEntry b) {
                int priority = b.Priority.CompareTo(a.Priority);
                return priority != 0 ? priority : StringComparer.Ordinal.Compare(a.Address.ToString(), b.Address.ToString());
            });
            return result;
        }

        public static string DefaultAddress()
        {
            foreach (AddressEntry item in Addresses())
            {
                try { LocalIpv4.CheckBind(item.Address, 0); return item.Address.ToString(); }
                catch (IOException) { }
            }
            return IPAddress.Loopback.ToString();
        }

        public static IPAddress HostBind(IPAddress requested, bool host)
        {
            // Steam carrier and isolated loopback sessions must never be exposed on LAN.
            return host && !IPAddress.IsLoopback(requested) ? IPAddress.Any : requested;
        }

        public static string ClientBind(string requested, string destination)
        {
            IPAddress remote, local;
            if (!IPAddress.TryParse(destination, out remote) || remote.AddressFamily != AddressFamily.InterNetwork ||
                remote.Equals(IPAddress.Any) || remote.Equals(IPAddress.Broadcast))
                throw new ArgumentException("房主地址必须是有效的 IPv4 地址。");
            if (IPAddress.IsLoopback(remote))
                return IPAddress.TryParse(requested, out local) && IPAddress.IsLoopback(local) ? local.ToString() : IPAddress.Loopback.ToString();
            // UDP Connect selects a route without sending a datagram. The real transport
            // still creates its own socket and preserves its original remote endpoint.
            using (var probe = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp))
            {
                try
                {
                    probe.Connect(new IPEndPoint(remote, 9));
                    var endpoint = probe.LocalEndPoint as IPEndPoint;
                    if (endpoint == null || endpoint.Address.Equals(IPAddress.Any) || IPAddress.IsLoopback(endpoint.Address))
                        throw new IOException("系统未找到通往房主的 IPv4 网卡，请检查 EasyTier 或局域网连接。");
                    return endpoint.Address.ToString();
                }
                catch (SocketException e) { throw new IOException("无法选择通往房主的网卡，请检查 EasyTier 或局域网路由。", e); }
            }
        }

        public static bool InSubnet(IPAddress local, IPAddress mask, IPAddress remote)
        {
            if (local == null || mask == null || remote == null || local.AddressFamily != AddressFamily.InterNetwork ||
                mask.AddressFamily != AddressFamily.InterNetwork || remote.AddressFamily != AddressFamily.InterNetwork ||
                IPAddress.IsLoopback(remote) || remote.Equals(IPAddress.Any) || remote.Equals(local)) return false;
            byte[] a = local.GetAddressBytes(), b = remote.GetAddressBytes(), m = mask.GetAddressBytes();
            // No usable mask must not make every Internet address a discovery peer.
            if ((m[0] | m[1] | m[2] | m[3]) == 0) return false;
            for (int i = 0; i < 4; i++) if ((a[i] & m[i]) != (b[i] & m[i])) return false;
            return true;
        }

        public static bool DiscoveryPeer(IPAddress remote)
        {
            var entries = Addresses();
            foreach (AddressEntry item in entries) if (item.Address.Equals(remote)) return false;
            foreach (AddressEntry item in entries) if (InSubnet(item.Address, item.Mask, remote)) return true;
            return false;
        }

        public static string DescribeRoom(string preferred, string port)
        {
            IPAddress address;
            if (!IPAddress.TryParse(preferred, out address) || IPAddress.IsLoopback(address)) return "本地监听 UDP：" + preferred + ":" + port;
            string text = "监听所有本机 IPv4，UDP 端口：" + port + "\n优先分享地址：" + preferred;
            foreach (AddressEntry item in Addresses())
                if (!item.Address.Equals(address)) text += "\n其他可用地址：" + item.Address;
            return text;
        }
    }
}
