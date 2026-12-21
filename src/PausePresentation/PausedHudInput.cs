using System;
using System.Collections.Generic;
using Components;
using Components.Commands;
using Components.Commands.SelectionCommands;
using Components.RawComponents;
using Systems.GameStateSystems;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;
using Utility.EnumsStorage;

namespace DnoCoop.GameAdapter
{
    // Only the two city-status row clicks are handled here. UIIndicatorsSystem
    // also updates cooldowns, indicator requests and win/loss cleanup, so it must
    // remain frozen. Guests continue using HudIndicatorsWorld's existing snapshot.
    public static unsafe class PausedHudInput
    {
        public static bool HostFallback(bool consumed, bool authority, bool movie)
        { return !consumed && authority && !movie; }

        public static int Index(int current, int count)
        { return count <= 0 ? -1 : current < 0 || current >= count ? 0 : current; }

        public static bool Consume(bool consumed, EntityManager manager, bool authority,
            bool movie, Entity command, Action<object> log)
        {
            if (!HostFallback(consumed, authority, movie)) return consumed;
            bool left = manager.HasComponent<ClickUIIndicatorLeftCommand>(command);
            bool right = manager.HasComponent<ClickUIIndicatorRightCommand>(command);
            if (!left && !right) return false;
            if (!manager.HasComponent<CommandParameterData>(command)) return true;
            using (var query = manager.CreateEntityQuery(ComponentType.ReadOnly<UiIndicatorsBufferSingleton>()))
            {
                if (query.CalculateEntityCount() != 1) return true;
                var rows = manager.GetBuffer<UiIndicatorsBufferSingleton>(query.GetSingletonEntity());
                int rowIndex = manager.GetComponentData<CommandParameterData>(command).parameter;
                if (rowIndex < 0 || rowIndex >= rows.Length) return true;
                var row = rows[rowIndex];
                if (right)
                {
                    row.visible = false; rows[rowIndex] = row;
                    GameStateUpdateTasksUtility.UpdateGameState(manager, GameStateUpdateTaskType.Indicators);
                    return true;
                }
                bool referenced = row.IsReferencedIndicator;
                int count = row.InnerEventsCount();
                int index = Index(row.lastClickedIndex, count);
                if (index < 0) return true;
                // Use the native cursor for normal and paused clicks alike, so
                // resuming never replays the click or restarts the cycling order.
                row.lastClickedIndex = index + 1; rows[rowIndex] = row;
                Entity target = referenced ? Reference(ref row, index) : Entity.Null;
                float3 position;
                if (referenced)
                {
                    if (!manager.Exists(target) || !manager.HasComponent<Translation>(target)) return true;
                    var value = manager.GetComponentData<Translation>(target).Value;
                    position = new float3(value.x, 0f, value.z);
                }
                else
                {
                    var value = Position(ref row, index); position = new float3(value.x, 0f, value.y);
                }
                if (!math.all(math.isfinite(position))) return true;
                if (target != Entity.Null && manager.HasComponent<BuildingBase>(target) &&
                    manager.HasComponent<Selectable>(target) && !manager.HasComponent<Dead>(target) &&
                    !manager.HasComponent<DelayedDestroy>(target) && !manager.HasComponent<BuildingDestroyRequest>(target))
                {
                    var select = manager.CreateEntity(typeof(SelectFromOtherSystemCommand));
                    manager.SetComponentData(select, new SelectFromOtherSystemCommand(target));
                }
                var camera = manager.CreateEntity(typeof(CameraInstantMoveToPositionCommandData));
                manager.SetComponentData(camera, new CameraInstantMoveToPositionCommandData { position = position });
                log(new Dictionary<string, object> { { "action", "authorityCityHudFocus" },
                    { "type", row.uiIndicatorType.ToString() }, { "row", rowIndex },
                    { "position", new[] { position.x, position.z } }, { "sharedCommand", false } });
                return true;
            }
        }

        // C# 5 cannot name fields whose UnsafeList<T> has an unmanaged constraint.
        // The patch binds these two narrow reads to the same get_Item calls used
        // by the existing HudIndicatorsWorld capture, without layout assumptions.
        static Entity Reference(ref UiIndicatorsBufferSingleton row, int index) { throw new NotSupportedException("Native row binding missing"); }
        static float2 Position(ref UiIndicatorsBufferSingleton row, int index) { throw new NotSupportedException("Native row binding missing"); }
    }
}
