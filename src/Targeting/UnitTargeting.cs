using System;
using System.Collections.Generic;
using Components;
using Components.Commands;
using Components.Commands.UnitCommands;
using Components.RawComponents;
using Components.SharedContainerSingletons;
using DnoCoop.Core;
using Systems.FightSystems;
using Unity.Collections;
using Unity.Entities;
using Utility.EnumsStorage;

namespace DnoCoop.GameAdapter
{
    public static class UnitTargeting
    {
        // UIInputHandler has already resolved the user's key bindings and the
        // current button. 0/1 are explicit desired states, not filter values.
        public static Operation Priority(int parameter)
        {
            if (parameter == (int)UnitStateCommandType.Defend) return Operation.Defend;
            if (parameter == (int)UnitStateCommandType.DefendPriority) return Operation.DefendPriority;
            return 0;
        }

        static bool Friendly(EntityManager manager, Entity unit)
        {
            return manager.Exists(unit) && !manager.HasComponent<Enemy>(unit) &&
                !manager.HasComponent<Dead>(unit) && !manager.HasComponent<DelayedDestroy>(unit) &&
                !manager.HasComponent<Disabled>(unit) && !manager.HasComponent<BuildingDestroyRequest>(unit);
        }

        public static bool CaptureDefense(EntityManager manager, Dictionary<Entity, ulong> ids,
            Entity input, uint epoch, ref ulong sequence, List<CommandEnvelope> requests,
            Action<string> notify, Action<object> audit)
        {
            if (!manager.HasComponent<UnitSwitchStateCommand>(input) ||
                !manager.HasComponent<CommandParameterData>(input) ||
                manager.HasComponent<CommandViewUpdateTag>(input)) return false;
            Operation operation = Priority(manager.GetComponentData<CommandParameterData>(input).parameter);
            if (operation == 0) return false; // Stop and Hold have their own capture and queue rules.

            var selection = new HashSet<Entity>();
            bool pending = false;
            using (var query = manager.CreateEntityQuery(ComponentType.ReadOnly<Selected>(), ComponentType.ReadOnly<UnitSearchFilterState>()))
            using (var units = query.ToEntityArray(Allocator.TempJob))
                for (int i = 0; i < units.Length; i++) selection.Add(units[i]);
            using (var query = manager.CreateEntityQuery(ComponentType.ReadOnly<Selected>(), ComponentType.ReadOnly<TowerPlace>()))
            using (var towers = query.ToEntityArray(Allocator.TempJob))
                for (int i = 0; i < towers.Length; i++)
                {
                    Entity tower = towers[i];
                    if (!Friendly(manager, tower) || manager.HasComponent<InConstruction>(tower)) continue;
                    if (!manager.HasComponent<TowerPlaceReference>(tower)) { pending = true; continue; }
                    Entity holder = manager.GetComponentData<TowerPlaceReference>(tower).Value;
                    if (!manager.Exists(holder) || !manager.HasComponent<PlaceElement>(holder)) { pending = true; continue; }
                    var places = manager.GetBuffer<PlaceElement>(holder, true);
                    for (int j = 0; j < places.Length; j++)
                        if (places[j].Unit != Entity.Null) selection.Add(places[j].Unit);
                }
            var targets = new List<ulong>();
            foreach (Entity unit in selection)
            {
                if (!Friendly(manager, unit) || !manager.HasComponent<UnitSearchFilterState>(unit)) continue;
                ulong id;
                if (ids.TryGetValue(unit, out id) && id != 0) targets.Add(id);
                else pending = true;
            }
            if (targets.Count == 0)
            {
                notify(pending ? "所选单位或驻军尚未同步，请稍后重试。" : "当前没有可切换攻击优先级的单位。");
                return true;
            }
            if (targets.Count > 100000) { notify("所选单位数量超过会话上限。"); return true; }
            if (pending) notify("部分单位或驻军尚未同步，已跳过这些单位。");
            // Use one sequence even for large armies. The existing packet splitter
            // and assembler preserve the order across 96-id fragments.
            var command = new CommandEnvelope { Epoch = epoch, Sequence = sequence + 1,
                Operation = operation, Targets = targets.ToArray() };
            Protocol.ValidateCommand(command);
            sequence = command.Sequence;
            requests.Add(command);
            audit(new Dictionary<string, object> { { "action", "defenseInputFrozen" }, { "command", command } });
            return true;
        }

        // Native UnitCommandSystem builds an attack-move formation on the ground
        // only. Explicit attack targets still use the original tower/ground path.
        public static EntityQuery SelectedForOrder(ref EntityManager manager, ComponentType[] all, Operation operation)
        {
            if (operation != Operation.AttackMove) return manager.CreateEntityQuery(all);
            return manager.CreateEntityQuery(new EntityQueryDesc {
                All = all, None = new[] { ComponentType.ReadOnly<Enemy>(), ComponentType.ReadOnly<Dead>(),
                    ComponentType.ReadOnly<DelayedDestroy>(), ComponentType.ReadOnly<UnitOnTower>() }
            });
        }

        public static CommandResult Dispatch(Func<CommandEnvelope, CommandResult> commit,
            CommandEnvelope order, NetworkWorld network, World world)
        {
            Operation op = order.Operation;
            if (!Protocol.IsDefense(op) && op != Operation.AttackMove && op != Operation.AttackTarget)
                return commit(order);

            var manager = world.EntityManager;
            manager.CompleteAllJobs();
            FormationEnvironmentSingleton formation = null;
            return WithSurvivors(order, delegate(ulong id) {
                Entity e = network.Resolve(id);
                if (!Friendly(manager, e) || !manager.HasComponent<Health>(e) ||
                    !(manager.GetComponentData<Health>(e).currentHealth > 0)) return false;
                if (Protocol.IsDefense(op)) return manager.HasComponent<UnitSearchFilterState>(e);
                return manager.HasComponent<UnitBase>(e) &&
                    (op != Operation.AttackMove || !manager.HasComponent<UnitOnTower>(e));
            }, delegate(ulong id) {
                if (formation == null)
                    formation = ComponentSystemBaseManagedComponentExtensions.GetSingleton<FormationEnvironmentSingleton>(
                        world.GetExistingSystem<UnitCommandSystem>());
                Entity e = network.Resolve(id);
                return manager.HasComponent<ObjectId>(e) ?
                    CommandFormationContext.Group(formation.Container, manager.GetComponentData<ObjectId>(e).value) : 0;
            }, commit);
        }

        // Death or garrison changes between capture and the host FIFO must not
        // cancel a whole selection. Never mutate the sequencer's original order.
        public static CommandResult WithSurvivors(CommandEnvelope order, Func<ulong, bool> live,
            Func<ulong, int> group, Func<CommandEnvelope, CommandResult> commit)
        {
            Protocol.ValidateCommand(order);
            List<ulong> keep = null;
            for (int i = 0; i < order.Targets.Length; i++)
            {
                if (live(order.Targets[i]))
                {
                    if (keep != null) keep.Add(order.Targets[i]);
                }
                else if (keep == null)
                {
                    keep = new List<ulong>(order.Targets.Length);
                    for (int j = 0; j < i; j++) keep.Add(order.Targets[j]);
                }
            }
            if (keep == null) return commit(order);
            if (keep.Count == 0) return new CommandResult { Code = ResultCode.InvalidTarget };
            CommandEnvelope remaining = order.Freeze();
            remaining.Targets = keep.ToArray();
            if (remaining.Formation != null)
            {
                var active = new HashSet<int>();
                foreach (ulong id in keep) active.Add(group(id));
                var groups = new List<FormationGroup>();
                foreach (var item in remaining.Formation.Groups)
                    if (active.Remove(item.ObjectId)) groups.Add(item);
                if (active.Count != 0) return new CommandResult { Code = ResultCode.InvalidTarget };
                remaining.Formation.Groups = groups.ToArray();
            }
            // Original CommitDefense / UnitCommandAdapter.Commit still validate
            // the reduced order, the enemy target, busy states and navigation.
            CommandResult result = commit(remaining);
            if (result.Code == ResultCode.Committed) result.Code = ResultCode.Partial;
            return result;
        }
    }
}
