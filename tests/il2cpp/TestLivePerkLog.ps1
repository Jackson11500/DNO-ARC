# Synthetic log rows only. No native DLL, game process or player data.
$ErrorActionPreference='Stop'
$root=Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$out=Join-Path $root 'artifacts\il2cpp-perk-log'
New-Item -ItemType Directory -Path $out -Force | Out-Null
$path=Join-Path $out 'synthetic.txt'
$prefix=@(
    'CoreCLR 8.0.28 / DnoCoop 1.2.6.0','Multiplayer entry attached','Lobby opened',
    'Unity PlayerLoop registration exactBindings=true InitializationSystemGroup=#1@a SimulationSystemGroup=#2@b PresentationSystemGroup=#3@c',
    'PlayerLoop UpdateFunction counter matched','System.Action counter matched','ECS frame observation paired pairs=4 detached=True',
    'Native save sample (empty): bytes=143 magicLength=8 magicMatch=True formatVersion=1 synthetic',
    'Room view: host'
)
$checks=0
foreach($scenario in 'normal','refund','difficulty','map','gap','stale','missing','old','rejoin','oversized','earlier-start'){
    $events=@($prefix)
    foreach($id in 1..4){
        $r=$id
        $map=-42
        $d=4
        $count=0
        if($id -eq 1){$map=-99}
        if($id -eq 3){$count=1}
        if($scenario -eq 'refund' -and $id -gt 1){$count+=2}
        if($id -eq 4){
            if($scenario -eq 'difficulty'){$d=5}
            if($scenario -eq 'map'){$map=-7}
            if($scenario -eq 'gap'){$r=6}
            if($scenario -eq 'rejoin'){$events+=@('Lobby closed','Lobby opened','Room view: host')}
        }
        if($scenario -eq 'oversized' -and $id -gt 1){$count+=128}
        $receipt=$r
        if($scenario -eq 'stale' -and $id -eq 3){$receipt=2}
        if($scenario -ne 'missing' -or $id -ne 3){
            $events+="Native preflight matched revision $receipt saveVersion=16 fogCells=1000000"
        }
        $row="Room selection revision=$r map=$map difficultyIndex=$d"
        if($scenario -ne 'old'){$row+=" perks=$count"}
        $events+=$row
    }
    if($scenario -eq 'earlier-start'){$events+=($events -replace 'perks=1','perks=0')}
    $events | ForEach-Object {"2000-01-01T00:00:00 $_"} | Set-Content -LiteralPath $path -Encoding ASCII
    $accepted=$false
    try {
        $result=& (Join-Path $PSScriptRoot 'TestLiveLobby.ps1') -LogPath $path -ExpectedVersion '1.2.6.0' -RequirePerkRoundTrip
        if($result.PerkCountCycles -ne 1 -or $result.InGamePerkEffectsVerified -or $result.WorldLoadVerified) {
            throw 'Unexpected gameplay evidence from log'
        }
        $accepted=$true
    } catch {
        if($_.Exception.Message -notlike 'No observed same-map perk count cycle*'){throw}
    }
    if($accepted -ne ($scenario -in 'normal','refund')){throw "Wrong recognition for $scenario"}
    $checks++
}
foreach($scenario in 'complete','missing','reversed','partial','detached','unsupported','failed','control'){
    $events=@($prefix)
    if($scenario -ne 'unsupported'){$events[7]+=' envelope=block-array fields=83 decodedBytes=221'}
    $start='ECS root dispatch observe requested generation=1 native=0 active=False'
    $done='ECS root dispatch observed cycles=4 detached=True'
    if($scenario -eq 'control'){$start=$start.Replace('observe','control')}
    if($scenario -eq 'partial'){$done=$done.Replace('cycles=4','cycles=3')}
    if($scenario -eq 'detached'){$done=$done.Replace('True','False')}
    if($scenario -eq 'reversed'){$events+=$done}
    if($scenario -ne 'missing'){$events+=$start}
    if($scenario -ne 'reversed'){$events+=$done}
    if($scenario -eq 'failed'){$events+='ECS root dispatch restore failed'}
    foreach($n in 1,2){
        $events+="Native preflight matched revision $n saveVersion=16 fogCells=1000000"
        $events+="Room selection revision=$n map=-$n difficultyIndex=0 perks=0"
    }
    $events | ForEach-Object {"2000-01-01T00:00:00 $_"} | Set-Content -LiteralPath $path -Encoding ASCII
    $accepted=$false
    try {
        $result=& (Join-Path $PSScriptRoot 'TestLiveLobby.ps1') -LogPath $path -ExpectedVersion '1.2.6.0' -RequireWorldProbe
        if($result.DecodedEmptyBytes -ne 221 -or $result.ForwardedRootCycles -ne 4 -or
            $result.WorldLoadVerified -or $result.CrossMachineVerified){throw 'Overstated world evidence'}
        $accepted=$true
    }catch{
        if($_.Exception.Message -notlike 'Missing local envelope*'){throw}
    }
    if($accepted -ne ($scenario -eq 'complete')){throw "Wrong dispatch evidence for $scenario"}
    $checks++
}
foreach($scenario in 'full','partial','duplicate','unknown','oversized','counts','incomplete','split','wrong','blocked'){
    $events=@($prefix[0..7])
    $events[0]=$events[0].Replace('1.2.6.0','1.2.8.0')
    $events[7]+=' envelope=block-array fields=83 decodedBytes=221'
    $events+='ECS root dispatch observe requested generation=1 native=0 active=True'
    $events+='ECS root dispatch observed cycles=4 detached=True'
    $layout='Native layout sample (synthetic): bytes=418 flight=True records=57 opaqueTypes=2 formatters=0=i|3=a3[f,f,f]'
    if($scenario -eq 'partial'){$layout=$layout.Replace('flight=True','flight=False')}
    if($scenario -eq 'duplicate'){$layout=$layout.Replace('|3=','|0=')}
    if($scenario -eq 'unknown'){$layout=$layout.Replace('|3=','|11=')}
    if($scenario -eq 'oversized'){$layout=$layout.Replace('|3=',('|3='+('a'*79)))}
    if($scenario -eq 'counts'){$layout=$layout.Replace('Types=2','Types=3')}
    if($scenario -eq 'wrong'){$layout=$layout.Replace('|3=','|3=D:\')}
    if($scenario -eq 'blocked'){$layout='Native layout unavailable: stage=records error=InvalidDataException'}
    if($scenario -ne 'incomplete'){$events+=$layout}
    if($scenario -eq 'split'){$events+=$events[0..7]}
    $events | ForEach-Object {"2000-01-01T00:00:00 $_"} | Set-Content -LiteralPath $path -Encoding ASCII
    $accepted=$false
    try {
        $result=& (Join-Path $PSScriptRoot 'TestLiveLobby.ps1') -LogPath $path -ExpectedVersion '1.2.8.0' -LayoutOnly -RequireWorldProbe
        if($result.ObservedTypeCount -ne 2 -or $result.NativeDecodeAuthorized -or $result.WorldLoadVerified -or
            $result.CrossMachineVerified -or ($result.Flight -ne ($scenario -eq 'full'))){throw 'Overstated layout evidence'}
        $accepted=$true
    }catch{
        if($_.Exception.Message -notmatch '^(Malformed|Layout sample failed|Invalid formatter|Invalid synthetic|Missing)'){throw}
    }
    if($accepted -ne ($scenario -in 'full','partial')){throw "Wrong synthetic layout recognition for $scenario"}
    $checks++
}
foreach($scenario in 'valid','storage','missing','duplicate','drift','lost','unverified','blocked','skip','changed','reordered','split','short'){
    $events=@($prefix[0..7])
    $events[0]=$events[0].Replace('1.2.6.0','1.2.9.0')
    $events[7]+=' envelope=block-array fields=83 decodedBytes=221'
    $layout='Native layout sample (synthetic): bytes=458 flight=True records=51 opaqueTypes=11 formatters=0=i|1=a2[f,f]|2=a4[b,b,b,b]|3=a3[f,f,f]|4=a4[f,f,f,f]|5=a2[i,i]|6=a4[i,i,i,i]|7=a3[a2[f,f],a2[f,f],a2[f,f]]|8=x|9=a1[a4[f,f,f,f]]|10=a3[i,i,i]'
    $rebuilt='Native rebuild sample (synthetic): records=51 fields=378 binaryBytes=0 plainBytes=754 equal=True'
    if($scenario -eq 'storage'){$rebuilt=$rebuilt.Replace('binaryBytes=0','binaryBytes=64')}
    if($scenario -eq 'short'){$rebuilt=$rebuilt.Replace('fields=378','fields=377')}
    if($scenario -eq 'drift'){$rebuilt=$rebuilt.Replace('records=51','records=52')}
    if($scenario -eq 'lost'){$rebuilt=$rebuilt.Replace('equal=True','equal=False')}
    if($scenario -eq 'unverified'){$rebuilt=$rebuilt.Replace('binaryBytes=0','binaryBytes=63')}
    if($scenario -eq 'changed'){$layout=$layout.Replace('0=i','0=b')}
    if($scenario -eq 'blocked'){$rebuilt='Native rebuild unavailable: stage=construct type=12 key=5 binaryBytes=0 error=InvalidDataException'}
    if($scenario -eq 'reordered'){$events+=$rebuilt}
    $events+=$layout
    if($scenario -eq 'split'){$events+=$events[0..7]}
    if($scenario -notin 'reordered','missing'){$events+=$rebuilt}
    if($scenario -eq 'duplicate'){$events+=$rebuilt}
    if($scenario -ne 'skip'){
        $events+='ECS root dispatch observe requested generation=1 native=0 active=True'
        $events+='ECS root dispatch observed cycles=5 detached=True'
    }
    $events | ForEach-Object {"2000-01-01T00:00:00 $_"} | Set-Content -LiteralPath $path -Encoding ASCII
    $accepted=$false
    try {
        $report=& (Join-Path $PSScriptRoot 'TestLiveLobby.ps1') -LogPath $path -ExpectedVersion '1.2.9.0' -RequireRebuild
        if(!$report.RebuiltLocalSample -or $report.NativeDecodeAuthorized -or $report.WorldLoadVerified -or
            $report.CrossMachineVerified -or $report.FieldsWritten -ne 378){throw 'Overstated native rebuild'}
        $accepted=$true
    }catch{
        if($_.Exception.Message -notmatch '^(Invalid rebuild|Missing|Rebuild failed)'){throw}
    }
    if($accepted -ne ($scenario -in 'valid','storage')){throw "Wrong local rebuild evidence for $scenario"}
    $checks++
}
"Checks passed $checks" | Tee-Object -FilePath (Join-Path $out 'result.txt')
