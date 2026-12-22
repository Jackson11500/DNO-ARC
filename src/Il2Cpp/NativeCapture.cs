using System;
using System.Collections.Generic;
using System.IO;
using DnoCoop.Core;
using N = DnoCoop.Il2Cpp.Native;
using P = System.IntPtr;

namespace DnoCoop.Il2Cpp
{
    // One synchronous host-only bootstrap snapshot. Capture is callable only
    // from the owning driver's frozen job boundary, never the menu timer.
    // Serialization, pickable ordinals and the replica baseline are separate.
    internal sealed class NativeCapture : IDisposable
    {
        const string SystemType = "Systems.SaveLoadSystem";
        const string Loader = "Systems.GameWorldLoaderSystem";
        const string Save = "Utility.SaveContainer";
        const string Mission = "ScriptableObjectDefinitions.MissionConfiguration";
        const string Defaults = "Components.SingletonComponents.DefaultSettingsSingletonManagedWrapper";
        const string Settings = "Components.SingletonComponents.CurrentSettingsSingletonManagedWrapper";
        const string LoadState = "Utility.EnumsStorage.WorldLoadState";
        const string Growth = "ScriptableObjectDefinitions.ConfigOverrides.EndlessOverrideSaveData";
        const string World = "Unity.Entities.World";
        const string Manager = "Unity.Entities.EntityManager";
        const string Entity = "Unity.Entities.Entity";
        const string Mapping = "Components.RawComponents.EntityMappingRef";
        const string Handle = "Unity.Collections.AllocatorManager/AllocatorHandle";
        const string Arguments = "<" + Entity + "," + Mapping + ">";
        const string MapType = "Unity.Collections.NativeParallelHashMap`2";
        const string Map = MapType + Arguments;
        const string Cursor = MapType + "/Enumerator" + Arguments;
        const string Pair = "Unity.Collections.LowLevel.Unsafe.KeyValue`2" + Arguments;
        const int MaxReferences = 500000;

        // Raw entity bits are opaque, local and scoped to this exact world.
        // Only the positive referenceId can be used as a network identity.
        readonly Dictionary<ulong, ulong> references = new Dictionary<ulong, ulong>();
        readonly ulong generation;
        N.Ref container;

        NativeCapture(ulong worldSequence) { generation = worldSequence; }

        internal P SaveContainer
        {
            get
            {
                if (container == null) throw new ObjectDisposedException("NativeCapture");
                return container.Value;
            }
        }

        internal int Count { get { return references.Count; } }
        internal IReadOnlyCollection<ulong> CorpseReferences { get; private set; }

        internal bool TryReference(ulong worldSequence, ulong entityRaw, out ulong referenceId)
        {
            referenceId = 0;
            return container != null && generation == worldSequence && references.TryGetValue(entityRaw, out referenceId);
        }

        public void Dispose()
        {
            if (container != null) container.Dispose();
            container = null;
            references.Clear();
            CorpseReferences = null;
        }

        // get_Key returns an Entity value, not a reference into the native
        // table. Keep only the boxes needed by this match. A bad last row,
        // iterator failure or failed Temp disposal must not expose a prefix.
        sealed class PendingActors : IDisposable
        {
            struct Item
            {
                internal int Id;
                internal N.Ref Box;
            }

            readonly List<Item> items = new List<Item>();
            int released;

            internal void Keep(int id,P entity)
            {
                var box = new N.Ref(entity);
                try { items.Add(new Item { Id=id, Box=box }); }
                catch { box.Dispose(); throw; }
            }

            internal void Publish(NativeCapture capture,P manager,Action checkSource,Action<int,P> actor)
            {
                // Validate all retained generations before lending any box.
                foreach (var item in items)
                {
                    P entity = item.Box.Value;
                    ulong raw = N.ReadUInt64(N.Field(entity,"m_RawData")), actual;
                    Require(capture.TryReference(capture.generation,raw,out actual) && actual==(ulong)item.Id &&
                        N.Bool(N.ValueCall(manager,"Exists",N.Unbox(entity))), "opening actor changed after capture");
                }
                checkSource();
                for (; released<items.Count; ++released)
                {
                    var item=items[released];
                    actor(item.Id,item.Box.Value);
                    // NativeOpening owns its own pin after the callback.
                    item.Box.Dispose();
                }
            }

            public void Dispose()
            {
                for (; released<items.Count; ++released) items[released].Box.Dispose();
                items.Clear();
            }
        }

        static void Require(bool ok, string detail)
        {
            if (!ok) throw new InvalidDataException("Frozen host capture: " + detail);
        }

        sealed class Contract
        {
            internal readonly P MapClass, IteratorClass, PairClass, EntityClass, MappingClass, TempClass;
            internal readonly N.SingletonReader Singleton;

            static void Field(string type, string name, string expected)
            {
                string actual = N.FieldShape(type, name);
                Require(actual == expected, type + "." + name + " expected " + expected + ", got " + actual);
            }

            internal Contract()
            {
                // Derive the closed map class from the native method parameter.
                // No make-generic call, native layout or method pointer guesses.
                P save = N.Class(SystemType);
                P build = N.ExactMethod(save, "BuildMapping", false, "System.Void", Map, Save + "&");
                P collect = N.ExactMethod(save, "CollectSaveData", false, "System.Void", Map, Save + "&",
                    Defaults + "&", Settings + "&");
                MapClass = N.ParameterClass(build, 0);
                Require(MapClass == N.ParameterClass(collect, 0), "different mapping classes");
                P ctor = N.ExactMethod(MapClass, ".ctor", false, "System.Void", "System.Int32", Handle);
                TempClass = N.ParameterClass(ctor, 1);
                Field("Unity.Collections.AllocatorManager", "Temp", Handle);
                N.ExactMethod(TempClass, "get_ToAllocator", false, "Unity.Collections.Allocator");
                N.ExactMethod(MapClass, "Count", false, "System.Int32");
                N.ExactMethod(MapClass, "get_IsCreated", false, "System.Boolean");
                N.ExactMethod(MapClass, "Dispose", false, "System.Void");
                IteratorClass = N.ReturnClass(N.ExactMethod(MapClass, "GetEnumerator", false, Cursor));
                N.ExactMethod(IteratorClass, "MoveNext", false, "System.Boolean");
                N.ExactMethod(IteratorClass, "Dispose", false, "System.Void");
                PairClass = N.ReturnClass(N.ExactMethod(IteratorClass, "get_Current", false, Pair));
                EntityClass = N.Class(Entity);
                MappingClass = N.Class(Mapping);
                P item = N.ExactMethod(MapClass, "get_Item", false, Mapping, Entity);
                Require(N.ReturnClass(N.ExactMethod(PairClass, "get_Key", false, Entity)) == EntityClass &&
                    N.ParameterClass(item, 0) == EntityClass && N.ReturnClass(item) == MappingClass,
                    "entity or mapping class mismatch");
                foreach (P type in new[] { MapClass, TempClass, IteratorClass, PairClass, EntityClass, MappingClass })
                    N.ValueClass(type);
                Field(Entity, "m_RawData", "System.UInt64");
                Field(Mapping, "referenceId", "System.Int32");
                P world = N.Class(World), manager = N.Class(Manager);
                N.ExactMethod(world, "get_DefaultGameObjectInjectionWorld", true, World);
                N.ExactMethod(world, "get_IsCreated", false, "System.Boolean");
                N.ExactMethod(world, "GetExistingSystemManaged", false, "Unity.Entities.ComponentSystemBase", "System.Type");
                N.ExactMethod(world, "get_SequenceNumber", false, "System.UInt64");
                N.ExactMethod(world, "get_EntityManager", false, Manager);
                N.ExactMethod(manager, "get_World", false, World);
                N.ExactMethod(manager, "get_Version", false, "System.Int32");
                N.ExactMethod(manager, "CompleteAllJobs", false, "System.Void");
                N.ExactMethod(manager, "Exists", false, "System.Boolean", Entity);
                Singleton = new N.SingletonReader();
                Field(SystemType, "_saveStarted", "System.Boolean");
                Field(SystemType, "_loadStarted", "System.Boolean");
                Field(Loader, "_worldLoadState", LoadState);
                Field(Loader, "_currentSettings", Settings);
                Field(Loader, "_defaultSettings", Defaults);
                Field(LoadState, "value__", "System.Int32");
                Field("Unity.Collections.Allocator", "value__", "System.Int32");
                Field(Defaults, "\u0441ommonConfiguration", "ScriptableObjectDefinitions.CommonConfigurationDefinition");
                Field("ScriptableObjectDefinitions.CommonConfigurationDefinition", "currentSavesVersion", "System.Int32");
                Field(Settings, "difficultyIndex", "System.Int32");
                Field(Settings, "missionConfiguration", Mission);
                N.ExactMethod(N.Class(Settings), "get_missionDifficultyConfiguration", false,
                    "ScriptableObjectDefinitions.DifficultyConfiguration");
                Field(Mission, "missionId", "System.Int32");
                Field(Mission, "type", Mission + "/MissionType");
                Field(Mission, "faction", Mission + "/GameFaction");
                Field(Mission, "onlyCutscene", "System.Boolean");
                Field("ScriptableObjectDefinitions.DifficultyConfiguration", "mapGenerator", "ScriptableObjectDefinitions.MapGeneratorDefinition");
                Field("ScriptableObjectDefinitions.MapGeneratorDefinition", "data", "ScriptableObjectDefinitions.Structs.MapGeneratorData");
                Field("ScriptableObjectDefinitions.Structs.MapGeneratorData", "seedOverride", "System.Int32");
                N.ExactMethod(N.Class(Save), ".ctor", false, "System.Void");
                foreach (string field in new[] { "missionIndex", "difficultyIndex", "mapSeed", "saveVersion" })
                    Field(Save, field, "System.Int32");
                Field(Save, "corpsesSaveData", "Utility.CorpseSaveData[]");
                Field("Utility.CorpseSaveData", "referenceId", "System.Int32");
                Field(Save, "activePerks", "System.Int32[]");
                Field(Save, "endlessOverrideSaveData", "System.Nullable`1<" + Growth + ">");
                Field(Growth, "waveUnitsHealthIncrease", "System.Boolean");
            }
        }

        internal static void VerifyContract(){new Contract();}

        internal static void Inspect(Action<string> log)
        {
            try { VerifyContract(); }
            catch (Exception ex) { log("Native capture contract unavailable: " + ex.Message); return; }
            log("Native capture signatures matched: " + Map + ", ref " + Save + "; no world accessed");
        }

        static void Guard(Room room, LobbySelection selection, Func<bool> frozen, Func<bool> verified)
        {
            Require(room != null && room.IsHost && room.Started && !room.HandedOff && room.Ready &&
                room.Selection != null && selection.Same(room.Selection), "not the committed host");
            Require(verified != null && verified(), "unverified runtime");
            Require(frozen != null && frozen(), "not at a frozen job boundary");
            Require(N.Bool(N.Static("UnityEngine.Object", "CurrentThreadIsMainThread")), "not on Unity main thread");
        }

        // Unity's first world can have sequence zero. Its raw value never
        // substitutes for the driver's nonzero, per-session entity generation.
        static void CheckWorld(N.Ref root, P world, ulong nativeSequence)
        {
            Require(root.Value == world && N.Static(World, "get_DefaultGameObjectInjectionWorld") == world &&
                N.Bool(N.Call(world, "get_IsCreated")) && N.ReadUInt64(N.Call(world, "get_SequenceNumber")) == nativeSequence,
                "stale world");
        }

        static P SystemInWorld(P world, string type)
        {
            P system = N.ExactObject(N.Call(world, "GetExistingSystemManaged", N.TypeOf(type)), N.Class(type));
            Require(N.Call(system, "get_World") == world, "system belongs to a different world");
            return system;
        }

        static void CheckLive(P system, P loader, P defaults, P settings, LobbySelection selection, int saveVersion)
        {
            Require(!N.Bool(N.Field(system, "_saveStarted")) && !N.Bool(N.Field(system, "_loadStarted")),
                "native save/load in progress");
            Require(N.Int(N.Field(loader, "_worldLoadState")) == N.Int(N.StaticField(LoadState, "ReadyToRun")) &&
                N.Alive(defaults) && N.Alive(settings) && N.Field(loader, "_defaultSettings") == defaults &&
                N.Field(loader, "_currentSettings") == settings, "world is not loaded");
            P common = N.Field(defaults, "\u0441ommonConfiguration");
            Require(N.Alive(common) && N.Int(N.Field(common, "currentSavesVersion")) == saveVersion,
                "unsupported native save version");
            P mission = N.Field(settings, "missionConfiguration");
            Require(N.Int(N.Field(mission, "type")) == 2 && N.Int(N.Field(mission, "faction")) == 0 &&
                !N.Bool(N.Field(mission, "onlyCutscene")), "expected human endless map");
            Require(N.Int(N.Field(mission, "missionId")) == selection.Map &&
                N.Int(N.Field(settings, "difficultyIndex")) == selection.Difficulty, "map or difficulty changed");
            P difficulty = N.Call(settings, "get_missionDifficultyConfiguration");
            P generator = N.Field(difficulty, "mapGenerator");
            Require(N.Alive(generator) && N.Int(N.Field(N.Field(generator, "data"), "seedOverride")) ==
                selection.Options.Seed, "seed override changed");
        }

        internal static NativeCapture Capture(Room room, LobbySelection expected, P world, ulong worldSequence,
            ulong nativeSequence, int saveVersion, P submitted, Func<bool> frozenJobBoundary, Func<bool> versionVerified,
            Action<int,P> actor=null)
        {
            Require(world != P.Zero && worldSequence != 0, "missing local world generation");
            Require(submitted != P.Zero, "missing start settings");
            Require(expected != null && expected.Kind == LobbyEntryKind.Map && !expected.Rejoin &&
                expected.MapContentHash != new string('0', 64) && saveVersion >= 0, "invalid bootstrap selection");
            expected.Validate();
            var selection = expected.Freeze();
            Require(selection.Options.Sandbox == null && selection.Options.EndlessHealth != EndlessHealthRule.NotApplicable,
                "expected human endless rules");
            Guard(room, selection, frozenJobBoundary, versionVerified);
            var contract = new Contract();
            Require(N.Static(World, "get_DefaultGameObjectInjectionWorld") == world, "wrong default world");
            using (var worldRoot = new N.Ref(world))
            {
                CheckWorld(worldRoot, world, nativeSequence);
                P manager = N.ExactObject(N.Call(world, "get_EntityManager"), N.Class(Manager));
                using (var managerRoot = new N.Ref(manager))
                {
                    Action checkOwner = () => {
                        CheckWorld(worldRoot, world, nativeSequence);
                        Require(managerRoot.Value == manager && N.ValueCall(manager, "get_World") == world, "wrong entity manager");
                    };
                    checkOwner();
                    N.ValueCall(manager, "CompleteAllJobs");
                    Guard(room, selection, frozenJobBoundary, versionVerified);
                    checkOwner();
                    int before = N.Int(N.ValueCall(manager, "get_Version"));
                    foreach (string marker in new[] { "GameRunningSingleton", "DefaultSettingsSingleton", "CurrentSettingsSingleton" })
                        Require(contract.Singleton.Count(manager, "Components.SingletonComponents." + marker) == 1,
                            "missing or duplicate " + marker);
                    P system = SystemInWorld(world, SystemType), loader = SystemInWorld(world, Loader);
                    P defaults = N.Field(loader, "_defaultSettings"), settings = N.Field(loader, "_currentSettings");
                    Require(settings == submitted, "foreign start settings");
                    Action checkSource = () => {
                        Guard(room, selection, frozenJobBoundary, versionVerified);
                        checkOwner();
                        Require(N.Int(N.ValueCall(manager, "get_Version")) == before &&
                            SystemInWorld(world, SystemType) == system && SystemInWorld(world, Loader) == loader,
                            "world changed during capture");
                        CheckLive(system, loader, defaults, settings, selection, saveVersion);
                    };
                    checkSource();
                    var result = new NativeCapture(worldSequence);
                    try
                    {
                        using (var pending = actor==null ? null : new PendingActors())
                        {
                            result.Collect(contract, manager, system, defaults, settings, selection, saveVersion, checkSource, pending);
                            checkSource();
                            if (pending!=null)
                            {
                                pending.Publish(result,manager,checkSource,actor);
                                checkSource();
                            }
                        }
                        return result;
                    }
                    catch { result.Dispose(); throw; }
                }
            }
        }

        unsafe void Collect(Contract contract, P manager, P system, P defaults, P settings,
            LobbySelection selection, int saveVersion, Action checkOwner, PendingActors pending)
        {
            P temp = N.ExactObject(N.StaticField("Unity.Collections.AllocatorManager", "Temp"), contract.TempClass);
            Require(N.Int(N.ValueCall(temp, "get_ToAllocator")) == N.Int(N.StaticField("Unity.Collections.Allocator", "Temp")),
                "invalid temporary allocator");
            using (var mapRoot = new N.Ref(N.EmptyBox(contract.MapClass)))
            using (var initial = new N.Ref(N.New(Save)))
            {
                P map = mapRoot.Value;
                int capacity = 1;
                try
                {
                    N.ValueCall(map, ".ctor", (P)(&capacity), N.Unbox(temp));
                    Require(N.Bool(N.ValueCall(map, "get_IsCreated")), "mapping allocation failed");
                    P data = initial.Value;
                    N.Call(system, "BuildMapping", N.Unbox(map), (P)(&data));
                    using (var built = new N.Ref(N.ExactObject(data, N.Class(Save))))
                    {
                        checkOwner();
                        P d = defaults, s = settings;
                        N.Call(system, "CollectSaveData", N.Unbox(map), (P)(&data), (P)(&d), (P)(&s));
                        Require(d == defaults && s == settings, "native settings replaced during capture");
                        container = new N.Ref(N.ExactObject(data, N.Class(Save)));
                    }
                    checkOwner();
                    ValidateData(selection, saveVersion);
                    ReadMapping(contract, manager, map, pending);
                }
                finally
                {
                    if (N.Bool(N.ValueCall(map, "get_IsCreated"))) N.ValueCall(map, "Dispose");
                }
            }
        }

        void SelectActors(HashSet<int> ids,string field,int limit)
        {
            P array=N.Field(SaveContainer,field);
            Require(array!=P.Zero,"missing loader array "+field);
            using(var data=new N.Ref(array))
            {
                int size=Size(data.Value,limit);
                for(int i=0;i<size;++i)
                {
                    P item=At(data.Value,i);
                    if(field=="citizens" && !N.Bool(N.Field(item,"isGhostCitizen")))continue;
                    int id=N.Int(N.Field(item,"referenceId"));
                    Require(id>0 && ids.Add(id),"invalid opening reference");
                }
            }
        }

        void ReadMapping(Contract contract, P manager, P map, PendingActors pending)
        {
            HashSet<int> wanted=null;
            if(pending!=null)
            {
                wanted=new HashSet<int>();
                SelectActors(wanted,"units",100000);
                SelectActors(wanted,"citizens",100000);
                SelectActors(wanted,"buildings",BuildingRecord.MaxBuildings);
                SelectActors(wanted,"farms",FarmFieldRecord.MaxFields);
            }
            int count = N.Int(N.ValueCall(map, "Count"));
            Require(count > 0 && count <= MaxReferences, "invalid mapping size");
            var ids = new HashSet<ulong>();
            P iterator = N.ExactObject(N.ValueCall(map, "GetEnumerator"), contract.IteratorClass);
            N.Ref root = null;
            try
            {
                root = new N.Ref(iterator);
                while (N.Bool(N.ValueCall(iterator, "MoveNext")))
                {
                    Require(references.Count < count, "more entities than reported");
                    P pair = N.ExactObject(N.ValueCall(iterator, "get_Current"), contract.PairClass);
                    P entity = N.ExactObject(N.ValueCall(pair, "get_Key"), contract.EntityClass);
                    ulong local = N.ReadUInt64(N.Field(entity, "m_RawData"));
                    Require(local != 0 && !references.ContainsKey(local) &&
                        N.Bool(N.ValueCall(manager, "Exists", N.Unbox(entity))), "invalid or duplicate local entity");
                    // KeyValue.Value is a ref return. Indexing by key gets a
                    // boxed EntityMappingRef copy without retaining a ref.
                    P mapping = N.ExactObject(N.ValueCall(map, "get_Item", N.Unbox(entity)), contract.MappingClass);
                    int reference = N.Int(N.Field(mapping, "referenceId"));
                    Require(reference > 0 && ids.Add((ulong)reference), "invalid or duplicate save reference");
                    references.Add(local, (ulong)reference);
                    if(wanted!=null && wanted.Remove(reference))pending.Keep(reference,entity);
                }
            }
            finally
            {
                try { N.ValueCall(iterator, "Dispose"); }
                finally { if (root != null) root.Dispose(); }
            }
            Require(wanted==null || wanted.Count==0,"missing opening entity");
            Require(references.Count == count && N.Int(N.ValueCall(map, "Count")) == count, "mapping changed during capture");
        }

        static int Size(P array, int limit)
        {
            int count = N.Int(N.Call(array, "get_Length"));
            Require(count >= 0 && count <= limit, "invalid capture array size");
            return count;
        }

        static unsafe P At(P array, int index)
        {
            return N.Call(array, "GetValueImpl", (P)(&index));
        }

        void ValidateData(LobbySelection selection, int version)
        {
            P save = SaveContainer;
            Require(N.Int(N.Field(save, "saveVersion")) == version &&
                N.Int(N.Field(save, "missionIndex")) == selection.Map &&
                N.Int(N.Field(save, "difficultyIndex")) == selection.Difficulty, "captured version, map or difficulty mismatch");
            // Match the receiving loader before walking actor lists or
            // encoding the map. A present zero-length array remains valid.
            foreach(string name in NativeSaveFacts.RequiredArrays)
                if(N.Field(save,name)==P.Zero)throw new InvalidDataException("Frozen host capture: missing loader array "+name);
            int seed = N.Int(N.Field(save, "mapSeed"));
            if (seed == 0 && selection.Options.Seed > 0)
            {
                // Preserve p103's override correction on the private snapshot
                // only when the live generator confirmed it and no seed was
                // written. A conflicting nonzero seed must never be hidden.
                N.PutInt(save, "mapSeed", selection.Options.Seed);
                seed = N.Int(N.Field(save, "mapSeed"));
            }
            P perks = N.Field(save, "activePerks");
            int[] active = new int[perks == P.Zero ? 0 : Size(perks, GameStartOptions.MaxPerks)];
            for (int i = 0; i < active.Length; ++i) active[i] = N.Int(At(perks, i));
            P rule = N.Field(save, "endlessOverrideSaveData");
            bool? growth = rule == P.Zero ? (bool?)null :
                N.Bool(N.Field(N.ExactObject(rule, N.Class(Growth)), "waveUnitsHealthIncrease"));
            selection.Options.ValidateObserved(seed, active, growth);

            P corpses = N.Field(save, "corpsesSaveData");
            Require(corpses!=P.Zero,"missing loader array corpsesSaveData");
            int count = Size(corpses, MaxReferences);
            var ids = new HashSet<ulong>();
            for (int i = 0; i < count; ++i)
            {
                int reference = N.Int(N.Field(At(corpses, i), "referenceId"));
                Require(reference > 0 && ids.Add((ulong)reference), "invalid or duplicate corpse reference");
            }
            CorpseReferences = new List<ulong>(ids).AsReadOnly();
        }
    }
}
