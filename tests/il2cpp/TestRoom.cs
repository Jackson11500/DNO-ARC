using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using System.Threading;
using DnoCoop.Il2Cpp;
using DnoCoop.Core;
using DnoCoop.Transport;

// Compile with Room.cs, Core, Transport and LiteNetLib. No Unity process or game directory.
namespace Doorstop
{
    internal static class Entrypoint
    {
        internal static void Log(string message) { throw new Exception("Unexpected native access: "+message); }
    }
}

static class TestRoom
{
    const string Loopback = "127.0.0.1";
    static readonly string Fingerprint = new string('A', 64);
    static int checks;

    static void Check(bool ok, string detail)
    {
        if (!ok) throw new Exception(detail);
        Console.WriteLine("PASS " + detail);
        ++checks;
    }

    static void Reject(Action action, string detail)
    {
        try { action(); }
        catch (InvalidDataException) { Check(true, detail); return; }
        throw new Exception("Expected validation failure for " + detail);
    }

    static int Bind(int port)
    {
        using (var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp))
        {
            socket.ExclusiveAddressUse = true;
            socket.Bind(new IPEndPoint(IPAddress.Loopback, port));
            return ((IPEndPoint)socket.LocalEndPoint).Port;
        }
    }

    static void Wait(Func<bool> done, params Room[] rooms)
    {
        var elapsed = Stopwatch.StartNew();
        while (!done())
        {
            if (elapsed.ElapsedMilliseconds > 8000)
            {
                foreach (Room room in rooms) Console.Error.WriteLine(room.Status());
                throw new TimeoutException("Lobby did not reach expected state");
            }
            foreach (Room room in rooms) room.Tick();
            Thread.Sleep(5);
        }
    }

    static void FillRoom(Room host, Room guest, string root, int port)
    {
        var players = new Room[7];
        players[0] = host;
        players[1] = guest;
        try
        {
            for (int i = 2; i < players.Length; ++i)
            {
                players[i] = new Room(root, "玩家" + (i + 1), Fingerprint);
                players[i].Join(Loopback, port, "");
                int slot = i;
                var connected = new Room[slot + 1];
                Array.Copy(players, connected, connected.Length);
                Wait(() => slot == 6 ? !players[slot].Active : players[slot].Status().Contains((slot + 1) + "/6"), connected);
            }
            Wait(() => guest.Status().Contains("玩家6"), players);
            Check(host.Status().Contains("6/6") && guest.Status().Contains("6/6")
                && !guest.Status().Contains("玩家7"), "six players synchronized, seventh refused");
        }
        finally
        {
            for (int i = 2; i < players.Length; ++i)
                if (players[i] != null) players[i].Dispose();
        }
        Wait(() => host.Status().Contains("2/6") && guest.Status().Contains("2/6"), host, guest);
        Check(!guest.Status().Contains("玩家6"), "roster resynchronized after multiple departures");
    }

    static LobbySelection Resolve(int map, int difficulty)
    {
        if ((map != 7 && map != 11) || difficulty < 0 || difficulty > 5) return null;
        return new LobbySelection {
            Kind = LobbyEntryKind.Map, Map = map, Difficulty = difficulty,
            MapContentHash = new string(map == 7 ? 'C' : 'D', 64)
        };
    }

    static void Deny(Action action, string detail)
    {
        try { action(); }
        catch (InvalidOperationException) { Check(true, detail); return; }
        throw new Exception("Expected invalid operation: " + detail);
    }

    // Framework csc lacks the ValueTuple reference facade. Inspect the actual
    // queue from the .NET 8 transport without copying it into a fake protocol.
    static bool HasPendingTestData(LobbyHandoff handoff)
    {
        var pending = (System.Collections.IList)typeof(LobbyHandoff).GetField("Pending").GetValue(handoff);
        if (pending.Count != 1) return false;
        var tuple = pending[0];
        var bytes = (byte[])tuple.GetType().GetField("Item2").GetValue(tuple);
        return bytes.Length == 2 && bytes[0] == 42 && bytes[1] == 13;
    }

    static void MapAndHandoff(string root)
    {
        int port = Bind(0);
        // The receiving end of this test is an actual pair of UDP transports.
        // No map files or gameplay state are opened or synthesized.
        bool hostBound = false, guestBound = false;
        using (var host = new Room(root, "房主", Fingerprint))
        using (var guest = new Room(root, "客机", Fingerprint))
        using (var third = new Room(root, "同伴", Fingerprint))
        {
            host.Configure(Resolve, s => hostBound);
            guest.Configure(Resolve, s => guestBound);
            third.Configure(Resolve, s => true);
            host.HostOnAddress(port, Loopback);
            Reject(() => host.Select(7, 6, 0), "local catalog rejects non-existent difficulty");
            host.Select(7, 0, 0);
            Deny(() => host.Start(1), "no solo launch");
            guest.Join(Loopback, port, "");
            Wait(() => guest.Selection != null && guest.Status().Contains("已连接"), host, guest);
            Check(host.Selection.Same(guest.Selection), "host selection reaches later joiner");
            Deny(() => guest.SetReady(1, true), "guest without receiver cannot prepare");
            guest.Select(11, 5, 1);
            Deny(() => guest.Select(11, 3, 1), "pending edit blocks another request");
            Wait(() => !guest.PendingEdit && guest.Selection.Revision == 2, host, guest);
            Check(host.Selection.Map == 11 && host.Selection.Difficulty == 5 && guest.Selection.Same(host.Selection),
                "guest requests map and difficulty through host approval");
            Deny(() => host.Select(11, 3, 1), "stale host selection rejected");
            Deny(() => guest.SetReady(1, true), "stale guest readiness rejected");
            guestBound = true;
            guest.SetReady(2, true);
            Wait(() => host.Ready, host, guest);
            Check(!host.CanStart && host.Status().Contains("已准备 1/1"), "host requires a receiver and reports ready count");
            Deny(() => host.Start(2), "no host receiver cannot emit Start");
            hostBound = true;
            host.Select(11, 5, 2);
            Check(host.CanStart && host.Selection.Revision == 2, "same map and difficulty preserves readiness");
            guest.SetReady(2, false);
            Wait(() => !host.Ready, host, guest);
            Check(!host.CanStart, "guest unready stops launch");
            guest.SetReady(2, true);
            Wait(() => host.CanStart, host, guest);
            host.Select(11, 4, 2);
            Wait(() => guest.Selection.Revision == 3, host, guest);
            Check(!guest.Ready && !host.CanStart, "new difficulty clears readiness");
            third.Join(Loopback, port, "");
            Wait(() => third.Selection != null && third.Status().Contains("已连接"), host, guest, third);
            guest.SetReady(3, true);
            Wait(() => host.Status().Contains("已准备 1/2"), host, guest, third);
            Deny(() => host.Start(3), "all guests must confirm latest selection");
            Deny(() => guest.Start(3), "same readiness gate for guest launch");
            third.SetReady(3, true);
            Wait(() => host.CanStart && guest.CanStart && third.CanStart, host, guest, third);
            Deny(() => guest.Start(2), "guest cannot launch an old revision");
            Deny(() => host.Detach(), "premature detach blocked");
            guest.Start(3);
            Check(guest.PendingEdit && !guest.Started,"guest start waits only for automatic transport handoff");
            Deny(() => guest.Start(3), "duplicate launch request blocked");
            Wait(() => guest.Started && third.Started, host, guest, third);
            Deny(() => guest.Select(11, 2, 3), "editing locked after launch");
            Deny(() => guest.HostWorldReady(), "only host may signal world ready");
            host.HostWorldReady();
            var selected = host.Selection;
            var a = host.Detach();
            using (a.Transport)
            {
                // Packets behind the reliable handoff must survive the gap
                // before the receiving adapter takes transport ownership.
                a.Transport.Send(Channel.Control, new byte[] { 42, 13 });
                Wait(() => guest.HandedOff && third.HandedOff, guest, third);
                for (int i = 0; i < 20; ++i) { guest.Tick(); third.Tick(); Thread.Sleep(5); }
                var b = guest.Detach();
                using (b.Transport)
                {
                    var c = third.Detach();
                    using (c.Transport)
                    {
                        Check(HasPendingTestData(b) && HasPendingTestData(c), "handoff retains ordered pending bytes");
                        Check(a.Transport.ActiveMask == 7 && b.LocalSlot != c.LocalSlot &&
                            a.Selection.Same(selected) && b.Selection.Same(selected) && c.Selection.Same(selected)
                            && !host.Active && !guest.Active && !third.Active, "distinct slots and matching detached selections");
                        Deny(() => guest.Detach(), "exactly one transfer per peer");
                        int received = 0;
                        a.Transport.Received += (channel, bytes) => {
                            if (LobbyEditWire.IsEdit(bytes)) throw new Exception("late edit reached receiver");
                            if (bytes.Length == 2 && bytes[0] == 11 && bytes[1] == 4) ++received;
                        };
                        b.Transport.Send(Channel.Control, LobbyEditWire.Encode(new LobbyEditWire.Message {
                            Kind = LobbyEditWire.Map, Id = 20, MapId = 7, Difficulty = 2,
                            Revision = selected.Revision, Epoch = selected.Epoch
                        }));
                        b.Transport.Send(Channel.Control, new byte[] { 11, 4 });
                        var watch = Stopwatch.StartNew();
                        while (received == 0 && watch.ElapsedMilliseconds < 4000)
                        {
                            a.Transport.Poll(5); b.Transport.Poll(5); c.Transport.Poll(5);
                            Thread.Sleep(5);
                        }
                        Check(received == 1, "transport preserved and retired edits filtered after handoff");
                    }
                }
            }
        }
        Check(Bind(port) == port, "transferred transport closes normally");
    }

    static void LaunchGuards(string root)
    {
        int port = Bind(0);
        bool guestBound = true, rejectUponStart = false;
        using (var host = new Room(root, "房主", Fingerprint))
        using (var guest = new Room(root, "客机", Fingerprint))
        using (var mismatch = new Room(root, "内容不同", Fingerprint))
        {
            host.Configure(Resolve, s => true);
            guest.Configure(Resolve, s => guestBound && !(rejectUponStart && guest.Started));
            mismatch.Configure((id, d) => {
                var map = Resolve(id, d);
                map.MapContentHash = new string('B', 64);
                return map;
            }, null);
            host.HostOnAddress(port, Loopback);
            host.Select(7, 0, 0);
            mismatch.Join(Loopback, port, "");
            Wait(() => !mismatch.Active, host, mismatch);
            Check(host.Active && !host.Ready && !host.CanStart, "different local map hash prevents launch");
            Wait(() => !host.Status().Contains("内容不同") && !host.Status().Contains("正在验证"), host);
            Check(host.Status().Contains("1/6"), "rejected map releases host slot without restarting lobby");

            guest.Join(Loopback, port, "");
            Wait(() => guest.Selection != null && guest.Status().Contains("已连接"), host, guest);
            guest.Select(11, 1, 1);
            host.Select(7, 4, 1); // host changes selection before polling the stale request
            Wait(() => !guest.PendingEdit && guest.Selection.Revision == 2, host, guest);
            Check(guest.EditStatus == LobbyEditWire.Status(1) && host.Selection.Map == 7 &&
                guest.Selection.Same(host.Selection), "late on-wire request cannot replace a newer host selection");

            guest.SetReady(2, true);
            Wait(() => host.CanStart, host, guest);
            guestBound = false;
            Wait(() => !host.CanStart, host, guest);
            Check(!guest.Ready && host.Active, "receiver unavailable before Start withdraws readiness");
            guestBound = true;
            guest.SetReady(2, true);
            Wait(() => host.CanStart, host, guest);
            rejectUponStart = true;
            host.Start(2);
            Wait(() => !guest.Active && !host.Active, host, guest);
            Check(!guest.HandedOff && !host.HandedOff, "loss of receiver during launch aborts both peers");
            Deny(() => host.HostWorldReady(), "aborted launch cannot transfer ownership");
        }
        Check(Bind(port) == port, "aborted launch releases host socket");
    }

    static void SelectionOnly(string root)
    {
        int port = Bind(0);
        using (var host = new Room(root, "房主", Fingerprint))
        using (var guest = new Room(root, "客机", Fingerprint))
        using (var incompatible = new Room(root, "对局模式", Fingerprint))
        {
            host.ConfigureSelectionOnly(Resolve);
            guest.ConfigureSelectionOnly(Resolve);
            incompatible.Configure(Resolve, s => true);
            Deny(() => host.Configure(Resolve, s => true), "cannot arm selection-only room for gameplay");
            Deny(() => incompatible.ConfigureSelectionOnly(Resolve), "cannot mix backend and selection-only mode");
            host.HostOnAddress(port, Loopback);
            host.Select(7, 1, 0);
            incompatible.Join(Loopback, port, "");
            // Let the host Hello arrive before the guest polls its Connected
            // event. Rejection may then precede transmission of the guest Hello.
            Wait(() => host.Status().Contains("正在验证 1"), host);
            Check(!host.Ready && host.Status().Contains("1/6"), "unverified peer is pending, never counted as joined");
            Thread.Sleep(150);
            Wait(() => !incompatible.Active, host, incompatible);
            Wait(() => !host.Status().Contains("正在验证"), host);
            Check(host.Status().Contains("1/6"), "mode mismatch frees pending slot without waiting for transport timeout");
            Check(!incompatible.Joined && host.Joined && !host.CanStart, "Hello separates confirmation and gameplay modes");
            Check(!host.Ready && !host.Status().Contains("已确认"), "empty host never displays a completed vote");
            guest.Join(Loopback, port, "");
            Check(guest.Active && !guest.Joined, "connection is not joined before handshake");
            Wait(() => guest.Joined && guest.Selection != null, host, guest);
            Check(host.Selection.Same(guest.Selection) && host.Status().Contains("已确认 0/1"),
                "first guest sees the exact initial selection and is not automatically confirmed");
            guest.SetReady(1, true);
            Wait(() => host.Ready, host, guest);
            Check(guest.Ready && host.Status().Contains("已确认 1/1") && !host.CanStart,
                "selection-only confirmation does not allow launch");
            using (var late = new Room(root, "新队友", Fingerprint))
            {
                late.ConfigureSelectionOnly(Resolve);
                late.Join(Loopback, port, "");
                Wait(() => late.Joined && late.Selection != null && guest.Status().Contains("已确认 1/2"), host, guest, late);
                Check(!host.Ready && guest.Ready && !late.Ready && late.Selection.Same(host.Selection)
                    && host.Status().Contains("已确认 1/2") && host.Status().Contains("新队友"),
                    "late join cancels unanimity but preserves existing guest confirmation and map");
                late.SetReady(1, true);
                Wait(() => host.Ready && late.Status().Contains("已确认 2/2"), host, guest, late);
                Check(host.Status().Contains("已确认 2/2") && !host.CanStart, "all current guests confirmed only the map");
                late.SetReady(1, false);
                Wait(() => host.Status().Contains("已确认 1/2"), host, guest, late);
            }
            Wait(() => host.Ready && guest.Status().Contains("已确认 1/1"), host, guest);
            Check(host.Status().Contains("已确认 1/1") && !host.Status().Contains("新队友") && !host.CanStart,
                "departed guest removed from confirmation count and roster");
            Deny(() => host.Start(1), "selection-only host cannot start");
            Deny(() => guest.Start(1), "selection-only guest cannot start");
            Deny(() => host.HostWorldReady(), "selection-only room cannot signal world ready");
            Deny(() => guest.Detach(), "selection-only guest cannot take a world transport");
            guest.SetReady(1, false);
            Wait(() => !host.Ready, host, guest);
            Check(!guest.Ready && host.Status().Contains("已确认 0/1"), "selection confirmation can be withdrawn");
            guest.SetReady(1, true);
            Wait(() => host.Ready, host, guest);
            guest.Select(11, 5, 1);
            Wait(() => !guest.PendingEdit && guest.Selection.Revision == 2, host, guest);
            Check(host.Selection.Same(guest.Selection) && !guest.Ready && !host.Ready && !host.CanStart,
                "selection-only edit clears stale confirmations on both peers");
            guest.Dispose();
            Check(!guest.Joined && !guest.Active, "cleanly left selection-only room");
            Wait(() => host.Status().Contains("1/6"), host);
            Check(host.Active && !host.Ready && !host.Status().Contains("已确认"),
                "last departure clears all-confirmed prompt without closing host");
            guest.Join(Loopback, port, "");
            Wait(() => guest.Joined && guest.Selection != null, host, guest);
            Check(host.Selection.Same(guest.Selection) && guest.Selection.Revision == 2 && !guest.Ready &&
                !host.Ready && host.Status().Contains("已确认 0/1"), "rejoin receives latest selection without stale vote");
        }
    }

    static void EndlessRules(string root)
    {
        int port = Bind(0);
        using (var host = new Room(root, "host", Fingerprint))
        using (var guest = new Room(root, "guest", Fingerprint))
        {
            Action<LobbySelection> check = s => {
                if (s.Map==11 && s.Options.EndlessHealth==EndlessHealthRule.Growing)
                    throw new InvalidDataException("no waves");
            };
            host.ConfigureSelectionOnly(Resolve);
            guest.ConfigureSelectionOnly(Resolve);
            // Use the real catalog validator but replace only the native endless
            // preset calls with the same fixtures as the existing rules test.
            var map=new MapCatalog.Map(7,"无尽",new[]{new MapCatalog.Difficulty(4,"困难")});
            map.Bonuses=new MapCatalog.PerkSet(2,new[]{new MapCatalog.Perk(31,2,"木材","")});
            foreach(var room in new[]{host,guest})
                NativeLobby.Configure(room,()=>{throw new Exception("native menu accessed");},new[]{map});
            host.ConfigureEndless((m,d) => new GameStartOptions {
                EndlessHealth = m==11 ? EndlessHealthRule.Fixed : EndlessHealthRule.Growing }, check);
            guest.ConfigureEndless((m,d) => { throw new Exception("guest defaults read"); }, check);
            host.HostOnAddress(port,Loopback);
            host.Select(7,1,0);
            guest.Join(Loopback,port,"");
            Wait(()=>guest.Joined && guest.HasRules,host,guest);
            Check(guest.Growing && guest.Seed==0,"host rule is independent of guest preferences");
            guest.SetReady(1,true);
            Wait(()=>host.Ready,host,guest);
            guest.EditRules(1,0,true);
            Check(guest.Ready && host.Ready && !guest.PendingEdit,"same options preserve confirmation");
            guest.EditRules(1,1234,false);
            Wait(()=>!guest.PendingEdit && guest.Selection.Revision==2,host,guest);
            Check(!guest.Growing && host.Seed==1234 && host.Selection.Same(guest.Selection)
                && !guest.Ready && !host.Ready,"guest rule and seed pass through host validation and clear votes");
            Deny(()=>guest.EditRules(1,8888,true),"stale seed edit rejected");
            Reject(()=>host.EditRules(2,-1,false),"invalid seed rejected");
            host.TogglePerk(2,31);
            Wait(()=>guest.Selection.Revision==3,host,guest);
            Check(!guest.Growing && guest.Seed==1234 && guest.SelectedPerks[0]==31,
                "endless bonus keeps agreed seed and health rule");
            host.EditRules(3,418,true);
            Wait(()=>guest.Selection.Revision==4,host,guest);
            Check(guest.Seed==418 && guest.Growing && guest.SelectedPerks[0]==31,
                "host seed and growth change preserves bonus");
            RejectRemoteOptions(host,guest,new GameStartOptions{Perks=new[]{31}},
                "perk request cannot remove mandatory endless rules");
            Thread.Sleep(120); // Leave the 100 ms per-slot DNE1 request window.
            guest.EditRules(4,1234,false);
            Wait(()=>!guest.PendingEdit && guest.Selection.Revision==5,host,guest);
            Check(host.Seed==1234 && !host.Growing && host.SelectedPerks[0]==31,
                "guest seed and growth change preserves bonus");
            host.Select(7,4,5);
            Wait(()=>guest.Selection.Revision==6,host,guest);
            Check(guest.Seed==1234 && !guest.Growing && guest.SelectedPerks[0]==31,
                "difficulty change preserves agreed seed, rule and bonus");
            host.Select(11,1,6);
            Wait(()=>guest.Selection.Revision==7,host,guest);
            Check(guest.Seed==0 && !guest.Growing && guest.SelectedPerks.Length==0,"new map uses own defaults");
            Reject(()=>guest.EditRules(7,1,true),"growth not allowed without waves");
            Check(guest.Selection.Same(host.Selection) && !guest.PendingEdit,"rejected rule kept accepted revision");
        }
    }

    static LobbyConnection GuestConnection(Room guest)
    {
        // Submit a valid DNE1 envelope directly to exercise host validation
        // independently of the normal guest UI and local price checks.
        var field=typeof(Room).GetField("connection",System.Reflection.BindingFlags.NonPublic |
            System.Reflection.BindingFlags.Instance);
        return (LobbyConnection)field.GetValue(guest);
    }

    static void RejectRemoteOptions(Room host,Room guest,GameStartOptions options,string detail)
    {
        var connection=GuestConnection(guest);
        var before=host.Selection;
        Thread.Sleep(120);
        LobbyEditingTransport.RequestOptions(connection,options);
        Wait(()=>!guest.PendingEdit,host,guest);
        Check(LobbyEditingTransport.Status(connection)==LobbyEditWire.Status(5) &&
            host.Selection.Same(before) && guest.Selection.Same(before),detail);
    }

    static void StartingPerks(string root)
    {
        var levels=new[]{new MapCatalog.Difficulty(5,"困难"),new MapCatalog.Difficulty(0,"简单")};
        var campaign=new MapCatalog.Map(0,"战役",levels,1);
        var local=new MapCatalog.Map(0,"Campaign",levels,1);
        var challenge=new MapCatalog.Map(81,"挑战",levels,4);
        var hostMaps=new[]{campaign,challenge};
        var guestMaps=new[]{challenge,local};
        campaign.Bonuses=new MapCatalog.PerkSet(3,new[]{new MapCatalog.Perk(42,2,"木材",""),
            new MapCatalog.Perk(11,1,"石头",""),new MapCatalog.Perk(75,Int32.MaxValue,"超额","")});
        local.Bonuses=new MapCatalog.PerkSet(3,new[]{new MapCatalog.Perk(11,1,"Stone",""),
            new MapCatalog.Perk(42,2,"Wood",""),new MapCatalog.Perk(75,Int32.MaxValue,"Huge","")});
        int port=Bind(0);
        using(var host=new Room(root,"host",Fingerprint))
        using(var guest=new Room(root,"guest",Fingerprint))
        {
            var same=MapCatalog.Resolve(hostMaps,0,5);
            Check(same.Same(MapCatalog.Resolve(guestMaps,0,5)),"labels and ordering do not affect perks");
            var original=local.Bonuses;
            local.Bonuses=new MapCatalog.PerkSet(4,original.Items);
            Check(!same.Same(MapCatalog.Resolve(guestMaps,0,5)),"different point budgets fail before selection");
            local.Bonuses=new MapCatalog.PerkSet(3,new[]{original.Items[0],new MapCatalog.Perk(42,1,"Wood",""),original.Items[2]});
            Check(!same.Same(MapCatalog.Resolve(guestMaps,0,5)),"affordable but different prices fail identity");
            local.Bonuses=original;
            host.ConfigureSelectionOnly((m,d)=>MapCatalog.Resolve(hostMaps,m,d));
            guest.ConfigureSelectionOnly((m,d)=>MapCatalog.Resolve(guestMaps,m,d));
            NativeLobby.Configure(host,()=>{throw new Exception("native host rules");},hostMaps);
            NativeLobby.Configure(guest,()=>{throw new Exception("native guest rules");},guestMaps);
            host.HostOnAddress(port,Loopback);
            Deny(()=>host.TogglePerk(0,42),"no perks before selection");
            host.Select(0,5,0);
            host.TogglePerk(1,42);
            guest.Join(Loopback,port,"");
            Wait(()=>guest.Joined && guest.Selection!=null,host,guest);
            Check(guest.SelectedPerks[0]==42 && !guest.HasRules && guest.Selection.Same(host.Selection),
                "late join receives host campaign bonus without endless rules");
            var copy=guest.SelectedPerks;
            copy[0]=111;
            Check(guest.SelectedPerks[0]==42,"selected perks are a defensive copy");
            Reject(()=>host.TogglePerk(2,75),"large price sum cannot overflow point limit");
            Reject(()=>guest.TogglePerk(2,99),"unavailable guest bonus rejected locally");
            guest.SetReady(2,true);
            Wait(()=>host.Ready,host,guest);
            guest.TogglePerk(2,11);
            Deny(()=>guest.TogglePerk(2,11),"second perk edit while pending blocked");
            Wait(()=>!guest.PendingEdit && guest.Selection.Revision==3,host,guest);
            Check(!host.Ready && !guest.Ready && host.Selection.Same(guest.Selection) &&
                string.Join(",",host.SelectedPerks)=="11,42","guest uses exact budget, canonical IDs and clears votes");
            Deny(()=>guest.TogglePerk(2,11),"stale local perk revision rejected");
            Deny(()=>guest.EditRules(3,0,true),"campaign perks cannot enable endless controls");
            RejectRemoteOptions(host,guest,new GameStartOptions{Perks=new[]{99}},"host rejects unavailable remote bonus");
            RejectRemoteOptions(host,guest,new GameStartOptions{Perks=new[]{11,75}},"host rejects remote over-budget perks");
            RejectRemoteOptions(host,guest,new GameStartOptions{Perks=new[]{11},Seed=5},"host rejects non-endless seed");
            RejectRemoteOptions(host,guest,new GameStartOptions{EndlessHealth=EndlessHealthRule.Fixed},
                "host rejects adding endless rules to campaign");
            RejectRemoteOptions(host,guest,new GameStartOptions{Sandbox=new SandboxStartOptions()},
                "host rejects unsupported sandbox overrides");
            Reject(()=>LobbyEditingTransport.RequestOptions(GuestConnection(guest),new GameStartOptions{Perks=new[]{11,11}}),
                "DNE1 refuses duplicate perk IDs");
            Reject(()=>LobbyEditingTransport.RequestOptions(GuestConnection(guest),new GameStartOptions{Perks=new[]{42,11}}),
                "DNE1 refuses unsorted perk IDs");
            guest.TogglePerk(3,11);
            host.Select(0,0,3);
            Wait(()=>!guest.PendingEdit && guest.Selection.Revision==4,host,guest);
            Check(guest.EditStatus==LobbyEditWire.Status(1) && host.Selection.Same(guest.Selection) &&
                string.Join(",",guest.SelectedPerks)=="11,42","campaign difficulty preserves both perks, late edit rejected");
            Thread.Sleep(120);
            guest.TogglePerk(4,11);
            Wait(()=>!guest.PendingEdit && guest.Selection.Revision==5,host,guest);
            Check(host.SelectedPerks.Length==1 && host.SelectedPerks[0]==42,"guest removes one bonus");
            host.TogglePerk(5,42);
            Wait(()=>guest.Selection.Revision==6,host,guest);
            Check(guest.Selection.Options.IsEmpty,"removing last campaign bonus returns to empty options");
            host.TogglePerk(6,11);
            var items=new MapCatalog.Perk[GameStartOptions.MaxPerks+1];
            var ids=new int[GameStartOptions.MaxPerks];
            for(int i=0;i<items.Length;i++)
            {
                items[i]=new MapCatalog.Perk(i,1,"加成","");
                if(i<ids.Length)ids[i]=i;
            }
            challenge.Bonuses=new MapCatalog.PerkSet(items.Length,items);
            host.Select(81,5,7);
            Wait(()=>guest.Selection.Revision==8,host,guest);
            Check(guest.SelectedPerks.Length==0 && host.Selection.Same(guest.Selection),"map change clears campaign bonuses");
            Reject(()=>guest.TogglePerk(8,490),"unavailable ID cannot carry over from previous map");
            var item=new MapCatalog.Perk(11,1,"重复","");
            challenge.Bonuses=new MapCatalog.PerkSet(3,new[]{item,item});
            Reject(()=>host.TogglePerk(8,11),"duplicate IDs in local catalog rejected");
            challenge.Bonuses=new MapCatalog.PerkSet(3,new[]{new MapCatalog.Perk(11,-1,"异常","")});
            Reject(()=>guest.TogglePerk(8,11),"negative price cannot grant extra points");
            challenge.Bonuses=new MapCatalog.PerkSet(items.Length,items);
            Thread.Sleep(120);
            LobbyEditingTransport.RequestOptions(GuestConnection(guest),new GameStartOptions{Perks=ids});
            Wait(()=>!guest.PendingEdit && guest.Selection.Revision==9,host,guest);
            Check(host.SelectedPerks.Length==128 && host.Selection.Same(guest.Selection),
                "DNE1 can synchronize all 128 valid bonuses");
            Reject(()=>guest.TogglePerk(9,128),"129th bonus rejected even with spare points");
            local.Bonuses=MapCatalog.PerkSet.Empty;
            host.Select(0,5,9);
            host.TogglePerk(10,42);
            Wait(()=>!guest.Active,host,guest);
            Check(host.Active && !host.Ready && !host.CanStart && guest.SelectedPerks.Length==0,
                "guest lacking received bonus rejects selection without closing host");
        }
    }

    static void OfficialSelection(string root)
    {
        var levels=new[]{new MapCatalog.Difficulty(5,"困难",1000),new MapCatalog.Difficulty(0,"简单",800)};
        var maps=new[]{new MapCatalog.Map(0,"本体",levels,1),new MapCatalog.Map(81,"挑战",levels,4),
            new MapCatalog.Map(-1,"教学",levels,3),new MapCatalog.Map(55,"预设",levels,5)};
        var catalog=new[]{new MapCatalog.Map(55,"Preset",levels,5),new MapCatalog.Map(-1,"Tutorial",levels,3),
            new MapCatalog.Map(81,"Challenge",levels,4),new MapCatalog.Map(0,"Campaign",levels,1)};
        Check(MapCatalog.Resolve(maps,0,5).MapContentHash!=MapCatalog.Resolve(
            new[]{new MapCatalog.Map(0,"同号",levels,2)},0,5).MapContentHash,"mission type is part of identity");
        Check(MapCatalog.Resolve(maps,0,5).MapContentHash!=MapCatalog.Resolve(
            new[]{new MapCatalog.Map(0,"同号",levels,1,"战争迷雾")},0,5).MapContentHash,"distinct DLC identity");
        int port=Bind(0);
        using(var host=new Room(root,"host",Fingerprint))
        using(var guest=new Room(root,"guest",Fingerprint))
        {
            host.ConfigureSelectionOnly((m,d)=>MapCatalog.Resolve(maps,m,d));
            guest.ConfigureSelectionOnly((m,d)=>MapCatalog.Resolve(catalog,m,d));
            NativeLobby.Configure(host,()=>{throw new Exception("unexpected endless defaults");},maps);
            NativeLobby.Configure(guest,()=>{throw new Exception("unexpected guest defaults");},catalog);
            host.HostOnAddress(port,Loopback);
            host.Select(0,5,0);
            guest.Join(Loopback,port,"");
            Wait(()=>guest.Joined && guest.Selection!=null,host,guest);
            foreach(var entry in maps)
            {
                uint rev=guest.Selection.Revision;
                guest.SetReady(rev,true);
                Wait(()=>host.Ready,host,guest);
                int level=entry.Id==0 ? 0 : 5;
                guest.Select(entry.Id,level,rev);
                Wait(()=>!guest.PendingEdit && guest.Selection.Revision==rev+1,host,guest);
                Check(!guest.Ready && !host.Ready && guest.Selection.Same(host.Selection)
                    && guest.Selection.Map==entry.Id && guest.Selection.Difficulty==level && !host.HasRules &&
                    guest.Selection.Options.IsEmpty && !host.CanStart && !guest.CanStart,
                    "official map request across language and order, mode "+entry.Mode);
                Deny(()=>guest.EditRules(rev+1,500,true),"endless overrides unavailable for mode "+entry.Mode);
            }
        }
    }

    static void Main()
    {
        Console.WriteLine("Runtime " + Environment.Version);
        string root = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "room-test-" + Guid.NewGuid().ToString("N"));
        string dir = Path.Combine(root, "BepInEx", "config");
        string cfg = Path.Combine(dir, "DnoCoop.Room.cfg");
        Directory.CreateDirectory(dir);
        string guestDir = Directory.CreateDirectory(Path.Combine(root, "guest", "BepInEx", "config")).FullName;
        File.WriteAllText(Path.Combine(guestDir, "DnoCoop.Room.cfg"), "[Room]\nMaxPlayers=invalid");
        int port = Bind(0);
        using (var host = new Room(root, "蓝方", Fingerprint))
        using (var guest = new Room(Path.Combine(root, "guest"), "队友乙", Fingerprint))
        using (var wrong = new Room(root, "版本不符", new string('B', 64)))
        {
            Check(!host.Active && !guest.Active, "no lobby or socket on construction");
            Reject(() => host.Host(0), "network adapter selection and invalid port");
            Reject(() => guest.Join("127.1", port, ""), "invalid IPv4");
            Reject(() => guest.Join(Loopback, port, "123"), "invalid code");
            Reject(() => new Room(root, "x<y", Fingerprint), "invalid player name");
            Reject(() => new Room(root, "x", "bad"), "invalid build fingerprint");
            host.HostOnAddress(port, Loopback);
            Check(host.Status().Contains("1/6") && host.Status().Contains("免加入码"), "default capacity and open lobby");
            try { guest.HostOnAddress(port, Loopback); throw new Exception("Invalid guest configuration accepted for hosting"); }
            catch (InvalidDataException) { Check(!guest.Active, "invalid guest config blocks own hosting only"); }
            try { wrong.HostOnAddress(port, Loopback); throw new Exception("Duplicate bind accepted"); }
            catch (IOException) { Check(!wrong.Active, "occupied port leaves no active room"); }
            wrong.Join(Loopback, port, "");
            Wait(() => !wrong.Active, host, wrong);
            Check(host.Active && !host.Status().Contains("版本不符") && !wrong.Status().Contains("已连接"),
                "mismatched peer dropped without disrupting host");
            guest.Join(Loopback, port, "");
            Wait(() => guest.Status().Contains("已连接") && host.Status().Contains("队友乙"), host, guest);
            Check(guest.Status().Contains("蓝方") && guest.Status().Contains("队友乙")
                && guest.Status().Contains("2/6") && host.Status().Contains("2/6")
                && host.Status().Contains(Loopback + ":" + port), "real UDP Hello, Chinese names and roster");
            FillRoom(host, guest, root, port);
            guest.Dispose();
            Wait(() => host.Status().Contains("1/6"), host);
            Check(!host.Status().Contains("队友乙"), "host removes departed guest");
            host.Dispose();
            host.Dispose();
            Check(!host.Active && Bind(port) == port, "idempotent stop and immediate exclusive port reuse");

            File.WriteAllText(cfg, "[Room]\nMaxPlayers=7");
            Reject(() => host.HostOnAddress(port, Loopback), "invalid capacity");
            File.WriteAllText(cfg, "[Room]\nRequireJoinCode=true\nrequirejoincode=false");
            Reject(() => host.HostOnAddress(port, Loopback), "duplicate code setting rejected");
            string settings = "[Room]\nMaxPlayers=2\nRequireJoinCode=true\n[other]\nMaxPlayers=6";
            File.WriteAllText(cfg, settings);
            int initialCapacity = UdpTransport.ConfiguredMaxPlayers;
            bool initialRequireCode = UdpTransport.ConfiguredRequireJoinCode;
            host.HostOnAddress(port, Loopback);
            Check(initialCapacity == UdpTransport.ConfiguredMaxPlayers && initialRequireCode == UdpTransport.ConfiguredRequireJoinCode,
                "host settings isolated from transport defaults");
            string code = Regex.Match(host.Status(), @"加入码 ([0-9]{6})").Groups[1].Value;
            Check(code.Length == 6 && host.Status().Contains("1/2"), "host configuration applied");
            guest.Join(Loopback, port, "");
            Wait(() => !guest.Active, host, guest);
            Check(host.Status().Contains("1/2") && !host.Status().Contains("队友乙"), "protected lobby refuses empty code");
            guest.Join(Loopback, port, code == "123456" ? "654321" : "123456");
            Wait(() => !guest.Active, host, guest);
            Check(host.Status().Contains("1/2") && !host.Status().Contains("队友乙"), "protected lobby refuses incorrect code");
            guest.Join(Loopback, port, code);
            Wait(() => guest.Status().Contains("2/2") && host.Status().Contains("2/2"), host, guest);
            Check(guest.Status().Contains("已连接") && !guest.Status().Contains("加入码"), "protected lobby, guest sees host limit");
            host.Dispose();
            Wait(() => !guest.Active, guest);
            Check(!guest.Status().Contains("已连接") && Bind(port) == port, "host exit releases guest and socket");
            Check(File.ReadAllText(cfg) == settings, "existing config unmodified");
        }
        MapAndHandoff(Path.Combine(root, "map"));
        LaunchGuards(Path.Combine(root, "guard"));
        SelectionOnly(Path.Combine(root, "confirm"));
        EndlessRules(Path.Combine(root,"rules"));
        StartingPerks(Path.Combine(root,"perks"));
        OfficialSelection(Path.Combine(root,"official"));
        Console.WriteLine("Checks passed " + checks);
    }
}
