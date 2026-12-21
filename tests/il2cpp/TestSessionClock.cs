using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using DnoCoop.Core;
using DnoCoop.Il2Cpp;
using DnoCoop.Transport;

// Real lobby, binary fixture handoff and UDP control channel. World callbacks
// are recorders, with no independent clock on a guest and no Unity process.
static class TestSessionClock
{
    static int checks;

    static void Check(bool value, string label)
    {
        if (!value) throw new Exception(label);
        Console.WriteLine("PASS " + label);
        ++checks;
    }

    static void Reject<T>(Action action, string label) where T : Exception
    {
        try { action(); }
        catch (T) { Check(true, label); return; }
        throw new Exception("Expected rejection: " + label);
    }

    static void Wait(Func<bool> done, Action poll)
    {
        var timer = Stopwatch.StartNew();
        while (!done())
        {
            if (timer.ElapsedMilliseconds > 10000) throw new TimeoutException("Session clock test timeout");
            poll();
            Thread.Sleep(3);
        }
    }

    sealed class Party : IDisposable
    {
        public readonly LobbyHandoff[] Handoffs;
        public readonly SessionClock[] Clocks;
        public readonly bool[] Allowed;
        public readonly List<SessionTimeState>[] Applied;
        public readonly uint Epoch;
        public int Requests;
        public bool FailResume;
        public SessionClock Host { get { return Clocks[0]; } }
        public SessionClock Guest { get { return Clocks[1]; } }

        public Party(int count)
        {
            var rooms = new Room[count];
            var launches = new LaunchSession[count];
            Handoffs = new LobbyHandoff[count];
            Clocks = new SessionClock[count];
            Allowed = new bool[count];
            Applied = new List<SessionTimeState>[count];
            var root = Directory.CreateDirectory(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                Guid.NewGuid().ToString("N"))).FullName;
            int port;
            using (var socket = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0)))
                port = ((IPEndPoint)socket.Client.LocalEndPoint).Port;
            try
            {
                for (int i = 0; i < count; ++i)
                {
                    var room = rooms[i] = new Room(root, "Clock" + i, new string('A', 64));
                    room.Configure((id, level) => new LobbySelection {
                        Map = id, Difficulty = level, Kind = LobbyEntryKind.Map, MapContentHash = new string('D', 64)
                    }, s => true);
                    if (i == 0)
                    {
                        room.HostOnAddress(port, "127.0.0.1");
                        room.Select(22, 1, 0);
                        Epoch = room.Selection.Epoch;
                    }
                    else room.Join("127.0.0.1", port, "");
                }
                Action tick = () => {
                    foreach (var room in rooms)
                    {
                        room.Tick();
                        if (!room.Active) throw new IOException(room.Status());
                    }
                };
                Wait(() => rooms.All(r => r.Joined && r.Selection != null), tick);
                foreach (var room in rooms.Skip(1)) room.SetReady(1, true);
                Wait(() => rooms[0].CanStart, tick);
                rooms[0].Start(1);
                Wait(() => rooms.All(r => r.Started), tick);
                rooms[0].HostWorldReady();
                Wait(() => rooms.All(r => r.HandedOff), tick);
                var identity = new SessionManifest {
                    GameHash = new string('1', 64), AdapterHash = new string('2', 64),
                    SchemaHash = new string('3', 64), ContentHash = new string('4', 64)
                };
                for (int i = count - 1; i >= 0; --i)
                {
                    var file = Path.Combine(root, "world" + i);
                    if (i == 0)
                    {
                        File.WriteAllText(file, "clock");
                        File.WriteAllText(file + ".replica.json", "{}");
                    }
                    Handoffs[i] = rooms[i].Detach();
                    launches[i] = new LaunchSession(i == 0, Handoffs[i], identity, file, (path, m) => {
                        if (m.Epoch != Epoch || File.ReadAllText(path) != "clock" ||
                            File.ReadAllText(path + ".replica.json") != "{}") throw new InvalidDataException("world");
                    });
                }
                Action pump = () => { foreach (var launch in launches) launch.Poll(); };
                Wait(() => launches.All(l => l.BootstrapReady), pump);
                foreach (var launch in launches) launch.ConfirmLoaded();
                Wait(() => launches.All(l => l.Synchronized), pump);
                for (int i = 0; i < count; ++i)
                {
                    int index = i;
                    var initial = launches[i].TimeState;
                    var handoff = launches[i].Detach();
                    Allowed[i] = true;
                    Applied[i] = new List<SessionTimeState>();
                    Clocks[i] = new SessionClock(handoff, initial, () => Allowed[index], (state, host) => {
                        if (host != (index == 0)) throw new Exception("Wrong simulation role");
                        if (host && !state.Paused && FailResume) throw new IOException("Host adapter failed");
                        Applied[index].Add(state);
                    });
                    handoff.Transport.Received += (channel, bytes) => {
                        var packet = Protocol.Decode(bytes);
                        packet.SourceSlot = 0; // Never trust a caller-supplied source.
                        if (Clocks[index].Receive(channel, packet))
                        {
                            if (index == 0) ++Requests;
                        }
                        else if (packet.Kind != MessageKind.Heartbeat) throw new Exception("Unexpected packet");
                    };
                }
            }
            catch { Dispose(); throw; }
            finally
            {
                foreach (var launch in launches) if (launch != null) launch.Dispose();
                foreach (var room in rooms) if (room != null) room.Dispose();
            }
        }

        public void Poll()
        {
            foreach (var item in Handoffs) item.Transport.Poll(3);
            foreach (var clock in Clocks) clock.Boundary();
        }

        public void Until(ulong version, byte speed, byte last)
        {
            Wait(() => Clocks.All(c => c.State.Version >= version), Poll);
            Check(Clocks.All(c => c.State.Version == version && c.State.Speed == speed &&
                c.State.LastSpeed == last && !c.Frozen), "same state at version " + version + " speed " + speed);
        }

        public void Dispose()
        {
            foreach (var h in Handoffs) if (h != null) h.Transport.Dispose();
        }
    }

    static void Controls()
    {
        using (var f = new Party(6))
        {
            f.Until(1, 0, 1);
            Check(f.Applied.All(a => a.Count == 1 && a[0].Paused), "all adapters enter frozen world");
            Check(f.Guest.Request(SessionTimeAction.Double) && f.Guest.State.Paused, "no local guest prediction");
            Wait(() => f.Requests == 1, () => f.Handoffs[0].Transport.Poll(3));
            Check(f.Host.State.Paused, "receive callback queues until host boundary");
            f.Until(2, 2, 2);
            f.Clocks[5].Request(SessionTimeAction.Pause);
            f.Until(3, 0, 2);
            f.Clocks[4].Request(SessionTimeAction.Resume);
            f.Until(4, 2, 2);
            f.Clocks[3].Request(SessionTimeAction.Quadruple);
            f.Until(5, 4, 4);
            f.Clocks[2].Request(SessionTimeAction.Normal);
            f.Until(6, 1, 1);
            Check(f.Host.Request(SessionTimeAction.Double) && f.Host.State.Speed == 1, "host uses the same FIFO");
            f.Host.Request(SessionTimeAction.Pause);
            f.Host.Request(SessionTimeAction.Resume);
            f.Until(9, 2, 2);
            Check(f.Applied.All(a => a.Count == 9 && a[6].Speed == 2 && a[7].Paused && a[8].Speed == 2),
                "six players preserve every authoritative transition in order");
            f.Allowed[1] = false;
            Check(!f.Guest.Request(SessionTimeAction.Pause), "local movie gate blocks guest request");
            f.Allowed[1] = true;
            f.Allowed[0] = false;
            Check(!f.Host.Request(SessionTimeAction.Normal), "local host gate closes");
            f.Guest.Request(SessionTimeAction.Quadruple);
            Wait(() => f.Requests == 6, () => f.Handoffs[0].Transport.Poll(3));
            f.Allowed[0] = true;
            f.Host.Boundary();
            Check(f.Host.State.Version == 9, "request received during freeze cannot replay after release");
            f.Guest.Request(SessionTimeAction.Pause);
            Wait(() => f.Requests == 7, () => f.Handoffs[0].Transport.Poll(3));
            f.Allowed[0] = false;
            f.Host.Boundary();
            Check(f.Host.State.Version == 9, "gate rechecked at host boundary");
            f.Allowed[0] = true;
            f.Guest.Request(SessionTimeAction.Quadruple);
            f.Until(10, 4, 4);
            Check(f.Applied.All(a => a.Count == 10), "blocked requests consumed without reapplying snapshots");
            f.Host.Request(SessionTimeAction.Normal);
            f.Handoffs[5].Transport.Dispose();
            Wait(() => f.Handoffs[0].Transport.ActiveMask != 63, () => f.Handoffs[0].Transport.Poll(3));
            Reject<IOException>(f.Host.Boundary, "loss of sealed member freezes before pending action");
            f.Host.Freeze();
            Check(f.Host.Frozen && f.Host.State.Paused && f.Host.State.LastSpeed == 4 &&
                !f.Host.Request(SessionTimeAction.Resume) && f.Applied[0].Count == 11,
                "disconnect freezes once without losing prior speed");
        }
    }

    static void Validation()
    {
        using (var f = new Party(2))
        {
            var request = new Packet { Kind = MessageKind.TimeRequest, Epoch = f.Epoch,
                TimeRequest = new SessionTimeRequest { Sequence = 1, Action = SessionTimeAction.Resume } };
            var state = new Packet { Kind = MessageKind.TimeState, Epoch = f.Epoch, TimeState = f.Host.State };
            Reject<InvalidDataException>(() => f.Host.Receive(Channel.Control, state), "guest cannot dictate state");
            Reject<InvalidDataException>(() => f.Guest.Receive(Channel.Control, request), "host cannot submit as guest");
            Reject<InvalidDataException>(() => f.Host.Receive(Channel.State, request), "unreliable request refused");
            Reject<InvalidDataException>(() => f.Guest.Receive(Channel.World, state), "wrong state channel refused");
            request.Epoch++;
            Reject<InvalidDataException>(() => f.Host.Receive(Channel.Control, request), "future epoch refused");
            request.Epoch = f.Epoch - 1;
            Check(f.Host.Receive(Channel.Control, request), "old generation ignored");
            request.Epoch = f.Epoch;
            Reject<InvalidDataException>(() => f.Guest.Request((SessionTimeAction)7), "invalid action");
            Check(!f.Host.Receive(Channel.State, new Packet { Kind = MessageKind.Clock }), "state-channel tick stays separate");
            f.Guest.Request(SessionTimeAction.Resume);
            f.Until(2, 1, 1);
            f.Handoffs[1].Transport.Send(Channel.Control, Protocol.Encode(request));
            Wait(() => f.Requests == 2, f.Poll);
            Check(f.Host.State.Version == 2, "duplicate UDP request has no effect");
            request.TimeRequest = new SessionTimeRequest { Sequence = 3, Action = SessionTimeAction.Normal };
            f.Handoffs[1].Transport.Send(Channel.Control, Protocol.Encode(request));
            Reject<InvalidDataException>(() => Wait(() => false, f.Poll), "per-slot sequence gap rejected");
            f.Guest.Request(SessionTimeAction.Pause);
            f.Until(3, 0, 1);
            Check(f.Guest.Receive(Channel.Control, state), "older snapshot cannot rewind the guest");
            state.TimeState = new SessionTimeState { Version = 3, Speed = 4, LastSpeed = 4 };
            Reject<InvalidDataException>(() => f.Guest.Receive(Channel.Control, state), "conflicting same-version state");
            state.TimeState = new SessionTimeState { Version = 4, Speed = 3, LastSpeed = 3 };
            Reject<InvalidDataException>(() => f.Guest.Receive(Channel.Control, state), "invalid host speed");
            f.Guest.Request(SessionTimeAction.Double);
            f.Until(4, 2, 2);
            f.Handoffs[0].Transport.Dispose();
            Wait(() => !f.Handoffs[1].Transport.Connected, () => f.Handoffs[1].Transport.Poll(3));
            Reject<IOException>(f.Guest.Boundary, "guest freezes if host disconnects");
            Check(f.Guest.Frozen && f.Guest.State.Paused && f.Guest.State.Version == 4 &&
                !f.Guest.Request(SessionTimeAction.Resume), "guest cannot invent a new authoritative version");
        }
    }

    static void Limits()
    {
        using (var f = new Party(2))
        {
            var h = f.Handoffs[0];
            Reject<InvalidDataException>(() => new SessionClock(h,
                new SessionTimeState { Version = 1, Speed = 1, LastSpeed = 1 }, () => true, (s, host) => { }),
                "running world cannot enter via launch clock");
            byte saved = h.LocalSlot;
            h.LocalSlot = 1;
            Reject<InvalidDataException>(() => new SessionClock(h, f.Host.State, () => true, (s, host) => { }),
                "handoff role must match the actual party transport");
            h.LocalSlot = saved;
            for (int i = 0; i < 128; ++i) f.Host.Request(SessionTimeAction.Resume);
            Reject<InvalidDataException>(() => f.Host.Request(SessionTimeAction.Normal), "bounded control backlog");
            f.FailResume = true;
            Reject<IOException>(f.Host.Boundary, "failed native time callback aborts before broadcast");
            Check(f.Host.Frozen && f.Host.State.Paused && f.Guest.State.Paused && f.Guest.State.Version == 1,
                "host failure never releases guest");
        }
    }

    static void Main()
    {
        Console.WriteLine("Runtime " + Environment.Version);
        Controls();
        Validation();
        Limits();
        Console.WriteLine("Checks passed " + checks);
    }
}
