# Compile the real bridge, then run the same adapter and ReplicaGuard over
# typed local doubles. The executable never imports native game functions.
param([string]$Members = '')
$ErrorActionPreference = 'Stop'
$repo = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$src = Join-Path $repo 'src\Il2Cpp'
$access = Join-Path $src 'NativeReplicaAccess.cs'
$out = Join-Path $repo 'artifacts\il2cpp-native-replica-access'
New-Item -ItemType Directory -Path $out -Force | Out-Null
$result = Join-Path $out $(if ($Members) { 'metadata.txt' } else { 'result.txt' })
Set-Content -LiteralPath $result -Value 'Native replica access checks pending' -Encoding ASCII
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$source = @((Join-Path $src 'NativeWorldBinding.cs'), (Join-Path $src 'ReplicaGuard.cs'), (Join-Path $src 'ReplicaAccessContracts.cs'),
    (Join-Path $src 'NativeSystems.cs'), $access)
$opts = @('/nologo','/langversion:5','/platform:x64','/unsafe','/codepage:65001','/optimize+')
& $csc @opts '/target:library' ('/out:' + (Join-Path $out 'NativeReplicaAccessCompile.dll')) @source (Join-Path $src 'Native.cs') (Join-Path $src 'Native.Box.cs')
if ($LASTEXITCODE) { throw 'Native replica access bridge did not compile' }
$program = Join-Path $out 'TestNativeReplicaAccess.exe'
& $csc @opts ('/out:' + $program) @source (Join-Path $PSScriptRoot 'TestNativeReplicaAccess.cs')
if ($LASTEXITCODE) { throw 'Native replica access fixture did not compile' }
$arguments = @()
if ($Members) {
    $manifest = Get-Content -LiteralPath (Join-Path (Split-Path $Members -Parent) 'result.json') -Raw | ConvertFrom-Json
    if (!$manifest.ContractsTested -or (Get-FileHash -LiteralPath $Members).Hash -ne $manifest.MembersSHA256) {
        throw 'Inconsistent static member report'
    }
    $arguments += (Resolve-Path -LiteralPath $Members).Path
}
$config = '{"runtimeOptions":{"tfm":"net8.0","rollForward":"LatestPatch","framework":{"name":"Microsoft.NETCore.App","version":"8.0.0"}}}'
Set-Content -LiteralPath (Join-Path $out 'TestNativeReplicaAccess.runtimeconfig.json') -Encoding ASCII -Value $config
$lines = & dotnet.exe $program @arguments
$code = $LASTEXITCODE
$lines | Set-Content -LiteralPath $result -Encoding UTF8
$lines
if ($code -ne 0 -or !($lines -match '^Runtime 8\.0\.') -or !($lines -match '^Checks passed [1-9][0-9]*$')) {
    throw "Native replica access tests failed (exit $code). See $result"
}
