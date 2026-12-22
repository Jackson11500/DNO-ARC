using System;
using System.Collections.Generic;
using System.IO;
using DnoCoop.Core;
using P = System.IntPtr;
using N = DnoCoop.Il2Cpp.Native;

namespace DnoCoop.Il2Cpp
{
    // Unity main thread only. A menu selection is not authorization to create
    // a world. Only BeginHost can cross that boundary, after Room.Start.
    internal static class NativeStart
    {
        const string Menu = "UI.MainMenuScripts.MainMenu";
        const string DefaultSettings = "Components.SingletonComponents.DefaultSettingsSingletonManagedWrapper";
        const string Settings = "Components.SingletonComponents.CurrentSettingsSingletonManagedWrapper";
        const string Common = "ScriptableObjectDefinitions.CommonConfigurationDefinition";
        const string Global = "ScriptableObjectDefinitions.GameSettingsDefinition";
        const string Mission = "ScriptableObjectDefinitions.MissionConfiguration";
        const string Difficulty = "ScriptableObjectDefinitions.DifficultyConfiguration";
        const string Generator = "ScriptableObjectDefinitions.MapGeneratorDefinition";
        const string Data = "ScriptableObjectDefinitions.Structs.MapGeneratorData";
        const string Waves = "ScriptableObjectDefinitions.WavesConfig";
        const string Rules = "ScriptableObjectDefinitions.ConfigOverrides.EndlessOverride";
        const string OpenState = "UI.MainMenuScripts.MissionOpenState";
        // The first character in the game's field name is Cyrillic small es.
        const string CommonField = "\u0441ommonConfiguration";

        static void Require(bool ok, string detail)
        {
            if (!ok) throw new InvalidDataException("Native start: " + detail);
        }

        static void Match(string key, string actual, string expected)
        {
            Require(actual == expected, key + " expected " + expected + ", got " + actual);
        }

        static void Contract()
        {
            Match("StartNewGame", N.Signature(Menu, "StartNewGame", 1), "System.Void (" + Settings + ")");
            Match("OverrideMissionConfig", N.Signature(Rules, "OverrideMissionConfig", 2),
                "System.Void (" + Settings + "&, System.Boolean)");
            Match("defaultSettings", N.FieldType(Menu, "defaultSettings"), DefaultSettings);
            Match(CommonField, N.FieldType(DefaultSettings, CommonField), Common);
            Match("endlessMissions", N.FieldType(Common, "endlessMissions"), Mission + "[]");
            Match("globalSettings", N.FieldType(Common, "globalSettings"), Global);
            Match("settings.globalSettings", N.FieldType(Settings, "globalSettings"), Global);
            Match("missionConfiguration", N.FieldType(Settings, "missionConfiguration"), Mission);
            Match("difficultyIndex", N.FieldType(Settings, "difficultyIndex"), "System.Int32");
            Match("activePerks", N.FieldType(Settings, "activePerks"), "System.Int32[]");
            Match("isNewGame", N.FieldType(Settings, "isNewGame"), "System.Boolean");
            Match("difficulties", N.FieldType(Mission, "difficulties"), Difficulty + "[]");
            Match("mapGenerator", N.FieldType(Difficulty, "mapGenerator"), Generator);
            Match("mapGenerator.data", N.FieldType(Generator, "data"), Data);
            Match("seedOverride", N.FieldType(Data, "seedOverride"), "System.Int32");
            Match("wavesSettings", N.FieldType(Difficulty, "wavesSettings"), Waves);
            Match("waveUnitsHealthIncrease", N.FieldType(Rules, "waveUnitsHealthIncrease"), "System.Boolean");
            Match("panel override", N.FieldType("UI.MainMenuScripts.EndlessMissionsPanel", "_endlessOverride"), Rules);
            Match("currentMissionOpenState", N.FieldType("Options.Options", "currentMissionOpenState"), OpenState);
            Require(N.Bool(N.Call(N.TypeOf(Rules), "get_IsValueType")) &&
                N.Bool(N.Call(N.TypeOf(Data), "get_IsValueType")), "rules or map data is no longer a value type");
            Require(N.Bool(N.Call(N.TypeOf(Settings), "IsSubclassOf", N.TypeOf("UnityEngine.ScriptableObject"))),
                "settings wrapper is not a ScriptableObject");
        }

        internal static void Inspect(Action<string> log)
        {
            try { Contract(); }
            catch (Exception ex) { log("Native start contract unavailable: " + ex.Message); return; }
            log("Native start contract matched: StartNewGame(" + Settings + "), OverrideMissionConfig(ref settings, bool)");
        }

        static P Typed(P obj, string type, bool unity = false)
        {
            Require(obj != P.Zero, "missing " + type);
            Match("object", N.Text(N.Call(N.Call(obj, "GetType"), "get_FullName")), type);
            if (unity) Require(N.Alive(obj), "destroyed " + type);
            return obj;
        }

        static int Length(P array, int max)
        {
            if (array == P.Zero) return 0;
            int count = N.Int(N.Call(array, "get_Length"));
            Require(count >= 0 && count <= max, "invalid array size");
            return count;
        }

        static unsafe P At(P array, int index)
        {
            return N.Call(array, "GetValueImpl", (P)(&index));
        }

        static unsafe void Set(P array, int index, P value)
        {
            N.Call(array, "SetValueImpl", value, (P)(&index));
        }

        static bool Clean(P menu)
        {
            return N.Bool(N.Static("UnityEngine.Object", "CurrentThreadIsMainThread")) &&
                N.Alive(menu) && N.Static(Menu, "get_Instance") == menu &&
                !N.Bool(N.Field(menu, "inGame")) && !N.Bool(N.Field(menu, "inMapEditor"));
        }

        static P MissionById(P array, int id)
        {
            int count = Length(Typed(array, Mission + "[]"), 4096);
            P found = P.Zero;
            for (int i = 0; i < count; i++)
            {
                P item = At(array, i);
                if (item == P.Zero || N.Int(N.Field(item, "missionId")) != id) continue;
                Require(found == P.Zero, "ambiguous endless mission");
                found = Typed(item, Mission);
            }
            Require(found != P.Zero && N.Int(N.Field(found, "type")) == 2 && N.Int(N.Field(found, "faction")) == 0
                && !N.Bool(N.Field(found, "onlyCutscene")), "no human endless preset");
            return found;
        }

        static P Selected(P mission, int index)
        {
            P configs = Typed(N.Field(mission, "difficulties"), Difficulty + "[]");
            Require(index >= 0 && index < Length(configs, 256), "difficulty missing");
            return Typed(At(configs, index), Difficulty, true);
        }

        static bool HasWaves(P difficulty)
        {
            P w = N.Field(difficulty, "wavesSettings");
            return w != P.Zero && N.Alive(w) && Length(N.Field(w, "waves"), 65536) != 0;
        }

        // Read the host's preference only when constructing a proposed
        // selection. A guest must validate the transmitted rule as-is.
        internal static GameStartOptions DefaultOptions(P menu, int mapId, int difficulty)
        {
            Require(Clean(menu), "not in the main menu");
            P panel = N.Field(menu, "_endlessPanel");
            P mission = MissionById(N.Call(panel, "get_EndlessMissions"), mapId);
            bool grow = HasWaves(Selected(mission, difficulty)) &&
                (!N.Bool(N.Static("UI.Profiles", "get_HasProfile")) ||
                !N.Bool(N.Field(N.Static("UI.Profiles", "get_CurrentProfileData"), "endlessGameHasNoInfinityWaves")));
            return new GameStartOptions { EndlessHealth = grow ? EndlessHealthRule.Growing : EndlessHealthRule.Fixed };
        }

        static P CheckRules(P menu, LobbySelection selection)
        {
            Require(Clean(menu), "not in the main menu");
            Require(selection != null && selection.Kind == LobbyEntryKind.Map && !selection.Rejoin, "expected a new map");
            selection.Validate();
            Require(selection.Options.Sandbox == null && selection.Options.EndlessHealth != EndlessHealthRule.NotApplicable,
                "missing endless health rule");
            // Re-read the selected mission's prices without touching sprite or language tables.
            MapCatalog.PerkSet bonuses = MapCatalog.PerkSet.Empty;
            var catalog = MapCatalog.Read(menu, (map, source) => {
                if (map.Id == selection.Map)
                    map.Bonuses = bonuses = MapCatalog.ReadPerks(source,map.Mode,null,false);
            });
            var local = MapCatalog.Resolve(catalog, selection.Map, selection.Difficulty);
            Require(local.MapContentHash == selection.MapContentHash, "catalog changed");
            P panel = N.Field(menu, "_endlessPanel");
            P mission = MissionById(N.Call(panel, "get_EndlessMissions"), selection.Map);
            P difficulty = Selected(mission, selection.Difficulty);
            Typed(N.Field(difficulty, "mapGenerator"), Generator, true);
            Require(selection.Options.EndlessHealth != EndlessHealthRule.Growing || HasWaves(difficulty),
                "growth selected on a map without waves");
            if(selection.Options.Perks.Length != 0)
                selection.Options.ValidatePerks(bonuses.Prices(),bonuses.Points);
            return mission;
        }

        internal static void ValidateRules(P menu, LobbySelection selection) { CheckRules(menu, selection); }

        static P Check(P menu, LobbySelection selection, out P global)
        {
            Require(starting || owned.Count == 0, "previous world is not clean");
            P mission = CheckRules(menu, selection);
            Contract();
            P defaults = Typed(N.Field(menu, "defaultSettings"), DefaultSettings, true);
            P common = Typed(N.Field(defaults, CommonField), Common, true);
            global = Typed(N.Field(common, "globalSettings"), Global, true);
            Require(mission == MissionById(N.Field(common, "endlessMissions"), selection.Map),
                "menu and global definitions disagree");
            P options = Typed(N.StaticField("Options.Options", "Instance"), "Options.Options", true);
            Require(N.Int(N.Field(options, "currentMissionOpenState")) == N.Int(N.StaticField(OpenState, "Menu")),
                "native mission state is not Menu");
            return mission;
        }

        internal struct WorldSchema
        {
            internal int SaveVersion, FogCells;
        }

        static WorldSchema Schema(P menu,P mission,int difficulty)
        {
            P common=N.Field(N.Field(menu,"defaultSettings"),CommonField);
            var shape=new WorldSchema {
                SaveVersion=N.Int(N.Field(common,"currentSavesVersion")),
                FogCells=N.Int(N.Call(Selected(mission,difficulty),"get_GlobalFieldSizeSqr"))
            };
            Require(shape.SaveVersion>0 && shape.FogCells>0 && shape.FogCells<=4194304,"invalid world schema");
            return shape;
        }

        internal static WorldSchema Preflight(P menu, LobbySelection selection)
        {
            P unused;
            return Schema(menu,Check(menu, selection, out unused),selection.Difficulty);
        }

        // Only objects allocated by this adapter are eligible for destruction.
        // A callback in the game may replace settings by ref or take ownership
        // during StartNewGame. Never destroy game-supplied objects by inference.
        static readonly List<N.Ref> owned = new List<N.Ref>();
        static bool starting;
        static N.Ref submitted;
        static LobbySelection submittedChoice;

        // Return only the exact pinned wrapper accepted by this call to
        // StartNewGame. Neither a matching map number nor a copied preset
        // identifies a committed world after the menu object disappears.
        internal static P SubmittedSettings(LobbySelection choice)
        {
            return !starting && submitted!=null && choice!=null && submittedChoice!=null &&
                submittedChoice.Same(choice) && N.Alive(submitted.Value) ? submitted.Value : P.Zero;
        }
        internal static bool PendingStart { get { return starting || owned.Count!=0; } }

        static P Own(P obj, string type)
        {
            try
            {
                Typed(obj, type, true);
                owned.Add(new N.Ref(obj));
            }
            catch
            {
                // All callers supply a result of CreateInstance or a
                // non-aliasing Instantiate, never a borrowed object.
                if (N.Alive(obj)) N.Static("UnityEngine.Object", "Destroy", obj);
                throw;
            }
            return obj;
        }

        static P CloneAsset(P source, string type)
        {
            P clone = N.Static("UnityEngine.Object", "Instantiate", Typed(source, type, true));
            Require(clone != source, "Instantiate returned shared " + type);
            return Own(clone, type);
        }

        static void DestroyOwned()
        {
            submitted=null;
            submittedChoice=null;
            Exception error = null;
            for (int i = owned.Count - 1; i >= 0; --i)
            {
                N.Ref item = owned[i];
                try
                {
                    if (N.Alive(item.Value)) N.Static("UnityEngine.Object", "Destroy", item.Value);
                    item.Dispose();
                    owned.RemoveAt(i);
                }
                catch (Exception ex) { if (error == null) error = ex; }
            }
            if (error != null) throw new InvalidOperationException("Native start cleanup incomplete", error);
        }

        // The caller invokes this only after observing world unload. Reject
        // early cleanup if native settings are still reachable from a loader.
        internal static bool ReleaseAfterUnload(P menu)
        {
            if (starting) return false;
            if (owned.Count == 0) return true;
            if (!Clean(menu)) return false;
            P world = N.Static("Unity.Entities.World", "get_DefaultGameObjectInjectionWorld");
            if (world != P.Zero && N.Bool(N.Call(world, "get_IsCreated")))
            {
                P loader = N.Call(world, "GetExistingSystemManaged", N.TypeOf("Systems.GameWorldLoaderSystem"));
                if (loader != P.Zero && N.Alive(N.Field(loader, "_currentSettings"))) return false;
            }
            DestroyOwned();
            return true;
        }

        // EndlessOverride may enumerate more than the active difficulty. Its
        // inputs must not alias the preset, including the unselected entries.
        static void CopyChoices(P original, P array, int index, int seed)
        {
            int count = Length(original, 256);
            for (int i = 0; i < count; ++i)
            {
                P source = At(original, i);
                if (source == P.Zero) continue;
                P difficulty = CloneAsset(source, Difficulty);
                P sourceGenerator = N.Field(source, "mapGenerator");
                if (N.Alive(sourceGenerator))
                {
                    P generator = CloneAsset(sourceGenerator, Generator);
                    if (i == index)
                    {
                        P data = Typed(N.Field(generator, "data"), Data);
                        N.PutInt(data, "seedOverride", seed);
                        N.PutValue(generator, "data", data);
                    }
                    N.PutReference(difficulty, "mapGenerator", generator);
                }
                P waves = N.Field(source, "wavesSettings");
                if (N.Alive(waves)) N.PutReference(difficulty, "wavesSettings", CloneAsset(waves, Waves));
                Set(array, i, difficulty);
                Require(At(array, i) == difficulty, "difficulty array write failed");
            }
        }

        static unsafe P BuildSettings(P menu, LobbySelection selection, P source, P global)
        {
            int index = selection.Difficulty;
            GameStartOptions options = selection.Options;
            P settings = Own(N.Static("UnityEngine.ScriptableObject", "CreateInstance", N.TypeOf(Settings)), Settings);
            P original = N.Field(source, "difficulties");
            using (var copied = new N.Ref(N.Call(source, "MemberwiseClone")))
            using (var choices = new N.Ref(N.Call(original, "Clone")))
            {
                P copy = Typed(copied.Value, Mission);
                P array = Typed(choices.Value, Difficulty + "[]");
                Require(copy != source && array != original, "shared preset");
                P selected = Selected(source, index);
                CopyChoices(original, array, index, options.Seed);
                P difficulty = At(array, index);
                P order = N.Field(source, "orderOfDifficulties");
                if (order != P.Zero)
                {
                    P cloned = N.Call(order, "Clone");
                    Require(cloned != order, "shared display order");
                    N.PutReference(copy, "orderOfDifficulties", cloned);
                }
                N.PutReference(copy, "difficulties", array);
                N.PutReference(settings, "globalSettings", global);
                N.PutReference(settings, "missionConfiguration", copy);
                N.PutInt(settings, "difficultyIndex", index);
                N.PutBool(settings, "isNewGame", true);
                N.PutReference(settings, "activePerks", N.NewInts(options.Perks));
                Require(N.Call(settings, "get_missionDifficultyConfiguration") == difficulty &&
                    N.Field(difficulty, "mapGenerator") != N.Field(selected, "mapGenerator"), "difficulty clone not applied");

                // Field() boxes a copy of the panel's struct. No write to the
                // panel, profile or shared preset. The game receives a ref to
                // a local wrapper pointer and the original fromSave=false.
                P rules = Typed(N.Field(N.Field(menu, "_endlessPanel"), "_endlessOverride"), Rules);
                N.PutBool(rules, "waveUnitsHealthIncrease", options.EndlessHealth == EndlessHealthRule.Growing);
                byte fromSave = 0;
                P result = settings;
                N.ValueCall(rules, "OverrideMissionConfig", (P)(&result), (P)(&fromSave));
                Require(result == settings, "unexpected replacement of native settings");
                P configured = Typed(N.Field(settings, "missionConfiguration"), Mission);
                Require(configured != source && N.Field(configured, "difficulties") != original &&
                    N.Int(N.Field(configured, "missionId")) == selection.Map &&
                    N.Int(N.Field(configured, "type")) == 2 && N.Int(N.Field(configured, "faction")) == 0 &&
                    !N.Bool(N.Field(configured, "onlyCutscene")) &&
                    N.Int(N.Field(settings, "difficultyIndex")) == index && N.Bool(N.Field(settings, "isNewGame")) &&
                    N.Field(settings, "globalSettings") == global, "overrides changed the confirmed start");
                P applied = Selected(configured, index);
                Require(applied != selected && N.Call(settings, "get_missionDifficultyConfiguration") == applied,
                    "selected preset lost after override");
                P appliedGenerator = Typed(N.Field(applied, "mapGenerator"), Generator, true);
                Require(appliedGenerator != N.Field(selected, "mapGenerator"), "shared generator after override");
                int seed = N.Int(N.Field(N.Field(appliedGenerator, "data"), "seedOverride"));
                Require(seed == options.Seed, "seed changed");
                P perks = Typed(N.Field(settings, "activePerks"), "System.Int32[]");
                int[] actual = new int[Length(perks, GameStartOptions.MaxPerks)];
                for (int i = 0; i < actual.Length; ++i) actual[i] = N.Int(At(perks, i));
                P active = N.Field(settings, "endlessOverride");
                bool? growth = active == P.Zero ? (bool?)null :
                    N.Bool(N.Field(Typed(active, Rules), "waveUnitsHealthIncrease"));
                options.ValidateObserved(seed, actual, growth);
                return settings;
            }
        }

        static void Guard(Room room, LobbySelection expected, Func<bool> worldCaptureArmed)
        {
            Require(room != null && room.IsHost && room.Started && !room.HandedOff, "not a committed host");
            Require(worldCaptureArmed != null && worldCaptureArmed(), "world capture not armed");
            // Revalidate membership and the receiver, including disconnects
            // queued while allocating the isolated configuration.
            room.Tick();
            LobbySelection current = room.Selection;
            Require(room.IsHost && room.Started && !room.HandedOff && room.Ready && current != null &&
                expected.Same(current), "roster or selection changed");
            // The poll can surface a conflicting receipt from a player
            // who is still present. Check the full frame contract again.
            Require(worldCaptureArmed(), "world capture changed during poll");
        }

        internal static void BeginHost(P menu, Room room, LobbySelection expected, Func<bool> worldCaptureArmed)
        {
            Require(!starting && owned.Count == 0, "duplicate start");
            Require(expected != null, "missing selection");
            expected.Validate();
            var selection = expected.Freeze();
            Require(selection.Options.EndlessHealth != EndlessHealthRule.NotApplicable, "missing endless health rule");
            starting = true;
            bool entered = false;
            try
            {
                Guard(room, selection, worldCaptureArmed);
                P global;
                P mission = Check(menu, selection, out global);
                Schema(menu,mission,selection.Difficulty);
                P settings = BuildSettings(menu, selection, mission, global);
                Guard(room, selection, worldCaptureArmed);
                Require(Clean(menu), "menu changed while preparing settings");
                // Never call HostWorldReady here. Only the world adapter can
                // confirm a frozen world, its actual settings and the baseline.
                var pin=owned.Find(item=>item.Value==settings);
                Require(pin!=null && N.Alive(pin.Value),"lost start settings");
                entered = true;
                N.Call(menu, "StartNewGame", settings);
                submitted=pin;
                submittedChoice=selection;
            }
            finally
            {
                starting = false;
                if (!entered) DestroyOwned();
            }
        }
    }
}
