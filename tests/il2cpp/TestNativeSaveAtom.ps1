# Optional -Metadata <global-metadata.dat> validates the pinned v112 enum
# declarations using only static metadata and audited TSVs, never saves.
param([string]$Metadata='')
$ErrorActionPreference='Stop'
$repo=Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$src=Join-Path $repo 'src\Il2Cpp'
$out=Join-Path $repo 'artifacts\il2cpp-native-save-atom'
$atom=Join-Path $src 'NativeSaveAtom.cs'
New-Item -ItemType Directory -Path $out -Force | Out-Null
$report=Join-Path $out $(if($Metadata){'metadata.txt'}else{'result.txt'})
Set-Content -LiteralPath $report -Value 'Native save atom checks pending' -Encoding ASCII
$audit=@()
if($Metadata) {
    $types=Join-Path $repo 'artifacts\verification\il2cpp-world-allowlist\types.tsv'
    $members=Join-Path $repo 'artifacts\verification\il2cpp-types\members.tsv'
    if((Split-Path $Metadata -Leaf) -ne 'global-metadata.dat' -or
        (Get-FileHash -LiteralPath $Metadata).Hash -ne '1BF0082A625C71975EDA842F0108C14978DA2A91C793B385F0895F6A4DD2114C' -or
        (Get-FileHash -LiteralPath $types).Hash -ne '269BAF965F11EEDA39917889F9B4EF89BBE4D1DD1431B3A79040B594F55AD9F1' -or
        (Get-FileHash -LiteralPath $members).Hash -ne '64581483CCFF705A02E520503B06947BCB68B843B6AB3837F618F79B64CF4053') {
        throw 'Expected pinned 1.0.223_r metadata, world allowlist and member table'
    }
    $audit=@((Resolve-Path -LiteralPath $Metadata).Path,$types,$members)
}
$csc=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$exe=Join-Path $out 'TestNativeSaveAtom.exe'
$opts=@('/nologo','/langversion:5','/optimize+','/unsafe','/checked+','/codepage:65001','/platform:x64')
& $csc /target:library ('/out:'+(Join-Path $out 'NativeSaveAtom.Contract.dll')) @opts $atom (Join-Path $src 'Native.cs') (Join-Path $src 'Native.Box.cs')
if($LASTEXITCODE){throw 'Save atom did not compile against the IL2CPP bridge'}
& $csc ('/out:'+$exe) @opts $atom (Join-Path $repo 'tools\il2cpp-audit\Metadata112.cs') (Join-Path $PSScriptRoot 'TestNativeSaveAtom.cs')
if($LASTEXITCODE){throw 'Native save atom fixture compilation failed'}
Set-Content -LiteralPath (Join-Path $out 'TestNativeSaveAtom.runtimeconfig.json') -Encoding ASCII -Value '{"runtimeOptions":{"tfm":"net8.0","rollForward":"LatestPatch","framework":{"name":"Microsoft.NETCore.App","version":"8.0.0"}}}'
$lines=& dotnet.exe $exe @audit
$exitCode=$LASTEXITCODE
$lines | Set-Content -LiteralPath $report -Encoding UTF8
$lines
$expected=if($Metadata){57}else{28}
if($exitCode -ne 0 -or !($lines -match '^Runtime 8\.0\.') -or $lines[-1] -ne "Checks passed $expected") {
    throw "Native save atom checks failed (exit $exitCode). See $report"
}
