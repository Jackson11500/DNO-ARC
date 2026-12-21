using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace DnoCoop.Runtime
{
    public static partial class SteamFriendsBridge
    {
        // Steam carries complete LiteNetLib datagrams, not decoded game messages.
        // Reliability/channels/party barriers therefore have exactly one implementation.
        public static class Wire
        {
            public const int MaxDatagram = 1400;
            public const int Header = 21;
            public static byte[] Pack(byte kind, string session, byte[] payload)
            {
                Guid nonce;
                if ((kind != 1 && kind != 2) || !Guid.TryParseExact(session, "N", out nonce) ||
                    payload == null || payload.Length == 0 || payload.Length > MaxDatagram) throw new InvalidDataException("Invalid Steam envelope");
                byte[] result = new byte[Header + payload.Length];
                result[0] = 68; result[1] = 78; result[2] = 83; result[3] = 1; result[4] = kind;
                Buffer.BlockCopy(nonce.ToByteArray(), 0, result, 5, 16);
                Buffer.BlockCopy(payload, 0, result, Header, payload.Length); return result;
            }
            public static byte[] Unpack(byte[] message, string session, out byte kind)
            {
                kind = 0; Guid nonce;
                if (message == null || message.Length <= Header || message.Length > Header + MaxDatagram ||
                    message[0] != 68 || message[1] != 78 || message[2] != 83 || message[3] != 1 ||
                    (message[4] != 1 && message[4] != 2) || !Guid.TryParseExact(session, "N", out nonce)) return null;
                var expected = nonce.ToByteArray(); for (int i = 0; i < 16; i++) if (message[i + 5] != expected[i]) return null;
                kind = message[4]; byte[] body = new byte[message.Length - Header]; Buffer.BlockCopy(message, Header, body, 0, body.Length); return body;
            }
            public static bool Token(string value)
            {
                return value != null && ((value.Length == 6 && value.All(c => c >= '0' && c <= '9')) ||
                    (value.Length == 64 && value.All(Uri.IsHexDigit)));
            }
            public static ulong JoinArgument(string text)
            {
                if (String.IsNullOrWhiteSpace(text) || text.Length > 2048) return 0;
                string[] words = text.Split(" \t\r\n\"".ToCharArray(), StringSplitOptions.RemoveEmptyEntries);
                ulong found = 0;
                for (int i = 0; i < words.Length; i++) if (words[i] == "+connect_lobby")
                {
                    ulong id; if (found != 0 || ++i >= words.Length || !UInt64.TryParse(words[i], NumberStyles.None, CultureInfo.InvariantCulture, out id) || id == 0) return 0;
                    found = id;
                }
                return found;
            }
        }

        // Connected loopback sockets pin the local endpoint: arbitrary LAN traffic
        // can never enter this carrier. One socket per Steam identity preserves slots.
        public sealed class DatagramRelay : IDisposable
        {
            sealed class Peer
            {
                internal Socket Socket;
                internal IPEndPoint Destination;
            }
            readonly Dictionary<ulong, Peer> peers = new Dictionary<ulong, Peer>();
            readonly int capacity;
            readonly byte[] buffer = new byte[Wire.MaxDatagram + 1];
            readonly object sync = new object();
            bool disposed;
            public DatagramRelay(int capacity) { if (capacity < 1 || capacity > 5) throw new ArgumentOutOfRangeException("capacity"); this.capacity = capacity; }
            public int Add(ulong peer, IPEndPoint destination)
            {
                lock (sync)
                {
                    if (disposed) throw new ObjectDisposedException("DatagramRelay");
                    if (peer == 0 || peers.ContainsKey(peer) || peers.Count >= capacity) throw new InvalidOperationException("Duplicate identity or room full");
                    var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
                    try
                    {
                        socket.ExclusiveAddressUse = true; socket.Blocking = false;
                        socket.ReceiveBufferSize = 262144; socket.SendBufferSize = 262144;
                        socket.Bind(new IPEndPoint(IPAddress.Loopback, 0));
                        var p = new Peer { Socket = socket }; peers.Add(peer, p);
                        if (destination != null) SetDestination(peer, destination);
                        return ((IPEndPoint)socket.LocalEndPoint).Port;
                    }
                    catch { peers.Remove(peer); socket.Dispose(); throw; }
                }
            }
            public void SetDestination(ulong peer, IPEndPoint endpoint)
            {
                if (endpoint == null || !endpoint.Address.Equals(IPAddress.Loopback) || endpoint.Port == 0) throw new ArgumentException("Loopback endpoint required");
                lock (sync)
                {
                    Peer p = peers[peer];
                    if (p.Destination != null && !p.Destination.Equals(endpoint)) throw new InvalidOperationException("Local endpoint changed");
                    p.Socket.Connect(endpoint); p.Destination = endpoint;
                }
            }
            public void Deliver(ulong peer, byte[] bytes)
            {
                if (bytes == null || bytes.Length == 0 || bytes.Length > Wire.MaxDatagram) throw new InvalidDataException("Datagram too large");
                lock (sync)
                {
                    Peer p; if (disposed || !peers.TryGetValue(peer, out p) || p.Destination == null) return;
                    try { p.Socket.Send(bytes); } catch (SocketException e) { if (!Transient(e)) throw; }
                }
            }
            static bool Transient(SocketException e) { return e.SocketErrorCode == SocketError.WouldBlock || e.SocketErrorCode == SocketError.NoBufferSpaceAvailable || e.SocketErrorCode == SocketError.ConnectionReset || e.SocketErrorCode == SocketError.ConnectionRefused; }
            public int Poll(Action<ulong, byte[]> send)
            {
                int count = 0;
                lock (sync)
                {
                    if (disposed) return 0;
                    foreach (var item in peers)
                    {
                        if (item.Value.Destination == null) continue;
                        for (int n = 0; n < 128; n++)
                        {
                            int length;
                            try { length = item.Value.Socket.Receive(buffer); }
                            catch (SocketException e) { if (e.SocketErrorCode == SocketError.MessageSize) continue; if (Transient(e)) break; throw; }
                            if (length < 1 || length > Wire.MaxDatagram) continue;
                            var data = new byte[length]; Buffer.BlockCopy(buffer, 0, data, 0, length); send(item.Key, data); count++;
                        }
                    }
                }
                return count;
            }
            public void Remove(ulong peer) { lock (sync) { Peer p; if (peers.TryGetValue(peer, out p)) { peers.Remove(peer); p.Socket.Dispose(); } } }
            public void Dispose() { lock (sync) { disposed = true; foreach (var p in peers.Values) p.Socket.Dispose(); peers.Clear(); } }
        }
    }
}
