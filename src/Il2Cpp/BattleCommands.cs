using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using DnoCoop.Core;
using DnoCoop.Transport;

namespace DnoCoop.Il2Cpp
{
    // Command transport for a sealed party. Only the host supplies a native
    // commit callback. The owner routes control packets during transport.Poll.
    public sealed class BattleCommands
    {
        const int MaxCommands = 512, MaxTargets = 200000;
        const int MaxFrames = 4194304 / 1000, FramesPerPoll = 8, ReliableLimit = 128;
        struct Work
        {
            public CommandEnvelope Command;
            public byte Player;
            public bool Allowed;
        }
        struct Frame
        {
            public byte[] Bytes;
            public ulong FinalSequence;
        }
        readonly UdpTransport transport;
        readonly byte local;
        readonly uint epoch;
        readonly int mask;
        readonly Func<bool> canCommand;
        readonly Func<CommandEnvelope, byte, CommandResult> commit;
        readonly Action<CommandResult> observe;
        readonly Stopwatch clock = Stopwatch.StartNew();
        readonly Queue<Work> commands = new Queue<Work>();
        readonly Queue<Frame> outbound = new Queue<Frame>();
        readonly Queue<CommandResult> replies = new Queue<CommandResult>();
        readonly CommandSequencer sequencer;
        readonly ArmyCommandAssembler[] armies;
        readonly bool[] allowed;
        readonly ulong[] received;
        ulong submitted, sent, acknowledged, lastOrder;
        int targets;
        bool processing;

        public bool Frozen { get; private set; }
        internal ulong SubmittedSequence { get { return submitted; } }

        public BattleCommands(LobbyHandoff handoff, Func<bool> canCommand,
            Func<CommandEnvelope, byte, CommandResult> commit, Action<CommandResult> observe)
        {
            if (handoff == null || handoff.Transport == null || handoff.Selection == null)
                throw new ArgumentNullException("handoff");
            if (canCommand == null) throw new ArgumentNullException("canCommand");
            if (observe == null) throw new ArgumentNullException("observe");
            handoff.Selection.Validate();
            local = handoff.LocalSlot;
            transport = handoff.Transport;
            if (handoff.SoloStart || !handoff.Party || local >= 6 || (local == 0) != transport.PartyHost ||
                (commit != null) != transport.PartyHost || handoff.Pending.Count != 0)
                throw new InvalidDataException("Invalid command authority or party");
            epoch = handoff.Selection.Epoch;
            mask = transport.ActiveMask;
            this.canCommand = canCommand;
            this.commit = commit;
            this.observe = observe;
            if (local == 0)
            {
                int capacity = transport.PlayerCapacity;
                if (mask <= 1 || (mask >> capacity) != 0)
                    throw new InvalidDataException("Invalid command party mask");
                sequencer = new CommandSequencer(epoch, capacity);
                armies = new ArmyCommandAssembler[capacity];
                received = new ulong[capacity];
                allowed = new bool[capacity];
                for (int i = 1; i < capacity; ++i)
                    if ((mask & (1 << i)) != 0) armies[i] = new ArmyCommandAssembler(epoch);
            }
            CheckParty();
        }

        void CheckParty()
        {
            if (!transport.Connected || (local == 0 && (transport.ActiveMask != mask ||
                transport.AllowIncoming || transport.WaitingSlot != 0)))
            {
                Freeze();
                throw new IOException("Command party changed during play");
            }
        }

        // The caller can provide an unstamped local intent. Ownership and
        // sequence fields are assigned only on the private, frozen copy.
        public bool Submit(CommandEnvelope intent)
        {
            if (Frozen || processing) return false;
            CheckParty();
            if (!canCommand()) return false;
            if (intent == null || intent.Targets == null || intent.Targets.Length > 100000 ||
                intent.Operation == Operation.Sandbox || intent.Sandbox != null)
                throw new InvalidDataException("Expected a regular command");
            ulong sequence = checked(submitted + 1);
            if ((intent.Epoch != 0 && intent.Epoch != epoch) ||
                (intent.Sequence != 0 && intent.Sequence != sequence))
                throw new InvalidDataException("Unexpected local command identity");
            var value = intent.Freeze();
            value.Epoch = epoch;
            value.Sequence = sequence;
            if (local == 0)
            {
                Protocol.ValidateCommand(value);
                Queue(0, value, true);
            }
            else
            {
                if (submitted - acknowledged >= MaxCommands)
                    throw new InvalidDataException("Too many outstanding commands");
                // Admission must be atomic, including all fragments of a large formation.
                var frames = new List<byte[]>();
                foreach (var packet in ArmyCommandPackets.Split(value))
                {
                    if (outbound.Count + frames.Count >= MaxFrames)
                        throw new InvalidDataException("Outgoing command budget exceeded");
                    frames.Add(Protocol.Encode(packet, 6));
                }
                for (int i = 0; i < frames.Count; ++i)
                    outbound.Enqueue(new Frame { Bytes = frames[i], FinalSequence = i == frames.Count - 1 ? sequence : 0 });
            }
            submitted = sequence;
            return true;
        }

        // Disband is a regular p103 command with at most 96 targets. Validate
        // and reserve the whole click before admitting any subcommand.
        internal bool SubmitDisband(ulong[] ids)
        {
            if(Frozen || processing || ids==null || ids.Length==0 || ids.Length>Protocol.MaxArmyTargets)return false;
            CheckParty();
            if(!canCommand())return false;
            int count=(ids.Length+Protocol.MaxTargets-1)/Protocol.MaxTargets;
            if(count>MaxCommands || submitted>ulong.MaxValue-(ulong)count ||
                (local==0 ? commands.Count+count>MaxCommands || targets+ids.Length>MaxTargets :
                submitted-acknowledged>(ulong)(MaxCommands-count) || outbound.Count+count>MaxFrames))return false;
            var seen=new HashSet<ulong>();
            foreach(ulong id in ids)if(id==0 || !seen.Add(id))return false;
            var parts=new CommandEnvelope[count];
            var frames=new byte[count][];
            for(int i=0;i<count;++i)
            {
                int offset=i*Protocol.MaxTargets;
                var batch=new ulong[Math.Min(Protocol.MaxTargets,ids.Length-offset)];
                Array.Copy(ids,offset,batch,0,batch.Length);
                parts[i]=new CommandEnvelope{Operation=Operation.Disband,Epoch=epoch,
                    Sequence=submitted+(ulong)i+1,Targets=batch};
                Protocol.ValidateCommand(parts[i]);
                if(local!=0)frames[i]=Protocol.Encode(new Packet{Kind=MessageKind.Command,Epoch=epoch,Command=parts[i]},6);
            }
            for(int i=0;i<count;++i)
            {
                if(local==0)Queue(0,parts[i],true);
                else outbound.Enqueue(new Frame{Bytes=frames[i],FinalSequence=parts[i].Sequence});
            }
            submitted+=(ulong)count;
            return true;
        }

        void Queue(byte player, CommandEnvelope command, bool permitted)
        {
            if (commands.Count >= MaxCommands || command.Targets.Length > MaxTargets - targets)
                throw new InvalidDataException("Command backlog exceeded");
            commands.Enqueue(new Work { Player = player, Command = command, Allowed = permitted });
            targets += command.Targets.Length;
            received[player] = command.Sequence;
        }

        public bool Receive(Channel channel, Packet packet)
        {
            if (packet == null) throw new ArgumentNullException("packet");
            bool result = packet.Kind == MessageKind.Result;
            if (!result && packet.Kind != MessageKind.Command && packet.Kind != MessageKind.CommandBegin &&
                packet.Kind != MessageKind.CommandTargets) return false;
            if (Frozen || packet.Epoch < epoch) return true;
            if (channel != Channel.Control || packet.Epoch != epoch || result != (local != 0))
                throw new InvalidDataException("Unexpected command direction, channel or epoch");
            CheckParty();
            if (result) ReceiveResult(packet);
            else ReceiveCommand(transport.SourceSlot, packet);
            return true;
        }

        void ReceiveCommand(byte player, Packet packet)
        {
            if (player == 0 || player >= armies.Length || armies[player] == null)
                throw new InvalidDataException("Command without an authenticated party slot");
            bool chunk = packet.Kind == MessageKind.CommandTargets;
            if (chunk ? packet.CommandTargets == null :
                packet.Command == null || packet.Command.Epoch != epoch ||
                packet.Command.Operation == Operation.Sandbox || packet.Command.Sandbox != null)
                throw new InvalidDataException("Invalid regular command payload");
            ulong sequence = chunk ? packet.CommandTargets.Sequence : packet.Command.Sequence;
            if (sequence == 0) throw new InvalidDataException("Zero command sequence");
            if (sequence <= received[player]) return;
            if (sequence != received[player] + 1) throw new InvalidDataException("Command sequence gap");
            var assembler = armies[player];
            bool permitted = (!assembler.Pending || allowed[player]) && canCommand();
            var complete = assembler.Accept(packet, clock.Elapsed.TotalSeconds);
            allowed[player] = permitted;
            if (complete != null) Queue(player, complete, permitted);
        }

        void ReceiveResult(Packet packet)
        {
            var value = packet.Result;
            if (value == null || value.Player != local || value.Epoch != epoch || value.Sequence == 0 ||
                value.Sequence > sent || value.HostOrder == 0)
                throw new InvalidDataException("Unmatched command result");
            if (value.Sequence <= acknowledged) return;
            if (value.Sequence != acknowledged + 1 || value.HostOrder <= lastOrder || replies.Count >= MaxCommands)
                throw new InvalidDataException("Unexpected result order or backlog");
            // Reuse the codec's nested order, building and wall checks, and
            // separate the queued result from the caller's mutable arrays.
            replies.Enqueue(Protocol.Decode(Protocol.Encode(packet, 6), 6).Result);
            acknowledged = value.Sequence;
            lastOrder = value.HostOrder;
        }

        // Called after the clock boundary, including during manual pause.
        // The owner's permission callback independently guards movies and loads.
        public void Boundary()
        {
            if (Frozen || processing) return;
            processing = true;
            try
            {
                CheckParty();
                if (local == 0)
                {
                    double now = clock.Elapsed.TotalSeconds;
                    for (int i = 1; i < armies.Length; ++i)
                    {
                        if (armies[i] == null || !armies[i].Pending) continue;
                        armies[i].Tick(now);
                        if (!canCommand()) allowed[i] = false;
                    }
                    int budget = FramesPerPoll * armies.Length;
                    while (commands.Count != 0 && budget-- > 0 && transport.ReliableQueued(Channel.Control) < ReliableLimit)
                    {
                        var work = commands.Dequeue();
                        targets -= work.Command.Targets.Length;
                        CheckParty();
                        var result = sequencer.Execute(work.Player, work.Command, command => {
                            if (!work.Allowed || !canCommand()) return new CommandResult { Code = ResultCode.NotRunning };
                            // The adapter may alter its copy, never the sequencer's key.
                            var reply = commit(command.Freeze(), work.Player);
                            if (reply == null) throw new InvalidDataException("Missing native command result");
                            return reply;
                        });
                        if (Frozen) return;
                        CheckParty();
                        if (result.HostOrder == 0) throw new InvalidDataException("Uncommitted command sequence");
                        var bytes = Protocol.Encode(new Packet { Epoch = epoch, Kind = MessageKind.Result, Result = result }, 6);
                        if (work.Player == 0) observe(Protocol.Decode(bytes, 6).Result);
                        else if (!transport.SendTo(work.Player, Channel.Control, bytes))
                            throw new IOException("Cannot deliver command result");
                    }
                }
                else
                {
                    while (replies.Count > 0) observe(replies.Dequeue());
                    int budget = Math.Min(FramesPerPoll, ReliableLimit - transport.ReliableQueued(Channel.Control));
                    while (outbound.Count > 0 && budget-- > 0)
                    {
                        var frame = outbound.Dequeue();
                        transport.Send(Channel.Control, frame.Bytes);
                        if (frame.FinalSequence != 0) sent = frame.FinalSequence;
                    }
                }
                CheckParty();
            }
            catch { Freeze(); throw; }
            finally { processing = false; }
        }

        public void Freeze()
        {
            if (Frozen) return;
            Frozen = true;
            commands.Clear();
            outbound.Clear();
            replies.Clear();
            targets = 0;
            if (armies != null)
                foreach (var assembler in armies) if (assembler != null) assembler.Clear();
        }
    }
}
