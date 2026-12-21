# Standalone test is metadata-independent. Pass -Allowlist for regeneration
# and a second comparison between the compiled graph and source TSVs.
param([string]$Allowlist,[string]$Members)
$ErrorActionPreference = 'Stop'
$repo = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
. (Join-Path $repo 'build\Il2CppReferences.ps1')
$src = Join-Path $repo 'src\Il2Cpp'
$contract = Join-Path $src 'WorldContract.cs'
$out = Join-Path $repo 'artifacts\il2cpp-world-contract'
New-Item -ItemType Directory -Path $out -Force | Out-Null
$result = Join-Path $out $(if ($Allowlist) { 'audit.txt' } else { 'result.txt' })
Set-Content -LiteralPath $result -Value 'Contract checks pending' -Encoding ASCII
$audit = @()
$sourceChecks = @()
if ($Allowlist) {
    $audit += (Resolve-Path -LiteralPath $Allowlist).Path
    $sourceChecks = & (Join-Path $PSScriptRoot 'Generate-WorldContract.ps1') -Allowlist $Allowlist -Members $Members -OutputFile $contract -VerifyOnly
} elseif ($Members) { throw 'Supply the associated -Allowlist directory' }
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$program = Join-Path $out 'TestWorldContract.exe'
$opts = @('/nologo','/langversion:5','/optimize+','/platform:x64','/checked+','/codepage:65001','/noconfig','/nostdlib')
$opts += @(Get-Il2CppReferences | ForEach-Object { '/r:' + $_ })
& $csc @opts ('/out:' + $program) $contract (Join-Path $src 'WorldPackLimits.cs') (Join-Path $src 'WorldSchemaCheck.cs') (Join-Path $PSScriptRoot 'TestWorldContract.cs')
if ($LASTEXITCODE) { throw 'World contract compilation failed' }
$config = '{"runtimeOptions":{"tfm":"net8.0","rollForward":"LatestPatch","framework":{"name":"Microsoft.NETCore.App","version":"8.0.0"}}}'
Set-Content -LiteralPath (Join-Path $out 'TestWorldContract.runtimeconfig.json') -Encoding ASCII -Value $config
$lines = & dotnet.exe $program @audit
$code = $LASTEXITCODE
@($sourceChecks) + @($lines) | Set-Content -LiteralPath $result -Encoding UTF8
$sourceChecks
$lines
if ($code -ne 0 -or !($lines -match '^Runtime 8\.0\.') -or !($lines -match '^Checks passed [1-9][0-9]*$')) {
    throw "World contract checks failed (exit $code). See $result"
}
