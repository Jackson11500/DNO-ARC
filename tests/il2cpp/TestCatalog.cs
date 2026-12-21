using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using DnoCoop.Core;
using P = System.IntPtr;

namespace DnoCoop.Il2Cpp
{
    // Strict read-only double. Unrecognized native calls, null field reads or
    // Unity object checks on plain MissionConfiguration objects are failures.
    internal static class Native
    {
        static readonly List<object> values = new List<object> { null };
        static readonly HashSet<P> unity = new HashSet<P>();
        static readonly Dictionary<P, string> types = new Dictionary<P, string>();
        internal static string Language = "zh";
        internal static P Box(object value)
        {
            values.Add(value);
            return new P(values.Count - 1);
        }
        internal static P Typed(object data, string type)
        {
            P value = Box(data);
            types.Add(value, type);
            return value;
        }
        internal static P Object(string type, bool isUnity = true)
        {
            P value = Typed(new Dictionary<string, P>(), type);
            if (isUnity) unity.Add(value);
            return value;
        }
        static object Get(P p) { return values[p.ToInt32()]; }
        internal static void Set(P p, string field, P value) { ((Dictionary<string,P>)Get(p))[field] = value; }
        internal static P Field(P p, string key) { return ((Dictionary<string,P>)Get(p))[key]; }
        internal static bool Bool(P p) { return (bool)Get(p); }
        internal static int Int(P p) { return (int)Get(p); }
        internal static string Text(P p) { return (string)Get(p) ?? ""; }
        internal static bool Alive(P p)
        {
            if (p == P.Zero) return false;
            if (!unity.Contains(p)) throw new Exception("Alive on non-Unity object");
            return true;
        }
        internal static P Static(string type, string name, params P[] args)
        {
            if (type != "UI.LocalizationStrings" || name != "GetMissionsString" || args.Length != 1)
                throw new Exception("Unexpected static call " + name);
            string key = Text(args[0]);
            return Box(key == "untranslated" ? key : Language + "/" + key);
        }
        internal static unsafe P Call(P target, string method, params P[] args)
        {
            if (method == "GetValueImpl" && args.Length == 1)
                return ((P[])Get(target))[*(int*)args[0]];
            if (args.Length != 0) throw new Exception("Unexpected arguments for " + method);
            switch (method)
            {
                case "GetType": return Box(types[target]);
                case "get_FullName": return Box((string)Get(target));
                case "get_Length": return Box(((P[])Get(target)).Length);
                case "get_EndlessMissions":
                case "get_Interactable":
                case "get_isActiveAndEnabled":
                case "get_GlobalFieldSize": return Field(target, method);
                default: throw new Exception("Unexpected native call " + method);
            }
        }
    }

    static class TestCatalog
    {
        const string MissionType = "ScriptableObjectDefinitions.MissionConfiguration";
        const string DifficultyType = "ScriptableObjectDefinitions.DifficultyConfiguration";
        const string GeneratorType = "ScriptableObjectDefinitions.MapGeneratorDefinition";
        static P Missions(params P[] values) { return Native.Typed(values, MissionType + "[]"); }
        static P Difficulties(params P[] values) { return Native.Typed(values, DifficultyType + "[]"); }
        static P Order(params int[] values) { return Native.Typed(Array.ConvertAll(values, n => Native.Box(n)), "System.Int32[]"); }
        static int checks;
        static void Check(bool ok, string name)
        {
            if (!ok) throw new Exception(name);
            Console.WriteLine("PASS " + name);
            checks++;
        }
        static void Invalid(Action action, string name)
        {
            try { action(); }
            catch (InvalidDataException) { Check(true, name); return; }
            throw new Exception("Expected rejection: " + name);
        }
        static P Config(string name, int size)
        {
            P d = Native.Object(DifficultyType);
            Native.Set(d, "difficultyName", Native.Box(name));
            Native.Set(d, "get_GlobalFieldSize", Native.Box(size));
            Native.Set(d, "mapGenerator", size == 0 ? P.Zero : Native.Object(GeneratorType));
            return d;
        }
        static P Mission(int id, int mode = 2, int faction = 0, bool cinematic = false)
        {
            P m = Native.Object(MissionType, false);
            Native.Set(m, "missionId", Native.Box(id));
            Native.Set(m, "missionTitle", Native.Box("test"));
            Native.Set(m, "type", Native.Box(mode));
            Native.Set(m, "faction", Native.Box(faction));
            Native.Set(m, "onlyCutscene", Native.Box(cinematic));
            Native.Set(m, "difficulties", Difficulties(Config("easy",512), P.Zero, Config("missing",0), Config("hard",1024)));
            Native.Set(m, "orderOfDifficulties", Order(3,1,2,0));
            return m;
        }
        static void Main()
        {
            Console.WriteLine("Managed MapCatalog.cs logic with typed doubles. No Unity, game binaries or runtime reflection.");
            P menu = Native.Object("UI.MainMenuScripts.MainMenu");
            P panel = Native.Object("UI.MainMenuScripts.EndlessMissionsPanel");
            P button = Native.Object("MainMenuButton"), mission = Mission(42);
            Native.Set(menu, "inGame", Native.Box(false));
            Native.Set(menu, "inMapEditor", Native.Box(false));
            Check(MapCatalog.Read(P.Zero).Length == 0, "missing main menu");
            Native.Set(menu, "endlessGameButton", P.Zero);
            Check(MapCatalog.Read(menu).Length == 0, "missing endless button");
            Native.Set(menu, "endlessGameButton", Native.Object("UnityEngine.UI.Button"));
            Invalid(() => MapCatalog.Read(menu), "unexpected button type");
            Native.Set(menu, "endlessGameButton", button);
            Native.Set(button, "get_isActiveAndEnabled", Native.Box(false));
            Check(MapCatalog.Read(menu).Length == 0, "inactive native button");
            Native.Set(button, "get_isActiveAndEnabled", Native.Box(true));
            Native.Set(button, "get_Interactable", Native.Box(false));
            Check(MapCatalog.Read(menu).Length == 0, "disabled native button");
            Native.Set(button, "get_Interactable", Native.Box(true));
            Native.Set(menu, "_endlessPanel", P.Zero);
            Check(MapCatalog.Read(menu).Length == 0, "missing native panel");
            Native.Set(menu, "_endlessPanel", Native.Object("UI.Sandbox.SandboxPanel"));
            Invalid(() => MapCatalog.Read(menu), "unexpected panel type");
            Native.Set(menu, "_endlessPanel", panel);
            Native.Set(panel, "get_EndlessMissions", P.Zero);
            Check(MapCatalog.Read(menu).Length == 0, "null catalog");
            Native.Set(panel, "get_EndlessMissions", Missions());
            Check(MapCatalog.Read(menu).Length == 0, "empty catalog");
            Native.Set(panel, "get_EndlessMissions", Native.Object("System.Object[]", false));
            Invalid(() => MapCatalog.Read(menu), "unexpected mission container rejected before reading elements");
            Native.Set(panel, "get_EndlessMissions", Missions(P.Zero, Mission(1,1), Mission(2,2,1),
                Mission(3,2,0,true), mission));
            var maps = MapCatalog.Read(menu);
            Check(maps.Length == 1 && maps[0].Id == 42 && maps[0].Title == "zh/test",
                "default human endless only, no campaign or cinematic");
            var d = maps[0].Difficulties;
            Check(d.Length == 2 && d[0].Index == 3 && d[1].Index == 0 &&
                d[0].Name == "zh/hard" && d[0].Size == 1024, "display order keeps original sparse indices");
            var first = MapCatalog.Resolve(maps,42,3);
            first.Validate();
            Check(first.Kind == LobbyEntryKind.Map && first.Map == 42 && first.Difficulty == 3 &&
                first.Options.IsEmpty && first.MapContentHash != new string('0',64), "valid lobby identity");
            Check(first.MapContentHash != MapCatalog.Resolve(maps,42,0).MapContentHash, "difficulty affects identity");
            Invalid(() => MapCatalog.Resolve(maps,42,1), "missing difficulty");
            Invalid(() => MapCatalog.Resolve(maps,42,2), "missing generator");
            Invalid(() => MapCatalog.Resolve(maps,43,0), "not installed");
            Invalid(() => MapCatalog.Resolve(new[] { maps[0], maps[0] },42,3), "duplicate selected map");
            Invalid(() => MapCatalog.Resolve(new[] {new MapCatalog.Map(42,"",new[] {d[0], d[0]})},42,3),
                "duplicate difficulty");
            Native.Language = "en";
            Thread.CurrentThread.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            Native.Set(mission, "orderOfDifficulties", Order(3,1,1,0));
            var other = MapCatalog.Read(menu);
            Check(other[0].Difficulties[0].Index == 0 && other[0].Title == "en/test",
                "invalid display permutation falls back to array order");
            Check(first.Same(MapCatalog.Resolve(other,42,3)), "stable across language and display order");
            Native.Set(mission, "missionTitle", Native.Box("untranslated"));
            Native.Set(mission, "difficulties", Difficulties(Config("easy",512), P.Zero, P.Zero, Config("hard",2048)));
            other = MapCatalog.Read(menu);
            Check(other[0].Title == "无尽地图 42", "avoid untranslated localization key");
            Check(!first.Same(MapCatalog.Resolve(other,42,3)), "size mismatch detected");
            Native.Set(mission, "orderOfDifficulties", P.Zero);
            Check(MapCatalog.Read(menu)[0].Difficulties[0].Index == 0, "missing difficulty order falls back to array order");
            Native.Set(mission, "orderOfDifficulties", Native.Typed(new P[0], "System.Byte[]"));
            Invalid(() => MapCatalog.Read(menu), "unexpected order type");
            Native.Set(mission, "orderOfDifficulties", Order(0));
            Native.Set(mission, "difficulties", Missions());
            Invalid(() => MapCatalog.Read(menu), "unexpected difficulty container");
            Native.Set(mission, "difficulties", P.Zero);
            Check(MapCatalog.Read(menu).Length == 0, "null difficulties");
            Native.Set(mission, "difficulties", Difficulties(new P[257]));
            Invalid(() => MapCatalog.Read(menu), "bounded difficulty array");
            P bad = Config("bad",64);
            Native.Set(mission, "difficulties", Difficulties(bad));
            Native.Set(bad, "mapGenerator", Native.Object("UnexpectedGenerator"));
            Invalid(() => MapCatalog.Read(menu), "unexpected generator type");
            Native.Set(mission, "difficulties", Difficulties(Config("bad",-1)));
            Check(MapCatalog.Read(menu).Length == 0, "invalid field size");
            Native.Set(panel, "get_EndlessMissions", Missions(Mission(42), Mission(42)));
            Invalid(() => MapCatalog.Read(menu), "ambiguous native map id");
            Native.Set(panel, "get_EndlessMissions", Missions(new P[4097]));
            Invalid(() => MapCatalog.Read(menu), "bounded map list");
            Native.Set(menu, "inGame", Native.Box(true));
            Check(MapCatalog.Read(menu).Length == 0, "already in game");
            Native.Set(menu, "inGame", Native.Box(false));
            Native.Set(menu, "inMapEditor", Native.Box(true));
            Check(MapCatalog.Read(menu).Length == 0, "map editor");
            Console.WriteLine("Checks passed " + checks);
        }
    }
}
