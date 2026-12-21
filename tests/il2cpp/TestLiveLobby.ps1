# Offline analysis of one observed startup. No desktop, game or Steam operations.
[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)][string]$LogPath,
    [string]$StartedAt,
    [Parameter(Mandatory=$true)][version]$ExpectedVersion,
    [switch]$RequirePerkRoundTrip,
    [switch]$RequireWorldProbe,
    [switch]$LayoutOnly,
    [switch]$RequireRebuild
)
$ErrorActionPreference='Stop'
if($RequireRebuild){$LayoutOnly=$true;$RequireWorldProbe=$true}
$run = [System.Collections.Generic.List[string]]::new()
foreach($line in [IO.File]::ReadLines((Resolve-Path -LiteralPath $LogPath).Path)) {
    if($line -match '^(\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d) CoreCLR \S+ / DnoCoop (\d+\.\d+\.\d+\.\d+)$') {
        if($run.Count -gt 0 -and $StartedAt) { break }
        $run.Clear()
        if($StartedAt -and $StartedAt -ne $Matches[1]) { continue }
        $start=$Matches[1]
        $version=[version]$Matches[2]
        $run.Add($line)
    } elseif($run.Count -gt 0) {
        if($run.Count -gt 100000){ throw 'Excessive log segment' }
        $run.Add($line)
    }
}
if(!$run.Count -or $version -ne $ExpectedVersion) { throw 'Startup missing or wrong assembly version' }
function Find-LobbyEvent([string]$Pattern) {
    $event = $run | Where-Object {$_ -match ('^\S+ '+$Pattern)} | Select-Object -First 1
    if(!$event) { throw "Missing lobby evidence for $Pattern" }
    $event
}
$null=Find-LobbyEvent 'Multiplayer entry attached$'
$null=Find-LobbyEvent 'Lobby opened$'
$null=Find-LobbyEvent 'Unity PlayerLoop registration exactBindings=true .*InitializationSystemGroup=#\d+@.*SimulationSystemGroup=#\d+@.*PresentationSystemGroup=#\d+@'
$null=Find-LobbyEvent 'PlayerLoop UpdateFunction counter matched$'
$null=Find-LobbyEvent 'System.Action counter matched$'
$null=Find-LobbyEvent 'ECS frame observation paired pairs=4 detached=True$'
$sample=Find-LobbyEvent 'Native save sample \(empty\): bytes=[1-9]\d* magicLength=\d+ magicMatch=True formatVersion=\d+ '
$null=$sample -match 'bytes=(\d+) .*formatVersion=(\d+) '
$length=[int]$Matches[1]
$format=[int]$Matches[2]
if($length -gt 65536){throw 'Unexpected empty sample length'}
$decoded=0
if($sample -match ' envelope=block-array fields=83 decodedBytes=([1-9]\d{0,7})$'){
    $decoded=[int]$Matches[1]
    if($decoded -lt 86 -or $decoded -gt 67108864){throw 'Unexpected decoded sample length'}
}
$rootCycles=0
$requested=$false
foreach($event in $run){
    if($event -match '^\S+ ECS root dispatch observe requested generation=[1-9]\d* native=\d+ active=(True|False)$'){
        $requested=$true
        $rootCycles=0
    }elseif($event -match '^\S+ ECS root dispatch observed cycles=([1-9]\d{0,8}) detached=True$' -and $requested){
        $rootCycles=[int]$Matches[1]
        $requested=$false
    }elseif($event -match '^\S+ ECS root dispatch '){
        $requested=$false
        $rootCycles=0
    }
}
if($RequireWorldProbe -and (!$decoded -or $rootCycles -lt 4)){throw 'Missing local envelope or root dispatch evidence'}
if($LayoutOnly){
    if($RequirePerkRoundTrip){throw 'Layout mode cannot assert room edits'}
    $rows=@($run | Where-Object {$_ -match '^\S+ Native layout '})
    if($rows.Count -ne 1){throw 'Missing or ambiguous synthetic layout sample'}
    if($rows[0] -notmatch '^\S+ Native layout sample \(synthetic\): bytes=([1-9]\d{0,4}) flight=(True|False) records=([1-9]\d{0,5}) opaqueTypes=(\d{1,2}) formatters=([0-9a-z|=,~+\[\]]{1,890})$'){
        if($rows[0] -match 'unavailable: stage=([a-z]+) error=([a-zA-Z]+)$'){
            throw "Layout sample failed at $($Matches[1]) ($($Matches[2]))"
        }
        throw 'Malformed synthetic layout sample'
    }
    $bytes=[int]$Matches[1]
    $flight=$Matches[2] -eq 'True'
    $records=[int]$Matches[3]
    $types=[int]$Matches[4]
    $signatures=$Matches[5] -split '\|'
    if($bytes -gt 65536 -or $types -ne $signatures.Count -or $types -gt 11){throw 'Invalid synthetic sample counts'}
    $last=-1
    foreach($item in $signatures){
        if($item.Length -gt 80 -or $item -cnotmatch '^([0-9]|10)=[0-9ianmbfdtx\[\],+~]+$' -or [int]$Matches[1] -le $last){
            throw 'Invalid formatter ID or signature'
        }
        $last=[int]$Matches[1]
    }
    $written=0
    $plainBytes=0
    if($RequireRebuild){
        $checks=@($run | Where-Object {$_ -match '^\S+ Native rebuild '})
        if($checks.Count -ne 1 -or $run.IndexOf($checks[0]) -le $run.IndexOf($rows[0])){
            throw 'Missing, out of order or ambiguous rebuild'
        }
        if($checks[0] -notmatch '^\S+ Native rebuild sample \(synthetic\): records=([1-9]\d{0,4}) fields=([1-9]\d{0,4}) binaryBytes=(?:0|64) plainBytes=([1-9]\d{0,4}) equal=True$'){
            if($checks[0] -match 'unavailable: stage=([a-z]+) type=(-?\d+) key=(-?\d+) binaryBytes=(-?\d+) error=([a-zA-Z]+)$'){
                throw "Rebuild failed in $($Matches[1]) at $($Matches[2])/$($Matches[3]), binary $($Matches[4]), $($Matches[5])"
            }
            throw 'Invalid rebuild sample'
        }
        $objects=[int]$Matches[1]
        $written=[int]$Matches[2]
        $plainBytes=[int]$Matches[3]
        $expected='0=i|1=a2[f,f]|2=a4[b,b,b,b]|3=a3[f,f,f]|4=a4[f,f,f,f]|5=a2[i,i]|6=a4[i,i,i,i]|7=a3[a2[f,f],a2[f,f],a2[f,f]]|8=x|9=a1[a4[f,f,f,f]]|10=a3[i,i,i]'
        if(!$flight -or $objects -ne $records -or $types -ne 11 -or ($signatures -join '|') -cne $expected -or
            $records -ne 51 -or $written -ne 378 -or $plainBytes -lt $written -or $plainBytes -gt 65536){
            throw 'Invalid rebuild coverage or dimensions'
        }
    }
    [pscustomobject]@{
        RebuiltLocalSample=$written -gt 0; FieldsWritten=$written; RebuiltBytes=$plainBytes
        Start=$start; Version=$version.ToString(); Flight=$flight; SyntheticBytes=$bytes; Records=$records
        EmptyContainerBytes=$length; DecodedEmptyBytes=$decoded; ForwardedRootCycles=$rootCycles
        ObservedTypeCount=$types; SyntheticSignatures=$signatures
        WorldLoadVerified=$false; CrossMachineVerified=$false; NativeDecodeAuthorized=$false
    }
    return
}
$hosts=0
$maps=@{}
$preflight=0
$pairs=0
$selectedPerkEdits=0
$preflightWithPerks=0
$perkRoundTrips=0
$lastSelection=$null
$sawAddition=$false
$hostView=$false
$pending=$null
foreach($event in $run) {
    if($event -match ' (Lobby opened|Lobby closed|Menu detached)$') {
        $hostView=$false
        $pending=$null
        $lastSelection=$null
        $sawAddition=$false
    }
    if($event -match ' Room view: host$') {
        if(!$hostView){ $hosts++ }
        $hostView=$true
    }
    if(!$hostView){continue}
    if($event -match ' Native preflight matched revision (\d+) saveVersion=[1-9]\d* fogCells=[1-9]\d*$'){
        $pending=$Matches[1]
        $preflight++
    }
    if($event -match ' Room selection revision=(\d+) map=(-?\d+) difficultyIndex=(\d+)(?: perks=(\d+))?$'){
        $withPerks=[int]$Matches[4] -gt 0
        if($withPerks){ $selectedPerkEdits++ }
        $sameRevision=$pending -eq $Matches[1]
        if($sameRevision){
            $pairs++
            if($withPerks){ $preflightWithPerks++ }
        }
        # A complete on/off cycle needs three consecutive preflight receipts.
        # Do not infer a refund from a map change, leave or missing counter.
        if($sameRevision -and $Matches.ContainsKey(4) -and [int]$Matches[4] -le 128){
            $now=@{Revision=[long]$Matches[1];Map=$Matches[2];Difficulty=$Matches[3];Count=[int]$Matches[4]}
            $same=$null -ne $lastSelection -and $now.Revision -eq ($lastSelection.Revision+1) -and
                $now.Map -eq $lastSelection.Map -and $now.Difficulty -eq $lastSelection.Difficulty
            if($same -and $sawAddition -and $now.Count -eq $lastSelection.Count-1){$perkRoundTrips++}
            $sawAddition=$same -and $now.Count -eq $lastSelection.Count+1
            $lastSelection=$now
        }else{
            $lastSelection=$null
            $sawAddition=$false
        }
        $pending=$null
        $maps[$Matches[2]]=$true
    }
}
if(!$hosts -or $maps.Count -lt 2 -or !$pairs){throw 'No observed real host map change and preflight'}
if($RequirePerkRoundTrip -and !$perkRoundTrips){throw 'No observed same-map perk count cycle with matching native preflights'}
[pscustomobject]@{
    Start=$start; Version=$version.ToString(); HostRooms=$hosts; MapCount=$maps.Count
    Preflights=$preflight; MatchedSelections=$pairs; FramePairs=4; Detached=$true
    PerkCountCycles=$perkRoundTrips; InGamePerkEffectsVerified=$false
    RevisionsWithPerks=$selectedPerkEdits; MatchedPreflightsWithPerks=$preflightWithPerks
    DecodedEmptyBytes=$decoded; ForwardedRootCycles=$rootCycles
    EmptyContainerBytes=$length; FormatVersion=$format; WorldLoadVerified=$false; CrossMachineVerified=$false
}
