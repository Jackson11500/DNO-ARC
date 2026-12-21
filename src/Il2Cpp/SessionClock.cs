using System;
using System.Collections.Generic;
using System.IO;
using DnoCoop.Core;
using DnoCoop.Transport;

namespace DnoCoop.Il2Cpp
{
    // One main-thread clock per sealed, loaded party. The owner polls and
    // disposes the transport. Simulation gates remain the world adapter's job.
    public sealed class SessionClock
    {
        struct Pending
        {
            public byte Slot;
            public bool Allowed;
            public SessionTimeRequest Request;
            public SessionTimeState Snapshot;
        }

        readonly UdpTransport transport;
        readonly uint epoch;
        readonly int mask;
        readonly Func<bool> canControl;
        readonly Action<SessionTimeState, bool> apply;
        readonly Queue<Pending> pending = new Queue<Pending>();
        readonly SessionTimeAuthority authority;
        readonly ulong[] received, approved;
        ulong localSequence;
        SessionTimeState lastQueued;
        bool applying;

        public SessionTimeState State { get; private set; }
        public bool Frozen { get; private set; }
        // A manual pause and a queued resume may arrive in the same Poll.
        // Keep later requests in FIFO until the host has all frame receipts.
        internal Func<bool> HoldingPause;

        public SessionClock(LobbyHandoff handoff, SessionTimeState initial,
            Func<bool> canControl, Action<SessionTimeState, bool> apply)
        {
            if (handoff == null || handoff.Transport == null || handoff.Selection == null)
                throw new ArgumentNullException("handoff");
            if (canControl == null) throw new ArgumentNullException("canControl");
            if (apply == null) throw new ArgumentNullException("apply");
            handoff.Selection.Validate();
            initial.Validate();
            transport = handoff.Transport;
            if (handoff.SoloStart || !handoff.Party || handoff.LocalSlot >= 6 ||
                transport.PartyHost != (handoff.LocalSlot == 0) || handoff.Pending.Count != 0 ||
                !initial.Paused || initial.Version != 1)
                throw new InvalidDataException("Expected a synchronized, paused party handoff");
            epoch = handoff.Selection.Epoch;
            mask = transport.ActiveMask;
            if (transport.PartyHost)
            {
                if (mask <= 1 || (mask >> transport.PlayerCapacity) != 0)
                    throw new InvalidDataException("Invalid initial clock party");
                authority = new SessionTimeAuthority(initial.Speed, initial.LastSpeed);
                received = new ulong[transport.PlayerCapacity];
                approved = new ulong[transport.PlayerCapacity];
            }
            this.canControl = canControl;
            this.apply = apply;
            lastQueued = initial;
            CheckParty();
            Publish(initial);
        }

        void CheckParty()
        {
            if (!transport.Connected || (authority != null && (transport.ActiveMask != mask ||
                transport.WaitingSlot != 0 || transport.AllowIncoming)))
            {
                Freeze();
                throw new IOException("Clock party changed during play");
            }
        }

        void Publish(SessionTimeState next)
        {
            State = next;
            applying = true;
            try { apply(next, authority != null); }
            finally { applying = false; }
        }

        // A guest cannot change even its displayed speed before the host replies.
        public bool Request(SessionTimeAction action)
        {
            if (Frozen || applying) return false;
            CheckParty();
            if (!canControl()) return false;
            var request = new SessionTimeRequest { Sequence = checked(localSequence + 1), Action = action };
            request.Validate();
            if (authority != null) EnqueueRequest(0, request);
            else
            {
                try
                {
                    transport.Send(Channel.Control, Protocol.Encode(new Packet {
                        Kind = MessageKind.TimeRequest, Epoch = epoch, TimeRequest = request
                    }));
                }
                catch { Freeze(); throw; }
            }
            localSequence = request.Sequence;
            return true;
        }

        // Called synchronously inside UdpTransport.Received, where SourceSlot
        // identifies the actual sender. A packet field cannot choose a player.
        public bool Receive(Channel channel, Packet packet)
        {
            if (packet == null) throw new ArgumentNullException("packet");
            if (packet.Kind != MessageKind.TimeRequest && packet.Kind != MessageKind.TimeState) return false;
            if (Frozen || packet.Epoch < epoch) return true;
            if (packet.Epoch != epoch || channel != Channel.Control ||
                (packet.Kind == MessageKind.TimeRequest) != (authority != null))
                throw new InvalidDataException("Unexpected time control direction, channel or epoch");
            CheckParty();
            if (authority != null)
            {
                byte sender = transport.SourceSlot;
                if (sender == 0 || sender >= received.Length || (mask & (1 << sender)) == 0)
                    throw new InvalidDataException("Unrecognized time control sender");
                EnqueueRequest(sender, packet.TimeRequest);
            }
            else
            {
                var next = packet.TimeState;
                next.Validate();
                // These are complete snapshots. Never rewind or apply an
                // already observed version twice, including within one poll.
                if (next.Version == lastQueued.Version &&
                    (next.Speed != lastQueued.Speed || next.LastSpeed != lastQueued.LastSpeed))
                    throw new InvalidDataException("Conflicting time state version");
                if (next.Version <= lastQueued.Version) return true;
                Enqueue(new Pending { Snapshot = next });
                lastQueued = next;
            }
            return true;
        }

        void EnqueueRequest(byte slot, SessionTimeRequest request)
        {
            request.Validate();
            if (request.Sequence <= received[slot]) return;
            if (request.Sequence != received[slot] + 1)
                throw new InvalidDataException("Session control sequence gap");
            Enqueue(new Pending { Slot = slot, Request = request, Allowed = canControl() });
            received[slot] = request.Sequence;
        }

        void Enqueue(Pending value)
        {
            if (pending.Count >= 128) throw new InvalidDataException("Session control backlog exceeded");
            pending.Enqueue(value);
        }

        // Apply in host FIFO order at the world boundary, before gameplay
        // commands. A movie or load barrier must not replay a deferred resume.
        public void Boundary()
        {
            if (Frozen || applying) return;
            try
            {
                CheckParty();
                while (pending.Count != 0)
                {
                    if(authority!=null && HoldingPause!=null && HoldingPause()) break;
                    var item = pending.Dequeue();
                    if (authority == null) Publish(item.Snapshot);
                    else
                    {
                        if (item.Allowed && canControl())
                        {
                            // A blocked wire request consumes its sequence but
                            // must not advance the authoritative clock version.
                            var request = item.Request;
                            request.Sequence = checked(++approved[item.Slot]);
                            if (authority.Apply(item.Slot, request) != ResultCode.Committed)
                                throw new InvalidDataException("Time authority rejected a validated request");
                            Publish(authority.State);
                        }
                        if (Frozen) return;
                        transport.Send(Channel.Control, Protocol.Encode(new Packet {
                            Kind = MessageKind.TimeState, Epoch = epoch, TimeState = State
                        }));
                    }
                    CheckParty();
                }
            }
            catch { Freeze(); throw; }
        }

        // Terminal for this generation. A disconnected guest only freezes its
        // local view and cannot invent a newer authoritative state or resume.
        public void Freeze()
        {
            if (Frozen) return;
            Frozen = true;
            pending.Clear();
            var state = State;
            if (state.Paused) return;
            if (authority != null) state = authority.PauseForDisconnect();
            else { state.LastSpeed = state.Speed; state.Speed = 0; }
            Publish(state);
        }
    }
}
