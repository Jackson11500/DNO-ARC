# 统一安装与更新规范（schema 1）

此规范取代 v1–v6 的历史 DLL 哈希白名单和组件组合测试。产品为 DNO.Multiplayer，发行包版本与网络协议版本独立。所有发行版包含完整 mod、加载器、运行依赖和安装器；首次安装、旧 mod/补丁升级、修复均运行同一个入口。

## 1.2.9 新版游戏的安装选择

1.2.9 更新多人入口的临时地图重建检查及说明，安装目标与 1.2.8 一致。新旧版本的玩家需用相同完整包覆盖升级。配置结构仍为 1，程序按完整清单更新。现有存档原件保留，旧档导入不在迁移范围。

沿用 1.2.0 的安装清单结构、配置、事务和回退约定。新版入口 DLL 和安装结果提示已更新，玩家须同包覆盖升级。

- 仍然只有一个完整 ZIP 和一个安装入口，保留协议 103、ConfigSchema 1、GameVersionCheck=false。运行时选择不使用游戏哈希白名单。GameAssembly.dll 和 `Diplomacy is Not an Option_Data\il2cpp_data\Metadata\global-metadata.dat` 同在时选择 IL2CPP，忽略遗留 Managed 文件。只存在一项时停止，避免更新中途写入。两者都不存在时使用已有 Mono 流程。
- manifest.Files 含 38 个基础项。IL2CPP 目标用 manifest.Il2CppFiles 的 Shared 类型 doorstop_config.ini 替代基础同名项，并在 `BepInEx\DnoCoopSupport\Il2Cpp\` 增加入口及 184 个锁定的 .NET 8.0.28 x64 文件，合计 223 个发行文件。入口和运行库的许可声明在包内。共用 winhttp.dll，不全局安装 .NET。保留的 Mono 程序不会由新版入口激活。
- 安装前核对每项来源、哈希、所有权、入口及两个运行库路径。共享加载器归属冲突时停止。收据记录 Runtime。切换时备份并清退不再归属当前目标的专属文件，事务临时文件使用同目录 GUID.pending。已有禁用开关、存档、Host.ini、个人房间设置和回退规则保持。
- IL2CPP 本版接入主菜单、独立 IP 房间、无尽地图、难度、种子和生命值规则确认。用户已明确无需兼容旧档。旧文件原样保留，无导入或迁移。存档列表仅读本机索引信息。暂不能合作开局。程序回退不会把 Steam 游戏回退到旧运行时。测试使用 `tests/Installer.Contract.ps1` 和 `tests/il2cpp/InstallFull.ps1` 的独立目录，详情见 [新版说明](IL2CPP.md)。

## 不变量

1. 当前 manifest 是程序文件的唯一目标状态。安装结果与原来安装过哪些补丁无关，不以旧 DLL 哈希作为升级资格。每个受管文件按当前 SHA256 校验，缺失补齐、损坏覆盖，写入前完整备份。
2. 专属目录为 BepInEx/plugins/DnoCoop、BepInEx/patchers/DnoCoop、BepInEx/DnoCoopSupport。清理不在当前清单的旧文件，备份在数据目录，不留在插件扫描路径。专属目录之外按程序集名称识别 DnoCoop 的重复 DLL 并归档，其他 mod 保留。
3. BepInEx/core、winhttp.dll、doorstop_config.ini、.doorstop_version 是共享加载器。不存在则安装；相同则复用；不同且被上次统一安装记录准确拥有时允许备份升级；无法识别的其他加载器或用户修改报冲突并在写入前停止。不会把任意其他 mod 的环境强制改成本包环境。
4. DnoCoop.Room.cfg、Connection.ini、Host.ini、BepInEx.cfg、互联网配置和证书、自有 DataRoot、所有存档和日志属于用户数据。已有值保留。Room 中只补缺少的 MaxPlayers=6 和 RequireJoinCode=false，按节插入，不重置个人选择。配置迁移使用 ConfigSchema，不依赖 DLL 版本。未知的更高 schema 拒绝降级，使用回退工具。
5. 旧 steam-install.json 仅用于保留附加元数据与检查数据目录归属，不再将其中的旧 DLL 哈希当升级许可。记录缺失、过期或损坏不妨碍修复已明确归属的 mod；1.0.1 起按用户要求移除游戏版本/哈希准入检查。DataRoot 不明或归属另一游戏时停止，不猜测存档位置。
6. 校验发行包、游戏目录位置、路径和共享文件后制定完整计划；备份校验成功才改动目标。每个文件用同目录临时文件原子替换，最后更新完整 inventory 与安装记录。程序禁用状态 Enabled=false 也保留。
7. 同一游戏的安装与回退通过互斥锁串行化。事务记录位于 DataRoot/installation/unified/<id>。写入失败恢复；进程中断留下 active.json，下次安装自动根据 Before/After 哈希恢复后再安装。手动回退的中断记录保留 RollingBack 意图，继续保留个人配置。遇到第三方同时修改时停止，不盲目恢复。命令行首次安装若使用自定义 -DataRoot 且在创建 Steam.ini 前中断，再次执行须提供同一个 -DataRoot；默认一键安装和已有 Steam.ini 的升级可以自动定位。
8. 无变化的重复安装不创建新备份、不覆盖回退点；仅修正记录或补配置时保留上次程序回退点。手动回退恢复程序与元数据，保留用户配置和存档。回退之前校验所有备份与当前程序，避免用旧备份覆盖新的改动。
9. 不修改游戏原生程序集、不更改 Steam 启动参数、不控制桌面、不自动启动/结束游戏。安装本身不改防火墙、不下载网络依赖。第一次启动时加载器准备内容缓存，可能比后续启动慢。
