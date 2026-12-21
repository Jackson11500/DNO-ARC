using System;
using System.Collections.Generic;
using Components;
using Components.Commands;
using Components.Commands.ConstructionCommands;
using Components.Commands.SelectionCommands;
using Components.RawComponents;
using Components.RawComponents.UIComponents;
using Systems.GameStateSystems;
using Unity.Collections;
using Unity.Entities;

namespace DnoCoop.GameAdapter
{
    // Local input only. Actual placement continues through BuildRequest -> host Commit.
    public static class InputSupport
    {
        public static bool AllowNativeCommand(HashSet<string> existing, string name, bool armed)
        {
            if (existing.Contains(name)) return true;
            // Armed is the replica gate. Guests keep using HudIndicatorsWorld.Consume,
            // which resolves replicated IDs; never run their native indicator simulation.
            return !armed && (name == "Components.Commands.ClickUIIndicatorLeftCommand" ||
                              name == "Components.Commands.ClickUIIndicatorRightCommand");
        }

        // true = a rejected copy was handled; false = continue the existing Consume.
        public static unsafe bool PrepareCopy(EntityManager manager, Entity command, Action<string> notify, Action<object> audit)
        {
            if (!manager.HasComponent<UIBridgeCommandCopyBuildingForConstructionCommand>(command)) return false;
            if (!manager.HasComponent<CommandParameterData>(command) || !GameState.PrefabsMap.IsCreated)
                return Reject(notify, "建筑选择已变化，请重新选择后复制。");

            int originalId = manager.GetComponentData<CommandParameterData>(command).parameter;
            Entity selected = SelectedBuilding(manager, originalId);
            if (selected == Entity.Null)
                return Reject(notify, "建筑选择已变化，请重新选择后复制。");

            Entity prefab;
            if (!GameState.PrefabsMap.TryGetValue(originalId, out prefab) || !manager.Exists(prefab))
                return Reject(notify, "该建筑的建造配方不可用。");
            int recipe = originalId;
            if (manager.HasComponent<SectionBuilding>(prefab))
            {
                var section = manager.GetComponentData<SectionBuilding>(prefab);
                if (!section.Blob.IsCreated) return Reject(notify, "该城墙的建造配方不可用。");
                recipe = ((SectionBuildingData*)section.Blob.GetUnsafePtr())->skinI;
            }
            if (!IsShopRecipe(recipe) || !GameState.PrefabsMap.TryGetValue(recipe, out prefab) || !manager.Exists(prefab))
                return Reject(notify, "当前关卡不允许建造这种建筑。");

            // Match the normal shop selection: local preview now, cost/limits/placement
            // checked again by the unchanged authoritative construction adapter on click.
            var orientation = manager.GetComponentData<Orientation>(selected);
            manager.SetComponentData(command, new CommandParameterData { parameter = recipe });
            if (manager.HasComponent<Orientation>(command)) manager.SetComponentData(command, orientation);
            else manager.AddComponentData(command, orientation);
            manager.RemoveComponent<FreeConstructionSelectCommand>(command);
            manager.RemoveComponent<UIBridgeCommandCopyBuildingForConstructionCommand>(command);
            if (!manager.HasComponent<ConstructionSelectCommand>(command)) manager.AddComponent<ConstructionSelectCommand>(command);
            manager.CreateEntity(typeof(DeselectAllCommand), typeof(CommandDataTag));
            audit(new CopyAudit { action = "localCopyBuildingPreview", source = originalId, recipe = recipe,
                orientation = (byte)orientation.value, sharedCommand = false });
            return false;
        }

        static bool IsShopRecipe(int id)
        {
            if (GameState.CurrentBuildingsShop == null) return false;
            foreach (var category in GameState.CurrentBuildingsShop.Categories)
                foreach (var type in category.types)
                    if (type.buildingUniqueIds.Contains(id)) return true;
            return false;
        }

        static Entity SelectedBuilding(EntityManager manager, int objectId)
        {
            using (var query = manager.CreateEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Selected>(), ComponentType.ReadOnly<BuildingBase>(),
                    ComponentType.ReadOnly<ObjectId>(), ComponentType.ReadOnly<Orientation>() },
                None = new[] { ComponentType.ReadOnly<Enemy>(), ComponentType.ReadOnly<Dead>(),
                    ComponentType.ReadOnly<DelayedDestroy>(), ComponentType.ReadOnly<BuildingDestroyRequest>() }
            }))
            using (var entities = query.ToEntityArray(Allocator.TempJob))
            {
                foreach (var entity in entities)
                    if (manager.GetComponentData<ObjectId>(entity).value == objectId) return entity;
            }
            return Entity.Null;
        }

        static bool Reject(Action<string> notify, string message) { notify(message); return true; }

        public static byte SelectionOrientation(EntityManager manager, Entity command)
        {
            return manager.HasComponent<Orientation>(command) ? (byte)((byte)manager.GetComponentData<Orientation>(command).value % 4) : (byte)0;
        }

        public sealed class CopyAudit
        {
            public string action;
            public int source, recipe;
            public byte orientation;
            public bool sharedCommand;
        }
    }
}
