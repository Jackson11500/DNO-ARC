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

// Genuine sealed Room transports and p103 packets. Unit capture and display are
// recorded callbacks. This fixture neither simulates combat nor loads Unity.
static class TestUnitMotion
{
    static int checks;
    static void Check(bool ok, string label)
    {
        if (!ok) throw new Exception(label);
        Console.WriteLine("PASS " + label);
        ++checks;
    }

    static void Reject<T>(Action action, string label) where T : Exception
    {
        try { action(); }
        catch (T) { Check(true, label); return; }
        throw new Exception("Expected rejection: " + label);
    }

    static void Wait(Func<bool> ready, Action poll)
    {
        var timer = Stopwatch.StartNew();
        while (!ready())
        {
            if (timer.ElapsedMilliseconds > 10000) throw new TimeoutException("Unit motion wait");
            poll();
            Thread.Sleep(3);
        }
    }

    static StateRecord Sample(ulong id, ulong version = 1, float time = 0)
    {
        return new StateRecord {
            Id = id, Version = version, HostTime = time, X = 4, Y = 1, Z = -15,
            RotationY = 0.6f, RotationW = 0.8f, Health = 80, BarFill = 0.8f, Flags = 5,
            Animation = 2, AnimationTime = 0.1f, AnimationLoop = true, HideInFog = 1
        };
    }

    sealed class World : IUnitMotionWorld
    {
        public bool Owns = true, Fail;
        public int Captures, Reads;
        public readonly Dictionary<ulong, ulong> Generations = new Dictionary<ulong, ulong>();
        public readonly List<StateRecord> Units = new List<StateRecord>();
        public readonly List<StateRecord> Seen = new List<StateRecord>();
        public IEnumerable<StateRecord> CaptureUnits(ActorCaptureSlice slice)
        {
            ++Captures;
            foreach (var unit in Units) if (slice.Contains(unit.Id)) yield return unit;
        }
        public ulong UnitGeneration(ulong id)
        {
            ++Reads;
            ulong generation;
            return Generations.TryGetValue(id, out generation) ? generation : 0;
        }
        public void DisplayUnit(StateRecord state, ulong generation)
        {
            if (!Owns || generation == 0 || Generations[state.Id] != generation)
                throw new Exception("Invalid local binding");
            if (Fail) throw new IOException("Lost presentation binding");
            Seen.Add(state);
        }
    }

    sealed class Party : IDisposable
    {
        public readonly LobbyHandoff[] Handoffs;
        public readonly UnitMotion[] Motions;
        public readonly World[] Worlds;
        public readonly uint Epoch;
        public readonly int[] Packets;
        public int Largest;
        public Packet Dropped;
        public bool DropFirst;
        public UnitMotion Host { get { return Motions[0]; } }
        public UnitMotion Guest { get { return Motions[1]; } }

        public Party(int count)
        {
            var rooms = new Room[count];
            Handoffs = new LobbyHandoff[count];
            Motions = new UnitMotion[count];
            Worlds = new World[count];
            Packets = new int[count];
            int port;
            using (var socket = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0)))
                port = ((IPEndPoint)socket.Client.LocalEndPoint).Port;
            try
            {
                for (int i = 0; i < count; ++i)
                {
                    var room = rooms[i] = new Room(AppDomain.CurrentDomain.BaseDirectory, "Motion" + i, new string('B', 64));
                    room.Configure((id, level) => new LobbySelection {
                        Map = id, Difficulty = level, Kind = LobbyEntryKind.Map, MapContentHash = new string('D', 64)
                    }, s => true);
                    if (i == 0)
                    {
                        room.HostOnAddress(port, "127.0.0.1");
                        room.Select(25, 3, 0);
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
                for (int i = 0; i < count; ++i)
                {
                    int index = i;
                    var handoff = Handoffs[i] = rooms[i].Detach();
                    var world = Worlds[index] = new World();
                    Motions[index] = new UnitMotion(handoff, () => world.Owns, world);
                    handoff.Transport.Received += (channel, bytes) =>
                    {
                        var packet = Protocol.Decode(bytes, 6);
                        if (channel != Channel.State || packet.Kind != MessageKind.States ||
                            packet.Epoch != Epoch || bytes.Length > 1000 || packet.States.Length > 9)
                            throw new Exception("Wrong wire format");
                        Largest = Math.Max(Largest, packet.States.Length);
                        ++Packets[index];
                        if (index == 1 && DropFirst && Dropped == null)
                        {
                            Dropped = packet;
                            return;
                        }
                        if (!Motions[index].Receive(channel, packet)) throw new Exception("Unexpected packet");
                    };
                }
            }
            catch { Dispose(); throw; }
            finally { foreach (var room in rooms) if (room != null) room.Dispose(); }
        }

        public void Register(ulong id)
        {
            for (int i = 0; i < Worlds.Length; ++i)
                Worlds[i].Generations[id] = id + ((ulong)(i + 1) << 32);
        }

        public void Poll()
        {
            foreach (var h in Handoffs) h.Transport.Poll(4);
        }

        public void Guests()
        {
            Poll();
            for (int i = 1; i < Motions.Length; i++) Motions[i].Boundary();
        }

        public Packet Packet(params StateRecord[] states)
        {
            return Protocol.Decode(Protocol.Encode(new Packet {
                Kind = MessageKind.States, Epoch = Epoch, States = states
            }, 6), 6);
        }

        public void Dispose()
        {
            foreach (var h in Handoffs) if (h != null) h.Transport.Dispose();
        }
    }

    static void SixPlayers()
    {
        using (var f = new Party(6))
        {
            var host = f.Worlds[0];
            for (ulong id = 1; id <= 19; id++)
            {
                f.Register(id);
                host.Units.Add(Sample(id, 900));
            }
            f.Host.Boundary(0);
            Wait(() => f.Packets.Skip(1).All(n => n == 3), f.Poll);
            Check(f.Largest == 9 && f.Worlds.Skip(1).All(w => w.Reads == 0 && w.Seen.Count == 0),
                "five clients receive p103 9+9+1 packets, no ECS access in receive");
            f.Guests();
            Check(f.Worlds.Skip(1).All(w => w.Captures == 0 && w.Seen.Count == 19 &&
                w.Seen.All(s => s.Equals(Sample(s.Id)))) && host.Seen.Count == 0,
                "five distinct replica generations, complete state preserved, only host assigns version");
            f.Host.Boundary(.05);
            Check(host.Captures == 1, "capture frequency bounded independently of render frame rate");
            var changed = Sample(1, 0, .11f);
            changed.X = 8;
            changed.RotationY = 0;
            changed.RotationW = 1;
            changed.Health = 30;
            changed.BarFill = .3f;
            host.Units[0] = changed;
            f.Host.Boundary(.11);
            Wait(() => f.Worlds.Skip(1).All(w => w.Seen.Count == 20), f.Guests);
            changed.Version = 2;
            Check(f.Worlds.Skip(1).All(w => w.Seen.Last().Equals(changed)), "position, quaternion, damage and bar on all five guests");
            Check(f.Packets.Skip(1).All(n => n == 4), "unchanged samples suppressed within refresh period");
            f.Handoffs[1].Transport.Send(Channel.State, Protocol.Encode(f.Packet(Sample(1, 3)), 6));
            Reject<InvalidDataException>(() => Wait(() => false, f.Poll), "real UDP guest cannot publish state to the host");
            Check(host.Seen.Count == 0, "guest packet never reaches authority callback");
        }
    }

    static void LossAndBinding()
    {
        using (var f = new Party(2))
        {
            const ulong id = 0x10000002aUL;
            var host = f.Worlds[0];
            var guest = f.Worlds[1];
            f.Register(id);
            host.Units.Add(Sample(id));
            f.DropFirst = true;
            f.Host.Boundary(0);
            Wait(() => f.Dropped != null, f.Guests);
            Check(guest.Seen.Count == 0, "intentionally dropped first UDP state after decoding");
            f.Host.Boundary(1.1);
            Wait(() => guest.Seen.Count > 0, f.Guests);
            Check(guest.Seen.Single().Equals(Sample(id, 2)), "unchanged absolute refresh repairs loss even while paused");
            f.Guest.Receive(Channel.State, f.Dropped);
            f.Guest.Receive(Channel.State, f.Packet(Sample(id, 2)));
            f.Guest.Boundary();
            Check(guest.Seen.Count == 1, "late and duplicate versions discarded");
            var newest = f.Packet(Sample(id, 5, 2));
            f.Guest.Receive(Channel.State, newest);
            newest.States[0].Health = 0;
            f.Guest.Receive(Channel.State, f.Packet(Sample(id, 4, 1)));
            f.Guest.Receive(Channel.State, f.Packet(Sample(id, 6, 1)));
            f.Guest.Boundary();
            Check(guest.Seen.Count == 2 && guest.Seen.Last().Equals(Sample(id, 5, 2)),
                "per-unit latest queue tolerates gaps, rejects clock regression, owns a value copy");
            var unknown = f.Packet(Sample(7, 6, 3));
            f.Guest.Receive(Channel.State, unknown);
            f.Guest.Boundary();
            Check(guest.Seen.Count == 2, "unknown network ID cannot create or move a local entity");
            f.Register(7);
            f.Guest.Receive(Channel.State, f.Packet(Sample(7, 7, 4)));
            f.Guest.Boundary();
            Check(guest.Seen.Last().Id == 7 && guest.Seen.Count == 3, "independent binding appears only on later valid sample");
            f.Guest.Receive(Channel.State, f.Packet(Sample(id, 8, 5), Sample(7, 8, 5)));
            guest.Generations[id] += 1UL << 32;
            guest.Generations.Remove(7);
            f.Guest.Boundary();
            f.Register(id);
            f.Register(7);
            f.Guest.Receive(Channel.State, f.Packet(Sample(id, 9, 6), Sample(7, 9, 6)));
            f.Guest.Boundary();
            Check(guest.Seen.Count == 3, "recycled local handle and retired IDs remain sealed");
            host.Generations[id]++;
            Reject<InvalidDataException>(() => f.Host.Boundary(2.2), "host must allocate a fresh ID for a new generation");
            Check(f.Host.Frozen, "authority mapping failure closes motion");
        }
    }

    static void Failures()
    {
        using (var f = new Party(2))
        {
            f.Register(1);
            var packet = f.Packet(Sample(1));
            Check(!f.Guest.Receive(Channel.Control, new Packet { Kind = MessageKind.TimeState }),
                "unrelated control traffic passed through");
            Reject<InvalidDataException>(() => f.Guest.Receive(Channel.World, packet), "wrong channel");
            packet.Epoch++;
            Reject<InvalidDataException>(() => f.Guest.Receive(Channel.State, packet), "future epoch");
            packet.Epoch = f.Epoch - 1;
            Check(f.Guest.Receive(Channel.State, packet), "old epoch ignored");
            packet.Epoch = f.Epoch;
            packet.States = new StateRecord[10];
            Reject<InvalidDataException>(() => f.Guest.Receive(Channel.State, packet), "overlong state packet");
            var invalid = Sample(1);
            invalid.Health = float.NaN;
            Reject<InvalidDataException>(() => f.Packet(invalid), "p103 rejects nonfinite health");
            invalid = Sample(1);
            invalid.RotationW = 33;
            Reject<InvalidDataException>(() => f.Packet(invalid), "p103 rejects invalid quaternion");
            f.Guest.Receive(Channel.State, f.Packet(Sample(1)));
            f.Worlds[1].Owns = false;
            Reject<InvalidOperationException>(f.Guest.Boundary, "world ownership loss aborts queued display");
            f.Worlds[1].Owns = true;
            f.Guest.Receive(Channel.State, f.Packet(Sample(1, 2)));
            f.Guest.Boundary();
            Check(f.Guest.Frozen && f.Worlds[1].Seen.Count == 0, "freeze is terminal");
            f.Worlds[0].Units.Add(Sample(1));
            f.Worlds[0].Units.Add(Sample(1));
            Reject<InvalidDataException>(() => f.Host.Boundary(0), "duplicate host capture rejected");
        }
        using (var f = new Party(2))
        {
            f.Register(1);
            f.Guest.Receive(Channel.State, f.Packet(Sample(1)));
            f.Worlds[1].Fail = true;
            Reject<IOException>(f.Guest.Boundary, "presentation failure propagated");
            Check(f.Guest.Frozen, "display cannot continue after a presentation fault");
            f.Handoffs[0].Transport.Disconnect();
            Reject<IOException>(f.Host.Boundary, "disconnected transport cannot capture");
            Check(f.Host.Frozen && f.Worlds[0].Captures == 0, "disconnected host freezes before ECS callbacks");
        }
    }

    static void Budget()
    {
        using (var f = new Party(2))
        {
            var host = f.Worlds[0];
            for (ulong id = 1; id <= 580; ++id)
            {
                f.Register(id);
                host.Units.Add(Sample(id));
            }
            f.Host.Boundary(0);
            Check(f.Host.PendingCount == 4, "large load bounded to 64 nine-record datagrams per boundary");
            f.Host.Boundary(0);
            Check(f.Host.PendingCount == 4, "same instant cannot replenish the send budget");
            host.Generations.Remove(580);
            host.Units.RemoveAt(579);
            f.Host.Boundary(.002);
            Check(f.Host.PendingCount == 0, "credit replenished, retired queued identity skipped");
            Wait(() => f.Worlds[1].Seen.Any(s => s.Id == 579), f.Guests);
            Check(f.Worlds[1].Seen.All(s => s.Id != 580), "retired identity not presented from the delayed batch");
            var moving = Sample(1, 0, .11f);
            moving.X = 50;
            host.Units[0] = moving;
            for (int frame = 1; frame <= 12; ++frame)
            {
                f.Host.Boundary(.002 + frame * .01);
                f.Guests();
            }
            Wait(() => f.Worlds[1].Seen.Any(s => s.Id == 1 && s.X == 50), f.Guests);
            Check(host.Captures > 3 && f.Host.PendingCount == 0, "large-world capture slices eventually update a moving actor");
            Reject<InvalidOperationException>(() => f.Host.Boundary(.05), "a regressing host capture clock cannot send older samples");
        }
    }

    static void PauseOrdering()
    {
        using(var f=new Party(2))
        {
            f.Register(1);
            f.Register(2);
            var source=f.Worlds[0];
            var view=f.Worlds[1];
            var host=new UnitMotion(f.Handoffs[0],()=>true,source,s=>true);
            var guest=new UnitMotion(f.Handoffs[1],()=>true,view,s=>true);
            var old=f.Packet(Sample(1,2,1));
            guest.Receive(Channel.State,old);
            Check(guest.PendingCount==1 && view.Seen.Count==0,"pre-pause state still queued");
            source.Units.Add(Sample(1,0,2));
            source.Units.Add(Sample(2,0,2));
            ulong revision;
            host.CapturePause(out revision);
            var snapshot=host.CapturePause(out revision);
            Check(revision==3 && snapshot.Length==2 && snapshot.All(s=>s.Version==3),"single revision for all stopped actors");
            var bad=new[]{snapshot[0],Sample(2,2,2)};
            Reject<InvalidDataException>(()=>guest.DisplayPause(bad,revision),"mixed versions refused before display");
            Check(view.Seen.Count==0 && guest.PendingCount==1,"malformed pause applies no prefix");
            guest.DisplayPause(snapshot,revision);
            Check(guest.PendingCount==0 && view.Seen.Count==2,"full pause discards pre-pause backlog");
            guest.Receive(Channel.State,old);
            guest.Receive(Channel.State,f.Packet(Sample(1,3,2)));
            guest.Boundary();
            Check(view.Seen.Count==2,"delayed samples at or before pause cannot overwrite the final frame");
            Reject<InvalidDataException>(()=>guest.DisplayPause(snapshot,revision),"no second application of same pause");
            guest.Receive(Channel.State,f.Packet(Sample(1,4,3)));
            guest.Boundary();
            Check(view.Seen.Count==3 && view.Seen.Last().Version==4,"newer motion accepted after resume");
            Reject<InvalidDataException>(()=>guest.DisplayPause(new[]{Sample(1,5,1)},5),
                "higher revision cannot roll back host time");
        }
    }

    static void Main()
    {
        Console.WriteLine("Runtime " + Environment.Version);
        SixPlayers();
        LossAndBinding();
        Failures();
        Budget();
        PauseOrdering();
        Console.WriteLine("Checks passed " + checks);
    }
}
