using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using DnoCoop.Core;
using DnoCoop.Transport;
using DnoCoop.GameAdapter;
using Unity.Entities;
using UnityEngine;

namespace DnoCoop.Runtime
{
    public static class PresenceSession
    {
        sealed class State
        {
            public State() { for (int i = 0; i < 6; i++) { Names[i] = ""; Latencies[i] = -1; } }
            internal World World; internal uint Epoch, Sequence, RosterSequence; internal int Frame = -1, Mask;
            internal ulong Token = BitConverter.ToUInt64(Guid.NewGuid().ToByteArray(), 0) | 1;
            internal double NextSample, NextControl, RosterUpdated;
            internal readonly PresenceWire.Ledger Ledger = new PresenceWire.Ledger();
            internal readonly string[] Names = new string[6]; internal readonly int[] Latencies = new int[6];
            internal readonly bool[] Connected = new bool[6]; internal readonly float[][] Coordinates = new float[6][];
            internal readonly byte[] Flags = new byte[6]; internal readonly double[] Updated = new double[6], ProbeSent = new double[6], HelloNext = new double[6];
            internal readonly uint[] ProbeSequence = new uint[6];
            internal readonly ulong[] Tokens = new ulong[6];
            internal uint Next() { if (++Sequence == 0) Sequence = 1; return Sequence; }
            internal void Clear(byte slot) { Ledger.Clear(slot); Tokens[slot] = 0; Names[slot] = ""; Latencies[slot] = -1; Flags[slot] = 0; Updated[slot] = 0; ProbeSequence[slot] = 0; HelloNext[slot] = 0; }
        }
        static readonly ConditionalWeakTable<object, State> states = new ConditionalWeakTable<object, State>();
        static readonly Dictionary<string, MemberInfo> members = new Dictionary<string, MemberInfo>();
        const BindingFlags Binding = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
        static bool warned;
        static object activeSession;
        static object Get(object value, string name)
        {
            string key = value.GetType().FullName + "." + name; MemberInfo member;
            if (!members.TryGetValue(key, out member)) { member = (MemberInfo)value.GetType().GetProperty(name, Binding) ?? value.GetType().GetField(name, Binding); if (member == null) throw new MissingMemberException(key); members.Add(key, member); }
            var property = member as PropertyInfo; return property != null ? property.GetValue(value, null) : ((FieldInfo)member).GetValue(value);
        }
        static bool Flag(object session, string name) { return (bool)Get(session, name); }
        static bool Ready(object session)
        { return Flag(session, "Running") && !Flag(session, "Failed") && !Flag(session, "PeerUnavailable") && !Flag(session, "Recovering") && !Flag(session, "MapTransitionActive") && !Flag(session, "ClosingSession") && !Flag(session, "InCampaignNode") && Get(session, "pendingDisconnect") == null && Get(session, "pendingFailure") == null; }
        static bool Interactive(object session)
        {
            var bridge = Get(session, "bridge") as NetworkWorld;
            return Ready(session) && Flag(session, "AcceptsWorldInput") && !Flag(session, "LocalMenuOpen") && bridge != null &&
                !(bool)bridge.GetType().GetMethod("get_CinematicGameplayFrozen", Binding).Invoke(bridge, null);
        }
        static void Warn(Exception e) { if (!warned) { warned = true; Debug.LogWarning("[DnoCoop presence] " + e); } }
        public static void Boundary(object session, World world)
        {
            try
            {
                var bridge = Get(session, "bridge") as NetworkWorld;
                if (bridge == null || !bridge.OwnsWorld(world)) return;
                activeSession = session; PresencePresentation.SetWorld(world);
                uint epoch = (uint)Get(session, "WorldEpoch"); State s;
                if (!states.TryGetValue(session, out s) || s.World != world || s.Epoch != epoch)
                { states.Remove(session); s = new State { World = world, Epoch = epoch }; states.Add(session, s); }
                if (!Ready(session)) Array.Clear(s.Flags, 0, 6);
            }
            catch (Exception e) { Warn(e); }
        }
        static bool Send(UdpTransport t, bool host, byte slot, Channel channel, byte[] bytes)
        { return host && t.PartyHost ? t.SendTo(slot, channel, bytes) : t.TrySend(channel, bytes); }
        static PresenceWire.Packet Header(State s, byte kind, byte slot, bool broadcast)
        { return new PresenceWire.Packet { Kind = kind, Player = slot, Broadcast = broadcast, Epoch = s.Epoch, Sequence = s.Next(), Token = s.Token }; }
        public static void Tick(object plugin)
        {
            try
            {
                object session = Get(plugin, "networkSession"); State s;
                if (session == null || !states.TryGetValue(session, out s) || s.World == null || !s.World.IsCreated || s.Frame == Time.frameCount) return;
                s.Frame = Time.frameCount;
                if (!Ready(session)) { Array.Clear(s.Flags, 0, 6); return; }
                var transport = (UdpTransport)Get(session, "transport"); bool host = Flag(session, "IsHost"); byte local = (byte)Get(session, "localSlot");
                double now = Time.realtimeSinceStartup; bool interactive = Interactive(session);
                if (interactive) PresencePresentation.Frame();
                if (host)
                {
                    int mask = transport.PartyHost ? transport.ActiveMask : transport.Connected ? 3 : 1;
                    for (byte i = 0; i < 6; i++) { bool connected = (mask & (1 << i)) != 0; if (connected != s.Connected[i]) { s.Clear(i); s.NextControl = 0; } s.Connected[i] = connected; }
                    s.Mask = mask;
                }
                s.Names[local] = PresenceWire.DisplayName(CooperativeMenu.PlayerName);
                if (host) s.Tokens[0] = s.Token;
                if (now >= s.NextControl)
                {
                    s.NextControl = now + 1;
                    if (host)
                    {
                        s.Latencies[0] = 0;
                        for (byte i = 1; i < 6; i++) if (s.Connected[i])
                        {
                            // Keep a probe pending long enough for slow links; no fake LAN ping from Steam loopback.
                            if (s.ProbeSequence[i] != 0 && now - s.ProbeSent[i] < 5) continue;
                            if (now - s.ProbeSent[i] >= 5) s.Latencies[i] = -1;
                            var probe = Header(s, PresenceWire.Probe, i, true); s.ProbeSequence[i] = probe.Sequence; s.ProbeSent[i] = now;
                            Send(transport, true, i, Channel.Control, PresenceWire.Encode(probe));
                        }
                        var roster = Header(s, PresenceWire.Roster, 0, true); roster.Mask = (byte)s.Mask; roster.Names = s.Names; roster.Latencies = s.Latencies; roster.Tokens = s.Tokens;
                        transport.TrySend(Channel.Control, PresenceWire.Encode(roster));
                    }
                    else
                    {
                        var hello = Header(s, PresenceWire.Hello, local, false); hello.Name = s.Names[local];
                        transport.TrySend(Channel.Control, PresenceWire.Encode(hello));
                    }
                }
                if (now < s.NextSample) return; s.NextSample = now + PresenceWire.Interval;
                float[] coordinates = new float[10]; byte flags = 0;
                if (interactive)
                {
                    PresencePresentation.Capture(out coordinates, out flags);
                    if ((bool)plugin.GetType().GetMethod("PointerOverCoopUi", Binding).Invoke(plugin, null)) { flags = (byte)(flags & ~1); coordinates[0] = coordinates[1] = 0; }
                }
                if (!PresenceWire.CoordinatesValid(coordinates, flags, TacticalPresentation.HalfSize())) return;
                var sample = Header(s, PresenceWire.Sample, local, host); sample.Coordinates = coordinates; sample.Flags = flags;
                s.Coordinates[local] = coordinates; s.Flags[local] = flags; s.Updated[local] = now;
                transport.TrySend(Channel.State, PresenceWire.Encode(sample));
            }
            catch (Exception e) { Warn(e); }
        }
        public static bool Receive(object session, Channel channel, byte[] bytes)
        {
            if (!PresenceWire.IsPresence(bytes)) return false;
            try
            {
                State s; PresenceWire.Packet packet;
                if (!states.TryGetValue(session, out s) || !Ready(session) || s.Epoch != (uint)Get(session, "WorldEpoch") || !PresenceWire.Decode(bytes, out packet)) return true;
                bool host = Flag(session, "IsHost"); var transport = (UdpTransport)Get(session, "transport"); byte source = host ? transport.SourceSlot : (byte)0;
                if (!PresenceWire.Source(packet, s.Epoch, source, host) || channel != (packet.Kind == PresenceWire.Sample ? Channel.State : Channel.Control)) return true;
                double now = Time.realtimeSinceStartup;
                if (host && (transport.PartyHost ? (transport.ActiveMask & (1 << source)) == 0 : !transport.Connected)) return true;
                if (packet.Kind == PresenceWire.Sample)
                {
                    if (!s.Ledger.Accept(packet, host, now, TacticalPresentation.HalfSize())) return true;
                    s.Coordinates[packet.Player] = packet.Coordinates; s.Flags[packet.Player] = packet.Flags; s.Updated[packet.Player] = now;
                    if (host) { packet.Broadcast = true; transport.TrySend(Channel.State, PresenceWire.Encode(packet)); }
                }
                else if (packet.Kind == PresenceWire.Hello)
                {
                    if (now < s.HelloNext[source]) return true; s.HelloNext[source] = now + .5;
                    if (s.Tokens[source] != packet.Token) { s.Flags[source] = 0; s.Updated[source] = 0; s.NextControl = 0; }
                    s.Tokens[source] = packet.Token; s.Ledger.Identify(source, packet.Token); s.Names[source] = packet.Name;
                }
                else if (packet.Kind == PresenceWire.Roster)
                {
                    if (packet.Player != 0 || packet.Sequence <= s.RosterSequence) return true; s.RosterSequence = packet.Sequence; s.RosterUpdated = now;
                    for (byte i = 0; i < 6; i++) { bool connected = (packet.Mask & (1 << i)) != 0; if (connected != s.Connected[i] || packet.Tokens[i] != s.Tokens[i]) s.Clear(i); s.Connected[i] = connected; s.Names[i] = packet.Names[i]; s.Latencies[i] = packet.Latencies[i]; s.Tokens[i] = packet.Tokens[i]; s.Ledger.Identify(i, s.Tokens[i]); }
                }
                else if (packet.Kind == PresenceWire.Probe)
                {
                    if (packet.Player != (byte)Get(session, "localSlot")) return true;
                    packet.Kind = PresenceWire.Echo; packet.Broadcast = false; transport.TrySend(Channel.Control, PresenceWire.Encode(packet));
                }
                else if (packet.Kind == PresenceWire.Echo && packet.Token == s.Token && packet.Sequence == s.ProbeSequence[source] && now >= s.ProbeSent[source])
                { s.Latencies[source] = Math.Min(60000, (int)Math.Round((now - s.ProbeSent[source]) * 1000)); s.ProbeSequence[source] = 0; }
            }
            catch (Exception e) { Warn(e); }
            return true;
        }
        public static void Leave(object session, byte slot)
        { State s; if (slot < 6 && states.TryGetValue(session, out s)) { s.Clear(slot); s.Connected[slot] = false; s.NextControl = 0; } }
        public static void Release(object session) { states.Remove(session); if (ReferenceEquals(activeSession, session)) { activeSession = null; PresencePresentation.SetWorld(null); } }
        public static void Overlay(object plugin)
        {
            try
            {
                object session = Get(plugin, "networkSession"); State s;
                if (session == null || !states.TryGetValue(session, out s) || !Interactive(session)) return;
                PresencePresentation.WorldOverlay((byte)Get(session, "localSlot"), s.Names, s.Latencies, s.Connected, s.Coordinates, s.Flags, s.Updated, Time.realtimeSinceStartup);
            }
            catch (Exception e) { Warn(e); }
        }
        public static void Rows(object session)
        {
            try
            {
                State s; if (session == null) return;
                if (!states.TryGetValue(session, out s)) s = new State();
                bool[] connected = (bool[])s.Connected.Clone();
                var transport = (UdpTransport)Get(session, "transport"); bool host = Flag(session, "IsHost"); byte local = (byte)Get(session, "localSlot");
                if (host) { int mask = transport.PartyHost ? transport.ActiveMask : transport.Connected ? 3 : 1; for (int i = 0; i < 6; i++) connected[i] = (mask & (1 << i)) != 0; }
                else if (!transport.Connected || Flag(session, "PeerUnavailable")) { for (int i = 0; i < 6; i++) connected[i] = false; }
                connected[local] = true;
                int[] latencies = s.Latencies;
                if (!host && Time.realtimeSinceStartup - s.RosterUpdated > 5) { latencies = new int[6]; for (int i = 0; i < 6; i++) latencies[i] = -1; latencies[0] = 0; }
                PresencePresentation.SetRoster(s.Names, connected);
                PresencePresentation.PlayerRows((byte)Get(session, "localSlot"), s.Names, latencies, connected);
            }
            catch (Exception e) { Warn(e); }
        }
        public static Rect CardRect(Rect original, object session)
        { State s; if (session != null && states.TryGetValue(session, out s)) PresencePresentation.SetRoster(s.Names, s.Connected); original.height += PresencePresentation.ExtraHeight(); return original; }
    }
}
