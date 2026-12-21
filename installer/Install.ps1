param([string]$GameRoot='', [string]$DataRoot='', [switch]$Rollback)
$ErrorActionPreference='Stop'
$package=Split-Path $PSScriptRoot -Parent
if (!$GameRoot) {
    $candidates=@()
    $steamRoots=@((Get-ItemProperty -LiteralPath 'HKCU:\Software\Valve\Steam' -ErrorAction SilentlyContinue).SteamPath,(Get-ItemProperty -LiteralPath 'HKLM:\SOFTWARE\WOW6432Node\Valve\Steam' -ErrorAction SilentlyContinue).InstallPath) | Where-Object { $_ }
    foreach ($steam in $steamRoots | Select-Object -Unique) {
        $libraries=@($steam);$vdf=Join-Path $steam 'steamapps\libraryfolders.vdf'
        if (Test-Path -LiteralPath $vdf) { foreach ($m in [regex]::Matches([IO.File]::ReadAllText($vdf),'"path"\s+"([^"]+)"')) { $libraries+=$m.Groups[1].Value.Replace('\\','\') } }
        foreach ($library in $libraries) { $candidates+=Join-Path $library 'steamapps\common\Diplomacy is Not an Option' }
    }
    $found=@($candidates | Select-Object -Unique | Where-Object { Test-Path -LiteralPath (Join-Path $_ 'Diplomacy is Not an Option.exe') })
    if ($found.Count -eq 1) { $GameRoot=$found[0] } else { $GameRoot=(Read-Host '请输入游戏安装目录（包含 Diplomacy is Not an Option.exe）').Trim('"') }
}
. (Join-Path $PSScriptRoot 'Install.Core.ps1')
if ($Rollback) { $result=Invoke-DnoRollback $GameRoot $DataRoot }
else { $result=Invoke-DnoInstall $package $GameRoot $DataRoot }
$result | Format-List
if ($Rollback) { Write-Host '已回退程序，个人配置与存档保留。' }
elseif ($result.Runtime -eq 'IL2CPP') {
    Write-Host 'IL2CPP 测试版已安装。本版可测试 IP 大厅、官方关卡分类、难度、开局加成、无尽设置、开图检查和本机存档列表，尚不能进入合作对局或载入旧档。'
    Write-Host ('启动后请查看日志 ' + (Join-Path $result.DataRoot 'artifacts\il2cpp\entry.log'))
}
else { Write-Host 'Mono 完整 mod 已就绪。之后从 Steam 正常启动，所有玩家使用同一发行包。' }
