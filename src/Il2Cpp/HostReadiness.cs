using System;
using System.IO;
using DnoCoop.Core;
using N = DnoCoop.Il2Cpp.Native;
using P = System.IntPtr;

namespace DnoCoop.Il2Cpp
{
    // Read-only, on an attached Unity thread at a scheduler boundary. This
    // probe never starts a map, installs a system, drains jobs or grants
    // ownership. The caller must hold the binding for this specific launch.
    internal static class HostReadiness
    {
        const string World = "Unity.Entities.World", Manager = "Unity.Entities.EntityManager";
        const string SystemBase = "Unity.Entities.ComponentSystemBase";
        const string Loader = "Systems.GameWorldLoaderSystem", Save = "Systems.SaveLoadSystem";
        const string State = "Utility.EnumsStorage.WorldLoadState", Menu = "UI.MainMenuScripts.MainMenu";
        const string Single = "Components.SingletonComponents.", Raw = "Components.RawComponents.";
        const string Current = Single + "CurrentSettingsSingletonManagedWrapper";
        const string Defaults = Single + "DefaultSettingsSingletonManagedWrapper";
        const string Definitions = "ScriptableObjectDefinitions.";
        const string Common = Definitions + "CommonConfigurationDefinition", Mission = Definitions + "MissionConfiguration";
        const string Difficulty = Definitions + "DifficultyConfiguration", Generator = Definitions + "MapGeneratorDefinition";
        const string Data = Definitions + "Structs.MapGeneratorData", Rules = Definitions + "ConfigOverrides.EndlessOverride";
        const string Configuration = "\u0441ommonConfiguration"; // Cyrillic first letter in v112.
        static readonly string[] Waiting = { "Prepare", "MapGenerationStart", "MapGenerationProcessing",
            "InstantiationStart", "InstantiationProcessing", "ObstaclesProcessing", "Finished" };

        static void Require(bool ok, string detail)
        {
            if (!ok) throw new InvalidDataException("Host readiness: " + detail);
        }

        static void Field(string type, string member, string expected)
        {
            Require(N.FieldShape(type, member) == expected, "invalid field " + type + "." + member);
        }

        // Only type/method information is shared across attempts, never
        // pointers to a World, wrappers, systems, entities or a live query.
        static N.SingletonReader reader;
        static N.SingletonReader Contract()
        {
            if (reader != null) return reader;
            N.ExactMethod(N.Class("UnityEngine.Object"), "CurrentThreadIsMainThread", true, "System.Boolean");
            N.ExactMethod(N.Class("UnityEngine.Object"), "op_Implicit", true, "System.Boolean", "UnityEngine.Object");
            N.ExactMethod(N.Class(World), "get_DefaultGameObjectInjectionWorld", true, World);
            N.ExactMethod(N.Class(World), "get_IsCreated", false, "System.Boolean");
            N.ExactMethod(N.Class(World), "get_SequenceNumber", false, "System.UInt64");
            N.ExactMethod(N.Class(World), "get_Version", false, "System.Int32");
            N.ExactMethod(N.Class(World), "get_EntityManager", false, Manager);
            N.ExactMethod(N.Class(World), "GetExistingSystemManaged", false, SystemBase, "System.Type");
            N.ExactMethod(N.Class(SystemBase), "get_World", false, World);
            N.ExactMethod(N.Class(Manager), "get_World", false, World);
            N.ExactMethod(N.Class(Manager), "get_Version", false, "System.Int32");
            N.ExactMethod(N.Class("Unity.Entities.EntityQuery"),"GetSingletonEntity",false,"Unity.Entities.Entity");
            Field("Unity.Entities.Entity","m_RawData","System.UInt64");
            N.ExactMethod(N.Class(Menu), "get_Instance", true, Menu);
            N.ExactMethod(N.Class(Current), "get_missionDifficultyConfiguration", false, Difficulty);
            N.ExactMethod(N.Class(Difficulty), "get_GlobalFieldSizeSqr", false, "System.Int32");
            N.ExactMethod(N.Class("System.Array"), "get_Length", false, "System.Int32");
            N.ExactMethod(N.Class("System.Array"), "GetValueImpl", false, "System.Object", "System.Int32");
            Field(Menu, "inGame", "System.Boolean");
            Field(Menu, "inMapEditor", "System.Boolean");
            Field(Loader, "_worldLoadState", State);
            Field(State, "value__", "System.Int32");
            Field(State, "ReadyToRun", State);
            foreach (var name in Waiting) Field(State, name, State);
            Field(Loader, "_loadData", Raw + "LoadDataManagedWrapper");
            Field(Loader, "_currentSettings", Current);
            Field(Loader, "_defaultSettings", Defaults);
            Field(Save, "_saveStarted", "System.Boolean");
            Field(Save, "_loadStarted", "System.Boolean");
            Field(Defaults, Configuration, Common);
            Field(Common, "currentSavesVersion", "System.Int32");
            Field(Current, "isNewGame", "System.Boolean");
            Field(Current, "difficultyIndex", "System.Int32");
            Field(Current, "missionConfiguration", Mission);
            Field(Current, "activePerks", "System.Int32[]");
            Field(Current, "endlessOverride", "System.Nullable`1<" + Rules + ">");
            Field(Rules, "waveUnitsHealthIncrease", "System.Boolean");
            Field(Mission, "type", Mission + "/MissionType");
            Field(Mission, "faction", Mission + "/GameFaction");
            Field(Mission, "onlyCutscene", "System.Boolean");
            Field(Mission, "missionId", "System.Int32");
            Field(Mission, "difficulties", Difficulty + "[]");
            Field(Difficulty, "mapGenerator", Generator);
            Field(Generator, "data", Data);
            Field(Data, "seedOverride", "System.Int32");
            return reader = new N.SingletonReader();
        }

        static unsafe P At(P array, int index)
        {
            return N.Call(array, "GetValueImpl", (P)(&index));
        }

        static P Existing(P world, string type)
        {
            P system = N.Call(world, "GetExistingSystemManaged", N.TypeOf(type));
            if (system == P.Zero) return P.Zero;
            Require(N.Call(N.ExactObject(system, N.Class(type)), "get_World") == world, "foreign " + type);
            return system;
        }

        static bool Generated(P loader)
        {
            int state = N.Int(N.Field(loader, "_worldLoadState"));
            if (state == N.Int(N.StaticField(State, "ReadyToRun"))) return true;
            foreach (string name in Waiting)
                if (state == N.Int(N.StaticField(State, name))) return false;
            throw new InvalidDataException("Host readiness: unknown world load state");
        }

        static void Settings(P defaults, P settings, LobbySelection selected, int version, int cells)
        {
            Require(N.Alive(defaults) && N.Alive(settings) && N.Bool(N.Field(settings, "isNewGame")), "not a new world");
            P common = N.Field(defaults, Configuration);
            Require(N.Alive(common) && N.Int(N.Field(common, "currentSavesVersion")) == version, "save version changed");
            P mission = N.ExactObject(N.Field(settings, "missionConfiguration"), N.Class(Mission));
            Require(N.Int(N.Field(mission, "type")) == 2 && N.Int(N.Field(mission, "faction")) == 0 &&
                !N.Bool(N.Field(mission, "onlyCutscene")) && N.Int(N.Field(mission, "missionId")) == selected.Map &&
                N.Int(N.Field(settings, "difficultyIndex")) == selected.Difficulty, "mission or difficulty changed");
            P choices = N.Field(mission, "difficulties");
            int count = N.Int(N.Call(choices, "get_Length"));
            Require(count > selected.Difficulty && count <= 256, "difficulty unavailable");
            P difficulty = At(choices, selected.Difficulty);
            Require(N.Alive(difficulty) && N.Call(settings, "get_missionDifficultyConfiguration") == difficulty &&
                N.Int(N.Call(difficulty, "get_GlobalFieldSizeSqr")) == cells, "wrong generator grid");
            P generator = N.Field(difficulty, "mapGenerator");
            Require(N.Alive(generator), "missing generator");
            int seed = N.Int(N.Field(N.Field(generator, "data"), "seedOverride"));
            // A zero override means random. Only the later host capture can
            // prove the resulting generated seed.
            Require(seed == selected.Options.Seed, "seed override changed");
            P perks = N.Field(settings, "activePerks");
            int length = perks == P.Zero ? 0 : N.Int(N.Call(perks, "get_Length"));
            Require(length >= 0 && length <= GameStartOptions.MaxPerks, "invalid perk count");
            var actual = new int[length];
            for (int i = 0; i < length; ++i) actual[i] = N.Int(At(perks, i));
            P rule = N.Field(settings, "endlessOverride");
            bool? growth = rule == P.Zero ? (bool?)null :
                N.Bool(N.Field(N.ExactObject(rule, N.Class(Rules)), "waveUnitsHealthIncrease"));
            selected.Options.ValidateObserved(seed, actual, growth);
        }

        // Scene and menu readiness may lag behind the running marker.
        // Even when a full capture is not ready, a live game must not
        // receive an uncounted simulation update during initial loading.
        internal static ulong RunningGame(NativeWorldBinding binding)
        {
            Require(binding!=null && binding.Matches() && binding.Generation!=0,"stale host before simulation");
            var counts=Contract();
            P world=binding.Root.Value;
            using(var manager=new N.Ref(N.ExactObject(N.Call(world,"get_EntityManager"),N.Class(Manager))))
            {
                P m=manager.Value;
                Require(N.ValueCall(m,"get_World")==world,"foreign host before simulation");
                int version=N.Int(N.ValueCall(m,"get_Version"));
                ulong token=0;
                P query=counts.Open(m,Single+"GameRunningSingleton");
                N.Ref holder=null;
                try
                {
                    holder=new N.Ref(query);
                    int live=N.Int(N.ValueCall(holder.Value,"CalculateEntityCount"));
                    Require(live==0 || live==1,"ambiguous running game");
                    if(live==1)
                    using(var entity=new N.Ref(N.ExactObject(N.ValueCall(holder.Value,"GetSingletonEntity"),
                        N.Class("Unity.Entities.Entity"))))
                    {
                        token=N.ReadUInt64(N.Field(entity.Value,"m_RawData"));
                        Require(token!=0,"missing running game generation");
                    }
                }
                finally
                {
                    try {N.ValueCall(query,"Dispose");}
                    finally {if(holder!=null)holder.Dispose();}
                }
                Require(counts.Count(m,Single+"BeginGameWorldUnloadingSingleton")==0 &&
                    binding.Matches() && N.ValueCall(m,"get_World")==world &&
                    N.Int(N.ValueCall(m,"get_Version"))==version,"game changed before simulation");
                return token;
            }
        }

        static bool WaitingFor(Action<string> report,string reason)
        {
            if(report!=null)report(reason);
            return false;
        }

        static bool Observe(NativeWorldBinding binding, LobbySelection selected, int version, int cells,
            out int revision, P submitted,Action<string> wait,Func<bool,bool> scenes)
        {
            revision = 0;
            var counts = Contract();
            P world = binding.Root.Value;
            P menu = N.Static(Menu, "get_Instance");
            bool hasMenu=N.Alive(menu);
            if (hasMenu)
            {
                Require(!N.Bool(N.Field(menu, "inMapEditor")), "map editor active");
                if (!N.Bool(N.Field(menu, "inGame"))) return WaitingFor(wait,"menu");
            }
            else if(submitted==P.Zero)return WaitingFor(wait,"settings");
            int systems = N.Int(N.Call(world, "get_Version"));
            P loader = Existing(world, Loader);
            if (loader == P.Zero) return WaitingFor(wait,"loader");
            if (!Generated(loader)) return WaitingFor(wait,"generation");
            using (var managerPin = new N.Ref(N.ExactObject(N.Call(world, "get_EntityManager"), N.Class(Manager))))
            {
                P manager = managerPin.Value;
                Require(binding.Matches() && N.ValueCall(manager, "get_World") == world, "foreign manager");
                int before = N.Int(N.ValueCall(manager, "get_Version"));
                int running = counts.Count(manager, Single + "GameRunningSingleton");
                if (running == 0) return WaitingFor(wait,"running");
                Require(running == 1 && counts.Count(manager, Single + "CurrentSettingsSingleton") == 1 &&
                    counts.Count(manager, Single + "DefaultSettingsSingleton") == 1, "missing or duplicate singleton");
                Require(counts.Count(manager, Single + "MapEditorRunningSingleton")==0 &&
                    counts.Count(manager, Single + "BeginMapEditorWorldLoadingSingleton")==0 &&
                    counts.Count(manager, Single + "BeginGameWorldUnloadingSingleton")==0,
                    "editor or unload requested");
                Require(counts.Count(manager, Raw + "LoadData") == 0 && !N.Alive(N.Field(loader, "_loadData")),
                    "loading an existing world");
                int exits=counts.Count(manager,Raw+"UnloadSceneData");
                int leaving=counts.Count(manager,Raw+"UnloadSceneInProgress");
                Require(exits>=0 && leaving>=0 && (long)exits+leaving<=1,"ambiguous scene exit");
                bool unloading=exits+leaving!=0;
                if(scenes!=null)
                {
                    Require(submitted!=P.Zero && N.Field(loader,"_currentSettings")==submitted,"foreign scene owner");
                    bool pending=scenes(unloading);
                    Require(binding.Matches() && N.ValueCall(manager,"get_World")==world &&
                        N.Int(N.ValueCall(manager,"get_Version"))==before &&
                        N.Field(loader,"_currentSettings")==submitted,"scene owner changed");
                    if(pending)return WaitingFor(wait,"scene-exit");
                }
                Require(!unloading,"unverified scene exit");
                if (counts.Count(manager, Raw + "LoadSceneData") != 0 ||
                    counts.Count(manager, Raw + "LoadSceneInProgress") != 0) return WaitingFor(wait,"scene");
                P save = Existing(world, Save);
                Require(save != P.Zero && !N.Bool(N.Field(save, "_saveStarted")) &&
                    !N.Bool(N.Field(save, "_loadStarted")), "save/load unavailable");
                P defaults = N.Field(loader, "_defaultSettings"), settings = N.Field(loader, "_currentSettings");
                Require(submitted==P.Zero || settings==submitted,"foreign start settings");
                Settings(defaults, settings, selected, version, cells);
                Require(binding.Matches() && N.ValueCall(manager, "get_World") == world &&
                    N.Int(N.ValueCall(manager, "get_Version")) == before && N.Int(N.Call(world, "get_Version")) == systems &&
                    Existing(world, Loader) == loader && Existing(world, Save) == save && Generated(loader) &&
                    N.Field(loader, "_defaultSettings") == defaults && N.Field(loader, "_currentSettings") == settings &&
                    N.Static(Menu, "get_Instance")==menu && N.Alive(menu)==hasMenu &&
                    (hasMenu ? N.Bool(N.Field(menu,"inGame")) && !N.Bool(N.Field(menu,"inMapEditor")) :
                        submitted==settings && N.Alive(settings)), "world changed during observation");
                revision = before;
                return true;
            }
        }

        internal static bool TryRead(NativeWorldBinding binding, LobbySelection expected,
            int saveVersion, int fogCells, out int entityVersion, P submitted=default(P),Action<string> wait=null,Func<bool,bool> scenes=null)
        {
            entityVersion = 0;
            Require(binding != null && binding.Matches() && binding.Generation != 0, "stale binding or wrong thread");
            Require(expected != null && saveVersion > 0 && fogCells > 0 && fogCells <= 4194304, "invalid schema");
            expected.Validate();
            Require(expected.Kind == LobbyEntryKind.Map && !expected.Rejoin && expected.MapContentHash != new string('0', 64) &&
                expected.Options.EndlessHealth != EndlessHealthRule.NotApplicable && expected.Options.Sandbox == null,
                "expected a new human endless selection");
            var selected = expected.Freeze();
            int revision;
            bool ready = Observe(binding, selected, saveVersion, fogCells, out revision,submitted,wait,scenes);
            Require(binding.Matches() && selected.Same(expected), "binding or selection changed");
            if (ready) entityVersion = revision;
            return ready;
        }

        // ReadyToRun and a stable manager version alone do not prove a freeze.
        // CurrentSessionTimeSingleton exposes floating-point time, not a
        // simulation step counter. Only an armed scheduler can supply the last
        // completed logical tick. Never substitute wall time or a Unity frame.
        internal static bool TryConfirmFrozen(NativeWorldBinding binding, LobbySelection expected,
            int saveVersion, int fogCells, Func<bool> schedulingFrozen, Func<ulong?> completedTick,
            out ulong tick, out int entityVersion, P submitted=default(P),Action<string> wait=null,Func<bool,bool> scenes=null)
        {
            tick = 0;
            entityVersion = 0;
            Require(binding != null && binding.Matches() && expected != null, "stale binding or wrong thread");
            expected.Validate();
            var selected = expected.Freeze();
            if (schedulingFrozen == null || completedTick == null || !schedulingFrozen()) return false;
            ulong? before = completedTick();
            if (!before.HasValue) return false;
            Require(before.Value != ulong.MaxValue, "invalid logical tick");
            Require(binding.Matches() && selected.Same(expected), "changed at first freeze callback");
            int first, second;
            if (!TryRead(binding, selected, saveVersion, fogCells, out first,submitted,wait,scenes)) return false;
            Require(schedulingFrozen() && completedTick() == before &&
                TryRead(binding, selected, saveVersion, fogCells, out second,submitted,null,scenes) && second == first &&
                completedTick() == before && schedulingFrozen() && binding.Matches() && selected.Same(expected),
                "freeze changed during observation");
            // A callback can itself cross into the engine. Close the sample
            // with a native revision check, without executing another hook.
            P world = binding.Root.Value;
            using (var manager = new N.Ref(N.ExactObject(N.Call(world, "get_EntityManager"), N.Class(Manager))))
                Require(binding.Matches() && N.ValueCall(manager.Value, "get_World") == world &&
                    N.Int(N.ValueCall(manager.Value, "get_Version")) == first && binding.Matches(),
                    "entity revision changed at final freeze callback");
            tick = before.Value;
            entityVersion = first;
            return true;
        }
    }
}
