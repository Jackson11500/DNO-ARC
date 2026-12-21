$ErrorActionPreference='Stop'
$repo=Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$out=Join-Path $repo 'artifacts\il2cpp-systems'
New-Item -ItemType Directory -Path $out -Force | Out-Null
$result=Join-Path $out 'result.txt'
Set-Content -LiteralPath $result -Value 'Checks pending' -Encoding ASCII
$exe=Join-Path $out 'TestNativeSystems.exe'
$csc=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$sources=@((Join-Path $repo 'src\Il2Cpp\ReplicaGuard.cs'),(Join-Path $repo 'src\Il2Cpp\NativeWorldBinding.cs'),(Join-Path $repo 'src\Il2Cpp\NativeSystems.cs'))
$opts=@('/nologo','/langversion:5','/unsafe','/codepage:65001','/platform:x64')
& $csc @opts '/target:library' ('/out:'+(Join-Path $out 'NativeSystemsCompile.dll')) @sources (Join-Path $repo 'src\Il2Cpp\Native.cs') (Join-Path $repo 'src\Il2Cpp\Native.Box.cs')
if ($LASTEXITCODE) {throw 'Native inventory bridge compilation failed'}
& $csc @opts ('/out:'+$exe) @sources (Join-Path $PSScriptRoot 'TestNativeSystems.cs')
if ($LASTEXITCODE) {throw 'Native inventory fixture compilation failed'}
Set-Content -LiteralPath (Join-Path $out 'TestNativeSystems.runtimeconfig.json') -Value '{"runtimeOptions":{"tfm":"net8.0","rollForward":"LatestPatch","framework":{"name":"Microsoft.NETCore.App","version":"8.0.0"}}}' -Encoding ASCII
$lines=& dotnet.exe $exe
$lines | Set-Content -LiteralPath $result -Encoding UTF8
$lines
if ($LASTEXITCODE -or !($lines -match '^Checks passed 163$')) {throw 'Native system read checks failed'}
