# Only synthetic payloads. Optional reproducibility pass against the pinned
# metadata audit, e.g. -Allowlist artifacts\verification\il2cpp-world-allowlist
param([string]$Allowlist)
$ErrorActionPreference = 'Stop'
$repo = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
. (Join-Path $repo 'build\Il2CppReferences.ps1')
$out = Join-Path $repo 'artifacts\il2cpp-world-schema-check'
New-Item -ItemType Directory -Path $out -Force | Out-Null
$result = Join-Path $out 'result.txt'
Set-Content -LiteralPath $result -Value 'Schema verification pending' -Encoding ASCII
$program = Join-Path $out 'TestWorldSchemaCheck.exe'
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$compile = @('/nologo','/langversion:5','/optimize+','/platform:x64','/checked+','/codepage:65001',
    '/noconfig','/nostdlib',('/out:' + $program))
$compile += @(Get-Il2CppReferences | ForEach-Object { '/r:' + $_ })
foreach ($name in 'WorldPackLimits','WorldSchemaCheck','WorldTransfer','WorldContract','WorldDirectory','NativeSaveFacts','WorldEnvelope') {
    $compile += Join-Path $repo ("src\Il2Cpp\" + $name + '.cs')
}
& $csc @compile (Join-Path $PSScriptRoot 'TestWorldSchemaCheck.cs') (Join-Path $PSScriptRoot 'TestSessionMap.cs')
if ($LASTEXITCODE) { throw 'Schema compilation failed' }
$config = '{"runtimeOptions":{"tfm":"net8.0","rollForward":"LatestPatch","framework":{"name":"Microsoft.NETCore.App","version":"8.0.0"}}}'
Set-Content -LiteralPath (Join-Path $out 'TestWorldSchemaCheck.runtimeconfig.json') -Encoding ASCII -Value $config
$dotnet = (Get-Command -Name dotnet.exe -CommandType Application -ErrorAction Stop).Source
$audit = @()
if ($Allowlist) {
    $directory = (Resolve-Path -LiteralPath $Allowlist -ErrorAction Stop).Path
    $hashes = @{
        'types.tsv' = '269BAF965F11EEDA39917889F9B4EF89BBE4D1DD1431B3A79040B594F55AD9F1'
        'fields.tsv' = '6C7D0DE29079AC49670D6E85E96F01C4CB3934157BBC6E7D182B15768606DA3B'
    }
    foreach ($key in $hashes.Keys) {
        if ((Get-FileHash -LiteralPath (Join-Path $directory $key) -Algorithm SHA256).Hash -ne $hashes[$key]) {
            throw "Expected the 1.0.223_r metadata audit for $key"
        }
    }
    $audit += $directory
}
$lines = & $dotnet $program @audit
$code = $LASTEXITCODE
$lines | Set-Content -LiteralPath $result -Encoding UTF8
$lines
if ($code -ne 0 -or !($lines -match '^Runtime 8\.0\.') -or !($lines -match '^Checks passed [1-9][0-9]*$')) {
    throw "Schema checks failed (exit code $code). See $result"
}
