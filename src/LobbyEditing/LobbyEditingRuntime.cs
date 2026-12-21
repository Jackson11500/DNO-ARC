using System;
using System.Linq;
using System.Reflection;
using DnoCoop.Core;
using DnoCoop.GameAdapter;
using DnoCoop.Transport;

namespace DnoCoop.Runtime
{
    public static class LobbyEditingRuntime
    {
        static object owner;
        static LobbyConnection bound;
        static int lastVersion;
        static LobbySelection rendered;
        static bool gallery;
        static CooperativeMapEntry[] movies;
        static readonly BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
        static object Get(object p, string name) { return p.GetType().GetField(name, flags).GetValue(p); }
        static void Set(object p, string name, object value) { p.GetType().GetField(name, flags).SetValue(p, value); }
        static object Call(object p, string name, params object[] args)
        {
            try { return p.GetType().GetMethod(name, flags).Invoke(p, args); }
            catch (TargetInvocationException e) { throw e.InnerException ?? e; }
        }
        static bool Host(object p) { return (bool)Get(p, "interactiveHost"); }
        static bool Active(object p) { return (bool)Get(p, "interactiveActive"); }
        static void Dirty(object p) { Set(p, "nativePageDirty", true); }
        static void Action(object p, System.Action action)
        {
            try { action(); Set(p, "lobbyError", ""); }
            catch (Exception e) { Set(p, "lobbyError", e.Message); }
            Dirty(p);
        }
        static CooperativeMapEntry[] Maps(object p) { return (CooperativeMapEntry[])Get(p, "lobbyMaps"); }
        public static void Tick(object p)
        {
            if (p == null) return;
            var c = (LobbyConnection)Get(p, "lobby");
            if (c == null) { owner = null; bound = null; rendered = null; gallery = false; movies = null; return; }
            if (!ReferenceEquals(owner, p) || !ReferenceEquals(bound, c))
            {
                owner = p; bound = c; lastVersion = -1; rendered = null;
                gallery = false; movies = null;
                // A guest needs the same local catalog to browse and validate UI.
                // The host still resolves the authoritative catalog at commit.
                if (!Host(p) && Maps(p).Length == 0) Set(p, "lobbyMaps", CooperativeMenu.Maps());
                if (Host(p)) LobbyEditingTransport.Configure(c,
                    delegate(int mapId, int difficulty)
                    {
                        if (Active(p)) throw new InvalidOperationException("已经开始准备对局");
                        var map = Maps(p).SingleOrDefault(x => x.Id == mapId);
                        if (map == null) map = Movies(Maps(p)).SingleOrDefault(x => x.Id == mapId);
                        if (map == null) throw new InvalidOperationException("房主没有该地图");
                        // The same guarded selector is used by the host's own
                        // buttons; it preserves compatible settings before the
                        // original authoritative Select/ready-reset path.
                        Call(p, "SelectLobbyMap", map, difficulty); Dirty(p);
                    },
                    delegate(GameStartOptions options)
                    {
                        if (Active(p)) throw new InvalidOperationException("已经开始准备对局");
                        Call(p, "SelectStartOptions", options); Dirty(p);
                    });
            }
            LobbyEditingTransport.Tick(c);
            int v = LobbyEditingTransport.Version(c);
            if (v != lastVersion) { lastVersion = v; Dirty(p); }
        }
        public static void Release(object p) { if (ReferenceEquals(owner, p)) { owner = null; bound = null; rendered = null; lastVersion = -1; gallery = false; movies = null; } }
        static CooperativeMapEntry[] Movies(CooperativeMapEntry[] maps)
        { return movies ?? (movies = MovieGallery.Rows(maps)); }
        // The menu already owns a profile configuration here. Unlike a
        // campaign launch, a replay must not restore/overwrite profile caches.
        public static bool ReplayOnly(LobbySelection selected)
        { return MovieGallery.Validate(selected); }

        // Do not append synthetic entries to the ordinary map catalog. Native
        // difficulty controls and actual campaign nodes always see real maps.
        public static CooperativeMapEntry[] SummarySource(CooperativeMapEntry[] maps, LobbySelection selected)
        {
            if (selected == null || selected.Kind != LobbyEntryKind.Cinematic || maps.Any(m => m.Id == selected.Map))
                return maps;
            return Movies(maps);
        }
        public static string ChoiceLabel(LobbySelection selected)
        {
            if (selected.Kind == LobbyEntryKind.Cinematic && selected.MapContentHash != new string('0', 64))
                return "CG 回放";
            return LobbyDifficulty.SelectionName(selected);
        }
        public static bool DrawGallery(object p, CooperativeNativePage page, LobbySelection selected)
        {
            bool open = gallery;
            page.Button(open ? "返回关卡列表" : "CG 动画", delegate {
                gallery = !open;
                Set(p, "lobbyFilter", "");
                Dirty(p);
            }, true, false, false, true);
            if (!open) return false;
            page.Label("选择影片后回到房间概览，队友准备后由房主开始。回放不改变战役进度。");
            var filter = ((string)Get(p, "lobbyFilter") ?? "").Trim();
            var connection = (LobbyConnection)Get(p, "lobby");
            var expected = selected == null ? null : selected.Freeze();
            int matches = 0;
            foreach (var movie in Movies(Maps(p)))
            {
                var entry = movie;
                if (entry.Title.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0) continue;
                matches++;
                bool chosen = MovieGallery.Matches(selected, entry);
                page.Button((chosen ? "● 当前 · " : "") + entry.Title, delegate { Action(p, delegate {
                    if (connection == null || !ReferenceEquals(connection, Get(p, "lobby")) ||
                        !LobbyEditWire.SameBase(expected, connection.State.Selection))
                        throw new InvalidOperationException("房间设置已变化，请重新选择影片。");
                    SelectMapEntry(p, entry);
                    Set(p, "nativeRoomTab", 0);
                }); }, entry.CampaignAvailable);
            }
            if (matches == 0) page.Label(filter.Length == 0 ? "本机没有可用的 CG 动画。" : "没有匹配的影片，请修改搜索内容。");
            return true;
        }
        static void CurrentPage(object p)
        {
            var c = (LobbyConnection)Get(p, "lobby");
            if (rendered == null || c == null || !LobbyEditWire.SameBase(rendered, c.State.Selection))
                throw new InvalidOperationException("房间设置已变化，请按最新页面重新选择。");
        }
        public static void CommitOptions(object p, GameStartOptions options, LobbySelection expected)
        {
            var c = (LobbyConnection)Get(p, "lobby");
            if (c == null || !LobbyEditWire.SameBase(expected, c.State.Selection))
                throw new InvalidOperationException("房间设置已变化，请按最新页面重新选择。");
            Call(p, "SelectStartOptions", options);
        }
        public static bool SelectMap(object p, CooperativeMapEntry map, int difficulty)
        {
            if (Active(p)) throw new InvalidOperationException("已经开始准备对局");
            var c = (LobbyConnection)Get(p, "lobby");
            if (c == null || c.State.Started || c.State.HandedOff) throw new InvalidOperationException("房间已经开始或尚未就绪");
            bool host = Host(p);
            if (!host) CurrentPage(p);
            var prior = c.State.Selection;
            if (prior != null && prior.Rejoin) throw new InvalidOperationException("正在重返对局，不能修改开局设置");
            CheckMap(map, difficulty);
            if (SameMap(prior, map) && prior.Difficulty == difficulty) return true;
            var options = OptionsForMap(prior, map, difficulty);
            if (host)
            {
                // Validate before the original method advances Revision, picks
                // a new Epoch or clears a previously selected checkpoint path.
                try
                {
                    CooperativeMenu.ValidateSelection(new LobbySelection { Revision = prior == null ? 1u : checked(prior.Revision + 1),
                        Epoch = prior == null ? 1u : prior.Epoch, Map = map.Id, Difficulty = difficulty,
                        Kind = map.Cinematic ? LobbyEntryKind.Cinematic : LobbyEntryKind.Map,
                        MapContentHash = map.MapContentHash, Options = options });
                }
                catch (Exception e) { throw new InvalidOperationException("当前开局设置不适用于所选地图或难度，请先调整设置。" + e.Message, e); }
                return false;
            }
            LobbyEditingTransport.RequestMap(c, map.Id, difficulty); Dirty(p); return true;
        }
        static bool SameMap(LobbySelection prior, CooperativeMapEntry map)
        {
            return prior != null && !prior.Rejoin && prior.Map == map.Id && prior.MapContentHash == map.MapContentHash &&
                prior.Kind == (map.Cinematic ? LobbyEntryKind.Cinematic : LobbyEntryKind.Map);
        }
        static void CheckMap(CooperativeMapEntry map, int difficulty)
        {
            if (map == null || !map.CampaignAvailable || difficulty < 0 || difficulty >= map.Difficulties || difficulty >= map.DefaultOptions.Length)
                throw new InvalidOperationException("地图或难度不可选择");
        }
        public static GameStartOptions OptionsForMap(LobbySelection prior, CooperativeMapEntry map, int difficulty)
        {
            CheckMap(map, difficulty);
            var options = (SameMap(prior, map) ? prior.Options : map.DefaultOptions[difficulty]).Freeze();
            if (options.Sandbox != null && difficulty != 0) throw new InvalidOperationException("沙盒预设只有一个难度，不能保留沙盒设置切换到其他难度。");
            if (options.EndlessHealth == EndlessHealthRule.Growing && (difficulty >= map.HasWaves.Length || !map.HasWaves[difficulty]))
                throw new InvalidOperationException("所选难度没有敌潮，请先关闭“敌人生命持续成长”再切换难度。");
            options.Validate();
            return options;
        }
        public static GameStartOptions MapOptions(object p, CooperativeMapEntry map, int difficulty)
        { return OptionsForMap(((LobbyConnection)Get(p, "lobby")).State.Selection, map, difficulty); }
        public static void SelectMapEntry(object p, CooperativeMapEntry map)
        {
            var c = (LobbyConnection)Get(p, "lobby"); var prior = c == null ? null : c.State.Selection;
            Call(p, "SelectLobbyMap", map, SameMap(prior, map) ? prior.Difficulty : 0);
        }
        public static bool SelectOptions(object p, GameStartOptions options)
        {
            if (Host(p)) return false;
            if (Active(p)) throw new InvalidOperationException("已经开始准备对局");
            CurrentPage(p);
            LobbyEditingTransport.RequestOptions((LobbyConnection)Get(p, "lobby"), options); Dirty(p); return true;
        }
        public static bool DrawGuest(object p, CooperativeNativePage page, LobbySelection selected)
        {
            var c = (LobbyConnection)Get(p, "lobby");
            if (Host(p) || Active(p) || c == null) return false;
            Tick(p);
            rendered = selected == null ? null : selected.Freeze();
            int tab = (int)Get(p, "nativeRoomTab"); if (tab < 0 || tab > 2) { tab = 0; Set(p, "nativeRoomTab", 0); }
            page.Label("多人合作", true, true);
            string[] tabs = { "房间概览", "选择关卡", "关卡设置" };
            for (int i = 0; i < tabs.Length; i++)
            {
                int n = i;
                page.Button((tab == i ? "当前 · " : "") + tabs[i], delegate { Set(p, "nativeRoomTab", n); Dirty(p); }, true, true);
            }
            page.Button("离开大厅", delegate { Action(p, delegate { Call(p, "ResetLobby"); }); }, true, true);
            string error = (string)Get(p, "lobbyError"); if (error.Length > 0) page.Label(error, false, false, true);
            if (c.Error.Length > 0) page.Label(c.Error, false, false, true);
            string status = LobbyEditingTransport.Status(c); if (status.Length > 0) page.Label(status);
            if (selected == null) { page.Label("等待房主同步关卡…"); return true; }
            var map = SummarySource(Maps(p), selected).FirstOrDefault(x => x.Id == selected.Map);
            bool replay = map != null && map.Mode == "CG";
            page.Summary(replay ? "当前影片" : "当前关卡", map == null ? selected.Map.ToString() : map.Title,
                replay ? "CG 回放" : LobbyDifficulty.Name(selected.Map, selected.Difficulty));
            bool pending = LobbyEditingTransport.Pending(c);
            bool editable = LobbyEditingTransport.CanEdit(c) && !pending;
            if (tab == 0)
            {
                page.UsePlayerPanel(); page.BeginPlayerPanel();
                var roster = c.Roster;
                if (roster != null)
                {
                    for (int i = 0; i < roster.Names.Length; i++)
                    {
                        bool present = (roster.OccupiedMask & (1 << i)) != 0;
                        page.PlayerRow(roster.Names[i].Length > 0 ? roster.Names[i] : "席位 " + (i + 1), i == 0 ? "房主" : (i == roster.Recipient ? "你" : ""), !present ? "等待加入" : ((roster.ReadyMask & (1 << i)) != 0 ? "已准备" : "未准备"), present);
                    }
                }
                else
                {
                    page.PlayerRow(c.RemotePlayerName.Length > 0 ? c.RemotePlayerName : "房主", "房主", "已连接", c.Connected);
                    page.PlayerRow(CooperativeMenu.PlayerName, "你", c.State.Ready ? "已准备" : "未准备", true);
                }
                page.EndPlayerPanel();
                page.Button(c.State.Ready ? "取消准备" : (selected.Rejoin ? "加入当前对局" : "准备"), delegate { Action(p, delegate { c.SetReady(!c.State.Ready); }); }, c.Connected && c.Error.Length == 0 && c.State.Validated && !c.State.Started && !pending, false, true);
                page.Label("所有人均可选择关卡和开局设置，修改后需重新准备，由房主开始游戏。");
                return true;
            }
            if (!editable)
            { page.Label(pending ? "正在等待房主确认，稍后可继续操作。" : "当前正在加载、重返对局或连接尚未就绪，不能修改设置。"); return true; }
            if (tab == 1)
            {
                string filter = (string)Get(p, "lobbyFilter");
                page.Input("搜索关卡", filter, 64, delegate(string value) { Set(p, "lobbyFilter", value); }, delegate { Dirty(p); });
                page.Button("搜索", delegate { Dirty(p); }, true, false, false, true);
                if (DrawGallery(p, page, selected)) return true;
                page.ChoiceRow(new[] { "全部", "战役", "无尽", "沙盒", "挑战", "教学", "第三方" }, (int)Get(p, "nativeMapMode"), delegate(int mode) { Set(p, "nativeMapMode", mode); Dirty(p); });
                string[] modes = { "", "Campaign", "Endless", "Sandbox", "Block", "Tutorial", "CustomMap" };
                int category = (int)Get(p, "nativeMapMode"); if (category < 0 || category >= modes.Length) category = 0;
                foreach (var entry in Maps(p).Where(x => (category == 0 || x.Mode == modes[category]) && (x.Title + x.Mode + x.Id).IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0))
                {
                    var e = entry; bool chosen = selected.Map == e.Id && selected.Kind != LobbyEntryKind.Checkpoint;
                    page.Button((chosen ? "当前 · " : "") + e.Title + (e.Cinematic ? " · 纯过场" : ""), delegate { Action(p, delegate { SelectMapEntry(p, e); }); }, e.CampaignAvailable);
                    if (chosen && e.Difficulties > 0) LobbyDifficulty.DrawChoices(page, e.Id, selected.Difficulty, delegate(int d) { Action(p, delegate { Call(p, "SelectLobbyMap", e, d); }); });
                }
                return true;
            }
            if (map == null || selected.Kind != LobbyEntryKind.Map) page.Label("当前选择没有可调整的开局设置。");
            else Call(p, selected.Options.Sandbox == null ? "DrawNativeStartOptions" : "DrawNativeSandboxOptions", page, map, selected);
            return true;
        }
    }
}
