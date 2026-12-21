# 会话恢复

## 修复范围

- `src/Recovery`：把原乘员恢复/校验提前至子模块创建之前，保留原规则与成功审计；构造过程记录成功取得的 25 个资源和两个 UI 重置操作，异常时逆序清理，清理某项失败仍继续，最后重抛原异常。恢复原 active 标志；不销毁游戏拥有的 World，也不宣称回滚已执行的 ECS 指令。Wave 注册已存在时在分配新查询之前拒绝。
- `src/CheckpointSafety`：运行中、未失败、无待处理失败且 bridge 已就绪才允许保存。请求、边界捕获、Fail 和保存按钮共同约束；取消尚未捕获的请求，保留失败前已经捕获、正在写盘的快照。加载/恢复按钮保持可用。
- `src/CheckpointValidation`：原 BootstrapReferenceValidator 完整执行后，追加 unit-holder 乘员一致性检查；Decode 与 PreparedCheckpoint.Commit 共用该入口，在应用世界之前或落盘之前拒绝不一致数据，并报告 holder/citizen。原生正常记录常把 rootUnitReferecneId 留为 0，允许该状态；训练建筑分支不能套用单位乘员标志规则。

不会通过取消运行时所有权保护、吞异常继续同步、给普通居民补 Ghost 标签或直接清掉乘员缓冲来掩盖问题。那样可能同时保留已解散单位和返还居民，产生人口/军队复制。22:23 旧坏档没有自动修复；安装器只保留存档，不改写内容。

全部修复合入既有 GameAdapter/Runtime，完整包、协议 103、配置 schema 1、38 项 payload 不变；保留此前 J/范围/解散/格点、SceneObject=91、房主权威、Steam/IP/互联网承载与安装回退。暂停的 src/Input 不接入。
