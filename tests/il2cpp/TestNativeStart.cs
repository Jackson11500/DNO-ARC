using System;
using System.Collections.Generic;
using System.IO;
using DnoCoop.Core;
using P = System.IntPtr;

namespace DnoCoop.Il2Cpp
{
    // The UDP handshake is exercised by TestRoom. Here the fake deliberately
    // permits transitions that real Room rejects, to test the final boundary.
    internal sealed class Room
    {
        internal bool IsHost = true, Started = true, Ready = true, HandedOff;
        internal LobbySelection Selection;
        internal int Polls;
        internal Action<Room> OnTick;
        internal void Tick() { Polls++; if (OnTick != null) OnTick(this); }
    }

    internal static class Native
    {
        internal const string MenuType = "UI.MainMenuScripts.MainMenu";
        internal const string Settings = "Components.SingletonComponents.CurrentSettingsSingletonManagedWrapper";
        internal const string Definitions = "ScriptableObjectDefinitions.";
        internal const string MissionType = Definitions + "MissionConfiguration";
        internal const string DifficultyType = Definitions + "DifficultyConfiguration";
        internal const string Rules = Definitions + "ConfigOverrides.EndlessOverride";
        const string Data = Definitions + "Structs.MapGeneratorData";
        const string Defaults = "Components.SingletonComponents.DefaultSettingsSingletonManagedWrapper";
        const string Common = Definitions + "CommonConfigurationDefinition";
        const string OpenState = "UI.MainMenuScripts.MissionOpenState";
        static readonly List<object> objects = new List<object> { null };
        static readonly Dictionary<P, string> types = new Dictionary<P, string>();
        static readonly HashSet<P> unity = new HashSet<P>(), created = new HashSet<P>(), destroyed = new HashSet<P>();
        static readonly Dictionary<string, string> fields = new Dictionary<string, string>();
        internal static P Menu, Panel, Global, CommonSettings, Difficulty, Generator, Mission, Configuration, Profile, Options;
        internal static P Waves, Loader, ActiveSettings, Rule, DefaultDifficulty;
        internal static bool FailSignature, SharedClone, RefReplaced, BadSeed, BadDifficulty, MenuThrows, SharedMission, BadGrowth;
        internal static bool DropOverride, DestroyThrows;
        internal static int Started, Applied, Writes, Pins;
        internal static int Created { get { return created.Count; } }
        internal static int Outstanding { get { return created.Count - destroyed.Count; } }

        internal sealed class Ref : IDisposable
        {
            internal P Value;
            internal Ref(P p) { if (p == P.Zero) throw new Exception("null handle"); Value = p; ++Pins; }
            public void Dispose() { if (Value == P.Zero) throw new Exception("double release"); Value = P.Zero; --Pins; }
        }

        static P Add(object obj, string type)
        {
            objects.Add(obj);
            P result = new P(objects.Count - 1);
            types.Add(result, type);
            return result;
        }
        static object Read(P p) { return objects[p.ToInt32()]; }
        static Dictionary<string, P> Fields(P obj) { return (Dictionary<string, P>)Read(obj); }
        static P Box(object obj) { return Add(obj, obj.GetType().FullName); }
        static P ObjectOf(string type, bool asset = false)
        {
            P p = Add(new Dictionary<string, P>(), type);
            if (asset) unity.Add(p);
            return p;
        }
        static P Clone(P source, bool asset = false)
        {
            P result = Add(new Dictionary<string, P>(Fields(source)), types[source]);
            if (asset) { unity.Add(result); created.Add(result); }
            return result;
        }
        static void Declare(string klass, string field, string type) { fields.Add(klass + "." + field, type); }

        // Optional offline cross-check of the typed fixture. Read only the
        // metadata reports from the separate v112 audit, never a game binary.
        internal static void VerifyTypes(string path)
        {
            var expected = new HashSet<string>(StringComparer.Ordinal)
            {
                "DNO.Main " + Common + " field currentSavesVersion  System.Int32",
                "DNO.Main " + DifficultyType + " method get_GlobalFieldSizeSqr 0 System.Int32",
                "DNO.Main " + MenuType + " method StartNewGame 1 System.Void " + Settings + " currentSettings",
                "DNO.Main " + MenuType + " static method get_Instance 0 " + MenuType,
                "DNO.Main UI.MainMenuScripts.EndlessMissionsPanel method get_EndlessMissions 0 " + MissionType + "[]",
                "DNO.Main " + Rules + " method OverrideMissionConfig 2 System.Void " + Settings + "& currentSettings, System.Boolean fromSave",
                "DNO.Main " + Settings + " method get_missionDifficultyConfiguration 0 " + DifficultyType,
                "DNO.Main " + Settings + " field endlessOverride  System.Nullable`1<" + Rules + ">",
                "DNO.Main Options.Options field Instance  Options.Options",
                "DNO.Main " + OpenState + " field Menu  " + OpenState,
                "DNO.Main UI.Profiles static method get_CurrentProfileData 0 UI.ProfileData",
                "DNO.Main UI.Profiles static method get_HasProfile 0 System.Boolean",
                "DNO.Main Systems.GameWorldLoaderSystem field _currentSettings  " + Settings,
                "DNO.Main " + MissionType + " field type  " + MissionType + "/MissionType",
                "DNO.Main " + MissionType + " field faction  " + MissionType + "/GameFaction",
                "mscorlib System.Array method Clone 0 System.Object",
                "mscorlib System.Array method GetValueImpl 1 System.Object System.Int32 pos",
                "mscorlib System.Array method SetValueImpl 2 System.Void System.Object value, System.Int32 pos",
                "mscorlib System.Object method MemberwiseClone 0 System.Object",
                "mscorlib System.Type method get_IsValueType 0 System.Boolean",
                "mscorlib System.RuntimeType method IsSubclassOf 1 System.Boolean System.Type type",
                "UnityEngine.CoreModule UnityEngine.Object static method Instantiate 1 UnityEngine.Object UnityEngine.Object original",
                "UnityEngine.CoreModule UnityEngine.Object static method Destroy 1 System.Void UnityEngine.Object obj",
                "UnityEngine.CoreModule UnityEngine.ScriptableObject static method CreateInstance 1 UnityEngine.ScriptableObject System.Type type"
            };
            foreach (var pair in fields)
            {
                int dot = pair.Key.LastIndexOf('.');
                string name = pair.Key.Substring(dot + 1);
                if (name.StartsWith("get_", StringComparison.Ordinal) || name == "type" || name == "faction") continue;
                expected.Add("DNO.Main " + pair.Key.Substring(0, dot) + " field " + name + "  " + pair.Value);
            }
            int count = expected.Count;
            foreach (string line in File.ReadLines(path))
            {
                if (line.StartsWith("DNO.Main\t", StringComparison.Ordinal) || line.StartsWith("mscorlib\tSystem.", StringComparison.Ordinal)
                    || line.StartsWith("UnityEngine.CoreModule\tUnityEngine.", StringComparison.Ordinal))
                    expected.Remove(line.TrimEnd().Replace('\t', ' '));
            }
            if (expected.Count != 0) throw new Exception("Missing metadata: " + String.Join("\n", expected));
            var parents = new HashSet<string>(StringComparer.Ordinal)
            {
                "DNO.Main:" + Settings + "\tUnityEngine.ScriptableObject",
                "DNO.Main:" + Defaults + "\tUnityEngine.ScriptableObject",
                "DNO.Main:" + Common + "\tUnityEngine.ScriptableObject",
                "DNO.Main:" + DifficultyType + "\tUnityEngine.ScriptableObject",
                "DNO.Main:" + Definitions + "MapGeneratorDefinition\tUnityEngine.ScriptableObject",
                "DNO.Main:" + Definitions + "WavesConfig\tUnityEngine.ScriptableObject",
                "DNO.Main:" + MissionType + "\tSystem.Object",
                "DNO.Main:" + Data + "\tSystem.ValueType",
                "DNO.Main:" + Rules + "\tSystem.ValueType"
            };
            int parentCount = parents.Count;
            parents.ExceptWith(File.ReadLines(Path.ChangeExtension(path, ".parents.tsv")));
            if (parents.Count != 0) throw new Exception("Missing parent: " + String.Join("\n", parents));
            Console.WriteLine("PASS offline metadata: {0} members and {1} parents", count, parentCount);
        }
        static void Put(P p, string field, object value)
        {
            P ptr = value is P ? (P)value : Box(value);
            Fields(p)[field] = ptr;
            if (ptr != P.Zero) fields[types[p] + "." + field] = types[ptr];
        }
        internal static P Missions(params P[] values) { return Add(values, MissionType + "[]"); }
        internal static void Setup()
        {
            Declare(Settings, "globalSettings", Definitions + "GameSettingsDefinition");
            Declare(Settings, "missionConfiguration", MissionType);
            Declare(Settings, "isNewGame", "System.Boolean");
            Declare(Settings, "difficultyIndex", "System.Int32");
            Declare(Settings, "activePerks", "System.Int32[]");
            Menu = ObjectOf(MenuType, true);
            Profile = ObjectOf("UI.ProfileData");
            Put(Profile, "endlessGameHasNoInfinityWaves", false);
            Options = ObjectOf("Options.Options", true);
            Put(Options, "currentMissionOpenState", Add(0, OpenState));
            P defaults = ObjectOf(Defaults, true);
            CommonSettings = ObjectOf(Common, true);
            Global = ObjectOf(Definitions + "GameSettingsDefinition", true);
            Put(defaults, "\u0441ommonConfiguration", CommonSettings);
            Put(CommonSettings, "globalSettings", Global);
            Put(CommonSettings, "currentSavesVersion", 14);
            Put(Menu, "inGame", false);
            Put(Menu, "inMapEditor", false);
            Put(Menu, "defaultSettings", defaults);
            Panel = ObjectOf("UI.MainMenuScripts.EndlessMissionsPanel", true);
            Put(Menu, "_endlessPanel", Panel);
            Rule = ObjectOf(Rules);
            Put(Rule, "waveUnitsHealthIncrease", false);
            Put(Panel, "_endlessOverride", Rule);
            P button = ObjectOf("MainMenuButton", true);
            Put(Menu, "endlessGameButton", button);
            Put(button, "get_Interactable", true);
            Put(button, "get_isActiveAndEnabled", true);
            Generator = ObjectOf(Definitions + "MapGeneratorDefinition", true);
            P data = ObjectOf(Data);
            Put(data, "seedOverride", 991);
            Put(Generator, "data", data);
            Waves = ObjectOf(Definitions + "WavesConfig", true);
            Put(Waves, "waves", Add(new P[1], Definitions + "WaveAuthoring[]"));
            Difficulty = ObjectOf(DifficultyType, true);
            Put(Difficulty, "difficultyName", "hard");
            Put(Difficulty, "get_GlobalFieldSize", 1024);
            Put(Difficulty, "get_GlobalFieldSizeSqr", 1048576);
            Put(Difficulty, "mapGenerator", Generator);
            Put(Difficulty, "wavesSettings", Waves);
            DefaultDifficulty = Clone(Difficulty);
            unity.Add(DefaultDifficulty);
            Put(DefaultDifficulty, "get_GlobalFieldSize", 512);
            Put(DefaultDifficulty, "wavesSettings", P.Zero);
            Mission = ObjectOf(MissionType);
            Put(Mission, "missionId", -85);
            Put(Mission, "type", 2);
            Put(Mission, "onlyCutscene", false);
            Put(Mission, "faction", 0);
            Put(Mission, "missionTitle", "map");
            Put(Mission, "orderOfDifficulties", NewInts(new[] {2, 0, 1}));
            Configuration = Add(new[] { DefaultDifficulty, P.Zero, Difficulty }, DifficultyType + "[]");
            Put(Mission, "difficulties", Configuration);
            P pool = ObjectOf(Definitions + "PerksPoolDefinition", true);
            P def = ObjectOf(Definitions + "PerksDefinition", true);
            P perk = ObjectOf(Definitions + "PerkData");
            Put(perk, "perkId", 77);
            Put(perk, "perkPrice", 3);
            Put(pool, "perks", Add(new[] {perk}, Definitions + "PerkData[]"));
            Put(def, "poolDefinition", pool);
            Put(def, "availablePerks", NewInts(new[] {77}));
            Put(Mission, "perksDefinition", def);
            Put(Mission, "availablePerkPoints", 3);
            Put(Panel, "get_EndlessMissions", Missions(Mission));
            Put(CommonSettings, "endlessMissions", Missions(Mission));
            Loader = ObjectOf("Systems.GameWorldLoaderSystem");
            Put(Loader, "_currentSettings", P.Zero);
        }

        internal static string Signature(string type, string name, int argc)
        {
            if (type == MenuType && name == "StartNewGame" && argc == 1)
                return "System.Void (" + Settings + ")";
            if (type == Rules && name == "OverrideMissionConfig" && argc == 2)
                return "System.Void (" + Settings + (FailSignature ? "" : "&") + ", System.Boolean)";
            throw new Exception("unknown method signature");
        }
        internal static string FieldType(string klass, string field) { return fields[klass + "." + field]; }
        internal static P Field(P obj, string name)
        {
            P value = Fields(obj)[name];
            return (name == "data" || name == "_endlessOverride") ? Clone(value) : value;
        }
        internal static P StaticField(string klass, string field)
        {
            if (klass == "Options.Options" && field == "Instance") return Options;
            if (klass == OpenState && field == "Menu") return Box(0);
            throw new Exception("unexpected static field");
        }
        internal static bool Alive(P p)
        {
            if (p == P.Zero) return false;
            if (!unity.Contains(p)) throw new Exception("Expected Unity object");
            return !destroyed.Contains(p);
        }
        internal static void Set(P p, string key, P ptr) { Fields(p)[key] = ptr; }
        internal static void Set(P p, string key, int n) { Set(p, key, Box(n)); }
        internal static void Set(P p, string key, bool flag) { Set(p, key, Box(flag)); }
        internal static void PutReference(P p, string field, P value)
        {
            if ((unity.Contains(p) && !created.Contains(p)) || p == Mission || p == Rule)
                throw new Exception("changed shared object " + field);
            ++Writes;
            Set(p, field, value);
        }
        internal static void PutValue(P p, string name, P value) { PutReference(p, name, Clone(value)); }
        internal static void PutBool(P p, string name, bool value) { PutReference(p, name, Box(value)); }
        internal static void PutInt(P p, string name, int value) { PutReference(p, name, Box(value)); }
        internal static P TypeOf(string name) { return Box(name); }
        internal static P NewInts(int[] values) { return Add(Array.ConvertAll(values, i => Box(i)), "System.Int32[]"); }
        internal static P StringValue(string text) { throw new Exception("No localization during preflight"); }
        internal static string Text(P p) { return (string)Read(p); }
        internal static int Int(P p) { return (int)Read(p); }
        internal static bool Bool(P p) { return (bool)Read(p); }
        internal static P Element(P p, int i) { return ((P[])Read(p))[i]; }
        internal static P Static(string klass, string method, params P[] args)
        {
            if (klass == MenuType && method == "get_Instance") return Menu;
            if (klass == "UI.LocalizationStrings" && method == "GetMissionsString") return Box("zh-" + Text(args[0]));
            if (klass == "UI.Profiles" && method == "get_HasProfile") return Box(true);
            if (klass == "UI.Profiles" && method == "get_CurrentProfileData") return Profile;
            if (klass == "UnityEngine.ScriptableObject" && method == "CreateInstance" && Text(args[0]) == Settings)
            {
                P settings = ObjectOf(Settings, true);
                created.Add(settings);
                return settings;
            }
            if (klass == "UnityEngine.Object")
            {
                if (method == "CurrentThreadIsMainThread") return Box(true);
                if (method == "Instantiate") return SharedClone ? args[0] : Clone(args[0], true);
                if (method == "Destroy")
                {
                    if (DestroyThrows)
                    {
                        DestroyThrows = false;
                        throw new InvalidOperationException("fixture destruction failure");
                    }
                    if (!created.Contains(args[0]) || !destroyed.Add(args[0]))
                        throw new Exception("destroyed shared object or duplicate release");
                    return P.Zero;
                }
            }
            if (klass == "Unity.Entities.World" && method == "get_DefaultGameObjectInjectionWorld") return Box("world");
            throw new Exception("unexpected static " + method);
        }

        internal static unsafe P Call(P target, string method, params P[] args)
        {
            switch (method)
            {
                case "GetType": return TypeOf(types[target]);
                case "get_FullName": return target;
                case "get_IsValueType": return Box(Text(target) == Rules || Text(target) == Data);
                case "IsSubclassOf": return Box(Text(target) == Settings && Text(args[0]) == "UnityEngine.ScriptableObject");
                case "get_Length": return Box(((P[])Read(target)).Length);
                case "GetValueImpl": return Element(target, *(int*)args[0]);
                case "SetValueImpl":
                    if (target == Configuration) throw new Exception("modified native preset array");
                    ((P[])Read(target))[*(int*)args[1]] = args[0];
                    return P.Zero;
                case "get_EndlessMissions":
                case "get_Interactable":
                case "get_isActiveAndEnabled":
                case "get_GlobalFieldSizeSqr":
                case "get_GlobalFieldSize": return Field(target, method);
                case "MemberwiseClone": return SharedMission ? target : Clone(target);
                case "Clone": return Add(((P[])Read(target)).Clone(), types[target]);
                case "get_missionDifficultyConfiguration":
                    return Element(Field(Field(target, "missionConfiguration"), "difficulties"), Int(Field(target, "difficultyIndex")));
                case "get_IsCreated": return Box(true);
                case "GetExistingSystemManaged": return Loader;
                case "StartNewGame":
                    if (target != Menu || args.Length != 1 || !created.Contains(args[0])) throw new Exception("invalid wrapper");
                    Started++;
                    ActiveSettings = args[0];
                    Set(Loader, "_currentSettings", args[0]);
                    if (MenuThrows) throw new InvalidOperationException("fixture native start error");
                    return P.Zero;
                default: throw new Exception("unexpected " + method);
            }
        }

        internal static unsafe P ValueCall(P rules, string method, params P[] args)
        {
            if (rules == Rule || types[rules] != Rules || method != "OverrideMissionConfig" ||
                args.Length != 2 || *(byte*)args[1] != 0) throw new Exception("incorrect byref invocation");
            Applied++;
            P settings = *(P*)args[0];
            if (RefReplaced) { *(P*)args[0] = P.Zero; return P.Zero; }
            if (BadGrowth) Set(rules, "waveUnitsHealthIncrease", !Bool(Field(rules, "waveUnitsHealthIncrease")));
            Set(settings, "endlessOverride", DropOverride ? P.Zero : rules);
            P config = Call(settings, "get_missionDifficultyConfiguration");
            P mission = Field(settings, "missionConfiguration");
            P array = Field(mission, "difficulties");
            if (array == Configuration || Element(array, 0) == DefaultDifficulty ||
                Field(Element(array, 0), "mapGenerator") == Generator ||
                Field(mission, "orderOfDifficulties") == Field(Mission, "orderOfDifficulties"))
                throw new Exception("override received aliased preset");
            if (BadSeed) PutValue(Field(config, "mapGenerator"), "data", Add(new Dictionary<string, P>{{"seedOverride", Box(0)}}, Data));
            if (BadDifficulty) Set(settings, "difficultyIndex", 0);
            return P.Zero;
        }
    }

    internal static class TestNativeStart
    {
        static int checks;
        static void Check(bool ok, string detail)
        {
            if (!ok) throw new Exception(detail);
            Console.WriteLine("PASS " + detail);
            ++checks;
        }

        static void Reject(Action action, string detail)
        {
            int before = Native.Started;
            try { action(); }
            catch (InvalidDataException)
            {
                Check(Native.Started == before && Native.Pins == 0 && Native.Outstanding == 0, detail);
                return;
            }
            throw new Exception("Expected rejection: " + detail);
        }

        static void Main(string[] args)
        {
            Console.WriteLine("Typed in-memory doubles for native host setup. No game, Unity or real world loading.");
            Native.Setup();
            if (args.Length == 1) Native.VerifyTypes(args[0]);
            P menu = Native.Menu;
            var maps = MapCatalog.Read(menu,(map,source)=>map.Bonuses=MapCatalog.ReadPerks(source,map.Mode,null,false));
            var selected = MapCatalog.Resolve(maps, -85, 2);
            var room = new Room { Selection = selected };
            Action begin = () => NativeStart.BeginHost(menu, room, selected, () => true);
            Action preflight = () => NativeStart.Preflight(menu, selected);
            Action rules = () => NativeStart.ValidateRules(menu, selected);
            string message = "";
            NativeStart.Inspect(s => message = s);
            Check(message.Contains("contract matched"), "exact wrapper and ref signature");
            Native.FailSignature = true;
            NativeStart.Inspect(s => message = s);
            Check(message.Contains("OverrideMissionConfig") && message.Contains("expected"), "read-only mismatch diagnosis");
            Reject(rules, "empty selection-only options cannot start endless");
            selected.Options = NativeStart.DefaultOptions(menu, -85, 2);
            Check(selected.Options.EndlessHealth == EndlessHealthRule.Growing, "wave growth defaults");
            Native.Set(Native.Profile, "endlessGameHasNoInfinityWaves", true);
            Check(NativeStart.DefaultOptions(menu, -85, 2).EndlessHealth == EndlessHealthRule.Fixed, "host profile preference");
            Native.Set(Native.Profile, "endlessGameHasNoInfinityWaves", false);
            Check(NativeStart.DefaultOptions(menu, -85, 0).EndlessHealth == EndlessHealthRule.Fixed, "no waves defaults to fixed");
            var quiet = MapCatalog.Resolve(maps, -85, 0);
            quiet.Options.EndlessHealth = EndlessHealthRule.Growing;
            Reject(() => NativeStart.ValidateRules(menu, quiet), "growing requires waves");
            quiet.Options.EndlessHealth = EndlessHealthRule.Fixed;
            NativeStart.ValidateRules(menu, quiet);
            Check(quiet.Options.EndlessHealth == EndlessHealthRule.Fixed, "received rule ignores host or guest preference");
            rules();
            Reject(preflight, "ref signature mismatch blocks invocation but not rule validation");
            Native.FailSignature = false;
            var contract=NativeStart.Preflight(menu,selected);
            Check(contract.SaveVersion==14 && contract.FogCells==1048576,"read native save schema and grid");
            Native.Set(Native.CommonSettings,"currentSavesVersion",0);
            Reject(preflight,"reject unsupported save version");
            Native.Set(Native.CommonSettings,"currentSavesVersion",14);
            Native.Set(Native.Difficulty,"get_GlobalFieldSizeSqr",4194305);
            Reject(preflight,"reject oversized grid before host start");
            Native.Set(Native.Difficulty,"get_GlobalFieldSizeSqr",1048576);
            selected.Options.Perks = new[] { 42 };
            Reject(rules, "unavailable perk");
            selected.Options.Perks = new[] { 77 };
            Native.Set(Native.Mission, "availablePerkPoints", 2);
            Reject(rules, "perk budget");
            Native.Set(Native.Mission, "availablePerkPoints", 3);
            selected.Options.Seed = -1;
            Reject(rules, "negative seed");
            selected.Options.Seed = 761;
            selected.Rejoin = true;
            Reject(preflight, "no session rejoin through new game");
            selected.Rejoin = false;
            Native.Set(Native.Mission, "faction", 1);
            Reject(rules, "nonhuman mission");
            Native.Set(Native.Mission, "faction", 0);
            Native.Set(Native.Difficulty, "get_GlobalFieldSize", 4096);
            Reject(preflight, "catalog changed after vote");
            Native.Set(Native.Difficulty, "get_GlobalFieldSize", 1024);
            Native.Set(Native.CommonSettings, "endlessMissions", Native.Missions(Native.Mission, Native.Mission));
            Reject(preflight, "ambiguous official preset");
            Native.Set(Native.CommonSettings, "endlessMissions", Native.Missions(Native.Mission));
            Native.Set(menu, "inGame", true);
            Reject(preflight, "cannot double launch from a loaded game");
            Native.Set(menu, "inGame", false);
            Native.Set(menu, "inMapEditor", true);
            Reject(preflight, "editor is not a cooperative host");
            Native.Set(menu, "inMapEditor", false);
            Native.Set(Native.Options, "currentMissionOpenState", 1);
            Reject(preflight, "load or restart state preserved");
            Native.Set(Native.Options, "currentMissionOpenState", 0);
            preflight();
            Check(Native.Writes == 0 && Native.Created == 0 && Native.Applied == 0 && Native.Started == 0,
                "all rule checks and preflight are non-mutating");

            room.IsHost = false;
            Reject(begin, "guest never invokes StartNewGame");
            room.IsHost = true;
            room.Started = false;
            Reject(begin, "vote without start does not arm native launch");
            room.Started = true;
            room.HandedOff = true;
            Reject(begin, "cannot replay after handoff");
            room.HandedOff = false;
            room.Ready = false;
            Reject(begin, "readiness required");
            room.Ready = true;
            room.Selection = selected.Freeze();
            room.Selection.Revision++;
            Reject(begin, "stale revision");
            room.Selection = selected.Freeze();
            room.Selection.Epoch++;
            Reject(begin, "stale epoch");
            room.Selection = selected.Freeze();
            room.Selection.Options.Seed++;
            Reject(begin, "stale rule");
            room.Selection = selected.Freeze();
            Reject(() => NativeStart.BeginHost(menu, room, selected, () => false), "unarmed capture blocks launch");
            Check(Native.Created == 0 && Native.Writes == 0, "all launch gates precede creation");
            Native.SharedClone = true;
            Reject(begin, "unity clone returning original aborts and releases wrapper");
            Native.SharedClone = false;
            Native.SharedMission = true;
            Reject(begin, "shared mission rejected");
            Native.SharedMission = false;
            Native.RefReplaced = true;
            Reject(begin, "unexpected settings ref replacement");
            Native.RefReplaced = false;
            Native.BadSeed = true;
            Reject(begin, "seed changed by native override");
            Native.BadSeed = false;
            Native.BadDifficulty = true;
            Reject(begin, "difficulty changed by native override");
            Native.BadDifficulty = false;
            Native.BadGrowth = true;
            Reject(begin, "growth rule changed by native override");
            Native.BadGrowth = false;
            Native.DropOverride = true;
            selected.Options.EndlessHealth = EndlessHealthRule.Fixed;
            room.Selection = selected.Freeze();
            Reject(begin, "missing override cannot silently drop a fixed-health request");
            Native.DropOverride = false;
            selected.Options.EndlessHealth = EndlessHealthRule.Growing;
            room.Selection = selected.Freeze();
            room.Polls = 0;
            room.OnTick = r => { if (r.Polls == 2) r.Ready = false; };
            Reject(begin, "membership loss during preparation releases all assets");
            room.OnTick = null;
            room.Ready = true;
            room.Polls=0;
            bool framesMatch=true;
            room.OnTick=r=>{if(r.Polls==2)framesMatch=false;};
            Reject(()=>NativeStart.BeginHost(menu,room,selected,()=>framesMatch),
                "last poll invalidates a previously accepted frame before native submission");
            Check(!NativeStart.PendingStart && room.Ready && room.Polls==2,"no unload owed before StartNewGame");
            room.OnTick=null;
            begin();
            P settings = Native.ActiveSettings;
            var changed=selected.Freeze();
            changed.Revision++;
            Check(NativeStart.SubmittedSettings(selected)==settings && NativeStart.SubmittedSettings(changed)==P.Zero,
                "host settings are bound to the exact committed revision");
            P copy = Native.Field(settings, "missionConfiguration");
            P difficulty = Native.Call(settings, "get_missionDifficultyConfiguration");
            P generator = Native.Field(difficulty, "mapGenerator");
            Check(Native.Started == 1 && Native.Outstanding == 6 && Native.Pins == 6, "one native launch, isolated Unity objects retained");
            Check(Native.Field(settings, "globalSettings") == Native.Global && Native.Bool(Native.Field(settings, "isNewGame")) &&
                Native.Int(Native.Field(settings, "difficultyIndex")) == 2 && Native.Int(Native.Field(copy, "missionId")) == -85,
                "raw sparse index and game-owned global settings");
            Check(copy != Native.Mission && Native.Field(copy, "difficulties") != Native.Configuration &&
                difficulty != Native.Difficulty && generator != Native.Generator && Native.Field(difficulty, "wavesSettings") != Native.Waves,
                "mission, difficulty array, generator and waves do not alias selected assets");
            P unselected = Native.Element(Native.Field(copy, "difficulties"), 0);
            Check(unselected != Native.DefaultDifficulty &&
                Native.Int(Native.Field(Native.Field(Native.Field(unselected, "mapGenerator"), "data"), "seedOverride")) == 991,
                "other difficulty isolated without replacing its own seed");
            Check(Native.Int(Native.Field(Native.Field(generator, "data"), "seedOverride")) == 761 &&
                Native.Int(Native.Element(Native.Field(settings, "activePerks"), 0)) == 77 &&
                Native.Bool(Native.Field(Native.Field(settings, "endlessOverride"), "waveUnitsHealthIncrease")),
                "seed, perk and growth reached the wrapper");
            Check(Native.Element(Native.Configuration, 2) == Native.Difficulty &&
                Native.Field(Native.Difficulty, "mapGenerator") == Native.Generator &&
                Native.Int(Native.Field(Native.Field(Native.Generator, "data"), "seedOverride")) == 991 &&
                !Native.Bool(Native.Field(Native.Rule, "waveUnitsHealthIncrease")), "native selection and original map unchanged");
            bool blocked = false;
            try { begin(); } catch (InvalidDataException) { blocked = true; }
            Check(blocked && Native.Started == 1, "no duplicate native start");
            Check(!NativeStart.ReleaseAfterUnload(menu) && Native.Outstanding == 6, "no destruction of loader-bound assets");
            Native.Set(Native.Loader, "_currentSettings", P.Zero);
            Native.Set(menu, "inGame", true);
            Check(!NativeStart.ReleaseAfterUnload(menu), "in-game cleanup rejected");
            Native.Set(menu, "inGame", false);
            Native.DestroyThrows = true;
            bool incomplete = false;
            try { NativeStart.ReleaseAfterUnload(menu); } catch (InvalidOperationException) { incomplete = true; }
            Check(incomplete && Native.Outstanding == 1 && Native.Pins == 1, "one failed destruction releases others and preserves failed handle");
            Check(NativeStart.ReleaseAfterUnload(menu) && NativeStart.ReleaseAfterUnload(menu) &&
                Native.Outstanding == 0 && Native.Pins == 0, "idempotent release after native unload");
            Check(NativeStart.SubmittedSettings(selected)==P.Zero,"released settings cannot identify a new match");
            Native.MenuThrows = true;
            bool threw = false;
            try { begin(); } catch (InvalidOperationException) { threw = true; }
            Check(NativeStart.SubmittedSettings(selected)==P.Zero,"failed start never publishes settings");
            Check(threw && Native.Started == 2 && !NativeStart.ReleaseAfterUnload(menu), "native exception after binding keeps loader assets alive");
            Native.Set(Native.Loader, "_currentSettings", P.Zero);
            Check(NativeStart.ReleaseAfterUnload(menu) && Native.Outstanding == 0 && Native.Pins == 0, "post-exception unload cleanup");
            Console.WriteLine("Checks passed " + checks);
        }
    }
}
