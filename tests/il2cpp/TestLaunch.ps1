# Real UDP loopback on CoreCLR 8, using the patched Core/Transport assemblies.
$ErrorActionPreference = 'Stop'
$repo = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$out = Join-Path $repo 'artifacts\il2cpp-launch'
New-Item -ItemType Directory -Path $out -Force | Out-Null
$result = Join-Path $out 'result.txt'
Set-Content -LiteralPath $result -Value 'Launch verification pending' -Encoding ASCII
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$csc = Join-Path $framework 'csc.exe'
$program = Join-Path $out 'TestLaunch.exe'
$compile = @('/nologo', '/langversion:5', '/optimize+', '/codepage:65001', '/platform:x64',
    ('/out:' + $program), ('/r:' + (Join-Path $framework 'netstandard.dll')),
    ('/r:' + (Join-Path $framework 'System.ValueTuple.dll')))
foreach ($name in @('DnoCoop.Core.dll', 'DnoCoop.Transport.dll', 'LiteNetLib.dll')) {
    $target = Join-Path $out $name
    Copy-Item -LiteralPath (Join-Path $repo "artifacts\build\mod\$name") -Destination $target -Force
    $compile += '/r:' + $target
}
$compile += Join-Path $repo 'src\Il2Cpp\Room.cs'
$compile += Join-Path $repo 'src\Il2Cpp\LaunchSession.cs'
$compile += Join-Path $PSScriptRoot 'TestLaunch.cs'
& $csc @compile
if ($LASTEXITCODE -ne 0) { throw 'Launch verification failed to compile' }
$config = '{"runtimeOptions":{"tfm":"net8.0","rollForward":"LatestPatch","framework":{"name":"Microsoft.NETCore.App","version":"8.0.0"}}}'
Set-Content -LiteralPath (Join-Path $out 'TestLaunch.runtimeconfig.json') -Encoding ASCII -Value $config
$dotnet = (Get-Command -Name dotnet.exe -CommandType Application -ErrorAction Stop).Source
$lines = & $dotnet $program
$code = $LASTEXITCODE
$lines | Set-Content -LiteralPath $result -Encoding UTF8
$lines
if ($code -ne 0 -or !($lines -match '^Runtime 8\.0\.') -or !($lines -match '^Checks passed [1-9][0-9]*$')) {
    throw "CoreCLR 8 map bootstrap verification failed (exit code $code). See $result"
}
