# DNO-ARC

《Diplomacy is Not an Option》非官方多人合作模组，原名 DNO Multiplayer。目标是让队友共同管理一座城、指挥同一支军队，由房主统一结算资源、单位和战斗结果。

**新版游戏目前可以联机进大厅、选图和确认设置。还不能在真实游戏里开始合作对局。** 本仓库提供维护源码与测试，GitHub 的源码压缩包不能直接装进游戏。

## 目前能做什么

| 范围 | 进展 |
| --- | --- |
| Windows x64 · 游戏 1.0.223_r · IL2CPP | 多人入口、IP 房间、玩家名单、分类选图、难度、开局加成和无尽规则。实机验证覆盖部分大厅流程。 |
| 新图与战斗 | 两个本机进程可用合成地图验证第 0 帧冻结、地图重建、单位和建筑核对、双方交叉建造和退款、暂停发令及战斗结果同步。目标偏好、普通士兵解散和 J 键标记已有多人离线验证。仍需接通真实游戏世界、原版输入和客机隔离，并完成双机验证。 |
| 旧版 Mono | 保留旧版联机代码供维护和迁移参考。旧版存档、Steam 邀请和互联网中继功能不适用于当前 IL2CPP 预览。 |

已有完整测试包的玩家可参考[大厅操作](docs/PLAYER-GUIDE.md)、[两台电脑如何核对房间状态](docs/IL2CPP.md)和[安装、升级及回退约定](docs/INSTALL-SPEC.md)。

## 不安装游戏也能运行的测试

在 64 位 Windows 上，使用带 .NET Framework 4.x 编译器的 Windows PowerShell 5.1，从仓库根目录运行以下命令。测试使用模拟界面和合成日志，不启动游戏，不读取玩家存档。

```powershell
.\tests\il2cpp\TestMenu.ps1
.\tests\il2cpp\TestUtf8Names.ps1
.\tests\il2cpp\TestLivePerkLog.ps1
```

这三项分别检查菜单交互、原生字段名的 UTF-8 编码和大厅日志判定。结果写入 `artifacts/`。它们无法验证真实游戏画面或跨机战斗。

已具备本地构建依赖时，按[开局交接测试](docs/DEVELOPMENT.md)单独复查开局失败或完整的双进程流程。

## 代码导览

- [新版入口和菜单](src/Il2Cpp)包含游戏接口、房间、地图传输、模拟调度及战斗同步。可从 [Menu.cs](src/Il2Cpp/Menu.cs)、[CoopSession.cs](src/Il2Cpp/CoopSession.cs) 和 [NativeWorldDriver.cs](src/Il2Cpp/NativeWorldDriver.cs) 开始阅读。
- [其余功能目录](src)包含旧版模块与 Mono.Cecil 转换代码。实际参与构建的模块以 [Build.ps1](build/Build.ps1) 为准。
- [测试](tests)覆盖网络、游戏逻辑、多人大厅及安装契约。[安装器](installer)沿用原有产品标识和配置路径，升级时保留玩家数据。

完整构建依赖受版本锁定的上游 p103 程序集、游戏引用、加载器、运行库和本地输入清单。公开仓库不分发这些依赖、游戏资源、反编译资料、私有网络配置或完整安装包。仅克隆此仓库无法执行全量构建与打包。

请在反馈问题时写明游戏与模组版本、房主或客机、操作步骤和预期结果。公开截图或日志片段前，请遮盖昵称、地址、加入码、账号标识与本地路径。
