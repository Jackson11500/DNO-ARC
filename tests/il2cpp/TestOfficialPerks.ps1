# No game process or installed files needed. Compile the production reader
# against both the real bridge and a read-only in-memory test bridge.
param([string]$Members = '')
$ErrorActionPreference = 'Stop'
$repo = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$out = Join-Path $repo 'artifacts\il2cpp-official-perks'
New-Item -ItemType Directory -Path $out -Force | Out-Null
$result = Join-Path $out $(if ($Members) { 'metadata.txt' } else { 'result.txt' })
Set-Content -LiteralPath $result -Value 'Perk verification pending' -Encoding ASCII
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$csc = Join-Path $framework 'csc.exe'
$program = Join-Path $out 'TestOfficialPerks.exe'
$core = Join-Path $out 'DnoCoop.Core.dll'
Copy-Item -LiteralPath (Join-Path $repo 'artifacts\build\mod\DnoCoop.Core.dll') -Destination $core -Force
$src = Join-Path $repo 'src\Il2Cpp'
$compile = @('/nologo', '/langversion:5', '/optimize+', '/unsafe', '/codepage:65001', '/platform:x64',
    ('/r:' + $core), ('/r:' + (Join-Path $framework 'netstandard.dll')),
    (Join-Path $src 'MapCatalog.cs'), (Join-Path $src 'OfficialPerks.cs'))
& $csc /target:library ('/out:' + (Join-Path $out 'OfficialPerks.Contract.dll')) @compile (Join-Path $src 'Native.cs')
if ($LASTEXITCODE) { throw 'Native official perk adapter did not compile' }
& $csc ('/out:' + $program) @compile (Join-Path $PSScriptRoot 'TestOfficialPerks.cs')
if ($LASTEXITCODE) { throw 'Official perk fixture did not compile' }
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
    throw "Official perk verification failed (exit $code). See $result"
}
