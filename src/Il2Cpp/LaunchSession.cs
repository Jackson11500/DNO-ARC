using System;
using System.Diagnostics;
using System.IO;
using DnoCoop.Core;
using DnoCoop.Transport;

namespace DnoCoop.Il2Cpp
{
    // Owns the lobby socket until the frozen world can be handed to a real
    // gameplay adapter. No Unity calls, simulation, or automatic load success.
    public sealed class LaunchSession : IDisposable
    {
        readonly bool host;
        readonly LobbyHandoff handoff;
        readonly UdpTransport transport;
        readonly int activeMask;
        readonly Stopwatch clock = Stopwatch.StartNew();
        readonly BootstrapExchange exchange;
        readonly LobbySelection selection;
        ManifestHandshake handshake;
        bool connected, loaded, accepted, ready, disposed;
        // Optional main-thread transition. Switch dispatch inside Received,
        // before the next datagram in the same poll loses its source slot.
        internal Action OnSynchronized;
        internal Action CheckFrozen;
        internal Action CheckReady;
        internal Action<string> Transition;
        void Report(string action) { if(Transition!=null)Transition(action); }
        internal byte Slot { get { return handoff.LocalSlot; } }
        internal Func<Packet,bool> QueueEarlyWorld;
        internal bool DeferReady;
        internal bool AwaitingStart
        {
            get { return !disposed && !host && loaded && !ready && handshake.CanSendCatalog; }
        }

        internal void ConfirmStarted()
        {
            if (!AwaitingStart) throw new InvalidOperationException("Unexpected replica start confirmation");
            CheckConnection();
            if (CheckReady != null) CheckReady();
            if (CheckFrozen != null) CheckFrozen();
            Send(MessageKind.Ready);
            ready = true;
            Report("ready-sent");
        }
        double lastPoll, loadDeadline, nextHeartbeat;

        public bool BootstrapReady { get { return !disposed && handshake != null; } }
        public bool Synchronized { get { return !disposed && ready && TimeState.Version != 0; } }
        public SessionTimeState TimeState { get; private set; }
        internal static SessionTimeState InitialPause
        {
            get { return new SessionTimeState { Version = 1, Speed = 0, LastSpeed = 1 }; }
        }
        public string WorldPath { get; private set; }
        public SessionManifest Manifest { get { return Copy(exchange.Manifest); } }
        public string Status
        {
            get
            {
                if (disposed) return "地图同步已结束";
                if (Synchronized) return "所有玩家已确认载入，世界暂停";
                if (!BootstrapReady) return "正在同步地图 " + exchange.TransferredBytes + "/" + exchange.TotalBytes;
                return loaded ? "正在等待所有玩家确认载入" : "地图已校验，等待本机载入";
            }
        }

        // validate must check the native file format, map/difficulty and
        // replica contents. The client's validation path is a staging file.
        public LaunchSession(bool host, LobbyHandoff handoff, SessionManifest identity,
            string worldPath, Action<string, SessionManifest> validate)
        {
            if (handoff == null || handoff.Transport == null) throw new ArgumentNullException("handoff");
            this.host = host;
            this.handoff = handoff;
            transport = handoff.Transport;
            try
            {
                if (validate == null) throw new ArgumentNullException("validate");
                if (identity == null) throw new ArgumentNullException("identity");
                if (handoff.SoloStart || handoff.Selection == null || host != (handoff.LocalSlot == 0)
                    || transport.PartyHost != (host && handoff.Party))
                    throw new InvalidDataException("Invalid lobby role or handoff");
                handoff.Selection.Validate();
                selection = handoff.Selection.Freeze();
                if (selection.Kind != LobbyEntryKind.Map || selection.Rejoin)
                    throw new InvalidDataException("A new lobby map is required");
                activeMask = transport.ActiveMask;
                CheckConnection();
                LobbyWire.CheckHash(identity.GameHash);
                LobbyWire.CheckHash(identity.AdapterHash);
                LobbyWire.CheckHash(identity.SchemaHash);
                LobbyWire.CheckHash(identity.ContentHash);
                WorldPath = Path.GetFullPath(worldPath);
                var manifest = Copy(identity);
                manifest.Epoch = selection.Epoch;
                manifest.Map = selection.Map;
                manifest.Difficulty = selection.Difficulty;
                manifest.BootstrapHash = host ? Hash(WorldPath) : new string('0', 64);
                manifest.ReplicaHash = host ? Hash(WorldPath + ".replica.json") : new string('0', 64);
                exchange = new BootstrapExchange(host, manifest, WorldPath,
                    (path, value) => validate(path, Copy(value)), transport.Send,
                    () => transport.ReliableQueued(Channel.Bootstrap));
                transport.Received += Receive;
                transport.MemberLeft += Left;
                transport.DisconnectedEvent += Disconnected;

                // A party handoff's pending queue has no source slots. Guests
                // wait for the first host bootstrap heartbeat before Hello so
                // all acknowledgements pass through BeginPartyPlay barriers.
                if (host)
                {
                    if (handoff.Pending.Count != 0) throw new InvalidDataException("Premature client data at handoff");
                    exchange.Connected(clock.Elapsed.TotalSeconds);
                    connected = true;
                    exchange.Tick(clock.Elapsed.TotalSeconds);
                }
                foreach (var item in handoff.Pending) Receive(item.Item1, item.Item2);
                handoff.Pending.Clear();
            }
            catch { Dispose(); throw; }
        }

        static SessionManifest Copy(SessionManifest source)
        {
            return new SessionManifest
            {
                GameHash = source.GameHash, AdapterHash = source.AdapterHash, SchemaHash = source.SchemaHash,
                ContentHash = source.ContentHash, Epoch = source.Epoch, Map = source.Map, Difficulty = source.Difficulty,
                BootstrapHash = source.BootstrapHash, ReplicaHash = source.ReplicaHash
            };
        }

        static string Hash(string path)
        {
            using (var stream = File.OpenRead(path))
            {
                if (stream.Length <= 0 || stream.Length > BootstrapWire.MaxFileBytes)
                    throw new InvalidDataException("Bootstrap file size limit");
                return BootstrapWire.Hash(stream);
            }
        }

        void CheckConnection()
        {
            if (disposed) throw new ObjectDisposedException("LaunchSession");
            if (!transport.Connected || (transport.PartyHost &&
                (transport.ActiveMask != activeMask || transport.AllowIncoming || transport.WaitingSlot != 0)))
                throw new IOException("地图同步时队伍发生变化，请重新进入房间。");
        }

        void Left(byte slot, string reason) { Disconnected(reason); }
        void Disconnected(string reason) { throw new IOException("地图同步时连接中断，" + reason); }

        public void Poll()
        {
            try
            {
                CheckConnection();
                double now = clock.Elapsed.TotalSeconds;
                transport.Poll((float)((now - lastPoll) * 1000));
                lastPoll = now;
                if (disposed) return;
                CheckConnection();
                if (!connected)
                {
                    if (now > 60) throw new TimeoutException("等待房主同步地图超时。");
                    return;
                }
                if (!BootstrapReady) exchange.Tick(now);
                else
                {
                    if (!Synchronized && now > loadDeadline) throw new TimeoutException("等待所有玩家载入超时。");
                    if (now >= nextHeartbeat)
                    {
                        nextHeartbeat = now + 1;
                        Send(MessageKind.Heartbeat);
                    }
                }
            }
            catch { Dispose(); throw; }
        }

        void Send(MessageKind kind)
        {
            var packet = new Packet { Kind = kind, Epoch = selection.Epoch };
            if (kind == MessageKind.Hello) packet.Manifest = exchange.Manifest;
            if (kind == MessageKind.TimeState) packet.TimeState = TimeState;
            transport.Send(Channel.Control, Protocol.Encode(packet));
        }

        void Receive(Channel channel, byte[] bytes)
        {
            if (BootstrapWire.IsBootstrap(bytes))
            {
                double now = clock.Elapsed.TotalSeconds;
                // SameBuild does not compare map/difficulty. Inspect the two
                // manifest packets only; let Core decode each chunk once.
                if (!connected || (bytes.Length > 6 && (bytes[6] == (byte)BootstrapMessage.Hello
                    || bytes[6] == (byte)BootstrapMessage.Offer)))
                {
                    var envelope = BootstrapWire.Decode(bytes);
                    if (!connected)
                    {
                        if (envelope.Kind != BootstrapMessage.Heartbeat || envelope.Epoch != selection.Epoch
                            || channel != Channel.Control) throw new InvalidDataException("Expected host bootstrap heartbeat");
                        exchange.Connected(now);
                        connected = true;
                    }
                    if (envelope.Manifest != null && (envelope.Manifest.Map != selection.Map
                        || envelope.Manifest.Difficulty != selection.Difficulty))
                        throw new InvalidDataException("Bootstrap differs from lobby selection");
                }
                exchange.Receive(channel, bytes, now);
                if (exchange.Complete && handshake == null)
                {
                    handshake = new ManifestHandshake(exchange.Manifest);
                    loadDeadline = now + 240;
                    Report("transfer-verified");
                }
                return;
            }
            // A snapshot can overtake the first reliable TimeState. Only a
            // loaded guest which has already sent Ready may discard this
            // generation's replaceable snapshots. No gameplay is applied here.
            if (!host && loaded && ready && !Synchronized && channel == Channel.State)
            {
                var early = Protocol.Decode(bytes,6);
                if (early.Epoch == selection.Epoch && early.Kind == MessageKind.States) return;
                throw new InvalidDataException("Unexpected early state");
            }
            // Reliable World and Control are independently ordered. A spawn
            // sent after Ready must survive overtaking the initial pause.
            if (!host && loaded && ready && !Synchronized && channel == Channel.World &&
                QueueEarlyWorld!=null && QueueEarlyWorld(Protocol.Decode(bytes,6))) return;
            if (!BootstrapReady || channel != Channel.Control)
                throw new InvalidDataException("Unexpected packet before map transfer or on wrong channel");
            var packet = Protocol.Decode(bytes);
            if (packet.Epoch != selection.Epoch) throw new InvalidDataException("Launch epoch mismatch");
            if (packet.Kind == MessageKind.Heartbeat) return;
            if (loaded && CheckFrozen != null) CheckFrozen();
            if (packet.Kind == MessageKind.Hello)
            {
                handshake.ReceiveHello(packet.Manifest);
                Report(host?"all-hello":"host-hello");
                AcceptIfLoaded();
            }
            else if (packet.Kind == MessageKind.ManifestAccepted && accepted)
            {
                handshake.ReceiveAcceptance();
                Report(host?"all-accepted":"host-accepted");
                if (AwaitingStart && !DeferReady) ConfirmStarted();
            }
            else if (packet.Kind == MessageKind.Ready && host && handshake.CanSendCatalog && !ready)
            {
                // PartyHost emits a single Ready after every sealed member
                // has sent it. A departure invalidates that whole generation.
                CheckConnection();
                if (CheckReady != null) CheckReady();
                TimeState = InitialPause;
                Report("all-ready");
                Send(MessageKind.TimeState);
                ready = true;
            }
            else if (packet.Kind == MessageKind.TimeState && !host && ready && !Synchronized
                && packet.TimeState.Version == 1 && packet.TimeState.Paused && packet.TimeState.LastSpeed == 1)
                TimeState = packet.TimeState;
            else throw new InvalidDataException("Unexpected launch message " + packet.Kind);
            if (Synchronized && OnSynchronized != null)
            {
                Action complete = OnSynchronized;
                OnSynchronized = null;
                complete();
            }
        }

        // Call only after the native adapter has verified the host world or
        // finished applying the replica with its independent simulation off.
        public void ConfirmLoaded()
        {
            if (!BootstrapReady || loaded) throw new InvalidOperationException("Unexpected load confirmation");
            try
            {
                CheckConnection();
                if (Hash(WorldPath) != exchange.Manifest.BootstrapHash ||
                    Hash(WorldPath + ".replica.json") != exchange.Manifest.ReplicaHash)
                    throw new InvalidDataException("Bootstrap files changed during load");
                if (CheckFrozen != null) CheckFrozen();
                loaded = true;
                Send(MessageKind.Hello);
                Report("hello-sent");
                AcceptIfLoaded();
            }
            catch { Dispose(); throw; }
        }

        void AcceptIfLoaded()
        {
            if (loaded && handshake.Validated && !accepted)
            {
                Send(MessageKind.ManifestAccepted);
                accepted = true;
                Report("accept-sent");
            }
        }

        public LobbyHandoff Detach()
        {
            if (!Synchronized) throw new InvalidOperationException("All players must confirm the frozen world");
            CheckConnection();
            Unsubscribe();
            handoff.Selection = selection.Freeze();
            return handoff;
        }

        void Unsubscribe()
        {
            disposed = true;
            transport.Received -= Receive;
            transport.MemberLeft -= Left;
            transport.DisconnectedEvent -= Disconnected;
            if (exchange != null) exchange.Dispose();
        }

        public void Dispose()
        {
            if (disposed) return;
            try { Unsubscribe(); }
            finally { transport.Dispose(); }
        }
    }
}
