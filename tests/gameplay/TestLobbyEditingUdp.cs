using System;
using System.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Reflection;
using System.Net;
using System.Net.Sockets;
using DnoCoop.Core;
using DnoCoop.Transport;
using DnoCoop.Runtime;
using DnoCoop.GameAdapter;
class TestLobbyEditingUdp
{
    static int checks;
    static void Check(bool b, string n) { if (!b) throw new Exception(n); checks++; }
    static void Pump(Action poll, Func<bool> done) { var w = Stopwatch.StartNew(); while (!done() && w.ElapsedMilliseconds < 10000) { poll(); Thread.Sleep(5); } if (!done()) throw new Exception("UDP timeout"); }
    static UdpTransport Pipe(LobbyConnection c) { return (UdpTransport)typeof(LobbyConnection).GetField("transport", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(c); }
    static void Main() { try { Run(); } catch (Exception e) { Console.WriteLine(e); Environment.ExitCode = 1; } }
    static void Run()
    {
        int port; using (var s = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp)) { s.Bind(new IPEndPoint(IPAddress.Loopback, 0)); port = ((IPEndPoint)s.LocalEndPoint).Port; }
        UdpTransport.ConfiguredMaxPlayers = 6; UdpTransport.ConfiguredRequireJoinCode = false;
        var clients = new List<LobbyConnection>(); var pipes = new List<UdpTransport>();
        int mapCommits = 0, optionCommits = 0;
        using (var host = new LobbyConnection(true, new string('C', 64), "127.0.0.1", "", port, "123456", x => x.Validate(), "房主", true)) try
        {
            host.Select(new LobbySelection { Revision = 1, Epoch = 13056, Kind = LobbyEntryKind.Map, Map = 0 });
            LobbyEditingTransport.Configure(host, (id, difficulty) => {
                if (id < 0 || difficulty > 5) throw new InvalidOperationException("不可用地图");
                var s = host.State.Selection;
                if (s.Map == id && s.Difficulty == difficulty) return;
                var map = new CooperativeMapEntry { Id = id, CampaignAvailable = true, Difficulties = 6,
                    DefaultOptions = Enumerable.Range(0, 6).Select(i => new GameStartOptions()).ToArray(), HasWaves = Enumerable.Repeat(true, 6).ToArray() };
                var retained = LobbyEditingRuntime.OptionsForMap(s, map, difficulty);
                s.Revision++; s.Epoch++; s.Map = id; s.Difficulty = difficulty; s.Options = retained; host.Select(s); mapCommits++;
            }, o => {
                o.ValidatePerks(new Dictionary<int, int> { { 12, 2 }, { 15, 5 } }, 3);
                var s = host.State.Selection; s.Revision++; s.Epoch++; s.Options = o; host.Select(s); optionCommits++;
            });
            for (int i = 0; i < 5; i++) clients.Add(new LobbyConnection(false, new string('C', 64), "127.0.0.1", "127.0.0.1", port, "", x => x.Validate(), "客机" + i));
            Action poll = () => { host.Poll(); foreach (var c in clients) c.Poll(); };
            Pump(poll, () => host.Roster != null && host.Roster.OccupiedMask == 63 && clients.All(c => c.State.Selection != null && c.Roster != null));
            foreach (var c in clients) c.SetReady(true); Pump(poll, () => host.State.Ready);
            LobbyEditingTransport.RequestMap(clients[0], 20, 5);
            Pump(poll, () => clients.All(c => c.State.Selection.Map == 20 && c.State.Selection.Difficulty == 5) && !LobbyEditingTransport.Pending(clients[0]));
            Check(mapCommits == 1 && !host.State.Ready && clients.All(c => !c.State.Ready), "guest map broadcasts to all six and resets readiness");
            var options = clients[1].State.Selection.Options; options.Perks = new[] { 12 }; options.Seed = 12345;
            LobbyEditingTransport.RequestOptions(clients[1], options);
            Pump(poll, () => clients.All(c => c.State.Selection.Options.Perks.SequenceEqual(new[] { 12 })) && !LobbyEditingTransport.Pending(clients[1]));
            Check(optionCommits == 1, "guest perk edit committed by host");
            foreach (var c in clients) c.SetReady(true); Pump(poll, () => host.State.Ready);
            var repeated = host.State.Selection;
            LobbyEditingTransport.RequestMap(clients[4], 20, 5);
            Pump(poll, () => !LobbyEditingTransport.Pending(clients[4]));
            Check(mapCommits == 1 && host.State.Ready && host.State.Selection.Same(repeated) && clients.All(c => c.State.Ready && c.State.Selection.Same(repeated)), "repeated map/difficulty request preserves ready and all settings on six peers");
            Thread.Sleep(120); LobbyEditingTransport.RequestMap(clients[0], 20, 4);
            Pump(poll, () => clients.All(c => c.State.Selection.Difficulty == 4) && !LobbyEditingTransport.Pending(clients[0]));
            Check(mapCommits == 2 && clients.All(c => c.State.Selection.Options.Seed == 12345 && c.State.Selection.Options.Perks.SequenceEqual(new[] { 12 })) && !host.State.Ready,
                "guest difficulty change retains seed and perks while resetting readiness");
            options.Perks = new[] { 12, 15 }; Thread.Sleep(120); LobbyEditingTransport.RequestOptions(clients[1], options);
            Pump(poll, () => !LobbyEditingTransport.Pending(clients[1]));
            Check(optionCommits == 1 && clients[1].Error == "" && LobbyEditingTransport.Status(clients[1]) == LobbyEditWire.Status(5), "overbudget rejected without disconnect");
            var old = host.State.Selection;
            var a = new LobbyEditWire.Message { Kind = LobbyEditWire.Map, Id = 100, Revision = old.Revision, Epoch = old.Epoch, MapId = 21, Difficulty = 1 };
            var b = new LobbyEditWire.Message { Kind = LobbyEditWire.Map, Id = 100, Revision = old.Revision, Epoch = old.Epoch, MapId = 22, Difficulty = 1 };
            Pipe(clients[2]).Send(Channel.Control, LobbyEditWire.Encode(a)); Pipe(clients[3]).Send(Channel.Control, LobbyEditWire.Encode(b));
            Pump(poll, () => host.State.Selection.Revision == old.Revision + 1 && clients.All(c => c.State.Selection.Revision == host.State.Selection.Revision));
            Thread.Sleep(120); poll(); Check(mapCommits == 3 && clients.All(c => c.Error == ""), "concurrent stale request cannot overwrite winner");
            Pipe(clients[2]).Send(Channel.Control, LobbyEditWire.Encode(a));
            Pipe(clients[3]).Send(Channel.Control, LobbyEditWire.Encode(new LobbyEditWire.Message { Kind = LobbyEditWire.Result, Id = 1, Revision = old.Revision, Epoch = old.Epoch, Code = 0 }));
            Thread.Sleep(120); poll(); Check(mapCommits == 3 && host.Error == "", "duplicate and guest forged result do not commit");
            // A new occupant of an authenticated slot must start with a fresh
            // request sequence and cannot inherit the departed member's Ready.
            byte reused = clients[2].Roster.Recipient;
            clients[2].SetReady(true); Pump(poll, () => (host.Roster.ReadyMask & (1 << reused)) != 0);
            clients[2].Dispose(); Pump(poll, () => (host.Roster.OccupiedMask & (1 << reused)) == 0);
            clients[2] = new LobbyConnection(false, new string('C', 64), "127.0.0.1", "127.0.0.1", port, "", x => x.Validate(), "重新加入");
            Pump(poll, () => host.Roster.OccupiedMask == 63 && clients[2].Roster != null && clients[2].State.Selection != null);
            Check(clients[2].Roster.Recipient == reused && !clients[2].State.Ready, "reused slot does not inherit readiness");
            LobbyEditingTransport.RequestMap(clients[2], 23, 0);
            Pump(poll, () => clients.All(c => c.State.Selection.Map == 23) && !LobbyEditingTransport.Pending(clients[2]));
            Check(mapCommits == 4, "reused slot accepts new request sequence one after old sequence one hundred");
            // In-flight client suppresses a second local request.
            var c4 = clients[4]; LobbyEditingTransport.RequestMap(c4, 24, 0); LobbyEditingTransport.RequestMap(c4, 25, 0);
            Pump(poll, () => clients.All(c => c.State.Selection.Map == 24) && !LobbyEditingTransport.Pending(c4));
            Check(mapCommits == 5, "single outstanding request");
            foreach (var c in clients) c.SetReady(true); Pump(poll, () => host.State.Ready); host.Start(); Pump(poll, () => clients.All(c => c.State.Started));
            bool denied = false; try { LobbyEditingTransport.RequestMap(clients[0], 99, 0); } catch (InvalidOperationException) { denied = true; }
            Check(denied, "started lobby rejects local edits");
            host.HostWorldReady(); Pump(poll, () => clients.All(c => c.State.HandedOff));
            pipes.Add(host.Detach().Transport); foreach (var c in clients) pipes.Add(c.Detach().Transport);
            int received = 0; pipes[0].Received += (channel, data) => { if (LobbyEditWire.IsEdit(data)) throw new Exception("late edit leaked to world protocol"); received++; };
            var latest = host.State.Selection;
            pipes[1].Send(Channel.Control, LobbyEditWire.Encode(new LobbyEditWire.Message { Kind = LobbyEditWire.Map, Id = 999, Revision = latest.Revision, Epoch = latest.Epoch, MapId = 99 }));
            pipes[1].Send(Channel.Control, new byte[] { 45, 46, 47, 48, 0, 0, 94 });
            poll = () => { foreach (var p in pipes) p.Poll(5); };
            Pump(poll, () => received == 1); Check(mapCommits == 5, "post-handoff exact edit envelope discarded; other data preserved");
            Console.WriteLine("PASS " + checks + " six-player real UDP lobby editing assertions; validated host commit, stale/duplicate rejection, readiness reset and late handoff isolation.");
        }
        finally { foreach (var p in pipes) p.Dispose(); foreach (var c in clients) c.Dispose(); }
    }
}
