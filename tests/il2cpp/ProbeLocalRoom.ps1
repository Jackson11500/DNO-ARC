# Use -SelfTest to compile and test the installed protocol without a socket.
# Otherwise join the local host as an observer. Never confirm a selection.
[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)][string]$GameRoot,
    [ValidateRange(1,65535)][int]$Port = 27180,
    [ValidateRange(1,300)][int]$Seconds = 30,
    [ValidatePattern('^(?:[0-9]{6})?$')][string]$JoinCode = '',
    [switch]$LoopbackTest,
    [switch]$SelfTest
)
$ErrorActionPreference = 'Stop'
if ($LoopbackTest -and $SelfTest) { throw 'Choose one test mode' }
if ($GameRoot -match '^[\\/]{2}') { throw 'GameRoot must be a local directory' }
$root = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($GameRoot)
if ($root -notmatch '^[A-Za-z]:[\\/]' -or
    [IO.DriveInfo]::new([IO.Path]::GetPathRoot($root)).DriveType -eq [IO.DriveType]::Network) {
    throw 'GameRoot must be a local directory'
}
$libs = Join-Path $root 'BepInEx\plugins\DnoCoop'
$entry = Join-Path $root 'BepInEx\DnoCoopSupport\Il2Cpp\DnoCoop.Il2Cpp.dll'
$repo = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$out = Join-Path $repo ('artifacts\il2cpp-probe\' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $out | Out-Null
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$program = Join-Path $out 'ProbeLocalRoom.exe'
$compile = @('/nologo', '/langversion:5', '/optimize+', '/codepage:65001', '/platform:x64',
    ('/out:' + $program), ('/r:' + (Join-Path $framework 'netstandard.dll')),
    ('/r:' + (Join-Path $framework 'System.ValueTuple.dll')))
foreach ($name in @('DnoCoop.Core.dll', 'DnoCoop.Transport.dll', 'LiteNetLib.dll', 'DnoCoop.Il2Cpp.dll')) {
    $source = if ($name -eq 'DnoCoop.Il2Cpp.dll') { $entry } else { Join-Path $libs $name }
    $target = Join-Path $out $name
    Copy-Item -LiteralPath $source -Destination $target
    if ([Reflection.AssemblyName]::GetAssemblyName($target).Name -cne [IO.Path]::GetFileNameWithoutExtension($name) -or
        (Get-FileHash -LiteralPath $target -Algorithm SHA256).Hash -ne (Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash) {
        throw "Installed DLL identity or copy mismatch: $name"
    }
    if ($name -ne 'DnoCoop.Il2Cpp.dll') { $compile += '/r:' + $target }
}
$compile += Join-Path $PSScriptRoot 'ProbeLocalRoom.cs'
& (Join-Path $framework 'csc.exe') @compile
if ($LASTEXITCODE -ne 0) { throw 'Probe compilation failed' }
$config = '{"runtimeOptions":{"tfm":"net8.0","rollForward":"LatestPatch","framework":{"name":"Microsoft.NETCore.App","version":"8.0.0"}}}'
Set-Content -LiteralPath (Join-Path $out 'ProbeLocalRoom.runtimeconfig.json') -Encoding ASCII -Value $config
$dotnet = (Get-Command -Name dotnet.exe -CommandType Application -ErrorAction Stop).Source
if ($LoopbackTest) {
    & $dotnet $program $root loopback
} elseif ($SelfTest) {
    & $dotnet $program $root offline
} else {
    # Keep optional credentials out of the child process command line.
    $JoinCode | & $dotnet $program $root observe $Port $Seconds
}
if ($LASTEXITCODE -ne 0) { throw "Probe exited with code $LASTEXITCODE" }
