using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Steamworks;

namespace DnoCoop.Runtime
{
    public static partial class SteamFriendsBridge
    {
        sealed class Pipe : IDisposable
        {
            internal const int VirtualPort = 103;
            sealed class Link
            {
                internal ulong Identity;
                internal HSteamNetConnection Handle;
                internal bool Connected;
                internal double LostAt;
                internal int Port;
            }
            readonly object gate = new object();
            readonly Dictionary<ulong, Link> links = new Dictionary<ulong, Link>();
            readonly DatagramRelay relay;
            readonly bool host;
            readonly ulong owner;
            readonly string session;
            readonly IPEndPoint gameEndpoint;
            readonly Func<ulong, bool> authorized;
            readonly Stopwatch clock = Stopwatch.StartNew();
            readonly Callback<SteamNetConnectionStatusChangedCallback_t> statusCallback;
            readonly Thread worker;
            HSteamListenSocket listen;
            volatile bool stopping;
            volatile string failure = "";
            internal volatile string Token = "";
            internal volatile bool AllowNew;
            internal volatile string ClientToken = "";
            double nextRetry;
            internal string Error { get { return failure; } }
            internal int LocalPort { get { lock (gate) return links[owner].Port; } }
            internal Pipe(bool host, ulong owner, string session, int gamePort, int capacity, string token, Func<ulong, bool> authorized)
            {
                this.host = host; this.owner = owner; this.session = session; this.authorized = authorized; Token = token;
                relay = new DatagramRelay(host ? capacity - 1 : 1);
                gameEndpoint = host ? new IPEndPoint(IPAddress.Loopback, gamePort) : null;
                statusCallback = Callback<SteamNetConnectionStatusChangedCallback_t>.Create(OnStatus);
                try
                {
                    SteamNetworkingUtils.InitRelayNetworkAccess();
                    if (host)
                    {
                        listen = SteamNetworkingSockets.CreateListenSocketP2P(VirtualPort, 0, null);
                        if (listen.m_HSteamListenSocket == 0) throw new IOException("Steam P2P 监听失败");
                        AllowNew = true;
                    }
                    else
                    {
                        var link = new Link { Identity = owner, Port = relay.Add(owner, null) }; links.Add(owner, link); Connect(link);
                    }
                    worker = new Thread(Pump) { IsBackground = true, Name = "DNO Steam datagrams" }; worker.Start();
                }
                catch { statusCallback.Dispose(); if (listen.m_HSteamListenSocket != 0) SteamNetworkingSockets.CloseListenSocket(listen); relay.Dispose(); throw; }
            }
            void Connect(Link link)
            {
                var id = new SteamNetworkingIdentity(); id.SetSteamID64(link.Identity);
                link.Handle = SteamNetworkingSockets.ConnectP2P(ref id, VirtualPort, 0, null);
                if (link.Handle.m_HSteamNetConnection == 0) throw new IOException("Steam P2P 连接创建失败");
                link.Connected = false; nextRetry = clock.Elapsed.TotalSeconds + 3;
            }
            internal void SetClientEndpoint(int port) { lock (gate) relay.SetDestination(owner, new IPEndPoint(IPAddress.Loopback, port)); }
            internal void CheckMembers()
            {
                // Called on the game's callback/main thread. Do not query lobby APIs in Pump.
                lock (gate)
                {
                    foreach (var link in links.Values.ToArray())
                        if (host && (!authorized(link.Identity) || (!link.Connected && link.LostAt > 0 && clock.Elapsed.TotalSeconds - link.LostAt > 60))) Drop(link, true);
                    if (!host && !stopping && links[owner].Handle.m_HSteamNetConnection == 0 && clock.Elapsed.TotalSeconds >= nextRetry)
                    { if (authorized(owner)) Connect(links[owner]); else failure = "Steam 房主已离开房间"; }
                }
            }
            void OnStatus(SteamNetConnectionStatusChangedCallback_t value)
            {
                try
                {
                    lock (gate)
                    {
                        if (stopping) return;
                        ulong remote = value.m_info.m_identityRemote.GetSteamID64(); Link link;
                        bool owned = links.TryGetValue(remote, out link) && link.Handle == value.m_hConn;
                        if (host && value.m_info.m_hListenSocket == listen && value.m_info.m_eState == ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_Connecting)
                        {
                            bool known = link != null && link.Handle.m_HSteamNetConnection == 0;
                            if ((!AllowNew && !known) || !authorized(remote) || (link != null && !known))
                            { SteamNetworkingSockets.CloseConnection(value.m_hConn, 1001, "Room unavailable", false); return; }
                            if (!known)
                            {
                                try { link = new Link { Identity = remote, Port = relay.Add(remote, gameEndpoint) }; links.Add(remote, link); }
                                catch (InvalidOperationException) { SteamNetworkingSockets.CloseConnection(value.m_hConn, 1001, "Room full", false); return; }
                            }
                            link.Handle = value.m_hConn; owned = true;
                            if (SteamNetworkingSockets.AcceptConnection(value.m_hConn) != EResult.k_EResultOK) { Drop(link, false); return; }
                        }
                        if (!owned) return;
                        if (value.m_info.m_eState == ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_Connected)
                        {
                            link.Connected = true; link.LostAt = 0;
                            if (host)
                            {
                                if (!Wire.Token(Token)) { Drop(link, true); return; }
                                Send(link, Wire.Pack(1, session, Encoding.ASCII.GetBytes(Token)), true);
                            }
                        }
                        else if (value.m_info.m_eState == ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_ClosedByPeer || value.m_info.m_eState == ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_ProblemDetectedLocally) Drop(link, false);
                    }
                }
                catch (Exception e) { failure = "Steam 连接状态错误：" + e.Message; }
            }
            void Drop(Link link, bool remove)
            {
                if (link.Handle.m_HSteamNetConnection != 0) SteamNetworkingSockets.CloseConnection(link.Handle, 1000, "DNO session closed", false);
                link.Handle = new HSteamNetConnection(0); link.Connected = false; link.LostAt = clock.Elapsed.TotalSeconds;
                if (remove) { links.Remove(link.Identity); relay.Remove(link.Identity); }
            }
            static void Send(Link link, byte[] data, bool reliable)
            {
                if (!link.Connected) return;
                var handle = GCHandle.Alloc(data, GCHandleType.Pinned);
                try
                {
                    long number;
                    var result = SteamNetworkingSockets.SendMessageToConnection(link.Handle, handle.AddrOfPinnedObject(), (uint)data.Length,
                        reliable ? Constants.k_nSteamNetworkingSend_ReliableNoNagle : Constants.k_nSteamNetworkingSend_UnreliableNoDelay, out number);
                    // Unreliable loss/back-pressure is handled by the original LiteNetLib layer.
                    if (reliable && result != EResult.k_EResultOK) throw new IOException("Steam handshake send failed: " + result);
                }
                finally { handle.Free(); }
            }
            void Pump()
            {
                var messages = new IntPtr[32];
                try
                {
                    while (!stopping)
                    {
                        lock (gate)
                        {
                            if (stopping) break;
                            foreach (var link in links.Values)
                            {
                                if (!link.Connected) continue;
                                for (int batch = 0; batch < 4; batch++)
                                {
                                    int count = SteamNetworkingSockets.ReceiveMessagesOnConnection(link.Handle, messages, messages.Length);
                                    if (count < 0) break;
                                    for (int i = 0; i < count; i++)
                                    {
                                        try
                                        {
                                            var message = (SteamNetworkingMessage_t)Marshal.PtrToStructure(messages[i], typeof(SteamNetworkingMessage_t));
                                            if (message.m_cbSize <= Wire.Header || message.m_cbSize > Wire.Header + Wire.MaxDatagram) continue;
                                            var bytes = new byte[message.m_cbSize]; Marshal.Copy(message.m_pData, bytes, 0, bytes.Length);
                                            byte kind; var body = Wire.Unpack(bytes, session, out kind); if (body == null) continue;
                                            if (kind == 1)
                                            {
                                                if (host) continue;
                                                string received = Encoding.ASCII.GetString(body);
                                                if (!Wire.Token(received)) { failure = "Steam 房间握手无效"; continue; }
                                                ClientToken = received;
                                            }
                                            else if (host || ClientToken.Length != 0) relay.Deliver(link.Identity, body);
                                        }
                                        finally { SteamNetworkingMessage_t.Release(messages[i]); messages[i] = IntPtr.Zero; }
                                    }
                                    if (count < messages.Length) break;
                                }
                            }
                            relay.Poll((id, data) => { Link link; if (links.TryGetValue(id, out link)) Send(link, Wire.Pack(2, session, data), false); });
                        }
                        Thread.Sleep(2);
                    }
                }
                catch (Exception e) { if (!stopping) failure = "Steam 数据通道错误：" + e.Message; }
                finally { foreach (var message in messages) if (message != IntPtr.Zero) SteamNetworkingMessage_t.Release(message); }
            }
            public void Dispose()
            {
                stopping = true;
                if (worker != null && worker != Thread.CurrentThread) worker.Join();
                lock (gate)
                {
                    statusCallback.Dispose(); foreach (var link in links.Values.ToArray()) Drop(link, true);
                    if (listen.m_HSteamListenSocket != 0) { SteamNetworkingSockets.CloseListenSocket(listen); listen = new HSteamListenSocket(0); }
                    relay.Dispose();
                }
            }
        }
    }
}
