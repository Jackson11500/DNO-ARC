# Only the installed v112 metadata. Never opens game saves.
[CmdletBinding()]
param([Parameter(Mandatory=$true)][string]$GameRoot)
$ErrorActionPreference = 'Stop'
$root = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$dir = Join-Path $root 'artifacts\verification\il2cpp-world-keys'
New-Item -Path $dir -ItemType Directory -Force | Out-Null
$metadata = Join-Path $GameRoot 'Diplomacy is Not an Option_Data\il2cpp_data\Metadata\global-metadata.dat'
$hash = (Get-FileHash -LiteralPath $metadata -Algorithm SHA256).Hash
$exe = Join-Path $dir 'WorldKeys.exe'
$output = Join-Path $dir 'keys.tsv'
$report = Join-Path $dir 'result.json'
'{"Status":"Pending"}' | Set-Content -LiteralPath $report -Encoding ASCII
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
& $csc /nologo /langversion:5 /checked+ /codepage:65001 "/out:$exe" (Join-Path $PSScriptRoot 'Metadata112.cs') (Join-Path $PSScriptRoot 'WorldKeys.cs')
if ($LASTEXITCODE) { throw 'WorldKeys compilation failed' }
& $exe $metadata $output
if ($LASTEXITCODE -or $hash -ne (Get-FileHash -LiteralPath $metadata -Algorithm SHA256).Hash) { throw 'WorldKeys verification failed' }
[ordered]@{
    Status='PASS'
    MetadataSHA256=$hash
    KeysSHA256=(Get-FileHash -LiteralPath $output -Algorithm SHA256).Hash
    Type='Utility.SaveContainer'
    Fields=@(Get-Content -LiteralPath $output -Encoding UTF8).Count
    LivePayloadVerified=$false
} | ConvertTo-Json | Tee-Object -FilePath $report
