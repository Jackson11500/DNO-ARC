param([string]$InputAdapter = '', [string]$ReferenceRoot = '')
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
if (!$InputAdapter) { $InputAdapter = Join-Path $repo 'artifacts\build\presentation\DnoCoop.GameAdapter.dll' }
if (!$ReferenceRoot) { $ReferenceRoot = Join-Path $repo 'reference\v5\references' }
$inputFile = (Resolve-Path -LiteralPath $InputAdapter).Path
$refs = (Resolve-Path -LiteralPath $ReferenceRoot).Path
$out = Join-Path $repo 'artifacts\verification\native-overlay'
New-Item -ItemType Directory -Path $out -Force | Out-Null
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$netstandard = Join-Path (Split-Path $csc -Parent) 'netstandard.dll'
$cecil = Join-Path $repo 'vendor\tools\Mono.Cecil.dll'
$gameRefs = @(Get-ChildItem -LiteralPath $refs -Filter *.dll | Where-Object { $_.Name -notlike 'DnoCoop.*' -and $_.Name -notin @('mscorlib.dll','netstandard.dll','System.dll') -and $_.Name -notlike 'System.*' -and $_.Name -notlike 'Microsoft.*' -and $_.Name -notlike 'Mono.*' } | ForEach-Object { '/r:'+$_.FullName })
function Run([string]$program, [string[]]$arguments) { & $program @arguments; if ($LASTEXITCODE -ne 0) { throw "Native overlay check failed: $program" } }
Copy-Item -LiteralPath $cecil -Destination $out -Force
Run $csc (@('/nologo','/optimize+','/unsafe','/target:library',('/out:'+(Join-Path $out 'NativeConstructionOverlay.dll')),('/r:'+$inputFile),('/r:'+(Join-Path $repo 'artifacts\build\scene\DnoCoop.Core.dll')),('/r:'+$netstandard)) + $gameRefs + @((Join-Path $repo 'src\NativeOverlay\NativeConstructionOverlay.cs')))
Run $csc @('/nologo','/optimize+',('/out:'+(Join-Path $out 'NativeOverlay.exe')),('/r:'+$cecil),(Join-Path $repo 'src\Scene\CecilMerge.cs'),(Join-Path $repo 'src\NativeOverlay\PatchNativeOverlay.cs'))
Run (Join-Path $out 'NativeOverlay.exe') @($inputFile,(Join-Path $out 'NativeConstructionOverlay.dll'),(Join-Path $out 'DnoCoop.GameAdapter.dll'),$refs,(Join-Path $repo 'artifacts\build\scene'),(Join-Path $repo 'vendor\upstream'))
Run $csc @('/nologo',('/out:'+(Join-Path $out 'VerifyNativeOverlay.exe')),('/r:'+$cecil),(Join-Path $repo 'tests\gameplay\VerifyNativeOverlay.cs'))
Run (Join-Path $out 'VerifyNativeOverlay.exe') @($inputFile,(Join-Path $out 'DnoCoop.GameAdapter.dll'),$refs,(Join-Path $repo 'artifacts\build\scene'),(Join-Path $repo 'vendor\upstream'))
Run $csc @('/nologo',('/out:'+(Join-Path $out 'TestNativeOverlay.exe')),(Join-Path $repo 'tests\gameplay\TestNativeOverlay.cs'))
Run (Join-Path $out 'TestNativeOverlay.exe') @($out,$refs,(Join-Path $repo 'artifacts\build\scene'),(Join-Path $repo 'vendor\upstream'))
