using System;
using System.Collections.Generic;
using System.Linq;
using Components;
using Components.Commands;
using Components.Commands.UnitCommands;
using Components.DirectUnitControl;
using Components.RawComponents;
using Components.RawComponents.CastSkillsComponents;
using Components.RawComponents.FightComponents;
using Components.RawComponents.ResearchComponents;
using Components.SharedContainerSingletons;
using Components.Structs;
using Components.Skills;
using DnoCoop.Core;
using Systems.FightSystems;
using Systems.GameStateSystems;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;
using Utility;
using Utility.EnumsStorage;
using Utility.NativeContainers;

namespace DnoCoop.GameAdapter
{
    // Native AttackPointTrackSystem's command registration, with explicit network
    // identities instead of the host's Selected query and mouse-derived UnitAreaMap.
    // Projectile creation, cooldown ticks and damage remain in the original systems.
    public static unsafe class GroundAttack
    {
        public const int OperationId = 30;
        public static bool AllowAction(int action) { return action >= 0 && action <= 4; }

        public static bool Capture(EntityManager manager, Dictionary<Entity, ulong> ids,
            Entity input, uint epoch, ref ulong sequence, List<CommandEnvelope> requests,
            Action<string> notify, Action<object> audit)
        {
            if (!manager.HasComponent<UnitAttackPointCommand>(input)) return false;
            if (manager.HasComponent<CommandViewUpdateTag>(input)) return true;
            if (!manager.HasComponent<CommandGroundPositionData>(input))
            { notify("攻击地点已失效，请重新选择地面位置。"); return true; }
            var point = manager.GetComponentData<CommandGroundPositionData>(input).value;
            if (!ValidPoint(point.x, point.y))
            { notify("攻击地点超出地图范围。"); return true; }
            var selected = new HashSet<Entity>();
            using (var query = manager.CreateEntityQuery(ComponentType.ReadOnly<Selected>(), ComponentType.ReadOnly<UnitBase>()))
            using (var entities = query.ToEntityArray(Allocator.TempJob))
                for (int i = 0; i < entities.Length; i++) selected.Add(entities[i]);
            using (var query = manager.CreateEntityQuery(ComponentType.ReadOnly<Selected>(), ComponentType.ReadOnly<TowerPlaceReference>(), ComponentType.ReadOnly<TowerPlace>()))
            using (var towers = query.ToEntityArray(Allocator.TempJob))
                for (int i = 0; i < towers.Length; i++)
                {
                    Entity tower = towers[i];
                    if (manager.HasComponent<InConstruction>(tower) || manager.HasComponent<BuildingDestroyRequest>(tower)) continue;
                    Entity holder = manager.GetComponentData<TowerPlaceReference>(tower).Value;
                    if (!manager.Exists(holder) || !manager.HasComponent<PlaceElement>(holder))
                    { notify("城墙驻军尚未同步完成，请稍后重试。"); return true; }
                    var places = manager.GetBuffer<PlaceElement>(holder, true);
                    for (int j = 0; j < places.Length; j++) if (places[j].Unit != Entity.Null) selected.Add(places[j].Unit);
                }
            var targets = new List<ulong>();
            foreach (Entity unit in selected)
            {
                if (!manager.Exists(unit) || !manager.HasComponent<SiegeUnit>(unit) ||
                    manager.HasComponent<Enemy>(unit) || manager.HasComponent<Dead>(unit) ||
                    manager.HasComponent<DelayedDestroy>(unit)) continue;
                ulong id;
                if (!ids.TryGetValue(unit, out id))
                { notify("所选投石车尚未完成同步，请稍后重试。"); return true; }
                targets.Add(id);
            }
            if (targets.Count == 0) { notify("请先选择投石车或驻有投石车的城墙。"); return true; }
            targets.Sort();
            for (int i = 0; i < targets.Count; i += 96)
            {
                // Native attack-point is immediate even when shift is held: there
                // is no native UnitQueueCommandType for attack-point.
                var command = new CommandEnvelope { Epoch = epoch, Sequence = ++sequence,
                    Operation = (Operation)OperationId, Targets = targets.Skip(i).Take(96).ToArray(),
                    X = point.x, Z = point.y, Mode = CommandMode.Replace };
                Protocol.ValidateCommand(command); requests.Add(command);
                audit(new Dictionary<string, object> { { "action", "groundAttackInputFrozen" }, { "command", command } });
            }
            // Same native cursor prefab as the existing attack-move feedback.
            LocalPresentation.ShowOrder(manager, new CommandEnvelope { Operation = Operation.AttackMove, X = point.x, Z = point.y });
            return true;
        }

        public static bool ValidPoint(float x, float z)
        { return !float.IsNaN(x) && !float.IsInfinity(x) && !float.IsNaN(z) && !float.IsInfinity(z) && Math.Abs(x) <= 10000 && Math.Abs(z) <= 10000; }

        sealed class Plan
        {
            public Entity Unit;
            public bool OnTower, WithMove, Accepted;
            public float2 MovePoint;
        }

        public static CommandResult Commit(UnitCommandSystem native, Func<ulong, Entity> resolve,
            Func<Entity, bool> validUnit, Action<Entity> cancelPickup,
            Action<Entity, UnitFightStates> setState, CommandEnvelope command)
        {
            Protocol.ValidateCommand(command);
            if ((int)command.Operation != OperationId) throw new ArgumentException("Ground attack operation required");
            var manager = native.EntityManager;
            manager.CompleteAllJobs();
            var map = ComponentSystemBaseManagedComponentExtensions.GetSingleton<GlobalMapFriendlySingleton>(native).Container;
            var target = new float2(command.X, command.Z);
            // The wire budget is broader than some maps. Never index native maps
            // with a request outside their actual playable coordinate grid.
            if (map.GetPlayableMapRealCellIndex(target) < 0) return Result(ResultCode.InvalidPosition, 0);
            var research = ResearchAffectUtility<ResearchUnitAffectData, UnitBase, UnitBaseData>.Get(native);
            var towerResearch = ResearchAffectUtility<ResearchTowerData, TowerPlace, TowerUnitModify>.Get(native);
            var plans = new List<Plan>();
            foreach (ulong id in command.Targets)
            {
                Entity unit = resolve(id);
                if (!validUnit(unit) || !manager.HasComponent<SiegeUnit>(unit) ||
                    !manager.HasComponent<UnitSizeBase>(unit) || !manager.HasComponent<AttackCooldown>(unit))
                    return Result(ResultCode.InvalidTarget, 0);
                if (manager.HasComponent<UnitDirectControlState>(unit) || manager.HasComponent<ToInside>(unit) ||
                    manager.HasComponent<UndeadCitizen>(unit) || manager.HasComponent<CocoonSkillData>(unit) ||
                    default(UnitFightState.Resolver).StateSwitchInProgress(manager.GetComponentData<UnitFightState>(unit)))
                    return Result(ResultCode.UnsupportedState, 0);
                var plan = new Plan { Unit = unit, OnTower = manager.HasComponent<UnitOnTower>(unit) };
                var size = manager.GetComponentData<UnitSizeBase>(unit).value;
                float radius = ((UnitSizeBaseData*)size.GetUnsafePtr())->radius;
                var data = research.GetData(unit);
                if (plan.OnTower)
                {
                    var slot = manager.GetComponentData<UnitOnTower>(unit);
                    Entity holder = slot.PlacesHolder;
                    if (!manager.Exists(holder) || !manager.HasComponent<PlaceElement>(holder) ||
                        !manager.HasComponent<PlaceTowerReference>(holder) || !manager.HasComponent<PlaceElementsMetadata>(holder))
                        return Result(ResultCode.StaleOrder, 0);
                    Entity tower = manager.GetComponentData<PlaceTowerReference>(holder).Value;
                    if (!ValidTower(manager, tower) || manager.GetComponentData<TowerPlaceReference>(tower).Value != holder)
                        return Result(ResultCode.StaleOrder, 0);
                    var places = manager.GetBuffer<PlaceElement>(holder, true);
                    if (slot.PositionIndex < 0 || slot.PositionIndex >= places.Length || places[slot.PositionIndex].Unit != unit)
                        return Result(ResultCode.StaleOrder, 0);
                    var range = new UnitAttackUtility(radius, 0f, places[slot.PositionIndex].Place.xz, data);
                    plan.Accepted = range.IsInAttackRange(target, manager.GetComponentData<TowerPlace>(tower),
                        manager.GetComponentData<PlaceElementsMetadata>(holder), towerResearch.GetData(tower).range);
                }
                else
                {
                    if (manager.HasComponent<IsInside>(unit)) return Result(ResultCode.UnsupportedState, 0);
                    var range = new UnitAttackUtility(radius, 0f, manager.GetComponentData<Translation>(unit).Value.xz, data);
                    bool trackMove;
                    plan.Accepted = range.IsInAttackRange(target, out trackMove);
                    // The original public utility derives the move point from this
                    // request and the authoritative map, without host UI globals.
                    if (!plan.Accepted && trackMove)
                        plan.Accepted = range.IsAttackAvailable(target, map, out plan.MovePoint, out plan.WithMove);
                }
                plans.Add(plan);
            }
            int applied = 0;
            var navigation = Navigation.Initialize(native); navigation.Update(native);
            foreach (var plan in plans)
            {
                if (!plan.Accepted) continue;
                Entity unit = plan.Unit; cancelPickup(unit);
                if (!plan.OnTower)
                {
                    Navigation.AgentTarget navTarget; Navigation.AgentStatus navStatus;
                    if (plan.WithMove) navigation.ForceRequest(plan.MovePoint, out navTarget, out navStatus);
                    else navigation.ForceStop(out navTarget, out navStatus);
                    manager.SetComponentData(unit, navTarget); manager.SetComponentData(unit, navStatus);
                    if (plan.WithMove)
                        manager.SetComponentData(unit, AttackCooldown.NonShootCooldown(manager.GetComponentData<AttackCooldown>(unit).value, target));
                }
                if (manager.HasComponent<UnitToTower>(unit)) manager.RemoveComponent<UnitToTower>(unit);
                var current = manager.GetComponentData<UnitFightState>(unit).GetCurrentState(null);
                var removed = UnitFightStates.InCast | UnitFightStates.InFight | UnitFightStates.InPatrol |
                    UnitFightStates.InDefend | UnitFightStates.InForceMove | UnitFightStates.InForceCast |
                    UnitFightStates.InForceAttack | UnitFightStates.InAttackInMove | UnitFightStates.WithCastTarget |
                    UnitFightStates.WithFightTarget | UnitFightStates.WithCommandQueue;
                setState(unit, (current & ~removed) | UnitFightStates.InAttackPoint);
                var attack = new InAttackPoint(target);
                if (manager.HasComponent<InAttackPoint>(unit)) manager.SetComponentData(unit, attack);
                else manager.AddComponentData(unit, attack);
                applied++;
            }
            if (applied > 0)
            {
                GameStateUpdateTasksUtility.UpdateGameState(manager, GameStateUpdateTaskType.Units);
                if (plans.Any(p => p.OnTower && p.Accepted))
                    GameStateUpdateTasksUtility.UpdateGameState(manager, GameStateUpdateTaskType.Buildings);
            }
            return Result(applied == 0 ? ResultCode.InvalidPosition : applied == plans.Count ? ResultCode.Committed : ResultCode.Partial, applied);
        }

        static bool ValidTower(EntityManager m, Entity tower)
        {
            return m.Exists(tower) && m.HasComponent<TowerPlace>(tower) && m.HasComponent<TowerPlaceReference>(tower) &&
                m.HasComponent<BuildingBase>(tower) && m.HasComponent<Health>(tower) && m.GetComponentData<Health>(tower).currentHealth > 0 &&
                !m.HasComponent<Enemy>(tower) && !m.HasComponent<Dead>(tower) && !m.HasComponent<Disabled>(tower) &&
                !m.HasComponent<DelayedDestroy>(tower) && !m.HasComponent<InConstruction>(tower) &&
                !m.HasComponent<BuildingDestroyRequest>(tower) && !m.HasComponent<UnitDirectControlState>(tower);
        }
        static CommandResult Result(ResultCode code, int applied) { return new CommandResult { Code = code, Applied = applied }; }
    }
}
