# Test the actual data-root parser and listing with an isolated local profile.
param([switch]$Junction)
$ErrorActionPreference = 'Stop'
$repo = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
. (Join-Path $repo 'build\Il2CppReferences.ps1')
$out = Join-Path $repo 'artifacts\il2cpp-save-list'
New-Item -ItemType Directory -Path $out -Force | Out-Null
$mode = if ($Junction) { 'junction' } else { 'isolated' }
$result = Join-Path $out 'result.txt'
if ($Junction) { $result = Join-Path $out 'junction.txt' }
Set-Content -LiteralPath $result -Value 'Save list verification pending' -Encoding ASCII
$program = Join-Path $out 'TestSaveList.exe'
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$compile = @('/nologo', '/langversion:5', '/optimize+', '/codepage:65001', '/platform:x64',
    '/noconfig', '/nostdlib', '/unsafe', '/main:TestSaveList', ('/out:' + $program))
$compile += @(Get-Il2CppReferences | ForEach-Object { '/r:' + $_ })
foreach ($name in @('DnoCoop.Core.dll', 'DnoCoop.Transport.dll', 'LiteNetLib.dll')) {
    Copy-Item -LiteralPath (Join-Path $repo "artifacts\build\mod\$name") -Destination $out -Force
    $compile += '/r:' + (Join-Path $out $name)
}
$compile += @(Get-ChildItem -LiteralPath (Join-Path $repo 'src\Il2Cpp') -Filter '*.cs' -File | ForEach-Object { $_.FullName })
$compile += Join-Path $PSScriptRoot 'TestSaveList.cs'
& $csc @compile
if ($LASTEXITCODE -ne 0) { throw 'Save list test failed to compile' }
$config = '{"runtimeOptions":{"tfm":"net8.0","rollForward":"LatestPatch","framework":{"name":"Microsoft.NETCore.App","version":"8.0.0"}}}'
Set-Content -LiteralPath (Join-Path $out 'TestSaveList.runtimeconfig.json') -Encoding ASCII -Value $config
$id = [Guid]::NewGuid().ToString('N')
$fixture = Join-Path $out $id
if ($Junction) {
    $saves = Join-Path $fixture 'data\profiles\cooperative\coop-saves'
    $target = Join-Path $fixture 'link-target'
    New-Item -ItemType Directory -Path $saves, $target -Force | Out-Null
    New-Item -ItemType Junction -Path (Join-Path $saves 'checkpoint-link') -Target $target | Out-Null
}
$dotnet = (Get-Command -Name dotnet.exe -CommandType Application -ErrorAction Stop).Source
$lines = & $dotnet $program $id $mode
$code = $LASTEXITCODE
$lines | Set-Content -LiteralPath $result -Encoding UTF8
$lines
if ($code -ne 0 -or !($lines -match '^Runtime 8\.0\.') -or !($lines -match '^Checks passed [1-9][0-9]*$')) {
    throw "CoreCLR 8 save list verification failed (exit code $code). See $result"
}
