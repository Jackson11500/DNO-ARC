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

// Genuine sealed Room transports and p103 packets. Native world commits are
// recorded callbacks. This fixture neither simulates combat nor loads Unity.
static class TestBattleCommands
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
            if (timer.ElapsedMilliseconds > 10000) throw new TimeoutException("Battle command wait");
            poll();
            Thread.Sleep(3);
        }
    }

    static CommandEnvelope Order(Operation operation, int size = 1, int offset = 0)
    {
        var command = new CommandEnvelope {
            Operation = operation, Targets = Enumerable.Range(1, size).Select(i => (ulong)(offset + i)).ToArray()
        };
        if (operation == Operation.AttackTarget) command.Target = 0x100000005UL;
        if (Protocol.RequiresFormation(operation))
        {
            command.X = -25;
            command.Z = 47;
            command.Formation = new FormationPlan { Width = 1, Density = .5f, ReferenceCount = size,
                Groups = new[] { new FormationGroup { ObjectId = 34, Align = true } } };
        }
        return command;
    }

    sealed class Party : IDisposable
    {
        public readonly LobbyHandoff[] Handoffs;
        public readonly BattleCommands[] Commands;
        public readonly bool[] Enabled;
        public readonly List<CommandResult>[] Results;
        public readonly List<Tuple<byte, CommandEnvelope>> Applied = new List<Tuple<byte, CommandEnvelope>>();
        public readonly uint Epoch;
        public int Packets;
        public bool Fail;
        public BattleCommands Host { get { return Commands[0]; } }
        public BattleCommands Guest { get { return Commands[1]; } }

        public Party(int count)
        {
            var rooms = new Room[count];
            Handoffs = new LobbyHandoff[count];
            Commands = new BattleCommands[count];
            Results = new List<CommandResult>[count];
            Enabled = new bool[count];
            int port;
            using (var socket = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0)))
                port = ((IPEndPoint)socket.Client.LocalEndPoint).Port;
            try
            {
                for (int i = 0; i < count; ++i)
                {
                    var room = rooms[i] = new Room(AppDomain.CurrentDomain.BaseDirectory, "Order" + i, new string('B', 64));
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
                    Enabled[i] = true;
                    Results[i] = new List<CommandResult>();
                    Commands[i] = new BattleCommands(handoff, () => Enabled[index], i == 0 ?
                        (Func<CommandEnvelope, byte, CommandResult>)Commit : null, Results[i].Add);
                    handoff.Transport.Received += (channel, bytes) => {
                        var packet = Protocol.Decode(bytes, 6);
                        packet.SourceSlot = 0;
                        if (!Commands[index].Receive(channel, packet)) throw new Exception("Unexpected traffic");
                        if (index == 0) ++Packets;
                    };
                }
            }
            catch { Dispose(); throw; }
            finally { foreach (var room in rooms) if (room != null) room.Dispose(); }
        }

        CommandResult Commit(CommandEnvelope command, byte player)
        {
            if (Fail) return null;
            Applied.Add(Tuple.Create(player, command.Freeze()));
            command.Sequence = ulong.MaxValue; // callback must not own the sequencer's input
            if (command.Operation == Operation.Build)
                return new CommandResult { Code = ResultCode.Committed, Applied = 1, Created = new ulong[] { 77 } };
            if (command.Target == 19) return new CommandResult { Code = ResultCode.InvalidTarget };
            return new CommandResult { Code = ResultCode.Committed, Applied = command.Targets.Length };
        }

        public void Pump()
        {
            foreach (var h in Handoffs) h.Transport.Poll(3);
            foreach (var queue in Commands) queue.Boundary();
        }

        public void PollHost() { Handoffs[0].Transport.Poll(3); }

        public void Dispose()
        {
            foreach (var h in Handoffs) if (h != null) h.Transport.Dispose();
        }
    }

    static void SixPlayer()
    {
        using (var f = new Party(6))
        {
            var actions = new[] { Operation.Stop, Operation.Move, Operation.AttackMove,
                Operation.AttackTarget, Operation.Patrol, Operation.DefendPriority };
            var sizes = new[] { 1, 1024, 97, 201, 96, 90 };
            for (int i = 0; i < 6; ++i)
            {
                var command = Order(actions[i], sizes[i], 2000 * i);
                Check(f.Commands[i].Submit(command) && command.Sequence == 0 && command.Epoch == 0,
                    "local command accepted without mutating caller " + i);
                command.Targets[0] = 90000;
                if (command.Formation != null) command.Formation.Width = 99;
            }
            Check(f.Applied.Count == 0 && f.Results.All(x => x.Count == 0), "no prediction or premature execution");
            f.Guest.Boundary();
            Wait(() => f.Packets >= 8, f.PollHost);
            Check(f.Packets == 8 && f.Applied.Count == 0, "eight-frame send budget and incomplete army held");
            Wait(() => f.Results.All(x => x.Count == 1), f.Pump);
            Check(f.Applied.Count == 6 && f.Results.SelectMany(r => r).Select(r => r.HostOrder)
                .OrderBy(x => x).SequenceEqual(new ulong[] { 1, 2, 3, 4, 5, 6 }), "global host order, one commit per player");
            for (int i = 0; i < 6; ++i)
            {
                byte slot = f.Handoffs[i].LocalSlot;
                var applied = f.Applied.Single(a => a.Item1 == slot).Item2;
                var receipt = f.Results[i].Single();
                Check(applied.Operation == actions[i] && applied.Targets.SequenceEqual(Order(actions[i], sizes[i], 2000*i).Targets)
                    && applied.Epoch == f.Epoch && applied.Sequence == 1 && (applied.Formation == null || applied.Formation.Width == 1)
                    && receipt.Player == slot && receipt.Applied == sizes[i] && receipt.Sequence == 1 && receipt.Epoch == f.Epoch,
                    "sealed source, immutable targets, callback role and private receipt " + slot);
            }
            var point = Order((Operation)30);
            point.X = 17;
            point.Z = -13;
            f.Guest.Submit(point);
            var invalid = Order(Operation.AttackTarget);
            invalid.Target = 19;
            f.Guest.Submit(invalid);
            f.Guest.Submit(new CommandEnvelope { Operation = Operation.Build, Build = new BuildRequest { ObjectId = 1 } });
            Wait(() => f.Results[1].Count == 4, f.Pump);
            Check(f.Results[1][1].Sequence == 2 && f.Results[1][2].Code == ResultCode.InvalidTarget &&
                f.Results[1][3].Created.Single() == 77 && f.Results.Where((list, i) => i != 1).All(x => x.Count == 1),
                "point attack, target rejection and building receipt delivered only to sender");
            f.Host.Submit(Order(Operation.Move));
            f.Handoffs[5].Transport.Dispose();
            Wait(() => f.Handoffs[0].Transport.ActiveMask != 63, f.PollHost);
            Reject<IOException>(f.Host.Boundary, "membership change stops pending host order");
            Check(f.Host.Frozen && !f.Host.Submit(Order(Operation.Stop)) && f.Applied.Count == 9, "cannot continue with smaller party");
        }
    }

    static void Validation()
    {
        using (var f = new Party(2))
        {
            Reject<InvalidDataException>(() => new BattleCommands(f.Handoffs[1], () => true,
                (c, slot) => new CommandResult(), r => { }), "no guest commit adapter");
            Reject<InvalidDataException>(() => new BattleCommands(f.Handoffs[0], () => true, null, r => { }),
                "host requires a commit adapter");
            var order = Order(Operation.Stop);
            order.Epoch = f.Epoch;
            order.Sequence = 1;
            var request = ArmyCommandPackets.Split(order).Single();
            var response = new Packet { Kind = MessageKind.Result, Epoch = f.Epoch,
                Result = new CommandResult { Player = 1, Epoch = f.Epoch, Sequence = 1, HostOrder = 1 } };
            Reject<InvalidDataException>(() => f.Host.Receive(Channel.Control, response), "forged guest receipt refused");
            Reject<InvalidDataException>(() => f.Guest.Receive(Channel.Control, request), "host cannot request guest simulation");
            Reject<InvalidDataException>(() => f.Host.Receive(Channel.State, request), "wrong channel");
            Reject<InvalidDataException>(() => f.Guest.Receive(Channel.Control, response), "receipt before submit");
            Check(!f.Guest.Receive(Channel.Control, new Packet { Kind = MessageKind.TimeState }), "clock packet left for owner");
            request.Epoch++;
            Reject<InvalidDataException>(() => f.Host.Receive(Channel.Control, request), "future epoch");
            request.Epoch = f.Epoch - 1;
            Check(f.Host.Receive(Channel.Control, request), "obsolete generation ignored");
            request.Epoch = f.Epoch;
            Reject<InvalidDataException>(() => f.Guest.Submit(Order(Operation.Sandbox)), "no sandbox command bypass");
            var bad = Order(Operation.Move);
            bad.X = float.NaN;
            Reject<InvalidDataException>(() => f.Guest.Submit(bad), "invalid movement");
            var duplicate = Order(Operation.Defend, 2);
            duplicate.Targets[1] = duplicate.Targets[0];
            Reject<InvalidDataException>(() => f.Host.Submit(duplicate), "duplicate unit IDs");
            f.Enabled[1] = false;
            Check(!f.Guest.Submit(order), "local blocked input does not consume sequence");
            f.Enabled[1] = true;
            f.Guest.Submit(order);
            Reject<InvalidDataException>(() => f.Guest.Receive(Channel.Control, response), "receipt before actual send");
            f.Enabled[0] = false;
            Wait(() => f.Results[1].Count == 1, f.Pump);
            Check(f.Results[1][0].Code == ResultCode.NotRunning && f.Applied.Count == 0, "host gate consumes sequence without execution");
            f.Enabled[0] = true;
            f.Handoffs[1].Transport.Send(Channel.Control, Protocol.Encode(request, 6));
            Wait(() => f.Packets == 2, f.Pump);
            Check(f.Applied.Count == 0 && f.Results[1].Count == 1, "duplicate packet cannot reissue an old command");
            request.Command.Sequence = 3;
            f.Handoffs[1].Transport.Send(Channel.Control, Protocol.Encode(request, 6));
            Reject<InvalidDataException>(() => Wait(() => false, f.Pump), "gap rejected before callback");
            f.Guest.Submit(Order(Operation.ToggleHold));
            f.Guest.Boundary();
            Wait(() => f.Packets == 3, f.PollHost);
            f.Enabled[0] = false;
            Wait(() => f.Results[1].Count == 2, f.Pump);
            Check(f.Results[1][1].Code == ResultCode.NotRunning && f.Applied.Count == 0, "authorization rechecked at commit");
            f.Enabled[0] = true;
            f.Guest.Submit(Order(Operation.AttackTarget));
            Wait(() => f.Results[1].Count == 3, f.Pump);
            Check(f.Results[1][2].Sequence == 3 && f.Applied.Count == 1, "legal next action still works");
            response.Result.Player = 2;
            Reject<InvalidDataException>(() => f.Guest.Receive(Channel.Control, response), "wrong recipient");
            response.Result.Player = 1;
            response.Result.Epoch++;
            Reject<InvalidDataException>(() => f.Guest.Receive(Channel.Control, response), "nested result epoch");
            f.Guest.Freeze();
            Check(f.Guest.Frozen && !f.Guest.Submit(order), "terminal command freeze");
        }
    }

    static void Disband()
    {
        using(var f=new Party(2))
        {
            foreach(var input in f.Commands)
            {
                var ids=Enumerable.Range(1,193).Select(i=>(ulong)i).ToArray();
                ids[192]=1;
                Check(!input.SubmitDisband(ids) && !input.SubmitDisband(new ulong[50000]) &&
                    input.SubmittedSequence==0,"invalid disband cannot queue a prefix");
                ids[192]=193;
                Check(input.SubmitDisband(ids) && input.SubmittedSequence==3,"one confirmed selection admits three chunks");
                ids[0]=999;
            }
            Wait(()=>f.Results.All(r=>r.Count==3),f.Pump);
            foreach(var player in new byte[]{0,1})
            {
                var parts=f.Applied.Where(p=>p.Item1==player).Select(p=>p.Item2).ToArray();
                Check(parts.All(p=>p.Operation==Operation.Disband) &&
                    parts.Select(p=>p.Targets.Length).SequenceEqual(new[]{96,96,1}) &&
                    parts.SelectMany(p=>p.Targets).SequenceEqual(Enumerable.Range(1,193).Select(i=>(ulong)i)),
                    "disband preserves targets and order "+player);
            }
        }
    }

    static void Limits()
    {
        using (var f = new Party(2))
        {
            var order = Order(Operation.Stop, 100000);
            f.Host.Submit(order);
            f.Host.Submit(order);
            Reject<InvalidDataException>(() => f.Host.Submit(Order(Operation.Stop)), "200000 queued host target budget");
            for (int i = 0; i < 4; ++i) f.Guest.Submit(order);
            Reject<InvalidDataException>(() => f.Guest.Submit(order), "guest frame budget rejects oversized backlog");
            f.Fail = true;
            Reject<InvalidDataException>(f.Host.Boundary, "missing world result is fatal");
            Check(f.Host.Frozen && f.Results.All(x => x.Count == 0), "no false success on callback failure");
        }
    }

    static void Main()
    {
        Console.WriteLine("Runtime " + Environment.Version);
        SixPlayer();
        Disband();
        Validation();
        Limits();
        Console.WriteLine("Checks passed " + checks);
    }
}
