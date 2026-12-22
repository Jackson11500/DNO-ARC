param([string]$ReferenceRoot = '', [switch]$Test, [switch]$Network)
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
if (!$ReferenceRoot) { $ReferenceRoot = Join-Path $repo 'reference\v5\references' }
$refs = (Resolve-Path -LiteralPath $ReferenceRoot).Path
$base = Join-Path $repo 'vendor\upstream'
$out = Join-Path $repo 'artifacts\build'
$tools = Join-Path $out 'tools'
$final = Join-Path $out 'mod'
$scene = Join-Path $out 'scene'
$presentation = Join-Path $out 'presentation'
$compatibility = Join-Path $out 'compatibility'
New-Item -ItemType Directory -Path $compatibility -Force | Out-Null
New-Item -ItemType Directory -Path $presentation -Force | Out-Null
foreach ($dir in @($out,$tools,$final,$scene,'menu','campaign','port','history','six','configured','open' | ForEach-Object { if ([IO.Path]::IsPathRooted($_)) { $_ } else { Join-Path $out $_ } })) { New-Item -ItemType Directory -Path $dir -Force | Out-Null }
$lock = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'vendor-lock.json') -Raw | ConvertFrom-Json
foreach ($entry in $lock.Files) { if ((Get-FileHash -LiteralPath (Join-Path $repo $entry.Path)).Hash -ne $entry.SHA256) { throw ('Vendor input changed: ' + $entry.Path) } }
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$netstandard = Join-Path (Split-Path $csc -Parent) 'netstandard.dll'
$cecil = Join-Path $repo 'vendor\tools\Mono.Cecil.dll'
Copy-Item -LiteralPath $cecil -Destination $tools -Force
function Run([string]$program, [string[]]$arguments) { & $program @arguments; if ($LASTEXITCODE -ne 0) { throw "Build failed: $program" } }
function Compile([string]$name, [string[]]$source, [string[]]$references=@(), [switch]$Library, [switch]$Unsafe) {
    $args = @('/nologo','/optimize+',('/out:'+(Join-Path $tools $name)))
    if ($name -eq 'DnoCoop.Il2Cpp.dll') { $args += @('/codepage:65001','/noconfig','/nostdlib') }
    if ($Library) { $args += '/target:library' }; if ($Unsafe) { $args += '/unsafe' }
    $args += @($references | ForEach-Object { '/r:'+$_ })
    $args += @($source | ForEach-Object { Join-Path $repo ('src\'+$_) })
    Run $csc $args
}
function Tool([string]$name, [string[]]$arguments) { Run (Join-Path $tools ($name+'.exe')) $arguments }
$gameRefs = @('DNO.Main.dll','UnityEngine.CoreModule.dll','Unity.Entities.dll','Unity.Collections.dll','Unity.Mathematics.dll') | ForEach-Object { Join-Path $refs $_ }
Compile 'MenuMapCache.dll' @('Menu\MenuMapCache.cs') -Library
Compile 'Menu.exe' @('Menu\PatchAdapter.cs') @($cecil)
$menu = Join-Path $out 'menu\DnoCoop.GameAdapter.dll'
Tool 'Menu' @((Join-Path $base 'DnoCoop.GameAdapter.dll'),(Join-Path $tools 'MenuMapCache.dll'),$menu,$refs)
Compile 'CampaignMenuExtension.dll' @('Campaign\CampaignMenuExtension.cs') ($gameRefs+@($menu,(Join-Path $base 'DnoCoop.Core.dll'),$netstandard)) -Library
Compile 'Campaign.exe' @('Campaign\CecilMerge.cs','Campaign\PatchCampaign.cs') @($cecil)
$campaign = Join-Path $out 'campaign\DnoCoop.GameAdapter.dll'
Tool 'Campaign' @($menu,(Join-Path $tools 'CampaignMenuExtension.dll'),$campaign,$refs,$base)
Compile 'Port.exe' @('Connection\PatchPort.cs') @($cecil)
$port = Join-Path $out 'port\DnoCoop.Runtime.dll'
Tool 'Port' @((Join-Path $base 'DnoCoop.Runtime.dll'),$port,$refs,$base)
Compile 'ConnectionHistory.dll' @('Connection\ConnectionHistory.cs') -Library
Compile 'History.exe' @('Connection\CecilMerge.cs','Connection\PatchHistory.cs') @($cecil)
$history = Join-Path $out 'history\DnoCoop.Runtime.dll'
Tool 'History' @($port,(Join-Path $tools 'ConnectionHistory.dll'),$history,$base,$refs)
Compile 'Capacity.exe' @('Connection\PatchSix.cs') @($cecil)
$six = Join-Path $out 'six'
Tool 'Capacity' @((Join-Path $base 'DnoCoop.Core.dll'),(Join-Path $base 'DnoCoop.Transport.dll'),$campaign,$history,$six,$base,$refs)
Compile 'Config.exe' @('Connection\PatchConfig.cs') @($cecil)
$configured = Join-Path $out 'configured'
Tool 'Config' @($six,$configured,$base,$refs)
Compile 'OpenRoomSettings.dll' @('OpenRoom\OpenRoomSettings.cs') @((Join-Path $configured 'DnoCoop.GameAdapter.dll'),$netstandard) -Library
Compile 'OpenRoom.exe' @('OpenRoom\CecilMerge.cs','OpenRoom\PatchOpenRoom.cs') @($cecil)
$open = Join-Path $out 'open'
Tool 'OpenRoom' @($configured,(Join-Path $tools 'OpenRoomSettings.dll'),$open,$base,$refs)
$networkStage = Join-Path $out 'network'
Compile 'NetworkAddressPolicy.dll' @('Connection\NetworkAddressPolicy.cs') @((Join-Path $open 'DnoCoop.Transport.dll'),$netstandard) -Library
Compile 'Network.exe' @('Scene\CecilMerge.cs','Connection\PatchNetwork.cs') @($cecil)
Tool 'Network' @($open,(Join-Path $tools 'NetworkAddressPolicy.dll'),$networkStage,$base,$refs)
Compile 'Scene.exe' @('Scene\CecilMerge.cs','Scene\PatchScene.cs') @($cecil)
Compile 'SceneSync.dll' @('Scene\SceneSync.cs') @((Join-Path $open 'DnoCoop.Core.dll'),$netstandard) -Library
Tool 'Scene' @('core',(Join-Path $networkStage 'DnoCoop.Core.dll'),(Join-Path $tools 'SceneSync.dll'),$scene,$refs,$networkStage)
$sceneRefs = @(Get-ChildItem -LiteralPath $refs -Filter *.dll | Where-Object { $_.Name -notlike 'DnoCoop.*' -and $_.Name -notin @('mscorlib.dll','netstandard.dll','System.dll') -and $_.Name -notlike 'System.*' -and $_.Name -notlike 'Microsoft.*' -and $_.Name -notlike 'Mono.*' } | ForEach-Object { $_.FullName })
Compile 'SceneWorld.dll' @('Scene\SceneWorld.cs','Scene\FairyPresentation.cs') ($sceneRefs+@((Join-Path $scene 'DnoCoop.Core.dll'),(Join-Path $networkStage 'DnoCoop.GameAdapter.dll'),$netstandard)) -Library -Unsafe
Tool 'Scene' @('adapter',(Join-Path $networkStage 'DnoCoop.GameAdapter.dll'),(Join-Path $tools 'SceneWorld.dll'),$scene,$refs,$networkStage)
Tool 'Scene' @('runtime',(Join-Path $networkStage 'DnoCoop.Runtime.dll'),(Join-Path $tools 'SceneWorld.dll'),$scene,$refs,$networkStage)
Copy-Item -LiteralPath (Join-Path $networkStage 'DnoCoop.Transport.dll') -Destination $scene -Force
# Presentation is local only and does not enable the paused Input module.
Compile 'LocalPresentation.dll' @('Presentation\LocalPresentation.cs') ($sceneRefs+@((Join-Path $scene 'DnoCoop.Core.dll'),(Join-Path $scene 'DnoCoop.GameAdapter.dll'),$netstandard)) -Library
Compile 'Presentation.exe' @('Scene\CecilMerge.cs','Presentation\PatchPresentation.cs') @($cecil)
Tool 'Presentation' @('adapter',(Join-Path $scene 'DnoCoop.GameAdapter.dll'),(Join-Path $tools 'LocalPresentation.dll'),$presentation,$scene,$refs)
Tool 'Presentation' @('runtime',(Join-Path $scene 'DnoCoop.Runtime.dll'),(Join-Path $presentation 'DnoCoop.GameAdapter.dll'),$presentation,$scene,$refs)
# Input fixes are paused by the user and deliberately excluded from this release.
$tactical = Join-Path $out 'tactical'
Compile 'TacticalPresentation.dll' @('Tactical\TacticalPresentation.cs','Tactical\CrewBuffer.cs') ($sceneRefs+@((Join-Path $scene 'DnoCoop.Core.dll'),(Join-Path $presentation 'DnoCoop.GameAdapter.dll'),$netstandard)) -Library -Unsafe
Compile 'Tactical.exe' @('Scene\CecilMerge.cs','Tactical\PatchTactical.cs') @($cecil)
Tool 'Tactical' @('adapter',(Join-Path $presentation 'DnoCoop.GameAdapter.dll'),(Join-Path $tools 'TacticalPresentation.dll'),$tactical,$presentation,$scene,$refs)
Compile 'TacticalSession.dll' @('Tactical\PingWire.cs','Tactical\TacticalSession.cs') ($sceneRefs+@((Join-Path $scene 'DnoCoop.Core.dll'),(Join-Path $scene 'DnoCoop.Transport.dll'),(Join-Path $tactical 'DnoCoop.GameAdapter.dll'),$netstandard)) -Library
Tool 'Tactical' @('runtime',(Join-Path $presentation 'DnoCoop.Runtime.dll'),(Join-Path $tools 'TacticalSession.dll'),$tactical,$tactical,$presentation,$scene,$refs)
$disband = Join-Path $out 'disband'
Compile 'DisbandActions.exe' @('DisbandActions\PatchDisbandActions.cs') @($cecil)
Tool 'DisbandActions' @((Join-Path $tactical 'DnoCoop.GameAdapter.dll'),(Join-Path $disband 'DnoCoop.GameAdapter.dll'),$refs,$scene,$base)
$recovery = Join-Path $out 'recovery'
Compile 'ConstructionRollback.dll' @('Recovery\ConstructionRollback.cs') -Library
Compile 'Recovery.exe' @('Scene\CecilMerge.cs','Recovery\PatchRecovery.cs') @($cecil)
Tool 'Recovery' @((Join-Path $disband 'DnoCoop.GameAdapter.dll'),(Join-Path $tools 'ConstructionRollback.dll'),$recovery,$refs,$disband,$scene,$base)
$nativeOverlay = Join-Path $out 'native-overlay'
Compile 'NativeConstructionOverlay.dll' @('NativeOverlay\NativeConstructionOverlay.cs') ($sceneRefs+@((Join-Path $scene 'DnoCoop.Core.dll'),(Join-Path $recovery 'DnoCoop.GameAdapter.dll'),$netstandard)) -Library -Unsafe
Compile 'NativeOverlay.exe' @('Scene\CecilMerge.cs','NativeOverlay\PatchNativeOverlay.cs') @($cecil)
Tool 'NativeOverlay' @((Join-Path $recovery 'DnoCoop.GameAdapter.dll'),(Join-Path $tools 'NativeConstructionOverlay.dll'),(Join-Path $nativeOverlay 'DnoCoop.GameAdapter.dll'),$refs,$recovery,$scene,$base)
$checkpoint = Join-Path $out 'checkpoint-safety'
Compile 'CheckpointCrewValidation.dll' @('CheckpointValidation\CheckpointCrewValidation.cs') @((Join-Path $refs 'Newtonsoft.Json.dll'),$netstandard) -Library
Compile 'CheckpointValidation.exe' @('Scene\CecilMerge.cs','CheckpointValidation\PatchCheckpointValidation.cs') @($cecil)
Tool 'CheckpointValidation' @((Join-Path $nativeOverlay 'DnoCoop.GameAdapter.dll'),(Join-Path $tools 'CheckpointCrewValidation.dll'),(Join-Path $checkpoint 'DnoCoop.GameAdapter.dll'),$refs,$nativeOverlay,$scene,$base)
Compile 'CheckpointSafety.exe' @('CheckpointSafety\PatchCheckpointSafety.cs') @($cecil)
Tool 'CheckpointSafety' @((Join-Path $tactical 'DnoCoop.Runtime.dll'),$checkpoint,$checkpoint,$scene,$refs,$base)
$cinematic = Join-Path $out 'cinematic'
Compile 'CinematicDiagnostics.dll' @('CinematicFix\CinematicDiagnostics.cs') ($sceneRefs+@((Join-Path $scene 'DnoCoop.Core.dll'),(Join-Path $checkpoint 'DnoCoop.GameAdapter.dll'),$netstandard)) -Library
Compile 'CinematicDiagnostics.exe' @('Scene\CecilMerge.cs','CinematicFix\PatchCinematicDiagnostics.cs','CinematicFix\PatchCinematicPause.cs') @($cecil)
Tool 'CinematicDiagnostics' @('adapter',(Join-Path $checkpoint 'DnoCoop.GameAdapter.dll'),(Join-Path $tools 'CinematicDiagnostics.dll'),$cinematic,$checkpoint,$scene,$refs,$base)
Tool 'CinematicDiagnostics' @('runtime',(Join-Path $checkpoint 'DnoCoop.Runtime.dll'),(Join-Path $cinematic 'DnoCoop.GameAdapter.dll'),$cinematic,$cinematic,$checkpoint,$scene,$refs,$base)
# Shared lobby controls remain host-authoritative; presentation does not run native solo setup.
$lobbyPresentation = Join-Path $out 'lobby-presentation'
Compile 'LobbyPerkPresentation.dll' @('LobbyPresentation\LobbyPerkPresentation.cs') ($sceneRefs+@((Join-Path $scene 'DnoCoop.Core.dll'),(Join-Path $cinematic 'DnoCoop.GameAdapter.dll'),$netstandard)) -Library
Compile 'LobbyPresentation.exe' @('Scene\CecilMerge.cs','LobbyPresentation\PatchLobbyPresentation.cs') @($cecil)
Tool 'LobbyPresentation' @('adapter',(Join-Path $cinematic 'DnoCoop.GameAdapter.dll'),(Join-Path $tools 'LobbyPerkPresentation.dll'),$lobbyPresentation,$refs,$scene,$cinematic,$base)
Tool 'LobbyPresentation' @('runtime',(Join-Path $cinematic 'DnoCoop.Runtime.dll'),(Join-Path $lobbyPresentation 'DnoCoop.GameAdapter.dll'),$lobbyPresentation,$refs,$scene,$lobbyPresentation,$cinematic,$base)
$lobbyDifficulty = Join-Path $out 'lobby-difficulty'
Compile 'LobbyDifficultyHelper.dll' @('LobbyDifficulty\LobbyDifficulty.cs') ($sceneRefs+@((Join-Path $scene 'DnoCoop.Core.dll'),(Join-Path $lobbyPresentation 'DnoCoop.GameAdapter.dll'),$netstandard)) -Library
Compile 'LobbyDifficulty.exe' @('Scene\CecilMerge.cs','LobbyDifficulty\PatchLobbyDifficulty.cs') @($cecil)
Tool 'LobbyDifficulty' @('adapter',(Join-Path $lobbyPresentation 'DnoCoop.GameAdapter.dll'),(Join-Path $tools 'LobbyDifficultyHelper.dll'),$lobbyDifficulty,$refs,$lobbyPresentation,$scene,$base)
Tool 'LobbyDifficulty' @('runtime',(Join-Path $lobbyPresentation 'DnoCoop.Runtime.dll'),(Join-Path $lobbyDifficulty 'DnoCoop.GameAdapter.dll'),$lobbyDifficulty,$refs,$lobbyDifficulty,$scene,$base)
$movieMenu = Join-Path $out 'movie-menu'
Compile 'MovieGalleryHelper.dll' @('MovieMenu\MovieGallery.cs') (($sceneRefs+@((Join-Path $refs 'Unity.Addressables.dll'),(Join-Path $scene 'DnoCoop.Core.dll'),(Join-Path $lobbyDifficulty 'DnoCoop.GameAdapter.dll'),$netstandard)) | Select-Object -Unique) -Library
Compile 'MovieMenu.exe' @('Scene\CecilMerge.cs','MovieMenu\PatchMovieMenu.cs') @($cecil)
Tool 'MovieMenu' @((Join-Path $lobbyDifficulty 'DnoCoop.GameAdapter.dll'),(Join-Path $tools 'MovieGalleryHelper.dll'),(Join-Path $movieMenu 'DnoCoop.GameAdapter.dll'),$refs,$lobbyDifficulty,$scene,$base)
$lobbyEditing = Join-Path $out 'lobby-editing'
Compile 'LobbyEditingTransport.dll' @('LobbyEditing\LobbyEditWire.cs','LobbyEditing\LobbyEditingTransport.cs') @((Join-Path $scene 'DnoCoop.Core.dll'),(Join-Path $scene 'DnoCoop.Transport.dll'),(Join-Path $base 'LiteNetLib.dll'),$netstandard) -Library
Compile 'LobbyEditing.exe' @('Scene\CecilMerge.cs','LobbyEditing\PatchLobbyEditing.cs') @($cecil)
Tool 'LobbyEditing' @('transport',(Join-Path $scene 'DnoCoop.Transport.dll'),(Join-Path $tools 'LobbyEditingTransport.dll'),(Join-Path $lobbyEditing 'DnoCoop.Transport.dll'),$refs,$scene,$base)
Compile 'LobbyEditingRuntime.dll' @('LobbyEditing\LobbyEditingRuntime.cs') ($sceneRefs+@((Join-Path $scene 'DnoCoop.Core.dll'),(Join-Path $lobbyEditing 'DnoCoop.Transport.dll'),(Join-Path $movieMenu 'DnoCoop.GameAdapter.dll'),$netstandard)) -Library
Tool 'LobbyEditing' @('runtime',(Join-Path $lobbyDifficulty 'DnoCoop.Runtime.dll'),(Join-Path $tools 'LobbyEditingRuntime.dll'),(Join-Path $lobbyEditing 'DnoCoop.Runtime.dll'),$refs,$lobbyEditing,$movieMenu,$lobbyDifficulty,$scene,$base)
$rallyControls = Join-Path $out 'rally-controls'
Compile 'RallyControls.exe' @('RallyControls\PatchRallyControls.cs') @($cecil)
Tool 'RallyControls' @((Join-Path $movieMenu 'DnoCoop.GameAdapter.dll'),(Join-Path $rallyControls 'DnoCoop.GameAdapter.dll'),$refs,$movieMenu,$lobbyDifficulty,$scene,$base)
$sessionControls = Join-Path $out 'session-controls'
Compile 'SessionControls.exe' @('SessionControls\PatchSessionControls.cs','SessionControls\PatchPausedConstruction.cs') @($cecil)
Tool 'SessionControls' @((Join-Path $scene 'DnoCoop.Core.dll'),(Join-Path $lobbyEditing 'DnoCoop.Runtime.dll'),$sessionControls,$rallyControls,$lobbyEditing,$scene,$refs,$base)
$startAudit = Join-Path $out 'start-settings-audit'
$groundAttack = Join-Path $out 'ground-attack'
Compile 'GroundAttackProtocol.dll' @('GroundAttack\GroundAttackProtocol.cs') @((Join-Path $sessionControls 'DnoCoop.Core.dll'),$netstandard) -Library
Compile 'GroundAttack.exe' @('Scene\CecilMerge.cs','GroundAttack\PatchGroundAttack.cs') @($cecil)
Tool 'GroundAttack' @('core',(Join-Path $sessionControls 'DnoCoop.Core.dll'),(Join-Path $tools 'GroundAttackProtocol.dll'),$groundAttack,$sessionControls,$rallyControls,$refs,$base)
Compile 'GroundAttackHelper.dll' @('GroundAttack\GroundAttack.cs') ($sceneRefs+@((Join-Path $groundAttack 'DnoCoop.Core.dll'),(Join-Path $rallyControls 'DnoCoop.GameAdapter.dll'),$netstandard)) -Library -Unsafe
Tool 'GroundAttack' @('adapter',(Join-Path $rallyControls 'DnoCoop.GameAdapter.dll'),(Join-Path $tools 'GroundAttackHelper.dll'),$groundAttack,$groundAttack,$rallyControls,$sessionControls,$refs,$base)
$pausePresentation = Join-Path $out 'pause-presentation'
Compile 'PausedHudInput.dll' @('PausePresentation\PausedHudInput.cs') ($sceneRefs+@((Join-Path $groundAttack 'DnoCoop.Core.dll'),(Join-Path $groundAttack 'DnoCoop.GameAdapter.dll'),$netstandard)) -Library -Unsafe
Compile 'PausePresentation.exe' @('Scene\CecilMerge.cs','PausePresentation\PatchPausePresentation.cs') @($cecil)
Tool 'PausePresentation' @((Join-Path $groundAttack 'DnoCoop.GameAdapter.dll'),(Join-Path $tools 'PausedHudInput.dll'),(Join-Path $pausePresentation 'DnoCoop.GameAdapter.dll'),$groundAttack,$refs,$base)
$pauseOperations = Join-Path $out 'pause-operations'
Compile 'PauseOperationsHelper.dll' @('PauseOperations\PauseOperations.cs','PauseOperations\NativeLimitedJob.cs') ($sceneRefs+@((Join-Path $groundAttack 'DnoCoop.Core.dll'),(Join-Path $pausePresentation 'DnoCoop.GameAdapter.dll'),$netstandard)) -Library -Unsafe
Compile 'PauseOperations.exe' @('Scene\CecilMerge.cs','PauseOperations\PatchPauseOperations.cs') @($cecil)
Tool 'PauseOperations' @('adapter',(Join-Path $pausePresentation 'DnoCoop.GameAdapter.dll'),(Join-Path $tools 'PauseOperationsHelper.dll'),$pauseOperations,$pausePresentation,$groundAttack,$refs,$base)
Compile 'StartSettingsAuditHelper.dll' @('StartSettingsAudit\StartSettingsAudit.cs') ($sceneRefs+@((Join-Path $groundAttack 'DnoCoop.Core.dll'),(Join-Path $pauseOperations 'DnoCoop.GameAdapter.dll'),$netstandard)) -Library
Compile 'StartSettingsAudit.exe' @('Scene\CecilMerge.cs','StartSettingsAudit\PatchStartSettingsAudit.cs') @($cecil)
Tool 'StartSettingsAudit' @('adapter',(Join-Path $pauseOperations 'DnoCoop.GameAdapter.dll'),(Join-Path $tools 'StartSettingsAuditHelper.dll'),$startAudit,$pauseOperations,$pausePresentation,$groundAttack,$refs,$rallyControls,$sessionControls,$base)
Tool 'StartSettingsAudit' @('runtime',(Join-Path $sessionControls 'DnoCoop.Runtime.dll'),(Join-Path $startAudit 'DnoCoop.GameAdapter.dll'),$startAudit,$startAudit,$groundAttack,$refs,$sessionControls,$lobbyEditing,$base)
$peerPresence = Join-Path $out 'peer-presence'
Compile 'PeerPresenceHelper.dll' @('PeerPresence\PresenceWire.cs','PeerPresence\PresenceSession.cs','PeerPresence\PresencePresentation.cs') ($sceneRefs+@((Join-Path $groundAttack 'DnoCoop.Core.dll'),(Join-Path $lobbyEditing 'DnoCoop.Transport.dll'),(Join-Path $startAudit 'DnoCoop.GameAdapter.dll'),$netstandard)) -Library
Compile 'PeerPresence.exe' @('Scene\CecilMerge.cs','PeerPresence\PatchPeerPresence.cs') @($cecil)
Tool 'PeerPresence' @('runtime',(Join-Path $startAudit 'DnoCoop.Runtime.dll'),(Join-Path $tools 'PeerPresenceHelper.dll'),(Join-Path $peerPresence 'DnoCoop.Runtime.dll'),$startAudit,$groundAttack,$lobbyEditing,$refs,$base)
$rotation = Join-Path $out 'rotation'
Compile 'RotationHelper.dll' @('Rotation\ConstructionRotation.cs') ($sceneRefs+@((Join-Path $groundAttack 'DnoCoop.Core.dll'),(Join-Path $startAudit 'DnoCoop.GameAdapter.dll'),$netstandard)) -Library
Compile 'Rotation.exe' @('Scene\CecilMerge.cs','Rotation\PatchRotation.cs') @($cecil)
Tool 'Rotation' @((Join-Path $startAudit 'DnoCoop.GameAdapter.dll'),(Join-Path $peerPresence 'DnoCoop.Runtime.dll'),(Join-Path $tools 'RotationHelper.dll'),$rotation,$groundAttack,$lobbyEditing,$refs,$base)
$soulMine = Join-Path $out 'soul-mine'
Compile 'SoulMine.exe' @('SoulMine\PatchSoulMine.cs') @($cecil)
Tool 'SoulMine' @((Join-Path $rotation 'DnoCoop.GameAdapter.dll'),(Join-Path $soulMine 'DnoCoop.GameAdapter.dll'),$refs,$groundAttack)
$targeting = Join-Path $out 'targeting'
Compile 'TargetingHelper.dll' @('Targeting\UnitTargeting.cs') ($sceneRefs+@((Join-Path $groundAttack 'DnoCoop.Core.dll'),(Join-Path $soulMine 'DnoCoop.GameAdapter.dll'),$netstandard)) -Library
Compile 'Targeting.exe' @('Scene\CecilMerge.cs','Targeting\PatchTargeting.cs') @($cecil)
Tool 'Targeting' @((Join-Path $soulMine 'DnoCoop.GameAdapter.dll'),(Join-Path $tools 'TargetingHelper.dll'),(Join-Path $targeting 'DnoCoop.GameAdapter.dll'),$groundAttack,$refs,$base)
$movieSync = Join-Path $out 'movie-sync'
Compile 'MovieSync.exe' @('Scene\CecilMerge.cs','MovieSync\PatchMovieSync.cs') @($cecil)
Tool 'MovieSync' @('core',(Join-Path $groundAttack 'DnoCoop.Core.dll'),'-',(Join-Path $movieSync 'DnoCoop.Core.dll'),$groundAttack,$refs,$base)
Compile 'MovieTrafficHelper.dll' @('MovieSync\MovieTraffic.cs') @((Join-Path $movieSync 'DnoCoop.Core.dll'),$netstandard) -Library
Tool 'MovieSync' @('adapter',(Join-Path $targeting 'DnoCoop.GameAdapter.dll'),(Join-Path $tools 'MovieTrafficHelper.dll'),(Join-Path $movieSync 'DnoCoop.GameAdapter.dll'),$movieSync,$refs,$targeting,$base)
$fogCompression = Join-Path $out 'fog-compression'
Compile 'FogWire.dll' @('FogCompression\FogWire.cs') @((Join-Path $movieSync 'DnoCoop.Core.dll'),$netstandard) -Library
Compile 'FogCompression.exe' @('Scene\CecilMerge.cs','FogCompression\PatchFogCompression.cs') @($cecil)
Tool 'FogCompression' @((Join-Path $movieSync 'DnoCoop.Core.dll'),(Join-Path $tools 'FogWire.dll'),(Join-Path $fogCompression 'DnoCoop.Core.dll'),$movieSync,$refs,$base)
$finale = Join-Path $out 'finale-infantry'
Compile 'FinaleInfantryHelper.dll' @('FinaleInfantry\FinaleInfantry.cs') ($sceneRefs+@((Join-Path $fogCompression 'DnoCoop.Core.dll'),(Join-Path $movieSync 'DnoCoop.GameAdapter.dll'),$netstandard)) -Library
Compile 'FinaleInfantry.exe' @('Scene\CecilMerge.cs','FinaleInfantry\PatchFinaleInfantry.cs') @($cecil)
Tool 'FinaleInfantry' @((Join-Path $movieSync 'DnoCoop.GameAdapter.dll'),(Join-Path $tools 'FinaleInfantryHelper.dll'),(Join-Path $finale 'DnoCoop.GameAdapter.dll'),$fogCompression,$movieSync,$refs,$base)
$checkpointEncoding = Join-Path $out 'checkpoint-encoding'
Compile 'CheckpointEncodingHelper.dll' @('CheckpointEncoding\CheckpointEncoding.cs') @((Join-Path $refs 'Newtonsoft.Json.dll'),(Join-Path $finale 'DnoCoop.GameAdapter.dll'),(Join-Path $fogCompression 'DnoCoop.Core.dll'),$netstandard) -Library
Compile 'CheckpointEncoding.exe' @('Scene\CecilMerge.cs','CheckpointEncoding\PatchCheckpointEncoding.cs') @($cecil)
Tool 'CheckpointEncoding' @((Join-Path $finale 'DnoCoop.GameAdapter.dll'),(Join-Path $tools 'CheckpointEncodingHelper.dll'),(Join-Path $checkpointEncoding 'DnoCoop.GameAdapter.dll'),$fogCompression,$finale,$refs,$base)
$checkpointFog = Join-Path $out 'checkpoint-fog'
Compile 'CheckpointFogHelper.dll' @('CheckpointFog\CheckpointFog.cs') @((Join-Path $checkpointEncoding 'DnoCoop.GameAdapter.dll'),(Join-Path $fogCompression 'DnoCoop.Core.dll'),(Join-Path $refs 'Newtonsoft.Json.dll'),$netstandard) -Library
Compile 'CheckpointFog.exe' @('Scene\CecilMerge.cs','CheckpointFog\PatchCheckpointFog.cs') @($cecil)
Tool 'CheckpointFog' @((Join-Path $checkpointEncoding 'DnoCoop.GameAdapter.dll'),(Join-Path $tools 'CheckpointFogHelper.dll'),(Join-Path $checkpointFog 'DnoCoop.GameAdapter.dll'),$fogCompression,$checkpointEncoding,$refs,$base)
$resident = Join-Path $out 'resident-capture'
Compile 'ResidentScratch.dll' @('ResidentCapture\ResidentScratch.cs') @((Join-Path $fogCompression 'DnoCoop.Core.dll'),$netstandard) -Library
Compile 'ResidentCapture.exe' @('Scene\CecilMerge.cs','ResidentCapture\PatchResidentCapture.cs') @($cecil)
Tool 'ResidentCapture' @((Join-Path $checkpointFog 'DnoCoop.GameAdapter.dll'),(Join-Path $tools 'ResidentScratch.dll'),(Join-Path $resident 'DnoCoop.GameAdapter.dll'),$fogCompression,$checkpointFog,$refs,$base)
$packetBuffers = Join-Path $out 'packet-buffers'
Compile 'PacketBufferHelper.dll' @('PacketBuffers\PacketBuffers.cs') @((Join-Path $fogCompression 'DnoCoop.Core.dll'),$netstandard) -Library
Compile 'PacketBuffers.exe' @('Scene\CecilMerge.cs','PacketBuffers\PatchPacketBuffers.cs') @($cecil)
Tool 'PacketBuffers' @((Join-Path $fogCompression 'DnoCoop.Core.dll'),(Join-Path $tools 'PacketBufferHelper.dll'),(Join-Path $packetBuffers 'DnoCoop.Core.dll'),$fogCompression,$refs,$base)
$interpolation = Join-Path $out 'interpolation-history'
Compile 'InterpolationHistory.exe' @('InterpolationHistory\PatchInterpolationHistory.cs') @($cecil)
Tool 'InterpolationHistory' @((Join-Path $resident 'DnoCoop.GameAdapter.dll'),(Join-Path $interpolation 'DnoCoop.GameAdapter.dll'),$packetBuffers,$resident,$refs,$base)
Compile 'Compatibility.exe' @('Compatibility\PatchCompatibility.cs') @($cecil)
Tool 'Compatibility' @((Join-Path $interpolation 'DnoCoop.GameAdapter.dll'),$compatibility,$packetBuffers,$interpolation,$refs,$base)
Tool 'Compatibility' @((Join-Path $rotation 'DnoCoop.Runtime.dll'),$compatibility,$packetBuffers,$interpolation,$targeting,$rotation,$groundAttack,$lobbyEditing,$refs,$sessionControls,$rallyControls,$scene,$base)
Copy-Item -LiteralPath (Join-Path $compatibility 'DnoCoop.GameAdapter.dll') -Destination $final -Force
Copy-Item -LiteralPath (Join-Path $packetBuffers 'DnoCoop.Core.dll') -Destination $final -Force
Copy-Item -LiteralPath (Join-Path $lobbyEditing 'DnoCoop.Transport.dll') -Destination $final -Force
foreach ($name in @('DnoCoop.Diagnostics.dll','DnoCoop.Preloader.dll','LiteNetLib.dll')) { Copy-Item -LiteralPath (Join-Path $base $name) -Destination $final -Force }
Compile 'SteamFriendsBridge.dll' @('Steam\SteamWire.cs','Steam\SteamPipe.cs','Steam\SteamFriendsBridge.cs') ($sceneRefs+@((Join-Path $final 'DnoCoop.Core.dll'),(Join-Path $final 'DnoCoop.Transport.dll'),(Join-Path $final 'DnoCoop.GameAdapter.dll'),$netstandard)) -Library
Compile 'Steam.exe' @('Scene\CecilMerge.cs','Steam\PatchSteam.cs') @($cecil)
Tool 'Steam' @((Join-Path $compatibility 'DnoCoop.Runtime.dll'),(Join-Path $tools 'SteamFriendsBridge.dll'),(Join-Path $final 'DnoCoop.Runtime.dll'),$final,$refs)
$il = Join-Path $out 'il2cpp'
New-Item -ItemType Directory -Path $il -Force | Out-Null
. (Join-Path $PSScriptRoot 'Il2CppReferences.ps1')
Compile 'DnoCoop.Il2Cpp.dll' @('Il2Cpp\Native.cs','Il2Cpp\Room.cs','Il2Cpp\Menu.cs','Il2Cpp\Entry.cs','Il2Cpp\MapCatalog.cs','Il2Cpp\OfficialMaps.cs','Il2Cpp\OfficialPerks.cs','Il2Cpp\MenuPerks.cs','Il2Cpp\LaunchSession.cs','Il2Cpp\WorldBindings.cs','Il2Cpp\NativeStart.cs','Il2Cpp\NativeLobby.cs','Il2Cpp\WorldFiles.cs','Il2Cpp\SessionClock.cs','Il2Cpp\BattleCommands.cs','Il2Cpp\NativeInput.cs','Il2Cpp\NativeSelection.cs','Il2Cpp\NativeFormation.cs','Il2Cpp\NativeDestination.cs','Il2Cpp\NativeClock.cs','Il2Cpp\NativeSkills.cs','Il2Cpp\BattleSkills.cs','Il2Cpp\BattlePings.cs','Il2Cpp\NativePingView.cs','Tactical\PingWire.cs','Il2Cpp\VisibilitySession.cs','Il2Cpp\NativeFogView.cs','Il2Cpp\NativeFogSource.cs','Il2Cpp\TownGarrison.cs','Il2Cpp\TownProduction.cs','Il2Cpp\TownMarket.cs','Il2Cpp\TownMaintenance.cs','Il2Cpp\TownUpgrade.cs','Il2Cpp\TownFarm.cs','Il2Cpp\TownWalls.cs','Il2Cpp\NativeReadBuffer.cs','Il2Cpp\NativeWalls.cs','Il2Cpp\NativeGarrison.cs','Il2Cpp\NativeCrew.cs','Il2Cpp\TownSpells.cs','Il2Cpp\TownPickup.cs','Il2Cpp\NativeTown.cs','Il2Cpp\TownSession.cs','Il2Cpp\PauseFrame.cs','Il2Cpp\NativeBattle.cs','Il2Cpp\NativeUnitDiscovery.cs','Il2Cpp\NativeConstruction.cs','Il2Cpp\NativeHealthBar.cs','Il2Cpp\NativeWorldBinding.cs','Il2Cpp\NativeOpening.cs','Il2Cpp\NativePrefabs.cs','Il2Cpp\NativeWorldDriver.cs','Il2Cpp\NativeLaunch.cs','Il2Cpp\NativeMatch.cs','Il2Cpp\NativeGamePort.cs','Il2Cpp\NativeMapWorld.cs','Il2Cpp\NativeBuild.cs','Il2Cpp\NativeLoader.cs','Il2Cpp\NativeCallbacks.cs','Il2Cpp\NativeProducers.cs','Il2Cpp\NativeGameHooks.cs','Il2Cpp\SessionTrace.cs','Il2Cpp\BattleUnits.cs','Il2Cpp\CoopSession.cs','Il2Cpp\MenuLayout.cs','Il2Cpp\SaveList.cs','Il2Cpp\CheckpointReader.cs','Il2Cpp\Native.Box.cs','Il2Cpp\NativeCapture.cs','Il2Cpp\ReplicaGuard.cs','Il2Cpp\NativeSystems.cs','Il2Cpp\NativeSaveCodec.cs','Il2Cpp\NativeSaveFacts.cs','Il2Cpp\NativeLoad.cs','Il2Cpp\UnitMotion.cs','Il2Cpp\FrameSchedule.cs','Il2Cpp\FrameProbe.cs','Il2Cpp\WorldPackLimits.cs','Il2Cpp\WorldEnvelope.cs','Il2Cpp\WorldDirectory.cs','Il2Cpp\RootDispatch.cs','Il2Cpp\HostReadiness.cs','Il2Cpp\HostFrameGate.cs','Il2Cpp\NativeLayout.cs','Il2Cpp\WorldSchemaCheck.cs','Il2Cpp\WorldTransfer.cs','Il2Cpp\ReplicaAccessContracts.cs','Il2Cpp\NativeReplicaAccess.cs','Il2Cpp\NativeReplicaWorld.cs','Il2Cpp\ReplicaFrameGate.cs','Il2Cpp\WorldContract.cs','Il2Cpp\NativeSaveAtom.cs','Il2Cpp\WorldRecordReader.cs','Il2Cpp\NativeRecordTarget.cs') (@((Join-Path $final 'DnoCoop.Core.dll'),(Join-Path $final 'DnoCoop.Transport.dll'),(Join-Path $final 'LiteNetLib.dll')) + @(Get-Il2CppReferences)) -Library -Unsafe
Copy-Item -LiteralPath (Join-Path $tools 'DnoCoop.Il2Cpp.dll') -Destination $il -Force
$doorstop=@(
    '[General]', 'enabled=true', 'target_assembly=BepInEx\DnoCoopSupport\Il2Cpp\DnoCoop.Il2Cpp.dll',
    'redirect_output_log=false', 'ignore_disable_switch=false', '[Il2Cpp]',
    'coreclr_path=BepInEx\DnoCoopSupport\Il2Cpp\dotnet\coreclr.dll',
    'corlib_dir=BepInEx\DnoCoopSupport\Il2Cpp\dotnet'
)
[IO.File]::WriteAllLines((Join-Path $il 'doorstop_config.ini'),$doorstop,[Text.Encoding]::ASCII)
$ilOutputs = @('DnoCoop.Il2Cpp.dll','doorstop_config.ini' | ForEach-Object { @{Name=$_;SHA256=(Get-FileHash -LiteralPath (Join-Path $il $_)).Hash} })
$inputs = @(Get-ChildItem -LiteralPath (Join-Path $repo 'src') -File -Recurse -Filter '*.cs' | ForEach-Object { @{Path=$_.FullName.Substring($repo.Length+1);SHA256=(Get-FileHash -LiteralPath $_.FullName).Hash} })
[ordered]@{Schema=1;Source='src';InputLock=(Get-FileHash -LiteralPath (Join-Path $PSScriptRoot 'vendor-lock.json')).Hash;Sources=$inputs;Il2CppFiles=$ilOutputs;Files=@(Get-ChildItem -LiteralPath $final -Filter *.dll | ForEach-Object {@{Name=$_.Name;SHA256=(Get-FileHash -LiteralPath $_.FullName).Hash}})} | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $out 'provenance.json') -Encoding UTF8
if ($Test) { & (Join-Path $PSScriptRoot 'Verify.ps1') -ReferenceRoot $refs -Network:$Network }
Write-Output ('Unified mod built: '+$final)
