$ErrorActionPreference = 'Stop'
$repo = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$out = Join-Path $repo 'artifacts\il2cpp-entry'
$fixture = Join-Path $out ('fixture-' + [Guid]::NewGuid().ToString('N'))
$root = Join-Path $fixture 'root'
$data = Join-Path $fixture 'data'
$support = Join-Path $root 'BepInEx\DnoCoopSupport\Il2Cpp'
$libs = Join-Path $root 'BepInEx\plugins\DnoCoop'
New-Item -ItemType Directory -Path $data,$support,$libs -Force | Out-Null
$result = Join-Path $out 'result.txt'
Set-Content -LiteralPath $result -Value 'Entry check pending' -Encoding ASCII
Copy-Item -LiteralPath (Join-Path $repo 'artifacts\build\il2cpp\DnoCoop.Il2Cpp.dll') -Destination $support
foreach ($name in @('DnoCoop.Core.dll', 'DnoCoop.Transport.dll', 'LiteNetLib.dll')) {
    Copy-Item -LiteralPath (Join-Path $repo "artifacts\build\mod\$name") -Destination $libs
}
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$exe = Join-Path $fixture 'TestEntry.exe'
& $csc /nologo /langversion:5 /platform:x64 /codepage:65001 "/out:$exe" (Join-Path $PSScriptRoot 'TestEntry.cs')
if ($LASTEXITCODE) { throw 'TestEntry compile failed' }
$config = '{"runtimeOptions":{"tfm":"net8.0","rollForward":"LatestPatch","framework":{"name":"Microsoft.NETCore.App","version":"8.0.0"}}}'
Set-Content -LiteralPath (Join-Path $fixture 'TestEntry.runtimeconfig.json') -Encoding ASCII -Value $config
$lines = & dotnet.exe $exe
$code = $LASTEXITCODE
$lines | Set-Content -LiteralPath $result -Encoding UTF8
$lines
if ($code -ne 0 -or !($lines -match '^Checks passed [1-9][0-9]*$')) {
    throw "Built plugin entry test failed (exit code $code). See $result"
}
