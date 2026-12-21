param([string]$InputAdapter = '', [string]$ReferenceRoot = '', [string]$HealthyCheckpoint = '', [string]$DamagedCheckpoint = '')
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
if (!$InputAdapter) { $InputAdapter = Join-Path $repo 'artifacts\build\compatibility\DnoCoop.GameAdapter.dll' }
if (!$ReferenceRoot) { $ReferenceRoot = Join-Path $repo 'reference\v5\references' }
$inputFile = (Resolve-Path -LiteralPath $InputAdapter).Path
$refs = (Resolve-Path -LiteralPath $ReferenceRoot).Path
$out = Join-Path $repo 'artifacts\verification\checkpoint-validation'
New-Item -ItemType Directory -Path $out -Force | Out-Null
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$netstandard = Join-Path (Split-Path $csc -Parent) 'netstandard.dll'
$cecil = Join-Path $repo 'vendor\tools\Mono.Cecil.dll'
$json = Join-Path $refs 'Newtonsoft.Json.dll'
function Run([string]$program, [string[]]$arguments) {
    & $program @arguments
    if ($LASTEXITCODE -ne 0) { throw "Checkpoint validation check failed: $program" }
}
Copy-Item -LiteralPath $cecil -Destination $out -Force
Run $csc @('/nologo','/optimize+','/target:library',('/out:'+(Join-Path $out 'CheckpointCrewValidation.dll')),('/r:'+$json),('/r:'+$netstandard),(Join-Path $repo 'src\CheckpointValidation\CheckpointCrewValidation.cs'))
Run $csc @('/nologo','/optimize+',('/out:'+(Join-Path $out 'CheckpointValidation.exe')),('/r:'+$cecil),(Join-Path $repo 'src\Scene\CecilMerge.cs'),(Join-Path $repo 'src\CheckpointValidation\PatchCheckpointValidation.cs'))
$adapter = Join-Path $out 'DnoCoop.GameAdapter.dll'
Run (Join-Path $out 'CheckpointValidation.exe') @($inputFile,(Join-Path $out 'CheckpointCrewValidation.dll'),$adapter,$refs,(Join-Path $repo 'vendor\upstream'))
Run $csc @('/nologo',('/out:'+(Join-Path $out 'VerifyCheckpointValidation.exe')),('/r:'+$cecil),(Join-Path $repo 'tests\gameplay\VerifyCheckpointValidation.cs'))
Run (Join-Path $out 'VerifyCheckpointValidation.exe') @($inputFile,$adapter,$refs,(Join-Path $repo 'vendor\upstream'))
Run $csc @('/nologo',('/out:'+(Join-Path $out 'TestCheckpointValidation.exe')),('/r:'+$adapter),('/r:'+$json),('/r:'+$netstandard),(Join-Path $repo 'tests\gameplay\TestCheckpointValidation.cs'))
$testArgs = @($out,$refs,(Join-Path $repo 'vendor\upstream'))
if ($HealthyCheckpoint -or $DamagedCheckpoint) {
    if (!$HealthyCheckpoint -or !$DamagedCheckpoint) { throw 'Both HealthyCheckpoint and DamagedCheckpoint are required for read-only Decode verification' }
    $testArgs += (Resolve-Path -LiteralPath $HealthyCheckpoint).Path
    $testArgs += (Resolve-Path -LiteralPath $DamagedCheckpoint).Path
}
Run (Join-Path $out 'TestCheckpointValidation.exe') $testArgs
