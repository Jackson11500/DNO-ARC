# Steam 旧版联机安装器

适用于 Windows x64 上已购买并安装《Diplomacy is Not an Option》的 Steam 玩家。安装器 1.0.0 将游戏切换到 **Build 26811847（Mono）**，自动安装 **DNO-ARC 1.1.17 公开版**。请让所有队友下载同一个 EXE。联机使用局域网或手动 IP，公开版不提供私有中继服务。

## 安装与启动

1. 退出游戏，等 Steam 中的游戏下载和更新完成。游戏库所在盘至少留出 13 GB，建议使用 Windows 10/11 和 .NET Framework 4.8。
2. 在 [GitHub Release](https://github.com/Jackson11500/DNO-ARC/releases/tag/rollback-v1.0.0) 的 Assets 下载 **DNO-ARC-Rollback-1.0.0.exe**，放在桌面或下载目录。双击后第一次安装自动开始。已有工作目录时按窗口提示操作。
3. 首次下载会打开 [SteamRE DepotDownloader 3.4.0](https://github.com/SteamRE/DepotDownloader/releases/tag/DepotDownloader_3.4.0) 窗口。在 Steam 手机应用中登录拥有游戏的账号，扫码，核对授权请求后确认。安装器不要求输入密码。授权、旧版内容能否下载以及下载速度取决于 Steam。中断后可重新运行，工具会校验已有文件。
4. 等待“旧版联机已就绪”，再从 Steam 启动游戏。首次启动会生成内容缓存。房主选择局域网房间，队友可搜索房间或手动输入可达的房主 IP。不要在切换期间启动游戏或更新文件。

安装器内置公开版 Mod 和 Mono 加载器，不包含游戏本体、私有中继服务、私有证书或账号信息。GitHub 自动生成的 Source code 压缩包供开发者阅读。

## 下载失败或不方便扫码

可点击“取消”，如果有扫码窗口也请关闭。点击“改用 Steam 控制台下载”会复制以下命令并打开 Steam 控制台。使用已登录并拥有游戏的账号，粘贴、回车，等待显示 `Depot download complete`。再点“重试”或重新运行安装器。

```text
download_depot 1272320 1272321 4341634184111553815
```

此方式会读取 Steam 库中的 `steamapps\content\app_1272320\depot_1272321`。下载位置与游戏库各需约 13 GB，同一磁盘请留出 26 GB。工具仅复制目标清单内的文件，不删除原缓存。

也可以自行从上述 SteamRE Release 下载 `DepotDownloader-windows-x64.zip`，不解压，放在安装器旁边。安装器仅接受与 [WinGet 记录](https://github.com/microsoft/winget-pkgs/blob/master/manifests/s/SteamRE/DepotDownloader/3.4.0/SteamRE.DepotDownloader.installer.yaml) 一致的 SHA-256。已下载的工具缓存位于 `%LOCALAPPDATA%\DNO-ARC\3.4.0`。

## 恢复与存档

退出游戏，再次运行同一 EXE，点击“恢复原游戏”。两个版本在同一 Steam 库中整目录交换，不改 Steam 清单、启动参数或防火墙。切换失败时会尝试立即复原。如果进程在两次目录改名之间中断，下次运行可恢复备份。

游戏库下的 `steamapps\DNO-ARC-26811847` 用于保管以下内容，请勿在联机版启用时删除。

- `original` 在联机版启用期间保留安装前的原游戏、已有 Mod 与配置。
- `player-data` 保存独立的联机数据。不会导入或重写之前的数据目录。游戏外部存档请自行保留备份。
- `mono` 在恢复原版后保留联机副本，下次启用前会重新核验。`download` 为准备目录。
- Steam 自动更新或验证完整性可能覆盖旧版。建议先恢复再更新。如已覆盖，按提示确认恢复，当前目录将保存在 `changed-…`，之后先在 Steam 验证完整性再启动。

## 构建与检查

维护者需要本地冻结的 1.1.17-fairy-test ZIP 和对应 Mono.Cecil，Windows x64、Python 3.10+ 及 .NET Framework 编译器。构建只读取经过校验的输入，按白名单挑选 Mod 和依赖，移除中继地址和入口，在包内附许可证及 Doorstop 源码。不公开原始 ZIP。Steam 目标来自更新记录，历史清单里的 26646303 是旧编译引用版本。

```powershell
python build\Legacy.py .\outputs\DNO-Multiplayer-1.1.17-fairy-test.zip .\vendor\tools\Mono.Cecil.dll
.\tests\LegacyRollback.ps1 -ToolZip .\artifacts\legacy\DepotDownloader-windows-x64.zip
```

测试使用临时游戏库与模拟游戏文件，实际安装的是公开版 Mod。目标文件清单仅包含相对路径、大小和 Steam 文件摘要。旧版下载、真实游戏启动和双机实战仍需实机确认。
