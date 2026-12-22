# Exercise the actual loop bridge and lifecycle guard with the same
# value-graph Unity replacement as TestRootDispatch. No game or desktop.
$ErrorActionPreference='Stop'
$repo=Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$src=Join-Path $repo 'src\Il2Cpp'
$tests=Join-Path $repo 'tests\il2cpp'
$out=Join-Path $repo 'artifacts\il2cpp-replica-frame-gate'
$gate=Join-Path $src 'ReplicaFrameGate.cs'
New-Item -ItemType Directory -Path $out -Force | Out-Null
$report=Join-Path $out 'result.txt'
Set-Content -LiteralPath $report -Value 'Replica frame checks pending' -Encoding ASCII
$csc=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$exe=Join-Path $out 'TestReplicaFrameGate.exe'
$opts=@('/nologo','/langversion:5','/optimize+','/unsafe','/codepage:65001','/platform:x64')
foreach($name in 'NativeWorldBinding','FrameSchedule','FrameProbe','RootDispatch','ReplicaGuard') {
    $opts+=Join-Path $src ($name+'.cs')
}
& $csc /main:DnoCoop.Il2Cpp.TestReplicaFrameGate ('/out:'+$exe) @opts $gate (Join-Path $tests 'TestRootDispatch.cs') (Join-Path $PSScriptRoot 'TestReplicaFrameGate.cs')
if($LASTEXITCODE){throw 'Replica frame fixture compilation failed'}
Set-Content -LiteralPath (Join-Path $out 'TestReplicaFrameGate.runtimeconfig.json') -Encoding ASCII -Value '{"runtimeOptions":{"tfm":"net8.0","rollForward":"LatestPatch","framework":{"name":"Microsoft.NETCore.App","version":"8.0.0"}}}'
$lines=& dotnet.exe $exe
$exitCode=$LASTEXITCODE
$lines | Set-Content -LiteralPath $report -Encoding UTF8
$lines
if($exitCode -ne 0 -or !($lines -match '^Runtime 8\.0\.') -or !($lines -match '^Checks passed 142$')) {
    throw "Replica frame checks failed (exit $exitCode). See $report"
}
