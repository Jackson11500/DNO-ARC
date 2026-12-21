# Only the checked offline TSVs produced by Resolve-Types.ps1. No game or save access.
$ErrorActionPreference = 'Stop'
$repo = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$source = Join-Path $repo 'artifacts\verification\il2cpp-types'
$members = Join-Path $source 'members.tsv'
$parents = Join-Path $source 'members.parents.tsv'
$manifest = Get-Content -LiteralPath (Join-Path $source 'result.json') -Raw | ConvertFrom-Json
function Assert-WorldSchemaSource {
    if (!$manifest.ContractsTested -or
        (Get-FileHash -LiteralPath $members -Algorithm SHA256).Hash -ne $manifest.MembersSHA256 -or
        (Get-FileHash -LiteralPath $parents -Algorithm SHA256).Hash -ne $manifest.ParentsSHA256) {
        throw 'Missing or inconsistent verified v112 metadata tables'
    }
}
Assert-WorldSchemaSource
$out = Join-Path $repo 'artifacts\verification\il2cpp-world-schema'
New-Item -ItemType Directory -Path $out -Force | Out-Null
$exe = Join-Path $out 'WorldSchema.exe'
$result = Join-Path $out 'result.json'
'{"Complete":false}' | Set-Content -LiteralPath $result -Encoding ASCII
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
& $csc /nologo /optimize+ /checked+ /langversion:5 /codepage:65001 "/out:$exe" (Join-Path $PSScriptRoot 'WorldSchema.cs')
if ($LASTEXITCODE) { throw 'World declaration audit failed to compile' }
$lines = & $exe $members $parents $out
if ($LASTEXITCODE -or !($lines -match '^PASS ') -or !($lines -match '^RootFields=[1-9][0-9]*$')) {
    throw 'World declaration audit failed'
}
Assert-WorldSchemaSource
$counts = [ordered]@{}
foreach ($entry in (Import-Csv -LiteralPath (Join-Path $out 'counts.tsv') -Delimiter "`t" -Encoding UTF8)) {
    $counts[$entry.Metric] = [int]$entry.Count
}
$hashes = [ordered]@{}
foreach ($name in @('types','fields','tree','formatters','cycles','counts')) {
    $hashes[$name] = (Get-FileHash -LiteralPath (Join-Path $out ($name + '.tsv')) -Algorithm SHA256).Hash
}
[ordered]@{
    Complete = $true
    Scope = 'Alphabetical declaration graph only. No attribute keys, wire order, runtime registration, AOT behavior or authorization to decode.'
    Boundary = 'Static flags are absent. Enum symbols and inline value-type self declarations are retained in fields.tsv only. Custom formatter storage members do not establish the payload shape.'
    MetadataSHA256 = $manifest.MetadataSHA256
    AssemblySHA256 = $manifest.AssemblySHA256
    MembersSHA256 = $manifest.MembersSHA256
    ParentsSHA256 = $manifest.ParentsSHA256
    Counts = $counts
    ReportSHA256 = $hashes
    Tests = @($lines | Where-Object { $_ -like 'PASS *' })
} | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $result -Encoding UTF8
$lines
