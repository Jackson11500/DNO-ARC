#requires -Version 5.1
# Reads GameAssembly as PE data only. No LoadLibrary, game code or game DLL references.
# Example: .\tests\il2cpp\CheckNative.ps1 -GameRoot $game -Test
[CmdletBinding(DefaultParameterSetName='Full')]
param(
    [Parameter(Mandatory=$true)][string]$GameRoot,
    [Parameter(ParameterSetName='PE')][switch]$ExportsOnly,
    [Parameter(ParameterSetName='Full')][switch]$Test
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$out = Join-Path $repo 'artifacts\verification\il2cpp-native'
$source = Join-Path $repo 'src\Il2Cpp'
$assembly = Join-Path $GameRoot 'GameAssembly.dll'
$metadata = Join-Path $GameRoot 'Diplomacy is Not an Option_Data\il2cpp_data\Metadata\global-metadata.dat'
$native = Join-Path $source 'Native.cs'
New-Item -ItemType Directory -Force -Path $out | Out-Null
foreach ($report in 'exports.json','members.json','checks.txt') {
    if ($ExportsOnly -and $report -ne 'exports.json') { continue }
    if (!$Test -and $report -eq 'checks.txt') { continue }
    '{"Status":"Incomplete"}' | Set-Content -LiteralPath (Join-Path $out $report) -Encoding UTF8
}

# Only accept file-backed content in a single section. Check the executable
# flag on direct exports, not just the presence of an ASCII name in the DLL.
function Get-SectionOffset([long]$Rva, [long]$Size, [switch]$Code) {
    foreach ($section in $sections) {
        $delta = $Rva - $section.Start
        if ($delta -ge 0 -and $delta + $Size -le $section.Size) {
            if ($Code -and !$section.Code) { throw "Non-executable export at RVA $Rva" }
            return $section.Raw + $delta
        }
    }
    throw "Invalid section range at RVA $Rva, length $Size"
}

function Read-GameExports([string]$Path) {
    $pe = [IO.File]::ReadAllBytes($Path)
    $header = [BitConverter]::ToUInt32($pe,60)
    $optional = $header + 24L
    $length = [BitConverter]::ToUInt16($pe,$header+20)
    $count = [BitConverter]::ToUInt16($pe,$header+6)
    if ([BitConverter]::ToUInt16($pe,0) -ne 0x5a4d -or
        [BitConverter]::ToUInt32($pe,$header) -ne 0x4550 -or
        [BitConverter]::ToUInt16($pe,$header+4) -ne 0x8664 -or
        $length -lt 120 -or [BitConverter]::ToUInt16($pe,$optional) -ne 0x20b -or
        [BitConverter]::ToUInt32($pe,$optional+108) -lt 1 -or $count -lt 1 -or $count -gt 96) {
        throw 'Expected x64 PE32+ image with export directory'
    }
    $sections = foreach ($i in 0..($count-1)) {
        $p = $optional + $length + 40*$i
        $size = [long][BitConverter]::ToUInt32($pe,$p+16)
        $raw = [long][BitConverter]::ToUInt32($pe,$p+20)
        if ($raw+$size -gt $pe.Length) { throw "Truncated PE section $i" }
        [pscustomobject]@{
            Start = [long][BitConverter]::ToUInt32($pe,$p+12)
            Size = [Math]::Min($size,[long][BitConverter]::ToUInt32($pe,$p+8))
            Raw = $raw
            Code = ([BitConverter]::ToUInt32($pe,$p+36) -band 0x20000000) -ne 0
        }
    }
    $start = [long][BitConverter]::ToUInt32($pe,$optional+112)
    $size = [long][BitConverter]::ToUInt32($pe,$optional+116)
    if (!$start -or $size -lt 40) { throw 'Missing PE export directory' }
    $dir = Get-SectionOffset $start $size
    $functions = [long][BitConverter]::ToUInt32($pe,$dir+20)
    $count = [long][BitConverter]::ToUInt32($pe,$dir+24)
    if (!$functions -or !$count -or $count -gt 65536) { throw 'Unexpected export counts' }
    $addresses = Get-SectionOffset ([BitConverter]::ToUInt32($pe,$dir+28)) (4*$functions)
    $names = Get-SectionOffset ([BitConverter]::ToUInt32($pe,$dir+32)) (4*$count)
    $ordinals = Get-SectionOffset ([BitConverter]::ToUInt32($pe,$dir+36)) (2*$count)
    $exports = [Collections.Generic.Dictionary[string,string]]::new([StringComparer]::Ordinal)
    for ($i=0; $i -lt $count; $i++) {
        $rva = [BitConverter]::ToUInt32($pe,$names+4*$i)
        $pos = Get-SectionOffset $rva 1
        $end = [Array]::IndexOf($pe,[byte]0,[int]$pos,[Math]::Min(4096,[int]($pe.Length-$pos)))
        if ($end -le $pos) { throw 'Invalid PE export name' }
        $null = Get-SectionOffset $rva ($end-$pos+1)
        $name = [Text.Encoding]::ASCII.GetString($pe,$pos,$end-$pos)
        if (!$name.StartsWith('il2cpp_',[StringComparison]::Ordinal)) { continue }
        $index = [BitConverter]::ToUInt16($pe,$ordinals+2*$i)
        if ($index -ge $functions) { throw "Bad export ordinal for $name" }
        $function = [BitConverter]::ToUInt32($pe,$addresses+4*$index)
        if ($function -ge $start -and $function -lt $start+$size) {
            $exports.Add($name,'Forwarded')
        } else {
            $null = Get-SectionOffset $function 1 -Code
            $exports.Add($name,'Direct')
        }
    }
    return $exports
}

$exports = Read-GameExports (Resolve-Path -LiteralPath $assembly).Path
$body = Get-Content -LiteralPath $native -Raw -Encoding UTF8
$boxing = Join-Path $source 'Native.Box.cs'
$allImports = $body + [Environment]::NewLine + (Get-Content -LiteralPath $boxing -Raw -Encoding UTF8)
$imports = @([regex]::Matches($allImports,'\bil2cpp_\w+\b') | ForEach-Object { $_.Value } | Sort-Object -CaseSensitive -Unique)
if (!$imports.Count) { throw 'No il2cpp_* references detected in Native.cs' }
$rows = foreach ($symbol in $imports) {
    $status = if ($exports.ContainsKey($symbol)) { $exports[$symbol] } else { 'Missing' }
    [pscustomobject]@{ Name=$symbol; Status=$status }
}
$missing = @($rows | Where-Object Status -ne Direct)
[ordered]@{
    GameAssemblySHA256 = (Get-FileHash -LiteralPath $assembly).Hash
    BoxingSHA256 = (Get-FileHash -LiteralPath $boxing).Hash
    NativeSHA256 = (Get-FileHash -LiteralPath $native).Hash
    Architecture = 'AMD64'
    NamedIl2CppExports = $exports.Count
    Referenced = $imports.Count
    Unconfirmed = $missing.Count
    Scope = 'Export names and direct executable section. No ABI or runtime check.'
    Symbols = $rows
} | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $out 'exports.json') -Encoding UTF8
Write-Output ("GameAssembly.dll: {0}/{1} direct exports, {2} named il2cpp_* exports" -f ($imports.Count-$missing.Count),$imports.Count,$exports.Count)
if ($missing.Count) { throw ("Missing or forwarded exports: " + ($missing.Name -join ', ')) }
if ($ExportsOnly) { return }

# Compile only the repository's v112 metadata reader and the small contract
# checker below. Metadata112 rejects other versions or compact index widths.
$reader = Get-Content -LiteralPath (Join-Path $repo 'tools\il2cpp-audit\Metadata112.cs') -Raw -Encoding UTF8
$resolver = Get-Content -LiteralPath (Join-Path $repo 'tools\il2cpp-audit\NativeTypes112.cs') -Raw -Encoding UTF8
$resolver = $resolver -replace '(?m)^using [\w.]+;\r?\n',''
$check = @'
public sealed class NativeContract
{
    readonly Metadata112 metadata;
    readonly byte[] data;
    readonly Dictionary<int, Metadata112.Definition> parents;
    readonly int types, methods;

    public NativeContract(string path,string assembly)
    {
        data = File.ReadAllBytes(path);
        metadata = new Metadata112(data);
        var native = new NativeTypes112(metadata,data,File.ReadAllBytes(assembly));
        metadata.AdditionalTypeHint = native.Resolve;
        types = BitConverter.ToInt32(data,8+12*20);
        methods = BitConverter.ToInt32(data,8+12*6);
        parents = metadata.Definitions.ToDictionary(t => BitConverter.ToInt32(data,types+68*t.Id+8));
    }

    // Follow the same nearest-declaring-class search as Native.Method. The
    // generic-container index is u16 in this v112 build (0xffff means none).
    public string[] Resolve(string key, string kind, string name, int argc)
    {
        var type = metadata.Definitions.SingleOrDefault(t => t.Key == key);
        if (type == null) return new[]{"MissingType",key};
        if (kind=="class") return new[]{"Match",type.Key};
        var seen = new HashSet<int>();
        while (type != null && seen.Add(type.Id))
        {
            int method = type.Methods;
            var found = new List<string[]>();
            foreach(var m in metadata.Members(type))
            {
                if (m[2]=="field")
                {
                    if (kind=="field" && m[3]==name) found.Add(m);
                    continue;
                }
                int index = method++;
                if (kind=="field" || m[3]!=name || m[4]!=argc.ToString() ||
                    BitConverter.ToUInt16(data,methods+22*index+10)!=65535) continue;
                if ((name=="GetComponent" || name=="AddComponent" || name=="GetExistingSystemManaged") && argc==1 &&
                    !m[6].StartsWith("System.Type ",StringComparison.Ordinal)) continue;
                found.Add(m);
            }
            if(found.Count>1) return new[]{"Ambiguous",type.Key};
            if(found.Count==1)
            {
                var row=found[0];
                return new[]{row[2]==kind ? "Match" : "WrongCallKind",type.Key,row[5],row[6]};
            }
            int parent=BitConverter.ToInt32(data,types+68*type.Id+16);
            if (parent<0) return new[]{"MissingMember",key};
            if (!parents.TryGetValue(parent,out type)) return new[]{"UnresolvedParent",key};
        }
        throw new InvalidDataException("Invalid parent chain: "+key);
    }
}
'@
Add-Type -TypeDefinition ($reader + [Environment]::NewLine + $resolver + [Environment]::NewLine + $check)
$contract = [NativeContract]::new((Resolve-Path -LiteralPath $metadata).Path,(Resolve-Path -LiteralPath $assembly).Path)

# Match the actual assembly-selection expression in Native.Class rather than
# accepting the same type name from a different assembly after a game update.
$rules = [regex]::Matches($body,'fullName(?:(\.StartsWith)\("([^"]+)",StringComparison.Ordinal\)|\s*==\s*"([^"]+)")\s*\?\s*"([^"]+)"\s*:')
$fallbackAssembly = [regex]::Match($body,'(?s)string assembly\s*=.*?:\s*"([^"]+)"\s*;').Groups[1].Value
if (!$rules.Count -or !$fallbackAssembly) { throw 'Cannot recognize Native.Class assembly selection' }
function Get-AssemblyName([string]$TypeName) {
    foreach ($rule in $rules) {
        $g = $rule.Groups
        if (($g[1].Success -and $TypeName.StartsWith($g[2].Value,[StringComparison]::Ordinal)) -or
            $TypeName -ceq $g[3].Value) { return $g[4].Value }
    }
    return $fallbackAssembly
}

# Recognize calls in the glue files. Count top-level arguments only,
# so a nested Call, pointer cast or comma in a text literal is not an argument.
function Read-Arguments([string]$Text,[int]$Start) {
    $depth = 0
    $quoted = $false
    for ($i=$Start; $i -lt $Text.Length; $i++) {
        $c=$Text[$i]
        if ($quoted -and $c -eq '\') { $i++; continue }
        if ($c -eq '"') { $quoted = !$quoted; continue }
        if ($quoted) { continue }
        if ($depth -eq 0 -and ($c -eq ',' -or $c -eq ')')) {
            $Text.Substring($Start,$i-$Start).Trim()
            if ($c -eq ')') { return }
            $Start = $i+1
        } elseif ($c -eq '(' -or $c -eq '[' -or $c -eq '{') {
            $depth++
        } elseif ($c -eq ')' -or $c -eq ']' -or $c -eq '}') {
            $depth--
        }
    }
    throw "Unterminated call near $Start"
}

# Native receivers are IntPtr. Use the expected Unity classes from the glue
# code and report any unrecognized usages instead of trusting unrelated names.
$menu = 'UI.MainMenuScripts.MainMenu'
$toggle = 'UnityEngine.UI.Toggle'
$inputField = 'TMPro.TMP_InputField'
$label = 'TMPro.TextMeshProUGUI'
$go = 'UnityEngine.GameObject'
$receiver = @{
    'array'='System.Array'; 'world'='Unity.Entities.World'; 'runtimeType'='System.RuntimeType'
    'menu'=$menu; 'owner.Value'=$menu
    'text'='TMPro.TMP_Text'; 'label'=$label; 'status.Value'=$label
    'template'='UnityEngine.Component'; 'transform'='UnityEngine.Transform'
    'child'='UnityEngine.RectTransform'; 'rect'='UnityEngine.RectTransform'
    'component'='UnityEngine.Component'; 'layout'='UnityEngine.UI.LayoutElement'
    'go'=$go; 'GameObject(rect)'=$go; 'item.Value'=$go; 'page.Value'=$go
    'N.Call(menu,"get_gameObject")'=$go; 'N.Call(owner.Value,"get_gameObject")'=$go
    'toggle'=$toggle; 'button.Value'=$toggle; 'leave.Value'=$toggle
    'canvas'='UnityEngine.Canvas'; 'layer'='UnityEngine.Canvas'
    'field'=$inputField; 'field.Value'=$inputField; 'c.Value'=@($toggle,$inputField)
    'N.Call(toggle.Value,"get_gameObject")'=$go
    'scroll'='UnityEngine.UI.ScrollRect'; 'scrollRef.Value'='UnityEngine.UI.ScrollRect'
    'listContent.Value'='UnityEngine.RectTransform'; 'content'='UnityEngine.RectTransform'
    'listRows[i].Value'=$toggle; 'navigation[i].Value'=$toggle; 'toggle.Value'=$toggle
    'previousPage.Value'=$toggle; 'nextPage.Value'=$toggle; 'prevSaves.Value'=$toggle; 'nextSaves.Value'=$toggle
    'body'=$label; 'icon'='UnityEngine.UI.Image'; 'perkNext.Value'=$toggle; 'perkPrevious.Value'=$toggle
    'seed.Value'=$inputField; 'applySeed.Value'=$toggle; 'growth.Value'=$toggle
    'formPanel.Value'=$go; 'roomPanel.Value'=$go; 'labelRef.Value'=$label; 'confirm.Value'=$toggle
}
$catalogReceiver = @{
    'menu'=$menu; 'button'='MainMenuButton'; 'panel'='UI.MainMenuScripts.EndlessMissionsPanel'
    'mission'='ScriptableObjectDefinitions.MissionConfiguration'
    'config'='ScriptableObjectDefinitions.DifficultyConfiguration'
    'array'='System.Array'; 'source'='System.Array'
    'value'='System.Object'; 'runtimeType'='System.RuntimeType'
}
$files = [ordered]@{}
$forwarded = [Collections.Generic.List[string]]::new()
$checks = foreach ($file in 'Native.cs','Entry.cs','Menu.cs','MenuLayout.cs','MenuPerks.cs','MapCatalog.cs','WorldBindings.cs') {
    $path = Join-Path $source $file
    $files[$file] = (Get-FileHash -LiteralPath $path).Hash
    $code = Get-Content -LiteralPath $path -Raw -Encoding UTF8
    $pattern = if ($file -eq 'Native.cs') {
        '(?<![\w.])(Call|Static|Class|Field|TypeOf)\s*\('
    } elseif ($file -eq 'MapCatalog.cs') {
        '(?:\b(?:N|Native)\.(Call|Static|Class|Field|TypeOf|Pair|SetInt|SetFloat|ChildComponent)|(?<![\w.])(Expect))\s*\('
    } else {
        '(?:\b(?:N|Native)\.(Call|Static|Class|Field|TypeOf|Pair|SetInt|SetFloat|ChildComponent)|(?<![\w.])(Add))\s*\('
    }
    foreach ($match in [regex]::Matches($code,$pattern)) {
        $op = $match.Groups[1].Value
        if (!$op) { $op = $match.Groups[2].Value }
        $params = @(Read-Arguments $code ($match.Index+$match.Length))
        if ($params[0] -cmatch '^(P|string)\s') { continue } # helper declaration
        $where = '{0}:{1}' -f $file,($code.Substring(0,$match.Index) -split '\n').Length
        $first = $params[0]
        $name = $params[1]
        $kind = 'method'
        $argc = $params.Count-2
        $targets = $null
        if ($op -in 'Class','TypeOf','Add','ChildComponent','Expect') {
            $kind = 'class'
            $which = if ($op -in 'Class','TypeOf') { $first } else { $name }
            if ($op -eq 'Expect') { $which = $which -replace '\[\]"$','"' }
            $name = ''
            $argc = 0
            if ($which -cmatch '^"([\w.]+)"$') { $targets = $Matches[1] }
            elseif (($file -eq 'Native.cs' -and $which -in 'name','klass') -or
                    ($file -eq 'Menu.cs' -and $which -eq 'type')) {
                $forwarded.Add("$where $op($which)")
                continue
            }
        } elseif ($op -eq 'Static') {
            $kind = 'static method'
            if ($first -cmatch '^"([\w.]+)"$') { $targets = $Matches[1] }
        } elseif ($file -eq 'Native.cs' -and $op -eq 'Call' -and ($name -ceq 'name' -or ($first -eq 'value' -and $name -eq '".ctor"'))) {
            $forwarded.Add("$where Call($first,name,...)")
            continue
        } else {
            if ($op -eq 'Field') { $kind = 'field' }
            if ($op -in 'SetInt','SetFloat','Pair') { $argc = 1 }
            $targets = $receiver[$first]
            if ($file -eq 'MapCatalog.cs') { $targets = $catalogReceiver[$first] }
            if ($file -eq 'MenuLayout.cs' -and $first -eq 'obj.Value') { $targets = $go }
            # Only the toggle loop performs SetIsOnWithoutNotify. The general
            # interactability loop includes both toggles and text fields.
            if ($file -eq 'Menu.cs' -and $first -eq 'c.Value' -and $name -ceq '"SetIsOnWithoutNotify"') {
                $targets = $toggle
            }
            if ($first -eq 'obj' -and $name -eq '".ctor"') { $targets = $go }
            if ($first -eq 'obj' -and $name -eq '"set_color"') { $targets = @($label,'UnityEngine.UI.Image') }
        }
        if (!$targets -or ($kind -ne 'class' -and $name -cnotmatch '^"[\w.]+"$')) {
            [pscustomobject]@{ Location=$where; Status='Unmapped'; Call=$op; Receiver=$first; Member=$name }
            continue
        }
        $name = $name.Trim('"')
        foreach ($target in $targets) {
            $key = (Get-AssemblyName $target) + ':' + $target
            if ($file -in 'Native.cs','MapCatalog.cs' -and $op -in 'Call','Expect' -and $target.StartsWith('System.')) {
                $key = 'mscorlib:' + $target
            }
            $result = $contract.Resolve($key,$kind,$name,$argc)
            [pscustomobject]@{
                Location=$where; Status=$result[0]; Call=$kind; Receiver=$key; Member=$name
                ArgCount=if ($kind -like '*method') { $argc } else { $null }
                Owner=$result[1]; TypeHint=$result[2]; Parameters=$result[3]
            }
        }
    }
}
$world = Get-Content -LiteralPath (Join-Path $source 'WorldBindings.cs') -Raw -Encoding UTF8
foreach ($match in [regex]::Matches($world,'(Describe|Inspect)\(report,"([\w.]+)",([^;]+)\);')) {
    $typeName=$match.Groups[2].Value
    $key=(Get-AssemblyName $typeName)+':'+$typeName
    $argsList=$match.Groups[3].Value.Split(',')
    $kind='field'; $argc=0
    if ($match.Groups[1].Value -eq 'Inspect') {
        $kind=if($typeName -eq 'Utility.SaveSerialization.SaveFileCodec'){'static method'}else{'method'}
        $argc=[int]$argsList[1]
        $argsList=@($argsList[0])
    }
    foreach ($part in $argsList) {
        $member=$part.Trim('"')
        $result=$contract.Resolve($key,$kind,$member,$argc)
        $checks+=[pscustomobject]@{
            Location='WorldBindings.cs'; Status=$result[0]; Call=$kind; Receiver=$key; Member=$member
            ArgCount=$argc; Owner=$result[1]; TypeHint=$result[2]; Parameters=$result[3]
        }
    }
}
$bad = @($checks | Where-Object Status -ne Match)
$unresolved = @($checks | Where-Object { $_.TypeHint -like '#*' -or $_.Parameters -match '#\d+' })
$counts = [ordered]@{}
foreach ($kind in 'class','field','static method','method') {
    $counts[$kind] = @($checks | Where-Object Call -eq $kind).Count
    if (!$counts[$kind]) { throw "No $kind checks found, verify source scan" }
}
[ordered]@{
    SourceSHA256=$files
    MetadataSHA256=(Get-FileHash -LiteralPath $metadata).Hash
    MetadataVersion=112
    Counts=$counts
    Unconfirmed=$bad.Count
    UnresolvedTypeHintSites=$unresolved.Count
    Scope=@(
        'Literal calls in Native.cs, Entry.cs, Menu.cs, MenuLayout.cs, MenuPerks.cs, WorldBindings.cs and MapCatalog.cs. Dynamic wrappers are listed separately and checked at literal call sites.'
        'Expect() confirms element classes only. Runtime checks still need to validate array and attributed field types.'
        'IntPtr receiver types are expected classes, not proof of actual values. #number is a remaining unresolved native type index after the v112 static data check.'
        'No validation of ABI, offsets, field types, runtime initialization, UI behavior, threading or playability.'
    )
    ForwardingHelpers=$forwarded
    Checks=$checks
} | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $out 'members.json') -Encoding UTF8
Write-Output ("Metadata v112: {0}/{1} matches, {2} dynamic wrapper sites" -f ($checks.Count-$bad.Count),$checks.Count,$forwarded.Count)
Write-Output ("Type hints unresolved at {0} sites. See members.json for #indices." -f $unresolved.Count)
if ($bad.Count) {
    $bad | Format-Table Location, Status, Call, Receiver, Member, ArgCount -AutoSize
    throw "Unconfirmed metadata references. See $out\members.json"
}

# Regression probes for the observed Unity 6000.7 / DNO 1.0.223 metadata.
if ($Test) {
    $lines = @("PowerShell " + $PSVersionTable.PSVersion.ToString())
    if (!$exports.ContainsKey('il2cpp_domain_get') -or $exports.ContainsKey('IL2CPP_DOMAIN_GET')) { throw 'Export comparison is not case-sensitive' }
    $lines+='PASS case-sensitive export dictionary'
    try { $null = Read-GameExports $native; throw 'non-PE accepted' }
    catch { if ($_.Exception.Message -eq 'non-PE accepted') { throw } }
    $lines+='PASS non-PE input rejected'
    $unity='UnityEngine.CoreModule:UnityEngine.Object'
    foreach ($sample in @(
        @($unity,'method','FindObjectOfType',1,'WrongCallKind'),
        @($unity,'static method','FindObjectOfType',4,'MissingMember'),
        @($unity,'static method','FindObjectsByType',2,'Ambiguous'),
        @($unity,'static method','findObjectOfType',1,'MissingMember'),
        @('DNO.Main:UnityEngine.Object','class','',0,'MissingType'),
        @('DNO.Main:UI.MainMenuScripts.MainMenu','field','optionsButtonTypo',0,'MissingMember'),
        @('UnityEngine.CoreModule:UnityEngine.GameObject','method','GetComponent',1,'Match'),
        @('UnityEngine.CoreModule:UnityEngine.RectTransform','method','SetSiblingIndex',1,'Match')
    )) {
        $hit = $contract.Resolve($sample[0],$sample[1],$sample[2],$sample[3])
        if ($hit[0] -ne $sample[4]) { throw "Unexpected lookup result $hit for $sample" }
        $lines += "PASS " + ($sample -join ' ')
    }
    $parsed = @(Read-Arguments 'N.Call(menu,"A"),"B",(P)(&value),N.StringValue("x,y"))' 0)
    if ($parsed.Count -ne 4) { throw "Nested argument count " + $parsed.Count }
    $lines+='PASS nested argument and comma parsing'
    $lines | Set-Content -LiteralPath (Join-Path $out 'checks.txt') -Encoding UTF8
    Write-Output ("Offline regression checks: " + ($lines.Count - 1))
}
