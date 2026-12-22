using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using DnoCoop.Core;
using DnoCoop.Il2Cpp;
using DnoCoop.Transport;

// Binary fixtures only. No native save codec, Unity world or simulation.
static class TestLaunch
{
    static readonly string Root = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, Guid.NewGuid().ToString("N"));
    static readonly byte[] World = new byte[BootstrapWire.ChunkBytes * 70 + 1];
    static readonly byte[] Replica = new byte[BootstrapWire.ChunkBytes * 3];
    static int checks, generation;

    static void Check(bool condition, string label)
    {
        if (!condition) throw new Exception(label);
        ++checks;
        Console.WriteLine("PASS " + label);
    }

    static void Reject<T>(Action action, string label) where T : Exception
    {
        try { action(); }
        catch (T) { Check(true, label); return; }
        throw new Exception("Expected rejection: " + label);
    }

    static int FreePort()
    {
        using (var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp))
        {
            socket.Bind(new IPEndPoint(IPAddress.Loopback, 0));
            return ((IPEndPoint)socket.LocalEndPoint).Port;
        }
    }

    static SessionManifest Identity()
    {
        return new SessionManifest {
            GameHash = new string('A', 64), AdapterHash = new string('B', 64),
            SchemaHash = new string('C', 64), ContentHash = new string('D', 64)
        };
    }

    static void Validate(string path, SessionManifest manifest)
    {
        if (manifest.Map != 12 || manifest.Difficulty != 5 || !File.ReadAllBytes(path).SequenceEqual(World)
            || !File.ReadAllBytes(path + ".replica.json").SequenceEqual(Replica))
            throw new InvalidDataException("Unexpected map or replica");
        manifest.Map = -1; // The validation callback must not mutate the exchange.
    }

    static void Wait(Func<bool> done, Action poll)
    {
        var timer = Stopwatch.StartNew();
        while (!done())
        {
            if (timer.ElapsedMilliseconds > 10000) throw new TimeoutException("TestLaunch condition timeout");
            poll();
            Thread.Sleep(3);
        }
    }

    sealed class Fixture : IDisposable
    {
        public readonly LobbyHandoff[] Handoffs;
        public readonly LaunchSession[] Sessions;
        public readonly string[] Files;
        public readonly uint Epoch;
        public LaunchSession Host { get { return Sessions[0]; } }
        public LaunchSession Guest { get { return Sessions[1]; } }

        public Fixture(int players)
        {
            var rooms = new Room[players];
            Sessions = new LaunchSession[players];
            Handoffs = new LobbyHandoff[players];
            Files = new string[players];
            string dir = Directory.CreateDirectory(Path.Combine(Root, (++generation).ToString())).FullName;
            int port = FreePort();
            try
            {
                for (int i = 0; i < players; ++i)
                {
                    Files[i] = Path.Combine(dir, i + ".binary");
                    rooms[i] = new Room(dir, "Player" + i, new string('A', 64));
                    rooms[i].Configure((map, difficulty) => new LobbySelection {
                        Kind = LobbyEntryKind.Map, Map = map, Difficulty = difficulty, MapContentHash = new string('F', 64)
                    }, s => true);
                    if (i == 0)
                    {
                        rooms[0].HostOnAddress(port, "127.0.0.1");
                        rooms[0].Select(12, 5, 0);
                        Epoch = rooms[0].Selection.Epoch;
                    }
                    else rooms[i].Join("127.0.0.1", port, "");
                }
                Action tick = delegate {
                    foreach (Room room in rooms)
                    {
                        room.Tick();
                        if (!room.Active) throw new Exception(room.Status());
                    }
                };
                // Selection and the first validated roster may arrive in separate polls.
                Wait(() => rooms.All(r => r.Selection != null && r.Status().Contains("Player0")), tick);
                foreach (Room guest in rooms.Skip(1)) guest.SetReady(1, true);
                Wait(() => rooms[0].CanStart, tick);
                rooms[0].Start(1);
                Wait(() => rooms.All(r => r.Started), tick);
                File.WriteAllBytes(Files[0], World);
                File.WriteAllBytes(Files[0] + ".replica.json", Replica);
                rooms[0].HostWorldReady();
                Wait(() => rooms.All(r => r.HandedOff), tick);
                for (int i = 0; i < players; ++i) Handoffs[i] = rooms[i].Detach();
            }
            catch { Dispose(); throw; }
            finally { foreach (Room room in rooms) if (room != null) room.Dispose(); }
        }

        public void Begin(int index, SessionManifest identity = null, Action<string, SessionManifest> validate = null)
        {
            Sessions[index] = new LaunchSession(index == 0, Handoffs[index], identity ?? Identity(), Files[index], validate ?? Validate);
        }

        public void Poll()
        {
            foreach (LaunchSession session in Sessions) session.Poll();
        }

        public void Transfer()
        {
            for (int i = Sessions.Length - 1; i >= 0; --i) Begin(i);
            Wait(() => Sessions.All(s => s.BootstrapReady), Poll);
        }

        public void Dispose()
        {
            foreach (LaunchSession session in Sessions) if (session != null) session.Dispose();
            foreach (LobbyHandoff handoff in Handoffs) if (handoff != null) handoff.Transport.Dispose();
        }
    }

    static void Success(int players)
    {
        using (var f = new Fixture(players))
        {
            f.Begin(0);
            Reject<InvalidOperationException>(() => f.Host.ConfirmLoaded(), "cannot confirm before transfer");
            Reject<InvalidOperationException>(() => f.Host.Detach(), "cannot detach before unanimous load");
            // Simulate the first heartbeat arriving while the guest is still in the lobby.
            var first = f.Handoffs[1];
            Action<Channel, byte[]> buffer = (c, b) => first.Pending.Add(ValueTuple.Create(c, b));
            first.Transport.Received += buffer;
            Wait(() => first.Pending.Count != 0, () => first.Transport.Poll(3));
            first.Transport.Received -= buffer;
            for (int i = 1; i < players; ++i) f.Begin(i);
            Wait(() => f.Sessions.All(s => s.BootstrapReady), f.Poll);
            Check(first.Pending.Count == 0 && f.Sessions.All(s => s.Manifest.Matches(f.Host.Manifest)
                && s.Manifest.Map == 12 && s.Manifest.Difficulty == 5 && s.Manifest.Epoch == f.Epoch),
                players + " players, same epoch, map, difficulty and both content hashes");
            Check(f.Files.Skip(1).All(p => File.ReadAllBytes(p).SequenceEqual(World)
                && File.ReadAllBytes(p + ".replica.json").SequenceEqual(Replica) && File.Exists(p + ".received")),
                "binary world across 71 chunks and exact-multiple replica verified");
            for (int i = 0; i < players - 1; ++i) f.Sessions[i].ConfirmLoaded();
            Reject<InvalidOperationException>(() => f.Host.ConfirmLoaded(), "duplicate confirmation rejected");
            var timer = Stopwatch.StartNew();
            Wait(() => timer.ElapsedMilliseconds > 140, f.Poll);
            Check(f.Sessions.All(s => !s.Synchronized), "missing one guest blocks release");
            f.Sessions[players - 1].ConfirmLoaded();
            Check(!f.Sessions[players - 1].Synchronized, "local guest completion is not host confirmation");
            Wait(() => f.Sessions.All(s => s.Synchronized), f.Poll);
            Check(f.Sessions.All(s => s.TimeState.Version == 1 && s.TimeState.Paused && s.TimeState.LastSpeed == 1),
                "same host-authoritative frozen clock at launch");
            for (int i = 0; i < players; ++i)
            {
                if (!ReferenceEquals(f.Sessions[i].Detach(), f.Handoffs[i])) throw new Exception("Changed handoff");
                f.Sessions[i].Dispose();
            }
            Reject<InvalidOperationException>(() => f.Host.Detach(), "single transfer of ownership");
            bool seen = false;
            first.Transport.Received += (c, bytes) => {
                Packet packet = Protocol.Decode(bytes);
                if (c == Channel.Control && packet.Kind == MessageKind.TimeState && packet.Epoch == f.Epoch
                    && packet.TimeState.Version == 2) seen = true;
            };
            f.Handoffs[0].Transport.Send(Channel.Control, Protocol.Encode(new Packet {
                Kind = MessageKind.TimeState, Epoch = f.Epoch,
                TimeState = new SessionTimeState { Version = 2, Speed = 0, LastSpeed = 1 }
            }));
            Wait(() => seen, () => first.Transport.Poll(3));
            Check(f.Handoffs.All(h => h.Transport.Connected), "original UDP session remains usable after detach");
        }
    }

    static void EarlyState()
    {
        using(var f=new Fixture(2))
        {
            f.Transfer();
            var binding=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
            var type=typeof(LaunchSession);
            var receive=(Action<Channel,byte[]>)Delegate.CreateDelegate(typeof(Action<Channel,byte[]>),
                f.Guest,type.GetMethod("Receive",binding));
            Func<uint,byte[]> sample=epoch=>Protocol.Encode(new Packet{
                Epoch=epoch,Kind=MessageKind.States,
                States=new[]{new StateRecord{Id=42,Version=1,X=2,Y=3,Z=4,RotationW=1,Health=20}}
            },6);
            Reject<InvalidDataException>(()=>receive(Channel.State,sample(f.Epoch)),"no gameplay before local confirmation");
            byte[] deletion=Protocol.Encode(new Packet{Epoch=f.Epoch,Kind=MessageKind.Delete,Id=42,Version=ulong.MaxValue});
            int early=0;
            f.Guest.QueueEarlyWorld=data=>{
                var packet=Protocol.Decode(data,6);
                if(packet.Epoch!=f.Epoch || packet.Kind!=MessageKind.Delete)return false;
                ++early;
                return true;
            };
            Reject<InvalidDataException>(()=>receive(Channel.World,deletion),"no early lifecycle before Ready");
            f.Host.ConfirmLoaded();
            f.Guest.ConfirmLoaded();
            // Shuffle just these two datagrams deterministically after the
            // actual bootstrap exchange. Hold the host before its next poll.
            var ready=type.GetField("ready",binding);
            Wait(()=>(bool)ready.GetValue(f.Guest),f.Poll);
            receive(Channel.State,sample(f.Epoch));
            receive(Channel.World,deletion);
            Check(early==1 && !f.Guest.Synchronized,"early reliable retirement queued without releasing clock");
            Reject<InvalidDataException>(()=>receive(Channel.World,sample(f.Epoch)),"reliable queue rejects misplaced state");
            Check(!f.Guest.Synchronized,"early state cannot release clock");
            Reject<InvalidDataException>(()=>receive(Channel.State,sample(f.Epoch+1)),"reject foreign early state");
            Wait(()=>f.Guest.Synchronized,f.Poll);
            Check(f.Guest.TimeState.Paused,"original reliable clock still required");
        }
    }

    static void Failures()
    {
        using (var f = new Fixture(2))
        {
            f.Begin(0);
            var mismatch = Identity();
            mismatch.AdapterHash = new string('E', 64);
            f.Begin(1, mismatch);
            Reject<InvalidDataException>(() => Wait(() => f.Host.BootstrapReady, f.Poll), "different adapter rejected");
        }
        using (var f = new Fixture(2))
        {
            f.Handoffs[1].Selection.Difficulty = 0;
            f.Begin(0);
            f.Begin(1);
            Reject<InvalidDataException>(() => Wait(() => f.Host.BootstrapReady, f.Poll), "wrong lobby difficulty rejected");
        }
        using (var f = new Fixture(2))
        {
            f.Begin(0);
            f.Begin(1, null, (p, m) => { throw new InvalidDataException("Invalid replica format"); });
            Reject<InvalidDataException>(() => Wait(() => f.Host.BootstrapReady, f.Poll), "native validation failure aborts load");
            Check(!File.Exists(f.Files[1]) && !File.Exists(f.Files[1] + ".received") &&
                !Directory.EnumerateFiles(Path.GetDirectoryName(f.Files[1]), "*.partial-*").Any(),
                "failed staging cleaned without publishing a receipt");
        }
        using (var f = new Fixture(2))
        {
            f.Transfer();
            File.AppendAllText(f.Guest.WorldPath + ".replica.json", "changed");
            Reject<InvalidDataException>(() => f.Guest.ConfirmLoaded(), "replica changed during load");
        }
        using (var f = new Fixture(2))
        {
            f.Transfer();
            f.Handoffs[1].Transport.Send(Channel.Control, Protocol.Encode(new Packet {
                Kind = MessageKind.TimeState, Epoch = f.Epoch,
                TimeState = new SessionTimeState { Version = 1, Speed = 0, LastSpeed = 1 }
            }));
            Reject<InvalidDataException>(() => Wait(() => f.Host.Synchronized, f.Host.Poll), "guest cannot approve launch");
        }
        using (var f = new Fixture(3))
        {
            f.Transfer();
            f.Host.ConfirmLoaded();
            f.Guest.ConfirmLoaded();
            f.Sessions[2].Dispose();
            Reject<IOException>(() => Wait(() => f.Host.Synchronized, f.Host.Poll), "party departure cannot shrink quorum");
        }
        using (var f = new Fixture(2))
        {
            File.WriteAllText(f.Files[1], "existing");
            Reject<IOException>(() => f.Begin(1), "destination must be new");
            Check(File.ReadAllText(f.Files[1]) == "existing", "existing file preserved");
        }
    }

    public static int Main()
    {
        try
        {
            Console.WriteLine("Runtime " + Environment.Version + " UDP loopback, synthetic binary and replica");
            var random = new Random(223);
            random.NextBytes(World);
            random.NextBytes(Replica);
            Success(2);
            Success(6);
            EarlyState();
            Failures();
            Console.WriteLine("Checks passed " + checks);
            return 0;
        }
        catch (Exception ex) { Console.WriteLine(ex); return 1; }
    }
}
