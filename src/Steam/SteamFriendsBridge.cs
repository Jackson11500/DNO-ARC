using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using DnoCoop.Core;
using DnoCoop.GameAdapter;
using DnoCoop.Transport;
using Door407.Integrations.Runtime;
using Steamworks;

namespace DnoCoop.Runtime
{
    public static partial class SteamFriendsBridge
    {
        static Controller current;
        static bool Enabled { get { return Environment.GetEnvironmentVariable("DNO_COOP_ENABLED") == "1"; } }
        public static void Tick(object plugin)
        {
            if (!Enabled) return;
            try
            {
                if (current == null) current = new Controller(plugin);
                current.Tick();
            }
            catch (Exception e) { if (current != null) current.Fail(e); }
        }
        public static bool Active() { return current != null && current.Active; }
        public static bool Waiting() { return current != null && current.Starting; }
        public static void Reset(object plugin) { if (current != null && !current.Bool("interactiveActive") && current.Get("menuSession") == null) current.Close(); }
        public static void Shutdown() { if (current != null) { current.Dispose(); current = null; } }
        public static bool Discovery(object plugin)
        {
            if (!Active()) return true;
            current.Call("StopDiscovery"); return false;
        }
        public static void Draw(object plugin, CooperativeNativePage page)
        {
            if (!Enabled || current == null) return;
            current.Draw(page);
        }
        public static void Button(CooperativeNativePage page, string title, Action action, bool enabled, bool navigation, bool primary, bool compact)
        {
            if (Active() && (title == "复制加入码" || title == "复制手动加入地址")) return;
            page.Button(title, action, enabled, navigation, primary, compact);
        }
        public static void Label(CooperativeNativePage page, string value, bool navigation, bool heading, bool warning)
        {
            if (Active() && value.StartsWith("房间标识 / 可选加入码：", StringComparison.Ordinal)) return;
            page.Label(value, navigation, heading, warning);
        }
        public static bool Details(CooperativeNativePage page)
        {
            if (!Active()) return true;
            page.Label("Steam P2P 房间 · 无需填写 IP 或开放路由器端口"); return false;
        }

        sealed class Controller : IDisposable
        {
            const string Product = "DNO.Multiplayer/steam1";
            readonly object plugin;
            readonly Type pluginType;
            readonly Dictionary<string, FieldInfo> fields = new Dictionary<string, FieldInfo>();
            readonly Dictionary<string, MethodInfo> methods = new Dictionary<string, MethodInfo>();
            readonly Stopwatch clock = Stopwatch.StartNew();
            Callback<GameLobbyJoinRequested_t> joinCallback;
            Callback<GameRichPresenceJoinRequested_t> richCallback;
            Callback<NewUrlLaunchParameters_t> launchCallback;
            CallResult<LobbyCreated_t> createResult;
            CallResult<LobbyEnter_t> enterResult;
            bool initialized, disposed, hosting, starting, joinedGame;
            bool cancelledCreate, cancelledJoin, createPending, joinPending;
            bool allow, remembered;
            ulong room, owner, requested, pending;
            string nonce = "", message = "", oldBind = "", oldPort = "", oldAddress = "", oldToken = "";
            double pendingAt, deadline, nextState, nextInit;
            Pipe pipe;
            internal bool Active { get { return starting || room != 0 || requested != 0; } }
            internal bool Starting { get { return starting; } }
            internal Controller(object plugin) { this.plugin = plugin; pluginType = plugin.GetType(); }
            internal object Get(string name)
            {
                FieldInfo field; if (!fields.TryGetValue(name, out field)) { field = pluginType.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic); if (field == null) throw new MissingFieldException(name); fields.Add(name, field); }
                return field.GetValue(plugin);
            }
            void Set(string name, object value) { Get(name); fields[name].SetValue(plugin, value); }
            internal bool Bool(string name) { return (bool)Get(name); }
            internal object Call(string name, params object[] args)
            {
                MethodInfo method; if (!methods.TryGetValue(name, out method)) { method = pluginType.GetMethods(BindingFlags.Instance | BindingFlags.NonPublic).Single(m => m.Name == name && m.GetParameters().Length == args.Length); methods.Add(name, method); }
                try { return method.Invoke(plugin, args); } catch (TargetInvocationException e) { throw e.InnerException ?? e; }
            }
            void Dirty() { Set("nativePageDirty", true); }
            void Status(string value) { if (message != value) { message = value; if (value.Length != 0) UnityEngine.Debug.Log("[DNO Steam] " + value); Dirty(); } }
            bool Idle { get { return !Bool("interactiveActive") && Get("lobby") == null && Get("networkSession") == null && Get("menuSession") == null && !CooperativeMenu.InGame; } }
            bool Initialize()
            {
                if (initialized) return SteamUser.BLoggedOn();
                if (clock.Elapsed.TotalSeconds < nextInit) return false;
                nextInit = clock.Elapsed.TotalSeconds + 2;
                if (!StoreAPI.IntegrationEnabledAndReady || !SteamUser.BLoggedOn()) return false;
                joinCallback = Callback<GameLobbyJoinRequested_t>.Create(v => Request(v.m_steamIDLobby.m_SteamID));
                richCallback = Callback<GameRichPresenceJoinRequested_t>.Create(v => Request(Wire.JoinArgument(v.m_rgchConnect)));
                launchCallback = Callback<NewUrlLaunchParameters_t>.Create(v => ReadLaunch());
                createResult = CallResult<LobbyCreated_t>.Create(Created);
                enterResult = CallResult<LobbyEnter_t>.Create(Entered);
                initialized = true;
                Request(Wire.JoinArgument(String.Join(" ", Environment.GetCommandLineArgs().Skip(1).ToArray())));
                ReadLaunch(); Dirty(); return true;
            }
            void ReadLaunch() { string args; SteamApps.GetLaunchCommandLine(out args, 2048); Request(Wire.JoinArgument(args)); }
            void Request(ulong id)
            {
                if (id == 0 || id == room || id == requested || id == pending || disposed || !Enabled) return;
                var lobby = new CSteamID(id); if (!lobby.IsLobby()) return;
                if (cancelledCreate || cancelledJoin) { Status("正在等待上一条 Steam 请求结束，请稍后重新接受邀请。"); return; }
                if (!Idle || Active) { Status("收到 Steam 加入请求；请先退出当前关卡或房间，再接受邀请。"); return; }
                pending = id; pendingAt = clock.Elapsed.TotalSeconds; Status("收到 Steam 邀请，正在等待主菜单就绪…");
            }
            void Remember()
            {
                oldBind = (string)Get("lobbyBind"); oldPort = (string)Get("lobbyPort"); oldAddress = (string)Get("lobbyAddress"); oldToken = (string)Get("lobbyToken");
                remembered = true;
                Call("StopDiscovery"); Set("lobbyOpen", true); Set("nativeRoomTab", 0);
            }
            string Fingerprint()
            {
                var type = pluginType.Assembly.GetType("DnoCoop.Runtime.SessionBuild", true);
                object build = Get("lobbyBuild");
                if (build == null) { build = type.GetMethod("Capture", BindingFlags.Static | BindingFlags.Public).Invoke(null, null); Set("lobbyBuild", build); }
                return (string)type.GetMethod("LobbyFingerprint", BindingFlags.Static | BindingFlags.Public).Invoke(null, new[] { build });
            }
            UdpTransport GameTransport()
            {
                object lobby = Get("lobby"), network = Get("networkSession"), cinematic = Get("menuSession");
                object source = lobby ?? network ?? cinematic;
                if (source == null) return null;
                return (UdpTransport)source.GetType().GetField("transport", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(source);
            }
            static int FreePort()
            {
                using (var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp))
                { socket.ExclusiveAddressUse = true; socket.Bind(new IPEndPoint(IPAddress.Loopback, 0)); return ((IPEndPoint)socket.LocalEndPoint).Port; }
            }
            int ClientPort()
            {
                var transport = GameTransport(); var manager = transport.GetType().GetField("manager", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(transport);
                return Convert.ToInt32(manager.GetType().GetProperty("LocalPort").GetValue(manager, null));
            }
            void Create()
            {
                try
                {
                    if (!Initialize()) throw new InvalidOperationException("Steam 尚未登录或游戏 Steam 接口尚未就绪");
                    if (!Idle || Active || cancelledCreate || cancelledJoin || !CooperativeMenu.Ready) throw new InvalidOperationException("请先返回主菜单，等待当前请求结束");
                    Remember(); hosting = true; starting = true; deadline = clock.Elapsed.TotalSeconds + 45;
                    Set("lobbyBind", "127.0.0.1"); Set("lobbyPort", FreePort().ToString(CultureInfo.InvariantCulture));
                    Call("StartLobby", true);
                    var call = SteamMatchmaking.CreateLobby(ELobbyType.k_ELobbyTypeFriendsOnly, GameTransport().PlayerCapacity);
                    if (call.m_SteamAPICall == 0) throw new IOException("Steam 建房请求失败");
                    createResult.Set(call); createPending = true; Status("正在创建 Steam 好友房间…");
                }
                catch (Exception e) { Fail(e); }
            }
            void Created(LobbyCreated_t value, bool ioFailure)
            {
                createPending = false;
                try
                {
                    if (cancelledCreate || !starting || !hosting || disposed)
                    { cancelledCreate = false; if (!ioFailure && value.m_eResult == EResult.k_EResultOK) SteamMatchmaking.LeaveLobby(new CSteamID(value.m_ulSteamIDLobby)); Dirty(); return; }
                    if (ioFailure || value.m_eResult != EResult.k_EResultOK) throw new IOException("Steam 建房失败：" + value.m_eResult);
                    room = value.m_ulSteamIDLobby; owner = SteamUser.GetSteamID().m_SteamID; nonce = Guid.NewGuid().ToString("N");
                    var transport = GameTransport();
                    pipe = new Pipe(true, owner, nonce, Int32.Parse((string)Get("lobbyPort")), transport.PlayerCapacity, (string)Get("lobbyToken"), Authorized);
                    Put("product", Product); Put("owner", owner.ToString(CultureInfo.InvariantCulture)); Put("session", nonce); Put("build", Fingerprint()); Put("capacity", transport.PlayerCapacity.ToString());
                    starting = false; joinedGame = true; Status("Steam 好友房间已创建，可通过好友列表加入或发送邀请。"); Publish(true);
                }
                catch (Exception e) { Fail(e); }
            }
            void BeginJoin(ulong id)
            {
                Remember(); requested = id; hosting = false; starting = true; deadline = clock.Elapsed.TotalSeconds + 45;
                var call = SteamMatchmaking.JoinLobby(new CSteamID(id));
                if (call.m_SteamAPICall == 0) throw new IOException("Steam 加入请求失败");
                enterResult.Set(call); joinPending = true; Status("正在加入 Steam 好友房间…");
            }
            void Entered(LobbyEnter_t value, bool ioFailure)
            {
                joinPending = false;
                try
                {
                    if (cancelledJoin || requested != value.m_ulSteamIDLobby || disposed)
                    { cancelledJoin = false; if (!ioFailure && value.m_EChatRoomEnterResponse == (uint)EChatRoomEnterResponse.k_EChatRoomEnterResponseSuccess) SteamMatchmaking.LeaveLobby(new CSteamID(value.m_ulSteamIDLobby)); Dirty(); return; }
                    if (ioFailure || value.m_EChatRoomEnterResponse != (uint)EChatRoomEnterResponse.k_EChatRoomEnterResponseSuccess) throw new IOException("Steam 房间不可加入（已满、已关闭或无权限）：" + value.m_EChatRoomEnterResponse);
                    room = value.m_ulSteamIDLobby; requested = 0;
                    if (Data("product") != Product || Data("build") != Fingerprint()) throw new IOException("双方 mod 或内容不一致，请安装同一完整包并确认地图内容。");
                    if (!UInt64.TryParse(Data("owner"), out owner) || owner == 0 || owner != SteamMatchmaking.GetLobbyOwner(new CSteamID(room)).m_SteamID) throw new IOException("Steam 房主信息无效");
                    Guid guid; nonce = Data("session"); if (!Guid.TryParseExact(nonce, "N", out guid) || Data("joinable") != "1") throw new IOException("房间正在加载或暂不接受加入");
                    pipe = new Pipe(false, owner, nonce, 0, 2, "", Authorized); Status("已进入 Steam 房间，正在建立 P2P 数据连接…");
                }
                catch (Exception e) { Fail(e); }
            }
            string Data(string key) { return SteamMatchmaking.GetLobbyData(new CSteamID(room), "dno_" + key); }
            void Put(string key, string value) { if (!SteamMatchmaking.SetLobbyData(new CSteamID(room), "dno_" + key, value)) throw new IOException("Steam 房间信息发布失败：" + key); }
            bool Member(ulong id)
            {
                var lobby = new CSteamID(room); int count = SteamMatchmaking.GetNumLobbyMembers(lobby);
                for (int i = 0; i < count; i++) if (SteamMatchmaking.GetLobbyMemberByIndex(lobby, i).m_SteamID == id) return true;
                return false;
            }
            bool Authorized(ulong id)
            {
                if (room == 0 || SteamMatchmaking.GetLobbyOwner(new CSteamID(room)).m_SteamID != owner || !Member(id)) return false;
                return hosting ? SteamFriends.GetFriendRelationship(new CSteamID(id)) == EFriendRelationship.k_EFriendRelationshipFriend : id == owner;
            }
            void Publish(bool available)
            {
                if (!hosting || room == 0) return;
                // Full lobbies stop advertising, but the last admitted member must
                // still be allowed to complete its P2P/data handshake.
                bool listed = available && SteamMatchmaking.GetNumLobbyMembers(new CSteamID(room)) < GameTransport().PlayerCapacity;
                bool changed = Data("joinable") != (available ? "1" : "0");
                if (changed) Put("joinable", available ? "1" : "0");
                if (changed || allow != listed)
                {
                    SteamMatchmaking.SetLobbyJoinable(new CSteamID(room), listed);
                    SteamFriends.SetRichPresence("connect", listed ? "+connect_lobby " + room.ToString(CultureInfo.InvariantCulture) : null);
                    allow = listed; Dirty();
                }
                if (pipe != null) pipe.AllowNew = available;
            }
            internal void Tick()
            {
                if (disposed || !Initialize()) return;
                if (pending != 0)
                {
                    if (clock.Elapsed.TotalSeconds - pendingAt > 120) { pending = 0; Status("Steam 加入请求已过期，请重新接受邀请。"); }
                    else if (Idle && !Active && CooperativeMenu.Ready) { ulong id = pending; pending = 0; BeginJoin(id); }
                }
                if (starting && clock.Elapsed.TotalSeconds > deadline) throw new IOException("Steam 请求超时，请检查 Steam 网络后重试");
                if (pipe != null)
                {
                    if (pipe.Error.Length != 0) throw new IOException(pipe.Error);
                    if (!hosting && !joinedGame && pipe.ClientToken.Length != 0)
                    {
                        Set("lobbyBind", "127.0.0.1"); Set("lobbyAddress", "127.0.0.1");
                        Set("lobbyPort", pipe.LocalPort.ToString(CultureInfo.InvariantCulture)); Set("lobbyToken", pipe.ClientToken);
                        Call("StartLobby", false); pipe.SetClientEndpoint(ClientPort()); joinedGame = true; starting = false;
                        Status("Steam P2P 已连接，正在进行合作房间握手。");
                    }
                    if (clock.Elapsed.TotalSeconds >= nextState)
                    {
                        nextState = clock.Elapsed.TotalSeconds + 0.5;
                        if (SteamMatchmaking.GetLobbyOwner(new CSteamID(room)).m_SteamID != owner) throw new IOException("Steam 房主已退出；此版本不自动迁移房主");
                        pipe.CheckMembers();
                        var transport = GameTransport(); var lobby = Get("lobby") as LobbyConnection;
                        bool available = lobby != null && lobby.CanJoin && !Bool("interactiveActive");
                        if (hosting && transport != null)
                        {
                            object session = Get("networkSession") ?? Get("menuSession");
                            if (session != null)
                            {
                                available = (bool)session.GetType().GetProperty("AdvertiseLiveJoin").GetValue(session, null);
                                if (available) pipe.Token = (string)session.GetType().GetProperty("LiveJoinCode").GetValue(session, null);
                            }
                            Publish(available);
                        }
                    }
                }
                if (joinedGame && Idle) Close();
                if (starting && !Bool("lobbyOpen") && Get("lobby") == null && !Bool("interactiveActive")) Close();
            }
            internal void Draw(CooperativeNativePage page)
            {
                if (message.Length > 0) page.Label(message, false, false, false);
                if (Active)
                {
                    if (hosting && room != 0 && allow) page.Button("邀请 Steam 好友", () => SteamFriends.ActivateGameOverlayInviteDialog(new CSteamID(room)), true, true, true, false);
                    if (starting) page.Button("取消 Steam 请求", Cancel, true, true, false, false);
                }
                else if (Idle)
                {
                    page.Button("创建 Steam 好友房间", Create, initialized && !cancelledCreate && !cancelledJoin, true, true, false);
                    page.Label(initialized ? "加入好友：在 Steam 好友列表选择“加入游戏”，或接受好友邀请。" : "Steam 尚未就绪；登录 Steam 并从 Steam 启动游戏后可使用好友联机。", true);
                }
            }
            internal void Fail(Exception e)
            {
                while (e is TargetInvocationException && e.InnerException != null) e = e.InnerException;
                string error = "Steam 联机：" + e.Message;
                UnityEngine.Debug.LogWarning("[DnoCoop Steam] " + e);
                bool clearLobby = Active && !Bool("interactiveActive") && Get("networkSession") == null && Get("menuSession") == null;
                Close(); if (clearLobby) Call("ResetLobby");
                Set("lobbyError", error); Status(error);
            }
            void Cancel()
            {
                bool resetLobby = Get("lobby") != null;
                Close(); if (resetLobby) Call("ResetLobby");
            }
            internal void Close()
            {
                if (!Active && pending == 0) return;
                if (createPending) cancelledCreate = true;
                if (joinPending) cancelledJoin = true;
                if (pipe != null) { pipe.Dispose(); pipe = null; }
                if (initialized)
                {
                    if (hosting && room != 0) { SteamFriends.SetRichPresence("connect", null); SteamMatchmaking.SetLobbyJoinable(new CSteamID(room), false); }
                    if (room != 0) SteamMatchmaking.LeaveLobby(new CSteamID(room));
                }
                room = requested = pending = owner = 0; starting = joinedGame = hosting = allow = false;
                if (remembered) { Set("lobbyBind", oldBind); Set("lobbyPort", oldPort); Set("lobbyAddress", oldAddress); Set("lobbyToken", oldToken); remembered = false; }
                Status(""); Dirty();
            }
            public void Dispose()
            {
                Close(); disposed = true;
                if (joinCallback != null) joinCallback.Dispose(); if (richCallback != null) richCallback.Dispose(); if (launchCallback != null) launchCallback.Dispose();
                if (createResult != null) createResult.Dispose(); if (enterResult != null) enterResult.Dispose();
            }
        }
    }
}
