# Installer schema 1. The current manifest is desired state; old binary versions
# are deliberately NOT inputs to deployment. No desktop or firewall operations.
$ErrorActionPreference = 'Stop'
$script:OwnedRoots = @('BepInEx\plugins\DnoCoop','BepInEx\patchers\DnoCoop','BepInEx\DnoCoopSupport')
function DnoHash([string]$Path) { if (Test-Path -LiteralPath $Path -PathType Leaf) { return (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash }; return $null }
function DnoPath([string]$Root,[string]$Relative) {
    if (!$Relative -or [IO.Path]::IsPathRooted($Relative) -or $Relative -match '(^|[\\/])\.\.([\\/]|$)|:') { throw "Unsafe relative path: $Relative" }
    $prefix=[IO.Path]::GetFullPath($Root).TrimEnd('\')+'\'
    $full=[IO.Path]::GetFullPath((Join-Path $Root $Relative))
    if (!$full.StartsWith($prefix,[StringComparison]::OrdinalIgnoreCase)) { throw 'Path escapes its root' }
    DnoNoLinks $full
    return $full
}
function DnoNoLinks([string]$Path) {
    $p=[IO.Path]::GetFullPath($Path)
    while ($p) {
        if (Test-Path -LiteralPath $p) { if ((Get-Item -LiteralPath $p -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Linked install path is unsupported: $p" } }
        $parent=Split-Path $p -Parent; if ($parent -eq $p) { break }; $p=$parent
    }
}
function DnoFiles([string]$Root) {
    if (!(Test-Path -LiteralPath $Root)) { return }
    DnoNoLinks $Root
    foreach ($f in Get-ChildItem -LiteralPath $Root -Force) {
        if ($f.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw ('Linked directory entry: '+$f.FullName) }
        if ($f.PSIsContainer) { DnoFiles $f.FullName } else { $f }
    }
}
function DnoJson($Value) { return ($Value | ConvertTo-Json -Depth 15) }
function DnoWrite([string]$Path,[byte[]]$Bytes) {
    DnoNoLinks $Path
    New-Item -ItemType Directory -Path (Split-Path $Path -Parent) -Force | Out-Null
    # A suffix on a long runtime DLL can exceed MAX_PATH in the backup tree.
    # A unique sibling still permits replacement on the same volume.
    $pending=Join-Path (Split-Path $Path -Parent) ([guid]::NewGuid().ToString('N')+'.pending')
    [IO.File]::WriteAllBytes($pending,$Bytes)
    try { if (Test-Path -LiteralPath $Path) { [IO.File]::Replace($pending,$Path,[NullString]::Value) } else { [IO.File]::Move($pending,$Path) } }
    finally { if (Test-Path -LiteralPath $pending) { Remove-Item -LiteralPath $pending } }
}
function DnoSave($Value,[string]$Path) { DnoWrite $Path ([Text.Encoding]::UTF8.GetBytes((DnoJson $Value))) }
function DnoByteHash([byte[]]$Bytes) { $sha=[Security.Cryptography.SHA256]::Create(); try { return [BitConverter]::ToString($sha.ComputeHash($Bytes)).Replace('-','') } finally { $sha.Dispose() } }
function DnoReadJson([string]$Path) { if (Test-Path -LiteralPath $Path -PathType Leaf) { try { return (Get-Content -LiteralPath $Path -Raw -Encoding UTF8 | ConvertFrom-Json) } catch { return $null } }; return $null }
function DnoClosed([string]$Game) {
    foreach ($p in @(Get-Process -Name 'Diplomacy is Not an Option' -ErrorAction SilentlyContinue)) { if (!$p.Path -or $p.Path -ieq (Join-Path $Game 'Diplomacy is Not an Option.exe')) { throw '请先完全退出游戏；安装器不会替你关闭游戏。' } }
}
function DnoLocations([string]$GameRoot,[string]$DataRoot) {
    $game=(Resolve-Path -LiteralPath $GameRoot).Path.TrimEnd('\'); DnoNoLinks $game; DnoClosed $game
    if (!(Test-Path -LiteralPath (Join-Path $game 'Diplomacy is Not an Option.exe') -PathType Leaf)) { throw '不是游戏目录。' }
    $steam=DnoPath $game 'DnoCoop.Steam.ini'
    if (Test-Path -LiteralPath $steam) {
        $lines=@(Get-Content -LiteralPath $steam -Encoding UTF8 | Where-Object { $_ -match '^\s*DataRoot\s*=' })
        if ($lines.Count -ne 1) { throw '旧 DnoCoop.Steam.ini 的数据目录无法确定；请修正 DataRoot 后重试，未覆盖存档。' }
        $previous=$lines[0].Substring($lines[0].IndexOf('=')+1).Trim()
        if ($DataRoot -and [IO.Path]::GetFullPath($DataRoot).TrimEnd('\') -ine [IO.Path]::GetFullPath($previous).TrimEnd('\')) { throw '升级必须保留旧 DataRoot；迁移存档需单独处理。' }
        $DataRoot=$previous
    }
    if (!$DataRoot) { $DataRoot=Join-Path ([IO.Path]::GetPathRoot($game)) 'DNO-Coop\player-data' }
    if (![IO.Path]::IsPathRooted($DataRoot)) { throw 'DataRoot must be absolute' }
    $data=[IO.Path]::GetFullPath($DataRoot).TrimEnd('\')
    if ($data -eq [IO.Path]::GetPathRoot($data).TrimEnd('\') -or $data -ieq $game -or $data.StartsWith($game+'\',[StringComparison]::OrdinalIgnoreCase)) { throw 'DataRoot must be outside the game directory' }
    DnoNoLinks $data
    return @{Game=$game;Data=$data}
}
function DnoRoom([string]$Path) {
    $lines=New-Object 'System.Collections.Generic.List[string]'
    if (Test-Path -LiteralPath $Path) { foreach ($line in [IO.File]::ReadAllLines($Path)) { $lines.Add($line) } }
    $start=-1;$end=$lines.Count;$keys=@{}
    for ($i=0;$i -lt $lines.Count;$i++) {
        $line=$lines[$i].Trim()
        if ($line -match '^\[') { if ($start -ge 0) { $end=$i;break }; if ($line -ieq '[Room]') { $start=$i } }
        elseif ($start -ge 0 -and $line -match '^([^#;=]+)=') { $keys[$matches[1].Trim().ToLowerInvariant()]=$true }
    }
    $missing=@(); if (!$keys.ContainsKey('maxplayers')) { $missing+='MaxPlayers = 6' }; if (!$keys.ContainsKey('requirejoincode')) { $missing+='RequireJoinCode = false' }
    if (!$missing.Count) { return [IO.File]::ReadAllBytes($Path) }
    if ($start -lt 0) { $lines.Add('[Room]'); $end=$lines.Count }
    foreach ($line in $missing) { $lines.Insert($end,$line);$end++ }
    return [Text.Encoding]::UTF8.GetBytes(($lines -join "`r`n")+"`r`n")
}
function DnoAdd($Plan,[string]$Domain,[string]$Root,[string]$Relative,[byte[]]$Bytes,[bool]$PreserveOnRollback=$false) {
    $path=DnoPath $Root $Relative
    if (Test-Path -LiteralPath $path -PathType Container) { throw "File target is a directory: $path" }
    $before=DnoHash $path; $after=if ($null -ne $Bytes) { DnoByteHash $Bytes } else { $null }
    if ($before -eq $after) { return }
    $Plan.Add([pscustomobject]@{Domain=$Domain;Path=$Relative;Before=$before;After=$after;Bytes=$Bytes;PreserveOnRollback=$PreserveOnRollback})
}
function DnoRestore($Journal,[string]$Transaction,[switch]$Manual,[switch]$ValidateOnly) {
    # Validate ALL backups and current states before restoration. Only journal-owned
    # files can be touched; configuration edited since install survives manual rollback.
    $actions=New-Object 'System.Collections.Generic.List[object]'
    foreach ($item in $Journal.Changes) {
        $root=if ($item.Domain -eq 'Game') { $Journal.GameRoot } elseif ($item.Domain -eq 'Data') { $Journal.DataRoot } else { throw 'Invalid journal domain' }
        $target=DnoPath $root $item.Path; $actual=DnoHash $target
        if ($Manual -and $item.PreserveOnRollback) { continue }
        if ($actual -ne $item.After -and $actual -ne $item.Before) { throw "File changed outside transaction; retained: $target" }
        $saved=DnoPath $Transaction ('before\'+$item.Domain+'\'+$item.Path)
        if ($item.Before -and (DnoHash $saved) -ne $item.Before) { throw 'Rollback backup damaged' }
        $actions.Add(@{Target=$target;Backup=$saved;Item=$item})
    }
    if ($ValidateOnly) { return }
    for ($i=$actions.Count-1;$i -ge 0;$i--) {
        $a=$actions[$i]
        if ($a.Item.Before) { DnoWrite $a.Target ([IO.File]::ReadAllBytes($a.Backup)) }
        elseif (Test-Path -LiteralPath $a.Target) { Remove-Item -LiteralPath $a.Target }
    }
    $Journal.Status='RolledBack';DnoSave $Journal (Join-Path $Transaction 'journal.json')
}
function DnoRecover([string]$Game,[string]$Data) {
    $active=DnoPath $Data 'installation\unified\active.json'
    if (!(Test-Path -LiteralPath $active)) { return }
    $pending=DnoReadJson $active
    if (!$pending -or $pending.Transaction -notmatch '^[a-f0-9]{32}$') { throw 'Invalid pending transaction; preserve installation/unified for diagnosis' }
    $tx=DnoPath $Data ('installation\unified\'+$pending.Transaction)
    $journal=DnoReadJson (Join-Path $tx 'journal.json')
    if (!$journal -or $journal.GameRoot -ine $Game -or $journal.DataRoot -ine $Data) { throw 'Pending transaction belongs to another installation' }
    if ($journal.Status -notin @('Committed','RolledBack')) { DnoRestore $journal $tx -Manual:($journal.Status -eq 'RollingBack') }
    Remove-Item -LiteralPath $active
}
function Invoke-DnoRollbackCore([string]$GameRoot,[string]$DataRoot='') {
    $loc=DnoLocations $GameRoot $DataRoot;DnoRecover $loc.Game $loc.Data
    $state=DnoReadJson (DnoPath $loc.Data 'installation\unified\current.json')
    if (!$state -or $state.RollbackTransaction -notmatch '^[a-f0-9]{32}$') { throw '没有统一安装器的可用回退记录。' }
    $tx=DnoPath $loc.Data ('installation\unified\'+$state.RollbackTransaction)
    $journal=DnoReadJson (Join-Path $tx 'journal.json')
    if (!$journal -or $journal.Status -ne 'Committed' -or $journal.GameRoot -ine $loc.Game -or $journal.DataRoot -ine $loc.Data) { throw 'Invalid rollback transaction' }
    DnoRestore $journal $tx -Manual -ValidateOnly
    $journal.Status='RollingBack';DnoSave $journal (Join-Path $tx 'journal.json')
    $active=DnoPath $loc.Data 'installation\unified\active.json'
    DnoSave @{Transaction=$state.RollbackTransaction} $active
    DnoRestore $journal $tx -Manual
    Remove-Item -LiteralPath $active
    [pscustomobject]@{Status='RolledBack';GameRoot=$loc.Game;DataRoot=$loc.Data;Backup=$tx}
}
function DnoRuntime([string]$Game) {
    # Select the runtime from the game layout, even if a Steam update left Managed files behind.
    $assembly=Test-Path -LiteralPath (DnoPath $Game 'GameAssembly.dll') -PathType Leaf
    $metadata=Test-Path -LiteralPath (DnoPath $Game 'Diplomacy is Not an Option_Data\il2cpp_data\Metadata\global-metadata.dat') -PathType Leaf
    if ($assembly -and $metadata) { return 'IL2CPP' }
    if ($assembly -or $metadata) { throw '游戏的 IL2CPP 文件不完整。请等待游戏更新完成后重试。' }
    return 'Mono'
}
function DnoValidateEntry($Entry) {
    # Reject aliases before deduplication. DnoPath also checks containment and links.
    if ($Entry.Path -isnot [string] -or $Entry.Source -isnot [string] -or $Entry.SHA256 -isnot [string] -or
        $Entry.SHA256 -notmatch '^[0-9a-f]{64}$' -or $Entry.Path -match '[<>:"/|?*\x00-\x1F]|^\\|\\\\|[. ](?:\\|$)|\\$') {
        throw 'Invalid manifest entry'
    }
}
function DnoCheckIl2CppConfig([string]$Path) {
    $expected=@{
        'General.enabled'='true'
        'General.target_assembly'='BepInEx\DnoCoopSupport\Il2Cpp\DnoCoop.Il2Cpp.dll'
        'Il2Cpp.coreclr_path'='BepInEx\DnoCoopSupport\Il2Cpp\dotnet\coreclr.dll'
        'Il2Cpp.corlib_dir'='BepInEx\DnoCoopSupport\Il2Cpp\dotnet'
    }
    $found=@{};$section=''
    foreach ($line in [IO.File]::ReadAllLines($Path)) {
        if ($line -match '^\s*\[([^\]]+)\]\s*$') { $section=$matches[1];continue }
        if ($line -notmatch '^\s*([a-z_]+)\s*=\s*(.*?)\s*$') { continue }
        $key=$section+'.'+$matches[1]
        if (!$expected.ContainsKey($key)) { continue }
        if ($found.ContainsKey($key) -or $matches[2] -ine $expected[$key]) { throw ('Invalid IL2CPP loader setting: '+$key) }
        $found[$key]=$true
    }
    if ($found.Count -ne $expected.Count) { throw 'Incomplete IL2CPP loader configuration' }
}
function Invoke-DnoInstallCore([string]$PackageRoot,[string]$GameRoot,[string]$DataRoot='', [int]$FaultAfter=0) {
    $package=(Resolve-Path -LiteralPath $PackageRoot).Path.TrimEnd('\');DnoNoLinks $package
    $manifestPath=DnoPath $package 'manifest.json';$manifest=DnoReadJson $manifestPath
    if (!$manifest -or $manifest.Schema -ne 1 -or $manifest.Product -ne 'DNO.Multiplayer' -or $manifest.ConfigSchema -ne 1) { throw 'Unsupported release manifest' }
    $loc=DnoLocations $GameRoot $DataRoot;$game=$loc.Game;$data=$loc.Data
    $runtime=DnoRuntime $game
    $ilRoot='BepInEx\DnoCoopSupport\Il2Cpp\'
    $seen=@{};$payload=@{}
    foreach ($f in $manifest.Files) {
        DnoValidateEntry $f
        if ($f.Policy -notin @('Managed','Shared','Preserve') -or $seen.ContainsKey($f.Path) -or $f.Path.StartsWith($ilRoot,[StringComparison]::OrdinalIgnoreCase)) { throw 'Invalid or repeated manifest entry' }
        $allowed=$false
        foreach ($r in $script:OwnedRoots) { if ($f.Path.StartsWith($r+'\',[StringComparison]::OrdinalIgnoreCase)) { $allowed=$true } }
        if ($f.Policy -eq 'Shared') { $allowed=($f.Path -in @('winhttp.dll','doorstop_config.ini','.doorstop_version') -or $f.Path.StartsWith('BepInEx\core\',[StringComparison]::OrdinalIgnoreCase)) }
        if ($f.Policy -eq 'Preserve') { $allowed=($f.Path -in @('BepInEx\config\BepInEx.cfg','BepInEx\DnoCoopSupport\internet-frpc.toml','BepInEx\DnoCoopSupport\internet-cert.sha256')) }
        if ($f.Path -eq 'DnoCoop-Collect-Logs.cmd' -and $f.Policy -eq 'Managed') { $allowed=$true }
        if (!$allowed) { throw ('Manifest target is outside product ownership: '+$f.Path) }
        $source=DnoPath $package $f.Source
        if ((DnoHash $source) -ne $f.SHA256) { throw ('发行包校验失败，未安装：'+$f.Source) }
        $seen[$f.Path]=$f;$payload[$f.Path]=$source
    }
    foreach ($name in @('Core','Runtime','GameAdapter','Transport','Diagnostics')) { if (!$seen.ContainsKey('BepInEx\plugins\DnoCoop\DnoCoop.'+$name+'.dll')) { throw 'Incomplete mod payload' } }
    foreach ($path in @('BepInEx\patchers\DnoCoop\DnoCoop.Preloader.dll','BepInEx\plugins\DnoCoop\LiteNetLib.dll','winhttp.dll','doorstop_config.ini','BepInEx\core\BepInEx.dll')) { if (!$seen.ContainsKey($path)) { throw 'Incomplete runtime payload' } }
    $selected=$manifest.Files
    if ($runtime -eq 'IL2CPP') {
        # Only the shared Doorstop config may replace a base entry. All other
        # additions must be inside the dedicated IL2CPP program directory.
        $overlay=@{}
        foreach ($f in $manifest.Il2CppFiles) {
            DnoValidateEntry $f
            if ($overlay.ContainsKey($f.Path)) { throw 'Repeated IL2CPP manifest entry' }
            if ($f.Path -ieq 'doorstop_config.ini') {
                if ($f.Policy -ne 'Shared') { throw 'IL2CPP Doorstop config must remain shared' }
            } elseif ($f.Policy -ne 'Managed' -or !$f.Path.StartsWith($ilRoot,[StringComparison]::OrdinalIgnoreCase) -or $seen.ContainsKey($f.Path)) {
                throw ('IL2CPP manifest target is outside product ownership: '+$f.Path)
            }
            $source=DnoPath $package $f.Source
            if ((DnoHash $source) -ne $f.SHA256) { throw ('发行包校验失败，未安装：'+$f.Source) }
            $overlay[$f.Path]=$f;$seen[$f.Path]=$f;$payload[$f.Path]=$source
        }
        foreach ($path in @('doorstop_config.ini',($ilRoot+'DnoCoop.Il2Cpp.dll'),($ilRoot+'dotnet\coreclr.dll'),($ilRoot+'dotnet\System.Private.CoreLib.dll'))) {
            if (!$overlay.ContainsKey($path) -or !(Get-Item -LiteralPath $payload[$path]).Length) { throw ('IL2CPP 完整包缺失必要文件，未安装。'+$path) }
        }
        DnoCheckIl2CppConfig $payload['doorstop_config.ini']
        $selected=@($manifest.Files | Where-Object Path -ne 'doorstop_config.ini') + @($manifest.Il2CppFiles)
    }
    # Game version/fingerprint admission was removed at the user's request (1.0.1).
    DnoRecover $game $data
    $currentPath=DnoPath $data 'installation\unified\current.json';$current=DnoReadJson $currentPath
    $legacy=DnoReadJson (DnoPath $data 'installation\steam-install.json')
    if ($legacy -and ($legacy.GameRoot -ine $game -or $legacy.DataRoot -ine $data)) { throw 'Data directory belongs to another game installation' }
    if ($current -and ($current.GameRoot -ine $game -or $current.DataRoot -ine $data)) { throw 'Unified receipt belongs to another installation' }
    if ($current -and $current.ConfigSchema -gt $manifest.ConfigSchema) { throw 'Cannot downgrade configuration schema; use rollback' }
    $plan=New-Object 'System.Collections.Generic.List[object]'
    $installed=New-Object 'System.Collections.Generic.List[object]'
    foreach ($f in $selected) {
        $target=DnoPath $game $f.Path;$actual=DnoHash $target
        if ($f.Policy -eq 'Shared' -and $actual -and $actual -ne $f.SHA256) {
            $owned=@($current.Files | Where-Object { $_.Path -eq $f.Path -and $_.Policy -eq 'Shared' -and $_.Sha256 -eq $actual })
            if ($owned.Count -ne 1) { throw ('共享加载器文件与本包不兼容，未覆盖其他 mod：'+$f.Path) }
        }
        if ($f.Policy -eq 'Preserve' -and $actual) { $after=$actual }
        else { DnoAdd $plan 'Game' $game $f.Path ([IO.File]::ReadAllBytes($payload[$f.Path])) ($f.Policy -eq 'Preserve'); $after=$f.SHA256 }
        $installed.Add([pscustomobject]@{Path=$f.Path;Sha256=$after;Policy=$f.Policy})
    }
    # Owned program trees are normalized regardless of old mod/patch version.
    foreach ($root in $script:OwnedRoots) {
        foreach ($file in @(DnoFiles (DnoPath $game $root))) {
            $relative=$file.FullName.Substring($game.Length+1)
            if (!$seen.ContainsKey($relative)) { DnoAdd $plan 'Game' $game $relative $null }
        }
    }
    # Also retire renamed copies of this mod outside the canonical directories.
    foreach ($root in @('BepInEx\plugins','BepInEx\patchers')) {
        foreach ($file in @(DnoFiles (DnoPath $game $root))) {
            if ($file.Extension -ine '.dll') { continue }
            $relative=$file.FullName.Substring($game.Length+1)
            if (@($plan | Where-Object { $_.Domain -eq 'Game' -and $_.Path -ieq $relative }).Count -or $seen.ContainsKey($relative)) { continue }
            $name=$null;try { $name=[Reflection.AssemblyName]::GetAssemblyName($file.FullName).Name } catch { }
            if ($name -like 'DnoCoop.*' -or $file.Name -like 'DnoCoop.*.dll') { DnoAdd $plan 'Game' $game $relative $null }
        }
    }
    DnoAdd $plan 'Game' $game 'DnoCoop-Uninstall.cmd' $null
    $room='BepInEx\config\DnoCoop.Room.cfg';$roomBytes=[byte[]](DnoRoom (DnoPath $game $room))
    DnoAdd $plan 'Game' $game $room $roomBytes $true
    $installed.Add([pscustomobject]@{Path=$room;Sha256=(DnoByteHash $roomBytes);Policy='UserConfig'})
    $steam='DnoCoop.Steam.ini';$steamPath=DnoPath $game $steam
    $enabled='true'
    if (Test-Path -LiteralPath $steamPath) { if (@(Get-Content -LiteralPath $steamPath | Where-Object { $_ -match '^\s*Enabled\s*=\s*false\s*$' }).Count) { $enabled='false' } }
    $steamBytes=[Text.Encoding]::UTF8.GetBytes("Format=1`r`nEnabled=$enabled`r`nDataRoot=$data`r`n")
    # Valid existing config is kept byte-for-byte when possible.
    if (Test-Path -LiteralPath $steamPath) { $text=[IO.File]::ReadAllText($steamPath);if ($text -match '(?m)^Format=1\s*$' -and $text -match '(?m)^Enabled=(true|false)\s*$') { $steamBytes=[IO.File]::ReadAllBytes($steamPath) } }
    DnoAdd $plan 'Game' $game $steam $steamBytes
    $installed.Add([pscustomobject]@{Path=$steam;Sha256=(DnoByteHash $steamBytes);Policy='Location'})
    $receiptPath=DnoPath $data 'installation\steam-install.json'
    $receipt=DnoReadJson $receiptPath
    $receiptGood=$receipt -and $receipt.Runtime -eq $runtime -and $receipt.GameRoot -ieq $game -and $receipt.DataRoot -ieq $data -and @($receipt.Files).Count -eq $installed.Count
    if ($receiptGood) { foreach ($f in $installed) { $old=@($receipt.Files | Where-Object Path -eq $f.Path);if ($old.Count -ne 1 -or $old[0].Sha256 -ne $f.Sha256) { $receiptGood=$false;break } } }
    $releaseId=DnoHash $manifestPath
    if (!$plan.Count -and $receiptGood -and $current -and $current.Runtime -eq $runtime -and $current.ReleaseId -eq $releaseId) { return [pscustomobject]@{Status='AlreadyCurrent';Version=$manifest.Version;Runtime=$runtime;GameRoot=$game;DataRoot=$data} }
    $id=[guid]::NewGuid().ToString('N');$tx=DnoPath $data ('installation\unified\'+$id)
    $programChanges=@($plan | Where-Object { !$_.PreserveOnRollback }).Count -gt 0
    $rollback=if (!$programChanges -and $current -and $current.RollbackTransaction) { $current.RollbackTransaction } else { $id }
    if (!$receipt) { $receipt=[pscustomobject]@{} }
    foreach ($kv in @{Format=1;GameRoot=$game;DataRoot=$data;Runtime=$runtime;GameHash=$manifest.GameHash;Files=@($installed.ToArray());Product=$manifest.Product;Version=$manifest.Version;GameAssembliesModified=$false;SteamLaunchOptionsModified=$false}.GetEnumerator()) { $receipt | Add-Member -NotePropertyName $kv.Key -NotePropertyValue $kv.Value -Force }
    DnoAdd $plan 'Data' $data 'installation\steam-install.json' ([Text.Encoding]::UTF8.GetBytes((DnoJson $receipt)))
    $state=[ordered]@{Schema=1;Product=$manifest.Product;Version=$manifest.Version;Runtime=$runtime;ReleaseId=$releaseId;ConfigSchema=1;GameRoot=$game;DataRoot=$data;RollbackTransaction=$rollback;LastTransaction=$id;Files=@($installed.ToArray())}
    DnoAdd $plan 'Data' $data 'installation\unified\current.json' ([Text.Encoding]::UTF8.GetBytes((DnoJson $state)))
    $changes=@($plan | Sort-Object @{Expression={ if ($_.Domain -eq 'Data') { 3 } elseif ($_.Path -eq 'winhttp.dll') { 2 } elseif ($_.Path -eq 'DnoCoop.Steam.ini') { 1 } else { 0 } }})
    New-Item -ItemType Directory -Path $tx -Force | Out-Null
    foreach ($item in $changes) {
        $root=if ($item.Domain -eq 'Game') { $game } else { $data };$target=DnoPath $root $item.Path
        if ((DnoHash $target) -ne $item.Before) { throw 'Installation changed during planning; retry' }
        if ($item.Before) { $backup=DnoPath $tx ('before\'+$item.Domain+'\'+$item.Path);DnoWrite $backup ([IO.File]::ReadAllBytes($target));if ((DnoHash $backup) -ne $item.Before) { throw 'Backup checksum failed' } }
        if ($item.After) { DnoWrite (DnoPath $tx ('after\'+$item.Domain+'\'+$item.Path)) $item.Bytes }
    }
    $journal=[pscustomobject]@{Schema=1;Status='Applying';GameRoot=$game;DataRoot=$data;Version=$manifest.Version;Changes=@($changes | Select-Object Domain,Path,Before,After,PreserveOnRollback)}
    DnoSave $journal (Join-Path $tx 'journal.json');$active=DnoPath $data 'installation\unified\active.json';DnoSave @{Transaction=$id} $active
    try {
        $count=0
        foreach ($item in $changes) {
            $root=if ($item.Domain -eq 'Game') { $game } else { $data };$target=DnoPath $root $item.Path
            if ((DnoHash $target) -ne $item.Before) { throw 'Installation changed before write' }
            if ($item.After) { DnoWrite $target ([IO.File]::ReadAllBytes((DnoPath $tx ('after\'+$item.Domain+'\'+$item.Path)))) }
            elseif (Test-Path -LiteralPath $target) { Remove-Item -LiteralPath $target }
            if ((DnoHash $target) -ne $item.After) { throw ('Post-install checksum mismatch: '+$item.Path) }
            $count++; if ($FaultAfter -gt 0 -and $count -eq $FaultAfter) { throw 'Injected installation failure' }
        }
        foreach ($f in $installed) { if ((DnoHash (DnoPath $game $f.Path)) -ne $f.Sha256) { throw 'Final complete inventory differs' } }
        $journal.Status='Committed';DnoSave $journal (Join-Path $tx 'journal.json');Remove-Item -LiteralPath $active
    } catch {
        $failure=$_;DnoRestore $journal $tx;Remove-Item -LiteralPath $active -ErrorAction SilentlyContinue;throw $failure
    }
    [pscustomobject]@{Status='Installed';Version=$manifest.Version;Runtime=$runtime;GameRoot=$game;DataRoot=$data;Backup=$tx;Files=$installed.Count}
}
function DnoLock([string]$GameRoot,[scriptblock]$Action) {
    $game=(Resolve-Path -LiteralPath $GameRoot).Path.ToUpperInvariant()
    $key=DnoByteHash ([Text.Encoding]::UTF8.GetBytes($game))
    $mutex=New-Object Threading.Mutex($false,('Local\DNO-Multiplayer-Install-'+$key))
    $locked=$false
    try {
        try { $locked=$mutex.WaitOne(0) } catch [Threading.AbandonedMutexException] { $locked=$true }
        if (!$locked) { throw '此游戏已有安装/回退正在进行。' }
        & $Action
    } finally { if ($locked) { $mutex.ReleaseMutex() };$mutex.Dispose() }
}
function Invoke-DnoInstall([string]$PackageRoot,[string]$GameRoot,[string]$DataRoot='', [int]$FaultAfter=0) {
    DnoLock $GameRoot { Invoke-DnoInstallCore $PackageRoot $GameRoot $DataRoot $FaultAfter }
}
function Invoke-DnoRollback([string]$GameRoot,[string]$DataRoot='') {
    DnoLock $GameRoot { Invoke-DnoRollbackCore $GameRoot $DataRoot }
}
