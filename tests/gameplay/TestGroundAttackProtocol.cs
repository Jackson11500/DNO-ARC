using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DnoCoop.Core;
using DnoCoop.Transport;

// Uses the production validator, codec, sequencer and transport admission path.
// No Unity/native simulation and no socket listener are started by this test.
class TestGroundAttackProtocol
{
    const Operation AttackPoint = (Operation)30;
    const uint Epoch = 73;
    static int checks, packets, executions;
    static void Check(bool value, string label) { checks++; if (!value) throw new Exception(label); }
    static void Reject(Action action, string label)
    {
        bool rejected = false;
        try { action(); } catch (InvalidDataException) { rejected = true; } catch (ArgumentException) { rejected = true; } catch (EndOfStreamException) { rejected = true; }
        Check(rejected, label);
    }
    static CommandEnvelope Command(ulong sequence = 1, int count = 1, ulong first = 1001)
    {
        return new CommandEnvelope { Epoch = Epoch, Sequence = sequence, Operation = AttackPoint,
            X = -125.7435f, Z = -14.8097343f, Targets = Enumerable.Range(0, count).Select(i => first + (ulong)i).ToArray() };
    }
    static Packet Packet(CommandEnvelope command) { return new Packet { Kind = MessageKind.Command, Epoch = command.Epoch, Command = command }; }
    static bool BitsEqual(float a, float b) { return BitConverter.ToInt32(BitConverter.GetBytes(a), 0) == BitConverter.ToInt32(BitConverter.GetBytes(b), 0); }
    static void Equal(CommandEnvelope a, CommandEnvelope b, string label)
    {
        Check(a.Epoch == b.Epoch && a.Sequence == b.Sequence && a.Operation == b.Operation && a.Mode == b.Mode &&
            a.Target == b.Target && a.Targets.SequenceEqual(b.Targets) && BitsEqual(a.X, b.X) && BitsEqual(a.Z, b.Z) &&
            BitsEqual(a.DirectionX, b.DirectionX) && BitsEqual(a.DirectionZ, b.DirectionZ), label);
        Check(b.Formation == null && b.Training == null && b.Build == null && b.Research == null && b.Market == null &&
            b.Management == null && b.TowerSwap == null && b.Skill == null && b.Spell == null && b.Sandbox == null, label + " has no auxiliary payload");
    }
    static CommandEnvelope Wire(CommandEnvelope command, UdpTransport transport)
    {
        var packet = Packet(command); Protocol.ValidateCommand(command);
        Check(PacketChannels.Expected(packet) == Channel.Control, "point orders use reliable control channel");
        byte[] encoded = Protocol.Encode(packet, 6); packets++;
        Check(encoded.Length <= 1000, "point order fits existing transport payload bound");
        Check(!transport.TrySend(Channel.Control, encoded), "production transport accepts payload but does not send without a peer");
        var decoded = Protocol.Decode(encoded, 6);
        Check(decoded.Kind == MessageKind.Command && decoded.Epoch == command.Epoch, "packet header roundtrip");
        Equal(command, decoded.Command, "point command roundtrip");
        return decoded.Command;
    }
    static void Validation(UdpTransport transport)
    {
        Check(Enum.GetName(typeof(Operation), AttackPoint) == "AttackPoint", "new operation has stable enum name and value 30");
        Check(!Protocol.IsArmyCommand(AttackPoint) && !Protocol.RequiresFormation(AttackPoint), "immediate point orders do not use army movement or formations");
        foreach (float x in new[] { -10000f, -125.7435f, -0f, 0f, 9999.999f, 10000f })
        {
            var command = Command(); command.X = x; command.Z = -x; Wire(command, transport);
        }
        Wire(Command(1, 96), transport);
        var cases = new Dictionary<string, Action<CommandEnvelope>> {
            { "zero epoch", c => c.Epoch = 0 }, { "zero sequence", c => c.Sequence = 0 },
            { "unknown operation", c => c.Operation = (Operation)31 }, { "zero operation", c => c.Operation = 0 },
            { "null selection", c => c.Targets = null }, { "empty selection", c => c.Targets = new ulong[0] },
            { "97 selected units", c => c.Targets = Command(1, 97).Targets }, { "zero unit identity", c => c.Targets[0] = 0 },
            { "duplicate unit identity", c => c.Targets = new ulong[] { 1001, 1001 } },
            { "append unsupported by native point attack", c => c.Mode = CommandMode.Append },
            { "limited movement mode", c => c.Mode = CommandMode.Limited }, { "invalid command mode", c => c.Mode = (CommandMode)3 },
            { "entity target instead of point", c => c.Target = 1002 }, { "direction X", c => c.DirectionX = 0.5f }, { "direction Z", c => c.DirectionZ = -0.5f },
            { "X exceeds map bound", c => c.X = 10000.01f }, { "Z exceeds map bound", c => c.Z = -10000.01f },
            { "NaN X", c => c.X = float.NaN }, { "NaN Z", c => c.Z = float.NaN },
            { "infinite X", c => c.X = float.PositiveInfinity }, { "infinite Z", c => c.Z = float.NegativeInfinity },
            { "NaN direction", c => c.DirectionX = float.NaN }, { "infinite direction", c => c.DirectionZ = float.PositiveInfinity },
            { "formation payload", c => c.Formation = new FormationPlan() }, { "training payload", c => c.Training = new TrainingRequest() },
            { "build payload", c => c.Build = new BuildRequest() }, { "research payload", c => c.Research = new ResearchRequest() },
            { "market payload", c => c.Market = new MarketRequest() }, { "management payload", c => c.Management = new BuildingManagementRequest() },
            { "tower payload", c => c.TowerSwap = new TowerSwapRequest() }, { "skill payload", c => c.Skill = new SkillRequest() },
            { "spell payload", c => c.Spell = new SpellRequest() }, { "sandbox payload", c => c.Sandbox = new SandboxRequest() }
        };
        foreach (var test in cases)
        {
            var command = Command(); test.Value(command);
            Reject(() => Protocol.ValidateCommand(command), "validator rejects " + test.Key);
            Reject(() => Protocol.Encode(Packet(command), 6), "encoder rejects " + test.Key);
        }
        var valid = Command(); byte[] bytes = Protocol.Encode(Packet(valid), 6);
        // Existing command format: 11-byte envelope, epoch, sequence, operation,
        // mode, selection count, selected IDs, entity target, ground coordinates.
        int operationOffset = 11 + 4 + 8; int xOffset = operationOffset + 3 + 8 * valid.Targets.Length + 8;
        Check(bytes[operationOffset] == 30 && BitsEqual(BitConverter.ToSingle(bytes, xOffset), valid.X), "existing wire layout used for malformed-input probes");
        var corrupt = (byte[])bytes.Clone(); corrupt[operationOffset] = 31; Reject(() => Protocol.Decode(corrupt, 6), "decoder rejects unknown operation");
        corrupt = (byte[])bytes.Clone(); Array.Copy(BitConverter.GetBytes(float.NaN), 0, corrupt, xOffset, 4); Reject(() => Protocol.Decode(corrupt, 6), "decoder rejects nonfinite point");
        corrupt = (byte[])bytes.Clone(); corrupt[operationOffset + 1] = (byte)CommandMode.Append; Reject(() => Protocol.Decode(corrupt, 6), "decoder rejects queue-mode injection");
        Reject(() => Protocol.Decode(bytes.Take(bytes.Length - 1).ToArray(), 6), "truncated point command rejected");
        Reject(() => Protocol.Decode(bytes.Concat(new byte[] { 0 }).ToArray(), 6), "trailing point command bytes rejected");
        var mismatch = Packet(valid); mismatch.Epoch++; Reject(() => Protocol.Encode(mismatch, 6), "command and packet epoch must agree");
        var legacy = new CommandEnvelope { Epoch = Epoch, Sequence = 1, Operation = Operation.Sandbox,
            Sandbox = new SandboxRequest { Action = SandboxAction.AddResource, Amount = 1 } };
        var legacyDecoded = Protocol.Decode(Protocol.Encode(Packet(legacy), 6), 6).Command;
        Check(legacyDecoded.Operation == Operation.Sandbox && legacyDecoded.Sandbox.Amount == 1, "previous operation 29 remains valid");
        Reject(() => transport.TrySend(Channel.Control, new byte[1001]), "transport still rejects oversize payloads");
    }
    static void Sequencing(UdpTransport transport)
    {
        var sequencer = new CommandSequencer(Epoch, 6); ulong hostOrder = 0;
        Func<CommandEnvelope, CommandResult> commit = command => { executions++; return new CommandResult { Code = ResultCode.Committed, Applied = command.Targets.Length }; };
        for (byte slot = 0; slot < 6; slot++)
        {
            var command = Wire(Command(), transport);
            var wrongEpoch = command.Freeze(); wrongEpoch.Epoch++;
            int before = executions; Check(sequencer.Execute(slot, wrongEpoch, commit).Code == ResultCode.WrongEpoch && executions == before, "wrong epoch does not commit or consume seat sequence");
            var result = sequencer.Execute(slot, command, commit);
            Check(result.Code == ResultCode.Committed && result.Player == slot && result.Sequence == 1 && result.Epoch == Epoch && result.HostOrder == ++hostOrder && result.Applied == 1, "each authenticated source seat owns an independent sequence");
            var resultWire = Protocol.Decode(Protocol.Encode(new Packet { Kind = MessageKind.Result, Epoch = Epoch, Result = result }, 6), 6).Result;
            Check(resultWire.Player == slot && resultWire.HostOrder == result.HostOrder && resultWire.Sequence == 1, "result wire retains source seat and host order");
            before = executions;
            Check(ReferenceEquals(sequencer.Execute(slot, command.Freeze(), commit), result) && executions == before, "duplicate returns cached result without firing twice");
            var changedReplay = command.Freeze(); changedReplay.X += 1;
            Check(ReferenceEquals(sequencer.Execute(slot, changedReplay, commit), result) && executions == before, "same seat and sequence cannot inject a second point");
            Check(sequencer.Execute(slot, Command(3), commit).Code == ResultCode.SequenceGap && executions == before, "future sequence is not executed");
            var malformed = Command(2); malformed.Operation = (Operation)31;
            Reject(() => sequencer.Execute(slot, malformed, commit), "invalid operation cannot consume sequence");
            var second = sequencer.Execute(slot, Command(2), commit);
            Check(second.Code == ResultCode.Committed && second.HostOrder == ++hostOrder && executions == before + 1, "next valid point executes after rejected gap/malformed command");
        }
        Reject(() => sequencer.Execute(6, Command(), commit), "seventh source seat rejected");
        var rejects = new CommandSequencer(Epoch, 6); int rejectedCalls = 0;
        var rejected = rejects.Execute(5, Command(), c => { rejectedCalls++; return new CommandResult { Code = ResultCode.InvalidTarget }; });
        Check(rejects.Execute(5, Command(), c => { throw new Exception("duplicate invalid native target executed"); }) == rejected && rejectedCalls == 1,
            "authoritative invalid-unit result also deduplicates");
    }
    static void Batches(UdpTransport transport)
    {
        // Fixture supplies three already-captured batches. The adapter owns
        // selection/chunk creation; this test does not duplicate that policy.
        var batches = new[] { Command(1, 96, 1), Command(2, 96, 97), Command(3, 9, 193) };
        var expected = Enumerable.Range(1, 201).Select(i => (ulong)i).ToArray();
        var restored = new List<ulong>(); var sequencer = new CommandSequencer(Epoch, 6);
        for (int i = 0; i < batches.Length; i++)
        {
            var batch = batches[i]; var frozen = batch.Freeze(); var packaged = ArmyCommandPackets.Split(batch).ToArray();
            Check(packaged.Length == 1 && packaged[0].Kind == MessageKind.Command, "bounded immediate batch uses ordinary command packet");
            batch.Targets[0] = 99999; Equal(packaged[0].Command, frozen, "packet packaging owns immutable selection copy");
            var decoded = Wire(packaged[0].Command, transport); Equal(decoded, frozen, "each batch retains identical attack point and exact unit membership");
            var assembly = new ArmyCommandAssembler(Epoch); var accepted = assembly.Accept(Packet(decoded), 0);
            Check(!assembly.Pending && accepted != null, "bounded point command needs no multipart army state");
            var result = sequencer.Execute(5, accepted, c => { restored.AddRange(c.Targets); return new CommandResult { Code = ResultCode.Committed, Applied = c.Targets.Length }; });
            Check(result.Sequence == (ulong)i + 1 && result.Applied == frozen.Targets.Length, "batch has its own contiguous authoritative sequence");
            sequencer.Execute(5, accepted, c => { throw new Exception("duplicate batch committed"); });
        }
        Check(restored.SequenceEqual(expected), "all 201 captured units survive codec/sequencer without loss, overlap or replay");
        var header = new Packet { Kind = MessageKind.CommandBegin, Epoch = Epoch, Command = Command(1, 96), CommandTargetCount = 97 };
        Reject(() => ArmyCommandPackets.ValidateHeader(header.Command, header.CommandTargetCount), "point command cannot impersonate a multipart army header");
        Reject(() => Protocol.Encode(header, 6), "wire does not allow point header to bypass 96-unit bound");
    }
    static void Main()
    {
        try
        {
            using (var transport = new UdpTransport()) { Validation(transport); Sequencing(transport); Batches(transport); }
            Console.WriteLine("PASS ground attack protocol: " + checks + " assertions, " + packets + " codec roundtrips, " + executions + " authoritative commits across six source seats; production Core/Transport, no socket/game started.");
        }
        catch (Exception e) { Console.WriteLine(e); Environment.ExitCode = 1; }
    }
}
