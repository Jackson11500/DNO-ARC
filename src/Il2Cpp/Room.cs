using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using DnoCoop.Core;
using DnoCoop.Transport;

namespace DnoCoop.Il2Cpp
{
    // The lobby owns the transport until Detach transfers it to the world.
    public sealed class Room : IDisposable
    {
        static readonly object HostSettings = new object();
        readonly string configPath;
        readonly string name;
        readonly string fingerprint;
        internal string BuildFingerprint { get { return fingerprint; } }
        LobbyConnection connection;
        bool host, selectionOnly;
        string endpoint;
        string status = "未连接";
        int rosterVersion;
        byte launchMask;
        internal byte PartyRoster { get { return connection.Roster.OccupiedMask; } }
        Func<int, int, LobbySelection> resolve;
        Func<LobbySelection, bool> canTakeOver;
        Func<int,int,GameStartOptions> defaults;
        Action<LobbySelection> validateRules;
        Action<LobbySelection> validatePerks;

        public void ConfigureEndless(Func<int,int,GameStartOptions> defaultOptions, Action<LobbySelection> validate)
        {
            if (Active || defaultOptions == null || validate == null) throw new InvalidOperationException();
            defaults = defaultOptions;
            validateRules = validate;
        }

        internal void ConfigurePerks(Action<LobbySelection> validate)
        {
            if (Active || validate == null) throw new InvalidOperationException();
            validatePerks = validate;
        }

        internal int[] SelectedPerks
        {
            get
            {
                // LobbyState.Selection freezes the options, including a copy of Perks.
                var current = Selection;
                return current == null ? new int[0] : current.Options.Perks;
            }
        }

        public bool HasRules { get { return Selection != null && Selection.Options.EndlessHealth != EndlessHealthRule.NotApplicable; } }
        public int Seed { get { return Selection.Options.Seed; } }
        public bool Growing { get { return Selection.Options.EndlessHealth == EndlessHealthRule.Growing; } }

        public Room(string gameRoot, string name, string fingerprint)
        {
            configPath = Path.Combine(gameRoot, "BepInEx", "config", "DnoCoop.Room.cfg");
            name = (name ?? "").Trim();
            if (name.Length == 0) throw new InvalidDataException("请填写玩家昵称。");
            try { LobbyWire.CheckPlayerName(name); }
            catch (InvalidDataException) { throw new InvalidDataException("昵称最多 24 字符，不能包含控制字符或尖括号。"); }
            LobbyWire.CheckHash(fingerprint);
            this.name = name;
            this.fingerprint = fingerprint;
        }

        public bool Active { get { return connection != null; } }
        public bool Joined { get { return Active && (host || rosterVersion >= 0); } }
        public string Status() { return status; }
        internal string CopyAddress { get; private set; }
        internal string CopyCode { get; private set; }
        internal string PlayerLabel(int index)
        {
            if (!Joined || index < 0 || index >= connection.PlayerCapacity) return "";
            var roster = connection.Roster;
            if (index==0) return (host ? name : roster.Names[0]) + "  ·  房主";
            if (roster==null || index>=roster.Names.Length || (roster.OccupiedMask & (1<<index))==0)
                return "席位 " + (index+1) + "  ·  等待加入";
            if (string.IsNullOrEmpty(roster.Names[index])) return "正在验证";
            return roster.Names[index] + (!host && roster.Recipient==index ? "（你）" : "") +
                ((roster.ReadyMask & (1<<index))==0 ? "  ·  未确认" : "  ·  已确认");
        }

        void CheckStart(int port)
        {
            if (Active) throw new InvalidOperationException("请先离开当前房间。");
            if (port < 1 || port > 65535) throw new InvalidDataException("UDP 端口必须为 1 至 65535。");
        }

        // Same [Room] contract as ConnectionHistory and OpenRoomSettings. Read it
        // only for hosting. A guest's config has no bearing on the host's limits.
        void ReadSettings(out int capacity, out bool requireCode)
        {
            capacity = 6;
            requireCode = false;
            string[] lines;
            try
            {
                if (new FileInfo(configPath).Length > 16384)
                    throw new InvalidDataException("DnoCoop.Room.cfg 文件过大。");
                lines = File.ReadAllLines(configPath, Encoding.UTF8);
            }
            catch (FileNotFoundException) { return; }
            catch (DirectoryNotFoundException) { return; }

            bool room = false, hasCapacity = false, hasCode = false;
            foreach (string raw in lines)
            {
                string line = raw.Trim();
                if (line.Length == 0 || line[0] == '#' || line[0] == ';') continue;
                if (line[0] == '[')
                {
                    room = line.Equals("[Room]", StringComparison.OrdinalIgnoreCase);
                    continue;
                }
                int split = line.IndexOf('=');
                if (!room || split < 0) continue;
                string key = line.Substring(0, split).Trim(), value = line.Substring(split + 1).Trim();
                if (key.Equals("MaxPlayers", StringComparison.OrdinalIgnoreCase))
                {
                    if (hasCapacity || !int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out capacity)
                        || capacity < 2 || capacity > 6)
                        throw new InvalidDataException("MaxPlayers 须为 2 至 6，且不能重复。");
                    hasCapacity = true;
                }
                else if (key.Equals("RequireJoinCode", StringComparison.OrdinalIgnoreCase))
                {
                    if (hasCode || !bool.TryParse(value, out requireCode))
                        throw new InvalidDataException("RequireJoinCode 须为 true 或 false，且不能重复。");
                    hasCode = true;
                }
            }
        }

        public bool IsHost { get { return Active && host; } }
        public LobbySelection Selection { get { return Active ? connection.State.Selection : null; } }
        public bool Ready { get { return Active && connection.State.Ready; } }
        public bool Started { get { return Active && connection.State.Started; } }
        public bool HandedOff { get { return Active && connection.State.HandedOff; } }
        public bool PendingEdit { get { return Active && LobbyEditingTransport.Pending(connection); } }
        public string EditStatus
        {
            get
            {
                if(!Active)return "";
                string message=LobbyEditingTransport.Status(connection);
                if(message==LobbyEditWire.Status(7))return "正在同步房间请求…";
                if(message==LobbyEditWire.Status(5))return "房间请求未通过校验，请检查最新地图和设置。";
                return message;
            }
        }
        public bool CanStart
        {
            get
            {
                return Joined && !Started && !PendingEdit && Ready && HasFullRoster() && CanTakeOver(Selection);
            }
        }

        // Resolve on both peers using their own native catalog. A missing
        // world adapter allows lobby editing, never Ready or Start.
        public void Configure(Func<int, int, LobbySelection> resolve, Func<LobbySelection, bool> canTakeOver)
        {
            if (Active) throw new InvalidOperationException("请在进入房间前配置关卡。");
            if (selectionOnly) throw new InvalidOperationException("选图确认房间不能设置对局后端。");
            this.resolve = resolve;
            this.canTakeOver = canTakeOver;
        }

        public void ConfigureSelectionOnly(Func<int, int, LobbySelection> resolve)
        {
            if (Active || canTakeOver != null) throw new InvalidOperationException("不能混用选图确认与对局模式。");
            if (resolve == null) throw new ArgumentNullException("resolve");
            this.resolve = resolve;
            selectionOnly = true;
        }

        // The same Ready packet means different things in the two modes.
        // Separate them during Hello, including when the DLL bytes are equal.
        string WireFingerprint()
        {
            if (!selectionOnly) return fingerprint;
            using (var hash = System.Security.Cryptography.SHA256.Create())
                return BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(
                    fingerprint + "|DnoCoop.Il2Cpp.SelectionOnly/1"))).Replace("-", "");
        }

        bool CanTakeOver(LobbySelection selection)
        {
            return !selectionOnly && selection != null && canTakeOver != null && canTakeOver(selection.Freeze());
        }

        LobbySelection Local(int map, int difficulty, uint revision, uint epoch)
        {
            LobbySelection value = resolve == null ? null : resolve(map, difficulty);
            if (value == null || value.Map != map || value.Difficulty != difficulty ||
                value.Kind != LobbyEntryKind.Map || value.Rejoin || value.Options == null ||
                value.MapContentHash == new string('0', 64))
                throw new InvalidDataException("本机没有匹配的地图或难度。");
            // A resolver is allowed to return a cached catalog entry.
            value = value.Freeze();
            value.Revision = revision;
            value.Epoch = epoch;
            value.Validate();
            return value;
        }

        void ValidateSelection(LobbySelection selection)
        {
            selection.Validate();
            var local = Local(selection.Map, selection.Difficulty, selection.Revision, selection.Epoch);
            if (validateRules != null && !selection.Options.IsEmpty)
            {
                // The host proposes the defaults. Each peer checks the rule
                // against the active preset, never its personal preferences.
                CheckRules(selection);
                local.Options = selection.Options.Freeze();
            }
            if (!local.Same(selection))
                throw new InvalidDataException("双方地图内容或开局设置不一致。");
        }

        LobbySelection Current(uint expectedRevision)
        {
            if (!Active || Started || connection.Error.Length > 0 || PendingEdit)
                throw new InvalidOperationException("房间正在处理请求或已关闭编辑。");
            var value = Selection;
            if ((value == null ? 0u : value.Revision) != expectedRevision)
                throw new InvalidOperationException("地图或难度已变化，请重新确认。");
            return value;
        }

        static uint NewEpoch()
        {
            byte[] bytes = new byte[4];
            using (var random = System.Security.Cryptography.RandomNumberGenerator.Create()) random.GetBytes(bytes);
            return BitConverter.ToUInt32(bytes, 0) % 4294967293u + 1;
        }

        public void Select(int map, int difficulty, uint expectedRevision)
        {
            var previous = Current(expectedRevision);
            if (previous != null && previous.Map == map && previous.Difficulty == difficulty) return;
            if (host)
            {
                var next = Local(map, difficulty, checked(expectedRevision + 1), NewEpoch());
                if (defaults != null)
                {
                    // Select validates the complete proposal against the new difficulty
                    // before committing. Never silently discard a rejected combination.
                    next.Options = previous != null && previous.Map == map && !previous.Options.IsEmpty
                        ? previous.Options.Freeze() : defaults(map,difficulty).Freeze();
                }
                connection.Select(next);
                UpdateRoster();
                return;
            }
            if (!LobbyEditingTransport.CanEdit(connection) || rosterVersion < 0)
                throw new InvalidOperationException("请等待房主同步初始地图。");
            Local(map, difficulty, previous.Revision, previous.Epoch);
            if (Ready) connection.SetReady(false);
            LobbyEditingTransport.RequestMap(connection, map, difficulty);
        }

        void HandleMap(int map, int difficulty)
        {
            // LobbyEditingTransport already checked sender, sequence, epoch
            // and revision before calling this on the polling thread.
            if (!IsHost || Selection == null) throw new InvalidOperationException();
            Select(map, difficulty, Selection.Revision);
        }

        void CheckRules(LobbySelection candidate)
        {
            candidate.Validate();
            var opts = candidate.Options;
            if (validateRules == null || opts.Sandbox != null ||
                (opts.EndlessHealth == EndlessHealthRule.NotApplicable && opts.Seed != 0))
                throw new InvalidDataException("当前关卡不支持这些开局规则。");
            if (opts.Perks.Length != 0)
            {
                if (validatePerks == null) throw new InvalidDataException("本机没有开局加成目录。");
                validatePerks(candidate.Freeze());
            }
            if (opts.EndlessHealth != EndlessHealthRule.NotApplicable) validateRules(candidate.Freeze());
        }

        public void EditRules(uint revision, int seed, bool growing)
        {
            if (!HasRules) throw new InvalidOperationException("该关卡不支持无尽规则。");
            EditOptions(revision,new GameStartOptions { Seed = seed, Perks = SelectedPerks,
                EndlessHealth = growing ? EndlessHealthRule.Growing : EndlessHealthRule.Fixed });
        }

        internal void TogglePerk(uint revision, int id)
        {
            var current = Current(revision);
            if (!Joined || current == null || validatePerks == null)
                throw new InvalidOperationException("请先等待关卡和加成目录同步。");
            var options = current.Options;
            var perks = new List<int>(options.Perks);
            int index = perks.BinarySearch(id);
            if (index >= 0) perks.RemoveAt(index);
            else perks.Insert(~index,id);
            options.Perks = perks.ToArray();
            EditOptions(revision,options);
        }

        void HandleOptions(GameStartOptions options)
        {
            if (!IsHost || Selection == null) throw new InvalidOperationException();
            EditOptions(Selection.Revision,options);
        }

        void EditOptions(uint revision, GameStartOptions options)
        {
            var current = Current(revision);
            if (!Joined || current == null || validateRules == null) throw new InvalidOperationException();
            if ((current.Options.EndlessHealth == EndlessHealthRule.NotApplicable) !=
                (options.EndlessHealth == EndlessHealthRule.NotApplicable))
                throw new InvalidDataException("开局设置不能切换关卡类型。");
            if (current.Options.Same(options)) return;
            var next = current.Freeze();
            next.Options = options.Freeze();
            CheckRules(next);
            if (host)
            {
                next.Revision = checked(revision + 1);
                next.Epoch = NewEpoch();
                connection.Select(next);
                UpdateRoster();
            }
            else
            {
                if (!LobbyEditingTransport.CanEdit(connection)) throw new InvalidOperationException();
                if (Ready) connection.SetReady(false);
                LobbyEditingTransport.RequestOptions(connection,next.Options);
            }
        }

        public void SetReady(uint expectedRevision, bool ready)
        {
            var value = Current(expectedRevision);
            if (host || value == null || rosterVersion < 0 || !connection.State.Validated)
                throw new InvalidOperationException("仅已加入并收到地图的客机可准备。");
            if (ready)
            {
                ValidateSelection(value);
                if (!selectionOnly && !CanTakeOver(value)) throw new InvalidOperationException("本机尚未接入联机对局，不能准备。");
            }
            if (Ready != ready) connection.SetReady(ready);
        }

        bool HasFullRoster()
        {
            var roster = connection.Roster;
            return connection.Connected && roster != null && roster.OccupiedMask > 1 &&
                roster.ReadyMask == roster.OccupiedMask;
        }

        public void Start(uint expectedRevision)
        {
            if (selectionOnly) throw new InvalidOperationException("当前仅支持确认选图，不能开始对局。");
            var value = Current(expectedRevision);
            if (!Joined || value == null || !Ready || !HasFullRoster())
                throw new InvalidOperationException("请等待所有客机确认当前地图。");
            ValidateSelection(value);
            if (!CanTakeOver(value)) throw new InvalidOperationException("本机尚未接入联机对局，不能开始。");
            if (!host)
            {
                LobbyEditingTransport.RequestStart(connection);
                return;
            }
            launchMask = connection.Roster.OccupiedMask;
            try { connection.Start(); }
            catch { Dispose(); throw; }
        }

        void CheckLaunch()
        {
            if (!Started || !HasFullRoster() || connection.Error.Length != 0 ||
                (launchMask != 0 && launchMask != connection.Roster.OccupiedMask))
                throw new IOException("对局交接中断，队伍连接已变化。");
            if (!CanTakeOver(Selection))
                throw new InvalidOperationException("对局交接中断，联机后端不可用。");
            launchMask = connection.Roster.OccupiedMask;
        }

        // DNE1 kind 5 travels over the same ordered connection as Start.
        // Install the listener before Start can be sent, since a guest may
        // reach its first fenced boundary before the host leaves the menu.
        UdpTransport frameTransport;
        readonly int[] frameVersions=new int[6], frameCells=new int[6];
        byte frameMask;
        bool frameConflict;

        UdpTransport CurrentTransport()
        {
            var field=typeof(LobbyConnection).GetField("transport",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            var current=field==null?null:field.GetValue(connection) as UdpTransport;
            if(current==null)throw new InvalidOperationException("Missing committed lobby transport");
            return current;
        }

        internal void ReportGuestFrame(int version,int cells)
        {
            if(!Started || host || HandedOff || version<=0 || cells<=0 || cells>4194304)
                throw new InvalidOperationException("Invalid guest frame announcement");
            CheckLaunch();
            var s=Selection;
            using(var stream=new MemoryStream())
            using(var writer=new BinaryWriter(stream))
            {
                writer.Write(0x31454e44u);
                writer.Write((ushort)1);
                writer.Write((byte)93);
                writer.Write((byte)5);
                writer.Write(s.Revision);
                writer.Write(s.Epoch);
                writer.Write(launchMask);
                writer.Write(version);
                writer.Write(cells);
                CurrentTransport().Send(Channel.Control,stream.ToArray());
            }
        }

        void ReceiveGuestFrame(Channel channel,byte[] bytes)
        {
            if(channel!=Channel.Control || bytes==null || bytes.Length!=25 || !LobbyEditWire.IsEdit(bytes) ||
                bytes[4]!=1 || bytes[5]!=0 || bytes[6]!=93 || bytes[7]!=5 ||
                !IsHost || !Started || HandedOff || !HasFullRoster() || PartyRoster!=launchMask)return;
            // SourceSlot belongs to the validated connection, never the packet.
            byte slot=frameTransport.SourceSlot;
            if(slot<1 || slot>=frameVersions.Length || (launchMask & (1<<slot))==0)return;
            using(var reader=new BinaryReader(new MemoryStream(bytes,false)))
            {
                reader.ReadUInt64();
                var s=Selection;
                if(reader.ReadUInt32()!=s.Revision || reader.ReadUInt32()!=s.Epoch ||
                    reader.ReadByte()!=launchMask)return;
                int version=reader.ReadInt32(), cells=reader.ReadInt32();
                if(version<=0 || cells<=0 || cells>4194304 || ((frameMask & (1<<slot))!=0 &&
                    (version!=frameVersions[slot] || cells!=frameCells[slot])))
                {
                    frameConflict=true;
                    return;
                }
                frameVersions[slot]=version;
                frameCells[slot]=cells;
                frameMask|=(byte)(1<<slot);
            }
        }

        internal byte ConfirmedFrames(int version,int cells)
        {
            if(!IsHost || !Started || HandedOff || frameTransport==null || frameTransport!=CurrentTransport())
                throw new InvalidOperationException("Missing host frame barrier");
            CheckLaunch();
            for(int slot=1;slot<frameVersions.Length;++slot)
                if((frameMask & (1<<slot))!=0 && (frameVersions[slot]!=version || frameCells[slot]!=cells))
                    throw new InvalidOperationException("Guest launch schema mismatch");
            if(frameConflict)throw new InvalidOperationException("Conflicting guest frame");
            return (byte)(frameMask | 1);
        }

        public void HostWorldReady()
        {
            if (!IsHost || !Started || HandedOff) throw new InvalidOperationException("房主尚未开始或已完成交接。");
            try
            {
                CheckLaunch();
                connection.HostWorldReady();
            }
            catch { Dispose(); throw; }
        }

        public LobbyHandoff Detach()
        {
            if (!HandedOff) throw new InvalidOperationException("尚未收到对局交接。");
            LobbyHandoff handoff = null;
            try
            {
                CheckLaunch();
                // Original Detach begins party play and moves the exact
                // transport, local slot and queued payloads to the caller.
                handoff = connection.Detach();
                if (!handoff.Transport.Connected || (host && handoff.Transport.ActiveMask != launchMask))
                    throw new InvalidOperationException("对局交接期间有队员断开连接。");
                Dispose();
                return handoff;
            }
            catch
            {
                if (handoff != null) handoff.Transport.Dispose();
                Dispose();
                throw;
            }
        }

        public void Host(int port)
        {
            HostOnAddress(port, NetworkAddressPolicy.DefaultAddress());
        }

        internal void HostOnAddress(int port, string address)
        {
            CheckStart(port);
            int capacity;
            bool requireCode;
            ReadSettings(out capacity, out requireCode);
            string code = JoinCode.Generate();
            // UdpTransport snapshots both settings in its constructor. Don't
            // leave this room's configuration in process-wide defaults.
            lock (HostSettings)
            {
                int previousCapacity = UdpTransport.ConfiguredMaxPlayers;
                bool previousCode = UdpTransport.ConfiguredRequireJoinCode;
                try
                {
                    UdpTransport.ConfiguredMaxPlayers = capacity;
                    UdpTransport.ConfiguredRequireJoinCode = requireCode;
                    connection = new LobbyConnection(true, WireFingerprint(), address, "", port, code, ValidateSelection, name, true);
                }
                finally
                {
                    UdpTransport.ConfiguredMaxPlayers = previousCapacity;
                    UdpTransport.ConfiguredRequireJoinCode = previousCode;
                }
            }
            host = true;
            CopyAddress = address;
            CopyCode = requireCode ? code : "";
            if (resolve != null) LobbyEditingTransport.Configure(connection, HandleMap, HandleOptions);
            if (!selectionOnly && canTakeOver!=null)
            {
                try
                {
                    LobbyEditingTransport.ConfigureStart(connection,Start);
                    frameTransport=CurrentTransport();
                    frameTransport.Received+=ReceiveGuestFrame;
                }
                catch { Dispose(); throw; }
            }
            endpoint = "房主 " + address + ":" + port + (requireCode ? "   加入码 " + code : "   免加入码");
            rosterVersion = -1;
            UpdateRoster();
        }

        public void Join(string ipv4, int port, string token)
        {
            CheckStart(port);
            ipv4 = (ipv4 ?? "").Trim();
            token = (token ?? "").Trim();
            IPAddress address;
            if (!IPAddress.TryParse(ipv4, out address) || address.AddressFamily != AddressFamily.InterNetwork
                || address.ToString() != ipv4 || address.GetAddressBytes()[0] >= 224 || address.GetAddressBytes()[0] == 0)
                throw new InvalidDataException("请输入有效的房主 IPv4 地址。");
            if (token.Length > 0 && !JoinCode.IsValid(token))
                throw new InvalidDataException("加入码为六位数字，免码房间可留空。");
            string bind = NetworkAddressPolicy.ClientBind("", ipv4);
            connection = new LobbyConnection(false, WireFingerprint(), bind, ipv4, port, token, ValidateSelection, name);
            try { LobbyEditingTransport.CloseGuestOnReceiveError(connection); }
            catch { Dispose(); throw; }
            host = false;
            CopyAddress=ipv4;
            CopyCode=token;
            endpoint = ipv4 + ":" + port;
            status = "正在连接房主 " + endpoint;
            rosterVersion = -1;
        }

        void UpdateRoster()
        {
            if (rosterVersion == connection.RosterVersion) return;
            LobbyPacket roster = connection.Roster;
            // A transport connection precedes the Hello exchange. The first
            // roster can include a slot whose name hasn't been validated yet.
            if (!host && (!connection.Connected || !connection.State.Validated || roster == null
                || roster.Recipient == 0 || roster.Recipient >= roster.Names.Length
                || (roster.OccupiedMask & (1 << roster.Recipient)) == 0
                || roster.Names[roster.Recipient] != name))
                return;
            var players = new StringBuilder(host ? name : roster.Names[0]);
            players.Append("（房主）");
            int count = 1, prepared = 0, pending = 0;
            if (roster != null)
            {
                for (int i = 1; i < roster.Names.Length; ++i)
                {
                    if ((roster.OccupiedMask & (1 << i)) == 0) continue;
                    if (string.IsNullOrEmpty(roster.Names[i])) { ++pending; continue; }
                    players.Append("、").Append(roster.Names[i]);
                    if ((roster.ReadyMask & (1 << i)) != 0) ++prepared;
                    ++count;
                }
            }
            status = (host ? "" : "已连接 ") + endpoint + "   玩家 " + count + "/" + connection.PlayerCapacity
                + (count > 1 && Selection != null ? (selectionOnly ? "   客机已确认 " : "   客机已准备 ") + prepared + "/" + (count - 1) : "")
                + (pending > 0 ? "   正在验证 " + pending : "")
                + "\n" + players;
            rosterVersion = connection.RosterVersion;
        }

        public void Tick()
        {
            if (!Active) return;
            string error;
            try
            {
                connection.Poll();
                error = connection.Error;
                if (string.IsNullOrEmpty(error))
                {
                    LobbyEditingTransport.Tick(connection);
                    if (Started) CheckLaunch();
                    else if (!selectionOnly && !host && Ready && !CanTakeOver(Selection)) connection.SetReady(false);
                    UpdateRoster();
                    return;
                }
            }
            catch (Exception ex) { error = ex.Message; }
            bool joining = !host && rosterVersion < 0;
            Dispose();
            // The transport can report disconnection in the same poll as a
            // rejected Hello, replacing the original reason. Avoid guessing.
            if (error == "Lobby game/mod/content mismatch")
                status = "房主与客机的游戏或模组版本不一致。";
            else if (error.EndsWith("ConnectionRejected", StringComparison.Ordinal))
                status = "房主拒绝连接，请确认加入码和房间剩余名额。";
            else if (error.EndsWith("ConnectionFailed", StringComparison.Ordinal) || error.EndsWith("Timeout", StringComparison.Ordinal))
                status = "连接超时，请检查房主地址、UDP 端口和网络。";
            else if (joining && (error.EndsWith("DisconnectPeerCalled", StringComparison.Ordinal)
                || error.EndsWith("RemoteConnectionClose", StringComparison.Ordinal)))
                status = "入房验证中断，请确认双方游戏与模组版本一致。";
            else if (error.EndsWith("RemoteConnectionClose", StringComparison.Ordinal))
                status = "房主已断开连接。";
            else status = "连接失败，" + error;
        }

        public void Dispose()
        {
            LobbyConnection previous = connection;
            connection = null;
            if(frameTransport!=null)frameTransport.Received-=ReceiveGuestFrame;
            frameTransport=null;
            frameConflict=false;
            frameMask=0;
            launchMask = 0;
            CopyAddress = CopyCode = "";
            status = "未连接";
            if (previous != null) previous.Dispose();
        }
    }
}
