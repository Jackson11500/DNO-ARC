$ErrorActionPreference = 'Stop'
$repo = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$out = Join-Path $repo 'artifacts\il2cpp-frame-probe'
New-Item -ItemType Directory -Path $out -Force | Out-Null
$result = Join-Path $out 'result.txt'
Set-Content -LiteralPath $result -Value 'Frame callbacks pending' -Encoding ASCII
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$exe = Join-Path $out 'TestFrameProbe.exe'
& $csc /nologo /langversion:5 /unsafe /platform:x64 /codepage:65001 "/out:$exe" (Join-Path $repo 'src\Il2Cpp\FrameProbe.cs') (Join-Path $PSScriptRoot 'TestFrameProbe.cs')
if ($LASTEXITCODE) {throw 'Frame fixture did not compile'}
Set-Content -LiteralPath (Join-Path $out 'TestFrameProbe.runtimeconfig.json') -Value '{"runtimeOptions":{"tfm":"net8.0","rollForward":"LatestPatch","framework":{"name":"Microsoft.NETCore.App","version":"8.0.0"}}}' -Encoding ASCII
$lines = & dotnet.exe $exe
if ($LASTEXITCODE -or !($lines -match '^Checks passed [1-9][0-9]*$')) { throw 'Frame callback fixture failed' }
$lines | Set-Content -LiteralPath $result -Encoding UTF8
$lines
