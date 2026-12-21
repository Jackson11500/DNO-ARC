using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using N = DnoCoop.Il2Cpp.Native;
using P = System.IntPtr;

namespace DnoCoop.Il2Cpp
{
    internal static partial class MapCatalog
    {
        const string PerkTypes = "ScriptableObjectDefinitions.";
        static readonly string[] PerkTables = { "Hints", "Researches", "UI", "Buildings", "Units" };

        // Match the old lobby's plain-text cards. In v112 GetUIString has
        // two one-argument overloads, so ask the named tables explicitly.
        static string PerkText(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return "";
            text = text.Replace("\r\n", "\n").Replace('\r', '\n')
                .Replace("&nbsp;", " ").Replace("&lt;", "<").Replace("&gt;", ">").Replace("&amp;", "&");
            text = Regex.Replace(text, @"<\s*br\s*/?\s*>", "\n", RegexOptions.IgnoreCase);
            text = Regex.Replace(text, @"</?[a-zA-Z#][^>]*>", "").Trim();
            if (text.Contains("!!!") || text.StartsWith("perk_", StringComparison.OrdinalIgnoreCase)) return "";
            foreach (char c in text) if (c >= '\u3400' && c <= '\u9fff') return text;
            return "";
        }

        static string PerkLabel(P entry, string field, Dictionary<string,string> translations)
        {
            P key = Expect(N.Field(entry, field), "System.String");
            string raw = N.Text(key);
            if (string.IsNullOrWhiteSpace(raw)) return "";
            string value;
            if (translations!=null && translations.TryGetValue(raw,out value)) return value;
            value=TranslatePerk(key,raw);
            if (translations!=null && translations.Count<4096) translations[raw]=value;
            return value;
        }

        static string TranslatePerk(P key,string raw)
        {
            string direct = PerkText(raw);
            if (direct.Length != 0) return direct;
            foreach (string table in PerkTables)
            {
                try
                {
                    string text = PerkText(N.Text(N.Static("UI.LocalizationStrings", "TryGetStringAtTable",
                        N.StringValue(table), key, P.Zero)));
                    if (text.Length != 0) return text;
                }
                catch (InvalidOperationException)
                {
                    // Some language packs can lack a table or reject null format arguments.
                    if (table != "Hints") continue;
                    try
                    {
                        string hint = PerkText(N.Text(N.Static("UI.LocalizationStrings", "GetHintsString", key)));
                        if (hint.Length != 0) return hint;
                    }
                    catch (InvalidOperationException) { }
                }
            }
            return "";
        }

        static Perk DescribePerk(P entry, int id, int price, Dictionary<string,string> translations)
        {
            string title = PerkLabel(entry, "perkName", translations);
            string body = PerkLabel(entry, "perkDescription", translations);
            if (title.Length == 0 && body.Length != 0) title = body.Split('\n')[0].Trim();
            if (title.Length == 0) title = "开局加成 " + id.ToString(CultureInfo.InvariantCulture);
            if (body.Length == 0) body = "暂无加成说明";
            else if (body == title) body = "";
            else if (body.StartsWith(title + "\n", StringComparison.Ordinal)) body = body.Substring(title.Length).Trim();
            return new Perk(id, price, title, body);
        }

        // Called while enumerating a validated human mission on the menu
        // thread. No native pointer is retained by the catalog or its entries.
        internal static PerkSet ReadPerks(P mission, int mode, Action<int,P> offerIcon, bool presentation=true,
            Dictionary<string,string> translations=null)
        {
            // Sandbox uses its own settings. Cinematics cannot start with perks.
            if (mission == P.Zero || mode < 1 || mode > 4) return PerkSet.Empty;
            Expect(mission, PerkTypes + "MissionConfiguration");
            if (N.Int(N.Field(mission, "type")) != mode || N.Int(N.Field(mission, "faction")) != 0 ||
                N.Bool(N.Field(mission, "onlyCutscene"))) return PerkSet.Empty;
            P def = Expect(N.Field(mission, "perksDefinition"), PerkTypes + "PerksDefinition");
            if (!N.Alive(def)) return PerkSet.Empty;
            P pool = Expect(N.Field(def, "poolDefinition"), PerkTypes + "PerksPoolDefinition");
            if (!N.Alive(pool)) return PerkSet.Empty;
            int points = N.Int(N.Field(mission, "availablePerkPoints"));
            if (points < 0) throw new InvalidDataException("开局加成点数异常。");

            P available = Expect(N.Field(def, "availablePerks"), "System.Int32[]");
            int count = Length(available, 65536);
            var ids = new HashSet<int>();
            for (int i = 0; i < count; i++) ids.Add(N.Int(Element(available, i)));
            if (ids.Count == 0) return PerkSet.Empty;

            // Same intersection and ID ordering as NativeStartConfiguration.Available.
            // Validate the whole selection before offering any icon handles.
            P entries = Expect(N.Field(pool, "perks"), PerkTypes + "PerkData[]");
            count = Length(entries, 65536);
            var indices = new SortedDictionary<int,int>();
            for (int i = 0; i < count; i++)
            {
                P entry = Element(entries, i);
                if (entry == P.Zero) throw new InvalidDataException("开局加成数据缺失。");
                int id = N.Int(N.Field(entry, "perkId"));
                if (!ids.Contains(id)) continue;
                if (indices.ContainsKey(id) || N.Int(N.Field(entry, "perkPrice")) < 0)
                    throw new InvalidDataException("开局加成编号重复或费用异常。");
                indices.Add(id, i);
            }
            if (indices.Count == 0) return PerkSet.Empty;
            var perks = new List<Perk>(indices.Count);
            foreach (var pair in indices)
            {
                P entry = Element(entries, pair.Value);
                int price = N.Int(N.Field(entry, "perkPrice"));
                if (!presentation)
                {
                    perks.Add(new Perk(pair.Key, price, "", ""));
                    continue;
                }
                perks.Add(DescribePerk(entry, pair.Key, price, translations));
                if (offerIcon == null) continue;
                P icon;
                try { icon = Expect(N.Field(entry, "sprite"), "UnityEngine.Sprite"); }
                catch (InvalidDataException) { continue; }
                if (N.Alive(icon)) offerIcon(pair.Key, icon);
            }
            return new PerkSet(points, perks.ToArray());
        }
    }
}
