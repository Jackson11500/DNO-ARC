# Real v112 graph, reader and atom construction. Native calls and field writes
# remain local doubles. No game assemblies, files, external inputs or desktop.
$ErrorActionPreference = 'Stop'
$repo = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
. (Join-Path $repo 'build\Il2CppReferences.ps1')
$out = Join-Path $repo 'artifacts\il2cpp-world-record-reader'
New-Item -ItemType Directory -Path $out -Force | Out-Null
$result = Join-Path $out 'result.txt'
Set-Content -LiteralPath $result -Value 'World record reader verification pending' -Encoding ASCII
$program = Join-Path $out 'TestWorldRecordReader.exe'
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$compile = @('/nologo','/langversion:5','/optimize+','/platform:x64','/unsafe','/checked+','/codepage:65001',
    '/noconfig','/nostdlib',('/out:' + $program))
$compile += @(Get-Il2CppReferences | ForEach-Object { '/r:' + $_ })
foreach ($name in 'WorldPackLimits','WorldSchemaCheck','WorldContract','NativeSaveAtom','WorldRecordReader',
        'WorldTransfer','WorldDirectory','NativeSaveFacts','WorldEnvelope') {
    $compile += Join-Path $repo ("src\Il2Cpp\" + $name + '.cs')
}
& $csc @compile (Join-Path $PSScriptRoot 'TestWorldRecordReader.cs') (Join-Path $PSScriptRoot 'TestSessionMap.cs')
if ($LASTEXITCODE) { throw 'World record reader compilation failed' }
$config = '{"runtimeOptions":{"tfm":"net8.0","rollForward":"LatestPatch","framework":{"name":"Microsoft.NETCore.App","version":"8.0.0"}}}'
Set-Content -LiteralPath (Join-Path $out 'TestWorldRecordReader.runtimeconfig.json') -Encoding ASCII -Value $config
$dotnet = (Get-Command -Name dotnet.exe -CommandType Application -ErrorAction Stop).Source
$lines = & $dotnet $program
$code = $LASTEXITCODE
$lines | Set-Content -LiteralPath $result -Encoding UTF8
$lines
if ($code -ne 0 -or !($lines -match '^Runtime 8\.0\.') -or !($lines -match '^Checks passed [1-9][0-9]*$')) {
    throw "World record reader checks failed (exit code $code). See $result"
}
