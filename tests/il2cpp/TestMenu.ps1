# Test the real Menu.cs with managed recording doubles for all dependencies.
# Does not load the plugin, game DLLs, Unity, or native UI/network code.
$ErrorActionPreference = 'Stop'
$repo = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$out = Join-Path $repo 'artifacts\il2cpp-menu'
New-Item -ItemType Directory -Path $out -Force | Out-Null
$program = Join-Path $out 'TestMenu.exe'
$result = Join-Path $out 'result.txt'
Set-Content -LiteralPath $result -Encoding ASCII -Value 'Menu verification pending'
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$sources = @(
    (Join-Path $repo 'src\Il2Cpp\Menu.cs')
    (Join-Path $repo 'src\Il2Cpp\MenuLayout.cs')
    (Join-Path $repo 'src\Il2Cpp\MenuPerks.cs')
    (Join-Path $PSScriptRoot 'TestMenuNative.cs')
    (Join-Path $PSScriptRoot 'TestMenu.cs')
)
& $csc /nologo /optimize+ /langversion:5 /platform:x64 /codepage:65001 "/out:$program" @sources
if ($LASTEXITCODE -ne 0) { throw 'Could not compile the managed menu test' }
$lines = & $program
$code = $LASTEXITCODE
$lines | Set-Content -LiteralPath $result -Encoding UTF8
$lines
if ($code -ne 0 -or !($lines -match '^Checks passed [1-9][0-9]*$')) {
    throw "Menu control flow verification failed (exit code $code). See $result"
}
