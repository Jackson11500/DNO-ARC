using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Components;
using Components.RawComponents.ResearchComponents;
using Components.SharedContainerSingletons;
using Components.Structs;
using DnoCoop.Core;
using Systems.ConstructionSystems;
using Systems.GameStateSystems;
using UI.New;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using Utility;
using Utility.EnumsStorage;
using Utility.NativeContainers;
using Utility.NativeContainers.UniformContainers;
using Utility.Uniform;

namespace DnoCoop.GameAdapter
{
    // Supplies the cooperative preview's geometry to the native cell jobs and
    // existing UI texture/material. Never creates a simulation preview entity.
    public sealed class NativeConstructionOverlay : IDisposable
    {
        const BindingFlags Members = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
        // Delay all fallible reflection binding until Draw's cosmetic-only try block.
        static class Bindings
        {
        internal static readonly Type fogType = Job("FillFogCellJob");
        internal static readonly Type allowedType = Job("FillAllowedCellJob");
        internal static readonly Type placementsType = Job("FillPlacementsCellJob");
        internal static readonly MethodInfo fogFactory = fogType.GetMethod("GetJob", BindingFlags.Public | BindingFlags.Static);
        internal static readonly MethodInfo allowedFactory = allowedType.GetMethod("GetJob", BindingFlags.Public | BindingFlags.Static);
        static readonly MethodInfo runFor = typeof(IJobForExtensions).GetMethods().Single(m => m.Name == "Run" && m.IsGenericMethodDefinition && m.GetParameters().Length == 2);
        internal static readonly MethodInfo runFog = runFor.MakeGenericMethod(fogType);
        internal static readonly MethodInfo runAllowed = runFor.MakeGenericMethod(allowedType);
        internal static readonly FieldInfo nativeSystem = Field(typeof(ConstructionCommandAdapter), "native");
        internal static readonly FieldInfo previewSpace = Field(typeof(ConstructionCommandAdapter), "space");
        internal static readonly FieldInfo previewGlobalSpace = Field(typeof(ConstructionCommandAdapter), "globalSpace");
        internal static readonly FieldInfo nativeRotations = Field(typeof(ConstructionSystem), "_rotationMap");
        internal static readonly FieldInfo textureField = Field(typeof(UIViewManager), "_overlayTextureMask");
        internal static readonly FieldInfo rendererField = Field(typeof(UIViewManager), "_buildOverlay");
        internal static readonly MethodInfo restoreOverlay = typeof(GameStateUpdateHandler).GetMethod("UpdateOverlay", Members);
        internal static readonly Type radiusListType = Field(typeof(UpdateRadiusJob), "_radiusAndOdds").FieldType;
        internal static readonly Type positionListType = Field(typeof(UpdateRadiusJob), "_positions").FieldType;
        internal static readonly MethodInfo updateRadius = typeof(UpdateRadiusJob).GetMethod("Schedule", BindingFlags.Public | BindingFlags.Static);
        internal static readonly MethodInfo fillRadiuses = typeof(FillRadiusesJob).GetMethod("Schedule", BindingFlags.Public | BindingFlags.Static);
        }
        public sealed class RefreshPolicy
        {
            int frame = -1;
            bool refreshed;
            double lastRefresh;
            public bool BeginFrame(int currentFrame) { if (frame == currentFrame) return false; frame = currentFrame; return true; }
            public bool NeedsRefresh(double now, bool changed) { return !refreshed || changed || now < lastRefresh || now - lastRefresh >= 0.12; }
            public void Commit(double now) { refreshed = true; lastRefresh = now; }
        }
        readonly EntityManager manager;
        readonly ConstructionSystem native;
        readonly UniformSpace space;
        readonly UniformSpace globalSpace;
        NativeUniformFlags<ConstructionCellType, ConstructionCellTypeConverter> flags;
        NativeArray<Color32> pixels;
        NativeArray<byte> radiuses;
        UIViewManager displayedView;
        bool disposed;
        readonly RefreshPolicy refresh = new RefreshPolicy();
        BuildRequest selectedRequest;
        int selectedObject;
        float3 selectedPosition;
        byte selectedOrientation;
        bool selectedAllowed;
        BuildPlacement? selectedFarm;
        BuildPlacement[] selectedFields = new BuildPlacement[0];
        SectionCell[] selectedRoute = new SectionCell[0];

        static Type Job(string name)
        {
            Type type = typeof(ConstructionSystem).GetNestedType(name, BindingFlags.NonPublic);
            if (type == null) throw new MissingMemberException("ConstructionSystem", name);
            return type;
        }
        static FieldInfo Field(Type type, string name)
        {
            FieldInfo field = type.GetField(name, Members);
            if (field == null) throw new MissingFieldException(type.FullName, name);
            return field;
        }
        static void Set(object job, string field, object value) { Field(job.GetType(), field).SetValue(job, value); }
        static object Mode(Type job, string mode) { return Enum.Parse(Field(job, "_modeType").FieldType, mode); }
        static object NativeListWithPreview(Type type, object value, int capacity)
        {
            // NativeList's unmanaged/ref metadata is not expressible by the pinned
            // C# 5 compiler. Reflection keeps the original native list/job contract.
            ConstructorInfo constructor = type.GetConstructors().Single(c => c.GetParameters().Length == 2 && c.GetParameters()[0].ParameterType == typeof(int));
            Type allocatorType = constructor.GetParameters()[1].ParameterType;
            object allocator = Allocator.TempJob;
            if (allocatorType != typeof(Allocator)) allocator = allocatorType.GetMethods(BindingFlags.Public | BindingFlags.Static)
                .Single(m => m.Name == "op_Implicit" && m.ReturnType == allocatorType && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType == typeof(Allocator))
                .Invoke(null, new object[] { allocator });
            object list = constructor.Invoke(new object[] { capacity, allocator });
            try {
                type.GetMethods().Single(m => m.Name == "Add" && m.GetParameters().Length == 1 &&
                    (m.GetParameters()[0].ParameterType == value.GetType() || m.GetParameters()[0].ParameterType == value.GetType().MakeByRefType()))
                    .Invoke(list, new object[] { value });
                return list;
            } catch { ((IDisposable)list).Dispose(); throw; }
        }
        static unsafe BuildingBaseData Building(EntityManager manager, Entity entity)
        { return *(BuildingBaseData*)manager.GetComponentData<BuildingBase>(entity).value.GetUnsafePtr(); }
        static unsafe SectionBuildingData Section(EntityManager manager, Entity entity)
        { return *(SectionBuildingData*)manager.GetComponentData<SectionBuilding>(entity).Blob.GetUnsafePtr(); }

        NativeConstructionOverlay(EntityManager manager, ConstructionCommandAdapter adapter)
        {
            this.manager = manager;
            native = (ConstructionSystem)Bindings.nativeSystem.GetValue(adapter);
            space = (UniformSpace)Bindings.previewSpace.GetValue(adapter);
            globalSpace = (UniformSpace)Bindings.previewGlobalSpace.GetValue(adapter);
            if (space.Length != GameState.OverlayPixelArray.Length || space.Length != GameState.RadiusCells.Length)
                throw new InvalidOperationException("Native construction overlay dimensions do not match the placement cache");
            try {
                flags = new NativeUniformFlags<ConstructionCellType, ConstructionCellTypeConverter>(space, Allocator.Persistent);
                pixels = new NativeArray<Color32>(space.Length, Allocator.Persistent);
                radiuses = new NativeArray<byte>(space.Length, Allocator.Persistent);
            } catch { Dispose(); throw; }
        }

        public static void Draw(ref NativeConstructionOverlay overlay, ref BuildRequest disabledRequest, EntityManager manager, ConstructionCommandAdapter adapter,
            BuildRequest request, BuildPlacement? farmRoot, List<BuildPlacement> farmFields,
            float3 position, byte orientation, SectionCell[] route)
        {
            if (request == null) { Release(ref overlay); disabledRequest = null; return; }
            if (System.Object.ReferenceEquals(disabledRequest, request)) return;
            try {
                if (!UIViewManager.Exist || !GameState.OverlayPixelArray.IsCreated || !GameState.RadiusCells.IsCreated) return;
                if (overlay == null) overlay = new NativeConstructionOverlay(manager, adapter);
                overlay.Update(adapter, request, farmRoot, farmFields, position, orientation, route);
            } catch (Exception error) {
                disabledRequest = request;
                Release(ref overlay);
                Debug.LogWarning("[DnoCoop native overlay] Disabled this preview's overlay: " + error);
            }
        }

        void Update(ConstructionCommandAdapter adapter, BuildRequest request, BuildPlacement? farmRoot,
            List<BuildPlacement> farmFields, float3 position, byte orientation, SectionCell[] route)
        {
            // OnGUI may call Draw several times in one frame. Native cell jobs and
            // texture upload run at most once, with dynamic fog/occupancy refreshed
            // every 120 ms; changed preview coordinates/rotation/route refresh now.
            if (!refresh.BeginFrame(Time.frameCount)) { Activate(UIViewManager.Instance, true); return; }
            double now = Time.realtimeSinceStartupAsDouble;
            bool changed = !SameInput(request, farmRoot, farmFields, position, orientation, route) || displayedView != UIViewManager.Instance;
            if (!refresh.NeedsRefresh(now, changed)) {
                if ((GameState.UpdateFlag & (GameStateUpdateFlag.Selection | GameStateUpdateFlag.Overlay)) != 0) Upload(UIViewManager.Instance, pixels, true);
                else Activate(UIViewManager.Instance, true);
                return;
            }
            Entity prefab;
            if (!GameState.PrefabsMap.TryGetValue(request.ObjectId, out prefab) || !manager.Exists(prefab)) return;
            manager.CompleteAllJobs();
            BuildingBaseData data = Building(manager, prefab);
            GlobalMap map = ComponentSystemBaseManagedComponentExtensions.GetSingleton<GlobalMapFriendlySingleton>(native).Container;
            bool fixedPlacement = map.HasPlacementForObjectId(request.ObjectId) || manager.HasComponent<SoulMine>(prefab);
            string mode = fixedPlacement ? "PlacementCells" : farmRoot.HasValue ? "Farm" :
                manager.HasComponent<SectionBuilding>(prefab) ? "Section" : manager.HasComponent<WallMerge>(prefab) ? "Tower" :
                data.HasPlacementRestriction ? "RestrictedPlacement" : "Single";
            flags.Clear();
            object fog = Bindings.fogFactory.Invoke(null, new object[] { native });
            Set(fog, "_space", space); Set(fog, "_globalSpace", globalSpace); Set(fog, "_cellFlags", flags); Set(fog, "_modeType", Mode(Bindings.fogType, mode));
            Bindings.runFog.Invoke(null, new object[] { fog, space.Length });
            if (fixedPlacement) FillPlacements(map, data, request.ObjectId);
            else if (farmRoot.HasValue) FillFarm(adapter, prefab, data, farmRoot.Value, farmFields, map);
            else {
                object allowed = Bindings.allowedFactory.Invoke(null, new object[] { native, data });
                Set(allowed, "_cellFlags", flags); Set(allowed, "_modeType", Mode(Bindings.allowedType, mode));
                if (mode == "Section") Set(allowed, "_sectionBuildingData", Section(manager, prefab));
                Bindings.runAllowed.Invoke(null, new object[] { allowed, space.Length });
            }
            if (mode == "Section" && route != null && route.Length > 0) {
                foreach (SectionCell cell in route) AddFootprint(new int4(cell.X, cell.Z, cell.X, cell.Z));
            } else {
                BuildingBaseData footprintData = farmRoot.HasValue ? Building(manager, adapter.FarmFieldPrefab(prefab)) : data;
                AddFootprint(Bounds(position.xz, orientation, footprintData));
            }
            // Native farm construction retains the root preview while fields are
            // placed, so any root work radius stays anchored at that root.
            float2 radiusCenter = farmRoot.HasValue ? new float2(farmRoot.Value.X, farmRoot.Value.Z) : position.xz;
            GenerateMask(prefab, data, radiusCenter, mode == "RestrictedPlacement" || fixedPlacement);
            Upload(UIViewManager.Instance, pixels, true);
            displayedView = UIViewManager.Instance;
            selectedRequest = request; selectedObject = request.ObjectId; selectedPosition = position; selectedOrientation = orientation;
            selectedAllowed = GameState.ConstructionAllowed; selectedFarm = farmRoot;
            selectedFields = farmFields.ToArray(); selectedRoute = route == null ? new SectionCell[0] : (SectionCell[])route.Clone();
            refresh.Commit(now);
        }

        bool SameInput(BuildRequest request, BuildPlacement? farmRoot, List<BuildPlacement> farmFields, float3 position, byte orientation, SectionCell[] route)
        {
            if (!System.Object.ReferenceEquals(request, selectedRequest) || request.ObjectId != selectedObject || math.any(position != selectedPosition) ||
                orientation != selectedOrientation || selectedAllowed != GameState.ConstructionAllowed || !farmRoot.Equals(selectedFarm) ||
                farmFields.Count != selectedFields.Length || (route == null ? 0 : route.Length) != selectedRoute.Length) return false;
            for (int i = 0; i < farmFields.Count; i++) if (!farmFields[i].Equals(selectedFields[i])) return false;
            for (int i = 0; i < selectedRoute.Length; i++) if (!route[i].Equals(selectedRoute[i])) return false;
            return true;
        }

        void FillPlacements(GlobalMap map, BuildingBaseData data, int objectId)
        {
            // Native GetJob reads _constructionEntity, which does not exist for a
            // cooperative preview. Supply the same immutable inputs directly.
            object job = Activator.CreateInstance(Bindings.placementsType);
            Set(job, "_space", space); Set(job, "_cellFlags", flags); Set(job, "_globalMap", map);
            Set(job, "_rotationMap", Bindings.nativeRotations.GetValue(native));
            Set(job, "_buildingWorldHalfSize", new float2(data.width, data.length) * map.CellSizeHalf);
            Set(job, "_buildingObjectId", objectId);
            Set(job, "_faction", GameState.Settings.missionConfiguration.faction);
            ((IJob)job).Execute();
        }

        int4 Bounds(float2 position, byte orientation, BuildingBaseData data)
        {
            if (orientation >= Constants.Rotations.Length) throw new InvalidOperationException("Native overlay orientation outside pinned schema");
            return space.WorldToLocalBound(float4x4.TRS(new float3(position.x, 0, position.y), Constants.Rotations[orientation], 1), data);
        }
        void AddFootprint(int4 bound)
        {
            var iterator = new UniformSpaceIterator(bound); int2 cell;
            while (iterator.Next(out cell)) if (space.IsInSpace(cell)) flags.Add(space.LocalToIndex(cell), ConstructionCellType.Construction);
        }

        void FillFarm(ConstructionCommandAdapter adapter, Entity prefab, BuildingBaseData data, BuildPlacement root, List<BuildPlacement> fields, GlobalMap map)
        {
            // Exact FillFarmAllowedCellJob footprint arithmetic, applied to the
            // pending local coordinates instead of spawning native farm entities.
            BuildingBaseData fieldData = Building(manager, adapter.FarmFieldPrefab(prefab));
            var bounds = new List<int4>();
            bounds.Add(Bounds(new float2(root.X, root.Z), root.Orientation, data));
            foreach (BuildPlacement field in fields) bounds.Add(Bounds(new float2(field.X, field.Z), field.Orientation, fieldData));
            foreach (int4 current in bounds) {
                int4 around = new int4(current.xy - fieldData.width, current.zw + fieldData.width);
                var iterator = new UniformSpaceIterator(around); int2 cell;
                while (iterator.Next(out cell)) if (space.IsInSpace(cell) && (!math.any(cell.x == around.xz) || !math.any(cell.y == around.yw))) {
                    int index = space.LocalToIndex(cell);
                    if (!flags.HasFlag(index, ConstructionCellType.InFog) && UtilityMethods.IsAllBitSet(map.FullCellMap[map.PlayableCellsIndexes[index]], GlobalMapCellFlags.Walkable) &&
                        (GameState.Settings.missionConfiguration.faction != ScriptableObjectDefinitions.MissionConfiguration.GameFaction.Undead || map.Cursed(map.PlayableCellsIndexes[index])))
                        flags.Add(index, ConstructionCellType.ConstructionAvailable);
                }
            }
            foreach (int4 current in bounds) {
                var iterator = new UniformSpaceIterator(current); int2 cell;
                while (iterator.Next(out cell)) if (space.IsInSpace(cell)) flags.Remove(space.LocalToIndex(cell), ConstructionCellType.ConstructionAvailable);
            }
        }

        unsafe void GenerateMask(Entity prefab, BuildingBaseData data, float2 position, bool restricted)
        {
            int radius = 0;
            RadiusHighlightFlag highlight = RadiusHighlightFlag.None;
            string queryField = null;
            bool hasRadius = false;
            {
                bool workRadius = manager.HasComponent<WorkRadius>(prefab);
                if (!workRadius) {
                    // Same branch/query priority as GameStateUpdateHandler.UpdateOverlay.
                    if (manager.HasComponent<FoodConsumingAffector>(prefab)) queryField = "_inConstructionAffectorFood";
                    else if (manager.HasComponent<MaxHousematesAffector>(prefab)) queryField = "_inConstructionAffectorHousemates";
                    else if (manager.HasComponent<ProduceSpeedAffector>(prefab)) queryField = "_inConstructionAffectorProduce";
                    else if (manager.HasComponent<HospitalBase>(prefab)) queryField = "_inConstructionAffectorHospital";
                    else if (manager.HasComponent<ArmyLimiterAffector>(prefab)) queryField = "_inConstructionAffectorArmyLimiter";
                    else if (manager.HasComponent<CursedGroundSpreader>(prefab)) queryField = "_inConstructionRadiusAffector";
                }
                hasRadius = workRadius || queryField != null;
                // Same component priority as FillRadiusesJob for the pending prefab.
                if (manager.HasComponent<CursedGroundSpreader>(prefab)) { radius = ((CursedGroundSpreaderData*)manager.GetComponentData<CursedGroundSpreader>(prefab).Value.GetUnsafePtr())->spreadRadius; highlight = RadiusHighlightFlag.WorkRadius; }
                else if (manager.HasComponent<WorkRadius>(prefab)) { radius = manager.GetComponentData<WorkRadius>(prefab).Value; highlight = RadiusHighlightFlag.WorkRadius; }
                else if (manager.HasComponent<FoodConsumingAffector>(prefab)) { radius = ResearchAffectUtility<ResearchFoodConsumingAffectData, FoodConsumingAffector, AffectorParametersFloat>.Get(native).GetData(prefab).radius; highlight = RadiusHighlightFlag.FoodConsume; }
                else if (manager.HasComponent<ProduceSpeedAffector>(prefab)) { radius = ((AffectorParametersFloat*)manager.GetComponentData<ProduceSpeedAffector>(prefab).AffectorParameters.GetUnsafePtr())->radius; highlight = RadiusHighlightFlag.ProduceSpeed; }
                else if (manager.HasComponent<MaxHousematesAffector>(prefab)) { radius = ((AffectorParametersInt*)manager.GetComponentData<MaxHousematesAffector>(prefab).AffectorParameters.GetUnsafePtr())->radius; highlight = RadiusHighlightFlag.MaxHousemates; }
                else if (manager.HasComponent<ArmyLimiterAffector>(prefab)) { radius = ((AffectorParametersFloat*)manager.GetComponentData<ArmyLimiterAffector>(prefab).AffectorParameters.GetUnsafePtr())->radius; highlight = RadiusHighlightFlag.ArmyLimiter; }
                else if (manager.HasComponent<HospitalBase>(prefab)) { radius = (int)math.ceil(((HospitalBaseData*)manager.GetComponentData<HospitalBase>(prefab).value.GetUnsafePtr())->healRadius); highlight = RadiusHighlightFlag.WorkRadius; }
                if (!manager.HasComponent<CursedGroundSpreader>(prefab)) {
                    highlight = RadiusHighlightFlag.None;
                    if (manager.HasComponent<ProduceSpeedAffector>(prefab)) highlight |= RadiusHighlightFlag.ProduceSpeed;
                    if (manager.HasComponent<MaxHousematesAffector>(prefab)) highlight |= RadiusHighlightFlag.MaxHousemates;
                    if (manager.HasComponent<ArmyLimiterAffector>(prefab)) highlight |= RadiusHighlightFlag.ArmyLimiter;
                    if (manager.HasComponent<FoodConsumingAffector>(prefab)) highlight |= RadiusHighlightFlag.FoodConsume;
                    if (workRadius || manager.HasComponent<HospitalBase>(prefab)) highlight |= RadiusHighlightFlag.WorkRadius;
                }
            }
            var oldFlags = GameState.ConstructionOverlayCellType;
            var oldPixels = GameState.OverlayPixelArray;
            var oldRadiuses = GameState.RadiusCells;
            bool spreader = queryField == "_inConstructionRadiusAffector";
            try {
                GameState.ConstructionOverlayCellType = flags;
                GameState.OverlayPixelArray = pixels;
                GameState.RadiusCells = radiuses;
                if (hasRadius) {
                    var handler = native.World.GetExistingSystem<GameStateUpdateHandler>();
                    EntityQuery query = default(EntityQuery);
                    int count = 0;
                    if (queryField != null) {
                        if (handler == null) throw new InvalidOperationException("Native overlay state handler unavailable");
                        query = (EntityQuery)Field(typeof(GameStateUpdateHandler), queryField).GetValue(handler);
                        count = query.CalculateEntityCountWithoutFiltering();
                    }
                    bool odd = UtilityMethods.GetIsOddBuildingAndModifyRadius(data.width, data.length, ref radius);
                    object sizes = NativeListWithPreview(Bindings.radiusListType, new int3(radius, odd ? 1 : 0, (int)highlight), count + 1);
                    try {
                        object positions = NativeListWithPreview(Bindings.positionListType, position, count + 1);
                        try {
                            if (count > 0) {
                                object sizeWriter = Bindings.radiusListType.GetMethod("AsParallelWriter").Invoke(sizes, null);
                                object positionWriter = Bindings.positionListType.GetMethod("AsParallelWriter").Invoke(positions, null);
                                ((JobHandle)Bindings.fillRadiuses.Invoke(null, new object[] { handler, query, default(JobHandle), sizeWriter, positionWriter })).Complete();
                            }
                            ((JobHandle)Bindings.updateRadius.Invoke(null, new object[] { sizes, positions, default(JobHandle), true })).Complete();
                        }
                        finally { ((IDisposable)positions).Dispose(); }
                    } finally { ((IDisposable)sizes).Dispose(); }
                }
                GenerateConstructionOverlayMaskJob.Schedule(!restricted, GameState.ConstructionAllowed, spreader, hasRadius, spreader, default(JobHandle)).Complete();
            } finally {
                GameState.ConstructionOverlayCellType = oldFlags;
                GameState.OverlayPixelArray = oldPixels;
                GameState.RadiusCells = oldRadiuses;
            }
        }

        static void Upload(UIViewManager view, NativeArray<Color32> source, bool active)
        {
            if (view == null) return;
            var texture = (Texture2D)Bindings.textureField.GetValue(view);
            var renderer = (MeshRenderer)Bindings.rendererField.GetValue(view);
            if (texture == null || renderer == null) return;
            if (active) { texture.LoadRawTextureData(source); texture.Apply(); }
            renderer.gameObject.SetActive(active);
        }

        static void Activate(UIViewManager view, bool active)
        {
            if (view == null) return;
            var renderer = (MeshRenderer)Bindings.rendererField.GetValue(view);
            if (renderer != null && renderer.gameObject.activeSelf != active) renderer.gameObject.SetActive(active);
        }

        public static void Release(ref NativeConstructionOverlay overlay)
        {
            NativeConstructionOverlay current = overlay;
            overlay = null;
            if (current != null) try { current.Dispose(); } catch (Exception error) { Debug.LogWarning("[DnoCoop native overlay cleanup] " + error); }
        }
        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            try {
                if (displayedView != null && UIViewManager.Instance == displayedView && native.World.IsCreated) {
                    var state = native.World.GetExistingSystem<GameStateUpdateHandler>();
                    if (state != null && GameState.OverlayPixelArray.IsCreated) {
                        manager.CompleteAllJobs();
                        Bindings.restoreOverlay.Invoke(state, null);
                        Upload(displayedView, GameState.OverlayPixelArray, GameState.CommonState.overlayIsActive);
                    }
                }
            } finally {
                try { if (flags.IsCreated) flags.Dispose(); }
                finally {
                    try { if (pixels.IsCreated) pixels.Dispose(); }
                    finally { if (radiuses.IsCreated) radiuses.Dispose(); }
                }
            }
        }
    }
}
