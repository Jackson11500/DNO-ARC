param(
    [Parameter(Mandatory=$true)][string]$Metadata,
    [Parameter(Mandatory=$true)][string]$ModDirectory,
    [switch]$Test,
    [string[]]$Inspect = @(
        'UI.Profiles','Systems.SaveLoadSystem','Systems.GameWorldLoaderSystem',
        'Door407.Integrations.Runtime.Services.Steam.StoreService',
        'Unity.Entities.ComponentSystemGroup','Unity.Entities.World','Unity.Entities.EntityManager',
        'Unity.Transforms.LocalTransform','Unity.Rendering.RenderMesh',
        'Door407.DOTS.Core.Runtime.Components.ObjectId','Door407.DOTS.Core.Runtime.Components.PrefabsMapSingleton'
    )
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$out = Join-Path $repo 'artifacts\verification\il2cpp-audit'
$bin = Join-Path $out 'bin'
$comp = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$cecil = Join-Path $repo 'vendor\tools\Mono.Cecil.dll'
$meta = (Resolve-Path -LiteralPath $Metadata).Path
$mod = (Resolve-Path -LiteralPath $ModDirectory).Path
$exe = Join-Path $bin 'Audit.exe'
New-Item -ItemType Directory -Force -Path $bin | Out-Null
Copy-Item -LiteralPath $cecil -Destination $bin -Force
& $comp /nologo /optimize+ /langversion:5 "/out:$exe" "/r:$cecil" /r:System.Web.Extensions.dll (Join-Path $PSScriptRoot 'Metadata112.cs') (Join-Path $PSScriptRoot 'Audit.cs')
if ($LASTEXITCODE -ne 0) { throw 'Audit build failed' }
& $exe $meta $mod $out @Inspect
if ($LASTEXITCODE -ne 0) { throw 'Audit failed. Existing report files may be stale.' }
if ($Test) {
    $testExe = Join-Path $bin 'TestMetadata112.exe'
    & $comp /nologo /optimize+ /langversion:5 "/out:$testExe" (Join-Path $PSScriptRoot 'Metadata112.cs') (Join-Path $PSScriptRoot 'TestMetadata112.cs')
    if ($LASTEXITCODE -ne 0) { throw 'Metadata test build failed' }
    $result = & $testExe $meta
    if ($LASTEXITCODE -ne 0) { throw 'Metadata checks failed' }
    $summary = Get-Content -LiteralPath (Join-Path $out 'summary.json') -Raw -Encoding utf8 | ConvertFrom-Json
    $rows = @(Import-Csv -LiteralPath (Join-Path $out 'dependencies.tsv') -Delimiter ([char]9) -Encoding utf8)
    foreach ($module in $summary.Modules) {
        $count = @($rows | Where-Object { $_.Module -eq $module.Module }).Count
        if ($count -ne $module.TypeRefs) { throw ('Unexpected row count for ' + $module.Module) }
    }
    if ($summary.MetadataSHA256 -ne (Get-FileHash -LiteralPath $meta).Hash) { throw 'Metadata hash mismatch' }
    foreach ($kind in 'Missing','AssemblyCandidate','SimpleNameCandidate','Ambiguous','SameQualifiedName') {
        if ($kind -notin $rows.NameMatch) { throw ('Missing test category ' + $kind) }
    }
    $result += 'PASS type report row counts, five match categories and metadata hash'
    $result | Set-Content -LiteralPath (Join-Path $out 'checks.txt') -Encoding utf8
    $result
}
Write-Output ("Report directory: " + $out)
