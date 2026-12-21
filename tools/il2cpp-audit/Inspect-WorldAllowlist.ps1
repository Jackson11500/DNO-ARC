# Read only the v112 metadata and two completed reports. No save or payload input.
[CmdletBinding()]
param([Parameter(Mandatory=$true)][string]$GameRoot)
$ErrorActionPreference = 'Stop'
$repo = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$base = Join-Path $repo 'artifacts\verification'
$schema = Join-Path $base 'il2cpp-world-schema'
$keys = Join-Path $base 'il2cpp-world-keys'
$output = Join-Path $base 'il2cpp-world-allowlist'
New-Item -Path $output -ItemType Directory -Force | Out-Null
$result = Join-Path $output 'result.json'
'{"Complete":false}' | Set-Content -LiteralPath $result -Encoding ASCII
$metadata = Join-Path $GameRoot 'Diplomacy is Not an Option_Data\il2cpp_data\Metadata\global-metadata.dat'
$schemaReport = Get-Content -Raw -LiteralPath (Join-Path $schema 'result.json') | ConvertFrom-Json
$keyReport = Get-Content -Raw -LiteralPath (Join-Path $keys 'result.json') | ConvertFrom-Json
$rootKeys = Join-Path $keys 'keys.tsv'
function Assert-WorldAllowlistInputs {
    if (!$schemaReport.Complete -or $schemaReport.Counts.Cycles -ne 0 -or
        $keyReport.Status -ne 'PASS' -or $keyReport.Type -ne 'Utility.SaveContainer' -or
        $keyReport.Fields -ne 83 -or $schemaReport.Counts.RootFields -ne $keyReport.Fields -or
        $schemaReport.MetadataSHA256 -ne $keyReport.MetadataSHA256 -or
        (Get-FileHash -LiteralPath $metadata -Algorithm SHA256).Hash -ne $keyReport.MetadataSHA256 -or
        (Get-FileHash -LiteralPath $rootKeys -Algorithm SHA256).Hash -ne $keyReport.KeysSHA256) {
        throw 'Expected matching completed Inspect-WorldKeys and Inspect-WorldSchema evidence'
    }
    foreach ($name in @('types','fields')) {
        if ((Get-FileHash -LiteralPath (Join-Path $schema ($name+'.tsv')) -Algorithm SHA256).Hash -ne $schemaReport.ReportSHA256.$name) {
            throw "Declaration table mismatch: $name"
        }
    }
}
Assert-WorldAllowlistInputs
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$exe = Join-Path $output 'WorldAllowlist.exe'
& $csc /nologo /optimize+ /checked+ /langversion:5 /codepage:65001 "/out:$exe" (Join-Path $PSScriptRoot 'Metadata112.cs') (Join-Path $PSScriptRoot 'WorldAllowlist.cs')
if ($LASTEXITCODE) { throw 'World allowlist audit failed to compile' }
$lines = & $exe $metadata $schema $rootKeys $output
if ($LASTEXITCODE -or !($lines -match '^PASS ')) { throw 'World allowlist audit failed' }
Assert-WorldAllowlistInputs
$counts = [ordered]@{}
foreach ($entry in (Import-Csv -LiteralPath (Join-Path $output 'counts.tsv') -Delimiter "`t" -Encoding UTF8)) {
    $counts[$entry.Metric] = [int]$entry.Count
}
$hashes = [ordered]@{}
foreach ($name in @('types','fields','roots','gaps','counts')) {
    $hashes[$name] = (Get-FileHash -LiteralPath (Join-Path $output ($name+'.tsv')) -Algorithm SHA256).Hash
}
[ordered]@{
    Complete = $true
    Scope = 'Bounded metadata-only candidate allowlist. Keys come from integer attributes. No payload order, framing, null rules, defaults, enum values, formatter registration or AOT behavior inferred.'
    Boundary = 'Custom formatter internals are opaque. Key spans do not establish encoded array sizes. Container and string lengths need independent limits. No live payload inspected or decoder authorized.'
    DecodeAuthorized = $false
    MetadataSHA256 = $keyReport.MetadataSHA256
    AssemblySHA256 = $schemaReport.AssemblySHA256
    RootKeysSHA256 = $keyReport.KeysSHA256
    TypesSHA256 = $schemaReport.ReportSHA256.types
    FieldsSHA256 = $schemaReport.ReportSHA256.fields
    Counts = $counts
    ReportSHA256 = $hashes
    Tests = @($lines | Where-Object { $_ -like 'PASS *' })
} | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $result -Encoding UTF8
$lines
