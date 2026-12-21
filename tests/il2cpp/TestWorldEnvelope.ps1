# Synthetic v1 / LZ4 byte arrays only. No game assemblies or player directories.
$ErrorActionPreference = 'Stop'
$repo = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
. (Join-Path $repo 'build\Il2CppReferences.ps1')
$out = Join-Path $repo 'artifacts\il2cpp-world-envelope'
New-Item -ItemType Directory -Path $out -Force | Out-Null
$result = Join-Path $out 'result.txt'
Set-Content -LiteralPath $result -Value 'Map envelope verification pending' -Encoding ASCII
$program = Join-Path $out 'TestWorldEnvelope.exe'
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$compile = @('/nologo','/langversion:5','/optimize+','/platform:x64','/checked+','/codepage:65001',
    '/noconfig','/nostdlib',('/out:' + $program))
$compile += @(Get-Il2CppReferences | ForEach-Object { '/r:' + $_ })
& $csc @compile (Join-Path $repo 'src\Il2Cpp\WorldPackLimits.cs') (Join-Path $repo 'src\Il2Cpp\WorldEnvelope.cs') (Join-Path $PSScriptRoot 'TestWorldEnvelope.cs')
if ($LASTEXITCODE) { throw 'Map envelope compilation failed' }
$config = '{"runtimeOptions":{"tfm":"net8.0","rollForward":"LatestPatch","framework":{"name":"Microsoft.NETCore.App","version":"8.0.0"}}}'
Set-Content -LiteralPath (Join-Path $out 'TestWorldEnvelope.runtimeconfig.json') -Encoding ASCII -Value $config
$dotnet = (Get-Command -Name dotnet.exe -CommandType Application -ErrorAction Stop).Source
$lines = & $dotnet $program
$code = $LASTEXITCODE
$lines | Set-Content -LiteralPath $result -Encoding UTF8
$lines
if ($code -ne 0 -or !($lines -match '^Runtime 8\.0\.') -or !($lines -match '^Checks passed [1-9][0-9]*$')) {
    throw "Map envelope checks failed (exit code $code). See $result"
}
