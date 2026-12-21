# Compile against the packaged protocol and transport. No native game or user data.
$ErrorActionPreference = 'Stop'
$repo = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$out = Join-Path $repo 'artifacts\il2cpp-clock'
New-Item -ItemType Directory -Path $out -Force | Out-Null
$result = Join-Path $out 'result.txt'
Set-Content -LiteralPath $result -Value 'Session clock verification pending' -Encoding ASCII
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$csc = Join-Path $framework 'csc.exe'
$program = Join-Path $out 'TestSessionClock.exe'
$compile = @('/nologo', '/langversion:5', '/optimize+', '/codepage:65001', '/platform:x64',
    ('/out:' + $program), ('/r:' + (Join-Path $framework 'netstandard.dll')),
    ('/r:' + (Join-Path $framework 'System.ValueTuple.dll')))
foreach ($name in @('DnoCoop.Core.dll', 'DnoCoop.Transport.dll', 'LiteNetLib.dll')) {
    $target = Join-Path $out $name
    Copy-Item -LiteralPath (Join-Path $repo "artifacts\build\mod\$name") -Destination $target -Force
    $compile += '/r:' + $target
}
foreach ($name in @('Room.cs','LaunchSession.cs','SessionClock.cs')) {
    $compile += Join-Path $repo "src\Il2Cpp\$name"
}
$compile += Join-Path $PSScriptRoot 'TestSessionClock.cs'
& $csc @compile
if ($LASTEXITCODE -ne 0) { throw 'Session clock verification failed to compile' }
$config = '{"runtimeOptions":{"tfm":"net8.0","rollForward":"LatestPatch","framework":{"name":"Microsoft.NETCore.App","version":"8.0.0"}}}'
Set-Content -LiteralPath (Join-Path $out 'TestSessionClock.runtimeconfig.json') -Encoding ASCII -Value $config
$dotnet = (Get-Command -Name dotnet.exe -CommandType Application -ErrorAction Stop).Source
$lines = & $dotnet $program
$code = $LASTEXITCODE
$lines | Set-Content -LiteralPath $result -Encoding UTF8
$lines
if ($code -ne 0 -or !($lines -match '^Runtime 8\.0\.') -or !($lines -match '^Checks passed [1-9][0-9]*$')) {
    throw "CoreCLR 8 session clock verification failed (exit code $code). See $result"
}
