# Check the layout bridge at compile time. Run only the layout probe
# against local doubles, without loading game code or reading player files.
$ErrorActionPreference = 'Stop'
$repo = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
. (Join-Path $repo 'build\Il2CppReferences.ps1')
$out = Join-Path $repo 'artifacts\il2cpp-native-layout'
New-Item -ItemType Directory -Path $out -Force | Out-Null
$result = Join-Path $out 'result.txt'
Set-Content -LiteralPath $result -Value 'Native layout checks pending' -Encoding ASCII
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$src = Join-Path $repo 'src\Il2Cpp'
$mod = Join-Path $repo 'artifacts\build\mod'
$compile = @('/nologo','/langversion:5','/unsafe','/platform:x64','/optimize+','/codepage:65001',
    '/noconfig','/nostdlib')
$compile += @(Get-Il2CppReferences | ForEach-Object { '/r:' + $_ })
$real = @('DnoCoop.Core.dll','DnoCoop.Transport.dll','LiteNetLib.dll' | ForEach-Object { '/r:' + (Join-Path $mod $_) })
$sources = @('Native.cs','Native.Box.cs','NativeSaveCodec.cs','NativeSaveFacts.cs','NativeCapture.cs',
    'Room.cs','WorldTransfer.cs','WorldPackLimits.cs','WorldDirectory.cs','WorldEnvelope.cs','WorldSchemaCheck.cs',
    'WorldContract.cs','NativeSaveAtom.cs','WorldRecordReader.cs','NativeRecordTarget.cs','NativeLayout.cs' | ForEach-Object { Join-Path $src $_ })
& $csc '/target:library' ('/out:' + (Join-Path $out 'NativeLayoutCompile.dll')) @compile @real @sources
if ($LASTEXITCODE) { throw 'IL2CPP bridge with native layout probe failed to compile' }
$program = Join-Path $out 'TestNativeLayout.exe'
& $csc ('/out:' + $program) @compile (Join-Path $src 'NativeLayout.cs') (Join-Path $PSScriptRoot 'TestNativeLayout.cs')
if ($LASTEXITCODE) { throw 'Native layout fixture compilation failed' }
$config = '{"runtimeOptions":{"tfm":"net8.0","rollForward":"LatestPatch","framework":{"name":"Microsoft.NETCore.App","version":"8.0.0"}}}'
Set-Content -LiteralPath (Join-Path $out 'TestNativeLayout.runtimeconfig.json') -Encoding ASCII -Value $config
$dotnet = (Get-Command -Name dotnet.exe -CommandType Application -ErrorAction Stop).Source
$lines = & $dotnet $program
$code = $LASTEXITCODE
$lines | Set-Content -LiteralPath $result -Encoding UTF8
$lines
if ($code -ne 0 -or !($lines -match '^Runtime 8\.0\.') -or !($lines -match '^Checks passed [1-9][0-9]*$')) {
    throw "Native layout checks failed (exit $code). See $result"
}
