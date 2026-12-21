using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using ScriptableObjectDefinitions;
using TMPro;
using UI;
using UnityEngine;
using UnityEngine.UI;

namespace DnoCoop.GameAdapter
{
    // Local menu presentation only. The original click delegates retain room authority.
    public static class LobbyPerkPresentation
    {
        sealed class Visual { public Sprite Icon; }
        static readonly ConditionalWeakTable<CooperativePerkEntry, Visual> visuals = new ConditionalWeakTable<CooperativePerkEntry, Visual>();
        static FieldInfo contentField, fontField, scaleField, roundedField;
        static bool warned;
        static void Bind()
        {
            if (contentField != null) return;
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var type = typeof(CooperativeNativePage);
            var content = type.GetField("content", flags);
            var font = type.GetField("font", flags);
            var scale = type.GetField("scale", flags);
            var rounded = type.GetField("rounded", flags);
            if (content == null || font == null || scale == null || rounded == null)
                throw new MissingFieldException("CooperativeNativePage presentation fields");
            fontField = font; scaleField = scale; roundedField = rounded; contentField = content;
        }

        public static string PlainText(string text)
        {
            if (String.IsNullOrEmpty(text)) return "";
            text = text.Replace("\r\n", "\n").Replace("\r", "\n");
            text = Regex.Replace(text, @"<\s*br\s*/?\s*>", "\n", RegexOptions.IgnoreCase);
            // Native hints contain TMP formatting. Keep the menu's plain-text safety.
            text = Regex.Replace(text, @"</?(?:b|i|u|s|color|font|size|align|line-height|cspace|mspace|voffset|indent|link|style|sprite|nobr)(?:\s[^>]*|=[^>]*)?>", "", RegexOptions.IgnoreCase);
            text = text.Replace("&nbsp;", " ").Replace("&lt;", "<").Replace("&gt;", ">").Replace("&amp;", "&");
            return text.Trim();
        }
        static bool Chinese(string text)
        {
            if (text == null) return false;
            foreach (char c in text) if (c >= '\u3400' && c <= '\u9fff') return true;
            return false;
        }
        public static string ChooseTitle(string localizedName, string description, int id)
        {
            string title = PlainText(localizedName);
            if (Chinese(title) && title.IndexOf("!!!", StringComparison.Ordinal) < 0 && !title.StartsWith("perk_", StringComparison.OrdinalIgnoreCase)) return title;
            string plain = PlainText(description);
            if (Chinese(plain) && plain.IndexOf("!!!", StringComparison.Ordinal) < 0)
            {
                foreach (string part in plain.Split('\n')) if (!String.IsNullOrWhiteSpace(part)) return part.Trim();
            }
            return "开局加成 " + id;
        }
        public static string DescriptionBody(string description, string title)
        {
            string plain = PlainText(description);
            if (plain == title) return "";
            if (plain.StartsWith(title + "\n", StringComparison.Ordinal)) return plain.Substring(title.Length).Trim();
            return plain;
        }
        static string Localized(string key)
        {
            if (String.IsNullOrEmpty(key) || LocalizationStrings.currentTables == null) return "";
            foreach (string tableName in new[] { "Hints", "Researches", "UI", "Buildings", "Units" })
            {
                UnityEngine.Localization.Tables.StringTable table;
                if (!LocalizationStrings.currentTables.TryGetValue(tableName, out table) || table == null) continue;
                var entry = table.GetEntry(key);
                if (entry != null && !String.IsNullOrEmpty(entry.Value)) return entry.Value;
            }
            return Chinese(key) ? key : "";
        }
        public static CooperativePerkEntry CreateEntry(PerkData data)
        {
            if (data == null) throw new ArgumentNullException("data");
            string description = PlainText(Localized(data.perkDescription));
            var entry = new CooperativePerkEntry {
                Id = data.perkId, Price = data.perkPrice,
                Name = ChooseTitle(Localized(data.perkName), description, data.perkId),
                Description = String.IsNullOrEmpty(description) ? "暂无加成说明" : description
            };
            visuals.Add(entry, new Visual { Icon = data.sprite });
            return entry;
        }
        static RectTransform Node(Transform parent, string name)
        {
            var rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
            rect.SetParent(parent, false);
            return rect;
        }
        static TMP_Text Text(Transform parent, TMP_FontAsset font, string value, float size, Color color)
        {
            var rect = Node(parent, "Text");
            var label = rect.gameObject.AddComponent<TextMeshProUGUI>();
            label.font = font; label.fontSize = size; label.color = color;
            label.text = value; label.richText = false; label.raycastTarget = false;
            label.enableWordWrapping = true; label.alignment = TextAlignmentOptions.TopLeft;
            return label;
        }
        public static void DrawCard(CooperativeNativePage page, string originalTitle, Action action, bool enabled, bool navigation, bool primary, bool compact, CooperativePerkEntry perk, bool active)
        {
            if (page == null || perk == null) throw new ArgumentNullException("page/perk");
            RectTransform root = null;
            try
            {
            Bind();
            var parent = (RectTransform)contentField.GetValue(page);
            var font = (TMP_FontAsset)fontField.GetValue(page);
            float scale = (float)scaleField.GetValue(page);
            root = Node(parent, "开局加成 " + perk.Id);
            var background = root.gameObject.AddComponent<Image>();
            background.sprite = (Sprite)roundedField.GetValue(page); background.type = Image.Type.Sliced;
            background.color = active ? new Color(.34f, .25f, .21f, 1) : new Color(.20f, .18f, .18f, 1);
            var button = root.gameObject.AddComponent<Button>(); button.targetGraphic = background; button.interactable = enabled;
            if (action != null) button.onClick.AddListener(action.Invoke);
            var layout = root.gameObject.AddComponent<HorizontalLayoutGroup>();
            layout.padding = new RectOffset(Mathf.RoundToInt(14*scale), Mathf.RoundToInt(14*scale), Mathf.RoundToInt(12*scale), Mathf.RoundToInt(12*scale));
            layout.spacing = 16*scale; layout.childAlignment = TextAnchor.MiddleLeft;
            layout.childControlWidth = true; layout.childControlHeight = true;
            layout.childForceExpandWidth = false; layout.childForceExpandHeight = false;
            var rootSize = root.gameObject.AddComponent<LayoutElement>(); rootSize.minHeight = 96*scale; rootSize.flexibleWidth = 1;
            Visual visual;
            if (visuals.TryGetValue(perk, out visual) && visual.Icon != null)
            {
                var iconNode = Node(root, "原版图标");
                var icon = iconNode.gameObject.AddComponent<Image>();
                icon.sprite = visual.Icon; icon.preserveAspect = true; icon.raycastTarget = false;
                var iconSize = iconNode.gameObject.AddComponent<LayoutElement>();
                iconSize.minWidth = iconSize.preferredWidth = 72*scale;
                iconSize.minHeight = iconSize.preferredHeight = 72*scale;
            }
            var body = Node(root, "说明");
            var bodySize = body.gameObject.AddComponent<LayoutElement>(); bodySize.minWidth = 0; bodySize.preferredWidth = 0; bodySize.flexibleWidth = 1;
            var stack = body.gameObject.AddComponent<VerticalLayoutGroup>();
            stack.childControlHeight = true; stack.childControlWidth = true;
            stack.childForceExpandHeight = false; stack.childForceExpandWidth = true; stack.spacing = 5*scale;
            string title = ChooseTitle(perk.Name, perk.Description, perk.Id);
            var heading = Text(body, font, title, 20*scale, new Color(.95f,.92f,.87f,1));
            heading.fontStyle = FontStyles.Bold;
            string description = DescriptionBody(perk.Description, title);
            if (description.Length != 0) Text(body, font, description, 17*scale, new Color(.78f,.76f,.73f,1));
            Text(body, font, (active ? "已选择" : "未选择") + "  ·  " + perk.Price + " 点", 16*scale, active ? new Color(1,.76f,.43f,1) : new Color(.72f,.70f,.68f,1));
            }
            catch (Exception error)
            {
                if (root != null) { root.gameObject.SetActive(false); UnityEngine.Object.Destroy(root.gameObject); }
                if (!warned) { warned = true; Debug.LogWarning("[DnoCoop perk presentation] " + error); }
                page.Button((active ? "已选择：" : "选择：") + ChooseTitle(perk.Name, perk.Description, perk.Id) + " · " + perk.Price + " 点", action, enabled, navigation, primary, compact);
                string body = DescriptionBody(perk.Description, ChooseTitle(perk.Name, perk.Description, perk.Id));
                if (body.Length != 0) page.Label(body);
            }
        }
        // The original loop's label is folded into DrawCard, not emitted twice.
        public static void CardDescription(CooperativeNativePage page, string value, bool navigation, bool heading, bool warning) { }
    }
}
