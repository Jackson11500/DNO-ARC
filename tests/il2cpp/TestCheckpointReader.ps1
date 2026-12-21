# Isolated synthetic checkpoints only. No game binaries or player data.
$ErrorActionPreference = 'Stop'
$repo = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
. (Join-Path $repo 'build\Il2CppReferences.ps1')
$out = Join-Path $repo 'artifacts\il2cpp-checkpoint'
New-Item -ItemType Directory -Path $out -Force | Out-Null
$result = Join-Path $out 'result.txt'
Set-Content -LiteralPath $result -Value 'Checkpoint verification pending' -Encoding ASCII
$program = Join-Path $out 'TestCheckpointReader.exe'
$core = Join-Path $out 'DnoCoop.Core.dll'
Copy-Item -LiteralPath (Join-Path $repo 'artifacts\build\mod\DnoCoop.Core.dll') -Destination $core -Force
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$compile = @('/nologo', '/langversion:5', '/optimize+', '/codepage:65001', '/platform:x64',
    '/noconfig', '/nostdlib', '/main:TestCheckpointReader', ('/out:' + $program), ('/r:' + $core))
$compile += @(Get-Il2CppReferences | ForEach-Object { '/r:' + $_ })
$compile += Join-Path $repo 'src\Il2Cpp\NativeSaveFacts.cs'
$compile += Join-Path $repo 'src\Il2Cpp\WorldFiles.cs'
$compile += Join-Path $repo 'src\Il2Cpp\CheckpointReader.cs'
$compile += Join-Path $PSScriptRoot 'TestWorldFiles.cs'
$compile += Join-Path $PSScriptRoot 'TestCheckpointReader.cs'
& $csc @compile
if ($LASTEXITCODE -ne 0) { throw 'Checkpoint verification failed to compile' }
$config = '{"runtimeOptions":{"tfm":"net8.0","rollForward":"LatestPatch","framework":{"name":"Microsoft.NETCore.App","version":"8.0.0"}}}'
Set-Content -LiteralPath (Join-Path $out 'TestCheckpointReader.runtimeconfig.json') -Encoding ASCII -Value $config
$dotnet = (Get-Command -Name dotnet.exe -CommandType Application -ErrorAction Stop).Source
$lines = & $dotnet $program
$code = $LASTEXITCODE
$lines | Set-Content -LiteralPath $result -Encoding UTF8
$lines
if ($code -ne 0 -or !($lines -match '^Runtime 8\.0\.') -or !($lines -match '^Checks passed [1-9][0-9]*$')) {
    throw "CoreCLR 8 checkpoint verification failed (exit code $code). See $result"
}
