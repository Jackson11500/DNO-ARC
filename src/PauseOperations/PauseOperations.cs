using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;
using Components;
using Components.RawComponents;
using Components.RawComponents.ResearchComponents;
using Components.SharedContainerSingletons;
using Components.SingletonComponents;
using Components.Structs;
using Components.SystemStateComponents;
using DnoCoop.Core;
using ScriptableObjectDefinitions;
using Systems;
using Systems.ConstructionSystems;
using Systems.GameStateSystems;
using Systems.MarketSystems;
using Systems.WorkersDistribution;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Transforms;
using Utility;
using Utility.EnumsStorage;
using Utility.NativeContainers;

namespace DnoCoop.GameAdapter
{
    // Called only at NetworkWorld's existing host management adapter dispatch.
    // No Update hook, new input path, timer advancement or replica exception.
    public static class PauseOperations
    {
        const BindingFlags Flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
        static readonly Lazy<Bindings> bindings = new Lazy<Bindings>(() => new Bindings());

        public static bool Requested(CommandEnvelope command, byte speed)
        {
            return speed == 0 && command != null && command.Operation == Operation.ManageBuilding &&
                command.Management != null && !command.Management.Global && command.Management.Action == BuildingAction.Demolish;
        }

        public static CommandResult Commit(BuildingManagementCommands commands, CommandEnvelope command,
            byte speed, World world, Func<ulong, Entity> resolve)
        {
            if (!Requested(command, speed)) return commands.Commit(command);
            // Resolve every native method, system and private field before the
            // original adapter registers even one BuildingDestroyRequest.
            var context = new Context(world, bindings.Value);
            var result = commands.Commit(command);
            if (result.Applied > 0) context.Finish(result, command, resolve);
            return result;
        }

        public static ulong[] Accepted(CommandResult result, CommandEnvelope command)
        {
            if (result == null || result.Applied <= 0 ||
                (result.Code != ResultCode.Committed && result.Code != ResultCode.Partial)) return new ulong[0];
            var requested = new HashSet<ulong>(command.Targets);
            var accepted = new HashSet<ulong>();
            foreach (var order in result.Orders)
                if (order.Code == ResultCode.Committed && order.Ticket == command.Sequence && requested.Contains(order.Building))
                    accepted.Add(order.Building);
            if (accepted.Count != result.Applied) throw new InvalidOperationException("Demolition result does not match accepted orders");
            // Retain command order; never pick up old requests from a world query.
            return command.Targets.Where(accepted.Contains).ToArray();
        }

        static object Invoke(MethodInfo method, object instance, params object[] args)
        {
            try { return method.Invoke(instance, args); }
            catch (TargetInvocationException e)
            {
                if (e.InnerException != null) ExceptionDispatchInfo.Capture(e.InnerException).Throw();
                throw;
            }
        }

        static MethodInfo Method(Type type, string name)
        { return type.GetMethods(Flags).Single(m => m.Name == name); }
        static MethodInfo Signature(MethodInfo method, params Type[] arguments)
        {
            // Matches the object[] layout used below, including the receiver.
            // By-ref readonly native inputs are boxed copies passed by reflection.
            var actual = method.GetParameters().Select(p => p.ParameterType.IsByRef ? p.ParameterType.GetElementType() : p.ParameterType).ToList();
            if (!method.IsStatic) actual.Insert(0, method.DeclaringType);
            if (!actual.SequenceEqual(arguments)) throw new InvalidOperationException("Native preparation signature changed: " + method);
            return method;
        }
        static FieldInfo Field(Type type, string name)
        {
            var field = type.GetField(name, Flags);
            if (field == null) throw new MissingFieldException(type.FullName, name);
            return field;
        }

        public sealed class Bindings
        {
            internal readonly Func<object[], NativeArray<Entity>, object> training, houses, fireWorkers, workers, sources,
                clearFood, clearHousemates, clearProduction, clearArmy, calculate, destroy, market;
            internal readonly FieldInfo workerQuery, destroyQuery, renderMask, particleMask, foodQuery, productionQuery,
                housematesQuery, armyQuery, airshipQuery, addKeys, addMap, addEcb;
            internal readonly MethodInfo dependency, resourceApply, uniqueKeys, addAffected;
            internal readonly Type addJob;
            internal readonly ConstructorInfo resourceCreate, keysCreate;
            internal readonly MethodInfo deferredKeys;

            public Bindings()
            {
                resourceApply = Method(typeof(BuildingManagementCommands).Assembly.GetType("DnoCoop.GameAdapter.NativeResourceSettlement", true), "Apply");
                var resourcesType = resourceApply.GetParameters()[1].ParameterType;
                training = NativeLimitedJob.Bind(Signature(Method(typeof(ArmyTrainingSystem), "AryTrainer_Handle_Trainer_Destroy_Execute"),
                    typeof(ArmyTrainingSystem), typeof(GameStateArchetypesStorage), typeof(EntityCommandBuffer), typeof(BufferFromEntity<Housemate>),
                    typeof(float), resourcesType, typeof(ThreadRandom), typeof(bool), typeof(ComponentDataFromEntity<Translation>),
                    typeof(ComponentDataFromEntity<Homeless>), typeof(ComponentDataFromEntity<Disease>), typeof(ComponentDataFromEntity<PriceBase>),
                    typeof(ComponentDataFromEntity<Hungry>), typeof(ComponentDataFromEntity<Cold>), typeof(ComponentDataFromEntity<ParentBuildingState>), typeof(NativeParallelHashMap<int, Entity>)));
                houses = NativeLimitedJob.Bind(Signature(Method(typeof(PeoplePopulationSystem), "Population_Handle_House_Destroy_Execute"),
                    typeof(PeoplePopulationSystem), typeof(EntityCommandBuffer.ParallelWriter), typeof(ThreadRandom), typeof(float), typeof(Unity.Mathematics.float2)));
                fireWorkers = NativeLimitedJob.Bind(Signature(Method(typeof(WorkersDistributionSystem), "WorkerDistribution_HandleWorkerPlaceDestroy_Execute"),
                    typeof(WorkersDistributionSystem), typeof(EntityCommandBuffer.ParallelWriter)));
                workers = NativeLimitedJob.Bind(Signature(Method(typeof(WorkersCleanupJob), "Schedule"), typeof(SystemBaseSimulation), typeof(JobHandle), typeof(EntityQuery),
                    typeof(float), typeof(ThreadRandom), typeof(GameStateArchetypesStorage), typeof(GlobalMap), typeof(EntityCommandBuffer),
                    typeof(CitizensViewUtility), typeof(BuildingProcessVisualsUtility), typeof(Navigation)));
                sources = NativeLimitedJob.Bind(Signature(Method(typeof(BuildingModifiersSystem), "Building_Affectors_Clear_Job_Execute"),
                    typeof(BuildingModifiersSystem), typeof(BufferFromEntity<FoodConsumingModifier>), typeof(BufferFromEntity<MaxHousematesModifier>),
                    typeof(BufferFromEntity<ProduceSpeedModifier>), typeof(BufferFromEntity<ArmyLimiterModifier>), typeof(EntityCommandBuffer.ParallelWriter), typeof(GameStateArchetypesStorage)));
                clearFood = NativeLimitedJob.Bind(Signature(Method(typeof(BuildingModifiersSystem), "Building_Modifiers_Houses_Clear_Job_Execute"),
                    typeof(BuildingModifiersSystem), typeof(BufferFromEntity<AffectedBuildings>), typeof(BufferFromEntity<FoodConsumingModifier>), typeof(EntityCommandBuffer.ParallelWriter)));
                clearHousemates = NativeLimitedJob.Bind(Signature(Method(typeof(BuildingModifiersSystem), "Building_MaxHousematesModifiers_Houses_Clear_Job_Execute"),
                    typeof(BuildingModifiersSystem), typeof(BufferFromEntity<AffectedBuildings>), typeof(BufferFromEntity<MaxHousematesModifier>), typeof(EntityCommandBuffer.ParallelWriter), typeof(GameStateArchetypesStorage)));
                clearProduction = NativeLimitedJob.Bind(Signature(Method(typeof(BuildingModifiersSystem), "Building_Modifiers_Clear_Job_Execute"),
                    typeof(BuildingModifiersSystem), typeof(BufferFromEntity<AffectedBuildings>), typeof(BufferFromEntity<ProduceSpeedModifier>), typeof(EntityCommandBuffer.ParallelWriter), typeof(GameStateArchetypesStorage)));
                clearArmy = NativeLimitedJob.Bind(Signature(Method(typeof(BuildingModifiersSystem), "Building_ArmyLimiterModifiers_Clear_Job_Execute"),
                    typeof(BuildingModifiersSystem), typeof(BufferFromEntity<AffectedBuildings>), typeof(BufferFromEntity<ArmyLimiterModifier>), typeof(EntityCommandBuffer.ParallelWriter), typeof(GameStateArchetypesStorage)));
                calculate = NativeLimitedJob.Bind(Signature(Method(typeof(BuildingModifiersSystem), "Calculate_modifiers_job_Execute"),
                    typeof(BuildingModifiersSystem), typeof(BufferFromEntity<AffectedBuildings>), typeof(BufferFromEntity<WorkerPlace>), typeof(int),
                    typeof(EntityCommandBuffer.ParallelWriter), typeof(GameStateArchetypesStorage), typeof(NativeParallelMultiHashMap<Entity, Entity>.ParallelWriter),
                    typeof(NativeArray<Entity>), typeof(NativeArray<Entity>), typeof(NativeArray<Entity>), typeof(NativeArray<Entity>),
                    typeof(ResearchAffectUtility<ResearchFoodConsumingAffectData, FoodConsumingAffector, AffectorParametersFloat>)));
                var destroyJob = typeof(BuildingsDestroyer).GetNestedType("BuildingDestroyJob", Flags);
                if (destroyJob == null) throw new TypeLoadException("Native BuildingDestroyJob missing");
                destroy = NativeLimitedJob.Bind(Signature(Method(destroyJob, "Schedule"), typeof(SystemBase), typeof(GlobalMap), typeof(BuildingCacheContainer),
                    resourcesType, typeof(EntityQueryMask), typeof(EntityQueryMask), typeof(EntityCommandBuffer), typeof(EntityCommandBuffer), typeof(EntityQuery), typeof(JobHandle)));
                market = NativeLimitedJob.Bind(Signature(Method(typeof(MarketSystem), "Airship_market_destroy_Execute"),
                    typeof(MarketSystem), typeof(EntityCommandBuffer), typeof(float), typeof(float), typeof(UnityEngine.Vector3), typeof(NativeArray<Entity>)));
                workerQuery = Field(typeof(WorkersDistributionSystem), "_removedWorkersQuery");
                destroyQuery = Field(typeof(BuildingsDestroyer), "_destroyRequestQuery");
                renderMask = Field(typeof(BuildingsDestroyer), "_renderMeshMask");
                particleMask = Field(typeof(BuildingsDestroyer), "_particleSystemMask");
                foodQuery = Field(typeof(BuildingModifiersSystem), "_foodConsumingAffectorQuery");
                productionQuery = Field(typeof(BuildingModifiersSystem), "_produceSpeedAffectorQuery");
                housematesQuery = Field(typeof(BuildingModifiersSystem), "_maxHousematesAffectorQuery");
                armyQuery = Field(typeof(BuildingModifiersSystem), "_armyLimiterAffectorQuery");
                airshipQuery = Field(typeof(MarketSystem), "Airship_market_destroy_Query");
                dependency = typeof(SystemBase).GetProperty("Dependency", Flags).GetGetMethod(true);
                resourceCreate = resourceApply.GetParameters()[1].ParameterType.GetConstructor(new[] { typeof(ResourcesChangeTracker), typeof(AllocatorManager.AllocatorHandle) });
                if (resourceCreate == null) throw new MissingMethodException("NativeReference resource constructor");
                uniqueKeys = Method(typeof(BuildingModifiersSystem), "BuildingModifiersSystem_LambdaJob_7_Execute");
                var keysType = uniqueKeys.GetParameters()[1].ParameterType;
                keysCreate = keysType.GetConstructor(new[] { typeof(AllocatorManager.AllocatorHandle) });
                if (keysCreate == null) throw new MissingMethodException("NativeList keys constructor");
                deferredKeys = Method(keysType, "AsDeferredJobArray");
                addJob = typeof(BuildingModifiersSystem).GetNestedType("AddAffectedBufferJob", Flags);
                addKeys = Field(addJob, "keys"); addMap = Field(addJob, "map"); addEcb = Field(addJob, "ecb");
                addAffected = typeof(IJobParallelForDeferExtensions).GetMethods(Flags).Single(m => m.Name == "Schedule" &&
                    m.IsGenericMethodDefinition && m.GetGenericArguments().Length == 2 && m.GetParameters().Length == 4 &&
                    m.GetParameters()[1].ParameterType.IsGenericType && m.GetParameters()[1].ParameterType.GetGenericTypeDefinition() == keysType.GetGenericTypeDefinition())
                    .MakeGenericMethod(addJob, typeof(Entity));
            }

            internal void Run(Func<object[], NativeArray<Entity>, object> job, SystemBase owner, NativeArray<Entity> limit, params object[] args)
            {
                if (limit.Length == 0) return;
                var result = job(args, limit);
                if (result is JobHandle) ((JobHandle)result).Complete();
                if (owner != null) ((JobHandle)Invoke(dependency, owner)).Complete();
            }
            internal void Settle(SystemBase system, object resources, EntityCommandBuffer ecb)
            { Invoke(resourceApply, null, system, resources, ecb); }
        }

        sealed class Context
        {
            readonly EntityManager manager;
            readonly Bindings b;
            readonly ArmyTrainingSystem training;
            readonly PeoplePopulationSystem population;
            readonly WorkersDistributionSystem workers;
            readonly BuildingModifiersSystem modifiers;
            readonly BuildingsDestroyer destroyer;
            readonly MarketSystem market;
            readonly CurrentSettingsSingleton settings;
            readonly EntityQuery workerQuery, destroyQuery, foodQuery, productionQuery, housematesQuery, armyQuery, airshipQuery;
            readonly EntityQueryMask renderMask, particleMask;

            static T Existing<T>(World world) where T : ComponentSystemBase
            {
                var system = world.GetExistingSystem<T>();
                if (system == null) throw new InvalidOperationException("Native demolition system missing: " + typeof(T).FullName);
                return system;
            }
            public Context(World world, Bindings binding)
            {
                b = binding; manager = world.EntityManager;
                training = Existing<ArmyTrainingSystem>(world); population = Existing<PeoplePopulationSystem>(world);
                workers = Existing<WorkersDistributionSystem>(world); modifiers = Existing<BuildingModifiersSystem>(world);
                destroyer = Existing<BuildingsDestroyer>(world); market = Existing<MarketSystem>(world);
                settings = ComponentSystemBaseManagedComponentExtensions.GetSingleton<CurrentSettingsSingleton>(destroyer);
                workerQuery = (EntityQuery)b.workerQuery.GetValue(workers); destroyQuery = (EntityQuery)b.destroyQuery.GetValue(destroyer);
                foodQuery = (EntityQuery)b.foodQuery.GetValue(modifiers); productionQuery = (EntityQuery)b.productionQuery.GetValue(modifiers);
                housematesQuery = (EntityQuery)b.housematesQuery.GetValue(modifiers); armyQuery = (EntityQuery)b.armyQuery.GetValue(modifiers);
                airshipQuery = (EntityQuery)b.airshipQuery.GetValue(market);
                renderMask = (EntityQueryMask)b.renderMask.GetValue(destroyer); particleMask = (EntityQueryMask)b.particleMask.GetValue(destroyer);
                manager.CompleteAllJobs();
            }

            bool ManualRequest(Entity entity)
            {
                return entity != Entity.Null && manager.Exists(entity) && manager.HasComponent<BuildingBase>(entity) &&
                    manager.HasComponent<BuildingDestroyRequest>(entity) && !manager.GetComponentData<BuildingDestroyRequest>(entity).FromDamage &&
                    !manager.HasComponent<Enemy>(entity) && !manager.HasComponent<Dead>(entity) && !manager.HasComponent<DelayedDestroy>(entity);
            }
            static NativeArray<Entity> Array(IEnumerable<Entity> entities)
            { return new NativeArray<Entity>(entities.ToArray(), Allocator.TempJob); }

            public void Finish(CommandResult result, CommandEnvelope command, Func<ulong, Entity> resolve)
            {
                var roots = Accepted(result, command).Select(resolve).ToArray();
                if (roots.Length == 0) return;
                if (roots.Distinct().Count() != roots.Length || roots.Any(e => !ManualRequest(e)))
                    throw new InvalidOperationException("Accepted demolition no longer has its explicit manual request");
                var receivers = new HashSet<Entity>(roots);
                var fired = new HashSet<Entity>();
                foreach (var root in roots)
                {
                    if (manager.HasComponent<AffectedBuildings>(root))
                    {
                        var buffer = manager.GetBuffer<AffectedBuildings>(root);
                        for (int i = 0; i < buffer.Length; ++i)
                            if (manager.Exists(buffer[i].referenceToBuilding)) receivers.Add(buffer[i].referenceToBuilding);
                    }
                    if (manager.HasComponent<WorkerPlace>(root))
                    {
                        var buffer = manager.GetBuffer<WorkerPlace>(root);
                        for (int i = 0; i < buffer.Length; ++i)
                        {
                            var worker = buffer[i].Worker;
                            if (manager.Exists(worker) && manager.HasComponent<Worker>(worker) &&
                                manager.GetComponentData<Worker>(worker).workerBuilding == root) fired.Add(worker);
                        }
                    }
                }
                using (var targets = Array(roots))
                using (var affected = Array(receivers))
                using (var workerTargets = Array(fired))
                {
                    CancelTraining(targets);
                    ReleaseResidents(targets);
                    ReleaseWorkers(targets, workerTargets);
                    ClearModifiers(targets, affected);
                    ReleaseMarket(roots);
                    Destroy(targets);
                    RecalculateModifiers(affected);
                }
                // The native job consumes the request and removes BuildingBase.
                // Its DelayedDestroy visual animation deliberately stays paused.
                foreach (var root in roots)
                    if (manager.Exists(root) && (manager.HasComponent<BuildingDestroyRequest>(root) || manager.HasComponent<BuildingBase>(root)))
                        throw new InvalidOperationException("Native demolition did not consume the accepted request");
                foreach (var task in new[] { GameStateUpdateTaskType.Buildings, GameStateUpdateTaskType.Resources,
                    GameStateUpdateTaskType.Population, GameStateUpdateTaskType.ArmyLimiterUpdate, GameStateUpdateTaskType.Overlay })
                    GameStateUpdateTasksUtility.UpdateGameState(manager, task);
            }

            float Elapsed { get { return destroyer.GetSingleton<CurrentSessionTimeSingleton>().elapsedTime; } }
            ThreadRandom Random { get { return destroyer.GetSingleton<ThreadRandomSingleton>().Random; } }
            GameStateArchetypesStorage Archetypes { get { return GameStateUpdateTasksUtility.GetArchetypeStorage(); } }
            GlobalMap Map { get { return ComponentSystemBaseManagedComponentExtensions.GetSingleton<GlobalMapFriendlySingleton>(destroyer).Container; } }
            bool Free { get { return settings.missionConfiguration.type == MissionConfiguration.MissionType.Sandbox &&
                settings.sandboxOverride.HasValue && settings.sandboxOverride.Value.cheats.freeConstructionAndTrain; } }

            void CancelTraining(NativeArray<Entity> targets)
            {
                using (var ecb = new EntityCommandBuffer(Allocator.TempJob))
                using (var resources = (IDisposable)b.resourceCreate.Invoke(new object[] { new ResourcesChangeTracker(training), (AllocatorManager.AllocatorHandle)Allocator.TempJob }))
                {
                    b.Run(b.training, training, targets, training, Archetypes, ecb, training.GetBufferFromEntity<Housemate>(),
                        Elapsed, resources, Random, Free, training.GetComponentDataFromEntity<Translation>(true),
                        training.GetComponentDataFromEntity<Homeless>(true), training.GetComponentDataFromEntity<Disease>(true),
                        training.GetComponentDataFromEntity<PriceBase>(true), training.GetComponentDataFromEntity<Hungry>(true),
                        training.GetComponentDataFromEntity<Cold>(true), training.GetComponentDataFromEntity<ParentBuildingState>(true), GameState.PrefabsMap);
                    b.Settle(training, resources, ecb); ecb.Playback(manager);
                }
            }
            void ReleaseResidents(NativeArray<Entity> targets)
            {
                using (var ecb = new EntityCommandBuffer(Allocator.TempJob))
                {
                    b.Run(b.houses, population, targets, population, ecb.AsParallelWriter(), Random, Elapsed,
                        settings.missionDifficultyConfiguration.citizensLifecycleConfig.homelessRange);
                    ecb.Playback(manager);
                }
            }
            void ReleaseWorkers(NativeArray<Entity> targets, NativeArray<Entity> fired)
            {
                using (var ecb = new EntityCommandBuffer(Allocator.TempJob))
                {
                    b.Run(b.fireWorkers, workers, targets, workers, ecb.AsParallelWriter()); ecb.Playback(manager);
                }
                if (fired.Length == 0) return;
                // Fresh handles after structural playback, before employer data
                // disappear; exactly the workers belonging to the accepted roots.
                var view = CitizensViewUtility.Initialize(workers);
                var visuals = BuildingProcessVisualsUtility.Initialize(workers);
                var navigation = Navigation.Initialize(workers); navigation.Update(workers);
                using (var ecb = new EntityCommandBuffer(Allocator.TempJob))
                {
                    b.Run(b.workers, null, fired, workers, default(JobHandle), workerQuery, Elapsed, Random, Archetypes,
                        Map, ecb, view, visuals, navigation);
                    ecb.Playback(manager);
                }
            }
            void ClearModifiers(NativeArray<Entity> targets, NativeArray<Entity> receivers)
            {
                using (var ecb = new EntityCommandBuffer(Allocator.TempJob))
                {
                    b.Run(b.sources, modifiers, targets, modifiers, modifiers.GetBufferFromEntity<FoodConsumingModifier>(),
                        modifiers.GetBufferFromEntity<MaxHousematesModifier>(), modifiers.GetBufferFromEntity<ProduceSpeedModifier>(),
                        modifiers.GetBufferFromEntity<ArmyLimiterModifier>(), ecb.AsParallelWriter(), Archetypes);
                    ecb.Playback(manager);
                }
                using (var ecb = new EntityCommandBuffer(Allocator.TempJob))
                {
                    b.Run(b.clearFood, modifiers, receivers, modifiers, modifiers.GetBufferFromEntity<AffectedBuildings>(),
                        modifiers.GetBufferFromEntity<FoodConsumingModifier>(), ecb.AsParallelWriter());
                    b.Run(b.clearHousemates, modifiers, receivers, modifiers, modifiers.GetBufferFromEntity<AffectedBuildings>(),
                        modifiers.GetBufferFromEntity<MaxHousematesModifier>(), ecb.AsParallelWriter(), Archetypes);
                    b.Run(b.clearProduction, modifiers, receivers, modifiers, modifiers.GetBufferFromEntity<AffectedBuildings>(),
                        modifiers.GetBufferFromEntity<ProduceSpeedModifier>(), ecb.AsParallelWriter(), Archetypes);
                    b.Run(b.clearArmy, modifiers, receivers, modifiers, modifiers.GetBufferFromEntity<AffectedBuildings>(),
                        modifiers.GetBufferFromEntity<ArmyLimiterModifier>(), ecb.AsParallelWriter(), Archetypes);
                    ecb.Playback(manager);
                }
            }
            void ReleaseMarket(Entity[] roots)
            {
                var markets = roots.Where(e => manager.HasComponent<Market>(e)).ToArray();
                if (markets.Length == 0) return;
                using (var selectedMarkets = Array(markets))
                using (var airships = airshipQuery.ToEntityArray(Allocator.TempJob))
                using (var ecb = new EntityCommandBuffer(Allocator.TempJob))
                {
                    // Native markets share their one airship and repeat setting;
                    // this job receives only this command's manual market requests.
                    GameState.CommonState.repeatDeal = false;
                    b.Run(b.market, market, airships, market, ecb, Elapsed, settings.globalSettings.data.fallTime,
                        settings.globalSettings.data.targetForFlight, selectedMarkets);
                    ecb.Playback(manager);
                }
            }
            void Destroy(NativeArray<Entity> targets)
            {
                using (var change = new EntityCommandBuffer(Allocator.TempJob))
                using (var destroy = new EntityCommandBuffer(Allocator.TempJob))
                using (var resources = (IDisposable)b.resourceCreate.Invoke(new object[] { new ResourcesChangeTracker(destroyer), (AllocatorManager.AllocatorHandle)Allocator.TempJob }))
                {
                    var cache = ComponentSystemBaseManagedComponentExtensions.GetSingleton<BuildingCacheSingleton>(destroyer).Container;
                    b.Run(b.destroy, null, targets, destroyer, Map, cache, resources, renderMask, particleMask,
                        change, destroy, destroyQuery, default(JobHandle));
                    b.Settle(destroyer, resources, change);
                    change.Playback(manager); destroy.Playback(manager);
                }
            }
            void RecalculateModifiers(NativeArray<Entity> receivers)
            {
                // Capture only AFTER removal of BuildingBase: native affector
                // queries intentionally do not exclude BuildingDestroyRequest.
                using (var food = foodQuery.ToEntityArray(Allocator.TempJob))
                using (var production = productionQuery.ToEntityArray(Allocator.TempJob))
                using (var housemates = housematesQuery.ToEntityArray(Allocator.TempJob))
                using (var army = armyQuery.ToEntityArray(Allocator.TempJob))
                using (var links = new NativeParallelMultiHashMap<Entity, Entity>(
                    Math.Max(1, checked((food.Length + production.Length + housemates.Length + army.Length) * receivers.Length)), Allocator.TempJob))
                using (var keys = (IDisposable)b.keysCreate.Invoke(new object[] { (AllocatorManager.AllocatorHandle)Allocator.TempJob }))
                using (var ecb = new EntityCommandBuffer(Allocator.TempJob))
                {
                    b.Run(b.calculate, modifiers, receivers, modifiers, modifiers.GetBufferFromEntity<AffectedBuildings>(),
                        modifiers.GetBufferFromEntity<WorkerPlace>(true), settings.missionDifficultyConfiguration.mapGenerator.data.common.cellSize,
                        ecb.AsParallelWriter(), Archetypes, links.AsParallelWriter(), food, production, housemates, army,
                        ResearchAffectUtility<ResearchFoodConsumingAffectData, FoodConsumingAffector, AffectorParametersFloat>.Get(modifiers));
                    ((JobHandle)Invoke(b.uniqueKeys, modifiers, links, keys, default(JobHandle))).Complete();
                    var add = Activator.CreateInstance(b.addJob);
                    b.addKeys.SetValue(add, Invoke(b.deferredKeys, keys)); b.addMap.SetValue(add, links); b.addEcb.SetValue(add, ecb.AsParallelWriter());
                    ((JobHandle)Invoke(b.addAffected, null, add, keys, 2, default(JobHandle))).Complete();
                    ecb.Playback(manager);
                }
            }
        }
    }
}
