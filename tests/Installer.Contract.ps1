param([string]$PackageRoot='')
$ErrorActionPreference='Stop'
$repo=Split-Path $PSScriptRoot -Parent
if (!$PackageRoot) { $version=(Get-Content -LiteralPath (Join-Path $repo 'build\release.json') -Raw | ConvertFrom-Json).Version;$PackageRoot=Join-Path $repo ('outputs\DNO-Multiplayer-'+$version) }
. (Join-Path $PackageRoot 'installer\Install.Core.ps1')
$manifest=Get-Content -LiteralPath (Join-Path $PackageRoot 'manifest.json') -Raw | ConvertFrom-Json
$root=Join-Path $repo ('artifacts\installer-contract-'+[guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $root -Force | Out-Null
function Check([bool]$Condition,[string]$Message) { if (!$Condition) { throw ('CONTRACT FAILED: '+$Message) } }
function Fixture([string]$Name) {
    $game=Join-Path $root ($Name+'\game');$data=Join-Path $root ($Name+'\data')
    $managed=Join-Path $game 'Diplomacy is Not an Option_Data\Managed'
    New-Item -ItemType Directory -Path $managed -Force | Out-Null
    Copy-Item -LiteralPath (Join-Path $repo 'reference\v5\references\DNO.Main.dll') -Destination $managed
    [IO.File]::WriteAllBytes((Join-Path $game 'Diplomacy is Not an Option.exe'),[byte[]]@())
    return @{Game=$game;Data=$data}
}
function Put([string]$Path,[string]$Text) { New-Item -ItemType Directory -Path (Split-Path $Path -Parent) -Force | Out-Null;[IO.File]::WriteAllText($Path,$Text) }
function Inventory([string]$Path) { return (@(DnoFiles $Path | ForEach-Object { $_.FullName.Substring($Path.Length)+':'+(DnoHash $_.FullName) } | Sort-Object) -join "`n") }
function FinalFiles($f,$m=$manifest) {
    foreach ($entry in $m.Files) { if ($entry.Policy -ne 'Preserve') { Check ((DnoHash (Join-Path $f.Game $entry.Path)) -eq $entry.SHA256) ('desired file '+$entry.Path) } }
    $receipt=DnoReadJson (Join-Path $f.Data 'installation\steam-install.json')
    foreach ($entry in $receipt.Files) { Check ((DnoHash (Join-Path $f.Game $entry.Path)) -eq $entry.Sha256) ('receipt agrees '+$entry.Path) }
    foreach ($owned in $script:OwnedRoots) { foreach ($file in @(DnoFiles (Join-Path $f.Game $owned))) { $relative=$file.FullName.Substring($f.Game.Length+1);Check ($relative -in $m.Files.Path) ('no stale managed file '+$relative) } }
}
function Reject([scriptblock]$Action,[string]$Pattern) { $message='';try { & $Action | Out-Null } catch { $message=$_.Exception.Message };Check ($message -like $Pattern) ('expected rejection '+$Pattern+', received '+$message) }

$fresh=Fixture 'fresh'
$first=Invoke-DnoInstall $PackageRoot $fresh.Game $fresh.Data
Check ($first.Status -eq 'Installed') 'fresh installation';FinalFiles $fresh
$before=Inventory $fresh.Game;$statePath=Join-Path $fresh.Data 'installation\unified\current.json';$stateHash=DnoHash $statePath
$repeat=Invoke-DnoInstall $PackageRoot $fresh.Game $fresh.Data
Check ($repeat.Status -eq 'AlreadyCurrent' -and (DnoHash $statePath) -eq $stateHash -and (Inventory $fresh.Game) -eq $before) 'repeat is a no-op'
Write-Output 'PASS fresh installation and idempotence'

$legacy=Fixture 'legacy'
Put (Join-Path $legacy.Game 'DnoCoop.Steam.ini') "Format=1`nEnabled=true`nDataRoot=$($legacy.Data)`n"
Put (Join-Path $legacy.Data 'installation\steam-install.json') '{broken old receipt'
Put (Join-Path $legacy.Game 'BepInEx\plugins\DnoCoop\DnoCoop.Core.dll') 'any legacy or modified mod bytes'
Put (Join-Path $legacy.Game 'BepInEx\plugins\DnoCoop\obsolete-helper.dll') 'obsolete'
Put (Join-Path $legacy.Game 'BepInEx\plugins\Other\unrelated.dll') 'third-party bytes'
$renamed=Join-Path $legacy.Game 'BepInEx\plugins\OldLocation\renamed.dll';New-Item -ItemType Directory -Path (Split-Path $renamed -Parent) -Force | Out-Null
Copy-Item -LiteralPath (Join-Path $repo 'vendor\upstream\DnoCoop.Core.dll') -Destination $renamed
Put (Join-Path $legacy.Game 'BepInEx\config\DnoCoop.Room.cfg') "[Room]`nMaxPlayers=4`nRequireJoinCode=true`n[Other]`nKeep=1"
Put (Join-Path $legacy.Game 'BepInEx\config\DnoCoop.Connection.ini') "Address=192.168.1.9`nPort=29123`nJoinCode=001234"
Put (Join-Path $legacy.Game 'BepInEx\config\DnoCoop.Host.ini') 'Port=30123'
Put (Join-Path $legacy.Game 'BepInEx\DnoCoopSupport\internet-frpc.toml') 'private user configuration'
Put (Join-Path $legacy.Data 'profiles\cooperative\save.json') '{"keep":"save"}'
$kept=@('BepInEx\config\DnoCoop.Room.cfg','BepInEx\config\DnoCoop.Connection.ini','BepInEx\config\DnoCoop.Host.ini','BepInEx\DnoCoopSupport\internet-frpc.toml','BepInEx\plugins\Other\unrelated.dll')
$keptHashes=@{};foreach ($p in $kept) { $keptHashes[$p]=DnoHash (Join-Path $legacy.Game $p) }
$oldCore=DnoHash (Join-Path $legacy.Game 'BepInEx\plugins\DnoCoop\DnoCoop.Core.dll')
$old=Invoke-DnoInstall $PackageRoot $legacy.Game $legacy.Data;FinalFiles $legacy
foreach ($p in $kept) { Check ((DnoHash (Join-Path $legacy.Game $p)) -eq $keptHashes[$p]) ('preserved '+$p) }
Check (!(Test-Path -LiteralPath $renamed)) 'renamed old mod quarantined'
Check ((DnoHash (Join-Path $old.Backup 'before\Game\BepInEx\plugins\DnoCoop\DnoCoop.Core.dll')) -eq $oldCore) 'arbitrary old program backed up'
Check ([IO.File]::ReadAllText((Join-Path $legacy.Data 'profiles\cooperative\save.json')) -eq '{"keep":"save"}') 'saved game retained'
Write-Output 'PASS legacy normalization, duplicate removal, unrelated mods and personal data preservation'

$rollbackPoint=(DnoReadJson (Join-Path $legacy.Data 'installation\unified\current.json')).RollbackTransaction
Put (Join-Path $legacy.Data 'installation\steam-install.json') 'damaged receipt'
Invoke-DnoInstall $PackageRoot $legacy.Game $legacy.Data | Out-Null
Check ((DnoReadJson (Join-Path $legacy.Data 'installation\unified\current.json')).RollbackTransaction -eq $rollbackPoint) 'metadata repair keeps program rollback point'
Remove-Item -LiteralPath (Join-Path $legacy.Game 'BepInEx\plugins\DnoCoop\DnoCoop.GameAdapter.dll')
Put (Join-Path $legacy.Game 'BepInEx\plugins\DnoCoop\DnoCoop.Runtime.dll') 'partial update'
Invoke-DnoInstall $PackageRoot $legacy.Game $legacy.Data | Out-Null;FinalFiles $legacy
Write-Output 'PASS missing/corrupt program repair and metadata-only repair'

$bad=Fixture 'rejected';Put (Join-Path $bad.Game 'winhttp.dll') 'another loader'
$before=Inventory $bad.Game
Reject { Invoke-DnoInstall $PackageRoot $bad.Game $bad.Data } '*共享加载器*'
Check ((Inventory $bad.Game) -eq $before -and !(Test-Path -LiteralPath $bad.Data)) 'shared loader conflict performs no writes'
# Keep the altered fixture small even when the package also ships CoreCLR.
$badPackage=Join-Path $root 'altered-package'
foreach ($entry in $manifest.Files) {
    $target=DnoPath $badPackage $entry.Source
    New-Item -ItemType Directory -Path (Split-Path $target -Parent) -Force | Out-Null
    Copy-Item -LiteralPath (DnoPath $PackageRoot $entry.Source) -Destination $target
}
$testManifest=Join-Path $badPackage 'manifest.json'
Copy-Item -LiteralPath (Join-Path $PackageRoot 'manifest.json') -Destination $testManifest
$core=$manifest.Files | Where-Object Path -eq 'BepInEx\plugins\DnoCoop\DnoCoop.Core.dll'
[IO.File]::AppendAllText((Join-Path $badPackage $core.Source),'damage')
Reject { Invoke-DnoInstall $badPackage $bad.Game $bad.Data } '*发行包校验失败*'
Check ((Inventory $bad.Game) -eq $before -and !(Test-Path -LiteralPath $bad.Data)) 'corrupt package performs no writes'
Write-Output 'PASS package damage and shared-loader conflicts rejected before mutation'

$fault=Fixture 'fault';$before=Inventory $fault.Game
Reject { Invoke-DnoInstall $PackageRoot $fault.Game $fault.Data -FaultAfter 3 } '*Injected installation failure*'
Check ((Inventory $fault.Game) -eq $before) 'write failure restores original program'
Check (!(Test-Path -LiteralPath (Join-Path $fault.Data 'installation\unified\active.json'))) 'failure leaves no active transaction'
$installed=Invoke-DnoInstall $PackageRoot $fault.Game $fault.Data
# Model a crash after file writes but before the commit marker. Next invocation
# must undo the recorded partial transaction, then install the desired state.
$journalPath=Join-Path $installed.Backup 'journal.json';$journal=DnoReadJson $journalPath;$journal.Status='Applying';DnoSave $journal $journalPath
DnoSave @{Transaction=(Split-Path $installed.Backup -Leaf)} (Join-Path $fault.Data 'installation\unified\active.json')
Invoke-DnoInstall $PackageRoot $fault.Game $fault.Data | Out-Null;FinalFiles $fault
Check ((DnoReadJson $journalPath).Status -eq 'RolledBack') 'interrupted journal recovered before installation'
Write-Output 'PASS failure restoration and interrupted-transaction recovery'

Put (Join-Path $fresh.Game 'BepInEx\config\DnoCoop.Room.cfg') "[Room]`nMaxPlayers=3`nRequireJoinCode=true"
$personal=DnoHash (Join-Path $fresh.Game 'BepInEx\config\DnoCoop.Room.cfg')
Invoke-DnoRollback $fresh.Game $fresh.Data | Out-Null
Check (!(Test-Path -LiteralPath (Join-Path $fresh.Game 'winhttp.dll')) -and !(Test-Path -LiteralPath (Join-Path $fresh.Game 'DnoCoop.Steam.ini'))) 'fresh rollback removes new activation files'
Check ((DnoHash (Join-Path $fresh.Game 'BepInEx\config\DnoCoop.Room.cfg')) -eq $personal) 'manual rollback retains later user settings'
Write-Output 'PASS manual rollback preserves later personal configuration'

$faultState=DnoReadJson (Join-Path $fault.Data 'installation\unified\current.json')
$manualTx=Join-Path $fault.Data ('installation\unified\'+$faultState.RollbackTransaction)
$manualJournal=DnoReadJson (Join-Path $manualTx 'journal.json')
Put (Join-Path $fault.Game 'BepInEx\config\DnoCoop.Room.cfg') "[Room]`nMaxPlayers=5`nRequireJoinCode=true"
$manualConfig=DnoHash (Join-Path $fault.Game 'BepInEx\config\DnoCoop.Room.cfg')
$manualJournal.Status='RollingBack';DnoSave $manualJournal (Join-Path $manualTx 'journal.json')
DnoSave @{Transaction=$faultState.RollbackTransaction} (Join-Path $fault.Data 'installation\unified\active.json')
DnoRecover $fault.Game $fault.Data
Check ((DnoHash (Join-Path $fault.Game 'BepInEx\config\DnoCoop.Room.cfg')) -eq $manualConfig) 'interrupted manual rollback preserves later settings'
Check (!(Test-Path -LiteralPath (Join-Path $fault.Game 'winhttp.dll'))) 'interrupted manual rollback completes'
Invoke-DnoInstall $PackageRoot $fault.Game $fault.Data | Out-Null
Write-Output 'PASS interrupted manual rollback preserves its original intent'

# One schema evolution scenario, independent of how many releases exist.
Copy-Item -LiteralPath (Join-Path $PackageRoot $core.Source) -Destination (Join-Path $badPackage $core.Source) -Force
$future=Get-Content -LiteralPath (Join-Path $badPackage 'manifest.json') -Raw | ConvertFrom-Json;$future.Version='1.0.1-contract'
$relative='BepInEx\DnoCoopSupport\new-owned-file.txt';$source='payload\'+$relative
Put (Join-Path $badPackage $source) 'future managed payload'
$future.Files+=@([pscustomobject]@{Path=$relative;Source=$source;Policy='Managed';SHA256=(DnoHash (Join-Path $badPackage $source))})
DnoSave $future (Join-Path $badPackage 'manifest.json')
Put (Join-Path $fault.Game 'BepInEx\DnoCoopSupport\retired-file.txt') 'old retired payload'
Invoke-DnoInstall $badPackage $fault.Game $fault.Data | Out-Null;FinalFiles $fault $future
Check (!(Test-Path -LiteralPath (Join-Path $fault.Game 'BepInEx\DnoCoopSupport\retired-file.txt'))) 'retired file removed by current inventory'
Write-Output 'PASS future same-schema release and managed file retirement'

# Test the new installer against pre-overlay manifests without modifying old packages.
if (!$manifest.PSObject.Properties['Il2CppFiles']) { . (Join-Path $repo 'installer\Install.Core.ps1') }
$mode=Fixture 'runtime'
$assembly=Join-Path $mode.Game 'GameAssembly.dll'
$metadata=Join-Path $mode.Game 'Diplomacy is Not an Option_Data\il2cpp_data\Metadata\global-metadata.dat'
$modeState=Join-Path $mode.Data 'installation\unified\current.json'
$modeReceipt=Join-Path $mode.Data 'installation\steam-install.json'
$door=Join-Path $mode.Game 'doorstop_config.ini'
$il='BepInEx\DnoCoopSupport\Il2Cpp\'
$ilEntry=Join-Path $mode.Game ($il+'DnoCoop.Il2Cpp.dll')
$ilConfig=@'
[General]
enabled=true
target_assembly=BepInEx\DnoCoopSupport\Il2Cpp\DnoCoop.Il2Cpp.dll
[Il2Cpp]
coreclr_path=BepInEx\DnoCoopSupport\Il2Cpp\dotnet\coreclr.dll
corlib_dir=BepInEx\DnoCoopSupport\Il2Cpp\dotnet
'@
function OverlayFile([string]$Target,[string]$Content,[string]$Policy='Managed') {
    $src='overlay\'+$Target
    Put (Join-Path $badPackage $src) $Content
    [pscustomobject]@{Path=$Target;Source=$src;Policy=$Policy;SHA256=(DnoHash (Join-Path $badPackage $src))}
}
$overlay=@(
    OverlayFile 'doorstop_config.ini' $ilConfig 'Shared'
    OverlayFile ($il+'DnoCoop.Il2Cpp.dll') 'entry'
    OverlayFile ($il+'dotnet\coreclr.dll') 'coreclr'
    OverlayFile ($il+'dotnet\System.Private.CoreLib.dll') 'corlib'
)
$future | Add-Member -NotePropertyName Il2CppFiles -NotePropertyValue @() -Force
Put $assembly 'native'
Reject { Invoke-DnoInstall $badPackage $mode.Game $mode.Data } '*IL2CPP*'
Put $metadata 'metadata'
if ($manifest.PSObject.Properties['Il2CppFiles']) {
    # Validate every real overlay file and loader setting before deliberately
    # stopping at a shared-file conflict. No large runtime copies are needed.
    $foreignLoader=Join-Path $mode.Game 'winhttp.dll'
    Put $foreignLoader 'unrelated loader'
    $initial=Inventory $mode.Game
    Reject { Invoke-DnoInstall $PackageRoot $mode.Game $mode.Data } '*共享加载器*'
    Check ((Inventory $mode.Game) -eq $initial -and !(Test-Path -LiteralPath $mode.Data)) 'actual IL2CPP package preflight only'
    Remove-Item -LiteralPath $foreignLoader
    Write-Output 'PASS actual IL2CPP payload checksums and Doorstop settings before shared-loader conflict'
}
$before=Inventory $mode.Game
DnoSave $future $testManifest
Reject { Invoke-DnoInstall $badPackage $mode.Game $mode.Data } '*IL2CPP*'
$future.Il2CppFiles=$overlay+@($overlay[1]);DnoSave $future $testManifest
Reject { Invoke-DnoInstall $badPackage $mode.Game $mode.Data } '*Repeated IL2CPP*'
$future.Il2CppFiles=$overlay+@(OverlayFile 'BepInEx\plugins\Other\other.dll' 'foreign');DnoSave $future $testManifest
Reject { Invoke-DnoInstall $badPackage $mode.Game $mode.Data } '*ownership*'
$wrongConfig=OverlayFile 'doorstop_config.ini' ($ilConfig.Replace('DnoCoop.Il2Cpp.dll','Other.dll')) 'Shared'
$future.Il2CppFiles=@($wrongConfig)+$overlay[1..3];DnoSave $future $testManifest
Reject { Invoke-DnoInstall $badPackage $mode.Game $mode.Data } '*Invalid IL2CPP loader setting*'
Put (Join-Path $badPackage $overlay[0].Source) $ilConfig
$future.Il2CppFiles=$overlay;DnoSave $future $testManifest
Put (Join-Path $badPackage $overlay[2].Source) 'bad hash'
Reject { Invoke-DnoInstall $badPackage $mode.Game $mode.Data } '*发行包校验失败*'
Put (Join-Path $badPackage $overlay[2].Source) 'coreclr'
Check ((Inventory $mode.Game) -eq $before -and !(Test-Path -LiteralPath $mode.Data)) 'incomplete, duplicate, foreign or damaged IL2CPP inputs cannot write'
Write-Output 'PASS IL2CPP overlay validation before mutation'

# The fixture intentionally keeps a stale Managed\DNO.Main.dll alongside the IL2CPP markers.
$monoDoor=DnoHash (Join-Path $badPackage ($future.Files | Where-Object Path -eq 'doorstop_config.ini').Source)
$save=Join-Path $mode.Data 'profiles\cooperative\save.json'
Put $save 'retained'
$result=Invoke-DnoInstall $badPackage $mode.Game $mode.Data
$effective=[pscustomobject]@{Files=@($future.Files | Where-Object Path -ne 'doorstop_config.ini')+$overlay}
FinalFiles $mode $effective
Check ($result.Runtime -eq 'IL2CPP' -and (DnoReadJson $modeState).Runtime -eq 'IL2CPP' -and (DnoReadJson $modeReceipt).Runtime -eq 'IL2CPP') 'IL2CPP selected and recorded'
Check ((Invoke-DnoInstall $badPackage $mode.Game $mode.Data).Status -eq 'AlreadyCurrent') 'same IL2CPP package is a no-op'
Remove-Item -LiteralPath $assembly,$metadata
$result=Invoke-DnoInstall $badPackage $mode.Game $mode.Data
Check ($result.Runtime -eq 'Mono' -and (DnoHash $door) -eq $monoDoor -and !(Test-Path -LiteralPath $ilEntry)) 'same package switches back to Mono and retires IL2CPP'
FinalFiles $mode $future
Put $assembly 'native';Put $metadata 'metadata'
$result=Invoke-DnoInstall $badPackage $mode.Game $mode.Data
Check ($result.Runtime -eq 'IL2CPP' -and (DnoHash $door) -eq $overlay[0].SHA256) 'owned Mono config replaced by IL2CPP'
Invoke-DnoRollback $mode.Game $mode.Data | Out-Null
Check ((DnoReadJson $modeState).Runtime -eq 'Mono' -and (DnoHash $door) -eq $monoDoor -and !(Test-Path -LiteralPath $ilEntry) -and [IO.File]::ReadAllText($save) -eq 'retained') 'rollback restores prior program and preserves saves'
Put $door 'third-party config'
$before=Inventory $mode.Game;$stateHash=DnoHash $modeState
Reject { Invoke-DnoInstall $badPackage $mode.Game $mode.Data } '*共享加载器*'
Check ((Inventory $mode.Game) -eq $before -and (DnoHash $modeState) -eq $stateHash) 'IL2CPP cannot replace third-party Doorstop config'
Write-Output 'PASS IL2CPP and Mono selection, receipts, idempotence, retirement, rollback and shared loader protection'

[ordered]@{Status='PASS';Specification='docs/INSTALL-SPEC.md';Suite='Fixed lifecycle contracts; no legacy DLL Cartesian product';FixtureRoot=$root;ManifestSHA256=(DnoHash (Join-Path $PackageRoot 'manifest.json'));GameOperationsPerformed=$false} | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $repo 'artifacts\installer-contract.json') -Encoding UTF8
Write-Output 'PASS unified installer contracts'
