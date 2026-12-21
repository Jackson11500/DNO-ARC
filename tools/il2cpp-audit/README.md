# Unity 6.7 元数据离线核对

在项目根目录运行 Windows PowerShell 5.1。把 `$game` 设为本机实际游戏根目录。示例将已构建的旧 mod 与游戏 1.0.223 元数据比较。

```powershell
$meta = Join-Path $game 'Diplomacy is Not an Option_Data\il2cpp_data\Metadata\global-metadata.dat'
$mod = '.\outputs\DNO-Multiplayer-1.1.17-fairy-test\payload\BepInEx\plugins\DnoCoop'
& .\tools\il2cpp-audit\Invoke-Audit.ps1 -Metadata $meta -ModDirectory $mod -Test
```

工具使用 .NET Framework 64 位的 C# 5 编译器和仓库锁定的 Mono.Cecil。仅打开指定文件做静态读取。报告写入 `artifacts/verification/il2cpp-audit/`，不复制游戏文件或加载游戏代码。默认查询档案、存档、加载、Steam、ECS 等 11 个类型。可通过 `-Inspect @('DNO.Main:UI.Profiles','Systems.FairyCheatSystem/SpawnFairyJob','ObjectId')` 替换查询列表，支持带程序集的全名、全名和短名，嵌套类型使用斜杠。每次成功运行会覆盖上述目录的三份报告。

- `summary.json` 记录输入 SHA256、元数据表计数、匹配汇总、命中与未命中的类型查询。
- `dependencies.tsv` 按 GameAdapter、Runtime、Diagnostics 的 TypeRef 逐行列出外部依赖。排除系统库、DnoCoop 自身、BepInEx 和 Harmony。包括游戏、引擎及 Steamworks 等第三方依赖。
- `members.tsv` 列出查询类型直接声明的字段、方法、参数数目与可辨认的类型线索。`#数字` 表示运行时类型索引无法仅通过此次元数据中的 TypeDef 还原，常见于泛型、引用和字段修饰。
- `-Test` 针对本机 1.0.223 与 1.1.17 输入检查全部成员行、关键签名和 10 个损坏输入。损坏测试只改内存副本。通过后写入 `checks.txt`。只有本次成功执行的测试可以作为本次证据。

`SameQualifiedName` 只表示程序集和全名相同。`AssemblyCandidate` 表示全名一致、程序集不同。`SimpleNameCandidate` 表示只有一个同短名候选，可能完全无关，例如 UIElements.Scale 无法替代旧 ECS Scale。`Ambiguous` 表示多个候选。`Missing` 表示当前表中没有同短名定义，仍需考虑重命名、合并或裁剪。请逐项核对，不自动替换类型。

## 2026-12-21 静态补全类型

在当前项目执行 `powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tools\il2cpp-audit\Resolve-Types.ps1 -GameRoot $game -Test`。只读 x64 GameAssembly.dll 的非执行数据节和同版 v112 元数据，校对全部 TypeDef 后补充简单引用、数组、指针、泛型实例与 ref。输出 `artifacts/verification/il2cpp-types/{members.tsv,members.parents.tsv,result.json}`。无法确定的类型保留 # 编号。原 Invoke-Audit.ps1 仍可只用元数据。这个工具不启动游戏、不扫描进程、不导出函数地址，也不证明原生泛型可以调用。

当前解析器仅接受元数据 112 的已核对表宽。验证结构、索引和成员归属无法验证原生函数地址、字段偏移、泛型实例化、ABI 或实机运行。该工具不改变旧版构建、游戏安装、加载器和存档。

## 1.0.223_r 开图数据声明核对

先完成上面的 Resolve-Types -Test，再在仓库根目录运行以下只读核对。工具仅处理本版元数据与静态类型表，不读取玩家存档，也不进入发行构建。

```powershell
.\tools\il2cpp-audit\Inspect-WorldSchema.ps1
.\tools\il2cpp-audit\Inspect-WorldKeys.ps1 -GameRoot $game
```

输出在 `artifacts/verification/il2cpp-world-schema` 和 `il2cpp-world-keys`。前者从 Utility.SaveContainer 跟踪 275 个类型、1115 个声明，包含 163 对可达的生成格式化方法与 11 对自定义方法。后者从 DNO.Main 的字段元数据读取 MessagePack 整数 Key，验证 0 至 82 无重复、无缺项。两份 result.json 的 MetadataSHA256 必须相同，fields.tsv 中根类型的字段名集合应和 keys.tsv 完全一致。键 0 是 saveVersion，1 是 mapSeed，2 是 missionIndex，3 是 difficultyIndex，9 是 fogMapStatic，80 是 activePerks，82 是 fairySaveData。嵌套自定义方法和实际字节布局仍需分别验证。禁止根据声明顺序直接接收和加载客机数据。

`tools/il2cpp-audit/Inspect-WorldAllowlist.ps1 -GameRoot $game` 使用上述两份同版报告，静态核对 137 个对象的 811 个字段键，含 728 个嵌套键。39 个根字段依赖 11 对自定义格式化方法。结果见 `artifacts/verification/il2cpp-world-allowlist/` 的 fields、types、roots、gaps、counts 表和 result.json。PowerShell 7 和 Windows PowerShell 5.1 结果一致。实际容器长度、枚举、空值、压缩和自定义格式仍须逐项验证，保留 DecodeAuthorized=false。
