param([switch]$NoZip)
$ErrorActionPreference='Stop'
$repo=Split-Path $PSScriptRoot -Parent
$release=Get-Content -LiteralPath (Join-Path $PSScriptRoot 'release.json') -Raw | ConvertFrom-Json
$name='DNO-Multiplayer-'+$release.Version
$package=Join-Path $repo ('outputs\'+$name)
# Refuse dirty staging rather than silently adding files to a release.
if (Test-Path -LiteralPath $package) {
    $resolved=(Resolve-Path -LiteralPath $package).Path
    $outputRoot=[IO.Path]::GetFullPath((Join-Path $repo 'outputs')).TrimEnd('\')+'\'
    if (!$resolved.StartsWith($outputRoot,[StringComparison]::OrdinalIgnoreCase) -or (Get-Item -LiteralPath $resolved).Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Unexpected release staging path' }
    Remove-Item -LiteralPath $resolved -Recurse -Force
}
New-Item -ItemType Directory -Path (Join-Path $package 'installer'),(Join-Path $package 'tools') -Force | Out-Null
$files=New-Object 'System.Collections.Generic.List[object]'
function Payload([string]$Source,[string]$Target,[string]$Policy='Managed') {
    $relative='payload\'+$Target
    $dest=Join-Path $package $relative;New-Item -ItemType Directory -Path (Split-Path $dest -Parent) -Force | Out-Null
    Copy-Item -LiteralPath $Source -Destination $dest -Force
    $files.Add([pscustomobject]@{Source=$relative;Path=$Target;Policy=$Policy;SHA256=(Get-FileHash -LiteralPath $dest).Hash})
}
$mod=Join-Path $repo 'artifacts\build\mod'
$provenance=Get-Content -LiteralPath (Join-Path $repo 'artifacts\build\provenance.json') -Raw | ConvertFrom-Json
if ((Get-FileHash -LiteralPath (Join-Path $PSScriptRoot 'vendor-lock.json')).Hash -ne $provenance.InputLock) { throw 'Vendor lock changed; rebuild before packaging' }
$vendorLock=Get-Content -LiteralPath (Join-Path $PSScriptRoot 'vendor-lock.json') -Raw | ConvertFrom-Json
foreach ($entry in $vendorLock.Files) { if ((Get-FileHash -LiteralPath (Join-Path $repo $entry.Path)).Hash -ne $entry.SHA256) { throw ('Vendor file changed: '+$entry.Path) } }
if (@(Get-ChildItem -LiteralPath (Join-Path $repo 'src') -File -Recurse -Filter '*.cs').Count -ne @($provenance.Sources).Count) { throw 'Source inventory changed; rebuild before packaging' }
foreach ($entry in $provenance.Files) { if ((Get-FileHash -LiteralPath (Join-Path $mod $entry.Name)).Hash -ne $entry.SHA256) { throw 'Build output changed after provenance was recorded' } }
foreach ($entry in $provenance.Sources) { if ((Get-FileHash -LiteralPath (Join-Path $repo $entry.Path)).Hash -ne $entry.SHA256) { throw 'Sources changed; rebuild before packaging' } }
foreach ($file in Get-ChildItem -LiteralPath $mod -Filter *.dll) {
    $target=if ($file.Name -eq 'DnoCoop.Preloader.dll') { 'BepInEx\patchers\DnoCoop\'+$file.Name } else { 'BepInEx\plugins\DnoCoop\'+$file.Name }
    Payload $file.FullName $target
}
$loader=Join-Path $repo 'vendor\loader'
foreach ($file in Get-ChildItem -LiteralPath $loader -File -Recurse -Force) {
    $relative=$file.FullName.Substring($loader.Length+1)
    if ($relative -eq 'changelog.txt') { continue }
    Payload $file.FullName $relative 'Shared'
}
foreach ($file in Get-ChildItem -LiteralPath (Join-Path $repo 'vendor\support') -File) { Payload $file.FullName ('BepInEx\DnoCoopSupport\'+$file.Name) }
foreach ($file in Get-ChildItem -LiteralPath (Join-Path $repo 'vendor\internet') -File) {
    $policy=if ($file.Name -in @('internet-frpc.toml','internet-cert.sha256')) { 'Preserve' } else { 'Managed' }
    Payload $file.FullName ('BepInEx\DnoCoopSupport\'+$file.Name) $policy
}
Payload (Join-Path $repo 'vendor\licenses\LiteNetLib.txt') 'BepInEx\DnoCoopSupport\licenses\LiteNetLib.txt'
$ilFiles=New-Object 'System.Collections.Generic.List[object]'
function IlPayload([string]$Source,[string]$Target,[string]$Hash,[string]$Policy='Managed') {
    $relative='payload-il2cpp\'+$Target
    $dest=Join-Path $package $relative
    New-Item -ItemType Directory -Path (Split-Path $dest -Parent) -Force | Out-Null
    Copy-Item -LiteralPath $Source -Destination $dest -Force
    if ((Get-FileHash -LiteralPath $dest).Hash -ne $Hash) { throw ('IL2CPP output changed: '+$Target) }
    $ilFiles.Add([pscustomobject]@{Source=$relative;Path=$Target;Policy=$Policy;SHA256=$Hash})
}
$ilRoot='BepInEx\DnoCoopSupport\Il2Cpp\'
foreach ($file in @('doorstop_config.ini','DnoCoop.Il2Cpp.dll')) {
    $record=@($provenance.Il2CppFiles | Where-Object Name -eq $file)
    if ($record.Count -ne 1) { throw ('Missing IL2CPP build output: '+$file) }
    $source=Join-Path $repo ('artifacts\build\il2cpp\'+$file)
    if ($file -eq 'doorstop_config.ini') { IlPayload $source $file $record[0].SHA256 'Shared' }
    else { IlPayload $source ($ilRoot+$file) $record[0].SHA256 }
}
$runtimeFiles=@($vendorLock.Files | Where-Object Path -like 'vendor\dotnet-8.0.28-win-x64\*')
foreach ($runtimeName in @('coreclr.dll','System.Private.CoreLib.dll','LICENSE.txt','ThirdPartyNotices.txt')) {
    if (('vendor\dotnet-8.0.28-win-x64\'+$runtimeName) -notin $runtimeFiles.Path) { throw ('Missing CLR input: '+$runtimeName) }
}
foreach ($entry in $runtimeFiles) {
    IlPayload (Join-Path $repo $entry.Path) ($ilRoot+'dotnet\'+[IO.Path]::GetFileName($entry.Path)) $entry.SHA256
}
$encoding=New-Object Text.UTF8Encoding($true)
$bep="[Logging.Console]`r`nEnabled = false`r`n[Logging.Disk]`r`nEnabled = true`r`nWriteUnityLog = true`r`n[Chainloader]`r`nHideManagerGameObject = true`r`n"
$temp=Join-Path $repo 'artifacts\default-bep.cfg';[IO.File]::WriteAllText($temp,$bep,$encoding);Payload $temp 'BepInEx\config\BepInEx.cfg' 'Preserve'
$collect='@echo off'+"`r`n"+'powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0BepInEx\DnoCoopSupport\collect-steam-logs.ps1"'+"`r`npause`r`n"
$temp=Join-Path $repo 'artifacts\collect.cmd';[IO.File]::WriteAllText($temp,$collect,[Text.Encoding]::ASCII);Payload $temp 'DnoCoop-Collect-Logs.cmd'
foreach ($file in @('Install.ps1','Install.Core.ps1')) { Copy-Item -LiteralPath (Join-Path $repo ('installer\'+$file)) -Destination (Join-Path $package 'installer') -Force }
$install='@echo off'+"`r`n"+'powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0installer\Install.ps1" %*'+"`r`n"+'set "DNO_EXIT=%ERRORLEVEL%"'+"`r`npause`r`n"+'exit /b %DNO_EXIT%'+"`r`n"
[IO.File]::WriteAllText((Join-Path $package '安装mod.cmd'),$install,[Text.Encoding]::ASCII)
$rollback=$install.Replace('"%~dp0installer\Install.ps1" %*','"%~dp0..\installer\Install.ps1" -Rollback %*')
[IO.File]::WriteAllText((Join-Path $package 'tools\回退上次安装.cmd'),$rollback,[Text.Encoding]::ASCII)
Copy-Item -LiteralPath (Join-Path $repo 'docs\PLAYER-GUIDE.md') -Destination (Join-Path $package '使用说明.md') -Force
Copy-Item -LiteralPath (Join-Path $repo 'docs\INSTALL-SPEC.md') -Destination (Join-Path $package '安装规范.md') -Force
# Keep the release notes referenced by the player guide available offline.
foreach ($doc in @('SESSION-RECOVERY.md','CINEMATIC-RECOVERY.md','TACTICAL.md','LOBBY-CONTROLS.md','SESSION-CONTROLS.md','PEER-PRESENCE.md','IL2CPP.md')) {
    Copy-Item -LiteralPath (Join-Path $repo ('docs\'+$doc)) -Destination (Join-Path $package $doc) -Force
}
$release | Add-Member -NotePropertyName Files -NotePropertyValue @($files.ToArray())
$release | Add-Member -NotePropertyName Il2CppFiles -NotePropertyValue @($ilFiles.ToArray())
$release | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath (Join-Path $package 'manifest.json') -Encoding UTF8
if (!$NoZip) {
    $zip=Join-Path $repo ('outputs\'+$name+'.zip');Compress-Archive -LiteralPath $package -DestinationPath $zip -Force
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $archive=[IO.Compression.ZipFile]::OpenRead($zip)
    try {
        foreach ($file in Get-ChildItem -LiteralPath $package -File -Recurse -Force) {
            $relative=$file.FullName.Substring($package.Length+1).Replace('\','/')
            $entry=$archive.GetEntry($name+'/'+$relative);if (!$entry) { throw ('File missing from ZIP: '+$relative) }
            $stream=$entry.Open();$sha=[Security.Cryptography.SHA256]::Create()
            try { $hash=[BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-','') } finally { $sha.Dispose();$stream.Dispose() }
            if ($hash -ne (Get-FileHash -LiteralPath $file.FullName).Hash) { throw ('ZIP file checksum failed: '+$relative) }
        }
    } finally { $archive.Dispose() }
    [ordered]@{Package=$zip;SHA256=(Get-FileHash -LiteralPath $zip).Hash;ManifestVerified=$true;Files=$files.Count;Il2CppFiles=$ilFiles.Count;Version=$release.Version} | ConvertTo-Json | Tee-Object -FilePath (Join-Path $repo 'artifacts\release-verification.json')
}
