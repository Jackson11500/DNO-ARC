# No Unity process. Optional metadata audit uses independently generated TSVs.
param([string]$AuditRoot = '')
$ErrorActionPreference = 'Stop'
$repo = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$out = Join-Path $repo 'artifacts\il2cpp-replica'
New-Item -ItemType Directory -Path $out -Force | Out-Null
$result = Join-Path $out 'result.txt'
$audit = @()
if ($AuditRoot) {
    $result = Join-Path $out 'audit.txt'
    $report = Get-Content -LiteralPath (Join-Path $AuditRoot 'result.json') -Raw | ConvertFrom-Json
    $parents = Join-Path $AuditRoot 'members.parents.tsv'
    $members = Join-Path $AuditRoot 'members.tsv'
    if (!$report.ContractsTested -or (Get-FileHash -LiteralPath $parents).Hash -ne $report.ParentsSHA256 -or
        (Get-FileHash -LiteralPath $members).Hash -ne $report.MembersSHA256) { throw 'Inconsistent offline type audit' }
    $audit = @($parents, $members, (Join-Path $out 'inventory.tsv'))
    $report | Select-Object MetadataSHA256, AssemblySHA256, MembersSHA256, ParentsSHA256 |
        ConvertTo-Json | Set-Content -LiteralPath (Join-Path $out 'audit-source.json') -Encoding UTF8
}
Set-Content -LiteralPath $result -Value 'Replica guard verification pending' -Encoding ASCII
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$program = Join-Path $out 'TestReplicaGuard.exe'
& $csc /nologo /langversion:5 /optimize+ /codepage:65001 /platform:x64 ('/out:' + $program) (Join-Path $repo 'src\Il2Cpp\ReplicaGuard.cs') (Join-Path $PSScriptRoot 'TestReplicaGuard.cs')
if ($LASTEXITCODE -ne 0) { throw 'Replica guard verification failed to compile' }
$config = '{"runtimeOptions":{"tfm":"net8.0","rollForward":"LatestPatch","framework":{"name":"Microsoft.NETCore.App","version":"8.0.0"}}}'
Set-Content -LiteralPath (Join-Path $out 'TestReplicaGuard.runtimeconfig.json') -Encoding ASCII -Value $config
$dotnet = (Get-Command -Name dotnet.exe -CommandType Application -ErrorAction Stop).Source
$lines = & $dotnet $program @audit
$code = $LASTEXITCODE
$lines | Set-Content -LiteralPath $result -Encoding UTF8
$lines
if ($code -ne 0 -or !($lines -match '^Runtime 8\.0\.') -or !($lines -match '^Checks passed [1-9][0-9]*$')) {
    throw "CoreCLR 8 replica guard verification failed (exit code $code). See $result"
}
