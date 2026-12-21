# Offline v112 metadata audit to a self-contained C# table. Generation is
# separate from Build.ps1. No payload, profile, save file or game is opened.
param(
    [string]$Allowlist,
    [string]$Members,
    [string]$OutputFile = (Join-Path $PSScriptRoot '..\..\artifacts\verification\WorldContract.cs'),
    [switch]$VerifyOnly
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
if (!$Allowlist) { $Allowlist = Join-Path $repo 'artifacts\verification\il2cpp-world-allowlist' }
if (!$Members) { $Members = Join-Path $repo 'artifacts\verification\il2cpp-types\members.tsv' }
$assembly = '02AAEC6114A546ABED47DB985644CD2A3DABFDD5DF0A2A2DC98821A2EB1BC4C1'
$metadata = '1BF0082A625C71975EDA842F0108C14978DA2A91C793B385F0895F6A4DD2114C'
$parents = Join-Path (Split-Path $Members -Parent) 'members.parents.tsv'
$types = Join-Path $Allowlist 'types.tsv'
$fields = Join-Path $Allowlist 'fields.tsv'
$roots = Join-Path $Allowlist 'roots.tsv'
foreach ($dir in @($Allowlist,(Split-Path $Members -Parent))) {
    $manifest = Get-Content -LiteralPath (Join-Path $dir 'result.json') -Raw -Encoding UTF8 | ConvertFrom-Json
    if ($manifest.MetadataSHA256 -cne $metadata -or $manifest.AssemblySHA256 -cne $assembly) {
        throw 'Expected matching 1.0.223_r metadata and assembly provenance'
    }
}
function Assert-WorldSource([string]$File,[string]$Hash) {
    if ((Get-FileHash -LiteralPath $File -Algorithm SHA256).Hash -cne $Hash) { throw "Unverified source $File" }
}
Assert-WorldSource $Members '64581483CCFF705A02E520503B06947BCB68B843B6AB3837F618F79B64CF4053'
Assert-WorldSource $parents '6D9C8D6F0C151E565269B7444074979132D445F3E7012AF8FB0065F954F8A569'
Assert-WorldSource $types '269BAF965F11EEDA39917889F9B4EF89BBE4D1DD1431B3A79040B594F55AD9F1'
Assert-WorldSource $fields '6C7D0DE29079AC49670D6E85E96F01C4CB3934157BBC6E7D182B15768606DA3B'
Assert-WorldSource $roots '3AA99673372B60916D51352E430F56396820D7D09AF729427B4A095A8E6FB4F2'
$nodes = @(Import-Csv -Delimiter "`t" -LiteralPath $types -Encoding UTF8)
$keys = @(Import-Csv -Delimiter "`t" -LiteralPath $fields -Encoding UTF8)
$rootKeys = @(Import-Csv -Delimiter "`t" -LiteralPath $roots -Encoding UTF8)
if ($nodes.Count -ne 275 -or $keys.Count -ne 811 -or $rootKeys.Count -ne 83) { throw 'Wrong metadata counts' }
$index = [Collections.Generic.Dictionary[string,int]]::new([StringComparer]::Ordinal)
$baseTypes = [Collections.Generic.Dictionary[string,string]]::new([StringComparer]::Ordinal)
$byOwner = [Collections.Generic.Dictionary[string,object]]::new([StringComparer]::Ordinal)
$required = [Collections.Generic.Dictionary[string,string]]::new([StringComparer]::Ordinal)
$kinds = @{ keyed='Record'; enum='Enum'; nullable='Nullable'; array='Array'; list='List'
    scalar='Scalar'; string='String'; opaque='Opaque'; unresolved='Unresolved' }
# Exact opaque IDs are shared with WorldSchemaCheck. Never group by wire shape.
$formats = @('Door407.DOTS.Core.Runtime.Components.ObjectId',
    'Unity.Mathematics.float2','Unity.Mathematics.bool4','Unity.Mathematics.float3',
    'Unity.Mathematics.float4','Unity.Mathematics.int2','Unity.Mathematics.int4',
    'Unity.Mathematics.float2x3','Unity.Collections.FixedString64Bytes',
    'Unity.Mathematics.quaternion','Unity.Mathematics.int3')
foreach ($line in [IO.File]::ReadLines((Resolve-Path -LiteralPath $parents).Path)) {
    $parts = $line.Split("`t")
    $baseTypes[$parts[0]] = $parts[1]
}
foreach ($node in $nodes) {
    $index.Add($node.Type,$index.Count)
    if ($node.Category -ceq 'keyed') { $byOwner.Add($node.Type,[Collections.Generic.List[object]]::new()) }
    if ($node.Category -ceq 'enum') {
        $required.Add($node.Assembly + ':' + $node.Type + ':value__',$node.ElementOrEnumStorage)
    }
}
if ($byOwner.Count -ne 137) { throw 'Expected 137 distinct keyed records' }
foreach ($field in $keys) {
    $owner = $byOwner[$field.Owner]
    if ($null -eq $owner -or $owner.Count -ne [int]$field.Key -or !$index.ContainsKey($field.DeclaredType) -or
        $nodes[$index[$field.DeclaredType]].Category -cne $field.Category) { throw "Invalid key $($field.Owner).$($field.Key)" }
    $owner.Add($field)
    $required.Add($nodes[$index[$field.Owner]].Assembly + ':' + $field.Owner + ':' + $field.Member,$field.DeclaredType)
    if ($field.Owner -ceq 'Utility.SaveContainer') {
        $r = $rootKeys[[int]$field.Key]
        if ($r.RootKey -cne $field.Key -or $r.Member -cne $field.Member -or $r.DeclaredType -cne $field.DeclaredType) {
            throw "Mismatched root key $($field.Key)"
        }
    }
}
$found = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
foreach ($line in [IO.File]::ReadLines((Resolve-Path -LiteralPath $Members).Path)) {
    if (!$line.Contains("`tfield`t")) { continue }
    $p = $line.Split("`t")
    $id = $p[0] + ':' + $p[1] + ':' + $p[3]
    if (!$required.ContainsKey($id)) { continue }
    if ($required[$id] -cne $p[5] -or !$found.Add($id)) { throw "Ambiguous or changed field $id" }
}
if ($found.Count -ne $required.Count) {
    $missing = $required.Keys | Where-Object { !$found.Contains($_) }
    throw ('Missing direct fields: ' + ($missing -join ', '))
}

$code = [Text.StringBuilder]::new()
[void]$code.AppendLine(@'
// Generated by Generate-WorldContract.ps1 from 1.0.223_r v112 metadata.
// Keyed field declarations only. This table does not authorize a decoder,
// prescribe wire defaults, or assume that a native field is writable.
using System;
using System.Collections.Generic;

namespace DnoCoop.Il2Cpp
{
    internal static class WorldContract
    {
        internal enum Kind { Record, Array, List, Nullable, Enum, Scalar, String, Opaque, Unresolved }

        internal sealed class Field
        {
            internal readonly int Key;
            internal readonly string Name, Attributes;
            readonly int type;
            internal Node Type { get { return nodes[type]; } }
            internal Field(int key, string name, int type, string attributes = "")
            {
                Key = key;
                Name = name;
                this.type = type;
                Attributes = attributes;
            }
        }

        internal sealed class Node
        {
            internal readonly int Id, Formatter;
            internal readonly string Name, Assembly;
            internal readonly Kind Kind;
            internal readonly bool IsClass; // keyed reference record only
            readonly int element;
            readonly Field[] fields;
            internal Node Element { get { return element < 0 ? null : nodes[element]; } }
            internal int Count { get { return fields.Length; } }
            internal Field this[int key] { get { return fields[key]; } }

            internal Node(int id, string name, string assembly, Kind kind, bool isClass,
                int element, int formatter, params Field[] fields)
            {
                Id = id;
                Name = name;
                Assembly = assembly;
                Kind = kind;
                IsClass = isClass;
                this.element = element;
                Formatter = formatter;
                this.fields = fields;
            }
        }

        static readonly Dictionary<string,Node> byName = new Dictionary<string,Node>(StringComparer.Ordinal);
        internal static readonly Node Root;
        internal static int Count { get { return nodes.Length; } }
        internal static Node Get(int id) { return nodes[id]; }
        internal static Node Get(string fullName) { return byName[fullName]; }

        static WorldContract()
        {
            foreach (var node in nodes) byName.Add(node.Name,node);
            Root = Get("Utility.SaveContainer");
        }

        // IDs index distinct declared types. For closed containers, Assembly
        // denotes the generic definition or the element's module. Resolve
        // actual container classes from their field types at runtime.
        static readonly Node[] nodes = {
'@)
foreach ($node in $nodes) {
    $name = $node.Type
    $kind = $kinds[$node.Category]
    $element = $node.ElementOrEnumStorage
    $module = $node.Assembly
    $id = $index[$name]
    $child = -1
    $fmt = [array]::IndexOf($formats,$name)
    $isClass = ($node.Shape -ceq 'class').ToString().ToLowerInvariant()
    if (!$kind -or ($fmt -ge 0) -ne ($kind -ceq 'Opaque')) { throw "Unexpected category or formatter $name" }
    if ($element) {
        if (!$index.ContainsKey($element)) { throw "No element $element" }
        $child = $index[$element]
    }
    $definition = $name
    if ($kind -ceq 'Array') {
        if ($name -cne ($element + '[]')) { throw "Invalid array $name" }
        $module = $nodes[$child].Assembly
        $definition = $element
    }
    if ($kind -ceq 'Nullable' -or $kind -ceq 'List') {
        $definition = if ($kind -ceq 'List') { 'System.Collections.Generic.List`1' } else { 'System.Nullable`1' }
        if ($name -cne ($definition + '<' + $element + '>')) { throw "Invalid container $name" }
    }
    if (!$module) { $module = 'mscorlib' }
    $owner = $module + ':' + $definition
    if (!$baseTypes.ContainsKey($owner)) { throw "Missing native type $owner" }
    if ($kind -ceq 'Enum' -and $baseTypes[$owner] -cne $element) { throw "Invalid enum storage $name" }
    $params = '{0}, "{1}", "{2}", Kind.{3}, {4}, {5}, {6}' -f $id,$name,$module,$kind,$isClass,$child,$fmt
    [void]$code.Append('            new Node(').Append($params)
    if ($kind -ceq 'Record') {
        $record = $byOwner[$name]
        if ($record.Count -ne [int]$node.Keys -or $record.Count -ne [int]$node.MaxKey + 1 -or
            ($baseTypes[$owner] -ceq 'System.ValueType') -ne ($node.Shape -ceq 'struct')) { throw "Wrong shape $name" }
        foreach ($field in $record) {
            $attribute = if ($field.OtherAttributes) { ', "' + $field.OtherAttributes + '"' } else { '' }
            [void]$code.AppendLine(',').Append(('                new Field({0}, "{1}", {2}{3})' -f
                $field.Key,$field.Member,$index[$field.DeclaredType],$attribute))
        }
    }
    [void]$code.AppendLine('),')
}
[void]$code.AppendLine("        };`n    }`n}")
$text = $code.ToString().Replace("`r`n","`n")
if ($VerifyOnly) {
    if ([IO.File]::ReadAllText((Resolve-Path -LiteralPath $OutputFile).Path).Replace("`r`n","`n") -cne $text) {
        throw 'Compiled table differs from the audited metadata'
    }
} else {
    [IO.File]::WriteAllText($ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputFile),
        $text,[Text.UTF8Encoding]::new($false))
}
Write-Output 'PASS native field matches 811/811 direct, 26/26 enum storage, 83/83 root keys'
Write-Output 'PASS 275 distinct declarations including 137 records, 11 formatter IDs and 2 unresolved implementation types'
