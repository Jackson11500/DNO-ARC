# Offline CoreCLR check. Run after build/Build.ps1 has assembled the patched DLLs.
$ErrorActionPreference = 'Stop'
$repo = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$mod = Join-Path $repo 'artifacts\build\mod'
$out = Join-Path $repo 'artifacts\il2cpp-room'
New-Item -ItemType Directory -Path $out -Force | Out-Null
$result = Join-Path $out 'result.txt'
Set-Content -LiteralPath $result -Value 'Room verification pending' -Encoding ASCII

$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$netstandard = Join-Path (Split-Path $csc -Parent) 'netstandard.dll'
$program = Join-Path $out 'TestRoom.exe'
$compile = @('/nologo', '/langversion:5', '/optimize+', '/codepage:65001', '/platform:x64',
             ('/out:' + $program), ('/r:' + $netstandard))
foreach ($name in @('DnoCoop.Core.dll', 'DnoCoop.Transport.dll', 'LiteNetLib.dll')) {
    $target = Join-Path $out $name
    Copy-Item -LiteralPath (Join-Path $mod $name) -Destination $target -Force
    $compile += '/r:' + $target
}
$compile += '/unsafe'
foreach ($source in 'Room','MapCatalog','OfficialPerks','Native','NativeStart','NativeLobby') {
    $compile += Join-Path $repo ("src\Il2Cpp\" + $source + '.cs')
}
$compile += Join-Path $PSScriptRoot 'TestRoom.cs'
& $csc @compile
if ($LASTEXITCODE -ne 0) { throw 'Room verification failed to compile' }

# The flat vendored CoreCLR is embedded by the game loader. Use the local
# dotnet host for this command-line test, with no SDK or package restore.
$dotnet = (Get-Command -Name dotnet.exe -CommandType Application -ErrorAction Stop).Source
$config = '{"runtimeOptions":{"tfm":"net8.0","rollForward":"LatestPatch","framework":{"name":"Microsoft.NETCore.App","version":"8.0.0"}}}'
Set-Content -LiteralPath (Join-Path $out 'TestRoom.runtimeconfig.json') -Encoding ASCII -Value $config
$lines = & $dotnet $program
$code = $LASTEXITCODE
$lines | Set-Content -LiteralPath $result -Encoding UTF8
$lines
if ($code -ne 0 -or !($lines -match '^Runtime 8\.0\.') -or !($lines -match '^Checks passed [1-9][0-9]*$')) {
    throw "CoreCLR 8 room verification failed (exit code $code). See $result"
}
