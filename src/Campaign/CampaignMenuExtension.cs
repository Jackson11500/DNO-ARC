using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using DnoCoop.Core;
using ScriptableObjectDefinitions;
using UI;
using Utility;

namespace DnoCoop.GameAdapter
{
    // This type is merged into the adapter. No additional runtime DLL is required.
    public static class CampaignMenuExtension
    {
        static CommonConfigurationDefinition routeCommon;
        static int[] routeSelected;
        static Dictionary<int, int[]> routeCache;
        static CommonConfigurationDefinition legacyCommon;
        static string legacyHash;
        public const string KnownInstalled = "4B78EC0523429EA55DAC66A0CF0DAEF6B4BB3EF2C3D50CA45859ECB3BF81EB66";

        public static bool DlcInstalled()
        {
            var availability = DlcAvailability.Instance;
            return availability != null && availability.IsInitialized && availability.GetState(DlcType.FogOfWar) == DlcState.Installed;
        }

        public static bool IsDlc(CommonConfigurationDefinition common, int id)
        {
            return common.DLC1MissionTree != null && common.DLC1MissionTree.GetConfig(id) != null;
        }

        public static Dictionary<int, int[]> ResolveAllRoutes(CampaignRouteNode[] graph, IEnumerable<int> selected)
        {
            // Supply temporary traversal permissions; never award completions here.
            return CampaignEntryRoutes.Resolve(graph, graph.SelectMany(n => n.Next).Select(l => l.Id), selected);
        }

        public static Dictionary<int, int[]> EntryRoutes(CommonConfigurationDefinition common)
        {
            var profile = Profiles.CurrentProfileData;
            if (profile == null || profile.CurrentCampaignProfile == null) throw new InvalidOperationException("No cooperative campaign profile");
            var selected = profile.CurrentCampaignProfile.completedLinks;
            if (ReferenceEquals(routeCommon, common) && routeCache != null && routeSelected.SequenceEqual(selected)) return routeCache;
            var graph = common.campaignMissionTree.nodes.Select(n => new CampaignRouteNode {
                Id = n.id, Next = n.nextMissionsLinks.Select(l => new CampaignRouteLink { Id = l.id, Next = l.nextMission, ByTrigger = l.byTrigger }).ToArray()
            }).ToArray();
            var result = ResolveAllRoutes(graph, selected);
            routeCommon = common; routeSelected = selected.ToArray(); routeCache = result;
            return result;
        }

        public static void SelectRoute(CampaignProfile profile, int[] route)
        {
            // p103 requires every selected route link to be in Unlocked. Record only
            // the selected prerequisites, leaving completed mission/difficulty records intact.
            var history = new HashSet<int>(profile.allCompletedLinks);
            foreach (int id in route) if (id != 0 && id != -1) history.Add(id);
            profile.allCompletedLinks = history;
            profile.completedLinks = new List<int>(route);
        }

        public static void PrepareEntry(CommonConfigurationDefinition common, int map)
        {
            if (!CampaignProfileAdapter.AllowAward()) throw new InvalidOperationException("Only the host can prepare a campaign route");
            var mission = HumanMapCatalog.Enumerate(common).SingleOrDefault(m => m.missionId == map);
            if (mission == null || (int)mission.type != 1) throw new InvalidDataException("Not an installed human campaign node");
            var profile = Profiles.CurrentProfileData;
            if (profile == null) throw new InvalidOperationException("No cooperative profile");
            if (IsDlc(common, map))
            {
                if (!DlcInstalled()) throw new InvalidOperationException("Fog of War must be installed and available in the game");
                if (profile.fogOfWarCampaignProfile == null) profile.fogOfWarCampaignProfile = new CampaignProfileFogOfWar();
                profile.fogOfWarCampaignProfile.CurrentMissionId = map;
            }
            else
            {
                int[] route;
                if (!EntryRoutes(common).TryGetValue(map, out route)) throw new InvalidOperationException("No valid campaign route for map " + map);
                SelectRoute(profile.CurrentCampaignProfile, route);
            }
            Profiles.SaveProfileToJson();
        }

        public static MissionConfiguration[] MergeMaps(MissionConfiguration[] original, MissionConfiguration[] extra)
        {
            var result = new List<MissionConfiguration>(original);
            var seen = original.ToDictionary(m => m.missionId);
            foreach (var m in extra)
            {
                if (m == null) continue;
                MissionConfiguration prior;
                if (seen.TryGetValue(m.missionId, out prior))
                {
                    if (!ReferenceEquals(prior, m)) throw new InvalidOperationException("Ambiguous DLC map ID " + m.missionId);
                }
                else { seen.Add(m.missionId, m); result.Add(m); }
            }
            return result.OrderBy(m => m.missionId).ToArray();
        }

        public static MissionConfiguration[] AppendDlc(MissionConfiguration[] original, CommonConfigurationDefinition common, bool includeInternal)
        {
            // The internal catalog describes installed content independently of account
            // ownership. Gameplay entry still goes through DlcInstalled on every resolve.
            if (includeInternal && !ReferenceEquals(legacyCommon, common))
            {
                legacyHash = LegacyCatalogHash(original, common);
                legacyCommon = common;
            }
            if (common.DLC1MissionTree == null || (!includeInternal && !DlcInstalled())) return original;
            return MergeMaps(original, common.DLC1MissionTree.MissionConfigs.ToArray());
        }

        public static string LegacyCatalogHash(MissionConfiguration[] maps, CommonConfigurationDefinition common)
        {
            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream, Encoding.UTF8, true))
            {
                writer.Write(maps.Length);
                foreach (var m in maps.OrderBy(m => m.missionId))
                {
                    writer.Write(m.missionId); writer.Write((int)m.faction); writer.Write(m.onlyCutscene);
                    writer.Write(m.difficulties == null ? 0 : m.difficulties.Length);
                }
                var nodes = common.campaignMissionTree.nodes.OrderBy(n => n.id).ToArray();
                writer.Write(nodes.Length);
                foreach (var n in nodes)
                {
                    writer.Write(n.id); writer.Write(n.nextMissionsLinks.Count);
                    foreach (var l in n.nextMissionsLinks.OrderBy(l => l.id))
                    { writer.Write(l.id); writer.Write(l.nextMission); writer.Write(l.byTrigger); }
                }
                writer.Flush(); return CampaignProgress.Hash(stream.ToArray());
            }
        }

        public static CampaignProgress MigrateChecked(CampaignProgress state, string installedHash, string oldHash)
        {
            if (state.CatalogHash == installedHash || String.IsNullOrEmpty(oldHash)) return state;
            bool knownAlias = oldHash == KnownInstalled && (state.CatalogHash == "4468A663FE62A25200671418F90F9D9958F53A828D6351AE3E4375AD3F7C0D6C" || state.CatalogHash == "A531EC58955A41A5FBDEEB63F3D042C56A63871B8376956D90D720A02ED0D159");
            // Caller still validates every map, difficulty and link after rebinding.
            return state.CatalogHash == oldHash || knownAlias ? state.RebindCatalog(state.CatalogHash, installedHash) : state;
        }

        public static CampaignProgress Migrate(CampaignProgress state, string installedHash)
        { return MigrateChecked(state, installedHash, legacyHash); }

        public static CooperativeMapEntry[] DecorateMaps(CooperativeMapEntry[] entries, CommonConfigurationDefinition common)
        {
            if (common.DLC1MissionTree == null || !DlcInstalled()) return entries;
            var ids = new HashSet<int>(common.DLC1MissionTree.MissionConfigs.Where(m => m != null).Select(m => m.missionId));
            foreach (var entry in entries) if (ids.Contains(entry.Id))
            {
                entry.Title = "战争迷雾 · " + entry.Title;
                entry.CampaignAvailable = true;
                // The legacy current-route badge describes the base campaign only.
                entry.CampaignCurrent = false;
            }
            return entries;
        }

        public static MissionConfiguration[] CinematicMaps(CommonConfigurationDefinition common)
        {
            var original = HumanMapCatalog.Enumerate(common);
            // Content IDs must remain identical when a base-game session has peers
            // with different DLC ownership. This does not permit DLC entry.
            return common.DLC1MissionTree == null ? original : MergeMaps(original, common.DLC1MissionTree.MissionConfigs.Where(m => m != null && (int)m.faction == 0).ToArray());
        }

        public static MissionConfiguration ResolveCinematic(int map, int difficulty, CommonConfigurationDefinition common)
        {
            var mission = HumanMapCatalog.ResolveEntry(common, map, difficulty);
            if (!mission.onlyCutscene || (common.campaignMissionTree.GetNodeByMissionId(map) == null && !IsDlc(common, map)))
                throw new InvalidOperationException("Not an official human cinematic campaign node");
            return mission;
        }

        public static bool AlreadyCompleted(CommonConfigurationDefinition common, int map)
        {
            var profile = Profiles.CurrentProfileData;
            if (IsDlc(common, map)) return profile.fogOfWarCampaignProfile != null && profile.fogOfWarCampaignProfile.completedMission.Contains(map);
            var node = common.campaignMissionTree.GetNodeByMissionId(map);
            if (node == null) throw new InvalidOperationException("Unknown campaign node " + map);
            return node.nextMissionsLinks.Any(l => profile.CurrentCampaignProfile.completedLinks.Contains(l.id));
        }

        public static void ProjectDlc(ProfileData profile, CommonConfigurationDefinition common)
        {
            if (common.DLC1MissionTree == null) return;
            if (profile.fogOfWarCampaignProfile == null) profile.fogOfWarCampaignProfile = new CampaignProfileFogOfWar();
            var nodes = common.DLC1MissionTree.NodeMap;
            var completed = new HashSet<int>(profile.completedMissionsData.Where(m => nodes.ContainsKey(m.id) && m.difficultyIndexes != null && m.difficultyIndexes.Count != 0).Select(m => m.id));
            var fog = profile.fogOfWarCampaignProfile;
            // Preserve local chronology where known; p103 has no DLC branch-order field.
            var ordered = fog.completedMission.Where(id => !nodes.ContainsKey(id) || completed.Contains(id)).Distinct().ToList();
            foreach (var n in nodes.Values.OrderBy(n => n.missionOrder).ThenBy(n => n.id))
                if (completed.Contains(n.id) && !ordered.Contains(n.id)) ordered.Add(n.id);
            fog.completedMission = ordered;
        }

        public static void AppendDlcCinematics(object catalog, string path, InnerMissionEventsSettings settings, BinaryWriter writer)
        {
            if (settings.fowMissions == null) return;
            var add = catalog.GetType().GetMethod("Add", BindingFlags.Instance | BindingFlags.NonPublic);
            add.Invoke(catalog, new object[] { path + "/fowMissions/mission7BossPhase1Cutscene", settings.fowMissions.mission7BossPhase1Cutscene, writer });
        }

        public static void AppendDlcDialogue(object catalog, string path, object root, BinaryWriter writer)
        {
            var settings = root as InnerMissionEventsSettings;
            if (settings == null || settings.fowMissions == null) return;
            var add = catalog.GetType().GetMethod("Add", BindingFlags.Instance | BindingFlags.NonPublic);
            foreach (var field in typeof(FOWMissionsConfig).GetFields(BindingFlags.Public | BindingFlags.Instance).Where(f => f.FieldType == typeof(CharacterMessageContainer)).OrderBy(f => f.Name, StringComparer.Ordinal))
                add.Invoke(catalog, new object[] { path + "/fowMissions/" + field.Name, field.GetValue(settings.fowMissions), writer });
        }
    }
}
