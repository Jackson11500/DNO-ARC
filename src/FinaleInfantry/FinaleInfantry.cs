using Components;
using Components.RawComponents;
using DnoCoop.Core;
using Systems.GameStateSystems;
using Unity.Entities;

namespace DnoCoop.GameAdapter
{
    // Mission6Update instantiates the configured enemy directly after victory.
    // Its InnerMissionEventObject is default-initialized. Unlike a regular
    // UnitSpawnUtility birth, this presentation actor has no fog component.
    internal static class FinaleInfantry
    {
        const int Mission6 = -1286678774;

        internal static bool Matches(SpawnRecord spawn, MissionActorState marker,
            int missionId, MissionOutcome outcome, int configuredObject)
        {
            return missionId == Mission6 && outcome == MissionOutcome.Won &&
                configuredObject > 0 && spawn.ObjectId == configuredObject &&
                spawn.Kind == ReplicaEntityKind.Infantry && !spawn.Citizen && !spawn.Male &&
                spawn.Parent == 0 && spawn.CrewCount == 0 && spawn.CrewOwner == 0 &&
                marker.Flags == 1 && marker.Main == 0 && marker.Additional == 0 &&
                (spawn.State.Flags & 4) == 0 && spawn.State.HideInFog == 0;
        }

        // Called only on the original missing-visibility branch of ValidateFaction.
        // The host checks the live entity. Creation checks the local prefab and
        // the marker received on the reliable spawn, before instantiation.
        internal static bool Allows(EntityManager manager, Entity prefab, Entity subject,
            SpawnRecord spawn, MissionProgressWorld progress)
        {
            if (progress == null || GameState.Settings == null ||
                GameState.Settings.missionConfiguration == null ||
                GameState.Settings.missionConfiguration.missionId != Mission6 ||
                !manager.HasComponent<Enemy>(subject) || manager.HasComponent<Citizen>(subject) ||
                manager.HasComponent<HideUnitInFog>(subject)) return false;

            var marker = subject == prefab ? spawn.Mission : MissionActorComponents.Capture(manager, subject);
            var defaults = GameState.DefaultSettings;
            // Same field path as InnerMissionEventSystem.EventSettings.
            if (defaults == null || defaults.сommonConfiguration == null) return false;
            var settings = defaults.сommonConfiguration.globalSettings;
            if (settings == null || settings.data == null || settings.data.innerMissionEventsSettings == null)
                return false;
            return Matches(spawn, marker, GameState.Settings.missionConfiguration.missionId,
                progress.CurrentOutcome, settings.data.innerMissionEventsSettings.mission6EnemyForSpawn);
        }
    }
}
