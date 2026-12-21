# Exercise the production world binding and readiness probe with read-only
# doubles. The real bridge is compiled separately and never loaded here.
param([string]$Members = '')
$ErrorActionPreference = 'Stop'
$repo = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$out = Join-Path $repo 'artifacts\il2cpp-host-readiness'
New-Item -ItemType Directory -Path $out -Force | Out-Null
$result = Join-Path $out $(if ($Members) { 'metadata.txt' } else { 'result.txt' })
Set-Content -LiteralPath $result -Value 'Host readiness verification pending' -Encoding ASCII
$src = Join-Path $repo 'src\Il2Cpp'
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$csc = Join-Path $framework 'csc.exe'
$core = Join-Path $out 'DnoCoop.Core.dll'
Copy-Item -LiteralPath (Join-Path $repo 'artifacts\build\mod\DnoCoop.Core.dll') -Destination $core -Force
$compile = @('/nologo','/langversion:5','/unsafe','/platform:x64','/optimize+','/codepage:65001',
    ('/r:' + (Join-Path $framework 'netstandard.dll')),('/r:' + $core),
    (Join-Path $src 'NativeWorldBinding.cs'),(Join-Path $src 'HostReadiness.cs'))
& $csc '/target:library' ('/out:' + (Join-Path $out 'HostReadinessCompile.dll')) @compile (Join-Path $src 'Native.cs') (Join-Path $src 'Native.Box.cs')
if ($LASTEXITCODE) { throw 'Native host readiness bridge compilation failed' }
$program = Join-Path $out 'TestHostReadiness.exe'
& $csc ('/out:' + $program) @compile (Join-Path $PSScriptRoot 'TestHostReadiness.cs')
if ($LASTEXITCODE) { throw 'Host readiness fixture compilation failed' }
$testArgs = @()
if ($Members) {
    $manifest = Get-Content -LiteralPath (Join-Path (Split-Path $Members -Parent) 'result.json') -Raw | ConvertFrom-Json
    if (!$manifest.ContractsTested -or (Get-FileHash -LiteralPath $Members).Hash -ne $manifest.MembersSHA256) {
        throw 'Inconsistent static members report'
    }
    $testArgs += (Resolve-Path -LiteralPath $Members).Path
}
$lines = & $program @testArgs
$code = $LASTEXITCODE
$lines | Set-Content -LiteralPath $result -Encoding UTF8
$lines
if ($code -ne 0 -or !($lines -match '^Checks passed [1-9][0-9]*$')) {
    throw "Host readiness verification failed (exit $code). See $result"
}
