# Standalone only. Compile the reader against the real bridge, then run the
# same source against an in-process graph with no IL2CPP import declarations.
param([string]$AuditRoot = '')
$ErrorActionPreference = 'Stop'
$repo = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$out = Join-Path $repo 'artifacts\il2cpp-frame-schedule'
New-Item -ItemType Directory -Path $out -Force | Out-Null
$report = Join-Path $out 'result.txt'
$metadata = @()
if ($AuditRoot) {
    $report = Join-Path $out 'audit.txt'
    $members = Join-Path $AuditRoot 'members.tsv'
    $source = Get-Content -LiteralPath (Join-Path $AuditRoot 'result.json') -Raw | ConvertFrom-Json
    if (!$source.ContractsTested -or (Get-FileHash -LiteralPath $members -Algorithm SHA256).Hash -ne $source.MembersSHA256) {
        throw 'Inconsistent static member table'
    }
    $metadata = @($members)
}
Set-Content -LiteralPath $report -Value 'Offline registration checks pending' -Encoding ASCII
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$reader = Join-Path $repo 'src\Il2Cpp\FrameSchedule.cs'
$options = @('/nologo','/langversion:5','/unsafe','/platform:x64','/codepage:65001','/optimize+')
& $csc @options /target:library ('/out:' + (Join-Path $out 'FrameSchedule.Contract.dll')) $reader (Join-Path $repo 'src\Il2Cpp\Native.cs') (Join-Path $repo 'src\Il2Cpp\Native.Box.cs')
if ($LASTEXITCODE -ne 0) { throw 'Native bridge contract did not compile' }
$exe = Join-Path $out 'TestFrameSchedule.exe'
& $csc @options ('/out:' + $exe) $reader (Join-Path $PSScriptRoot 'TestFrameSchedule.cs')
if ($LASTEXITCODE -ne 0) { throw 'Frame graph fixture did not compile' }
$config = '{"runtimeOptions":{"tfm":"net8.0","rollForward":"LatestPatch","framework":{"name":"Microsoft.NETCore.App","version":"8.0.0"}}}'
Set-Content -LiteralPath (Join-Path $out 'TestFrameSchedule.runtimeconfig.json') -Value $config -Encoding ASCII
$lines = & dotnet.exe $exe @metadata
$code = $LASTEXITCODE
$lines | Set-Content -LiteralPath $report -Encoding UTF8
$lines
if ($code -ne 0 -or !($lines -match '^Runtime 8\.0\.') -or !($lines -match '^Checks passed [1-9][0-9]*$')) {
    throw "Frame registration checks failed (exit code $code). See $report"
}
