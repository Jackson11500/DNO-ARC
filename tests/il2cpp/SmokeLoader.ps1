# Exercise the actual managed entrypoint under the vendored CoreCLR in a
# dedicated console process. No game files, Unity process or GUI are needed.
$ErrorActionPreference = 'Stop'
$repo = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$out = Join-Path $repo 'artifacts\il2cpp-smoke'
$vendor = Join-Path $repo 'vendor\dotnet-8.0.28-win-x64'
$target = Join-Path $repo 'artifacts\build\il2cpp\DnoCoop.Il2Cpp.dll'
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$program = Join-Path $out 'SmokeLoader.exe'
$result = Join-Path $out 'result.txt'
New-Item -ItemType Directory -Path $out -Force | Out-Null
Set-Content -LiteralPath $result -Encoding ASCII -Value 'Loader verification pending'
if (!(Test-Path -LiteralPath $target -PathType Leaf)) { throw "Build the IL2CPP plugin first. Missing $target" }
& $csc /nologo /unsafe /langversion:5 /platform:x64 /codepage:65001 "/out:$program" (Join-Path $PSScriptRoot 'SmokeLoader.cs')
if ($LASTEXITCODE -ne 0) { throw 'Could not compile the CoreCLR smoke test' }
$lines = & $program $vendor $target
$code = $LASTEXITCODE
$lines | Set-Content -LiteralPath $result -Encoding UTF8
$lines
if ($code -ne 0 -or $lines -notcontains 'PASS Doorstop.Entrypoint.Start returned outside game' -or
    $lines -notcontains 'PASS coreclr_shutdown') {
    throw "CoreCLR entrypoint verification failed (exit code $code). See $result"
}
