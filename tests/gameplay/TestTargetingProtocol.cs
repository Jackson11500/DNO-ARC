using System;
using System.IO;
using System.Linq;
using DnoCoop.Core;
using DnoCoop.Transport;

// Test the released codec, multipart assembly and sequencing. No Unity world or socket.
class TestTargetingProtocol
{
    const uint Epoch = 112;
    const int Seats = 6;
    static int checks, packets, commits;
    static readonly Operation[] Operations = { Operation.Defend, Operation.DefendPriority, Operation.AttackMove, Operation.AttackTarget };

    static void Check(bool ok, string label)
    {
        checks++;
        if (!ok) throw new Exception(label);
    }
    static void Reject(Action action, string label)
    {
        bool rejected = false;
        try { action(); }
        catch (InvalidDataException) { rejected = true; }
        catch (ArgumentOutOfRangeException) { rejected = true; }
        Check(rejected, label);
    }
    static CommandEnvelope Order(Operation op, int count, ulong sequence = 1, CommandMode mode = CommandMode.Replace)
    {
        var c = new CommandEnvelope {
            Epoch = Epoch, Sequence = sequence, Operation = op, Mode = mode,
            Targets = Enumerable.Range(0, count).Select(i => 0x100000000UL + (ulong)i).ToArray()
        };
        if (op == Operation.AttackTarget) c.Target = 0x200000005UL;
        if (op == Operation.AttackMove)
        {
            c.X = -27.625f; c.Z = 130.5f; c.DirectionX = .6f; c.DirectionZ = -.8f;
            c.Formation = new FormationPlan {
                Width = Math.Min(count, 8), ReferenceCount = count, Density = .75f,
                Groups = new[] { new FormationGroup { ObjectId = 66, Align = true }, new FormationGroup { ObjectId = 202 } }
            };
        }
        return c;
    }
    static Packet Wire(Packet p, Channel channel, UdpTransport transport)
    {
        var data = Protocol.Encode(p, Seats);
        Check(data.Length <= 1000 && !transport.TrySend(channel, data), "bounded payload admitted without a connected peer");
        var copy = Protocol.Decode(data, Seats);
        Check(copy.Epoch == Epoch && copy.Kind == p.Kind && PacketChannels.Expected(copy) == channel, "roundtrip preserves epoch, kind and channel");
        packets++;
        return copy;
    }
    static CommandEnvelope Roundtrip(CommandEnvelope c, UdpTransport transport)
    {
        var expected = c.Freeze();
        var split = ArmyCommandPackets.Split(c);
        c.Targets[0] = 0;
        if (c.Formation != null) c.Formation.Groups[0].ObjectId = 0;
        var parts = split.Select(p => Wire(p, Channel.Control, transport)).ToArray();
        int n = expected.Targets.Length;
        Check(parts.Length == (n + 95) / 96, "96 units per packet");
        var assembler = new ArmyCommandAssembler(Epoch);
        if (n > 96)
        {
            Check(parts[0].Kind == MessageKind.CommandBegin && parts[0].CommandTargetCount == n, "army header carries total");
            Check(assembler.Accept(parts[0], 1) == null && assembler.PendingTargets == n, "header alone cannot execute");
            Check(assembler.Accept(parts[0], 1) == null, "duplicate header cannot execute");
            for (int i = parts.Length - 1; i > 1; i--)
            {
                Check(assembler.Accept(parts[i], 2) == null && assembler.Accept(parts[i], 2) == null, "out-of-order duplicate cannot fill a gap");
            }
        }
        else Check(parts[0].Kind == MessageKind.Command, "ordinary packet up to 96");
        var actual = assembler.Accept(parts[n > 96 ? 1 : 0], 3);
        Check(!assembler.Pending && actual != null && actual.Sequence == expected.Sequence && actual.Epoch == Epoch &&
              actual.Operation == expected.Operation && actual.Mode == expected.Mode && actual.Append == expected.Append &&
              actual.Targets.SequenceEqual(expected.Targets) && actual.Target == expected.Target, "selection, mode and target roundtrip");
        Check(actual.X == expected.X && actual.Z == expected.Z && actual.DirectionX == expected.DirectionX &&
              actual.DirectionZ == expected.DirectionZ, "point and facing roundtrip");
        var f = expected.Formation;
        var g = actual.Formation;
        Check(f == null ? g == null : g != null && f.ReferenceCount == g.ReferenceCount && f.Width == g.Width &&
              f.Density == g.Density && f.Groups.SequenceEqual(g.Groups), "frozen formation including group order and alignment");
        if (n > 96) Check(assembler.Accept(parts[1], 4) == null && !assembler.Pending, "late target fragment is inert");
        return actual;
    }
    static void Commands(UdpTransport transport)
    {
        var sequencer = new CommandSequencer(Epoch, Seats);
        ulong serial = 0;
        foreach (var op in Operations)
        {
            bool preference = op == Operation.Defend || op == Operation.DefendPriority;
            Check(Protocol.IsArmyCommand(op) && Protocol.IsDefense(op) == preference &&
                  Protocol.RequiresFormation(op) == (op == Operation.AttackMove), "operation contract " + op);
            foreach (int n in new[] { 2, 96, 97, 201 })
                Roundtrip(Order(op, n), transport);
            serial++;
            for (byte slot = 0; slot < Seats; slot++)
            {
                var mode = preference ? CommandMode.Replace : (CommandMode)(slot % 3);
                var order = Roundtrip(Order(op, 201, serial, mode), transport);
                int before = commits;
                // Only the commit outcome is a fixture. Native target eligibility is covered separately.
                Func<CommandEnvelope, CommandResult> commit = accepted => {
                    commits++;
                    return new CommandResult { Code = preference ? ResultCode.Partial : ResultCode.Committed,
                        Applied = accepted.Targets.Length - (preference ? 1 : 0) };
                };
                var stale = order.Freeze(); stale.Epoch--;
                var gap = order.Freeze(); gap.Sequence++;
                Check(sequencer.Execute(slot, stale, commit).Code == ResultCode.WrongEpoch &&
                      sequencer.Execute(slot, gap, commit).Code == ResultCode.SequenceGap && commits == before, "epoch and gap rejected per slot");
                var result = sequencer.Execute(slot, order, commit);
                var replay = sequencer.Execute(slot, order.Freeze(), commit);
                Check(commits == before + 1 && result.HostOrder == (ulong)commits && replay.HostOrder == result.HostOrder &&
                      result.Applied == replay.Applied && result.Code == replay.Code, "one host order per seat and sequence");
                var ack = Wire(new Packet { Epoch = Epoch, Kind = MessageKind.Result, Result = replay }, Channel.Control, transport).Result;
                Check(ack.Player == slot && ack.Epoch == Epoch && ack.Sequence == serial && ack.HostOrder == result.HostOrder &&
                      ack.Code == (preference ? ResultCode.Partial : ResultCode.Committed) && ack.Applied == (preference ? 200 : 201),
                      "cached acknowledgement retains applied count, player, sequence and outcome");
            }
        }
    }
    static void Invalid(Operation op, Action<CommandEnvelope> mutate, string label)
    {
        var order = Order(op, 2);
        mutate(order);
        Reject(() => Protocol.Encode(new Packet { Kind = MessageKind.Command, Epoch = Epoch, Command = order }, Seats), label);
    }
    static void Rejections()
    {
        foreach (var op in Operations)
        {
            Invalid(op, c => c.Targets[1] = c.Targets[0], "duplicate selected id");
            Invalid(op, c => c.Targets[0] = 0, "empty selected id");
            Invalid(op, c => c.Mode = (CommandMode)3, "undefined mode");
            Invalid(op, c => c.Target = op == Operation.AttackTarget ? 0UL : 77UL, "wrong target shape");
            Invalid(op, c => c.Formation = op == Operation.AttackMove ? null : Order(Operation.AttackMove, 2).Formation, "wrong formation shape");
            Invalid(op, c => c.Targets = Order(op, 97).Targets, "missing army header");
        }
        foreach (var op in new[] { Operation.Defend, Operation.DefendPriority })
        {
            Invalid(op, c => c.Mode = CommandMode.Append, "preference cannot queue");
            Invalid(op, c => c.Mode = CommandMode.Limited, "preference cannot use limited movement");
            Invalid(op, c => c.X = 1, "preference cannot carry ground point");
            Invalid(op, c => c.DirectionZ = 1, "preference cannot carry facing");
        }
        Invalid(Operation.AttackMove, c => c.Formation.Groups[1] = c.Formation.Groups[0], "duplicate formation group");
        Invalid(Operation.AttackMove, c => c.Formation.Density = float.NaN, "invalid formation density");
        Invalid(Operation.AttackMove, c => c.X = float.NaN, "invalid ground point");
        var parts = ArmyCommandPackets.Split(Order(Operation.DefendPriority, 193)).ToArray();
        var receiver = new ArmyCommandAssembler(Epoch);
        Reject(() => receiver.Accept(parts[1], 1), "orphan fragment");
        receiver.Accept(parts[0], 1);
        receiver.Accept(parts[1], 2);
        parts[1].CommandTargets.Targets[0] += 1000;
        Reject(() => receiver.Accept(parts[1], 3), "conflicting duplicate fragment");
        parts[2].CommandTargets.Targets[0] = parts[0].Command.Targets[0];
        Reject(() => receiver.Accept(parts[2], 4), "duplicate id across fragments");
    }
    static void Preferences(UdpTransport transport)
    {
        foreach (ulong count in new ulong[] { 0, 2, 100000 })
            Check(Wire(new Packet { Kind = MessageKind.DefenseBegin, Epoch = Epoch, Id = count }, Channel.World, transport).Id == count,
                  "defense baseline size");
        Reject(() => Protocol.Encode(new Packet { Kind = MessageKind.DefenseBegin, Epoch = Epoch, Id = 100001 }, Seats), "oversize baseline");
        // Wire values are filter states, not the corresponding native command parameters.
        ulong version = 50;
        foreach (byte filter in new byte[] { 1, 2, 1, 0, DefensePreferenceRecord.Absent })
        {
            var p = new Packet { Kind = MessageKind.Defense, Epoch = Epoch,
                Defense = new DefensePreferenceRecord { Id = 0x100001111UL, Version = version++, Filter = filter } };
            var copy = Wire(p, Channel.World, transport).Defense;
            Check(copy.Id == p.Defense.Id && copy.Version == p.Defense.Version && copy.Filter == filter, "versioned defense record");
            var bytes = Protocol.Encode(p, Seats);
            bytes[bytes.Length - 1] = 4;
            Reject(() => Protocol.Decode(bytes, Seats), "invalid defense filter on wire");
        }
        Reject(() => new DefensePreferenceRecord { Id = 0, Version = 1, Filter = 1 }.Validate(), "missing defense identity");
        Reject(() => new DefensePreferenceRecord { Id = 1, Version = 0, Filter = 2 }.Validate(), "missing defense version");
    }
    static void Main()
    {
        try
        {
            using (var transport = new UdpTransport()) { Commands(transport); Rejections(); Preferences(transport); }
            Console.WriteLine("PASS targeting protocol. " + checks + " assertions, " + packets + " codec roundtrips, " +
                              commits + " sequenced commits across six slots. No Unity or sockets.");
        }
        catch (Exception e) { Console.WriteLine(e); Environment.ExitCode = 1; }
    }
}
