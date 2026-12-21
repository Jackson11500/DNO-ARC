# Windows PowerShell 5.1. Use only a new local fixture, never a Steam path.
param()
$ErrorActionPreference='Stop'
$repo=Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$release=Get-Content -LiteralPath (Join-Path $repo 'build\release.json') -Raw -Encoding UTF8 | ConvertFrom-Json
if ($release.Version -notmatch '^[a-z0-9][a-z0-9.-]*$') { throw 'Invalid release name' }
$package=Join-Path $repo ('outputs\DNO-Multiplayer-'+$release.Version)
$manifestPath=Join-Path $package 'manifest.json'
$manifest=Get-Content -LiteralPath $manifestPath -Raw -Encoding UTF8 | ConvertFrom-Json
if ($manifest.Version -ne $release.Version -or !$manifest.Il2CppFiles) { throw 'Current dual-runtime release package required' }
. (Join-Path $package 'installer\Install.Core.ps1')
$root=DnoPath $repo 'artifacts\il2cpp-full-install'
New-Item -ItemType Directory -Path $root -Force | Out-Null
$run=DnoPath $root ([guid]::NewGuid().ToString('N').Substring(0,12))
New-Item -ItemType Directory -Path $run | Out-Null
$game=DnoPath $run 'game'
$data=DnoPath $run 'data'
$statePath=DnoPath $data 'installation\unified\current.json'
$receiptPath=DnoPath $data 'installation\steam-install.json'
$ilRoot='BepInEx\DnoCoopSupport\Il2Cpp\'
$ilFiles=@($manifest.Files | Where-Object Path -ne 'doorstop_config.ini')+@($manifest.Il2CppFiles)

function Assert-InstallResult([bool]$Ok,[string]$Message) {
    if (!$Ok) { throw "Full runtime fixture failed in $run. $Message" }
}
function Write-FixtureText([string]$Path,[string]$Text) {
    DnoWrite $Path ([Text.Encoding]::UTF8.GetBytes($Text))
}
function Test-FixtureInventory([string]$Mode,$Selected) {
    $expected=@{}
    foreach ($entry in $Selected) {
        Assert-InstallResult (!$expected.ContainsKey($entry.Path)) ('Duplicate target '+$entry.Path)
        $expected[$entry.Path]=$entry
        Assert-InstallResult ((DnoHash (DnoPath $game $entry.Path)) -eq $entry.SHA256) ('Installed bytes differ for '+$entry.Path)
    }
    foreach ($path in $statePath,$receiptPath) {
        $record=DnoReadJson $path
        Assert-InstallResult ($record.Runtime -eq $Mode -and $record.Version -eq $release.Version -and $record.GameRoot -eq $game -and $record.DataRoot -eq $data) 'Incorrect runtime receipt'
        $recorded=@{}
        foreach ($entry in $record.Files) {
            Assert-InstallResult (!$recorded.ContainsKey($entry.Path)) ('Duplicate record '+$entry.Path)
            $recorded[$entry.Path]=$entry
        }
        foreach ($entry in $Selected) {
            $actual=$recorded[$entry.Path]
            Assert-InstallResult ($actual.Sha256 -eq $entry.SHA256 -and $actual.Policy -eq $entry.Policy) ('Incorrect record '+$entry.Path)
        }
        Assert-InstallResult ($recorded.Count -eq ($expected.Count+2)) 'Unexpected receipt size'
    }
    foreach ($file in @(DnoFiles (DnoPath $game $ilRoot))) {
        Assert-InstallResult ($expected.ContainsKey($file.FullName.Substring($game.Length+1))) ('Stale runtime file '+$file.Name)
    }
    foreach ($path in $personal.Keys) {
        Assert-InstallResult ((DnoHash $path) -eq $personal[$path]) ('Personal or unrelated file changed '+$path)
    }
    Assert-InstallResult (!(Test-Path -LiteralPath (DnoPath $data 'installation\unified\active.json'))) 'Open transaction'
}

# Independently verify the flat CoreCLR inventory against vendor-lock, not
# just the installer's receipt. A missing framework assembly must be caught.
$lock=Get-Content -LiteralPath (Join-Path $repo 'build\vendor-lock.json') -Raw -Encoding UTF8 | ConvertFrom-Json
$runtimeFiles=@($lock.Files | Where-Object { $_.Path -like 'vendor\dotnet-*\*' })
$overlay=@{}
foreach ($entry in $manifest.Il2CppFiles) { $overlay[$entry.Path]=$entry }
Assert-InstallResult ($runtimeFiles.Count -gt 0) 'No locked runtime found'
foreach ($source in $runtimeFiles) {
    $target=$ilRoot+'dotnet\'+[IO.Path]::GetFileName($source.Path)
    Assert-InstallResult ($overlay[$target].SHA256 -eq $source.SHA256) ('Missing or changed locked runtime file '+$target)
}

# These inert marker files are never executed or opened as assemblies.
Write-FixtureText (DnoPath $game 'Diplomacy is Not an Option.exe') 'fixture'
Write-FixtureText (DnoPath $game 'Diplomacy is Not an Option_Data\Managed\DNO.Main.dll') 'stale marker'
$assembly=DnoPath $game 'GameAssembly.dll'
$metadata=DnoPath $game 'Diplomacy is Not an Option_Data\il2cpp_data\Metadata\global-metadata.dat'
Write-FixtureText $assembly 'fixture'
Write-FixtureText $metadata 'fixture'
$steam=DnoPath $game 'DnoCoop.Steam.ini'
$room=DnoPath $game 'BepInEx\config\DnoCoop.Room.cfg'
$other=DnoPath $game 'BepInEx\plugins\Other\keep.txt'
$save=DnoPath $data 'profiles\cooperative\save.json'
Write-FixtureText $steam ("Format=1"+[Environment]::NewLine+"Enabled=false"+[Environment]::NewLine+"DataRoot=$data")
Write-FixtureText $room ('[Room]'+[Environment]::NewLine+'MaxPlayers=4'+[Environment]::NewLine+'RequireJoinCode=true')
Write-FixtureText $save '{"keep":1}'
Write-FixtureText $other 'unrelated'
$personal=@{}
foreach ($path in $steam,$room,$save,$other) { $personal[$path]=DnoHash $path }
Write-Output ('Testing '+$release.Version+' with '+$runtimeFiles.Count+' runtime files in '+$run)

$first=Invoke-DnoInstall $package $game $data
Assert-InstallResult ($first.Status -eq 'Installed' -and $first.Runtime -eq 'IL2CPP') 'Failed native selection'
Test-FixtureInventory 'IL2CPP' $ilFiles
$firstState=DnoHash $statePath
$again=Invoke-DnoInstall $package $game $data
Assert-InstallResult ($again.Status -eq 'AlreadyCurrent' -and $again.Runtime -eq 'IL2CPP' -and (DnoHash $statePath) -eq $firstState) 'Repeat installation changed state'
Write-Output 'PASS full IL2CPP installation and repeat'

# Simulate the other layout only inside this fixture. Rollback must restore
# every retired framework file, including the longest names, byte-for-byte.
Remove-Item -LiteralPath $assembly,$metadata
$mono=Invoke-DnoInstall $package $game $data
Assert-InstallResult ($mono.Status -eq 'Installed' -and $mono.Runtime -eq 'Mono') 'Failed Mono selection'
Test-FixtureInventory 'Mono' $manifest.Files
Write-FixtureText $save '{"keep":2}'
$personal[$save]=DnoHash $save
Write-FixtureText $assembly 'fixture'
Write-FixtureText $metadata 'fixture'
$restored=Invoke-DnoRollback $game $data
Assert-InstallResult ($restored.Status -eq 'RolledBack' -and (DnoHash $statePath) -eq $firstState) 'Original receipt not restored'
Test-FixtureInventory 'IL2CPP' $ilFiles
$paths=@(Get-ChildItem -LiteralPath $run -Recurse -Force -File)
Assert-InstallResult (!($paths | Where-Object Extension -eq '.pending')) 'Temporary files left behind'
$proof=Join-Path $run 'result.json'
[ordered]@{
    Status='PASS'; Version=$release.Version; ManifestSHA256=(DnoHash $manifestPath)
    PowerShell=$PSVersionTable.PSVersion.ToString(); FixtureRoot=$run
    MonoFiles=$manifest.Files.Count; Il2CppFiles=$ilFiles.Count; CoreClrFiles=$runtimeFiles.Count
    LongestPath=($paths.FullName | ForEach-Object { $_.Length } | Measure-Object -Maximum).Maximum
    Verified='IL2CPP install, repeat, Mono switch, rollback, retained personal files and unrelated mod'
    GameOperationsPerformed=$false
} | ConvertTo-Json | Set-Content -LiteralPath $proof -Encoding UTF8
Write-Output ('PASS full runtime switch, recovery of runtime files and personal data. '+$proof)
