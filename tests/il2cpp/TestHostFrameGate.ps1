# Exercise the production host scheduler against deterministic root callbacks.
# No Unity runtime, player files or native entry points are used.
$ErrorActionPreference = 'Stop'
$repo = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
. (Join-Path $repo 'build\Il2CppReferences.ps1')
$out = Join-Path $repo 'artifacts\il2cpp-host-frame-gate'
New-Item -ItemType Directory -Path $out -Force | Out-Null
$result = Join-Path $out 'result.txt'
Set-Content -LiteralPath $result -Value 'Host frame gate checks pending' -Encoding ASCII
$core = Join-Path $out 'DnoCoop.Core.dll'
Copy-Item -LiteralPath (Join-Path $repo 'artifacts\build\mod\DnoCoop.Core.dll') -Destination $core -Force
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$compile = @('/nologo','/langversion:5','/platform:x64','/optimize+','/codepage:65001',
    '/noconfig','/nostdlib',('/r:' + $core))
$compile += @(Get-Il2CppReferences | ForEach-Object { '/r:' + $_ })
$program = Join-Path $out 'TestHostFrameGate.exe'
& $csc ('/out:' + $program) @compile (Join-Path $repo 'src\Il2Cpp\HostFrameGate.cs') (Join-Path $PSScriptRoot 'TestHostFrameGate.cs')
if ($LASTEXITCODE) { throw 'Host frame gate fixture compilation failed' }
$config = '{"runtimeOptions":{"tfm":"net8.0","rollForward":"LatestPatch","framework":{"name":"Microsoft.NETCore.App","version":"8.0.0"}}}'
Set-Content -LiteralPath (Join-Path $out 'TestHostFrameGate.runtimeconfig.json') -Encoding ASCII -Value $config
$dotnet = (Get-Command -Name dotnet.exe -CommandType Application -ErrorAction Stop).Source
$lines = & $dotnet $program
$code = $LASTEXITCODE
$lines | Set-Content -LiteralPath $result -Encoding UTF8
$lines
if ($code -ne 0 -or !($lines -match '^Runtime 8\.0\.') -or !($lines -match '^Checks passed [1-9][0-9]*$')) {
    throw "Host frame gate checks failed (exit $code). See $result"
}
