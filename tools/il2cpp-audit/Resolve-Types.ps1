param([Parameter(Mandatory=$true)][string]$GameRoot,[switch]$Test)
$ErrorActionPreference='Stop'
$repo=Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$meta=Join-Path $GameRoot 'Diplomacy is Not an Option_Data\il2cpp_data\Metadata\global-metadata.dat'
$assembly=Join-Path $GameRoot 'GameAssembly.dll'
$output=Join-Path $repo 'artifacts\verification\il2cpp-types'
New-Item -ItemType Directory -Path $output -Force | Out-Null
$tool=Join-Path $output 'Types.exe'
$members=Join-Path $output 'members.tsv'
$parents=Join-Path $output 'members.parents.tsv'
$csc=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
& $csc /nologo /optimize+ "/out:$tool" (Join-Path $PSScriptRoot NativeTypes112.cs) (Join-Path $PSScriptRoot Metadata112.cs)
if ($LASTEXITCODE){throw 'Native types tool build failed'}
$params=@($meta,$assembly,$members)
if($Test){ $params+='-Test' }
$result=& $tool @params
if ($LASTEXITCODE){throw 'Unsupported registration or inconsistent type tables'}
$result
if($Test){
    $rows=[IO.File]::ReadAllText($members)
    foreach($s in @(
        'get_EndlessMissions|0|ScriptableObjectDefinitions.MissionConfiguration[]',
        'orderOfDifficulties||System.Int32[]',
        'field|_loadData||Components.RawComponents.LoadDataManagedWrapper',
        'field|LoadedData||Utility.SaveContainer',
        'field|m_RawData||System.UInt64',
        'BuildMapping|2|System.Void|Unity.Collections.NativeParallelHashMap@2<Unity.Entities.Entity,Components.RawComponents.EntityMappingRef> mapping, Utility.SaveContainer& saveData',
        'Components.SingletonComponents.DefaultSettingsSingletonManagedWrapper& defaultSettings, Components.SingletonComponents.CurrentSettingsSingletonManagedWrapper& currentSettings'
    )){
        if(!$rows.Contains($s.Replace('|',[char]9).Replace('@',[char]96))){throw "Unexpected native contract $s"}
    }
    if(![IO.File]::ReadAllText($parents).Contains('CurrentSettingsSingletonManagedWrapper'+[char]9+'UnityEngine.ScriptableObject')){throw 'Settings base changed'}
    'PASS arrays, generic instantiation, byref, entity storage, settings wrapper and world loader checks'
}
[ordered]@{MetadataSHA256=(Get-FileHash -LiteralPath $meta).Hash;AssemblySHA256=(Get-FileHash -LiteralPath $assembly).Hash
    MembersSHA256=(Get-FileHash -LiteralPath $members).Hash;ParentsSHA256=(Get-FileHash -LiteralPath $parents).Hash
    Result=$result;ContractsTested=[bool]$Test;Scope='Static data on disk. No native execution, offsets or ABI verified.'}|
    ConvertTo-Json -Depth 4|Set-Content -LiteralPath (Join-Path $output 'result.json') -Encoding UTF8
