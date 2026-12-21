using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using DnoCoop.Core;
using DnoCoop.Transport;

namespace DnoCoop.Il2Cpp
{
    // All three callbacks are for a fenced ECS boundary, never transport.Poll.
    // Network IDs come from the reliable baseline / acknowledged birth stream.
    // They are unique for the epoch and never encode a local Entity address.
    public interface IUnitMotionWorld
    {
        // Host only. Capture live, acknowledged actors inside this slice.
        // Preserve HostTime, visual flags, health and the original quaternion.
        IEnumerable<StateRecord> CaptureUnits(ActorCaptureSlice slice);

        // Return the full local entity token (including its generation), or
        // zero if missing/retired. Local tokens never travel over the network.
        ulong UnitGeneration(ulong id);

        // Guest only. Revalidate the token before presenting the sample.
        // Never create actors, apply damage, trigger death or modify visibility
        // simulation. Display/interpolation belong to the native adapter.
        void DisplayUnit(StateRecord state, ulong generation);
    }

    public sealed class UnitMotion
    {
        const int MaximumUnits = 100000, Batch = 9, Burst = 64, PacketsPerSecond = 1024;

        struct Track
        {
            public ulong Generation, Version;
            public float HostTime;
        }

        readonly UdpTransport transport;
        readonly IUnitMotionWorld world;
        readonly Func<bool> ownsWorld;
        readonly bool host;
        readonly int mask, thread;
        readonly uint epoch;
        readonly Stopwatch timer = Stopwatch.StartNew();
        readonly ActorCaptureSchedule schedule = new ActorCaptureSchedule();
        readonly InterestScheduler interest = new InterestScheduler();
        readonly Dictionary<ulong, Track> tracks = new Dictionary<ulong, Track>();
        readonly Dictionary<ulong, StateRecord> pending = new Dictionary<ulong, StateRecord>();
        readonly Queue<ulong> order = new Queue<ulong>();
        double previous, credit = Burst;
        ulong version;
        ulong pauseRevision, receivedRevision;
        readonly Func<StateRecord,bool> admitted;
        bool busy;

        public bool Frozen { get; private set; }
        internal int PendingCount { get { return pending.Count; } }

        public UnitMotion(LobbyHandoff handoff, Func<bool> ownsWorld, IUnitMotionWorld world)
        {
            if (handoff == null || handoff.Transport == null || handoff.Selection == null)
                throw new ArgumentNullException("handoff");
            if (ownsWorld == null) throw new ArgumentNullException("ownsWorld");
            if (world == null) throw new ArgumentNullException("world");
            handoff.Selection.Validate();
            transport = handoff.Transport;
            host = handoff.LocalSlot == 0;
            mask = transport.ActiveMask;
            if (handoff.SoloStart || !handoff.Party || handoff.LocalSlot >= 6 ||
                host != transport.PartyHost || handoff.Pending.Count != 0 ||
                (host && (mask <= 1 || (mask >> transport.PlayerCapacity) != 0)))
                throw new InvalidDataException("Invalid motion party");
            epoch = handoff.Selection.Epoch;
            thread = Thread.CurrentThread.ManagedThreadId;
            this.ownsWorld = ownsWorld;
            this.world = world;
            CheckParty();
        }

        // In a new-map session the reliable birth owns revision one. The
        // admission check reads the managed roster only, never a native token.
        internal UnitMotion(LobbyHandoff handoff, Func<bool> ownsWorld, IUnitMotionWorld world,
            Func<StateRecord,bool> admitted) : this(handoff,ownsWorld,world)
        {
            if (admitted==null) throw new ArgumentNullException("admitted");
            this.admitted=admitted;
            version=1;
        }

        void CheckParty()
        {
            if (Thread.CurrentThread.ManagedThreadId != thread || !transport.Connected ||
                (host && (transport.ActiveMask != mask || transport.AllowIncoming || transport.WaitingSlot != 0)))
                throw new IOException("Motion session owner or party changed");
        }

        void CheckWorld()
        {
            // An ownership callback may itself observe a session shutdown.
            if (Frozen || !ownsWorld() || Frozen)
                throw new InvalidOperationException("Motion world unavailable");
        }

        // The coordinator supplies a Protocol.Decode result. Its p103 state
        // decoder validates every field including position, health and rotation.
        // A guest transport has exactly one peer, the authenticated host.
        public bool Receive(Channel channel, Packet packet)
        {
            if (packet == null) throw new ArgumentNullException("packet");
            if (packet.Kind != MessageKind.States) return false;
            if (Frozen || packet.Epoch < epoch) return true;
            CheckParty();
            if (host || channel != Channel.State || packet.Epoch != epoch || busy ||
                packet.States == null || packet.States.Length == 0 || packet.States.Length > Batch)
                throw new InvalidDataException("Unexpected unit state packet");
            foreach (var state in packet.States)
            {
                if (state.Id == 0 || state.Version == 0)
                    throw new InvalidDataException("Missing unit identity");
                if (admitted!=null && !admitted(state)) continue;
                if (state.Version<=pauseRevision) continue;
                receivedRevision=Math.Max(receivedRevision,state.Version);
                Track last;
                if (tracks.TryGetValue(state.Id, out last) && (last.Generation == 0 ||
                    state.Version <= last.Version || state.HostTime < last.HostTime)) continue;
                Queue(state);
            }
            return true;
        }

        // Keep at most one absolute sample per ID. A lost datagram requires
        // no delta reconstruction. Updating a queued unit preserves FIFO order.
        void Queue(StateRecord state)
        {
            StateRecord old;
            if (pending.TryGetValue(state.Id, out old))
            {
                if (state.Version <= old.Version || state.HostTime < old.HostTime) return;
            }
            else
            {
                if (pending.Count >= MaximumUnits) throw new InvalidDataException("Motion backlog limit");
                order.Enqueue(state.Id);
            }
            pending[state.Id] = state;
        }

        StateRecord Take()
        {
            ulong id = order.Dequeue();
            var state = pending[id];
            pending.Remove(id);
            return state;
        }

        // Deletion is terminal within an epoch. Unbound samples are discarded,
        // not replayed into a later entity. The next full refresh repairs loss.
        ulong Resolve(ulong id)
        {
            Track last;
            bool known = tracks.TryGetValue(id, out last);
            if (known && last.Generation == 0) return 0;
            ulong generation = world.UnitGeneration(id);
            if (known && generation != last.Generation)
            {
                tracks[id] = default(Track);
                if (host) interest.Forget(id);
                return 0;
            }
            if (!known && generation != 0 && tracks.Count >= MaximumUnits)
                throw new InvalidDataException("Motion identity budget exhausted");
            return generation;
        }

        void Remember(StateRecord state, ulong generation)
        {
            tracks[state.Id] = new Track { Generation = generation, Version = state.Version, HostTime = state.HostTime };
        }

        void Capture(double now)
        {
            var slice = schedule.Take(now, tracks.Count >= 512);
            if (slice.Count == 0) return;
            ulong revision = checked(++version);
            foreach (var unit in world.CaptureUnits(slice))
            {
                if (Frozen || unit.Id == 0 || !slice.Contains(unit.Id))
                    throw new InvalidDataException("Unexpected motion capture");
                Track last;
                if (tracks.TryGetValue(unit.Id, out last) && (last.Version == revision || unit.HostTime < last.HostTime))
                    throw new InvalidDataException("Duplicate or regressing motion capture");
                ulong generation = Resolve(unit.Id);
                if (generation == 0) throw new InvalidDataException("Captured unbound or recycled unit");
                var state = unit;
                state.Version = revision;
                Remember(state, generation);
                // Same p103 cadence: changed units near the default view at
                // 10 Hz, distant units at 2 Hz, unchanged refresh once a second.
                if (interest.ShouldSend(state, slice.SampleTime(unit.Id, now)) || pending.ContainsKey(unit.Id))
                    Queue(state);
            }
        }

        void Send(double now)
        {
            credit = Math.Min(Burst, credit + (now - previous) * PacketsPerSecond);
            previous = now;
            int budget = Math.Min(order.Count, (int)credit * Batch);
            while (budget > 0)
            {
                var batch = new StateRecord[Math.Min(Batch, budget)];
                int count = 0;
                while (count < batch.Length && budget > 0)
                {
                    --budget;
                    var state = Take();
                    if (Resolve(state.Id) != 0) batch[count++] = state;
                }
                if (count == 0) break;
                if (count < batch.Length) Array.Resize(ref batch, count);
                CheckWorld();
                transport.Send(Channel.State, Protocol.Encode(new Packet {
                    Kind = MessageKind.States, Epoch = epoch, States = batch
                }, 6));
                credit--;
            }
        }

        void Display()
        {
            int budget = Math.Min(order.Count, 4 * Burst * Batch);
            while (budget-- > 0)
            {
                var state = Take();
                CheckWorld();
                ulong generation = Resolve(state.Id);
                if (generation == 0) continue;
                CheckWorld();
                world.DisplayUnit(state, generation);
                Remember(state, generation);
            }
        }

        // Force one full, absolute capture after all reliable lifetimes have
        // settled. It supersedes any unsent replaceable samples.
        internal StateRecord[] CapturePause(out ulong revision)
        {
            if(!host || Frozen || busy || admitted==null) throw new InvalidOperationException("Invalid motion fence");
            CheckParty();
            CheckWorld();
            revision=checked(++version);
            var snapshot=new List<StateRecord>();
            foreach(var record in world.CaptureUnits(ActorCaptureSlice.Full))
            {
                Track previousTrack;
                if(snapshot.Count>=MaximumUnits ||
                    (tracks.TryGetValue(record.Id,out previousTrack) && record.HostTime<previousTrack.HostTime))
                    throw new InvalidDataException("Invalid frozen motion sample");
                var state=record;
                state.Version=revision;
                snapshot.Add(state);
            }
            pending.Clear();
            order.Clear();
            foreach(var state in snapshot)
            {
                ulong token=Resolve(state.Id);
                if(token==0) throw new InvalidOperationException("Unbound paused actor");
                Remember(state,token);
            }
            CheckWorld();
            return snapshot.ToArray();
        }

        internal void DisplayPause(StateRecord[] states,ulong revision)
        {
            if(host || Frozen || busy || admitted==null || revision<=Math.Max(receivedRevision,pauseRevision))
                throw new InvalidDataException("Stale pause revision");
            CheckParty();
            CheckWorld();
            foreach(var state in states)
            {
                Track last;
                if(state.Version!=revision || Resolve(state.Id)==0 ||
                    (tracks.TryGetValue(state.Id,out last) && state.HostTime<last.HostTime))
                    throw new InvalidDataException("Regressing paused actor");
            }
            pending.Clear();
            order.Clear();
            pauseRevision=revision;
            foreach(var state in states)
            {
                CheckWorld();
                ulong token=Resolve(state.Id);
                if(token==0) throw new InvalidOperationException("Unbound paused actor");
                world.DisplayUnit(state,token);
                Remember(state,token);
            }
            CheckWorld();
        }

        public void Boundary() { Boundary(timer.Elapsed.TotalSeconds); }

        internal void Boundary(double now)
        {
            if (Frozen) return;
            if (busy) throw new InvalidOperationException("Nested unit boundary");
            busy = true;
            try
            {
                CheckParty();
                CheckWorld();
                if (host)
                {
                    if (double.IsNaN(now) || double.IsInfinity(now) || now < previous)
                        throw new InvalidOperationException("Invalid motion clock");
                    Capture(now);
                    CheckWorld();
                    Send(now);
                }
                else Display();
                CheckWorld();
            }
            catch { Freeze(); throw; }
            finally { busy = false; }
        }

        public void Freeze()
        {
            Frozen = true;
            order.Clear();
            pending.Clear();
            tracks.Clear();
        }
    }
}
