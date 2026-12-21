using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using DnoCoop.Core;
using DnoCoop.Transport;

// Read-only guest for p103's selection-only partition. No Unity initialization,
// native catalog, Ready, selection edits, session handoff or player config.
static class ProbeLocalRoom
{
    const string Local = "127.0.0.1";
    const string Name = "DNO-Loopback-Probe";
    static readonly MethodInfo CloseOnError = typeof(LobbyEditingTransport).GetMethod(
        "CloseGuestOnReceiveError", new[] { typeof(LobbyConnection) });

    static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidDataException(message);
    }

    // Same order as Doorstop.Entrypoint.Fingerprint. Hash exactly the private
    // DLL copies that this process loads, plus both original game files.
    static string Fingerprint(string root)
    {
        var entry = Assembly.LoadFrom(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "DnoCoop.Il2Cpp.dll"));
        var roomType = entry.GetType("DnoCoop.Il2Cpp.Room", true);
        var configure = roomType.GetMethod("ConfigureSelectionOnly", new[] { typeof(Func<int, int, LobbySelection>) });
        var method = roomType.GetMethod("WireFingerprint", BindingFlags.Instance | BindingFlags.NonPublic,
            null, Type.EmptyTypes, null);
        var canStart = roomType.GetProperty("CanStart");
        Require(configure != null && configure.ReturnType == typeof(void) && !configure.IsStatic &&
            method != null && method.ReturnType == typeof(string) && canStart != null &&
            canStart.PropertyType == typeof(bool) && canStart.CanRead && CloseOnError != null &&
            CloseOnError.IsStatic && CloseOnError.ReturnType == typeof(void),
            "Installed lobby does not provide the selection-only contract");
        var files = new[] {
            Path.Combine(root, "GameAssembly.dll"),
            Path.Combine(root, @"Diplomacy is Not an Option_Data\il2cpp_data\Metadata\global-metadata.dat"),
            entry.Location, typeof(LobbyWire).Assembly.Location,
            typeof(LobbyConnection).Assembly.Location, typeof(LiteNetLib.NetManager).Assembly.Location
        };
        using (var sha = SHA256.Create())
        {
            var bytes = new List<byte>();
            foreach (string file in files)
                using (var input = File.OpenRead(file)) bytes.AddRange(sha.ComputeHash(input));
            string build = BitConverter.ToString(sha.ComputeHash(bytes.ToArray())).Replace("-", "");
            string selected = BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(
                build + "|DnoCoop.Il2Cpp.SelectionOnly/1"))).Replace("-", "");
            // Compare against the installed Room implementation without opening
            // a socket. A missing native catalog can never resolve a map here.
            using (var room = (IDisposable)Activator.CreateInstance(roomType, root, Name, build))
            {
                Func<int, int, LobbySelection> unavailable = (map, difficulty) => null;
                configure.Invoke(room, new object[] { unavailable });
                Require(selected == (string)method.Invoke(room, null) && !(bool)canStart.GetValue(room, null),
                    "Installed selection-only protocol differs from the probe");
            }
            // Check the actual wire format before any mode can create a socket.
            // Assembly versions are diagnostic only. Hello still authenticates
            // the full fingerprint, including the installed entry assembly.
            var hello = LobbyWire.Encode(new LobbyPacket {
                Kind = LobbyMessage.Hello, BuildHash = selected, PlayerName = Name
            });
            Require(hello.Length >= 7 && BitConverter.ToUInt32(hello, 0) == 827084356u &&
                BitConverter.ToUInt16(hello, 4) == 103 && LobbyWire.Decode(hello).BuildHash == selected,
                "Unsupported installed lobby wire format");
            Console.WriteLine("entry={0} protocol=p103 mode=SelectionOnly/1", entry.GetName().Version);
            return selected;
        }
    }

    // Structural checks only. The actual map is explicitly reported as
    // unverified. Never echo the remote hash into a local catalog resolver.
    static void Inspect(LobbySelection s)
    {
        Require(s != null, "No selection");
        s.Validate();
        Require(s.Kind == LobbyEntryKind.Map && !s.Rejoin && s.MapContentHash != new string('0', 64)
            && s.Options.Sandbox == null, "Not a preview endless map");
    }

    static string Describe(LobbySelection s)
    {
        Inspect(s);
        return string.Format(CultureInfo.InvariantCulture,
            "selection revision={0} epoch={1} map={2} difficultyIndex={3} seed={4} endlessHealth={5} perks=[{6}] mapContentHash={7} catalogVerified=false confirmed=false",
            s.Revision, s.Epoch, s.Map, s.Difficulty, s.Options.Seed, s.Options.EndlessHealth,
            string.Join(",", s.Options.Perks), s.MapContentHash);
    }

    static bool Joined(LobbyPacket roster)
    {
        if (roster == null || roster.Recipient == 0 || roster.Recipient >= roster.Names.Length ||
            (roster.OccupiedMask & (1 << roster.Recipient)) == 0 ||
            roster.Names[roster.Recipient] != Name) return false;
        Require((roster.ReadyMask & (1 << roster.Recipient)) == 0, "Probe unexpectedly marked ready");
        return true;
    }

    static void CheckState(LobbyState state)
    {
        Require(!state.Ready && !state.Started && !state.HandedOff, "Unexpected guest session transition");
    }

    // In-process wire round trip only. No LobbyConnection or UDP endpoint.
    static int SelfTest(string hash)
    {
        var state = new LobbyState(false, hash);
        state.Receive(LobbyWire.Decode(LobbyWire.Encode(new LobbyPacket {
            Kind = LobbyMessage.Hello, BuildHash = hash, PlayerName = "Fixture"
        })));
        var sample = new LobbySelection {
            Kind = LobbyEntryKind.Map, Map = 25, Difficulty = 5, Epoch = 1234, Revision = 1,
            Options = new GameStartOptions { Seed = 987, EndlessHealth = EndlessHealthRule.Growing },
            MapContentHash = new string('D', 64)
        };
        var packet = LobbyWire.Decode(LobbyWire.Encode(new LobbyPacket {
            Kind = LobbyMessage.Selection, Selection = sample
        }));
        Inspect(packet.Selection);
        state.Receive(packet);
        CheckState(state);
        Require(state.Validated && state.Selection.Same(sample), "Selection round trip failed");
        var roster = new LobbyPacket { Kind = LobbyMessage.Roster, Names = new[] { "Fixture", Name, "", "", "", "" },
            Recipient = 1, OccupiedMask = 3 };
        Require(Joined(LobbyWire.Decode(LobbyWire.Encode(roster))), "Roster round trip failed");
        Require(Describe(state.Selection).Contains("difficultyIndex=5 seed=987 endlessHealth=Growing"),
            "Selection output differs");
        Console.WriteLine("PASS offline selection-only fingerprint, Hello, roster and map parameters. No sockets opened.");
        return 0;
    }

    // Run the observer against a synthetic lobby with the supplied build.
    // Bind a fresh localhost-only port, unrelated to any actual game.
    static int Loopback(string hash)
    {
        int port;
        using(var socket=new System.Net.Sockets.UdpClient(
            new System.Net.IPEndPoint(System.Net.IPAddress.Loopback,0)))
            port=((System.Net.IPEndPoint)socket.Client.LocalEndPoint).Port;
        string token=JoinCode.Generate();
        using(var host=new LobbyConnection(true,hash,Local,"",port,token,Inspect,"Local fixture",true))
        {
            var map=new LobbySelection {Kind=LobbyEntryKind.Map,Map=-119,Difficulty=5,
                Epoch=42,Revision=1,MapContentHash=new string('E',64),
                Options=new GameStartOptions {Seed=381,EndlessHealth=EndlessHealthRule.Fixed}};
            host.Select(map);
            bool changed=false;
            Action<LobbySelection> poll=(seen)=>{
                host.Poll();
                Require(string.IsNullOrEmpty(host.Error) && !host.State.Started,"Fixture host failed");
                if(seen!=null && !changed)
                {
                    Require(seen.Same(map),"Observed incorrect initial selection");
                    var next=map.Freeze();
                    next.Revision++;next.Epoch++;next.Options.Seed=382;
                    host.Select(next);changed=true;
                }
            };
            Require(Run(hash,port,3,token,poll)==0 && changed,"Loopback observer stopped");
            var until=Stopwatch.StartNew();
            while(host.Connected && until.ElapsedMilliseconds<3000){host.Poll();Thread.Sleep(10);}
            Require(!host.Connected && !host.State.Started,"Guest did not leave cleanly");
        }
        Console.WriteLine("PASS synthetic localhost: joined, received two revisions, left unconfirmed");
        return 0;
    }

    static int Run(string hash, int port, int seconds, string code, Action<LobbySelection> poll=null)
    {
        Require(port >= 1 && port <= 65535 && seconds >= 1 && seconds <= 300, "Invalid port or duration");
        Require(code != null && (code == "" || JoinCode.IsValid(code)), "Join code must be empty or six digits");
        Console.WriteLine("connecting udp={0}:{1} guest={2} mode=selection-only observeSeconds={3}", Local, port, Name, seconds);
        var clock = Stopwatch.StartNew();
        bool connected = false, validated = false, joined = false;
        uint revision = 0;
        int rosterVersion = -1;
        using (var c = new LobbyConnection(false, hash, Local, Local, port, code, Inspect, Name))
        {
            CloseOnError.Invoke(null, new object[] { c });
            while (clock.Elapsed.TotalSeconds < seconds)
            {
                if(poll!=null)poll(c.State.Selection);
                c.Poll();
                if (!string.IsNullOrEmpty(c.Error)) throw new IOException(c.Error);
                CheckState(c.State);
                if (c.Connected && !connected) { connected = true; Console.WriteLine("transport connected"); }
                if (c.Connected && c.State.Validated)
                {
                    if (!validated) { validated = true; Console.WriteLine("Hello matched selection-only fingerprint"); }
                    var roster = c.Roster;
                    if (Joined(roster))
                    {
                        joined = true;
                        if (rosterVersion != c.RosterVersion)
                        {
                            rosterVersion = c.RosterVersion;
                            Console.WriteLine("roster slot={0} occupiedMask={1} readyMask={2} confirmed=false",
                                roster.Recipient, roster.OccupiedMask, roster.ReadyMask);
                        }
                        var s = c.State.Selection;
                        if (s != null && s.Revision != revision)
                        {
                            Console.WriteLine(Describe(s));
                            revision = s.Revision;
                        }
                    }
                }
                Thread.Sleep(15);
            }
        }
        Console.WriteLine("left connected={0} validated={1} joined={2} lastRevision={3} confirmed=false",
            connected, validated, joined, revision);
        if (!joined) throw new TimeoutException("Timed out waiting for verified guest roster");
        if(poll!=null) Require(revision==2,"Second revision missing");
        if (revision == 0) throw new TimeoutException("Joined, but no host map was received");
        return 0;
    }

    static int Main(string[] args)
    {
        try
        {
            Require(args.Length == 2 || args.Length == 4, "Use ProbeLocalRoom.ps1");
            string hash = Fingerprint(args[0]);
            if (args.Length == 2 && args[1] == "loopback") return Loopback(hash);
            if (args.Length == 2 && args[1] == "offline") return SelfTest(hash);
            Require(args.Length == 4 && args[1] == "observe", "Unsupported mode");
            return Run(hash, int.Parse(args[2], CultureInfo.InvariantCulture),
                int.Parse(args[3], CultureInfo.InvariantCulture), Console.ReadLine());
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("Probe failed: {0}: {1}", ex.GetType().Name, ex.Message);
            return 1;
        }
    }
}
