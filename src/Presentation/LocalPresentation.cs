using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Components;
using DnoCoop.Core;
using ScriptableObjectDefinitions;
using Systems;
using Systems.GameStateSystems;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;
using UnityEngine;
using Utility;

namespace DnoCoop.GameAdapter
{
    // Presentation only: never run replica visibility calculation or replay a unit order.
    public static class LocalPresentation
    {
        public static bool AllowNativeCommand(HashSet<string> existing, string name, bool armed)
        {
            if (existing.Contains(name)) return true;
            // Grid shortcuts emit a second UI-only event alongside the actual order.
            // UIBridge uses this event only to animate the pressed slot.
            if (name == "Components.RawComponents.UIComponents.UIBridgeCommandShowGridButtonPress") return true;
            // This only advances/resets the local hold-to-confirm UI timer. The actual
            // BuildingDestroyCommand is still captured, split into <=24 targets, and
            // committed by the host; never allow native destruction on a replica.
            if (name == "Components.RawComponents.UIComponents.UIBridgeCommandDisbandButtonHold") return true;
            // Host HUD owns native indicator rows. Guests resolve the replicated rows
            // in HudIndicatorsWorld.Consume before FilterInput, without native simulation.
            return !armed && (name == "Components.Commands.ClickUIIndicatorLeftCommand" ||
                              name == "Components.Commands.ClickUIIndicatorRightCommand");
        }

        static class FogBinding
        {
            internal static readonly MethodInfo Refresh = typeof(FogOfWarCalculationSystem).GetMethod(
                "RefreshFogOfWarRenderFeature", BindingFlags.Instance | BindingFlags.NonPublic);
            internal static FogOfWarCalculationSystem Last;
            internal static bool Pending = true;
            internal static bool Warned;
            internal static int RetryAt;
        }

        public static void VisibilityApplied()
        {
            // A new baseline can arrive in the same World; bind its uploaded buffers again.
            FogBinding.Pending = true;
        }

        public static bool FogUpdate(bool allowNative, FogOfWarCalculationSystem system)
        {
            if (allowNative) return true;
            if (system == null || !FogOfWarCalculationSystem.FogMapDynamic.IsCreated ||
                !FogOfWarCalculationSystem.FogMapStatic.IsCreated) return false;
            try
            {
                bool dirty = RenderFeatureUtilities.IsDirty<FogOfWarRenderFeature>();
                FogBinding.Pending |= dirty || !ReferenceEquals(FogBinding.Last, system);
                if (!FogBinding.Pending || (FogBinding.RetryAt != 0 && unchecked(Environment.TickCount - FogBinding.RetryAt) < 0)) return false;
                FogOfWarRenderFeature feature;
                if (!RenderFeatureUtilities.TryGetRenderFeature<FogOfWarRenderFeature>(out feature))
                {
                    FogBinding.RetryAt = unchecked(Environment.TickCount + 1000);
                    return false;
                }
                if (FogBinding.Refresh == null) throw new MissingMethodException("FogOfWarCalculationSystem.RefreshFogOfWarRenderFeature");
                FogBinding.Refresh.Invoke(system, null);
                FogBinding.Last = system;
                FogBinding.Pending = false;
                FogBinding.RetryAt = 0;
            }
            catch (Exception e)
            {
                FogBinding.Pending = true;
                FogBinding.RetryAt = unchecked(Environment.TickCount + 1000);
                if (!FogBinding.Warned) { FogBinding.Warned = true; Debug.LogWarning("[DnoCoop presentation] Fog renderer binding failed: " + e); }
            }
            return false;
        }

        static bool cursorWarned;
        public static int CursorKind(Operation operation)
        {
            if (operation == Operation.AttackMove) return 2;
            return operation == Operation.Move || operation == Operation.Patrol ? 1 : 0;
        }

        public static void ShowOrder(EntityManager manager, CommandEnvelope command)
        {
            int kind = CursorKind(command.Operation);
            if (kind == 0) return;
            try
            {
                var settings = GameState.Settings.globalSettings.data;
                int id = kind == 2 ? settings.attackGroundCursor : settings.moveGroundCursor;
                Entity prefab;
                if (!GameState.PrefabsMap.IsCreated || !GameState.PrefabsMap.TryGetValue(id, out prefab) ||
                    !manager.Exists(prefab) || !manager.HasComponent<GroundCursorData>(prefab) ||
                    !manager.HasComponent<Translation>(prefab)) return;
                // Same prefab/position operation as native UnitCommandSystem.DrawMoveToCursor.
                // Only local accepted input reaches this method; remote commands never do.
                Entity cursor = manager.Instantiate(prefab);
                manager.SetComponentData(cursor, new Translation { Value = new float3(command.X, 0f, command.Z) });
            }
            catch (Exception e)
            {
                // Feedback must not cancel a valid command or disconnect a peer.
                if (!cursorWarned) { cursorWarned = true; Debug.LogWarning("[DnoCoop presentation] Order cursor failed: " + e); }
            }
        }

        // Stable topological order: branch ties follow the game's serialized node order.
        // A malformed/cyclic graph falls back deterministically without hiding any maps.
        public static int[] OrderIds(int[] ids, int[][] next)
        {
            var remaining = new HashSet<int>(ids);
            var predecessors = ids.Distinct().ToDictionary(id => id, id => new HashSet<int>());
            for (int i = 0; i < ids.Length; i++)
                foreach (int child in next[i])
                    if (child != ids[i] && predecessors.ContainsKey(child)) predecessors[child].Add(ids[i]);
            var ordered = new List<int>();
            while (remaining.Count != 0)
            {
                int chosen = ids.First(id => remaining.Contains(id));
                foreach (int id in ids)
                    if (remaining.Contains(id) && !predecessors[id].Any(p => remaining.Contains(p))) { chosen = id; break; }
                remaining.Remove(chosen);
                ordered.Add(chosen);
            }
            return ordered.ToArray();
        }

        public static CooperativeMapEntry[] SortMaps(CooperativeMapEntry[] entries, CommonConfigurationDefinition common)
        {
            if (entries == null || common == null) return entries;
            var order = new List<int>();
            if (common.campaignMissionTree != null)
            {
                var nodes = common.campaignMissionTree.nodes.Where(n => n != null && n.config != null).ToArray();
                order.AddRange(OrderIds(nodes.Select(n => n.id).ToArray(), nodes.Select(n => n.nextMissionsLinks == null
                    ? new int[0] : n.nextMissionsLinks.Select(l => l.nextMission).ToArray()).ToArray()));
            }
            // Use only already-admitted DLC entries; no additional ownership/content loading.
            if (common.DLC1MissionTree != null && CampaignMenuExtension.DlcInstalled())
                order.AddRange(common.DLC1MissionTree.NodeMap.Values.OrderBy(n => n.missionOrder).Select(n => n.id));
            var ranks = new Dictionary<int, int>();
            foreach (int id in order) if (!ranks.ContainsKey(id)) ranks.Add(id, ranks.Count);
            return OrderEntries(entries, ranks);
        }

        public static CooperativeMapEntry[] OrderEntries(CooperativeMapEntry[] entries, Dictionary<int, int> ranks)
        {
            // Stable sort keeps unknown/custom maps and non-campaign modes in their old order.
            return entries.OrderBy(e => e.Mode == "Campaign" && ranks.ContainsKey(e.Id) ? ranks[e.Id] : Int32.MaxValue).ToArray();
        }

        public static IOrderedEnumerable<CooperativeMapEntry> KeepMapOrder(IEnumerable<CooperativeMapEntry> entries, Func<CooperativeMapEntry, bool> unused)
        {
            // Replaces the two lobby-only priority sorts, not the flags used by badges/buttons.
            return entries.OrderBy(e => 0);
        }
    }
}
