using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;

namespace DnoCoop.Il2Cpp
{
    // Plain managed values for the transfer layer. This directory has no
    // native handles, raw ECS entity bits or ability to load a save.
    public sealed class NativeSaveFacts
    {
        // Shared minimum loader contract. A missing list and a present
        // empty list are not interchangeable during map generation.
        internal static readonly IReadOnlyList<string> RequiredArrays=Array.AsReadOnly(new[]{
            "biomMapFriendly", "biomMapEnemy", "diseases", "fogMapStatic", "buildingQueue", "buildings",
            "units", "citizens", "farms", "treeSaveData", "berryBushSaveData", "resourcesSourcesSaveData",
            "corpsesSaveData", "armyTrainingSaveData", "unitQueueCommands", "workersPrioritySaveData",
            "navigations", "waveHolderSaveData"
        });

        public sealed class FarmPose
        {
            public readonly int Parent;
            public readonly float X,Z;
            public FarmPose(int parent,float x,float z)
            {
                if(parent<=0 || float.IsNaN(x) || float.IsNaN(z) || Math.Abs(x)>10000 || Math.Abs(z)>10000)
                    throw new InvalidDataException("Invalid farm field");
                Parent=parent;X=x;Z=z;
            }

            internal bool Same(FarmPose other)
            {
                return other!=null && Parent==other.Parent && X==other.X && Z==other.Z;
            }
        }

        public struct Entity
        {
            public readonly int ReferenceId;
            public readonly string Kind;
            public readonly int? ObjectId;
            public readonly bool? IsEnemy;
            public readonly int? SquadMask;
            public readonly bool? IsGhostCitizen;
            public readonly int? RootUnitId;
            public readonly FarmPose Field;

            public Entity(int referenceId, string kind, int? objectId, bool? isEnemy = null,
                int? squadMask = null, bool? isGhostCitizen = null, int? rootUnitId = null, FarmPose field = null)
            {
                ReferenceId = referenceId;
                Kind = kind;
                ObjectId = objectId;
                IsEnemy = isEnemy;
                SquadMask = squadMask;
                IsGhostCitizen = isGhostCitizen;
                RootUnitId = rootUnitId;
                Field = field;
            }

            internal bool Same(Entity other)
            {
                return ReferenceId == other.ReferenceId && Kind == other.Kind && ObjectId == other.ObjectId &&
                    IsEnemy == other.IsEnemy && SquadMask == other.SquadMask &&
                    IsGhostCitizen == other.IsGhostCitizen && RootUnitId == other.RootUnitId && (Field==null?other.Field==null:Field.Same(other.Field));
            }
        }

        public readonly int SaveVersion, Map, Difficulty, Seed, FogCells;
        public readonly bool? Growth;
        public readonly IReadOnlyList<int> Perks, PickupPrefabs;
        public readonly IReadOnlyDictionary<int, Entity> References;
        public int PickableCount { get { return PickupPrefabs.Count; } }

        public NativeSaveFacts(int saveVersion, int map, int difficulty, int seed, int fogCells, bool? growth,
            IEnumerable<int> perks, IEnumerable<int> pickupPrefabs, IEnumerable<Entity> references)
        {
            if (saveVersion < 0 || difficulty < 0 || difficulty > 255 || fogCells < 1 || fogCells > 4194304)
                throw new InvalidDataException("Invalid native save version, difficulty or fog size");
            if (references == null) throw new ArgumentNullException("references");
            SaveVersion = saveVersion;
            Map = map;
            Difficulty = difficulty;
            Seed = seed;
            FogCells = fogCells;
            Growth = growth;
            Perks = Copy(perks, 128);
            PickupPrefabs = Copy(pickupPrefabs, 100000);
            var ids = new Dictionary<int, Entity>();
            foreach (var entity in references)
            {
                if (ids.Count >= 500000 || entity.ReferenceId <= 0 || string.IsNullOrEmpty(entity.Kind) ||
                    (entity.Kind=="farms")!=(entity.Field!=null) ||
                    (entity.Field!=null && entity.ObjectId.GetValueOrDefault()<=0) || ids.ContainsKey(entity.ReferenceId))
                    throw new InvalidDataException("Invalid or duplicate native entity reference");
                ids.Add(entity.ReferenceId, entity);
            }
            if (ids.Count == 0) throw new InvalidDataException("Missing saved entities");
            References = new ReadOnlyDictionary<int, Entity>(ids);
        }

        static IReadOnlyList<int> Copy(IEnumerable<int> source, int limit)
        {
            if (source == null) throw new ArgumentNullException("source");
            var result = new List<int>();
            foreach (int value in source)
            {
                if (result.Count >= limit) throw new InvalidDataException("Native save directory too large");
                result.Add(value);
            }
            return result.AsReadOnly();
        }

        internal bool Same(NativeSaveFacts other)
        {
            if (other == null || other.SaveVersion != SaveVersion || other.Map != Map ||
                other.Difficulty != Difficulty || other.Seed != Seed || other.FogCells != FogCells ||
                other.Growth != Growth || other.Perks.Count != Perks.Count ||
                other.PickableCount != PickableCount || other.References.Count != References.Count) return false;
            for (int i=0; i<Perks.Count; ++i) if (Perks[i]!=other.Perks[i]) return false;
            for (int i=0; i<PickableCount; ++i) if (PickupPrefabs[i]!=other.PickupPrefabs[i]) return false;
            foreach (var pair in References)
            {
                Entity item;
                if (!other.References.TryGetValue(pair.Key,out item) || !pair.Value.Same(item)) return false;
            }
            return true;
        }
    }
}
