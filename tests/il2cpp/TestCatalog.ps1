# Compile and run the read-only catalog adapter against typed in-memory doubles.
$ErrorActionPreference = 'Stop'
$repo = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$out = Join-Path $repo 'artifacts\il2cpp-catalog'
New-Item -ItemType Directory -Path $out -Force | Out-Null
$result = Join-Path $out 'result.txt'
Set-Content -LiteralPath $result -Value 'Catalog verification pending' -Encoding ASCII
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$csc = Join-Path $framework 'csc.exe'
$program = Join-Path $out 'TestCatalog.exe'
$core = Join-Path $out 'DnoCoop.Core.dll'
Copy-Item -LiteralPath (Join-Path $repo 'artifacts\build\mod\DnoCoop.Core.dll') -Destination $core -Force
$compile = @('/nologo', '/langversion:5', '/optimize+', '/unsafe', '/codepage:65001', '/platform:x64',
    ('/out:' + $program), ('/r:' + $core), ('/r:' + (Join-Path $framework 'netstandard.dll')),
    (Join-Path $repo 'src\Il2Cpp\MapCatalog.cs'), (Join-Path $PSScriptRoot 'TestCatalog.cs'))
& $csc @compile
if ($LASTEXITCODE -ne 0) { throw 'Could not compile the catalog test' }
$lines = & $program
$code = $LASTEXITCODE
$lines | Set-Content -LiteralPath $result -Encoding UTF8
$lines
if ($code -ne 0 -or !($lines -match '^Checks passed [1-9][0-9]*$')) {
    throw "Catalog verification failed (exit code $code). See $result"
}
