param([switch]$Draw, [string]$ToolZip)
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
$dir = Join-Path $repo 'artifacts\legacy'
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$test = Join-Path $dir 'TestRollback.exe'
$src = @(Get-ChildItem (Join-Path $repo 'installer\Legacy') -Filter '*.cs' | ForEach-Object { $_.FullName })
& $csc /nologo /warnaserror+ /codepage:65001 /platform:x64 /main:LegacyRollback "/out:$test" /r:System.IO.Compression.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll "/resource:$dir\files.txt,files" "/resource:$dir\mod.zip,mod" "$dir\Payload.cs" @src "$PSScriptRoot\LegacyRollback.cs"
if ($LASTEXITCODE) { throw 'Compilation failed' }
$root = Join-Path $dir ('fixture-' + [guid]::NewGuid().ToString('N').Substring(0, 8))
$params = @($root)
if ($ToolZip) { $params += (Resolve-Path -LiteralPath $ToolZip).Path }
if ($Draw) { $params += 'draw' }
& $test @params
if ($LASTEXITCODE) { throw 'Legacy rollback test failed' }
Write-Host "Fixture: $root"
