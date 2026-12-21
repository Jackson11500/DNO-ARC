using System;
using System.Collections.Generic;
using System.Linq;
using P = System.IntPtr;

namespace DnoCoop.Il2Cpp
{
    // A managed tree of test objects. IntPtr values are list indices, never
    // pointers. No Unity binaries, interop, runtime handles or GUI are used.
    internal static class Native
    {
        const string Rect = "UnityEngine.RectTransform";
        const string TextLabel = "TMPro.TextMeshProUGUI";
        const string Input = "TMPro.TMP_InputField";
        const string Toggle = "UnityEngine.UI.Toggle";

        sealed class Item
        {
            internal P Id, Owner, Parent, Graphic, Viewport, Label;
            internal string Kind, Text = "";
            internal bool Active = true, Enabled = true, On, Destroyed;
            internal int Limit;
            internal float Size;
        }
        static readonly List<Item> items = new List<Item> { null };
        static P menu, options, face, canvas;
        internal static bool InGame, InEditor, Hidden, MissingMenu, MissingOptions, MissingFont;
        internal static int Handles;
        internal static readonly List<string> Destroyed = new List<string>();

        static Item Get(P p) { return items[p.ToInt32()]; }
        static Item Owner(P p) { return Get(Get(p).Owner); }
        static P Add(string kind, P owner, string text = "")
        {
            var p = new P(items.Count);
            items.Add(new Item { Id = p, Kind = kind, Owner = owner == P.Zero ? p : owner, Text = text });
            return p;
        }
        internal static P NewObject(string name) { return Add("GO", P.Zero, name); }
        internal static P StringValue(string value) { return Add("string", P.Zero, value); }
        internal static P TypeOf(string name) { return Add("type", P.Zero, name); }
        internal static string Text(P p) { return Get(p).Text; }
        internal static P Need(P p, string name)
        {
            if (p == P.Zero) throw new InvalidOperationException(name);
            return p;
        }
        internal static bool Alive(P p)
        {
            return p != P.Zero && !Get(p).Destroyed && !Owner(p).Destroyed &&
                (Owner(p).Parent == P.Zero || Alive(Owner(p).Parent));
        }
        static bool Visible(P p)
        {
            return Alive(p) && Owner(p).Active && (Owner(p).Parent == P.Zero || Visible(Owner(p).Parent));
        }
        static P Box(bool b) { return new P(b ? 1 : 0); }
        internal static bool Bool(P p) { return p != P.Zero; }
        internal static int Int(P p) { return p.ToInt32(); }
        internal static float Float(P p) { return p.ToInt32() == -1 ? .5f : p.ToInt32(); }

        internal static void Reset()
        {
            if (Handles != 0) throw new Exception("Leaked references");
            items.Clear();
            items.Add(null);
            Destroyed.Clear();
            InGame = InEditor = Hidden = MissingMenu = MissingOptions = MissingFont = false;
            var root = NewObject("Canvas");
            canvas = Add("UnityEngine.Canvas", root);
            Add(Rect, root);
            var main = NewObject("MainMenu");
            Get(main).Parent = root;
            menu = Add("UI.MainMenuScripts.MainMenu", main);
            Add(Rect, main);
            var button = NewObject("Options");
            Get(button).Parent = main;
            options = Add("OptionsButton", button);
            Add(Rect, button);
            Add(TextLabel, button);
            face = Add("Font", P.Zero);
        }
        internal static P Field(P receiver, string key)
        {
            if (receiver != menu) throw new Exception("Unexpected receiver");
            switch (key)
            {
                case "inGame": return Box(InGame);
                case "inMapEditor": return Box(InEditor);
                case "optionsButton": return MissingOptions ? P.Zero : options;
                default: throw new MissingFieldException(key);
            }
        }
        internal static string Clipboard;
        internal static P Static(string type, string method, params P[] args)
        {
            if (type == "UnityEngine.Screen" && method == "get_height") return new P(1080);
            if(type=="UnityEngine.GUIUtility" && method=="set_systemCopyBuffer") { Clipboard=Text(args[0]); return P.Zero; }
            if (type == "UnityEngine.Object" && method == "FindObjectOfType" && Text(args[0]) == Get(menu).Kind)
                return MissingMenu ? P.Zero : menu;
            if (type == "UnityEngine.Object" && method == "Destroy")
            {
                if (!Alive(args[0]) || Get(args[0]).Kind != "GO" || Get(args[0]).Active)
                    throw new Exception("Expected a disabled live root before Destroy");
                Destroyed.Add(Text(args[0]));
                Get(args[0]).Destroyed = true;
                return P.Zero;
            }
            throw new MissingMethodException(method);
        }
        static IEnumerable<Item> Find(string kind)
        {
            return items.Skip(1).Where(i => i.Kind == kind && Alive(i.Id));
        }
        static P Component(P obj, string kind) { return Find(kind).Single(i => i.Owner == Owner(obj).Id).Id; }
        internal static P ChildComponent(P obj, string type)
        {
            if (obj != options || type != "TMPro.TMP_Text") throw new Exception("Invalid text template");
            return Component(obj, TextLabel);
        }
        internal static void Parent(P child, P parent)
        {
            if (Owner(child).Active || !Alive(parent)) throw new Exception("Expected an inactive child and live parent");
            Owner(child).Parent = Owner(parent).Id;
        }
        internal static P Call(P obj, string method, params P[] args)
        {
            if (!Alive(obj)) throw new Exception("Called on a destroyed component");
            var item = Get(obj);
            switch (method)
            {
                case "get_gameObject": return item.Owner;
                case "get_activeInHierarchy": return Box(!Hidden && Visible(obj));
                case "get_transform": return Component(obj, Rect);
                case "get_parent": return Component(Owner(obj).Parent, Rect);
                case "get_font": return MissingFont ? P.Zero : face;
                case "get_scaleFactor": return new P(-1);
                case "get_fontSize": return new P(24);
                case "GetSiblingIndex": return new P(2);
                case "GetComponentInParent": return Text(args[0]) == Get(canvas).Kind ? canvas : P.Zero;
                case "AddComponent":
                    if (item.Kind != "GO" || item.Active) throw new Exception("Control should be wired while inactive");
                    return Add(Text(args[0]), obj);
                case "get_isOn": return Box(item.On);
                case "get_text": return StringValue(item.Text);
                case "set_font": Need(args[0], "font"); break;
                case "set_sprite":
                    if(args[0]!=P.Zero) {Need(args[0],"sprite");IconSets++;}
                    break;
                case "set_text": item.Text = Text(args[0]); break;
                case "get_targetGraphic": return item.Graphic;
                case "set_viewport": case "set_content": Need(args[0],"scroll area"); break;
                case "set_targetGraphic": item.Graphic = args[0]; break;
                case "set_textViewport": item.Viewport = args[0]; break;
                case "set_textComponent": item.Label = args[0]; break;
                default: throw new MissingMethodException(method);
            }
            return P.Zero;
        }
        internal static void SetInt(P p, string method, int value)
        {
            if (!Alive(p)) throw new Exception("Set on a destroyed component");
            switch (method)
            {
                case "SetActive": Get(p).Active = value != 0; break;
                case "SetIsOnWithoutNotify": Get(p).On = value != 0; break;
                case "set_interactable": Get(p).Enabled = value != 0; break;
                case "set_characterLimit": Get(p).Limit = value; break;
                case "set_horizontal": case "set_vertical": case "set_fontStyle": case "set_preserveAspect":
                case "set_richText": case "set_raycastTarget": case "set_alignment":
                case "set_enableAutoSizing": case "SetSiblingIndex":
                case "set_overrideSorting": case "set_sortingOrder": break;
                default: throw new MissingMethodException(method);
            }
        }
        internal static int ScrollResets,IconSets;
        internal static P TestIcon {get{return face;}}
        internal static void SetFloat(P p, string method, float value)
        {
            Need(p, method);
            if (method == "set_fontSize") Get(p).Size = value;
            if (method == "set_verticalNormalizedPosition") ScrollResets++;
        }
        internal static bool HasFont(string text, float size)
        {
            return Find(TextLabel).Any(i => i.Text == text && i.Size == size);
        }
        internal static void Pair(P p, string method, float x, float y) { Need(p, method); }
        internal static void Color(P p, float r, float g, float b, float alpha) { Need(p, "color"); }

        internal sealed class Ref : IDisposable
        {
            internal P Value { get; private set; }
            internal Ref(P p) { Value = Need(p, "reference"); ++Handles; }
            public void Dispose() { if (Value != P.Zero) { --Handles; Value = P.Zero; } }
        }

        static Item Node(string name) { return Find("GO").Single(i => i.Text == name); }
        static Item Button(string name) { return Get(Component(Node(name).Id, Toggle)); }
        internal static bool Shown(string name) { return Visible(Node(name).Id); }
        internal static bool Enabled(string name) { return Button(name).Enabled; }
        internal static bool FieldsEnabled(bool enabled)
        {
            return Find(Input).Count() == 6 && Find(Input).Take(4).All(i => i.Enabled == enabled);
        }
        internal static string Read(int index) { return Find(Input).ElementAt(index).Text; }
        internal static bool Label(string text) { return Find(TextLabel).Any(i => Visible(i.Id) && i.Text == text); }
        internal static void Edit(int index, string value)
        {
            var field = Find(Input).ElementAt(index);
            if (!Visible(field.Id) || !field.Enabled || value.Length > field.Limit ||
                !Alive(field.Viewport) || !Alive(field.Label) || !Alive(field.Graphic))
                throw new Exception("Input is unavailable");
            field.Text = value;
        }
        internal static void Press(string name)
        {
            var button = Button(name);
            if (!Visible(button.Id) || !button.Enabled || !Alive(button.Graphic) || button.On)
                throw new Exception("Button is unavailable or a previous click was not cleared: " + name);
            button.On = true;
        }
        internal static void RemoveExternally(string name) { Node(name).Destroyed = true; }
    }
}
