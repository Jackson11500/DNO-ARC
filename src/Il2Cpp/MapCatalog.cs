using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using DnoCoop.Core;
using N = DnoCoop.Il2Cpp.Native;
using P = System.IntPtr;

namespace DnoCoop.Il2Cpp
{
    // Main-thread reads only. Never retain borrowed Unity pointers in lobby
    // state or open a native panel to enumerate the configured presets.
    internal static partial class MapCatalog
    {
        internal sealed class Difficulty
        {
            internal readonly int Index, Size;
            internal readonly string Name;
            internal Difficulty(int index, string name, int size = 0)
            {
                Index = index;
                Name = name;
                Size = size;
            }
        }

        internal sealed class Perk
        {
            internal readonly int Id, Price;
            internal readonly string Title, Description;
            internal Perk(int id,int price,string title,string description)
            {
                Id=id;
                Price=price;
                Title=title;
                Description=description;
            }
        }

        internal sealed class PerkSet
        {
            internal static readonly PerkSet Empty=new PerkSet(0,new Perk[0]);
            internal readonly int Points;
            internal readonly Perk[] Items;
            internal PerkSet(int points,Perk[] items) { Points=points; Items=items; }

            internal SortedDictionary<int,int> Prices()
            {
                if(Points<0 || Items==null)throw new InvalidDataException("本机关卡加成信息异常。");
                var prices=new SortedDictionary<int,int>();
                foreach(var item in Items)
                {
                    if(item==null || item.Price<0 || prices.ContainsKey(item.Id))
                        throw new InvalidDataException("本机关卡加成价格异常或编号重复。");
                    prices.Add(item.Id,item.Price);
                }
                return prices;
            }
        }

        internal sealed class Map
        {
            internal readonly int Id, Mode;
            internal readonly string Title, Group;
            internal readonly Difficulty[] Difficulties;
            internal PerkSet Bonuses=PerkSet.Empty;
            internal Map(int id, string title, Difficulty[] difficulties, int mode=2, string group="")
            {
                Id = id;
                Mode = mode;
                Group = group ?? "";
                Title = title;
                Difficulties = difficulties;
            }
        }

        // System.Array.GetValue has several one-argument overloads. The v112
        // GetValueImpl(Int32) returns a boxed element without reading offsets.
        static unsafe P Element(P array, int index)
        {
            return N.Call(array, "GetValueImpl", (P)(&index));
        }

        // A number of array and attributed field types are unresolved indices
        // in the static metadata report. Check them before reading elements.
        static P Expect(P value, string type)
        {
            if (value != P.Zero)
            {
                P runtimeType = N.Call(value, "GetType");
                string actual = N.Text(N.Call(runtimeType, "get_FullName"));
                if (actual != type)
                    throw new InvalidDataException("地图类型不匹配，期望 " + type + "，实际为 " + actual);
            }
            return value;
        }

        static int Length(P array, int limit)
        {
            if (array == P.Zero) return 0;
            int length = N.Int(N.Call(array, "get_Length"));
            if (length < 0 || length > limit) throw new InvalidDataException("原版地图列表长度异常。");
            return length;
        }

        static int[] Order(P source, int count)
        {
            int[] indices = new int[count];
            if (source != P.Zero && N.Int(N.Call(source, "get_Length")) == count)
            {
                bool[] used = new bool[count];
                for (int i = 0; i < count; ++i)
                {
                    int index = N.Int(Element(source, i));
                    if (index < 0 || index >= count || used[index]) break;
                    used[index] = true;
                    indices[i] = index;
                    if (i == count - 1) return indices;
                }
            }
            for (int i = 0; i < count; ++i) indices[i] = i;
            return indices;
        }

        static string Localize(P key, string fallback)
        {
            string raw = N.Text(key);
            if (string.IsNullOrWhiteSpace(raw)) return fallback;
            string text = N.Text(N.Static("UI.LocalizationStrings", "GetMissionsString", key));
            return string.IsNullOrWhiteSpace(text) || text == raw ? fallback : text.Trim();
        }

        static P Panel(P menu)
        {
            if (!N.Alive(menu) || N.Bool(N.Field(menu, "inGame")) || N.Bool(N.Field(menu, "inMapEditor")))
                return P.Zero;
            P button = Expect(N.Field(menu, "endlessGameButton"), "MainMenuButton");
            if (!N.Alive(button) || !N.Bool(N.Call(button, "get_isActiveAndEnabled")) ||
                !N.Bool(N.Call(button, "get_Interactable"))) return P.Zero;
            P panel = Expect(N.Field(menu, "_endlessPanel"), "UI.MainMenuScripts.EndlessMissionsPanel");
            return N.Alive(panel) ? panel : P.Zero;
        }

        internal static string ModeName(int mode)
        {
            switch(mode)
            {
                case 1: return "战役";
                case 2: return "无尽";
                case 3: return "教学";
                case 4: return "挑战";
                case 5: return "沙盒";
                default: throw new InvalidDataException("未知关卡类型。");
            }
        }

        static Map Describe(P mission,int mode=2,string group="")
        {
            // MissionConfiguration is a plain managed object, unlike the
            // DifficultyConfiguration ScriptableObjects. Do not use Alive on it.
            // Metadata 112: MissionType.Endless = 2, GameFaction.Default = 0.
            if (mission == P.Zero || N.Int(N.Field(mission, "type")) != mode ||
                N.Int(N.Field(mission, "faction")) != 0 || N.Bool(N.Field(mission, "onlyCutscene")))
                return null;

            int id = N.Int(N.Field(mission, "missionId"));
            P array = Expect(N.Field(mission, "difficulties"), "ScriptableObjectDefinitions.DifficultyConfiguration[]");
            int count = Length(array, 256);
            if (count == 0) return null;
            var choices = new List<Difficulty>();
            foreach (int index in Order(Expect(N.Field(mission, "orderOfDifficulties"), "System.Int32[]"), count))
            {
                P config = Element(array, index);
                if (!N.Alive(config) || !N.Alive(Expect(N.Field(config, "mapGenerator"),
                    "ScriptableObjectDefinitions.MapGeneratorDefinition"))) continue;
                int size = N.Int(N.Call(config, "get_GlobalFieldSize"));
                if (size <= 0) continue;
                string name = Localize(N.Field(config, "difficultyName"),
                    "难度 " + (index + 1).ToString(CultureInfo.InvariantCulture));
                choices.Add(new Difficulty(index, name, size));
            }
            if (choices.Count == 0) return null;
            string title = Localize(N.Field(mission, "missionTitle"),
                ModeName(mode) + "地图 " + id.ToString(CultureInfo.InvariantCulture));
            return new Map(id, title, choices.ToArray(), mode, group);
        }

        internal static Map[] Read(P menu,Action<Map,P> configure=null)
        {
            P panel = Panel(menu);
            if (panel == P.Zero) return new Map[0];
            P array = Expect(N.Call(panel, "get_EndlessMissions"), "ScriptableObjectDefinitions.MissionConfiguration[]");
            int count = Length(array, 4096);
            var maps = new List<Map>();
            var seen = new HashSet<int>();
            for (int i = 0; i < count; ++i)
            {
                P mission=Element(array,i);
                Map map = Describe(mission);
                if (map == null) continue;
                if (!seen.Add(map.Id)) throw new InvalidDataException("原版关卡编号重复。");
                if(configure!=null)configure(map,mission);
                maps.Add(map);
            }
            return maps.ToArray();
        }

        // A catalog identity, not a digest of every map asset. Build and game
        // fingerprints are checked separately. Ignore language and button order.
        static string Identity(Map map, int difficulty)
        {
            var sizes = new SortedDictionary<int, int>();
            foreach (Difficulty item in map.Difficulties)
            {
                if (item == null || item.Index < 0 || item.Index > 255 || item.Size < 0 || sizes.ContainsKey(item.Index))
                    throw new InvalidDataException("本机关卡难度信息异常。");
                sizes.Add(item.Index, item.Size);
            }
            if (!sizes.ContainsKey(difficulty)) throw new InvalidDataException("本机没有该难度。");
            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream))
            using (var sha = SHA256.Create())
            {
                if (map.Mode == 2) writer.Write("DnoCoop.Endless.Default.1");
                else
                {
                    if (map.Mode < 1 || map.Mode > 5) throw new InvalidDataException("未知关卡类型。");
                    writer.Write("DnoCoop.Official.Default.1");
                    writer.Write(map.Mode);
                    writer.Write(map.Mode == 1 && map.Group == "战争迷雾");
                }
                writer.Write(map.Id);
                writer.Write(difficulty);
                writer.Write(sizes.Count);
                foreach (var pair in sizes)
                {
                    writer.Write(pair.Key);
                    writer.Write(pair.Value);
                }
                // Keep locale, display order and graphics out of the shared rules.
                var prices=map.Bonuses.Prices();
                if(prices.Count>0)
                {
                    writer.Write("DnoCoop.Perks.1");
                    writer.Write(map.Bonuses.Points);
                    writer.Write(prices.Count);
                    foreach(var price in prices) { writer.Write(price.Key); writer.Write(price.Value); }
                }
                writer.Flush();
                return BitConverter.ToString(sha.ComputeHash(stream.ToArray())).Replace("-", "");
            }
        }

        internal static LobbySelection Resolve(Map[] maps, int mapId, int difficulty)
        {
            Map selected = null;
            if (maps != null)
            {
                foreach (Map item in maps)
                {
                    if (item == null || item.Id != mapId) continue;
                    if (selected != null) throw new InvalidDataException("本机无尽地图编号重复。");
                    selected = item;
                }
            }
            if (selected == null || selected.Difficulties == null)
                throw new InvalidDataException("本机没有该关卡。");
            var result = new LobbySelection {
                Revision = 1, Epoch = 1, Kind = LobbyEntryKind.Map, Map = mapId,
                Difficulty = difficulty, MapContentHash = Identity(selected, difficulty),
                Options = new GameStartOptions()
            };
            result.Validate();
            return result;
        }
    }
}
