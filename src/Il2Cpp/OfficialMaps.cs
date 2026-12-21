using System;
using System.Collections.Generic;
using System.IO;
using N = DnoCoop.Il2Cpp.Native;
using P = System.IntPtr;

namespace DnoCoop.Il2Cpp
{
    // Read only the game's existing menu assets. No panel activation, route
    // selection, profile initialization, DLC refresh or loading of workshop data.
    internal static partial class MapCatalog
    {
        const string Definitions = "ScriptableObjectDefinitions.";
        const string MissionTypeName = Definitions + "MissionConfiguration";
        const string Availability = "Utility.DlcAvailability";

        static bool Available(P menu, string field)
        {
            P button = Expect(N.Field(menu, field), "MainMenuButton");
            return N.Alive(button) && N.Bool(N.Call(button, "get_isActiveAndEnabled")) &&
                N.Bool(N.Call(button, "get_Interactable"));
        }

        internal static unsafe bool DlcInstalled()
        {
            P value = Expect(N.Static(Availability, "get_Instance"), Availability);
            if (!N.Alive(value) || !N.Bool(N.Call(value, "get_IsInitialized"))) return false;
            // Do not infer the numeric value from declaration order. MainCampaign
            // and FogOfWar are not zero-based on all versions of the game.
            if (N.Signature(Availability, "GetState", 1) != "Utility.DlcState (" + Definitions + "DlcType)")
                throw new InvalidDataException("DLC status signature changed");
            int fog = N.Int(N.StaticField(Definitions + "DlcType", "FogOfWar"));
            int installed = N.Int(N.StaticField("Utility.DlcState", "Installed"));
            return N.Int(N.Call(value, "GetState", (P)(&fog))) == installed;
        }

        // Both campaign trees store reference types in closed List<T>s.
        // Check the count before enumerating and the concrete type of each
        // borrowed item before reading any of its fields.
        static unsafe P[] Items(P list, string type, int max)
        {
            if (list == P.Zero) return new P[0];
            int count = N.Int(N.Call(list, "get_Count"));
            if (count < 0 || count > max) throw new InvalidDataException("Unexpected campaign list size");
            var result = new P[count];
            for (int i = 0; i < count; i++)
                result[i] = Expect(N.Call(list, "get_Item", (P)(&i)), Definitions + type);
            return result;
        }

        sealed class OfficialCatalog
        {
            readonly List<Map> rows = new List<Map>();
            readonly HashSet<int> endless = new HashSet<int>();
            readonly HashSet<int> seen = new HashSet<int>(), conflicts = new HashSet<int>();
            readonly Action<string> log;

            readonly Action<Map,P> configure;
            internal OfficialCatalog(Action<string> log,Action<Map,P> configure) { this.log=log;this.configure=configure; }

            void Note(string detail)
            {
                if (log != null) log("Official catalog " + detail);
            }

            void Category(string name, Action read)
            {
                int start = rows.Count;
                try { read(); }
                catch (Exception e) { Note(name + " unavailable: " + e.GetType().Name); }
                Note(name + " count=" + (rows.Count - start));
            }

            void Add(P mission, int mode, string group)
            {
                if (mission == P.Zero) return;
                try
                {
                    Map map = Describe(Expect(mission, MissionTypeName), mode, group);
                    if (map == null) return;
                    if (endless.Contains(map.Id)) { Note("skipped collision with endless id=" + map.Id); return; }
                    if (!seen.Add(map.Id)) { conflicts.Add(map.Id); return; }
                    if(configure!=null)configure(map,mission);
                    rows.Add(map);
                }
                catch (Exception e) { Note("skipped mode=" + mode + " entry: " + e.GetType().Name); }
            }

            void AddArray(P source, int mode, string group)
            {
                P array = Expect(source, MissionTypeName + "[]");
                int count = Length(array, 4096);
                for (int i = 0; i < count; i++) Add(Element(array, i), mode, group);
            }

            void Challenges(P common)
            {
                P blocks = Expect(N.Field(common, "specialMissionBlocks"), Definitions + "SpecialMissionBlockConfiguration[]");
                int count = Length(blocks, 256);
                for (int i = 0; i < count; i++)
                {
                    try
                    {
                        P block = Element(blocks, i);
                        if (block == P.Zero || N.Bool(N.Field(block, "isInternal"))) continue;
                        string title = Localize(N.Field(block, "blockTitle"), "");
                        AddArray(N.Field(block, "missions"), 4, title);
                    }
                    catch (Exception e) { Note("skipped challenge block " + i + ": " + e.GetType().Name); }
                }
            }

            void Campaign(P common)
            {
                P tree = Expect(N.Field(common, "campaignMissionTree"), Definitions + "CampaignTree");
                if (!N.Alive(tree)) return;
                P[] nodes = Items(N.Field(tree, "nodes"), "CampaignTreeNode", 512);
                var order = new List<int>();
                var missions = new Dictionary<int,P>();
                var next = new Dictionary<int,HashSet<int>>();
                foreach (P node in nodes)
                {
                    if (node == P.Zero) continue;
                    P mission = Expect(N.Field(node, "config"), MissionTypeName);
                    if (mission == P.Zero) continue;
                    int id = N.Int(N.Field(mission, "missionId"));
                    if (missions.ContainsKey(id)) throw new InvalidDataException("Ambiguous campaign mission");
                    order.Add(id);
                    missions.Add(id, mission);
                    var children = new HashSet<int>();
                    foreach (P link in Items(N.Field(node, "nextMissionsLinks"), "CampaignMissionLink", 64))
                        if (link != P.Zero) children.Add(N.Int(N.Field(link, "nextMission")));
                    next.Add(id, children);
                }
                // Match the original campaign's route origin. Keep cinematic
                // and non-human nodes as edges, but never offer them as maps.
                if (!missions.ContainsKey(0)) return;
                var pending = new Queue<int>();
                var indegree = new Dictionary<int,int>();
                pending.Enqueue(0);
                indegree.Add(0, 0);
                while (pending.Count > 0)
                {
                    foreach (int child in next[pending.Dequeue()])
                    {
                        if (!missions.ContainsKey(child)) continue;
                        if (!indegree.ContainsKey(child))
                        {
                            indegree.Add(child, 0);
                            pending.Enqueue(child);
                        }
                        indegree[child]++;
                    }
                }
                // Choose the earliest serialized node among currently legal
                // choices, just like LocalPresentation.OrderIds in 1.1.17.
                while (indegree.Count != 0)
                {
                    int chosen = order.FindIndex(key => indegree.ContainsKey(key) && indegree[key] == 0);
                    if (chosen < 0) { Note("skipped cyclic campaign routes"); break; }
                    int id = order[chosen];
                    indegree.Remove(id);
                    Add(missions[id], 1, "本体战役");
                    foreach (int child in next[id]) if (indegree.ContainsKey(child)) indegree[child]--;
                }
            }

            void FogOfWar(P common)
            {
                if (!DlcInstalled()) return;
                P tree = Expect(N.Field(common, "DLC1MissionTree"), Definitions + "CustomCampaignTree");
                if (!N.Alive(tree)) return;
                var sorted = new SortedDictionary<int,List<P>>();
                foreach (P node in Items(N.Field(tree, "nodes"), "CustomCampaignTree+CustomCampaignTreeNode", 512))
                {
                    if (node == P.Zero) continue;
                    int rank = N.Int(N.Field(node, "missionOrder"));
                    if (!sorted.ContainsKey(rank)) sorted.Add(rank, new List<P>());
                    sorted[rank].Add(N.Field(node, "config"));
                }
                foreach (var group in sorted.Values)
                    foreach (P mission in group) Add(mission, 1, "战争迷雾");
            }

            void OtherModes(P menu)
            {
                P defaults = Expect(N.Field(menu, "defaultSettings"),
                    "Components.SingletonComponents.DefaultSettingsSingletonManagedWrapper");
                if (!N.Alive(defaults)) return;
                P common = Expect(N.Field(defaults, "\u0441ommonConfiguration"), Definitions + "CommonConfigurationDefinition");
                if (!N.Alive(common)) return;
                Category("campaign", () => { if (Available(menu, "campaignButton")) Campaign(common); });
                Category("fog-of-war", () => { if (Available(menu, "campaignButton")) FogOfWar(common); });
                Category("challenge", () => { if (Available(menu, "specialMissionButton")) Challenges(common); });
                Category("tutorial", () => { if (Available(menu, "tutorialButton")) Add(N.Field(common, "tutorialMission"), 3, ""); });
                Category("sandbox", () =>
                {
                    if (!Available(menu, "sandboxButton")) return;
                    P sandbox = Expect(N.Field(common, "globalSandboxConfig"), Definitions + "ConfigOverrides.SandboxGlobalConfig");
                    if (N.Alive(sandbox)) AddArray(N.Field(sandbox, "presets"), 5, "");
                });
            }

            internal Map[] Collect(P menu)
            {
                if (!N.Alive(menu) || N.Bool(N.Field(menu, "inGame")) || N.Bool(N.Field(menu, "inMapEditor")))
                    return new Map[0];
                Category("endless", () =>
                {
                    foreach (Map map in Read(menu,configure)) { endless.Add(map.Id); rows.Add(map); }
                });
                Category("other", () => OtherModes(menu));
                if (conflicts.Count != 0)
                {
                    rows.RemoveAll(map => conflicts.Contains(map.Id));
                    Note("omitted ambiguous IDs=" + conflicts.Count);
                }
                return rows.ToArray();
            }
        }

        internal static Map[] ReadOfficial(P menu, Action<string> log,Action<Map,P> configure=null)
        {
            return new OfficialCatalog(log,configure).Collect(menu);
        }
    }
}
