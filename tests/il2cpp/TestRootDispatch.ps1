# Compile against the actual bridge and run the same scheduling code with a
# local object graph. No game, injected code, installed files or UI needed.
param([string]$Members='')
$ErrorActionPreference='Stop'
$repo=Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$out=Join-Path $repo 'artifacts\il2cpp-root-dispatch'
New-Item -ItemType Directory -Path $out -Force | Out-Null
$report=Join-Path $out $(if($Members){'metadata.txt'}else{'result.txt'})
Set-Content -LiteralPath $report -Value 'Root dispatch checks pending' -Encoding ASCII
$fixtureArgs=@()
if($Members) {
    $source=Get-Content -LiteralPath (Join-Path (Split-Path $Members -Parent) 'result.json') -Raw | ConvertFrom-Json
    if(!$source.ContractsTested -or (Get-FileHash -LiteralPath $Members).Hash -ne $source.MembersSHA256) {
        throw 'Inconsistent static member table'
    }
    $fixtureArgs+=(Resolve-Path -LiteralPath $Members).Path
}
$csc=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$src=Join-Path $repo 'src\Il2Cpp'
$opts=@('/nologo','/langversion:5','/optimize+','/unsafe','/codepage:65001','/platform:x64')
foreach($name in 'NativeWorldBinding','FrameSchedule','FrameProbe','RootDispatch') {
    $opts+=Join-Path $src ($name+'.cs')
}
& $csc /target:library ('/out:'+(Join-Path $out 'RootDispatch.Contract.dll')) @opts (Join-Path $src 'Native.cs') (Join-Path $src 'Native.Box.cs')
if($LASTEXITCODE){throw 'Root dispatch did not compile against the IL2CPP bridge'}
$exe=Join-Path $out 'TestRootDispatch.exe'
& $csc ('/out:'+$exe) @opts (Join-Path $PSScriptRoot 'TestRootDispatch.cs')
if($LASTEXITCODE){throw 'Root dispatch fixture compilation failed'}
Set-Content -LiteralPath (Join-Path $out 'TestRootDispatch.runtimeconfig.json') -Encoding ASCII -Value '{"runtimeOptions":{"tfm":"net8.0","rollForward":"LatestPatch","framework":{"name":"Microsoft.NETCore.App","version":"8.0.0"}}}'
$lines=& dotnet.exe $exe @fixtureArgs
$exitCode=$LASTEXITCODE
$lines | Set-Content -LiteralPath $report -Encoding UTF8
$lines
if($exitCode -ne 0 -or !($lines -match '^Runtime 8\.0\.') -or !($lines -match '^Checks passed [1-9][0-9]*$')) {
    throw "Root dispatch checks failed (exit $exitCode). See $report"
}
