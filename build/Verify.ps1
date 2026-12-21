param([string]$ReferenceRoot='',[switch]$Network)
$ErrorActionPreference='Stop';$repo=Split-Path $PSScriptRoot -Parent
if (!$ReferenceRoot) { $ReferenceRoot=Join-Path $repo 'reference\v5\references' }
$out=Join-Path $repo 'artifacts\build';$mod=Join-Path $out 'mod';$test=Join-Path $repo 'tests\gameplay';$log=Join-Path $repo 'artifacts\verification'
New-Item -ItemType Directory -Path $log -Force | Out-Null
$csc=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe';$netstandard=Join-Path (Split-Path $csc -Parent) 'netstandard.dll'
function Run([string]$program,[string[]]$arguments,[string]$record='') { if ($record) { & $program @arguments | Tee-Object -FilePath (Join-Path $log $record) } else { & $program @arguments };if ($LASTEXITCODE -ne 0) { throw "Verification failed: $program" } }
foreach ($name in @('TestScene','TestSixRegression','TestSceneUdp','TestFogUdp','TestFogCompression','TestOpenRoom','TestNetworkAddresses')) {
    Run $csc @('/nologo',('/out:'+(Join-Path $mod ($name+'.exe'))),('/r:'+(Join-Path $mod 'DnoCoop.Core.dll')),('/r:'+(Join-Path $mod 'DnoCoop.Transport.dll')),('/r:'+(Join-Path $mod 'LiteNetLib.dll')),('/r:'+$netstandard),(Join-Path $test ($name+'.cs')))
}
Run (Join-Path $mod 'TestScene.exe') @() 'protocol.txt'
$tools=Join-Path $out 'tools';$cecil=Join-Path $repo 'vendor\tools\Mono.Cecil.dll'
Run $csc @('/nologo',('/out:'+(Join-Path $tools 'VerifyNetworkAddresses.exe')),('/r:'+$cecil),(Join-Path $test 'VerifyNetworkAddresses.cs'))
Run (Join-Path $tools 'VerifyNetworkAddresses.exe') @((Join-Path $out 'open'),(Join-Path $out 'network'),$ReferenceRoot,(Join-Path $repo 'vendor\upstream')) 'network-address-il.txt'
$addressArgs=@();if ($Network) { $addressArgs+='network' }
Run (Join-Path $mod 'TestNetworkAddresses.exe') $addressArgs 'network-address.txt'
Run $csc @('/nologo',('/out:'+(Join-Path $tools 'VerifyScene.exe')),('/r:'+$cecil),(Join-Path $test 'VerifyScene.cs'))
Run (Join-Path $tools 'VerifyScene.exe') @((Join-Path $out 'network'),(Join-Path $out 'scene'),$ReferenceRoot) 'il.txt'
# tests/gameplay/*Input.cs belong to the paused Input module, not this release.
Run $csc @('/nologo',('/out:'+(Join-Path $tools 'JitScene.exe')),(Join-Path $test 'JitScene.cs'))
Run (Join-Path $tools 'JitScene.exe') @($mod,$ReferenceRoot) 'jit.txt'
Run $csc @('/nologo',('/out:'+(Join-Path $mod 'TestFairyPresentation.exe')),('/r:'+(Join-Path $mod 'DnoCoop.Core.dll')),('/r:'+(Join-Path $mod 'DnoCoop.GameAdapter.dll')),('/r:'+$netstandard),(Join-Path $test 'TestFairyPresentation.cs'))
Run (Join-Path $mod 'TestFairyPresentation.exe') @($mod,$ReferenceRoot) 'fairy-presentation.txt'
Run $csc @('/nologo',('/out:'+(Join-Path $mod 'TestConstructionCleanup.exe')),('/r:'+(Join-Path $mod 'DnoCoop.Core.dll')),('/r:'+(Join-Path $mod 'DnoCoop.GameAdapter.dll')),('/r:'+$netstandard),(Join-Path $test 'TestConstructionCleanup.cs'))
Run (Join-Path $mod 'TestConstructionCleanup.exe') @($mod,$ReferenceRoot) 'construction-cleanup.txt'
Run $csc @('/nologo',('/out:'+(Join-Path $tools 'VerifyPresentation.exe')),('/r:'+$cecil),(Join-Path $test 'VerifyPresentation.cs'))
Run (Join-Path $tools 'VerifyPresentation.exe') @((Join-Path $out 'scene'),(Join-Path $out 'presentation'),$ReferenceRoot,(Join-Path $repo 'vendor\upstream')) 'presentation-il.txt'
Run $csc @('/nologo',('/out:'+(Join-Path $mod 'TestPresentation.exe')),('/r:'+(Join-Path $mod 'DnoCoop.Core.dll')),('/r:'+(Join-Path $mod 'DnoCoop.GameAdapter.dll')),('/r:'+$netstandard),(Join-Path $test 'TestPresentation.cs'))
Run (Join-Path $mod 'TestPresentation.exe') @($mod,$ReferenceRoot) 'presentation.txt'
Run $csc @('/nologo',('/out:'+(Join-Path $tools 'VerifyTactical.exe')),('/r:'+$cecil),(Join-Path $test 'VerifyTactical.cs'))
Run (Join-Path $tools 'VerifyTactical.exe') @((Join-Path $out 'presentation'),(Join-Path $out 'tactical'),$ReferenceRoot,(Join-Path $out 'scene'),(Join-Path $repo 'vendor\upstream')) 'tactical-il.txt'
foreach ($name in @('TestTactical','TestTacticalUdp')) {
    Run $csc @('/nologo',('/out:'+(Join-Path $mod ($name+'.exe'))),('/r:'+(Join-Path $mod 'DnoCoop.Runtime.dll')),('/r:'+(Join-Path $mod 'DnoCoop.GameAdapter.dll')),('/r:'+(Join-Path $mod 'DnoCoop.Core.dll')),('/r:'+(Join-Path $mod 'DnoCoop.Transport.dll')),('/r:'+(Join-Path $mod 'LiteNetLib.dll')),('/r:'+$netstandard),(Join-Path $test ($name+'.cs')))
}
Run (Join-Path $mod 'TestTactical.exe') @($mod,$ReferenceRoot) 'tactical.txt'
if ($Network) { Run (Join-Path $mod 'TestTacticalUdp.exe') @() 'tactical-udp.txt' }
Run $csc @('/nologo',('/out:'+(Join-Path $tools 'VerifyCheckpointSafety.exe')),('/r:'+$cecil),(Join-Path $test 'VerifyCheckpointSafety.cs'))
Run (Join-Path $tools 'VerifyCheckpointSafety.exe') @((Join-Path $mod 'DnoCoop.Runtime.dll'),$mod,$ReferenceRoot) 'checkpoint-safety-il.txt'
Run $csc @('/nologo',('/out:'+(Join-Path $tools 'TestCheckpointSafety.exe')),(Join-Path $test 'TestCheckpointSafety.cs'))
Run (Join-Path $tools 'TestCheckpointSafety.exe') @($mod,$ReferenceRoot) 'checkpoint-safety.txt'
Run $csc @('/nologo',('/out:'+(Join-Path $tools 'VerifyCheckpointValidation.exe')),('/r:'+$cecil),(Join-Path $test 'VerifyCheckpointValidation.cs'))
Run (Join-Path $tools 'VerifyCheckpointValidation.exe') @((Join-Path $out 'native-overlay\DnoCoop.GameAdapter.dll'),(Join-Path $out 'checkpoint-safety\DnoCoop.GameAdapter.dll'),$ReferenceRoot,(Join-Path $out 'scene'),(Join-Path $repo 'vendor\upstream')) 'checkpoint-validation-il.txt'
Run $csc @('/nologo',('/out:'+(Join-Path $mod 'TestCheckpointValidation.exe')),('/r:'+(Join-Path $mod 'DnoCoop.GameAdapter.dll')),('/r:'+(Join-Path $ReferenceRoot 'Newtonsoft.Json.dll')),('/r:'+$netstandard),(Join-Path $test 'TestCheckpointValidation.cs'))
Run (Join-Path $mod 'TestCheckpointValidation.exe') @($mod,$ReferenceRoot) 'checkpoint-validation.txt'
Run $csc @('/nologo',('/out:'+(Join-Path $tools 'VerifyRecovery.exe')),('/r:'+$cecil),(Join-Path $test 'VerifyRecovery.cs'))
Run (Join-Path $tools 'VerifyRecovery.exe') @((Join-Path $out 'disband\DnoCoop.GameAdapter.dll'),(Join-Path $out 'recovery\DnoCoop.GameAdapter.dll'),$ReferenceRoot,(Join-Path $out 'scene'),(Join-Path $repo 'vendor\upstream')) 'recovery-il.txt'
Run $csc @('/nologo',('/out:'+(Join-Path $tools 'VerifyDisbandActions.exe')),('/r:'+$cecil),(Join-Path $test 'VerifyDisbandActions.cs'))
Run (Join-Path $tools 'VerifyDisbandActions.exe') @((Join-Path $out 'tactical\DnoCoop.GameAdapter.dll'),(Join-Path $out 'disband\DnoCoop.GameAdapter.dll'),$ReferenceRoot,(Join-Path $out 'scene'),(Join-Path $repo 'vendor\upstream')) 'disband-actions-il.txt'
Run $csc @('/nologo',('/out:'+(Join-Path $tools 'VerifyNativeOverlay.exe')),('/r:'+$cecil),(Join-Path $test 'VerifyNativeOverlay.cs'))
Run (Join-Path $tools 'VerifyNativeOverlay.exe') @((Join-Path $out 'recovery\DnoCoop.GameAdapter.dll'),(Join-Path $out 'native-overlay\DnoCoop.GameAdapter.dll'),$ReferenceRoot,(Join-Path $out 'scene'),(Join-Path $repo 'vendor\upstream')) 'native-overlay-il.txt'
Run $csc @('/nologo',('/out:'+(Join-Path $tools 'TestNativeOverlay.exe')),(Join-Path $test 'TestNativeOverlay.cs'))
Run (Join-Path $tools 'TestNativeOverlay.exe') @($mod,$ReferenceRoot) 'native-overlay.txt'
Run $csc @('/nologo',('/out:'+(Join-Path $tools 'VerifyCinematicFix.exe')),('/r:'+$cecil),(Join-Path $test 'VerifyCinematicFix.cs'))
Run (Join-Path $tools 'VerifyCinematicFix.exe') @((Join-Path $out 'checkpoint-safety\DnoCoop.GameAdapter.dll'),(Join-Path $out 'cinematic\DnoCoop.GameAdapter.dll'),(Join-Path $out 'checkpoint-safety\DnoCoop.Runtime.dll'),(Join-Path $out 'cinematic\DnoCoop.Runtime.dll'),$ReferenceRoot,(Join-Path $out 'scene'),(Join-Path $repo 'vendor\upstream')) 'cinematic-fix-il.txt'
Run $csc @('/nologo',('/out:'+(Join-Path $tools 'TestCinematicFix.exe')),('/r:'+$cecil),(Join-Path $test 'TestCinematicFix.cs'))
Run (Join-Path $tools 'TestCinematicFix.exe') @($mod,$mod,$ReferenceRoot) 'cinematic-fix.txt'
Run $csc @('/nologo',('/out:'+(Join-Path $tools 'VerifyLobbyPresentation.exe')),('/r:'+$cecil),(Join-Path $test 'VerifyLobbyPresentation.cs'))
Run (Join-Path $tools 'VerifyLobbyPresentation.exe') @((Join-Path $out 'cinematic'),(Join-Path $out 'lobby-presentation'),$ReferenceRoot,(Join-Path $out 'scene'),(Join-Path $repo 'vendor\upstream')) 'lobby-presentation-il.txt'
$lobbyTestReferences = @(Get-ChildItem -LiteralPath $ReferenceRoot -Filter *.dll | Where-Object { $_.Name -notlike 'DnoCoop.*' -and $_.Name -notin @('mscorlib.dll','netstandard.dll','System.dll') -and $_.Name -notlike 'System.*' -and $_.Name -notlike 'Microsoft.*' -and $_.Name -notlike 'Mono.*' } | ForEach-Object { '/r:'+ $_.FullName })
Run $csc (@('/nologo',('/out:'+(Join-Path $mod 'TestLobbyPresentation.exe')),('/r:'+(Join-Path $mod 'DnoCoop.GameAdapter.dll')),('/r:'+(Join-Path $mod 'DnoCoop.Core.dll')),('/r:'+$netstandard),(Join-Path $test 'TestLobbyPresentation.cs'))+$lobbyTestReferences)
Run (Join-Path $mod 'TestLobbyPresentation.exe') @($mod,$ReferenceRoot) 'lobby-presentation.txt'
Run $csc @('/nologo',('/out:'+(Join-Path $tools 'VerifyLobbyDifficulty.exe')),('/r:'+$cecil),(Join-Path $test 'VerifyLobbyDifficulty.cs'))
Run (Join-Path $tools 'VerifyLobbyDifficulty.exe') @((Join-Path $out 'lobby-presentation'),(Join-Path $out 'lobby-difficulty'),$ReferenceRoot,(Join-Path $out 'scene'),(Join-Path $repo 'vendor\upstream')) 'lobby-difficulty-il.txt'
Run $csc @('/nologo',('/out:'+(Join-Path $tools 'TestLobbyDifficulty.exe')),('/r:'+(Join-Path $mod 'DnoCoop.GameAdapter.dll')),('/r:'+(Join-Path $mod 'DnoCoop.Core.dll')),('/r:'+$netstandard),(Join-Path $test 'TestLobbyDifficulty.cs'))
Run (Join-Path $tools 'TestLobbyDifficulty.exe') @($mod,$ReferenceRoot) 'lobby-difficulty.txt'
Run $csc @('/nologo',('/out:'+(Join-Path $tools 'VerifyLobbyEditing.exe')),('/r:'+$cecil),(Join-Path $test 'VerifyLobbyEditing.cs'))
Run (Join-Path $tools 'VerifyLobbyEditing.exe') @((Join-Path $out 'scene\DnoCoop.Transport.dll'),(Join-Path $out 'lobby-difficulty\DnoCoop.Runtime.dll'),(Join-Path $out 'lobby-editing'),$mod,$ReferenceRoot,(Join-Path $out 'movie-menu'),(Join-Path $out 'lobby-difficulty'),(Join-Path $out 'scene'),(Join-Path $repo 'vendor\upstream')) 'lobby-editing-il.txt'
foreach ($name in @('TestLobbyEditing','TestLobbyEditingUdp')) {
    Run $csc @('/nologo',('/out:'+(Join-Path $mod ($name+'.exe'))),('/r:'+(Join-Path $mod 'DnoCoop.Runtime.dll')),('/r:'+(Join-Path $mod 'DnoCoop.GameAdapter.dll')),('/r:'+(Join-Path $mod 'DnoCoop.Core.dll')),('/r:'+(Join-Path $mod 'DnoCoop.Transport.dll')),('/r:'+(Join-Path $mod 'LiteNetLib.dll')),('/r:'+$netstandard),(Join-Path $test ($name+'.cs')))
}
Run (Join-Path $mod 'TestLobbyEditing.exe') @($mod,$ReferenceRoot) 'lobby-editing.txt'
if ($Network) { Run (Join-Path $mod 'TestLobbyEditingUdp.exe') @() 'lobby-editing-udp.txt' }
Run $csc @('/nologo',('/out:'+(Join-Path $tools 'VerifyMovieMenu.exe')),('/r:'+$cecil),(Join-Path $test 'VerifyMovieMenu.cs'))
Run (Join-Path $tools 'VerifyMovieMenu.exe') @((Join-Path $out 'lobby-difficulty'),(Join-Path $out 'movie-menu'),(Join-Path $out 'lobby-editing'),$mod,$ReferenceRoot,(Join-Path $out 'scene'),(Join-Path $repo 'vendor\upstream')) 'movie-menu-il.txt'
Run $csc @('/nologo',('/out:'+(Join-Path $mod 'TestMovieMenu.exe')),('/r:'+(Join-Path $mod 'DnoCoop.Core.dll')),('/r:'+(Join-Path $mod 'DnoCoop.GameAdapter.dll')),('/r:'+$netstandard),(Join-Path $test 'TestMovieMenu.cs'))
Run (Join-Path $mod 'TestMovieMenu.exe') @($mod,$ReferenceRoot) 'movie-menu.txt'
Run $csc @('/nologo',('/out:'+(Join-Path $tools 'VerifyRallyControls.exe')),('/r:'+$cecil),(Join-Path $test 'VerifyRallyControls.cs'))
Run (Join-Path $tools 'VerifyRallyControls.exe') @((Join-Path $out 'movie-menu\DnoCoop.GameAdapter.dll'),(Join-Path $out 'rally-controls\DnoCoop.GameAdapter.dll'),$ReferenceRoot,(Join-Path $out 'scene'),(Join-Path $repo 'vendor\upstream')) 'rally-controls-il.txt'
Run $csc @('/nologo',('/out:'+(Join-Path $tools 'VerifySessionControls.exe')),('/r:'+$cecil),(Join-Path $test 'VerifySessionControls.cs'))
Run (Join-Path $tools 'VerifySessionControls.exe') @((Join-Path $out 'scene\DnoCoop.Core.dll'),(Join-Path $out 'lobby-editing\DnoCoop.Runtime.dll'),(Join-Path $out 'session-controls'),$mod,$ReferenceRoot,(Join-Path $out 'scene'),(Join-Path $repo 'vendor\upstream')) 'session-controls-il.txt'
Run $csc @('/nologo',('/out:'+(Join-Path $mod 'TestSessionControls.exe')),('/r:'+(Join-Path $mod 'DnoCoop.Core.dll')),('/r:'+$netstandard),(Join-Path $test 'TestSessionControls.cs'))
Run (Join-Path $mod 'TestSessionControls.exe') @() 'session-controls.txt'
Run $csc @('/nologo',('/out:'+(Join-Path $tools 'TestControlsJit.exe')),(Join-Path $test 'TestControlsJit.cs'))
Run (Join-Path $tools 'TestControlsJit.exe') @($mod,$ReferenceRoot) 'controls-jit.txt'
Run $csc @('/nologo',('/out:'+(Join-Path $tools 'VerifyPausedConstruction.exe')),('/r:'+$cecil),(Join-Path $test 'VerifyPausedConstruction.cs'))
Run (Join-Path $tools 'VerifyPausedConstruction.exe') @((Join-Path $mod 'DnoCoop.GameAdapter.dll'),(Join-Path $mod 'DnoCoop.Runtime.dll'),(Join-Path $out 'lobby-editing\DnoCoop.Runtime.dll'),$mod,$ReferenceRoot) 'paused-construction-il.txt'
Run $csc @('/nologo',('/out:'+(Join-Path $tools 'TestPausedConstruction.exe')),('/r:'+$cecil),(Join-Path $test 'TestPausedConstruction.cs'))
Run (Join-Path $tools 'TestPausedConstruction.exe') @($mod,$mod,$ReferenceRoot) 'paused-construction.txt'
Run $csc @('/nologo',('/out:'+(Join-Path $mod 'TestGroundAttackProtocol.exe')),('/r:'+(Join-Path $mod 'DnoCoop.Core.dll')),('/r:'+(Join-Path $mod 'DnoCoop.Transport.dll')),('/r:'+(Join-Path $mod 'LiteNetLib.dll')),('/r:'+$netstandard),(Join-Path $test 'TestGroundAttackProtocol.cs'))
Run (Join-Path $mod 'TestGroundAttackProtocol.exe') @() 'ground-attack-protocol.txt'
Run $csc @('/nologo',('/out:'+(Join-Path $tools 'VerifyGroundAttack.exe')),('/r:'+$cecil),(Join-Path $test 'VerifyGroundAttack.cs'))
Run (Join-Path $tools 'VerifyGroundAttack.exe') @((Join-Path $out 'session-controls\DnoCoop.Core.dll'),(Join-Path $out 'rally-controls\DnoCoop.GameAdapter.dll'),(Join-Path $out 'ground-attack'),$ReferenceRoot,$mod) 'ground-attack-il.txt'
Run $csc @('/nologo',('/out:'+(Join-Path $mod 'TestGroundAttack.exe')),('/r:'+(Join-Path $mod 'DnoCoop.GameAdapter.dll')),('/r:'+(Join-Path $ReferenceRoot 'DNO.Main.dll')),('/r:'+(Join-Path $ReferenceRoot 'Unity.Mathematics.dll')),('/r:'+(Join-Path $ReferenceRoot 'Unity.Entities.dll')),('/r:'+$netstandard),(Join-Path $test 'TestGroundAttack.cs'))
Run (Join-Path $mod 'TestGroundAttack.exe') @($mod,$ReferenceRoot,$mod) 'ground-attack.txt'
Run $csc @('/nologo',('/out:'+(Join-Path $tools 'VerifyPausePresentation.exe')),('/r:'+$cecil),(Join-Path $test 'VerifyPausePresentation.cs'))
Run (Join-Path $tools 'VerifyPausePresentation.exe') @((Join-Path $out 'ground-attack\DnoCoop.GameAdapter.dll'),(Join-Path $out 'pause-presentation\DnoCoop.GameAdapter.dll'),$ReferenceRoot,$mod) 'pause-presentation-il.txt'
Run $csc @('/nologo',('/out:'+(Join-Path $mod 'TestPausePresentation.exe')),('/r:'+(Join-Path $mod 'DnoCoop.GameAdapter.dll')),('/r:'+$netstandard),(Join-Path $test 'TestPausePresentation.cs'))
Run (Join-Path $mod 'TestPausePresentation.exe') @($mod,$mod,$ReferenceRoot) 'pause-presentation.txt'
Run $csc @('/nologo',('/out:'+(Join-Path $mod 'TestPauseOperations.exe')),('/r:'+(Join-Path $mod 'DnoCoop.GameAdapter.dll')),('/r:'+(Join-Path $mod 'DnoCoop.Core.dll')),('/r:'+$netstandard),(Join-Path $test 'TestPauseOperations.cs'))
Run (Join-Path $mod 'TestPauseOperations.exe') @($mod,(Join-Path $out 'ground-attack'),$ReferenceRoot) 'pause-operations.txt'
Run $csc @('/nologo',('/out:'+(Join-Path $tools 'VerifyPauseOperations.exe')),('/r:'+$cecil),(Join-Path $test 'VerifyPauseOperations.cs'))
Run (Join-Path $tools 'VerifyPauseOperations.exe') @((Join-Path $out 'pause-presentation\DnoCoop.GameAdapter.dll'),(Join-Path $out 'pause-operations\DnoCoop.GameAdapter.dll'),(Join-Path $out 'ground-attack'),$ReferenceRoot) 'pause-operations-il.txt'
Run $csc @('/nologo',('/out:'+(Join-Path $tools 'VerifyStartSettingsAudit.exe')),('/r:'+$cecil),(Join-Path $test 'VerifyStartSettingsAudit.cs'))
Run (Join-Path $tools 'VerifyStartSettingsAudit.exe') @((Join-Path $out 'pause-operations\DnoCoop.GameAdapter.dll'),(Join-Path $out 'session-controls\DnoCoop.Runtime.dll'),(Join-Path $out 'start-settings-audit'),$mod,$ReferenceRoot,(Join-Path $out 'lobby-editing'),(Join-Path $out 'session-controls')) 'start-settings-audit-il.txt'
Run $csc @('/nologo',('/out:'+(Join-Path $mod 'TestStartSettingsAudit.exe')),('/r:'+(Join-Path $mod 'DnoCoop.Core.dll')),('/r:'+(Join-Path $ReferenceRoot 'Newtonsoft.Json.dll')),('/r:'+$netstandard),(Join-Path $test 'TestStartSettingsAudit.cs'))
Run (Join-Path $mod 'TestStartSettingsAudit.exe') @($mod,(Join-Path $log 'start-settings-audit-fixture'),$ReferenceRoot) 'start-settings-audit.txt'
Run $csc @('/nologo',('/out:'+(Join-Path $mod 'TestPresencePresentation.exe')),('/r:'+(Join-Path $mod 'DnoCoop.Runtime.dll')),('/r:'+(Join-Path $ReferenceRoot 'UnityEngine.CoreModule.dll')),('/r:'+$netstandard),(Join-Path $test 'TestPresencePresentation.cs'))
Run (Join-Path $mod 'TestPresencePresentation.exe') @($mod,$ReferenceRoot) 'presence-presentation.txt'
Run $csc @('/nologo',('/out:'+(Join-Path $mod 'TestPresenceWire.exe')),('/r:'+(Join-Path $mod 'DnoCoop.Runtime.dll')),('/r:'+$netstandard),(Join-Path $test 'TestPresenceWire.cs'))
Run (Join-Path $mod 'TestPresenceWire.exe') @($mod,$ReferenceRoot) 'presence-wire.txt'
Run $csc @('/nologo',('/out:'+(Join-Path $tools 'VerifyPeerPresence.exe')),('/r:'+$cecil),(Join-Path $test 'VerifyPeerPresence.cs'))
Run (Join-Path $tools 'VerifyPeerPresence.exe') @((Join-Path $out 'start-settings-audit\DnoCoop.Runtime.dll'),(Join-Path $out 'peer-presence\DnoCoop.Runtime.dll'),$mod,$ReferenceRoot) 'presence-il.txt'
Run $csc @('/nologo',('/out:'+(Join-Path $tools 'VerifyRotation.exe')),('/r:'+$cecil),(Join-Path $test 'VerifyRotation.cs'))
Run (Join-Path $tools 'VerifyRotation.exe') @((Join-Path $out 'start-settings-audit\DnoCoop.GameAdapter.dll'),(Join-Path $out 'peer-presence\DnoCoop.Runtime.dll'),(Join-Path $out 'rotation'),(Join-Path $out 'ground-attack'),$ReferenceRoot) 'rotation-il.txt'
Run $csc @('/nologo',('/out:'+(Join-Path $tools 'VerifySoulMine.exe')),('/r:'+$cecil),(Join-Path $test 'VerifySoulMine.cs'))
Run (Join-Path $tools 'VerifySoulMine.exe') @((Join-Path $out 'rotation\DnoCoop.GameAdapter.dll'),(Join-Path $out 'soul-mine\DnoCoop.GameAdapter.dll'),$ReferenceRoot,(Join-Path $out 'ground-attack')) 'soul-mine-il.txt'
Run $csc @('/nologo',('/out:'+(Join-Path $tools 'VerifyTargeting.exe')),('/r:'+$cecil),(Join-Path $test 'VerifyTargeting.cs'))
Run (Join-Path $tools 'VerifyTargeting.exe') @((Join-Path $out 'soul-mine\DnoCoop.GameAdapter.dll'),(Join-Path $out 'targeting\DnoCoop.GameAdapter.dll'),(Join-Path $out 'ground-attack'),$ReferenceRoot) 'targeting-il.txt'
Run $csc @('/nologo',('/out:'+(Join-Path $mod 'TestTargetingProtocol.exe')),('/r:'+(Join-Path $mod 'DnoCoop.Core.dll')),('/r:'+(Join-Path $mod 'DnoCoop.Transport.dll')),('/r:'+(Join-Path $mod 'LiteNetLib.dll')),('/r:'+$netstandard),(Join-Path $test 'TestTargetingProtocol.cs'))
Run (Join-Path $mod 'TestTargetingProtocol.exe') @() 'targeting-protocol.txt'
Run $csc @('/nologo',('/out:'+(Join-Path $mod 'TestTargeting.exe')),('/r:'+(Join-Path $mod 'DnoCoop.Core.dll')),('/r:'+(Join-Path $mod 'DnoCoop.GameAdapter.dll')),('/r:'+$netstandard),(Join-Path $test 'TestTargeting.cs'))
Run (Join-Path $mod 'TestTargeting.exe') @($mod,$ReferenceRoot) 'targeting.txt'
Run $csc @('/nologo',('/out:'+(Join-Path $tools 'VerifyMovieSync.exe')),('/r:'+$cecil),(Join-Path $test 'VerifyMovieSync.cs'))
Run (Join-Path $tools 'VerifyMovieSync.exe') @((Join-Path $out 'targeting'),(Join-Path $out 'ground-attack'),(Join-Path $out 'movie-sync'),$mod,$ReferenceRoot,(Join-Path $out 'checkpoint-fog')) 'movie-sync-il.txt'
Run $csc @('/nologo','/optimize+',('/out:'+(Join-Path $mod 'TestMovieTraffic.exe')),('/r:'+(Join-Path $mod 'DnoCoop.Core.dll')),('/r:'+(Join-Path $mod 'DnoCoop.GameAdapter.dll')),('/r:'+$netstandard),(Join-Path $test 'TestMovieTraffic.cs'))
Run (Join-Path $mod 'TestMovieTraffic.exe') @($mod,$ReferenceRoot) 'movie-traffic.txt'
Run (Join-Path $mod 'TestFogCompression.exe') @() 'fog-compression.txt'
Run $csc @('/nologo','/optimize+',('/out:'+(Join-Path $tools 'VerifyFinaleInfantry.exe')),('/r:'+$cecil),(Join-Path $test 'VerifyFinaleInfantry.cs'))
Run (Join-Path $tools 'VerifyFinaleInfantry.exe') @($mod,$ReferenceRoot,(Join-Path $out 'movie-sync'),(Join-Path $out 'finale-infantry'),(Join-Path $out 'fog-compression')) 'finale-infantry-il.txt'
Run $csc @('/nologo','/optimize+',('/out:'+(Join-Path $mod 'TestFinaleInfantry.exe')),('/r:'+(Join-Path $mod 'DnoCoop.Core.dll')),('/r:'+$netstandard),(Join-Path $test 'TestFinaleInfantry.cs'))
Run (Join-Path $mod 'TestFinaleInfantry.exe') @($mod,$ReferenceRoot) 'finale-infantry.txt'
foreach ($name in @('CheckpointEncoding','CheckpointFog','ResidentCapture')) {
    Run $csc @('/nologo','/optimize+',('/out:'+(Join-Path $tools ("Verify$name.exe"))),('/r:'+$cecil),(Join-Path $test ("Verify$name.cs")))
    Run $csc @('/nologo','/optimize+',('/out:'+(Join-Path $mod ("Test$name.exe"))),('/r:'+(Join-Path $mod 'DnoCoop.Core.dll')),('/r:'+(Join-Path $mod 'DnoCoop.GameAdapter.dll')),('/r:'+(Join-Path $ReferenceRoot 'Newtonsoft.Json.dll')),('/r:'+$netstandard),(Join-Path $test ("Test$name.cs")))
}
Run (Join-Path $tools 'VerifyCheckpointEncoding.exe') @($mod,$ReferenceRoot,(Join-Path $out 'finale-infantry'),(Join-Path $out 'checkpoint-encoding')) 'checkpoint-encoding-il.txt'
Run (Join-Path $tools 'VerifyCheckpointFog.exe') @((Join-Path $out 'checkpoint-encoding'),(Join-Path $out 'checkpoint-fog'),$mod) 'checkpoint-fog-il.txt'
Run (Join-Path $tools 'VerifyResidentCapture.exe') @((Join-Path $out 'checkpoint-fog'),(Join-Path $out 'resident-capture'),$mod,$ReferenceRoot) 'resident-capture-il.txt'
Run (Join-Path $mod 'TestCheckpointEncoding.exe') @($mod,$ReferenceRoot) 'checkpoint-encoding.txt'
Run (Join-Path $mod 'TestCheckpointFog.exe') @($mod,$ReferenceRoot) 'checkpoint-fog.txt'
Run (Join-Path $mod 'TestResidentCapture.exe') @($mod,$ReferenceRoot) 'resident-capture.txt'
Run $csc @('/nologo','/optimize+','/unsafe','/platform:x64',('/out:'+(Join-Path $tools 'VerifyInterpolationHistory.exe')),('/r:'+$cecil),('/r:'+(Join-Path $mod 'DnoCoop.Core.dll')),('/r:'+$netstandard),(Join-Path $test 'VerifyInterpolationHistory.cs'))
Run (Join-Path $tools 'VerifyInterpolationHistory.exe') @((Join-Path $out 'resident-capture\DnoCoop.GameAdapter.dll'),(Join-Path $out 'interpolation-history\DnoCoop.GameAdapter.dll'),$mod,$ReferenceRoot) 'interpolation-history.txt'
# Each process resolves Core beside its executable. The baseline comes from
# this build, with the existing fog encoding and no buffer changes.
$preBuffers=Join-Path $out 'fog-compression'
Run $csc @('/nologo','/optimize+',('/out:'+(Join-Path $tools 'VerifyPacketBuffers.exe')),('/r:'+$cecil),(Join-Path $test 'VerifyPacketBuffers.cs'))
Run (Join-Path $tools 'VerifyPacketBuffers.exe') @((Join-Path $preBuffers 'DnoCoop.Core.dll'),(Join-Path $mod 'DnoCoop.Core.dll')) 'packet-buffers-il.txt'
$bufferFixture=Join-Path $log ('buffers-fixture-'+[guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $bufferFixture | Out-Null
foreach ($kind in 'Packet','Bootstrap') {
    $exe="Test${kind}Buffers.exe"
    $suffix=$kind.ToLowerInvariant()+'-buffers'
    $paths=@((Join-Path $bufferFixture "$suffix.bin"))
    if ($kind -eq 'Bootstrap') { $paths+=$bufferFixture }
    Run $csc @('/nologo','/optimize+','/platform:x64',('/out:'+(Join-Path $mod $exe)),('/r:'+(Join-Path $preBuffers 'DnoCoop.Core.dll')),('/r:'+$netstandard),(Join-Path $test "Test${kind}Buffers.cs"))
    Copy-Item -LiteralPath (Join-Path $mod $exe) -Destination $preBuffers -Force
    Run (Join-Path $preBuffers $exe) (@('record')+$paths) "$suffix-before.txt"
    Run (Join-Path $mod $exe) (@('compare')+$paths) "$suffix.txt"
}
if ($Network) {
    Run $csc @('/nologo','/optimize+','/platform:x64',('/out:'+(Join-Path $mod 'TestMixedBuffersUdp.exe')),('/r:'+(Join-Path $mod 'DnoCoop.Core.dll')),('/r:'+(Join-Path $mod 'DnoCoop.Transport.dll')),('/r:'+(Join-Path $mod 'LiteNetLib.dll')),('/r:'+$netstandard),(Join-Path $test 'TestMixedBuffersUdp.cs'))
    Run (Join-Path $mod 'TestMixedBuffersUdp.exe') @() 'mixed-buffers-udp.txt'
    Run $csc @('/nologo',('/out:'+(Join-Path $mod 'TestPresenceUdp.exe')),('/r:'+(Join-Path $mod 'DnoCoop.Runtime.dll')),('/r:'+(Join-Path $mod 'DnoCoop.Core.dll')),('/r:'+(Join-Path $mod 'DnoCoop.Transport.dll')),('/r:'+(Join-Path $mod 'LiteNetLib.dll')),('/r:'+$netstandard),(Join-Path $test 'TestPresenceUdp.cs'))
    Run (Join-Path $mod 'TestPresenceUdp.exe') @($mod,$ReferenceRoot) 'presence-udp.txt'
}
Run $csc @('/nologo',('/out:'+(Join-Path $tools 'TestRecovery.exe')),(Join-Path $test 'TestRecovery.cs'))
Run (Join-Path $tools 'TestRecovery.exe') @($mod,$ReferenceRoot) 'recovery-jit.txt'
$recoveryFixture=Join-Path $log 'recovery-fixture'
New-Item -ItemType Directory -Path $recoveryFixture -Force | Out-Null
Run $csc @('/nologo','/target:library',('/out:'+(Join-Path $recoveryFixture 'RecoveryFixture.dll')),(Join-Path $test 'RecoveryFixture.cs'))
$recoveryPatched=Join-Path $recoveryFixture 'patched'
Run (Join-Path $tools 'Recovery.exe') @((Join-Path $recoveryFixture 'RecoveryFixture.dll'),(Join-Path $tools 'ConstructionRollback.dll'),$recoveryPatched,$recoveryFixture) 'recovery-fixture-patch.txt'
Run $csc @('/nologo',('/out:'+(Join-Path $recoveryPatched 'TestRecoveryFixture.exe')),('/r:'+(Join-Path $recoveryPatched 'RecoveryFixture.dll')),(Join-Path $test 'TestRecoveryFixture.cs'))
Run (Join-Path $recoveryPatched 'TestRecoveryFixture.exe') @() 'recovery-fixture.txt'
Run $csc @('/nologo',('/out:'+(Join-Path $tools 'VerifySteam.exe')),('/r:'+$cecil),(Join-Path $test 'VerifySteam.cs'))
Run (Join-Path $tools 'VerifySteam.exe') @((Join-Path $out 'compatibility'),$mod,$ReferenceRoot,(Join-Path $repo 'vendor\upstream'),(Join-Path $out 'packet-buffers'),(Join-Path $out 'lobby-editing')) 'steam-il.txt'
Run $csc @('/nologo',('/out:'+(Join-Path $mod 'TestSteam.exe')),('/r:'+(Join-Path $mod 'DnoCoop.Runtime.dll')),('/r:'+(Join-Path $mod 'DnoCoop.Core.dll')),('/r:'+(Join-Path $mod 'DnoCoop.Transport.dll')),('/r:'+(Join-Path $mod 'LiteNetLib.dll')),('/r:'+$netstandard),(Join-Path $test 'TestSteam.cs'))
$steamArgs=@($mod,$ReferenceRoot);if ($Network) { $steamArgs+='network' }
Run (Join-Path $mod 'TestSteam.exe') $steamArgs 'steam.txt'
& (Join-Path $repo 'tests\il2cpp\SmokeLoader.ps1')
& (Join-Path $repo 'tests\il2cpp\TestUtf8Names.ps1')
& (Join-Path $repo 'tests\il2cpp\TestMenu.ps1')
& (Join-Path $repo 'tests\il2cpp\TestCatalog.ps1')
& (Join-Path $repo 'tests\il2cpp\TestOfficialMaps.ps1')
& (Join-Path $repo 'tests\il2cpp\TestOfficialPerks.ps1')
& (Join-Path $repo 'tests\il2cpp\TestNativeStart.ps1')
& (Join-Path $repo 'tests\il2cpp\TestWorldFiles.ps1')
& (Join-Path $repo 'tests\il2cpp\TestCheckpointReader.ps1')
& (Join-Path $repo 'tests\il2cpp\TestSaveList.ps1')
& (Join-Path $repo 'tests\il2cpp\TestReplicaGuard.ps1')
& (Join-Path $repo 'tests\il2cpp\TestNativeCapture.ps1')
& (Join-Path $repo 'tests\il2cpp\TestNativeSystems.ps1')
& (Join-Path $repo 'tests\il2cpp\TestFrameSchedule.ps1')
& (Join-Path $repo 'tests\il2cpp\TestFrameProbe.ps1')
& (Join-Path $repo 'tests\il2cpp\TestWorldPackLimits.ps1')
& (Join-Path $repo 'tests\il2cpp\TestWorldEnvelope.ps1')
& (Join-Path $repo 'tests\il2cpp\TestWorldDirectory.ps1')
& (Join-Path $repo 'tests\il2cpp\TestWorldSchemaCheck.ps1')
& (Join-Path $repo 'tests\il2cpp\TestWorldContract.ps1')
& (Join-Path $repo 'tests\il2cpp\TestNativeSaveAtom.ps1')
& (Join-Path $repo 'tests\il2cpp\TestWorldRecordReader.ps1')
& (Join-Path $repo 'tests\il2cpp\TestNativeLayout.ps1')
& (Join-Path $repo 'tests\il2cpp\TestLivePerkLog.ps1')
& (Join-Path $repo 'tests\il2cpp\TestRootDispatch.ps1')
& (Join-Path $repo 'tests\il2cpp\TestHostReadiness.ps1')
& (Join-Path $repo 'tests\il2cpp\TestHostFrameGate.ps1')
& (Join-Path $repo 'tests\il2cpp\TestNativeReplicaAccess.ps1')
& (Join-Path $repo 'tests\il2cpp\TestReplicaFrameGate.ps1')
& (Join-Path $repo 'tests\il2cpp\TestNativeSaveCodec.ps1')
& (Join-Path $repo 'tests\il2cpp\TestNativeLoad.ps1')
if ($Network) {
    & (Join-Path $repo 'tests\il2cpp\TestRoom.ps1')
    & (Join-Path $repo 'tests\il2cpp\TestEntry.ps1')
    & (Join-Path $repo 'tests\il2cpp\TestLaunch.ps1')
    & (Join-Path $repo 'tests\il2cpp\TestSessionClock.ps1')
    & (Join-Path $repo 'tests\il2cpp\TestBattleCommands.ps1')
    & (Join-Path $repo 'tests\il2cpp\TestUnitMotion.ps1')
    & (Join-Path $repo 'tests\il2cpp\TestCoopSession.ps1')
    & (Join-Path $repo 'tests\il2cpp\TestCoopSession.ps1') -ProcessPair
}
if ($Network) {
    Run (Join-Path $mod 'TestFogUdp.exe') @() 'fog-udp.txt'
    Run (Join-Path $mod 'TestSceneUdp.exe') @() 'udp.txt'
    Run (Join-Path $mod 'TestSixRegression.exe') @() 'room.txt'
    Run (Join-Path $mod 'TestOpenRoom.exe') @((Join-Path $mod 'DnoCoop.Runtime.dll'),(Join-Path $log ('settings-fixture-'+[guid]::NewGuid().ToString('N')))) 'settings.txt'
}
