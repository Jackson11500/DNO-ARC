using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using DnoCoop.Core;
using N = DnoCoop.Il2Cpp.Native;
using P = System.IntPtr;

namespace DnoCoop.Il2Cpp
{
    internal static class Native
    {
        static readonly List<object> values = new List<object> { null };
        static readonly Dictionary<P,string> types = new Dictionary<P,string>();
        internal static readonly Dictionary<string,string> labels = new Dictionary<string,string>();
        internal static readonly HashSet<P> dead = new HashSet<P>();
        internal static int spriteReads,tableReads;
        internal static bool hintsUnavailable;
        internal static P Typed(string type, object value)
        {
            P p = new P(values.Count);
            values.Add(value);
            types[p] = type;
            return p;
        }
        internal static P Obj(string type) { return Typed(type, new Dictionary<string,P>()); }
        internal static P Box(object value)
        {
            if (value == null) return P.Zero;
            return value is P ? (P)value : Typed(value.GetType().FullName, value);
        }
        static object Get(P p) { return values[p.ToInt32()]; }
        internal static void Set(P p, string name, object value) { ((Dictionary<string,P>)Get(p))[name] = Box(value); }
        internal static P Field(P p, string name)
        {
            if (name == "sprite") spriteReads++;
            return ((Dictionary<string,P>)Get(p))[name];
        }
        internal static bool Alive(P p)
        {
            if (p == P.Zero) return false;
            if (types[p] != "ScriptableObjectDefinitions.PerksDefinition" &&
                types[p] != "ScriptableObjectDefinitions.PerksPoolDefinition" && types[p] != "UnityEngine.Sprite")
                throw new Exception("Unity operation on " + types[p]);
            return !dead.Contains(p);
        }
        internal static string Text(P p) { return (string)Get(p) ?? ""; }
        internal static P StringValue(string text) { return Box(text); }
        internal static int Int(P p) { return (int)Get(p); }
        internal static bool Bool(P p) { return (bool)Get(p); }
        internal static P Static(string type, string name, params P[] args)
        {
            if (type != "UI.LocalizationStrings") throw new Exception("Unexpected native class");
            string label;
            if (name == "GetHintsString" && args.Length == 1)
                return labels.TryGetValue("Hints/" + Text(args[0]), out label) ? Box(label) : P.Zero;
            tableReads++;
            if (name != "TryGetStringAtTable" || args.Length != 3 || args[2] != P.Zero)
                throw new Exception("Unexpected localization API " + name);
            if (hintsUnavailable && Text(args[0]) == "Hints") throw new InvalidOperationException("No table");
            string key = Text(args[1]);
            return labels.TryGetValue(Text(args[0]) + "/" + key, out label) ? Box(label) : args[1];
        }
        internal static unsafe P Call(P p, string name, params P[] args)
        {
            if (name == "GetValueImpl" && args.Length == 1)
                return Box(((Array)Get(p)).GetValue(*(int*)args[0]));
            if (args.Length != 0) throw new Exception("Invalid arguments");
            switch (name)
            {
                case "GetType": return Box(types[p]);
                case "get_FullName": return p;
                case "get_Length": return Box(((Array)Get(p)).Length);
                default: throw new Exception("Unexpected method " + name);
            }
        }
    }

    static class TestOfficialPerks
    {
        const string D = "ScriptableObjectDefinitions.";
        static int checks;
        static void Check(bool condition, string message)
        {
            if (!condition) throw new Exception(message);
            Console.WriteLine("PASS " + message);
            ++checks;
        }
        static P Entry(int id, int cost, string name, string desc, P sprite)
        {
            P item = N.Obj(D + "PerkData");
            N.Set(item, "perkId", id);
            N.Set(item, "perkPrice", cost);
            N.Set(item, "perkName", name);
            N.Set(item, "perkDescription", desc);
            N.Set(item, "sprite", sprite);
            return item;
        }
        static void Reject(P mission, string reason)
        {
            bool rejected = false;
            try { MapCatalog.ReadPerks(mission, 2, (id, icon) => { throw new Exception("Premature sprite"); }); }
            catch (InvalidDataException) { rejected = true; }
            Check(rejected, reason);
        }
        static void Main(string[] args)
        {
            P mission = N.Obj(D + "MissionConfiguration"), def = N.Obj(D + "PerksDefinition");
            P pool = N.Obj(D + "PerksPoolDefinition"), icon = N.Obj("UnityEngine.Sprite");
            P expired = N.Obj("UnityEngine.Sprite"), wrong = N.Obj("UnityEngine.Texture");
            N.dead.Add(expired);
            N.Set(mission, "type", 2);
            N.Set(mission, "faction", 0);
            N.Set(mission, "onlyCutscene", false);
            N.Set(mission, "perksDefinition", def);
            N.Set(mission, "availablePerkPoints", 3);
            N.Set(def, "poolDefinition", pool);
            int[] ids = { 8, 2, 0, 1, 2, 3, 4, 5, 9 };
            N.Set(def, "availablePerks", ids);
            N.labels.Add("Hints/perk_fountain_description", "<b>+1 城市喷泉(I)</b><BR /><br>&lt;color=red&gt;免费建筑&lt;/color&gt;");
            N.labels.Add("Researches/perk_magic_name", "灵魂水晶");
            N.labels.Add("Hints/hint", "灵魂水晶\r\n<i>提高掉落概率</i>&nbsp;&amp; 加成");
            N.labels.Add("UI/perk_house_name", "房屋");
            N.labels.Add("Buildings/wall", "城墙");
            N.labels.Add("Units/troop", "步兵");
            P[] entries = {
                Entry(8, 1, null, "文字说明", P.Zero), Entry(2, 4, "perk_magic_name", "hint", expired),
                Entry(0, 0, "perk_fountain_name", "perk_fountain_description", icon),
                Entry(7, 1, "未开放", null, icon), Entry(1, 2, "perk_house_name", null, wrong),
                Entry(3, 1, "wall", "城墙", P.Zero), Entry(4, 1, "troop", "伤害<br>增加", P.Zero),
                Entry(5, 1, "perk_missing_name", "!!! 无翻译", P.Zero)
            };
            string arrayType = D + "PerkData[]";
            P items = N.Typed(arrayType, entries);
            N.Set(pool, "perks", items);
            var cache=new Dictionary<string,string>();
            var first = MapCatalog.ReadPerks(mission, 2, null,true,cache);
            int reads=N.tableReads;
            var repeated=MapCatalog.ReadPerks(mission, 2, null,true,cache);
            Check(reads>0 && reads==N.tableReads && repeated.Items[0].Title==first.Items[0].Title,
                "shared keys translated once per room");
            Check(N.spriteReads == 0 && first.Points == 3, "optional icon callback; exact mission budget");
            var icons = new Dictionary<int,P>();
            var set = MapCatalog.ReadPerks(mission, 2, icons.Add);
            Check(set.Items.Select(p => p.Id).SequenceEqual(new[] { 0, 1, 2, 3, 4, 5, 8 }),
                "distinct and sorted available IDs intersect pool, unknown IDs omitted");
            Check(icons.Count == 1 && icons[0] == icon, "live Sprite only, skip missing, wrong type, expired and unavailable");
            Check(set.Items[0].Title == "+1 城市喷泉(I)" && set.Items[0].Description == "免费建筑",
                "description fallback, escaped TMP tags and real line breaks");
            Check(set.Items[2].Title == "灵魂水晶" && set.Items[2].Description == "提高掉落概率 & 加成",
                "research title, repeated heading removed, CRLF and HTML entities");
            Check(set.Items[1].Title == "房屋" && set.Items[3].Title == "城墙" && set.Items[4].Title == "步兵",
                "UI, Buildings and Units lookup");
            Check(set.Items[3].Description == "" && set.Items[4].Description == "伤害\n增加" &&
                set.Items[5].Title == "开局加成 5" && set.Items[5].Description == "暂无加成说明",
                "no internal keys, missing-translation sentinels or duplicated descriptions");
            Check(set.Items[6].Title == "文字说明", "literal Chinese description fallback");
            var prices = set.Items.ToDictionary(p => p.Id, p => p.Price);
            var selection = new GameStartOptions { Perks = new[] { 0, 1, 3 } };
            Check(selection.ValidatePerks(prices, set.Points) == 3, "real Core budget accepts free perk and exact sum");
            selection.Perks = new[] { 2 };
            bool tooMuch = false;
            try { selection.ValidatePerks(prices, set.Points); }
            catch (InvalidDataException) { tooMuch = true; }
            Check(tooMuch, "over-budget choice remains visible and rejected by Core");
            Check(new[] { typeof(MapCatalog.Perk), typeof(MapCatalog.PerkSet) }.All(t =>
                t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).All(f =>
                f.FieldType == typeof(string) || f.FieldType == typeof(int) || f.FieldType == typeof(MapCatalog.Perk[]))),
                "catalog entries carry no native pointers or handles");
            N.hintsUnavailable = true;
            var fallback = MapCatalog.ReadPerks(mission, 2, null);
            Check(fallback.Items[0].Title == "+1 城市喷泉(I)" && fallback.Items[2].Title == "灵魂水晶",
                "Hints fallback and later tables remain available on lookup failure");
            N.hintsUnavailable = false;
            for (int mode = 1; mode <= 5; ++mode)
            {
                N.Set(mission, "type", mode);
                Check(MapCatalog.ReadPerks(mission, mode, null).Items.Length == (mode == 5 ? 0 : 7), "mission mode " + mode);
            }
            Check(MapCatalog.ReadPerks(mission, 2, null).Items.Length == 0, "mode mismatch rejected");
            N.Set(mission, "type", 2);
            N.Set(mission, "onlyCutscene", true);
            Check(MapCatalog.ReadPerks(mission, 2, null).Items.Length == 0, "cinematics excluded");
            N.Set(mission, "onlyCutscene", false);
            N.Set(mission, "faction", 1);
            Check(MapCatalog.ReadPerks(mission, 2, null).Items.Length == 0, "other factions excluded");
            N.Set(mission, "faction", 0);
            N.dead.Add(pool);
            Check(MapCatalog.ReadPerks(mission, 2, null).Items.Length == 0, "destroyed pool ignored");
            N.dead.Remove(pool);
            N.Set(def, "availablePerks", P.Zero);
            Check(MapCatalog.ReadPerks(mission, 2, null).Items.Length == 0, "missing available list ignored");
            N.Set(def, "availablePerks", new int[65537]);
            Reject(mission, "available list bound");
            N.Set(def, "availablePerks", new long[] { 1 });
            Reject(mission, "wrong element type rejected before unboxing");
            N.Set(def, "availablePerks", ids);
            N.Set(pool, "perks", N.Typed(arrayType, new P[65537]));
            Reject(mission, "pool size bound");
            N.Set(pool, "perks", N.Typed(arrayType, new[] { entries[2], P.Zero }));
            Reject(mission, "incomplete pool rejected before offering sprites");
            N.Set(pool, "perks", N.Typed(arrayType, entries.Concat(new[]{ entries[2] }).ToArray()));
            Reject(mission, "duplicate selected pool ID rejected before offering sprites");
            N.Set(pool, "perks", items);
            N.Set(mission, "availablePerkPoints", -1);
            Reject(mission, "negative points rejected");
            N.Set(mission, "availablePerkPoints", 0);
            Check(MapCatalog.ReadPerks(mission, 2, null).Items[0].Price == 0, "free option retained at zero budget");
            N.Set(entries[0], "perkPrice", -1);
            Reject(mission, "negative price rejected");
            if (args.Length != 0) Audit(args[0]);
            Console.WriteLine("Checks passed " + checks);
        }

        static void Audit(string path)
        {
            var names = new HashSet<string>();
            foreach (string line in File.ReadLines(path))
            {
                string[] row = line.Split('\t');
                if (row.Length == 7 && row[0] == "DNO.Main")
                    names.Add(row[2] + " " + row[1] + "." + row[3] + "=" + row[5] + " " + row[4] + " " + row[6]);
            }
            foreach (string expected in new[] {
                "MissionConfiguration.type=" + D + "MissionConfiguration/MissionType",
                "MissionConfiguration.faction=" + D + "MissionConfiguration/GameFaction",
                "MissionConfiguration.onlyCutscene=System.Boolean", "MissionConfiguration.availablePerkPoints=System.Int32",
                "MissionConfiguration.perksDefinition=" + D + "PerksDefinition",
                "PerksDefinition.poolDefinition=" + D + "PerksPoolDefinition", "PerksDefinition.availablePerks=System.Int32[]",
                "PerksPoolDefinition.perks=" + D + "PerkData[]", "PerkData.perkId=System.Int32",
                "PerkData.perkPrice=System.Int32", "PerkData.perkName=System.String",
                "PerkData.perkDescription=System.String", "PerkData.sprite=UnityEngine.Sprite" })
                if (!names.Contains("field " + D + expected + "  ")) throw new InvalidDataException("Missing " + expected);
            Check(names.Contains("static method UI.LocalizationStrings.TryGetStringAtTable=System.String 3 System.String tableKey, System.String key, System.Object[] args") &&
                names.Contains("static method UI.LocalizationStrings.GetHintsString=System.String 1 System.String key"),
                "v112 perk fields and localization API declarations");
        }
    }
}
