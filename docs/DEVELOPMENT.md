# 新图开局交接测试

适用于游戏 1.0.223_r 的 IL2CPP 开发代码。测试使用合成地图、替代的 Unity 回调和游戏组件。无需运行游戏，不读取存档。

## 按改动选择检查

需要 64 位 Windows、.NET Framework 编译器、.NET 8 和项目匹配的本地构建依赖。脚本按 [Il2CppReferences.ps1](../build/Il2CppReferences.ps1) 定位运行库，并从 `artifacts/build/mod` 引用 DnoCoop.Core、DnoCoop.Transport 和 LiteNetLib。公开源码不附带这些二进制文件。

| 在仓库根目录执行 | 检查范围 |
| --- | --- |
| `.\tests\il2cpp\TestCoopSession.ps1 -Handoff` | 只跑调度和建筑交接的失败场景，包括提前绑定、取消、拦截丢失、世界变化、建筑替换、首批数据冲突。 |
| `.\tests\il2cpp\TestCoopSession.ps1 -ProcessPair` | 启动两个本机测试进程，客机通过 UDP 选图并开局，验证冻结、重建、首批城镇、暂停发令、恢复、单次伤害和退出。 |
| `.\tests\il2cpp\TestCoopSession.ps1` | 会话改动跨多个系统时复查多人、城镇、战斗、控制和异常退出，包含上述交接失败场景。双进程另跑。 |

改动地图解析时再跑同目录的 TestWorldSchemaCheck、TestWorldRecordReader 和 TestNativeSaveCodec。改动根回调时再跑 TestRootDispatch、TestHostFrameGate 和 TestReplicaFrameGate。输出的 Checks passed 累计断言次数，包括按字段、截断点和玩家循环的检查。比较行为时以具体场景和两端记录为准。

## 诊断顺序

1. 按 epoch、revision 和 pair 对照两端。注册、绑定和解除应各发生一次，查看角色、tick 和 elapsedMs。Unity 可以延后发布 PlayerLoop，取消时需等受控回调出现并核对移除完成。无法证明原世界身份时保留保护。
2. 房主提交新图当帧就检查生成状态，完成作业后再次核对实体版本。客机只在隔离中重建并写回比较受限记录，原始网络字节不得交给通用读档器。加载和卸载只在初始化边界推进。客机 localSteps 始终为 0。
3. frozen-units-verified 在 hello 和 ready 各一次。frozen-buildings-verified 还要在 baseline 再通过一次，然后才应用首批城镇状态。building-catalog-miss 表示本地没有对应建筑预制体。frozen-building-failed 的 phase、id 和 field 用于区分绑定、位置、朝向、生命值及首批同步差异。完整核对前不执行玩家指令。
4. 查看 `artifacts/il2cpp-session-pair/verified-pair.json`。同一轮两端的冻结帧、两次暂停帧及伤害变化应一致。暂停帧号可随网络时序变化。测试目标 71 的生命值只从 100 降到 75 一次。

## 仍缺的原生适配

NativeLaunch 实现 IWorldHooks，NativeReplicaWorld 对接系统清单与帧调度。仍需提供真实 INativeMapWorld 和 INativeReplicaHooks，接入原版操作、逐系统更新拦截、预制体目录、地图采集、单位和建筑组件及显示。ReadFrozenBuilding 必须读取现有对象，禁止补建、改血量或移动对象来通过检查。

建筑记录按 v112 键 13 的 float2 对应 X、Z 处理，朝向暂限 0 至 3。需用真实地形、施工、城墙及敌方建筑验证这些假设，再核对加载和卸载是否替换默认世界。实机仍保留 ConfigureSelectionOnly，双进程回环没有验证两台电脑上的游戏。
