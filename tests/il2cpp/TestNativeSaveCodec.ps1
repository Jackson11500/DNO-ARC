# Compile with the real native bridge without running it. Exercise the same
# control flow with typed doubles only; no loading game modules or Unity.
param([string]$Members = '')
$ErrorActionPreference = 'Stop'
$repo = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$out = Join-Path $repo 'artifacts\il2cpp-native-codec'
New-Item -ItemType Directory -Force -Path $out | Out-Null
$result = Join-Path $out $(if ($Members) { 'metadata.txt' } else { 'result.txt' })
Set-Content -LiteralPath $result -Value 'Local codec verification pending' -Encoding ASCII
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$csc = Join-Path $framework 'csc.exe'
$src = Join-Path $repo 'src\Il2Cpp'
$core = Join-Path $out 'DnoCoop.Core.dll'
$mod = Join-Path $repo 'artifacts\build\mod'
Copy-Item -LiteralPath (Join-Path $mod 'DnoCoop.Core.dll') -Destination $core -Force
$common = @('/nologo','/langversion:5','/unsafe','/platform:x64','/optimize+','/codepage:65001',
    ('/r:' + (Join-Path $framework 'netstandard.dll')),('/r:' + $core))
$sourceFiles = @((Join-Path $src 'NativeSaveCodec.cs'), (Join-Path $src 'NativeSaveFacts.cs'),
    (Join-Path $src 'WorldPackLimits.cs'), (Join-Path $src 'WorldEnvelope.cs'), (Join-Path $src 'WorldDirectory.cs'),
    (Join-Path $src 'WorldTransfer.cs'), (Join-Path $src 'WorldSchemaCheck.cs'), (Join-Path $src 'WorldContract.cs'))
$program = Join-Path $out 'TestNativeSaveCodec.exe'
& $csc @common ('/out:' + $program) @sourceFiles (Join-Path $PSScriptRoot 'TestNativeSaveCodec.cs')
if ($LASTEXITCODE) { throw 'Local codec fixture compilation failed' }
$testArgs = @()
if ($Members) { $testArgs += (Resolve-Path -LiteralPath $Members).Path }
$lines = & $program @testArgs
$code = $LASTEXITCODE
$lines
if ($code -ne 0 -or !($lines -match '^Checks passed [1-9][0-9]*$')) { throw "Local codec fixture failed with code $code" }
& $csc @common '/target:library' ('/out:' + (Join-Path $out 'NativeSaveCodecCompile.dll')) ('/r:' + (Join-Path $mod 'DnoCoop.Transport.dll')) ('/r:' + (Join-Path $mod 'LiteNetLib.dll')) @sourceFiles (Join-Path $src 'Native.cs') (Join-Path $src 'Native.Box.cs') (Join-Path $src 'NativeCapture.cs') (Join-Path $src 'Room.cs')
if ($LASTEXITCODE) { throw 'Local codec native compilation failed' }
$lines | Set-Content -LiteralPath $result -Encoding UTF8
