# Compile the production bridge and exercise the load transaction with
# synthetic ECS objects only. No Unity runtime, game or player files.
param([string]$Members = '')
$ErrorActionPreference = 'Stop'
$repo = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
. (Join-Path $repo 'build\Il2CppReferences.ps1')
$out = Join-Path $repo 'artifacts\il2cpp-native-load'
New-Item -ItemType Directory -Path $out -Force | Out-Null
$result = Join-Path $out $(if ($Members) { 'metadata.txt' } else { 'result.txt' })
Set-Content -LiteralPath $result -Value 'Native load verification pending' -Encoding ASCII
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$src = Join-Path $repo 'src\Il2Cpp'
$mod = Join-Path $repo 'artifacts\build\mod'
$core = Join-Path $out 'DnoCoop.Core.dll'
Copy-Item -LiteralPath (Join-Path $mod 'DnoCoop.Core.dll') -Destination $core -Force
$compile = @('/nologo','/langversion:5','/unsafe','/platform:x64','/optimize+','/codepage:65001',
    '/noconfig','/nostdlib',('/r:' + $core))
$compile += @(Get-Il2CppReferences | ForEach-Object { '/r:' + $_ })
$real = @('/target:library',('/out:' + (Join-Path $out 'NativeLoadCompile.dll')),
    ('/r:' + (Join-Path $mod 'DnoCoop.Transport.dll')),('/r:' + (Join-Path $mod 'LiteNetLib.dll')))
foreach ($name in @('Native.cs','Native.Box.cs','NativeStart.cs','MapCatalog.cs','OfficialPerks.cs','Room.cs')) {
    $real += Join-Path $src $name
}
& $csc @compile @real (Join-Path $src 'NativeLoad.cs')
if ($LASTEXITCODE) { throw 'Native load bridge compilation failed' }
$program = Join-Path $out 'TestNativeLoad.exe'
& $csc @compile ('/out:' + $program) (Join-Path $src 'NativeLoad.cs') (Join-Path $PSScriptRoot 'TestNativeLoad.cs')
if ($LASTEXITCODE) { throw 'Native load fixture compilation failed' }
$config = '{"runtimeOptions":{"tfm":"net8.0","rollForward":"LatestPatch","framework":{"name":"Microsoft.NETCore.App","version":"8.0.0"}}}'
Set-Content -LiteralPath (Join-Path $out 'TestNativeLoad.runtimeconfig.json') -Encoding ASCII -Value $config
$testArgs = @()
if ($Members) { $testArgs += (Resolve-Path -LiteralPath $Members).Path }
$dotnet = (Get-Command -Name dotnet.exe -CommandType Application -ErrorAction Stop).Source
$lines = & $dotnet $program @testArgs
$code = $LASTEXITCODE
$lines | Set-Content -LiteralPath $result -Encoding UTF8
$lines
if ($code -ne 0 -or !($lines -match '^Runtime 8\.0\.') -or !($lines -match '^Checks passed [1-9][0-9]*$')) {
    throw "CoreCLR 8 native load verification failed (exit code $code). See $result"
}
