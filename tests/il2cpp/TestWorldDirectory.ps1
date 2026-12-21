# Synthetic v112 reference records only. No game assemblies or player directories.
$ErrorActionPreference = 'Stop'
$repo = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
. (Join-Path $repo 'build\Il2CppReferences.ps1')
$out = Join-Path $repo 'artifacts\il2cpp-world-directory'
New-Item -ItemType Directory -Path $out -Force | Out-Null
$result = Join-Path $out 'result.txt'
Set-Content -LiteralPath $result -Value 'Map directory verification pending' -Encoding ASCII
$program = Join-Path $out 'TestWorldDirectory.exe'
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$compile = @('/nologo','/langversion:5','/optimize+','/platform:x64','/checked+','/codepage:65001',
    '/noconfig','/nostdlib',('/out:' + $program))
$compile += @(Get-Il2CppReferences | ForEach-Object { '/r:' + $_ })
foreach ($name in 'WorldPackLimits','WorldEnvelope','NativeSaveFacts','WorldDirectory') {
    $compile += Join-Path $repo ("src\Il2Cpp\" + $name + '.cs')
}
& $csc @compile (Join-Path $PSScriptRoot 'TestWorldDirectory.cs')
if ($LASTEXITCODE) { throw 'Map directory compilation failed' }
$config = '{"runtimeOptions":{"tfm":"net8.0","rollForward":"LatestPatch","framework":{"name":"Microsoft.NETCore.App","version":"8.0.0"}}}'
Set-Content -LiteralPath (Join-Path $out 'TestWorldDirectory.runtimeconfig.json') -Encoding ASCII -Value $config
$dotnet = (Get-Command -Name dotnet.exe -CommandType Application -ErrorAction Stop).Source
$lines = & $dotnet $program
$code = $LASTEXITCODE
$lines | Set-Content -LiteralPath $result -Encoding UTF8
$lines
if ($code -ne 0 -or !($lines -match '^Runtime 8\.0\.') -or !($lines -match '^Checks passed [1-9][0-9]*$')) {
    throw "Map directory checks failed (exit code $code). See $result"
}
