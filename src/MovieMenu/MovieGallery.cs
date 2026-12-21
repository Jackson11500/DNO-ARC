using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using DnoCoop.Core;
using ScriptableObjectDefinitions;
using UI;

namespace DnoCoop.GameAdapter
{
    // A replay is a lobby-only selection. Its stable id never becomes a mission
    // id in native code, and resolving it always starts with installed content.
    public static class MovieGallery
    {
        internal sealed class Entry
        {
            internal CooperativeMapEntry Row;
            internal MissionConfiguration Mission;
            internal int Difficulty;
            internal CutSceneData Data;
            internal int Source;
        }

        static CommonConfigurationDefinition Common()
        { throw new InvalidOperationException("Movie gallery not merged"); }

        public static string Identity(int source, int difficulty, string guid, bool blocked, bool hold)
        {
            if (String.IsNullOrEmpty(guid) || difficulty < 0 || difficulty > 255)
                throw new InvalidDataException("过场资源标识无效。");
            string key = "DNO-CG-1/" + source.ToString(CultureInfo.InvariantCulture) + "/" +
                difficulty.ToString(CultureInfo.InvariantCulture) + "/" + guid + "/" + blocked + "/" + hold;
            return CampaignProgress.Hash(Encoding.UTF8.GetBytes(key));
        }

        // Colliding real maps take precedence. An ambiguous replay is removed,
        // never renumbered according to the local language or installed DLC.
        public static int Id(string hash)
        { return Int32.Parse(hash.Substring(0, 8), NumberStyles.HexNumber, CultureInfo.InvariantCulture); }
        public static CooperativeMapEntry Row(string title, string hash)
        {
            return new CooperativeMapEntry {
                Id = Id(hash), Title = title, Mode = "CG", Cinematic = true, CampaignAvailable = true,
                MapContentHash = hash, Difficulties = 1, HasWaves = new[] { false },
                DefaultOptions = new[] { new GameStartOptions() }
            };
        }

        public static bool Matches(LobbySelection s, CooperativeMapEntry row)
        {
            if (s == null || row == null || s.Kind != LobbyEntryKind.Cinematic || row.Mode != "CG" ||
                s.Map != row.Id || s.Difficulty != 0 || !row.Cinematic || !row.CampaignAvailable) return false;
            // p103 live rejoin offers only the running map id. The reliable movie
            // baseline still verifies catalog hash and expected clip on receipt.
            return s.MapContentHash == row.MapContentHash || (s.Rejoin && s.MapContentHash == new string('0', 64));
        }

        public static bool Validate(LobbySelection selection)
        {
            if (selection == null || selection.Kind != LobbyEntryKind.Cinematic) return false;
            selection.Validate();
            var replay = Resolve(selection.Map, selection.Difficulty);
            if (replay == null)
            {
                if (selection.MapContentHash != new string('0', 64))
                    throw new InvalidDataException("本机没有对应的 CG 动画，请确认游戏版本及已安装内容。");
                return false;
            }
            if (!Matches(selection, replay.Row)) throw new InvalidDataException("双方 CG 内容不一致。");
            return true;
        }

        public static Packet[] Pack(Packet packet)
        { return packet == null ? new Packet[0] : new[] { packet }; }

        public static void CheckMovie(Packet packet)
        {
            if (packet == null || packet.Kind != MessageKind.CinematicState)
                throw new InvalidDataException("独立回放不接受战役进度。");
        }

        internal static Entry Resolve(int id, int difficulty)
        {
            if (difficulty != 0) return null;
            return Collect().SingleOrDefault(e => e.Row.Id == id);
        }

        public static CooperativeMapEntry[] Rows(CooperativeMapEntry[] maps)
        {
            var order = new Dictionary<int, int>();
            foreach (var map in maps) if (!order.ContainsKey(map.Id)) order.Add(map.Id, order.Count);
            return Collect().OrderBy(e => order.ContainsKey(e.Source) ? order[e.Source] : Int32.MaxValue)
                .Select(e => e.Row).ToArray();
        }

        static void Add(List<Entry> list, HashSet<string> seen, MissionConfiguration mission, int difficulty,
                        CutSceneData data, string title)
        {
            if (data.timelineAssetReference == null || !data.Exist) return;
            var guid = data.timelineAssetReference.AssetGUID;
            if (String.IsNullOrEmpty(guid) || !seen.Add(guid)) return;
            string hash = Identity(mission.missionId, difficulty, guid, data.skipBlocked, data.stayOnEnd);
            list.Add(new Entry { Row = Row(title, hash), Mission = mission, Source = mission.missionId,
                Difficulty = difficulty, Data = data });
        }

        public static string BranchName(string field)
        {
            if (field == "mission7xAltewrnativeCutscene") return "第 7 关 X · 另一条路线";
            if (field == "mission10RightCutscene") return "第 10 关 · 右侧路线";
            if (field == "mission10aRightCutscene") return "第 10 关 A · 右侧路线";
            if (field == "mission7BossPhase1Cutscene") return "战争迷雾 · 第 7 关 · 首领第一阶段";
            const string prefix = "mission", branch = "ChangeMissionBranch";
            int end = field.IndexOf(branch, StringComparison.Ordinal);
            if (!field.StartsWith(prefix, StringComparison.Ordinal) || end <= prefix.Length) return null;
            return "第 " + field.Substring(prefix.Length, end - prefix.Length).ToUpperInvariant() + " 关 · 分支";
        }

        // Use precisely the definitions mapped by CinematicContentCatalog.AddInner.
        static void AddInner(List<Entry> list, HashSet<string> seen, MissionConfiguration anchor,
                             InnerMissionEventsSettings settings, bool dlc)
        {
            if (settings == null || anchor == null) return;
            foreach (var field in typeof(InnerMissionEventsSettings).GetFields(BindingFlags.Public | BindingFlags.Instance)
                .OrderBy(f => f.Name, StringComparer.Ordinal))
            {
                string name = BranchName(field.Name);
                if (name == null) continue;
                var value = field.GetValue(settings);
                bool branch = value is ChangeMissionBranchPanel.ChangeMissionPanelData;
                var def = branch ? ((ChangeMissionBranchPanel.ChangeMissionPanelData)value).cutScenesDefinition : value as CutScenesDefinition;
                if (def == null) continue;
                Add(list, seen, anchor, 0, def.startScene, name + (branch ? " · 左" : " · 开场"));
                Add(list, seen, anchor, 0, def.endScene, name + (branch ? " · 右" : " · 结尾"));
            }
            if (!dlc || settings.fowMissions == null) return;
            var fow = settings.fowMissions.mission7BossPhase1Cutscene;
            if (fow == null) return;
            var boss = BranchName("mission7BossPhase1Cutscene");
            Add(list, seen, anchor, 0, fow.startScene, boss + " · 开场");
            Add(list, seen, anchor, 0, fow.endScene, boss + " · 结尾");
        }

        static Entry[] Collect()
        {
            var common = Common();
            var list = new List<Entry>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var maps = HumanMapCatalog.Enumerate(common);
            var reserved = new HashSet<int>(maps.Select(m => m.missionId)) { -1, 0 };
            bool dlc = common.DLC1MissionTree != null && CampaignMenuExtension.DlcInstalled();
            MissionConfiguration anchor = null;
            // Base-game clips always win duplicate GUIDs when DLC is present.
            foreach (var m in maps.Where(m => m.type != MissionConfiguration.MissionType.CustomMap)
                .OrderBy(m => CampaignMenuExtension.IsDlc(common, m.missionId)).ThenBy(m => m.missionId))
            {
                bool extra = CampaignMenuExtension.IsDlc(common, m.missionId);
                if ((extra && !dlc) || m.difficulties == null) continue;
                string label = LocalizationStrings.GetMissionsString(m.missionTitle);
                if (String.IsNullOrEmpty(label) || label == m.missionTitle)
                    label = "战役 " + m.missionId.ToString(CultureInfo.InvariantCulture);
                if (extra) label = "战争迷雾 · " + label;
                for (int i = 0; i < m.difficulties.Length && i < 256; i++)
                {
                    var d = m.difficulties[i];
                    if (d == null) continue;
                    if (!extra && i == 0 && !m.onlyCutscene && anchor == null) anchor = m;
                    var config = d.cutScenesConfig;
                    if (config == null || (m.onlyCutscene && (config.startScene.timelineAssetReference == null || !config.startScene.Exist))) continue;
                    string suffix = i == 0 ? "" : " · 版本 " + (i + 1).ToString(CultureInfo.InvariantCulture);
                    Add(list, seen, m, i, config.startScene, label + (m.onlyCutscene ? " · 剧情" : " · 开场") + suffix);
                    Add(list, seen, m, i, config.endScene, label + " · 结尾" + suffix);
                }
            }
            if (anchor != null)
                AddInner(list, seen, anchor, common.globalSettings.data.innerMissionEventsSettings, dlc);
            return list.GroupBy(e => e.Row.Id).Where(g => !reserved.Contains(g.Key) && g.Count() == 1)
                .Select(g => g.Single()).ToArray();
        }
    }
}
