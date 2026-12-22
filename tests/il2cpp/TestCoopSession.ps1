param([string]$Members='', [switch]$ProcessPair, [switch]$Handoff, [switch]$Commands,
    [ValidateSet('frames','birth','construction','crew','timer','counts','population','opening','bar','pose','queue','hud','stock','visual','index','garrison','walls','farm','upgrade','maintenance','summon','spells','fog','selection','pickup','market','skills','heal','pings','disband','defense','input','production')]
    [string]$Scenario, [switch]$LocalHooks)
$ErrorActionPreference='Stop'
$repo=Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
. (Join-Path $repo 'build\Il2CppReferences.ps1')
$out=Join-Path $repo 'artifacts\il2cpp-session'
if ($ProcessPair) { $out+='-pair' }
if ($LocalHooks) {
    if (!$ProcessPair) { throw 'LocalHooks requires ProcessPair' }
    $out+='-local'
}
if (([int][bool]$Handoff + [int][bool]$ProcessPair + [int][bool]$Commands + [int][bool]$Scenario) -gt 1) { throw 'Select one session test mode' }
if ($Commands) { $out+='-commands' }
if ($Scenario) {
    $Scenario=$Scenario.ToLowerInvariant()
    $out+="-scenario-$Scenario"
}
if ($Handoff) { $out+='-handoff' }
New-Item -Path $out -ItemType Directory -Force | Out-Null
$program=Join-Path $out 'TestCoopSession.exe'
$opts=@('/noconfig','/nostdlib','/nologo','/optimize+','/langversion:5','/unsafe','/codepage:65001','/platform:x64','/main:TestCoopSession',"/out:$program")
if ($ProcessPair) {
    $opts=$opts -replace '^/main:TestCoopSession$','/main:TestProcessPair'
    if($LocalHooks){$opts+='/define:LOCAL_HOOKS'}
    $opts+=Join-Path $PSScriptRoot TestProcessPair.cs
}
$opts+=@(Get-Il2CppReferences|ForEach-Object {'/r:'+$_})
foreach ($name in 'DnoCoop.Core.dll','DnoCoop.Transport.dll','LiteNetLib.dll'){
    Copy-Item -LiteralPath (Join-Path $repo "artifacts\build\mod\$name") -Destination $out -Force
    $opts+='/r:'+(Join-Path $out $name)
}
foreach($name in 'Room','NativeSaveFacts','WorldFiles','LaunchSession','SessionClock','BattleCommands','BattleUnits','NativeUnitDiscovery','NativeConstruction','NativeBattle','NativeHealthBar','UnitMotion','ReplicaGuard','SessionTrace','NativeWorldBinding','NativeOpening','NativePrefabs','NativeWorldDriver','PauseFrame','CoopSession'){
    $opts+=Join-Path $repo "src\Il2Cpp\$name.cs"
}
$opts+=Join-Path $PSScriptRoot TestWorldFiles.cs
$opts+=Join-Path $repo 'src\Il2Cpp\NativeCapture.cs'
$opts+=Join-Path $PSScriptRoot TestSessionCapture.cs
$opts+=Join-Path $PSScriptRoot TestSessionMap.cs
$opts+=Join-Path $PSScriptRoot TestSessionTarget.cs
$opts+=Join-Path $PSScriptRoot TestScheduledLaunch.cs
$opts+=Join-Path $PSScriptRoot TestOpening.cs
foreach($name in 'HostFrameGate','ReplicaFrameGate','NativeLaunch','NativeMatch','NativeGamePort','NativeMapWorld','NativeBuild','NativeLoader','NativeCallbacks','NativeProducers','NativeGameHooks','ReplicaAccessContracts','NativeReplicaWorld'){
    $opts+=Join-Path $repo "src\Il2Cpp\$name.cs"
}
foreach($name in 'WorldEnvelope','WorldPackLimits','WorldContract','WorldSchemaCheck','WorldDirectory','WorldTransfer','WorldRecordReader'){
    $opts+=Join-Path $repo "src\Il2Cpp\$name.cs"
}
$opts+=Join-Path $repo 'src\Il2Cpp\TownSession.cs'
$opts+=Join-Path $repo 'src\Il2Cpp\NativeTown.cs'
$opts+=Join-Path $repo 'src\Il2Cpp\TownProduction.cs'
$opts+=Join-Path $repo 'src\Il2Cpp\TownMarket.cs'
$opts+=Join-Path $repo 'src\Il2Cpp\TownMaintenance.cs'
$opts+=Join-Path $repo 'src\Il2Cpp\TownUpgrade.cs'
$opts+=Join-Path $repo 'src\Il2Cpp\TownFarm.cs'
$opts+=Join-Path $repo 'src\Il2Cpp\TownWalls.cs'
$opts+=Join-Path $repo 'src\Il2Cpp\NativeReadBuffer.cs'
$opts+=Join-Path $repo 'src\Il2Cpp\NativeWalls.cs'
$opts+=Join-Path $repo 'src\Il2Cpp\NativeGarrison.cs'
$opts+=Join-Path $repo 'src\Il2Cpp\NativeCrew.cs'
$opts+=Join-Path $repo 'src\Il2Cpp\TownSpells.cs'
$opts+=Join-Path $repo 'src\Il2Cpp\TownPickup.cs'
$opts+=Join-Path $repo 'src\Il2Cpp\TownGarrison.cs'
$opts+=Join-Path $repo 'src\Il2Cpp\VisibilitySession.cs'
$opts+=Join-Path $repo 'src\Il2Cpp\NativeFogView.cs'
$opts+=Join-Path $repo 'src\Il2Cpp\NativeFogSource.cs'
$opts+=Join-Path $repo 'src\Il2Cpp\NativeInput.cs'
$opts+=Join-Path $repo 'src\Il2Cpp\NativeSelection.cs'
$opts+=Join-Path $repo 'src\Il2Cpp\NativeDestination.cs'
$opts+=Join-Path $repo 'src\Il2Cpp\NativeFormation.cs'
$opts+=Join-Path $PSScriptRoot TestReplicaGuard.cs
$opts+=Join-Path $PSScriptRoot TestCoopSession.cs
$opts+=Join-Path $PSScriptRoot TestTown.cs
$opts+=Join-Path $repo 'src\Tactical\PingWire.cs'
$opts+=Join-Path $repo 'src\Il2Cpp\NativeClock.cs'
$opts+=Join-Path $repo 'src\Il2Cpp\NativeSkills.cs'
$opts+=Join-Path $repo 'src\Il2Cpp\BattleSkills.cs'
$opts+=Join-Path $repo 'src\Il2Cpp\BattlePings.cs'
$opts+=Join-Path $repo 'src\Il2Cpp\NativePingView.cs'
$opts+=Join-Path $PSScriptRoot TestPings.cs
$opts+=Join-Path $PSScriptRoot TestHealing.cs
$opts+=Join-Path $PSScriptRoot TestSkills.cs
$opts+=Join-Path $PSScriptRoot TestMarket.cs
$opts+=Join-Path $PSScriptRoot TestMaintenance.cs
$opts+=Join-Path $PSScriptRoot TestUpgrade.cs
$opts+=Join-Path $PSScriptRoot TestFarm.cs
$opts+=Join-Path $PSScriptRoot TestWalls.cs
$opts+=Join-Path $PSScriptRoot TestNativeGarrison.cs
$opts+=Join-Path $PSScriptRoot TestSpells.cs
$opts+=Join-Path $PSScriptRoot TestPickup.cs
$opts+=Join-Path $PSScriptRoot TestDestination.cs
$opts+=Join-Path $PSScriptRoot TestSelection.cs
$result=Join-Path $out $(if($Members){'metadata.txt'}else{'result.txt'})
Set-Content -LiteralPath $result -Value 'Pending'
if($Members){
    # Exact assembly, type, field shape and overload. No Unity code runs here.
    $math='UnityEngine.MathematicsModule'
    $kind='Utility.EnumsStorage.UnitQueueCommandType'
    $skill='Utility.EnumsStorage.UnitSkillType'
    $queue='Components.RawComponents.FightComponents.UnitQueueCommand'
    $system='Systems.FightSystems.UnitCommandSystem'
    $formation='Utility.NativeContainers.NativeFormationUtility'
    $enqueue="$system/EnqueueCommand"
    $wanted=[System.Collections.Generic.Dictionary[string,int]]::new([StringComparer]::Ordinal)
    foreach($line in @(
        'Unity.Entities|Unity.Entities.Entity|field|m_RawData||System.UInt64',
        'Unity.Entities|Unity.Entities.EntityManager|method|Instantiate|1|Unity.Entities.Entity|Unity.Entities.Entity srcEntity',
        'Unity.Entities|Unity.Entities.LinkedEntityGroup|field|Value||Unity.Entities.Entity',
        'Unity.Entities|Unity.Entities.EntityManager|method|Exists|1|System.Boolean|Unity.Entities.Entity entity',
        'DNO.Main|Components.Health|field|currentHealth||System.Single',
        'DNO.Main|Components.RawComponents.GhostCitizenReference|field|ghost||Unity.Entities.Entity',
        'DNO.Main|Components.RawComponents.GhostCitizen|field|rootUnit||Unity.Entities.Entity',
        'DNO.Main|Components.RawComponents.InAttackPoint|field|targetPoint||Unity.Mathematics.float2',
        'DNO.Main|Components.RawComponents.InAttackPoint|method|.ctor|1|System.Void|Unity.Mathematics.float2 targetPoint',
        "$math|Unity.Mathematics.float2|method|.ctor|2|System.Void|System.Single x, System.Single y"
        'Unity.Transforms|Unity.Transforms.LocalTransform|field|Position||Unity.Mathematics.float3',
        'Unity.Transforms|Unity.Transforms.LocalTransform|field|Rotation||Unity.Mathematics.quaternion',
        'Unity.Transforms|Unity.Transforms.LocalTransform|field|Scale||System.Single',
        "$math|Unity.Mathematics.quaternion|field|value||Unity.Mathematics.float4",
        "$math|Unity.Mathematics.float3|method|get_xz|0|Unity.Mathematics.float2",
        "DNO.Main|$kind|field|ForceMove||$kind",
        "DNO.Main|$kind|field|AttackInMove||$kind",
        "DNO.Main|$kind|field|Patrol||$kind",
        "DNO.Main|$enqueue|field|HasCommand||System.Boolean",
        "DNO.Main|$enqueue|field|IsEnqueue||System.Boolean",
        "DNO.Main|$enqueue|field|CommandTarget||Unity.Entities.Entity",
        "DNO.Main|$enqueue|field|CommandType||$kind",
        "DNO.Main|$enqueue|field|SourceSkill||$skill",
        "DNO.Main|$system|field|_formationUtility||$formation",
        "DNO.Main|$system/QueueCommandJob|field|FormationUtility||$formation/Reader",
        "DNO.Main|$system|method|ScheduleParallelPrepareFormationJob|3|Unity.Jobs.JobHandle|$system/Context context, System.Boolean refreshWayPoint, Unity.Jobs.JobHandle jobHandle",
        "DNO.Main|$system|method|ProcessFormations|5|Unity.Jobs.JobHandle|$formation formation, Unity.Entities.SystemBase system, Unity.Entities.EntityCommandBuffer changeBuffer, Unity.Entities.EntityCommandBuffer/ParallelWriter changeParallelBuffer, Unity.Jobs.JobHandle jobHandle",
        "DNO.Main|$formation|field|_initializeData||$formation/InitializeData",
        "DNO.Main|$formation/InitializeData|field|maxUnitTypeCount||System.Int32",
        "DNO.Main|$formation|field|CurrentSettings||$formation/Settings",
        "DNO.Main|$formation/Settings|field|targetPosition||Unity.Mathematics.float2",
        "DNO.Main|$formation/Settings|field|targetDirection||Unity.Mathematics.float2",
        "DNO.Main|$formation/Settings|field|hasDirection||System.Boolean",
        "DNO.Main|$formation/Settings|field|isMoveCommand||System.Boolean",
        "DNO.Main|$formation|method|.ctor|2|System.Void|$formation/InitializeData initializeData, Unity.Collections.Allocator allocator",
        "DNO.Main|$formation|method|ResetStates|1|System.Void|$formation/Settings settings",
        "DNO.Main|$formation|method|AsReader|0|$formation/Reader",
        "DNO.Main|$formation/Reader|method|TryGetUnitPosition|2|System.Boolean|Unity.Entities.Entity e, Unity.Mathematics.float2& position",
        "DNO.Main|$formation/Reader|method|GetTargetDirection|0|Unity.Mathematics.float2",
        'UnityEngine.ManagedKernelModule|Unity.Collections.NativeReference`1|field|m_Data||System.Void*',
        'UnityEngine.ManagedKernelModule|Unity.Collections.Allocator|field|TempJob||Unity.Collections.Allocator',
        'Unity.Entities|Unity.Entities.EntityCommandBuffer|method|AsParallelWriter|0|Unity.Entities.EntityCommandBuffer/ParallelWriter',
        "DNO.Main|$system|field|_selectedUnitQueue||Unity.Entities.EntityQuery",
        "DNO.Main|$system|method|CreateContext|1|$system/Context|$system system",
        'Unity.Entities|Unity.Entities.SystemBase|method|get_Dependency|0|Unity.Jobs.JobHandle',
        'Unity.Entities|Unity.Entities.World|method|get_TimeSingleton|0|Unity.Entities.Entity',
        'Unity.Entities|Unity.Entities.WorldTime|field|Time||Unity.Core.TimeData',
        'Unity.Entities|Unity.Core.TimeData|field|DeltaTime||System.Single',
        'DNO.Main|Utility.SystemJobContext`1|method|get_ChangeEcb|0|Unity.Entities.EntityCommandBuffer',
        'DNO.Main|Utility.SystemJobContext`1|method|get_DestroyEcb|0|Unity.Entities.EntityCommandBuffer',
        'Unity.Entities|Unity.Entities.EntityCommandBuffer|method|get_IsCreated|0|System.Boolean',
        'Unity.Entities|Unity.Entities.EntityCommandBuffer|method|get_ShouldPlayback|0|System.Boolean',
        "DNO.Main|$system|method|ScheduleParallelQueueCommandJob|4|Unity.Jobs.JobHandle|$system/Context context, $enqueue enqueueCommand, Unity.Jobs.JobHandle jobHandle, System.Single ecsDeltaTime",
        "DNO.Main|$enqueue|static method|Create|3|$enqueue|System.Boolean isEnqueue, $skill sourceSkill, $kind commandType",
        "DNO.Main|$enqueue|static method|Create|4|$enqueue|System.Boolean isEnqueue, Unity.Entities.Entity target, $skill sourceSkill, $kind commandType",
        "DNO.Main|$queue|field|direction||Unity.Mathematics.float2",
        "DNO.Main|$queue|static method|Create|5|$queue|System.Int32 groupId, $kind commandType, $skill sourceSkill, Unity.Mathematics.float2 point, Unity.Mathematics.float2 direction",
        "DNO.Main|$kind|field|Attack||$kind",
        "DNO.Main|$kind|field|value__||System.Int32",
        "DNO.Main|$kind|field|Cast||$kind",
        "DNO.Main|$queue|field|entity||Unity.Entities.Entity",
        "DNO.Main|$queue|field|point||Unity.Mathematics.float2",
        "DNO.Main|$queue|field|groupId||System.Int32",
        "DNO.Main|$queue|field|commandType||$kind",
        "DNO.Main|$queue|field|sourceSkill||$skill",
        "DNO.Main|$queue|static method|Create|4|$queue|System.Int32 groupId, $kind commandType, $skill sourceSkill, Unity.Entities.Entity e",
        "DNO.Main|$skill|field|None||$skill",
        "DNO.Main|$queue|static method|Create|5|$queue|System.Int32 groupId, $kind commandType, $skill sourceSkill, Unity.Entities.Entity e, Unity.Mathematics.float2 point"
    )){$wanted.Add($line.Replace('|',"`t"),0)}
    foreach($size in 3,4){
        foreach($axis in @('x','y','z','w')[0..($size-1)]){
            $wanted.Add("$math|Unity.Mathematics.float$size|field|$axis||System.Single".Replace('|',"`t"),0)
        }
    }
    foreach($field in 'Type','Time','Loop','AttackSpeedModifier','Emission'){
        $wanted.Add("DNO.Main|Components.MmAnimationProperty$field|field|Value||System.Single".Replace('|',"`t"),0)
    }
    $agent='Components.Structs.NavigationAgentBaseData'
    $wanted.Add("DNO.Main|Components.RawComponents.ArmyMoveLimiter|field|navigationLimiter||$agent".Replace('|',"`t"),0)
    foreach($field in 'speed','rotationSpeed','acceleration','speedRotationSlowdown'){
        $wanted.Add("DNO.Main|$agent|field|$field||System.Single".Replace('|',"`t"),0)
    }
    $placement='Systems.ConstructionSystems.ConstructionSystem'
    foreach($field in @("_buildingObjectId||Door407.DOTS.Core.Runtime.Components.ObjectId","_constructionEntity||Unity.Entities.Entity",
        "_modeType||$placement/ConstructionModeType","_isFreeConstruction||System.Boolean","_hasDelayDiscardBuild||System.Boolean")){
        $wanted.Add("DNO.Main|$placement|field|$field".Replace('|',"`t"),0)
    }
    $wanted.Add("DNO.Main|$placement/ConstructionModeType|field|value__||System.Int32".Replace('|',"`t"),0)
    $wanted.Add("DNO.Main|$placement/ConstructionModeType|field|Single||$placement/ConstructionModeType".Replace('|',"`t"),0)
    $wanted.Add("DNO.Main|Systems.GameStateSystems.UIUpdateHandler|method|OnUpdateSimulation|0|System.Void".Replace('|',"`t"),0)
    $combatCount=$wanted.Count
    foreach($line in @(
        'Unity.Entities|Unity.Entities.EntityManager|method|get_Debug|0|Unity.Entities.EntityManager/EntityManagerDebug',
        'Unity.Entities|Unity.Entities.EntityManager|method|HasComponent|2|System.Boolean|Unity.Entities.Entity entity, Unity.Entities.ComponentType type',
        'Unity.Entities|Unity.Entities.EntityManager/EntityManagerDebug|method|GetComponentBoxed|2|System.Object|Unity.Entities.Entity entity, Unity.Entities.ComponentType type',
        'Unity.Entities|Unity.Entities.ComponentType|static method|ReadOnly|1|Unity.Entities.ComponentType|System.Type type',
        'Door407.DOTS.Core.Runtime.Components|Door407.DOTS.Core.Runtime.Components.ObjectId|field|value||System.Int32',
        'Door407.DOTS.Core.Runtime.Components|Door407.DOTS.Core.Runtime.Components.PrefabsMapSingleton|field|PrefabsMap||Unity.Collections.NativeParallelHashMap`2<Door407.DOTS.Core.Runtime.Components.ObjectId,Unity.Entities.Entity>',
        'DNO.Main|Components.Health|field|underAttackTimerEnd||System.Single',
        'DNO.Main|Components.RawComponents.HideUnitInFog|field|Value||System.Single',
        'DNO.Main|Components.HealthBarReference|field|Bar||Unity.Entities.Entity',
        'DNO.Main|Components.BarFillPercent|field|Value||System.Single',
        'DNO.Main|Components.RawComponents.Orientation|field|value||Utility.EnumsStorage.OrientationType',
        'DNO.Main|Utility.EnumsStorage.OrientationType|field|value__||System.Byte',
        'Unity.Transforms|Unity.Transforms.Parent|field|Value||Unity.Entities.Entity',
        'DNO.Main|Components.Enemy|field|value||Unity.Entities.BlobAssetReference`1<Components.Structs.EnemyBaseData>',
        'DNO.Main|Systems.SaveLoadSystem/SaveUnitsJob|field|UnitHandle||Unity.Entities.ComponentTypeHandle`1<Components.Unit>',
        'DNO.Main|Systems.SaveLoadSystem/SaveBuildingsJob|field|BuildingBaseHandle||Unity.Entities.ComponentTypeHandle`1<Components.BuildingBase>',
        'DNO.Main|Systems.GameWorldLoaderSystem|method|LoadPickableResources|1|System.Void|Unity.Entities.EntityCommandBuffer& buffer',
        'DNO.Main|Systems.GameWorldLoaderSystem|method|PrepareSystems|0|System.Void',
        'DNO.Main|Systems.GameWorldLoaderSystem|method|WorldLoadingFinished|0|System.Void',
        'DNO.Main|Systems.GameWorldLoaderSystem|method|RunGame|0|System.Void',
        'UnityEngine.CoreModule|UnityEngine.SceneManagement.Scene|method|get_handle|0|UnityEngine.SceneManagement.SceneHandle',
        'UnityEngine.CoreModule|UnityEngine.SceneManagement.SceneHandle|field|m_Value||UnityEngine.EntityId',
        'UnityEngine.CoreModule|UnityEngine.EntityId|field|m_rawData||System.UInt64',
        'UnityEngine.CoreModule|UnityEngine.EntityId|method|IsValid|0|System.Boolean',
        'DNO.Main|Utility.Constants|field|GameWorldSceneIndex||System.Int32',
        'DNO.Main|Utility.Constants|field|GameUISceneIndex||System.Int32',
        'DNO.Main|Components.RawComponents.UnloadSceneData|field|sceneIndex||System.Int32',
        'UnityEngine.CoreModule|UnityEngine.SceneManagement.LoadSceneMode|field|Additive||UnityEngine.SceneManagement.LoadSceneMode',
        'DNO.Main|Systems.GameWorldLoaderSystem|field|_worldLoadState||Utility.EnumsStorage.WorldLoadState',
        'DNO.Main|Systems.GameWorldLoaderSystem|field|_currentSettings||Components.SingletonComponents.CurrentSettingsSingletonManagedWrapper',
        'DNO.Main|Components.SingletonComponents.CurrentSettingsSingletonManagedWrapper|field|activePerks||System.Int32[]',
        'DNO.Main|Components.SingletonComponents.CurrentSettingsSingletonManagedWrapper|field|missionConfiguration||ScriptableObjectDefinitions.MissionConfiguration',
        'DNO.Main|Components.SingletonComponents.CurrentSettingsSingletonManagedWrapper|field|difficultyIndex||System.Int32',
        'DNO.Main|Components.SingletonComponents.CurrentSettingsSingletonManagedWrapper|field|endlessOverride||System.Nullable`1<ScriptableObjectDefinitions.ConfigOverrides.EndlessOverride>',
        'DNO.Main|ScriptableObjectDefinitions.ConfigOverrides.EndlessOverride|field|waveUnitsHealthIncrease||System.Boolean',
        'DNO.Main|ScriptableObjectDefinitions.ConfigOverrides.EndlessOverrideSaveData|field|waveUnitsHealthIncrease||System.Boolean',
        'DNO.Main|Utility.EnumsStorage.WorldLoadState|field|value__||System.Int32',
        'DNO.Main|Utility.EnumsStorage.WorldLoadState|field|ReadyToRun||Utility.EnumsStorage.WorldLoadState',
        'DNO.Main|Systems.GameWorldUnloaderSystem|field|_unloadPending||System.Boolean',
        'DNO.Main|Systems.GameWorldUnloaderSystem|method|OnUpdate|0|System.Void',
        'DNO.Main|Systems.GameWorldLoaderSystem|method|OnUpdate|0|System.Void',
        'DNO.Main|Systems.InputSystems.PlayerInputSystem|method|OnUpdate|0|System.Void',
        'DNO.Main|Systems.GameStateSystems.UIInputHandler|method|OnUpdateSimulation|0|System.Void',
        'DNO.Main|Systems.ObjectSelectionSystem|method|OnUpdateSimulation|0|System.Void',
        'DNO.Main|Systems.SceneLoadingSystem|method|OnUpdate|0|System.Void',
        'Unity.Entities|Unity.Entities.WorldUnmanagedImpl|method|UpdateSystem|1|System.Void|Unity.Entities.SystemHandle sh',
        'Unity.Entities|Unity.Entities.SystemBase|method|Update|0|System.Void',
        'DNO.Main|Systems.GameWorldLoaderSystem|method|LoadNavigations|1|System.Void|Unity.Collections.NativeParallelHashMap`2<System.Int32,Unity.Entities.Entity> mapping',
        'UnityEngine.ManagedKernelModule|Unity.Collections.NativeParallelHashMap`2|method|ContainsKey|1|System.Boolean|#4062 key',
        'UnityEngine.ManagedKernelModule|Unity.Collections.NativeParallelHashMap`2|method|get_Item|1|#5966|#4062 key',
        'UnityEngine.ManagedKernelModule|Unity.Collections.NativeParallelHashMap`2|method|get_IsCreated|0|System.Boolean',
        'UnityEngine.ManagedKernelModule|Unity.Collections.NativeParallelHashMap`2|method|Count|0|System.Int32'
    )){$wanted.Add($line.Replace('|',"`t"),0)}
    $openingCount=$wanted.Count-$combatCount
    foreach($line in @(
        'Unity.Entities|Unity.Entities.EntityQuery|method|ToEntityArray|1|Unity.Collections.NativeArray`1<Unity.Entities.Entity>|Unity.Collections.AllocatorManager/AllocatorHandle allocator',
        'Unity.Entities|Unity.Entities.EntityQuery|method|CalculateEntityCount|0|System.Int32',
        'Unity.Entities|Unity.Entities.EntityQuery|method|Dispose|0|System.Void',
        'UnityEngine.ManagedKernelModule|Unity.Collections.AllocatorManager|field|Temp||Unity.Collections.AllocatorManager/AllocatorHandle',
        'Unity.Entities|Unity.Entities.World|method|GetExistingSystemManaged|1|Unity.Entities.ComponentSystemBase|System.Type type',
        'Unity.Entities|Unity.Entities.ComponentSystemBase|method|get_World|0|Unity.Entities.World',
        'Unity.Entities|Unity.Entities.ComponentSystemBase|method|get_Enabled|0|System.Boolean',
        'DNO.Main|Systems.FogOfWarCalculationSystem|method|RefreshFogOfWarRenderFeature|0|System.Void',
        'UnityEngine.CoreModule|UnityEngine.ComputeBuffer|method|IsValid|0|System.Boolean',
        'UnityEngine.CoreModule|UnityEngine.ComputeBuffer|method|get_count|0|System.Int32',
        'UnityEngine.CoreModule|UnityEngine.ComputeBuffer|method|get_stride|0|System.Int32',
        'UnityEngine.CoreModule|UnityEngine.ComputeBuffer|method|SetData|4|System.Void|System.Array data, System.Int32 managedBufferStartIndex, System.Int32 computeBufferStartIndex, System.Int32 count',
        'UnityEngine.ManagedKernelModule|Unity.Collections.NativeArray`1|method|GetSubArray|2|#23405|System.Int32 start, System.Int32 length',
        'UnityEngine.ManagedKernelModule|Unity.Collections.NativeArray`1|method|CopyTo|1|System.Void|#33769 array',
        'UnityEngine.ManagedKernelModule|Unity.Collections.NativeArray`1|method|CopyFrom|1|System.Void|#33769 array',
        'mscorlib|System.Runtime.InteropServices.Marshal|static method|Copy|4|System.Void|System.IntPtr source, System.Int32[] destination, System.Int32 startIndex, System.Int32 length',
        'UnityEngine.ManagedKernelModule|Unity.Jobs.JobHandle|method|Complete|0|System.Void',
        'UnityEngine.ManagedKernelModule|Unity.Jobs.JobHandle|method|get_IsCompleted|0|System.Boolean',
        'UnityEngine.ManagedKernelModule|Unity.Collections.NativeArray`1|method|ToArray|0|#33769',
        'mscorlib|System.Runtime.InteropServices.Marshal|static method|Copy|4|System.Void|System.Int32[] source, System.Int32 startIndex, System.IntPtr destination, System.Int32 length',
        'UnityEngine.ManagedKernelModule|Unity.Collections.NativeArray`1|method|get_Item|1|#4050|System.Int32 index',
        'UnityEngine.ManagedKernelModule|Unity.Collections.NativeArray`1|method|get_Length|0|System.Int32',
        'UnityEngine.ManagedKernelModule|Unity.Collections.NativeArray`1|method|get_IsCreated|0|System.Boolean',
        'UnityEngine.ManagedKernelModule|Unity.Collections.NativeArray`1|method|Dispose|0|System.Void'
    )){$wanted.Add($line.Replace('|',"`t"),0)}
    $timers='Components.Skills.SkillsData'
    foreach($name in 'Heal','MassHeal','Berserk','Rage','LastStand','Speeds','HorseDose','ExplosiveArrows'){
        $type="Components.Skills.$($name)SkillData"
        $wanted.Add("DNO.Main|$skill|field|$name||$skill".Replace('|',"`t"),0)
        $wanted.Add("DNO.Main|$type|field|cooldownTimeLeft||System.Single".Replace('|',"`t"),0)
        if($name -notin 'Heal','MassHeal','LastStand'){
            $wanted.Add("DNO.Main|$type|field|activeTimeLeft||System.Single".Replace('|',"`t"),0)
        }
    }
    foreach($name in 'castBetweenSkillsCooldownBase','castBetweenSkillsCooldown'){
        $wanted.Add("DNO.Main|$timers|field|$name||System.Single".Replace('|',"`t"),0)
    }
    foreach($name in 'autoCastSkillsState','blockedPerUnitSkills','autoCastSkillsAddState','blockedAddPerUnitSkills'){
        $type=if($name.Contains('Add')){'Utility.EnumsStorage.UnitSkillAddType'}else{$skill}
        $wanted.Add("DNO.Main|$timers|field|$name||$type".Replace('|',"`t"),0)
    }
    foreach($type in $skill,'Utility.EnumsStorage.UnitSkillAddType'){
        $wanted.Add("DNO.Main|$type|field|value__||System.Int32".Replace('|',"`t"),0)
    }
    foreach($line in @(
        'DNO.Input|DNO.Input.PlayerDevices|static method|GetKeyDown|1|System.Boolean|UnityEngine.KeyCode code',
        'UnityEngine.CoreModule|UnityEngine.KeyCode|field|value__||System.Int32',
        'UnityEngine.CoreModule|UnityEngine.KeyCode|field|J||UnityEngine.KeyCode',
        'UnityEngine.CoreModule|UnityEngine.Camera|static method|get_main|0|UnityEngine.Camera',
        'UnityEngine.CoreModule|UnityEngine.Camera|method|WorldToScreenPoint|1|UnityEngine.Vector3|UnityEngine.Vector3 position',
        'UnityEngine.IMGUIModule|UnityEngine.GUIUtility|static method|get_keyboardControl|0|System.Int32',
        'UnityEngine.UI|UnityEngine.EventSystems.EventSystem|static method|get_current|0|UnityEngine.EventSystems.EventSystem',
        'UnityEngine.UI|UnityEngine.EventSystems.EventSystem|method|get_currentSelectedGameObject|0|UnityEngine.GameObject',
        'UnityEngine.UIModule|UnityEngine.Canvas|method|get_renderMode|0|UnityEngine.RenderMode',
        'DNO.Main|Utility.EnumsStorage.GateParameterType|field|value__||System.Int32',
        'DNO.Main|Utility.EnumsStorage.GateParameterType|field|Open||Utility.EnumsStorage.GateParameterType',
        'DNO.Main|Utility.EnumsStorage.GateParameterType|field|Close||Utility.EnumsStorage.GateParameterType',
        'DNO.Main|Systems.GameStateSystems.GameStateUpdateHandler|field|_unemployedCitizensQuery||Unity.Entities.EntityQuery',
        'Unity.Entities|Unity.Entities.EntityManager|method|IsQueryValid|1|System.Boolean|Unity.Entities.EntityQuery query',
        'Unity.Entities|Unity.Entities.EntityManager|method|CompleteAllTrackedJobs|0|System.Void',
        'Unity.Entities|Unity.Entities.ComponentType|method|get_IsZeroSized|0|System.Boolean',
        'Unity.Entities|Unity.Entities.ComponentType|method|get_IsEnableable|0|System.Boolean',
        'Unity.Entities|Unity.Entities.ComponentType|static method|ReadWrite|1|Unity.Entities.ComponentType|System.Type type',
        'Unity.Entities|Unity.Entities.EntityManager|method|IsComponentEnabled|2|System.Boolean|Unity.Entities.Entity entity, Unity.Entities.ComponentType componentType',
        'Unity.Entities|Unity.Entities.EntityManager|method|SetComponentEnabled|3|System.Void|Unity.Entities.Entity entity, Unity.Entities.ComponentType componentType, System.Boolean value',
        'DNO.Main|Components.SingletonComponents.CurrentSessionTimeSingleton|field|elapsedTime||System.Single',
        'DNO.Main|Components.SingletonComponents.CurrentSessionTimeSingleton|field|timeSpeed||Utility.EnumsStorage.TimeSpeed',
        'DNO.Main|Components.SingletonComponents.CurrentSessionTimeSingleton|field|lastTimeSpeed||Utility.EnumsStorage.TimeSpeed',
        'DNO.Main|Components.SingletonComponents.CurrentSessionTimeSingleton|field|dirty||System.Boolean',
        'DNO.Main|Utility.EnumsStorage.TimeSpeed|field|value__||System.Byte',
        'DNO.Main|Utility.EnumsStorage.TimeSpeed|field|Pause||Utility.EnumsStorage.TimeSpeed',
        'DNO.Main|Utility.EnumsStorage.TimeSpeed|field|FirstSpeed||Utility.EnumsStorage.TimeSpeed',
        'DNO.Main|Utility.EnumsStorage.TimeSpeed|field|SecondSpeed||Utility.EnumsStorage.TimeSpeed',
        'DNO.Main|Utility.EnumsStorage.TimeSpeed|field|ThirdSpeed||Utility.EnumsStorage.TimeSpeed',
        'DNO.Main|Components.Meteorite|field|exploded||System.Boolean',
        'DNO.Main|Components.RawComponents.MeteoriteRainTarget|field|time||System.Single',
        'DNO.Main|Components.RawComponents.SpellEffect|field|sourceReference||Unity.Entities.Entity',
        'DNO.Main|Components.RawComponents.SummonSpell|field|remainingCount||System.Int32',
        'DNO.Main|Components.RawComponents.SummonSpellPoint|field|timeForSummon||System.Single',
        'DNO.Main|Components.RawComponents.DeathRay|field|timeToEnd||System.Single',
        'DNO.Main|Components.RawComponents.DeathRay|field|isFixed||System.Boolean',
        'DNO.Main|Systems.GameStateSystems.GameState|field|SpellsSettingSingleton||Components.SingletonComponents.SpellsSettingSingleton',
        'DNO.Main|Systems.GameStateSystems.CommonState|field|populationValue||System.Int32',
        'DNO.Main|Systems.GameStateSystems.CommonState|field|populationMaxValue||System.Int32',
        'DNO.Main|Systems.GameStateSystems.CommonState|field|unemployedValue||System.Int32',
        'DNO.Main|Systems.GameStateSystems.CommonState|field|globalAutoRepairOn||System.Boolean',
        'DNO.Main|Systems.GameStateSystems.CommonState|field|activeSpellType||Utility.EnumsStorage.SpellType',
        'DNO.Main|Utility.EnumsStorage.SpellType|field|value__||System.Byte',
        'DNO.Main|Utility.EnumsStorage.SpellType|field|Meteorite||Utility.EnumsStorage.SpellType',
        'DNO.Main|Utility.EnumsStorage.SpellType|field|Heal||Utility.EnumsStorage.SpellType',
        'DNO.Main|Utility.EnumsStorage.SpellType|field|Summon||Utility.EnumsStorage.SpellType',
        'DNO.Main|Utility.EnumsStorage.SpellType|field|DeathRay||Utility.EnumsStorage.SpellType',
        'DNO.Main|Components.SingletonComponents.SpellsSettingSingleton|field|summonCount||System.Int32',
        'DNO.Main|Components.SingletonComponents.SpellsSettingSingleton|field|healValue||System.Single',
        'DNO.Main|Components.SingletonComponents.SpellsSettingSingleton|field|regenerationTime||System.Single',
        'DNO.Main|Components.SingletonComponents.SpellsSettingSingleton|field|deathRayDamagePerSecond||System.Single',
        'DNO.Main|Components.SingletonComponents.SpellsSettingSingleton|field|deathRayExplosionDamage||System.Single',
        'DNO.Main|Systems.GameStateSystems.GameState|field|CommonState||Systems.GameStateSystems.CommonState',
        'DNO.Main|Systems.GameStateSystems.CommonState|field|playableMapCellSize||System.Int32',
        'DNO.Main|Systems.GameStateSystems.CommonState|field|cellSize||System.Int32',
        'DNO.Main|Systems.InputSystems.PlayerInputSystem|field|PlayerInputState||Systems.InputSystems.PlayerInputState',
        'DNO.Main|Systems.InputSystems.PlayerInputState|field|groundPosition||Unity.Mathematics.float2',
        'DNO.Main|Systems.InputSystems.PlayerInputState|field|isOverGui||System.Boolean',
        'DNO.Main|Systems.InputSystems.PlayerInputState|field|isOverMinimap||System.Boolean',
        'DNO.Main|Systems.InputSystems.PlayerInputState|field|isInsidePlayableWorld||System.Boolean'
    )){$wanted.Add($line.Replace('|',"`t"),0)}
    $resource='Utility.EnumsStorage.ResourceType'
    $deal='Components.Structs.MarketDeal'
    foreach($line in @(
        'DNO.Main|Systems.GameStateSystems.GameState|field|UIState||Systems.GameStateSystems.UIState',
        'DNO.Main|Systems.GameStateSystems.UIState|field|marketWindowOpened||System.Boolean',
        "DNO.Main|Systems.GameStateSystems.UIState|field|marketPanelDeal||$deal",
        "DNO.Main|$deal|field|TypeToSell||$resource",
        "DNO.Main|$deal|field|ValueToSell||System.Int32",
        "DNO.Main|$deal|field|TypeToBuy||$resource",
        "DNO.Main|$deal|field|ValueToBuy||System.Int32",
        "DNO.Main|$resource|field|value__||System.Byte"
    )){$wanted.Add($line.Replace('|',"`t"),0)}
    foreach($name in 'Food','Wood','Stone','Iron','Money'){
        $wanted.Add("DNO.Main|$resource|field|$name||$resource".Replace('|',"`t"),0)
    }
    $hud='Systems.GameStateSystems.ResourceState'
    $wanted.Add("DNO.Main|Systems.GameStateSystems.GameState|field|ResourceState||$hud".Replace('|',"`t"),0)
    foreach($field in 'food','wood','stone','iron','money','souls','foodMax','wsiMax','bones','bonesMax',
        'spirit','spiritMax','deathMetal','deathMetalMax'){
        $wanted.Add("DNO.Main|$hud|field|${field}Value||System.Int32".Replace('|',"`t"),0)
    }
    $directory='Utility.ResourceUtility/CurrentResourceEntityContainer'
    $wanted.Add("DNO.Main|Utility.ResourceUtility|field|EntityContainer||$directory".Replace('|',"`t"),0)
    $wanted.Add("DNO.Main|$directory|field|IsInitialized||System.Boolean".Replace('|',"`t"),0)
    $wanted.Add("Unity.Entities|Unity.Entities.EntityQuery|method|GetSingletonEntity|0|Unity.Entities.Entity".Replace('|',"`t"),0)
    $raw='Components.RawComponents'
    foreach($name in 'Food','Wood','Stone','Iron','Money','Souls'){
        $wanted.Add("DNO.Main|$directory|field|$name||Unity.Entities.Entity".Replace('|',"`t"),0)
        $type="$raw.Current$name"
        $wanted.Add("DNO.Main|$type|method|CurrentAmount|0|System.Int32".Replace('|',"`t"),0)
        $wanted.Add("DNO.Main|$type|field|value||System.Int32".Replace('|',"`t"),0)
        $wanted.Add("DNO.Main|$type|field|valueContainer||$raw.CurrentResources".Replace('|',"`t"),0)
    }
    foreach($field in 'value','dailyIncrease','dailyDecrease'){
        $wanted.Add("DNO.Main|$raw.CurrentResources|field|$field||System.Int32".Replace('|',"`t"),0)
    }
    foreach($field in 'food','wood','stone','iron','money','souls','bones','spirit','allowance','spreader','deathMetal','people'){
        $wanted.Add("DNO.Main|Components.Structs.PriceBaseData|field|${field}Price||System.Int32".Replace('|',"`t"),0)
    }
    foreach($line in @(
        'FogMapStatic||Unity.Collections.NativeArray`1<System.Int32>',
        'FogMapDynamic||Unity.Collections.NativeArray`1<System.Int32>',
        'FogMapDynamicDependency||Unity.Jobs.JobHandle',
        'StaticFogComputeBuffer||UnityEngine.ComputeBuffer',
        'DynamicFogComputeBuffer||UnityEngine.ComputeBuffer'
    )){$wanted.Add("DNO.Main|Systems.FogOfWarCalculationSystem|field|$line".Replace('|',"`t"),0)}
    foreach($line in @(
        'DNO.Main|Components.UnitBase|method|GetData|0|Components.Structs.UnitBaseData',
        'DNO.Main|Components.Structs.UnitBaseData|field|disbandDisabled||System.Boolean',
        'DNO.Main|Components.UnitSearchFilterState|field|currentFilter||Utility.EnumsStorage.UnitSearchFilter',
        'DNO.Main|Utility.EnumsStorage.UnitSearchFilter|field|value__||System.Byte',
        'DNO.Main|Utility.EnumsStorage.UnitStateCommandType|field|value__||System.Int32',
        'DNO.Main|Components.Commands.CommandTargetData|field|value||Unity.Entities.Entity',
        'DNO.Main|Components.RawComponents.OverrideNextLevel|field|objectId||Door407.DOTS.Core.Runtime.Components.ObjectId',
        'DNO.Main|Components.Structs.NextLevelBaseData|field|objectId||Door407.DOTS.Core.Runtime.Components.ObjectId',
        'DNO.Main|Components.FarmField|field|farm||Unity.Entities.Entity',
        'DNO.Main|Components.TowerPlaceReference|field|Value||Unity.Entities.Entity',
        'DNO.Main|Components.PlaceTowerReference|field|Value||Unity.Entities.Entity',
        'DNO.Main|Components.PlaceElementsMetadata|field|UnitTowerSize||Utility.EnumsStorage.UnitTowerSize',
        'DNO.Main|Components.PlaceElementsMetadata|field|UnitOnTowerCount||System.Int32',
        'DNO.Main|Utility.EnumsStorage.UnitTowerSize|field|value__||System.Byte',
        'DNO.Main|Components.PlaceElement|field|Unit||Unity.Entities.Entity',
        'DNO.Main|Components.PlaceElement|field|Place||Unity.Mathematics.float3',
        'DNO.Main|Components.RawComponents.UnitOnTower|field|PlacesHolder||Unity.Entities.Entity',
        'DNO.Main|Components.RawComponents.UnitOnTower|field|PositionIndex||System.Int32',
        'DNO.Main|Components.WallMergeGroup|field|TargetEntity||Unity.Entities.Entity',
        'DNO.Main|Components.WallMergeGroup|field|MergeEntity||Unity.Entities.Entity',
        'DNO.Main|Components.WallMergeGroup|field|AdditionalMergeEntity||Unity.Entities.Entity',
        'Unity.Entities|Unity.Entities.DynamicBuffer`1|method|get_Length|0|System.Int32',
        'Unity.Entities|Unity.Entities.DynamicBuffer`1|method|get_IsCreated|0|System.Boolean',
        'DNO.Main|Components.FarmData|field|farmFieldCount||System.Int32',
        'DNO.Main|Components.FarmData|field|farmFieldObjectIdValue||Door407.DOTS.Core.Runtime.Components.ObjectId',
        'DNO.Main|Components.GateState|field|opened||System.Boolean',
        'DNO.Main|Components.RawComponents.OpenCloseGateProcess|field|toOpen||System.Boolean',
        'DNO.Main|Components.RawComponents.OpenCloseGateProcess|field|time||System.Single',
        'Unity.Entities|Unity.Entities.EntityManager|method|GetComponentOrderVersion|1|System.Int32|Unity.Entities.ComponentType componentType',
        'Unity.Entities|Unity.Entities.EntityManager|method|GetComponentCount|1|System.Int32|Unity.Entities.Entity entity',
        'Unity.Entities|Unity.Entities.EntityManager|method|DestroyEntity|1|System.Void|Unity.Entities.Entity entity',
        'DNO.Main|Components.Commands.CommandGroundPositionData|field|value||Unity.Mathematics.float2',
        'DNO.Main|Components.Commands.CommandGroundDirectionData|field|value||Unity.Mathematics.float2',
        'DNO.Main|Components.SharedContainerSingletons.FormationEnvironmentSingleton|field|Container||Utility.NativeContainers.FormationEnvironmentContainer',
        'DNO.Main|Utility.NativeContainers.FormationEnvironmentContainer|field|PriorityMap||Unity.Collections.NativeArray`1<Door407.DOTS.Core.Runtime.Components.ObjectId>',
        'DNO.Main|Utility.NativeContainers.FormationEnvironmentContainer|field|SubGroupMap||Unity.Collections.NativeParallelMultiHashMap`2<Door407.DOTS.Core.Runtime.Components.ObjectId,Door407.DOTS.Core.Runtime.Components.ObjectId>',
        'DNO.Main|Utility.NativeContainers.FormationEnvironmentContainer|field|AlignUnitHashSet||Unity.Collections.NativeParallelHashSet`1<Door407.DOTS.Core.Runtime.Components.ObjectId>',
        'DNO.Main|Utility.NativeContainers.FormationEnvironmentContainer|field|FormationFactor||Unity.Collections.NativeReference`1<Unity.Mathematics.int2>',
        'DNO.Main|Utility.NativeContainers.FormationEnvironmentContainer|field|FormationDensity||Unity.Collections.NativeReference`1<System.Single>',
        'DNO.Main|Utility.NativeContainers.FormationEnvironmentContainer|field|GroupId||Unity.Collections.NativeReference`1<System.Int32>',
        'DNO.Main|Utility.NativeContainers.FormationEnvironmentContainer/GetGroupIdJob|field|GroupId||Unity.Collections.NativeReference`1<System.Int32>',
        'DNO.Main|Utility.NativeContainers.FormationEnvironmentContainer/GetGroupIdJob|method|Execute|0|System.Void',
        'DNO.Main|Systems.GameStateSystems.GameState|field|RayState||Unity.Collections.NativeReference`1<Systems.GameStateSystems.RayState>',
        'DNO.Main|Systems.FightSystems.UnitCommandSystem/QueueCommandJob|field|RayState||Unity.Collections.NativeReference`1<Systems.GameStateSystems.RayState>',
        'DNO.Main|Components.Commands.CommandParameterData|field|parameter||System.Int32',
        'DNO.Main|Components.Commands.CommandModifyData|field|HasShift||System.Boolean',
        "$math|Unity.Mathematics.float2|field|x||System.Single",
        "$math|Unity.Mathematics.float2|field|y||System.Single",
        'DNO.Main|Utility.EnumsStorage.TimeScaleTaskType|field|value__||System.Byte'
    )){$wanted.Add($line.Replace('|',"`t"),0)}
    foreach($enum in 'UnitStateCommandType','UnitSearchFilter'){
        $fields=if($enum -eq 'UnitStateCommandType'){'Defend','DefendPriority','Stop','Hold'}else{'Defend','DefendPriority','Ignore'}
        foreach($field in $fields){
            $type="Utility.EnumsStorage.$enum"
            $wanted.Add("DNO.Main|$type|field|$field||$type".Replace('|',"`t"),0)
        }
    }
    $speed='Utility.EnumsStorage.TimeScaleTaskType'
    foreach($field in 'Pause','TogglePause','FirstSpeed','SecondSpeed','ThirdSpeed','Increase','Decrease'){
        $wanted.Add("DNO.Main|$speed|field|$field||$speed".Replace('|',"`t"),0)
    }
    $source=[IO.File]::ReadAllText((Join-Path $repo 'src\Il2Cpp\NativeInput.cs'))
    $tags=[regex]::Matches([regex]::Match($source,'(?s)string\[\] Markers=\{(.+?)\};').Groups[1].Value,'"([A-Za-z.]+Command)"')
    if($tags.Count -ne 46){throw 'Check native command marker coverage'}
    $parents=[IO.File]::ReadAllLines((Join-Path (Split-Path -Parent (Resolve-Path -LiteralPath $Members).Path) 'members.parents.tsv'))
    foreach($loader in 'GameWorldLoaderSystem','GameWorldUnloaderSystem','SceneLoadingSystem','InputSystems.PlayerInputSystem','SystemBaseSimulation'){
        if(($parents -ceq "DNO.Main:Systems.$loader`tUnity.Entities.SystemBase").Count -ne 1){
            throw "Unexpected $loader base type"
        }
    }
    if(($parents -ceq ('DNO.Main:'+$system+"/Context`t"+'Utility.SystemJobContext`1<'+$system+'>')).Count -ne 1){
        throw "Unexpected command context"
    }
    foreach($control in 'ObjectSelectionSystem','GameStateSystems.UIInputHandler','FightSystems.UnitCommandSystem'){
        if(($parents -ceq "DNO.Main:Systems.$control`tSystems.SystemBaseSimulation").Count -ne 1){
            throw "Unexpected $control base type"
        }
    }
    foreach($type in 'Unity.Entities:Unity.Entities.Prefab','Unity.Entities:Unity.Entities.EntityManager/EntityManagerDebug',
        'Unity.Entities:Unity.Entities.Disabled','DNO.Main:Components.Commands.CommandDataTag',
        'DNO.Main:Components.RawComponents.Selected','DNO.Main:Components.PickableResource','DNO.Main:Components.Skills.Healer','DNO.Main:Components.Citizen','DNO.Main:Components.UnitBase','DNO.Main:Components.Structs.UnitBaseData',
        'DNO.Main:Components.RawComponents.Summoned','DNO.Main:Components.RawComponents.Exploded',
        'DNO.Main:Components.RawComponents.UnitOnTower','DNO.Main:Components.RawComponents.GhostCitizenReference','DNO.Main:Components.RawComponents.GhostCitizen',
        'DNO.Main:Components.Commands.CommandViewUpdateTag','DNO.Main:Components.UnitSearchFilterState',
        'DNO.Main:Components.RawComponents.Dead','DNO.Main:Components.RawComponents.DelayedDestroy',
        'DNO.Main:Components.RawComponents.InUpgrade','DNO.Main:Components.RawComponents.OverrideNextLevel',
        'DNO.Main:Components.TowerPlaceReference','DNO.Main:Components.PlaceTowerReference',
        'DNO.Main:Components.PlaceElementsMetadata','DNO.Main:Components.PlaceElement',
        'DNO.Main:Components.WallMergeGroup','DNO.Main:Components.Farm','DNO.Main:Components.FarmField',
        'DNO.Main:Components.RawComponents.InRepair','DNO.Main:Components.RawComponents.AutoRepair',
        'DNO.Main:Components.RawComponents.BuildingDestroyRequest',
        'DNO.Main:Components.Unit','DNO.Main:Components.BuildingBase'){
        if(($parents -ceq ($type+"`tSystem.ValueType")).Count -ne 1){throw "Unexpected native component $type"}
    }
    foreach($tag in $tags){
        $type="DNO.Main:Components.Commands.$($tag.Groups[1].Value)`tSystem.ValueType"
        if(($parents -ceq $type).Count -ne 1){throw "Missing or ambiguous native command $type"}
    }
    $bufferReader=0
    $bufferItem=0
    foreach($line in [IO.File]::ReadLines((Resolve-Path -LiteralPath $Members).Path)){
        $key=$line.TrimEnd()
        if($key -cmatch '^Unity\.Entities\tUnity\.Entities\.EntityManager\tmethod\tGetBuffer\t2\t#[0-9]+\tUnity\.Entities\.Entity entity, System\.Boolean isReadOnly\z'){$bufferReader++}
        if($key -cmatch '^Unity\.Entities\tUnity\.Entities\.DynamicBuffer`1\tmethod\tget_Item\t1\t#[0-9]+\tSystem\.Int32 index\z'){$bufferItem++}
        if($wanted.ContainsKey($key)){$wanted[$key]++}
    }
    if($bufferReader -ne 1 -or $bufferItem -ne 1){throw 'Missing or ambiguous ECS buffer contract'}
    foreach($key in $wanted.Keys){
        if($wanted[$key] -ne 1){throw "Missing or ambiguous game member $key"}
    }
    $audit="Combat metadata checks $combatCount, opening checks $openingCount, additional gameplay metadata checks $($wanted.Count-$combatCount-$openingCount), command types $($tags.Count)"
    Write-Output $audit
}
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" @opts
if($LASTEXITCODE){throw 'Session compilation failed'}
Set-Content -LiteralPath (Join-Path $out 'TestCoopSession.runtimeconfig.json') -Encoding ASCII -Value '{"runtimeOptions":{"tfm":"net8.0","rollForward":"LatestPatch","framework":{"name":"Microsoft.NETCore.App","version":"8.0.0"}}}'
$suiteArgs=@()
if($Handoff){$suiteArgs+='--handoff'}
if($Commands){$suiteArgs+='--commands'}
if($Scenario){$suiteArgs+=@('--scenario',$Scenario)}
$lines=& dotnet.exe $program @suiteArgs
$code=$LASTEXITCODE
$lines|Tee-Object -FilePath $result
if($code -ne 0 -or !($lines -match '^Runtime 8\.0\.') -or !($lines -match '^Checks passed [1-9][0-9]*$')){throw 'Session verification failed'}
if($ProcessPair) {
    $guestChecks=if($LocalHooks){40}else{34}
    $hostChecks=if($LocalHooks){34}else{28}
    if(!($lines -match "^Guest checks passed ${guestChecks}$") -or !($lines -match "^Checks passed ${hostChecks}$")){
        throw 'Missing independent process assertions'
    }
    $aligned=@()
    foreach($event in 'paused at host tick','host applied damage once at tick') {
        $values=@($lines | ForEach-Object {if($_ -match ('^PASS '+$event+' ([0-9]+)$')){[uint64]$Matches[1]}})
        if($values.Count -ne 2 -or $values[0] -ne $values[1]){throw "Mismatched process frames for $event"}
        $aligned+=$values[0]
    }
    if($aligned[0] -le 0 -or $aligned[1] -le $aligned[0]){throw 'Invalid process frame progression'}
    # Match only the two generated trace names returned by this process pair.
    # Local entity generations are intentionally different on the two peers.
    $summary=@()
    foreach($role in 'host','guest'){
        $stages=@($lines | Where-Object {$_ -cmatch ('^Coop launch stage=\S+ role='+$role+' ')})
        $bound=@($lines | Where-Object {$_ -cmatch ('^Room adapter stage=bound role='+$role+' generation=[1-9][0-9]*$')})
        if($bound.Count -ne 1){throw "Missing native world acquisition for $role"}
        $portLines=@($lines|Where-Object {$_ -cmatch ('^Game port stage=\S+ role='+$role+' ')})
        $portStages=@('connected')
        if($LocalHooks){$portStages+='local-game-bound'}
        $portStages+=@('stop-issued','stopped')
        if($role -eq 'guest'){$portStages+='unload-issued'}
        $portStages+='world-left'
        if($portLines.Count -ne $portStages.Count){throw "Unexpected $role game port lifetime"}
        $elapsed=0L
        for($i=0;$i -lt $portStages.Count;$i++){
            if($portLines[$i] -cnotmatch ('^Game port stage='+$portStages[$i]+' role='+$role+
                ' (generation=[1-9]\d*) elapsedMs=(\d+)$') -or !$bound[0].EndsWith($Matches[1]) -or
                [long]$Matches[2] -lt $elapsed){throw "Wrong $role native port transition $i"}
            $elapsed=[long]$Matches[2]
        }
        $handoffs=@($lines | Where-Object {$_ -cmatch ('^Room handoff stage=\S+ role='+$role+' ')})
        if($handoffs.Count -ne 4){throw "Unexpected $role handoff count"}
        $last=0L
        for($step=0;$step -lt 4;$step++){
            $stage=@('claimed','callbacks-verified','attached','released')[$step]
            if($handoffs[$step] -cnotmatch ('^Room handoff stage='+$stage+' role='+$role+
                ' (epoch=\d+ revision=\d+) elapsedMs=(\d+)$')){
                throw "Invalid $role handoff stage $stage"
            }
            if($step -eq 0){$selection=$Matches[1]}
            if($selection -cne $Matches[1] -or [long]$Matches[2] -lt $last){throw "Inconsistent $role handoff"}
            $last=[long]$Matches[2]
        }
        if($role -eq 'host'){$hostSelection=$selection}
        elseif($hostSelection -cne $selection){throw 'Peer handoff selections diverged'}
        $middle=if($role -eq 'host'){'generated-frozen'}else{'replica-clock-bound'}
        $expected=@()
        if($LocalHooks){$expected+='local-producers-ready'}
        $expected+=@('producers-bound','registered','attached')
        $lastStartup=$expected.Count-1
        if($role -eq 'host'){$expected+=@('host-hold-simulation','scene-wait-ui','scenes-bound')}
        $expected+=$middle
        if($role -eq 'host'){$expected+=@('host-hud-refresh','host-hud-disabled','host-hud-refresh')}
        if($role -eq 'guest'){
            $expected+=@('scene-enter','producer-enter-BeforeManaged')
            if($LocalHooks){$expected+='scene-wait-activation'}
            $expected+=@('scene-ready','loader-enter',
            'producer-enter-BeforePickables','producer-enter-AfterNavigations','loader-mapped','producer-enter-AfterPrepare',
            'scene-world','scene-transition-ready','producer-enter-AfterWorldLoaded','producer-enter-BeforeRunGame',
            'run-game-held','scene-ui','scene-leave-loader','scene-transition-ready','scene-transition-ready',
            'scenes-bound','loader-held','guest-map-bound','loader-started','producer-enter-BeforeUnmanaged',
            'guest-hud-refresh','managed-display','managed-blocked','unmanaged-blocked',
            'guest-hud-disabled','guest-hud-refresh')}
        $expected+=@('producer-enter-Confirm','original-input-queued','stopping')
        if($role -eq 'guest'){$expected+=@('unload-request','unload-enter','unload-wait')}
        $expected+=@('menu-return-wait','menu-return-verified')
        if($LocalHooks){$expected+='callbacks-draining'}
        $expected+=@('producers-released','detached')
        if($stages.Count -ne $expected.Count){throw "Unexpected $role launch stage count"}
        $elapsed=0L
        for($i=0;$i -lt $expected.Count;$i++){
            if($stages[$i] -cnotmatch ('^Coop launch stage='+$expected[$i]+' role='+$role+
                ' (epoch=\d+ revision=\d+ generation=[1-9]\d*) tick=(\d+) elapsedMs=(\d+)$')){
                throw "Missing or invalid $role launch stage $i"
            }
            if($i -eq 0){$binding=$Matches[1]}
            if(!$binding.StartsWith($selection+' ') -or $binding -cne $Matches[1] -or ($i -le $lastStartup -and [uint64]$Matches[2] -ne 0) -or
                [long]$Matches[3] -lt $elapsed){throw "Inconsistent $role launch timing or binding"}
            $elapsed=[long]$Matches[3]
        }
        $files=@($lines | Where-Object {$_ -cmatch ('^Fixture trace '+$role+' ')})
        if($files.Count -ne 1 -or $files[0] -cnotmatch ('^Fixture trace '+$role+
            ' ([a-f0-9]{32}) ([0-9]{8}-[0-9]{6}-'+$role+'-[a-f0-9]{32}\.jsonl$)')){
            throw "Missing or ambiguous $role fixture trace"
        }
        $path=Join-Path $out ($Matches[1]+'\artifacts\il2cpp\sessions\'+$Matches[2])
        if((Get-Item -LiteralPath $path).Length -gt 524288){throw 'Unbounded session trace'}
        $rows=@(Get-Content -LiteralPath $path -Encoding UTF8 | ForEach-Object {ConvertFrom-Json -InputObject $_})
        $ready=if($role -eq 'host'){'frames-ready'}else{'guest-frame-ready'}
        $next=if($role -eq 'host'){'start-new-game'}else{'transfer'}
        $frame=@($rows|Where-Object action -eq $ready)
        $menuPrefabs=@($rows|Where-Object action -eq 'menu-prefabs')
        if(($role -eq 'host' -and $menuPrefabs.Count -ne 0) -or ($role -eq 'guest' -and
            ($menuPrefabs.Count -ne 1 -or $menuPrefabs[0].data.available -ne 200 -or
            $menuPrefabs[0].line -ge $frame[0].line))){throw "Unexpected $role guest menu preflight"}
        $submit=@($rows|Where-Object action -eq $next)
        if($frame.Count -ne 1 -or $submit.Count -ne 1 -or $frame[0].line -ge $submit[0].line -or
            $frame[0].data.roster -ne 3 -or ($role -eq 'host' -and $frame[0].data.mask -ne 3) -or
            $frame[0].data.saveVersion -ne 14 -or $frame[0].data.fogCells -ne 4){
            throw "Invalid $role frame acknowledgement before launch"
        }
        $start=@($rows|Where-Object action -eq 'synchronized-paused')
        $initialClock=@($rows|Where-Object action -eq 'native-clock-applied')
        $verifiedClock=@($rows|Where-Object action -eq 'opening-pause-verified')
        $marker=@($rows|Where-Object action -eq 'guest-running-marker')
        if(($role -eq 'guest' -and ($marker.Count -ne 1 -or $marker[0].data.tick -ne 0 -or
            $marker[0].data.current -ne ($marker[0].data.previous+1) -or
            $marker[0].line -le $initialClock[0].line -or $marker[0].line -ge $verifiedClock[0].line)) -or
            ($role -eq 'host' -and $marker.Count -ne 0)){throw "Unexpected $role run marker transition"}
        if($verifiedClock.Count -ne 1 -or $verifiedClock[0].data.restored -ne $false -or
            $verifiedClock[0].data.tick -ne 0 -or $verifiedClock[0].line -le $initialClock[0].line -or
            $verifiedClock[0].line -ge $start[0].line){throw "Missing $role pause confirmation after startup"}
        $playClock=@($rows|Where-Object {$_.action -in 'paused','resumed'})
        if($initialClock.Count -ne 1 -or $initialClock[0].line -ge $start[0].line -or
            $initialClock[0].data.Speed -ne 0 -or $initialClock[0].data.LastSpeed -ne 1 -or
            ($playClock.data.Version -join ',') -ne '2,3,4,5' -or ($playClock.data.Speed -join ',') -ne '2,0,2,0' -or
            @($playClock|Where-Object {!$_.data.nativeReadback -or $_.data.LastSpeed -ne 2}).Count){
            throw "Inconsistent $role native clock writes"
        }
        $checks=@($rows|Where-Object action -eq 'frozen-units-verified')
        $fog=@($rows|Where-Object action -eq 'frozen-fog-verified')
        $uploads=@($rows|Where-Object action -eq 'frozen-fog-uploaded')
        $captures=@($rows|Where-Object action -eq 'capture-frozen-fog')
        $admitted=@($rows|Where-Object action -eq 'native-map-checked')
        $consume=@($rows|Where-Object action -eq 'native-load-checked')
        $submit=@($rows|Where-Object action -eq 'native-load')
        if($admitted.Count -ne 1 -or $admitted[0].data.entities -ne 3 -or $admitted[0].data.tick -ne 0 -or
            $admitted[0].data.version -ne 14 -or $admitted[0].line -ge $start[0].line -or
            ($role -eq 'host' -and ($consume.Count -ne 0 -or $submit.Count -ne 0)) -or
            ($role -eq 'guest' -and ($consume.Count -ne 1 -or $submit.Count -ne 1 -or
                $consume[0].data.entities -ne 3 -or $consume[0].data.objects -ne 2 -or
                $consume[0].line -le $admitted[0].line -or $consume[0].line -ge $submit[0].line))){
            throw "Unverified $role native map transfer"
        }
        $queues=@($rows|Where-Object action -eq 'opening-queues-verified')
        $projected=@($rows|Where-Object action -eq 'capture-queues')
        if($queues.Count -ne 1 -or $queues[0].data.orders -ne 2 -or $queues[0].data.units -ne 1 -or
            $queues[0].line -ge $start[0].line -or ($role -eq 'host' -and ($projected.Count -ne 1 -or
            $projected[0].line -ge $queues[0].line)) -or ($role -eq 'guest' -and $projected.Count -ne 0)){
            throw "Unverified $role opening orders"
        }
        $visual=@($rows|Where-Object action -eq 'capture-visuals')
        if(($role -eq 'host' -and ($visual.Count -ne 1 -or $visual[0].data.units -ne 1 -or
            $visual[0].data.buildings -ne 1 -or $visual[0].data.bars -ne 1 -or
            $visual[0].line -ge $captures[0].line)) -or ($role -eq 'guest' -and $visual.Count -ne 0)){
            throw "Unverified $role frozen visuals"
        }
        if($fog.Count -ne 2 -or ($fog.data.phase -join ',') -ne 'hello,ready' -or
            ($fog.data.cells -join ',') -ne '4,4' -or $fog[1].line -ge $start[0].line -or
            ($role -eq 'host' -and ($uploads.Count -ne 0 -or $captures.Count -ne 1 -or $captures[0].line -ge $fog[0].line)) -or
            ($role -eq 'guest' -and ($captures.Count -ne 0 -or $uploads.Count -ne 1 -or $uploads[0].line -ge $fog[0].line))){
            throw "Unverified $role frozen visibility"
        }
        $placements=@($rows|Where-Object action -eq 'placement-captured')
        if(($placements.data.Orientation -join ',') -ne $(if($role -eq 'guest'){'2,3'}else{'3'}) -or
            @($placements|Where-Object {$_.data.ObjectId -ne 330 -or $_.data.tick -ne 0}).Count -ne 0){
            throw "Unverified original $role build preview"
        }
        $ticks=@($rows|Where-Object action -eq 'pause-aligned'|ForEach-Object {$_.pauseTick})
        $pose=@($rows|Where-Object action -eq 'transform-applied')
        if($role -eq 'guest'){
            $retired=@($rows|Where-Object action -eq 'unit-retire-confirmed')
            if($retired.Count -ne 1 -or $retired[0].data.Id -ne 71 -or $retired[0].data.direct -ne $true -or
                $retired[0].localSteps -ne 0){
                throw 'Guest did not confirm the linked enemy retirement exactly once'
            }
            $created=@($rows|Where-Object action -eq 'spawn-instantiated')
            $shown=@($rows|Where-Object action -eq 'spawn-position-applied')
            $visible=@($rows|Where-Object action -eq 'unit-fog-applied')
            $queued=@($rows|Where-Object action -eq 'spawn-ack-queued')
            if($created.Count -ne 1 -or $created[0].data.prefab -ne 19 -or !$created[0].data.linkedBar -or
                $created[0].line -ge $visible[0].line -or $shown.Count -ne 1 -or $visible.Count -ne 1 -or $queued.Count -ne 1 -or
                $shown[0].data.Id -ne 71 -or $shown[0].data.Version -ne 1 -or
                $visible[0].data.Id -ne 71 -or !$visible[0].data.birth -or $queued[0].data.id -ne 71 -or
                $visible[0].line -ge $shown[0].line -or $shown[0].line -ge $queued[0].line){
                throw 'Guest acknowledged the enemy before its initial pose and visibility'
            }
        }
        $matrix=@($rows|Where-Object action -eq 'transform-matrices')
        if($matrix.Count -ne $pose.Count -or ($role -eq 'guest' -and
            ($matrix[0].line -le $pose[0].line -or $matrix[0].data.count -lt 1))){
            throw "Unexpected $role matrix refresh"
        }
        if(($role -eq 'guest' -and $pose.Count -ne 1) -or ($role -eq 'host' -and $pose.Count -ne 0)){
            throw "Unexpected $role transform writes"
        }
        $hits=@($rows|Where-Object {$_.action -eq 'health-drop' -and $_.data.id -eq 71})
        $discovery=@($rows|Where-Object action -eq 'host-units-discovered')
        if($role -eq 'host'){
            if($discovery.Count -ne 3 -or (($discovery|ForEach-Object {$_.data.count}) -join ',') -ne '1,2,1' -or
                ($discovery.data.registered -join ',') -ne '0,1,0' -or ($discovery.data.retired -join ',') -ne '0,0,1' -or
                $discovery[1].line -ge $hits[0].line -or $discovery[2].line -le $hits[0].line){
                throw 'Expected one enemy discovered before the hit and retired after it'
            }
        }elseif($discovery.Count){throw 'Guest enumerated host births'}
        $health=@($rows|Where-Object action -eq 'unit-health-applied')
        if($role -eq 'guest'){
            $enemyHp=@($health|Where-Object {$_.data.id -eq 71})
            if($health.Count -ne 3 -or $enemyHp.Count -ne 2 -or !$enemyHp[0].data.birth -or
                $enemyHp[0].data.Health -ne 100 -or $enemyHp[0].line -ge $queued[0].line -or
                $enemyHp[1].data.birth -or $enemyHp[1].data.Health -ne 75 -or $enemyHp[1].line -ge $hits[0].line -or
                @($health|Where-Object {$_.data.id -eq 42 -and $_.data.Health -eq 40}).Count -ne 1){
                throw 'Guest health does not match the birth, the friendly unit or the host damage'
            }
        }elseif($health.Count){throw 'Host used a replica health writer'}
        $rebuilt=@($rows|Where-Object action -eq 'map-rebuilt')
        $directory=@($rows|Where-Object action -eq 'world-directory')
        $bound=@($rows|Where-Object action -eq 'opening-entities-bound')
        $submitted=@($rows|Where-Object action -eq 'guest-load-submitted')
        if($role -eq 'guest'){
            if($submitted.Count -ne 1 -or $rebuilt.Count -ne 1 -or $submitted[0].line -le $rebuilt[0].line -or
                $submitted[0].line -ge $bound[0].line -or $submitted[0].data.tick -ne 0 -or
                $submitted[0].data.generation -ne $start[0].world){throw 'Guest world was not submitted exactly once under isolation'}
        }elseif($submitted.Count){throw 'Host submitted the guest load'}
        $hostMap=@($rows|Where-Object action -eq 'host-map-verified')
        if($role -eq 'host'){
            if($hostMap.Count -ne 1 -or $hostMap[0].data.count -ne 3 -or $hostMap[0].data.mapped -ne 3 -or
                $hostMap[0].data.tick -ne 0 -or $hostMap[0].line -ge $bound[0].line -or
                $hostMap[0].data.revision -ne $bound[0].data.revision){throw 'Missing frozen host map verification'}
        }elseif($hostMap.Count){throw 'Replica ran host save capture'}
        $released=@($rows|Where-Object action -eq 'opening-entities-released')
        $index=@($rows|Where-Object action -eq 'opening-index-bound')
        $registered=@($rows|Where-Object action -eq 'opening-actors-registered')
        $stagedActors=@($rows|Where-Object action -eq 'replica-bind-actors')
        $display=@($rows|Where-Object action -eq 'replica-display-bound')
        $appliedActors=@($rows|Where-Object action -eq 'replica-actors-applied')
        if($role -eq 'guest'){
            if($display.Count -ne 1 -or $display[0].data.timers -ne 1 -or $display[0].data.bars -ne 1 -or
                $display[0].line -le $stagedActors[0].line -or $display[0].line -ge $appliedActors[0].line -or
                $stagedActors.Count -ne 1 -or $appliedActors.Count -ne 1 -or
                $index[0].line -ge $stagedActors[0].line -or $stagedActors[0].line -ge $appliedActors[0].line -or
                $appliedActors[0].line -ge $registered[0].line -or
                $stagedActors[0].data.generation -ne $appliedActors[0].data.generation -or
                $stagedActors[0].data.revision -ne $appliedActors[0].data.revision){
                throw 'Guest actor mapping was unavailable during the isolated baseline'
            }
        }elseif($display.Count -ne 0 -or $stagedActors.Count -ne 0 -or $appliedActors.Count -ne 0){throw 'Host entered the guest baseline'}
        if($registered.Count -ne 1 -or $registered[0].line -le $index[0].line -or
            $registered[0].line -ge $initialClock[0].line -or $registered[0].data.generation -ne $start[0].world -or
            $registered[0].data.revision -ne $start[0].revision){throw "Wrong $role opening registration"}
        $closed=@($rows|Where-Object action -eq 'opening-index-released')
        $mapping=@($rows|Where-Object action -eq 'replica-mapping-copied')
        if($bound.Count -ne 1 -or $bound[0].data.count -ne 3 -or $released.Count -ne 1 -or
            $index.Count -ne 1 -or $closed.Count -ne 1 -or $index[0].data.count -ne 3 -or $closed[0].data.reads -le 0 -or
            $index[0].line -le $bound[0].line -or $index[0].line -ge $start[0].line -or $closed[0].line -le $released[0].line -or
            $bound[0].line -ge $start[0].line -or $released[0].line -le $start[0].line -or
            ($role -eq 'host' -and $mapping.Count -ne 0) -or
            ($role -eq 'guest' -and ($mapping.Count -ne 1 -or $mapping[0].line -ge $bound[0].line))){
            throw "Unverified $role opening entity lifecycle"
        }
        $crew=@($rows|Where-Object action -eq 'crew-buffers-verified')
        if($crew.Count -ne 2 -or ($crew.data.phase -join ',') -ne 'hello,ready' -or
            ($crew.data.verified -join ',') -ne '1,1' -or $crew[1].line -ge $start[0].line -or $directory[0].data.crew -ne 1){
            throw "Unverified $role passenger identity"
        }
        $prefs=@($rows|Where-Object {$_.action -in 'defense-publish','defense-apply'})
        if(($prefs.data.id -join ',') -ne '42,42,42' -or ($prefs.data.filter -join ',') -ne '1,2,1' -or
            ($prefs.data.version -join ',') -ne '1,2,3' -or
            ($prefs.action -join ',') -ne $(if($role -eq 'host'){'defense-publish,defense-publish,defense-publish'}else{'defense-apply,defense-apply,defense-apply'})){
            throw "Wrong $role attack preferences"
        }
        $inputWindows=@($rows|Where-Object action -eq 'guest-input')
        if(($role -eq 'host' -and $inputWindows.Count -ne 0) -or
            ($role -eq 'guest' -and (($inputWindows.data.mask -join ',') -notmatch '^(7,)?6,7$' -or
                @($inputWindows|Where-Object {$_.data.tick -ne 0}).Count))){
            throw "Invalid $role guest input window"
        }
        $ui=@($rows|Where-Object action -eq 'ui-command')
        $confirmed=@($rows|Where-Object action -eq 'ui-confirm')
        $retired=@($rows|Where-Object action -eq 'ui-command-retired')
        if(($retired.data.Serial -join ',') -ne ($confirmed.data.Serial -join ',') -or
            @($rows|Where-Object action -eq 'ui-retire-failed').Count){throw "Missing $role command retirement"}
        for($i=0;$i -lt $confirmed.Count;$i++){
            if(!$confirmed[$i].data.original -or $confirmed[$i].data.Serial -ne ($i+1) -or
                $confirmed[$i].data.TownRevision -lt 1 -or $confirmed[$i].data.TownRevision -gt 5 -or
                $confirmed[$i].data.TownRevision -gt $confirmed[$i].data.current){
                throw "Invalid $role original event stamp at $i"
            }
            if($confirmed[$i].line -ge $retired[$i].line -or
                ($confirmed[$i].data.queued -and $retired[$i].line -ge $ui[$i].line) -or
                $retired[$i].data.accepted -ne $confirmed[$i].data.queued){throw "Wrong $role retirement order"}
        }
        $accepted=@($ui|Where-Object {$_.data.accepted})
        $pausedInput=@($rows|Where-Object action -eq 'host-paused-input')
        $pausedOrders=@($confirmed|Where-Object {$_.data.hostPaused})
        if($role -eq 'host'){
            if(($pausedInput.data.mask -join ',') -notmatch '^(7,)?6,7$' -or
                $pausedOrders.Count -ne 4 -or @($pausedOrders|Where-Object {$_.data.tick -ne 0}).Count){
                throw "Invalid paused host input"
            }
        }elseif($pausedInput.Count -or $pausedOrders.Count){throw "Guest ran paused host controls"}
        $inStep=@($confirmed|Where-Object {$_.data.hostStep})
        if($role -eq 'host'){
            $sent=@($accepted|Where-Object {$_.data.key -eq 'UnitCommands.UnitSwitchStateCommand'})
            if($inStep.Count -ne 1 -or $sent.Count -ne 1 -or !$inStep[0].data.queued -or
                $sent[0].data.Serial -ne $inStep[0].data.Serial -or
                $sent[0].data.tick -ne (1+$inStep[0].data.tick)){throw "Incorrect host deferral"}
        }elseif($inStep.Count){throw "Guest entered host simulation"}
        if($confirmed.Count -ne $ui.Count -or @($ui|Where-Object {!$_.data.deferred}).Count -or
            ($confirmed.data.Serial -join ',') -ne ($ui.data.Serial -join ',') -or
            @($confirmed|Where-Object {$_.data.queued -and $_.data.depth -ne 1}).Count -or
            @($confirmed|Where-Object {$_.data.queued}).Count -ne $accepted.Count){
            throw "Invalid $role synchronous command handoff"
        }
        for($i=0;$i -lt $confirmed.Count;$i++){
            if($confirmed[$i].line -ge $ui[$i].line){throw "Late $role confirmation"}
        }
        if(@($ui|Where-Object {$_.data.reason -eq 'duplicate-entity'}).Count -ne 1 -or
            $accepted.Count -ne $(if($role -eq 'guest'){11}else{4}) -or
            @($ui|Where-Object {$_.data.reason -eq 'stale-target'}).Count -ne $(if($role -eq 'guest'){1}else{0}) -or
            ($role -eq 'guest' -and (@($accepted|Where-Object {$_.data.key -eq 'TimeControlCommand'}).Count -ne 4 -or
                @($accepted|Where-Object {$_.data.key -eq 'UnitCommands.UnitAttackCommand' -and $_.data.sequence -gt 0}).Count -ne 1 -or
                @($accepted|Where-Object {$_.data.key -eq 'UnitCommands.UnitSwitchStateCommand'}).Count -ne 2))){
            throw "Missing $role input dispatch or replay protection"
        }
        $queues=@($rows|Where-Object action -eq 'host-unit-queue')
        if($role -eq 'host'){
            if(($queues.data.slot -join ',') -ne '0,1,1' -or
                ($queues.data.mode -join ',') -ne $(if($LocalHooks){'0,1,1'}else{'0,0,1'}) -or
                ($queues.data.adapter -join ',') -ne 'False,False,False' -or
                ($queues.data.attackVerified -join ',') -ne 'False,False,True' -or
                ($queues.data.destinationVerified -join ',') -ne 'True,True,False' -or
                @($queues|Where-Object {$null -eq $_.data.ms -or $_.data.ms -lt 0}).Count -or
                ($queues.data.append -join ',') -ne $(if($LocalHooks){'False,True,True'}else{'False,False,True'}) -or
                ($queues.data.Applied -join ',') -ne '1,1,1'){throw "Native movement and attack modes differ"}
        }elseif($queues.Count){throw "Guest submitted a native unit queue"}
        $moves=@($rows|Where-Object action -eq 'movement-submit')
        $orders=@($rows|Where-Object action -eq 'movement-commit')
        if($moves.Count -ne 1 -or $moves[0].data.tick -ne 0 -or $moves[0].data.targets -ne 1 -or
            $moves[0].data.X -ne $(if($role -eq 'guest'){83}else{13}) -or $moves[0].data.Z -ne 4 -or
            $moves[0].data.groups -ne 1 -or $orders.Count -ne $(if($role -eq 'guest'){0}else{2}) -or
            ($role -eq 'host' -and (($orders.data.player -join ',') -ne '0,1' -or
                ($orders.data.X -join ',') -ne '13,83' -or
                @($orders|Where-Object {$_.data.applied -ne 1 -or $_.data.tick -ne 0}).Count))){
            throw "Wrong $role shared movement before resume"
        }
        $buildings=@($rows|Where-Object action -eq 'frozen-buildings-verified')
        $boundBuildings=@($rows|Where-Object action -eq 'opening-buildings-bound')
        if($boundBuildings.Count -ne 1 -or $boundBuildings[0].data.count -ne 1 -or
            $boundBuildings[0].data.revision -ne 1 -or $boundBuildings[0].line -le $buildings[2].line){
            throw "Missing $role opening building binding"
        }
        $localPrefabs=@($rows|Where-Object action -eq 'opening-prefabs')
        $catalog=@($rows|Where-Object action -eq 'building-catalog-verified')
        if($localPrefabs.Count -ne 1 -or $localPrefabs[0].data.types -ne 2 -or
            $localPrefabs[0].line -ge $catalog[0].line){throw "Missing $role local registry"}
        $display=@($rows|Where-Object action -eq 'stock-display-bound')
        if(($role -eq 'guest' -and ($display.Count -ne 1 -or $display[0].data.count -ne 6 -or !$display[0].data.changed)) -or
            ($role -eq 'host' -and $display.Count -ne 0)){throw "Unexpected $role resource display"}
        $stockBind=@($rows|Where-Object action -eq 'stock-bound')
        if(($role -eq 'host' -and ($stockBind.Count -ne 1 -or $stockBind[0].data.count -ne 6)) -or
            ($role -eq 'guest' -and $stockBind.Count -ne 0)){throw "Unexpected $role resource access"}
        $stock=@($rows|Where-Object {$_.action -in 'town-publish','town-apply'})
        $build=@($rows|Where-Object action -eq 'construction')
        $captured=@($rows|Where-Object action -eq 'construction-captured')
        if(($role -eq 'guest' -and $captured.Count -ne 0) -or ($role -eq 'host' -and
            ($captured.Count -ne 2 -or ($captured.data.Id -join ',') -ne '151,152' -or
            ($captured.data.Version -join ',') -ne '2,4' -or ($captured.data.Health -join ',') -ne '43,43' -or
            $captured[0].line -ge $stock[1].line -or $captured[1].line -ge $stock[3].line))){
            throw "Incorrect $role construction capture before publication"
        }
        $removed=@($rows|Where-Object action -eq 'construction-removed')
        if(($role -eq 'host' -and $removed.Count -ne 0) -or ($role -eq 'guest' -and
            ($removed.Count -ne 2 -or ($removed.data.id -join ',') -ne '151,152' -or
            ($removed.data.version -join ',') -ne '3,5' -or $removed[0].line -ge $stock[2].line -or
            $removed[1].line -ge $stock[4].line))){
            throw "Incorrect $role construction retirement before confirmation"
        }
        $placed=@($rows|Where-Object action -eq 'construction-placed')
        if(($role -eq 'host' -and $placed.Count -ne 0) -or ($role -eq 'guest' -and
            ($placed.Count -ne 2 -or ($placed.data.Id -join ',') -ne '151,152' -or
            ($placed.data.Version -join ',') -ne '2,4' -or ($placed.data.facing -join ',') -ne '2,3' -or
            $placed[0].line -ge $stock[1].line -or $placed[1].line -ge $stock[3].line))){
            throw "Incorrect $role building placement before town confirmation"
        }
        if(($stock.data.revision -join ',') -ne '1,2,3,4,5' -or
            @($stock|Where-Object {$_.data.food -ne 30 -or $_.data.iron -ne 4 -or $_.data.souls -ne 1 -or $_.data.money -ne 30}).Count -or
            ($stock.data.wood -join ',') -ne '50,20,50,20,50' -or
            ($stock.data.stone -join ',') -ne '8,6,8,6,8' -or
            ($stock.data.buildings -join ',') -ne '1,2,1,2,1' -or
            ($stock.data.crew -join ',') -ne '1,1,1,1,1' -or
            @($stock|Where-Object {$_.localSteps -ne 0}).Count -or
            ($role -eq 'host' -and (($build.data.slot -join ',') -ne '1,0,0,1' -or
                ($build.data.orientation -join ',') -ne '2,0,3,0' -or $rows[-1].data.rejected -ne 1)) -or
            ($role -eq 'guest' -and $build.Count -ne 0)){
            throw "Incorrect $role cross-player construction or shared refund"
        }
        $town=@($rows|Where-Object {$_.action -in 'town-publish','town-apply' -and $_.data.revision -eq 1})
        if($catalog.Count -ne 1 -or $catalog[0].data.types -ne 1 -or $catalog[0].data.count -ne 1 -or
            $buildings.Count -ne 3 -or ($buildings.data.phase -join ',') -ne 'hello,ready,baseline' -or
            @($buildings|Where-Object {$_.data.count -ne 1}).Count -or $directory[0].data.buildings -ne 1 -or
            $town.Count -ne 1 -or $town[0].data.buildings -ne 1 -or $town[0].line -le $buildings[2].line){
            throw "Mismatched $role frozen building or first town revision"
        }
        if($start.Count -ne 1 -or $null -eq $start[0].frozenTick -or $start[0].frozenTick -ne 0 -or
            $start[0].pair -notmatch '^[a-f0-9]{12}$' -or
            $checks.Count -ne 2 -or $checks[0].data.phase -ne 'hello' -or $checks[1].data.phase -ne 'ready' -or
            $checks[0].data.count -ne 1 -or $checks[1].data.count -ne 1 -or $directory.Count -ne 1 -or
            @($rows|Where-Object {$_.role -ne $role -or $_.action -eq 'failure' -or
                ($_.pair -and $_.pair -ne $start[0].pair) -or ($role -eq 'guest' -and $_.localSteps -ne 0)}).Count -or
            $rows[-1].action -ne 'closed' -or $rows[-1].data.retirements -ne 1 -or
            ($ticks -join ',') -ne ($aligned -join ',') -or $hits.Count -ne 1 -or
            $hits[0].data.before -ne 100 -or $hits[0].data.after -ne 75 -or
            ($role -eq 'host' -and $rebuilt.Count -ne 0) -or
            ($role -eq 'guest' -and ($rebuilt.Count -ne 1 -or $rebuilt[0].data.Elements -ne $directory[0].data.Elements))){
            throw "Inconsistent $role map, handoff or combat trace"
        }
        $summary+=[pscustomobject]@{Role=$role;Epoch=$start[0].epoch;Revision=$start[0].revision;Pair=$start[0].pair
            MapBytes=$directory[0].data.bytes;Rebuilds=$rebuilt.Count;FrozenTick=$start[0].frozenTick
            Buildings=$town[0].data.buildings;BuildingChecks=$buildings.Count
            Defense=$prefs.data.filter;AcceptedInputs=$accepted.Count;Wood=$stock.data.wood;Stone=$stock.data.stone;TownRevisions=$stock.Count
            FogChecks=$fog.Count;FogCells=$fog[0].data.cells;FogUploads=$uploads.Count
            UnitChecks=$checks.Count;PauseTicks=$ticks;Damage=$hits[0].data;LocalSteps=$rows[-1].localSteps
            MovementModes=@($orders | ForEach-Object {$_.data.mode})
            Retirements=$rows[-1].data.retirements}
    }
    foreach($field in 'Epoch','Revision','Pair','MapBytes'){
        if($summary[0].$field -ne $summary[1].$field){throw "Process traces disagree on $field"}
    }
    $summary|ConvertTo-Json -Depth 4|Set-Content -LiteralPath (Join-Path $out 'verified-pair.json') -Encoding UTF8
    Write-Output ("Confirmed both peer ticks "+($aligned -join ','))
}
if($Members){Add-Content -LiteralPath $result -Value $audit}
