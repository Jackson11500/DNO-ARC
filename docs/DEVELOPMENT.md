# 新图开局交接测试

适用于游戏 1.0.223_r 的 IL2CPP 开发代码。测试使用合成地图、替代的 Unity 回调和游戏组件。无需运行游戏，不读取存档。

## 从房间进入同一局

客机提交有三种可对照的结果。guest-load-submitted 表示已成功提交且仍隔离。guest-load-not-submitted 表示预检拒绝或完整回滚，必须再核对原菜单、世界、系统状态和连接归属才能撤销隔离。guest-load-retained 表示发生异常且仍有未释放引用，须走原有卸载确认。两条请求虽已撤回但仍观察到场景切换时，保留原世界与对象引用，不能当作空菜单。TestNativeLoad 覆盖实际提交、失败及回滚，frames 复现不同结果到调度释放的过程。

原版载入场景确认激活后，在首次调度 GameWorldLoaderSystem 前先检查原载入请求仍引用同一个 SaveContainer。NativeLoader 从容器重读版本、地图、难度、房主实际种子、加成顺序、敌军成长和迷雾格数，随后复核原世界、请求与管理器版本。检查失败时不提交加载器更新。保留原有载入回调内的重复核对，检测后来改变的内容。

NativeLoad 在提交场景请求后回读原先的 LoadData。原版请求和进行中标志都消失后，若 Unity 目标加载场景有效但还未加载完毕，NativeLoader 保持隔离，只记录一次 scene-wait-activation，沿用开局超时。此时不再驱动场景系统，也不调用世界加载器。每次检查保留原场景并核对世界代次、载入对象和管理器版本。场景替换、请求再现或载入数据改变均中止。确认已加载且激活的是同一场景，复查 LoadData 后才能交接。中途离开时，即使已回菜单且 ECS 请求已清空，仍须验证保留的原场景已经失效才能释放引用。TestNativeLoad 用合成对象复现上述时序，实际游戏中请求消失与场景激活的次序仍待核实。

TestCoopSession 的 opening 场景还会模拟连续三次等待后继续或收到重复请求。后者必须在调度前中止。双进程默认用例保留直接载入，-LocalHooks 让客机在第 0 帧等待三次。期间不得运行世界加载器、启动对局或本地模拟，日志只能出现一次 scene-wait-activation，之后仍须通过两端确认、交叉建拆、共享库存、部队移动和攻击。两种会话用例都用替身给出场景状态，正式 NativeLoader 决定何时调度。

NativeGameScenes 以本机 GameWorldSceneIndex、GameUISceneIndex 和 GameWorldLoaderSceneIndex 检查战场与界面均已载入、加载画面已退出。即使没有观察到请求或请求之间有空帧，也要等三个条件同时满足。客机只维持载入边界，不重复调用已经结束的加载器。用 Scene.get_handle 的 EntityId 完整值记录本机两处场景代次。房主采集后、双方确认时、客机 RunGame 前后复核，不在网络上传递场景句柄。日志 scene-wait-world、scene-wait-ui 和 scene-wait-loader 仅在等待状态切换时有限次记录，成功为 scenes-bound。实机应确认两个目标场景在 RunGame 前共存，且加载画面能独立退出。

客机在载入资源前和取回导航映射时对照冻结资料中的加成顺序和生命增长规则。WorldLoadingFinished 回调、双方确认后调用 RunGame 前和返回时，读取本局原版 _currentSettings，复核同一实例、地图、难度、加成和增长规则。容器内的加成仍逐项核对原始顺序。运行设置与房主一样允许同一组编号换序，按编号逐个消耗，重复、缺项或替换均拒绝。opening 覆盖运行设置换序、容器被换序和开跑前改成重复项。载入容器的 EndlessOverrideSaveData 与实际设置的 EndlessOverride 分别按原版类型读取。日志 loader-failed-world-perks、loader-failed-settings-owner 和 loader-failed-settings-growth 等指明具体位置。未验证真实加载器是否会重建包装或调整规则。

初始建筑在原版新图采集和客机载入时已存在。双方从原版 LocalTransform 和冻结显示记录核对高度，房主对首批建筑及后续刷新补入该高度。传输仍是原来的 BuildingSpawn，客机只把已确认属于本局的首批建筑作为 Building 交给显示层，避免再次创建。显示后复核原实体代次，丢失或替换记录 frozen-building-failed 的 display 阶段，不提交回执。opening-buildings-bound 应在双方完成 baseline 核验后各一次。TestCoopSession 的 opening 覆盖显示替换，ProcessPair 验证合成地图中高度 2 的建筑不会被刷新到 0。真实地形和显示层仍待验证。

正式采集在构建编号表前核对 NativeSaveFacts.RequiredArrays，缺少必需列表时报 capture-missing- 加本地固定字段名，不把缺失补成空数组。编码后再次按本局世界代次、完整实体值和保存编号核对每个初始单位、建筑及关联实体，确认仍然存在。原实体失效记录 capture-encoded-drift，拒绝建索引和发图。成功日志 host-map-verified 含逻辑帧、结构版本、已绑定实体数和映射总数。

TestCoopSession 和两个 UDP 进程直接编译 NativeCapture.cs。TestSessionCapture 模拟原版 SaveLoadSystem 和临时映射，顺序刻意与保存列表不同，模拟编码器只读本次采集结果。opening 注入缺编号、重复编号、编码中实体消失和缺少必需列表。四种情况客机均不载入，不产生城镇写入。原版采集 API、游戏编解码器及显示仍须实测。

房主在原版 BuildMapping、CollectSaveData 后及交出开局实体前复核冻结状态。枚举期间只暂存要交接的 Entity 值，禁止外部回调读取尚未完成的映射。临时表、枚举器都释放成功后，再按完整代次反查本局保存编号，复核全部实体存在及世界版本未变。原版映射、迭代器或校验中途失败时，开局目录不会收到前半批单位或建筑。交接时 NativeOpening 单独持有每个副本，回调抛错时释放所有剩余临时引用，由会话停止并清理本局。失败日志 capture-directory、capture-mapping、capture-generation 和 capture-unfrozen 分别表示缺项、映射不一致、释放后实体改变和冻结失效。TestNativeCapture 使用合成句柄独立调用正式采集代码。

房主冻结后，CoopSession 将 NativeStart.SubmittedSettings 保留的本局实例传入 NativeCapture。必须与加载器当前设置一致，同图同难度的不同实例也拒绝。BuildMapping 和 CollectSaveData 各自返回后立即核对原世界、版本、系统及设置，再枚举映射。TestNativeCapture 注入未提交、同值换实例、构造中和采集中替换，要求没有读取失效映射且释放所有临时对象。

开局优先处理两端进入同一张新图、确认冻结帧、恢复后能共同操作。特定建筑和技能的补充场景后置。双方都能从同一按钮发起开局。Menu 等 Room.Started 后才将连接交给 NativeMatch，自己的 UI 和图标可立即释放。Entrypoint 继续在 Unity 主线程轮询，先撤除观察器，再安装三组根回调并读回，最后将网络轮询交给 CoopSession。暂停和恢复必须经对局帧调度。菜单计时器不能直接运行模拟。异常退出须保留必要的拦截，直至确认卸载。

正式入口和双进程测试共用 NativeMapWorld.Prepare。先核对开局所需的本机接口，取得默认 Unity 世界强引用，核对菜单空闲状态。游戏端须通过 NativeMapWorld.RegisterLocal 或 NativeMapWorld.Register 在本进程登记一次，提供原版调用位置、真实的输入和更新拦截及战场对象。本局绑定由开局流程创建，游戏端不能另选世界。当前已有 NativeGamePort 连接实现，只有测试提供原版调用源和 INativeGameplay 战场操作。未登记时日志显示 missing-game-port，仍只允许选图。若本地实现无法取得已安装的拦截器，记录 sites-not-installed。成功时记录 Room adapter stage=bound 和本地代次。正式入口没有测试替身或强制放行开关。

已注册的 NativeMapWorld 由 CoopSession 和 WorldFiles 直接完成地图配对和载入准备。模块保留 INativeGameplay.Supports 作为本地地图支持检查，游戏操作层不接收临时文件名或可改写的地图。两端只在开局第 0 帧、世界和显示文件均锁定、内容与本机目录通过检查后确认 native-map-checked。房主还须处于冻结采集状态。原来独立的世界读取、受限重建和目录校验继续保留。

客机开始构造前以 CanBuildReplica 检查本局菜单、回调、世界、隔离与帧号。构造后、向原版提交前，在同一次文件读取期间再核对原始目录与显示对象身份、世界代次和本局回执，成功记录 native-load-checked。TestWorldFiles 使用两个内容相同但归属不同的配对，并覆盖过期、嵌套调用和构造期间回执变化。ProcessPair 核实两端只经过一次正式校验，客机在 native-load 之前完成检查。独立故障测试仍可通过替代的 INativeMapWorld 注入变动。真实战场来源与原版调用点尚未登记。

本地接入通过 RegisterLocal 获取本局 INativeLocalGame，同一实例负责战场对象、核验原版调用点、报告状态和停止处理。游戏端须持有本局 Receiver 并从安装好的原版入口转发事件。Connect 成功后记录 local-game-bound，所有回调齐备才记录 local-producers-ready。NativeLocalGame 直接使用原始绑定生成供 NativeGamePort 核对的状态，读取前后检查世界、角色、接收方和结束状态。原版入口失配、回调尚未激活或游戏端失去控制时均不能取得世界控制。解码、房主采集、卸载与恢复仍需游戏端独立证据。退出时等待 Release 及接收方清空，已收到成功回执时不再发第二次释放请求。

-ProcessPair -LocalHooks 在两端禁止旧的测试状态及回调表导出，并在释放后核对这些导出均未使用。覆盖错误角色、检查中角色变化、输入方法错位、解码或采集证据缺失、撤销延后和未启动先离房。原版游戏对象、回调现场与战场操作仍由夹具模拟，禁止将此路径登记为真正的游戏适配器。

NativeGamePort 对每局单独绑定原生状态和控制调用，禁止重入。Inspect(int schema, int bytes, out NativeGameState state) 只接受版本 1 和 40 字节结构。逐次核对端别、绑定时的 Unity 世界、原始序号和本地代次。可用、持有世界、解码和房主采集是分别核实的能力。游戏端仍须独立证明这些条件，接口签名和合成样本不能代替。已停止或已卸载的连接不能回到运行中。客机恢复调度的两个特殊条件由独立检查提供，真实来源缺失时应保持关闭。

Control(int schema, Operation operation, ulong generation, IntPtr world) 只向本局发出 Stop 或客机 RequestUnload。Stop 返回 1 后等待停止回读，不因回执延迟重复发出。客机请求卸载还须满足原有初始化边界和停止条件。查 Game port 的 connected、stop-issued、stop-wait、stopped、unload-issued 和 world-left，记录角色、本地代次和累计耗时。world-left 后仍要核对菜单与原版场景，确认清空后才释放。foreign-state、invalid-state 与 state-unavailable 表示读回不属于本局、矛盾或缺失。原版安装代码及具体战场操作尚未登记。

NativeLoad.CurrentMenu 在 Unity 主线程读取原版菜单实例，排除游戏中、编辑器和失效实例。开图前和卸载确认都核对菜单所属世界、原始序号、任务状态和七项场景标志，读取期间实体管理器结构版本不得变化。已提交的会话收到原版卸载信号后，若菜单尚未空闲，记录一次 menu-return-wait，保留客机隔离并停止重复调用卸载系统。返回不同世界的菜单还需看到原世界已经销毁。加载器持有客机载入对象时继续等待。读回通过记录 menu-return-verified，原世界强引用保留至回调全部撤销。确认过程不会释放载入对象，仍由各自的退出路径处理。

NativeMapWorld 在连接时锁定当前选择、世界及回调来源，对收到的地图再次比对本地游戏、模组、结构、地图内容、局号和难度。客机仅在模拟组已隔离且没有独立步进时接收一次载入准备。开图登记与游玩使用同一套本地战场对象。已卸载的世界不能接受指令，物理回调仍需保持至原版循环恢复并确认清空。

NativeMapWorld 现也实现 INativeReplicaHooks。客机侧分别核对本次安装的来源、回调表、调度实例和世界代次。ReadSites 必须读回实际有效的拦截点，失效时清零相应位置，不能只枚举原版方法当成安装成功。加载器完成映射，原版作业排空后，绑定代码把本地实体索引与本次已核实目录逐一核对，覆盖单位、建筑、田地和关联乘员。检查期间禁止外部输入、普通帧重入和独立模拟。guest-map-bound 应在 loader-held 之后和 loader-started 之前，公开登记须使用同一份索引。退出请求只发一次，卸载证据必须匹配代次。

双进程仍用合成的原版回调及战场对象。测试不再用夹具直接宣告地图绑定成功。客机模拟的加载器负责建立初始对象，正式绑定代码检查三项登记，原夹具的 ApplyBaseline 调用次数为零。运行库仍需真实的输入和逐系统拦截、加载回调、原生战场操作，以及退场证据。

NativeMapWorld.Prepare 对两端都核对编码契约，房主另检查采集接口，客机检查载入接口。原版菜单强引用独立于多人页，核对默认世界、原始序号与菜单实体管理器，在注册调度和原生提交前再次检查。提交后释放原版菜单引用，退出时重新查找卸载后的菜单。原版接口签名一致不足以证明实际解码、输入和隔离安全。没有原版输入、客机逐系统和生命周期拦截时继续选图确认，不提供强制开局开关。两种房间的握手指纹相互隔离。TestMenu 覆盖双方发起、延迟收到提交、菜单释放和拒绝交接。TestCoopSession -Handoff 覆盖观察器恢复、丢拦截、重复接管与 15 秒超时。-ProcessPair 使用真实 Room、NativeMatch 和 NativeLaunch，核对双方日志的 epoch、revision 和 claimed、callbacks-verified、attached、released 顺序，Unity 与世界仍由测试替身提供。

客机报到与房主复核可能落在网络轮询之间。若名单、连接或准备状态在复核时变化，按连接中断处理，停止开图并记录 launch-party-lost。仍在线的参与者报出的地图结构不符、相互冲突的回执、失去原版后端保留各自的拒绝路径。只有原菜单仍空闲且没有提交原版开图时才允许按菜单取消。

客机在原版加载前可能已接收整个地图并开启隔离。NativeWorldDriver 只在即将调用 NativeLoad.Begin 时标记原版提交。如果此前因重建或校验失败退出，保留初始化边界，核对原世界代次、原菜单空闲和从未模拟后再释放，不让卸载器接触其他场景。进入原版调用后即使抛错，也要等本次世界实际卸载并释放原版引用。TestCoopSession -Scenario frames 用同一条开图传输分别注入这两种故障。

提交后客机停止时仍需原版清理。NativeReplicaWorld 对原本启用的 GameWorldUnloaderSystem 保留启用位，正常模拟与显示均禁止其更新。仅在本局已提交且停止后的初始化边界，用世界与完整句柄找到同一实例。若没有卸载标志，向本机原版请求一次返回菜单。出现唯一 BeginGameWorldUnloadingSingleton 或原版 _unloadPending 后每个初始化边界最多更新一次，独立拦截必须核实相同实例。重复标志和原生异常都不重试有副作用的动作。原版调用返回不会解除隔离，仍需确认卸载、恢复系统、读回调度。日志为 unload-request、unload-enter、unload-wait，异常为 unload-failed。RequestUnload 的游戏内请求来源和真实场景切换尚待接入。双进程回归检查正常卸载，frames 检查迟到和重复标志。

### 本局回调的交接

NativeCallbacks 在 Unity 主线程为每次交接建立一张进程内回调表。房主只有原版确认事件，客机另有托管和非托管系统更新、资源载入前、导航映射、系统准备完成、世界载入完成与 RunGame。表中的函数是供本地安装器调用的 Cdecl 入口，不能直接当作游戏方法使用。NativeSites 从本机取得 UIInputHandler.OnUpdateSimulation 的方法描述。客机另取 SystemBase.Update、WorldUnmanagedImpl.UpdateSystem 和加载器五个方法的确切重载。输入方法标识仅用于限定来源，不代表该方法内任一事件都可消费。必须由原版最终确认点交出独占、已完成作业的命令。安装器须传入实际来源的 MethodInfo、所属世界、本局代次。对实体、非托管句柄和导航映射，只在调用期间借用原版值的有效地址与尺寸，不能传已装箱对象或网络内容。接收端先核对方法和本局，再按本地类型与 il2cpp_class_value_size 验证尺寸，调用 il2cpp_value_box 复制，回调结束释放引用。地址可读性必须由本机生产方保证。表和地址均不允许写入网络或日志。调度与 RunGame 只有返回 1 时才允许原调用。生命周期事件返回 0 时应中止载入。最终确认事件返回值只表示是否入队，禁止落回本地模拟。普通单体建筑和编队可在本机确认点读取。复合预览仍走带类型的确认入口。

原版确认的 Cdecl 签名为 Command(ulong generation, IntPtr world, IntPtr method, IntPtr producer, IntPtr entity, int size)。原版没有联机序号与城镇版本。CoopSession 在本帧轮询前保存上一版已发布的城镇状态编号，主机正常步进中的原版输入也使用这一编号。原版确认只在受控输入窗口内分配递增序号，完整的本机实体代次负责拦截重复确认。ui-confirm 的 original、Serial、TownRevision、current、tick 与 ui-command-retired 可区分来源、显示版本、当前版本和消费结果。两进程回归的建造、交叉拆除、同一单位移动、改目标与攻击均经过此入口。底层仍须由本机原版最终确认点交出独占事件。

ConstructionBuildCommand 只在最终确认时用本机 ConstructionSystem 的 Single 模式、_buildingObjectId 和 _constructionEntity 的 ObjectId、Orientation 构造请求，另读原事件的地面位置。忽略与建造无关的旧选择。免费、延迟取消、已销毁或类型不符的预览、缺少位置或特殊布局不按普通请求提交。房主和客机均由房主进程按原规则报价和结算。日志 placement-captured 只记录确认序号、城镇版本、帧号、建筑编号和方向。placement-unavailable 表示预览不适用，placement-contract 和 placement-changed 表示原版结构或所属关系异常。-ProcessPair 对照双方预览、交叉拆除、费用与返还。该路径假设原版确认点存在有效的预览实体和上述组件。尚未证实客机隔离后原版能维护预览，也未接入真实游戏的确认拦截和建造执行。

本地托管接入可以从 NativeLocalHooks 创建 NativeProducers。原版安装代码负责持有本局 NativeLocalHooks，提供独立的 InspectInstalled 与排空确认。InspectInstalled 回读真正接管的入口及其参数尺寸，并返回实际输入拦截状态。不能仅靠 NativeSites.Resolve 通过这项核验。房主仅订阅 Confirm，客机按顺序订阅八处，核对本机世界、代次、方法、委托类型、字节数和地址。完成全部回读才记录 local-producers-ready。回调仅转发给同一线程、本局、同一原始方法的受保护委托，无需从地址反向构造调用。Confirm 返回值只表示是否已排队，两种结果都要阻止本地执行。

TestCoopSession.ps1 -ProcessPair -LocalHooks 使用正式本地转发，独立输出至 artifacts/il2cpp-session-pair-local。未带 -LocalHooks 时继续验证原有 C 调用约定。两个测试都使用合成的原版现场，不能证明游戏已经接管。新路径覆盖提前激活、错误代次、回调撤销仍在等待时的迟到操作、开局前取消与缺少输入拦截时失败。未能构造 NativeMatch 的一次失败由 NativeMapWorld.DrainFailedPreparation 保留本局绑定，主线程定时复查，退出确认前禁止重开。查 failed-setup-draining 与 failed-setup-released。已接管的会话仍使用原本的 callbacks-draining。

NativeMapWorld.Connect 通过 NativeGameHooks 为每个原版来源构造一个本局专用 Listener。客机依次绑定 RunGame 前、托管更新前、非托管更新前、资源载入前、导航完成后、系统准备后、世界载入完成后、确认输入。房主只绑定确认输入。外部原生接入只接收本机原生值。该模式下 NativeGamePort.Producers 提供同一组 Cdecl Inspect、Attach、Detach 函数。Listener 留在本模块内，直至原版回调全部退出。Inspect 一次回读已安装的原版方法、实际实参尺寸、输入拦截状态和各个调用点的订阅值。不从收到的地址构造委托。每次订阅后回读八个位置，对照原方法、本地参数大小、本局代次及回调。任何丢失、串位或安装失败在 hook-install-failed- 后标出出错的位置。未全部就绪不转发。

NativeProducers 只接受受信任的本机安装代码提供的有类型函数。仅支持 x64 和版本 1，按 8 字节对齐。Inspect(int schema, int bytes, out NativeProducerState state) 接收 408 字节结构，首两个 int 为版本和输入拦截状态，其后为 NativeSites 和按 NativeHookPoint 顺序排列的八个订阅值。Attach(int schema, int bytes, ref NativeProducerSlot slot) 接收 40 字节结构，依次为本局代次、世界、方法、本模块提供的受保护入口、实参字节数、位置编号。只能复制该值，未订阅位置全部为零。前两个操作成功返回 1。Detach(int schema, ulong generation, IntPtr world) 只撤销匹配的本局，尚有调用返回 0，排空返回 1，回读全空后才可释放。撤销完成后禁止调用旧地址。此协议只在本进程使用。合成来源通过 Cdecl 调用验证双向传参，实际游戏调用点仍待安装。

原版来源在本机 Unity 线程通过订阅值的 Address 同步调用。签名按 NativeCallbacks 中的 Dispatch、Update、Mapping、Command 和 Cdecl，首项为本局代次，之后提供实际世界、方法和当前原始参数。Target 仅用于对照本局委托，不能绑定为调用入口。每个地址的委托从订阅前保留到全部来源断开且回读为空，即使安装中途有位置丢失也不能提前释放。确认返回 Queued 或 Suppressed，均不得放行客机本地指令。只在持有映射、系统句柄或确认事件期间借用实参。退出先关闭转发，再等在途调用退出，交由来源断开所有位置，回读空表后才释放。本局来源首次触发记录 producer-enter- 加位置名，绑定和释放分别记 producers-bound、producers-released。双进程用合成来源在垃圾回收后通过 calli 按 Cdecl 调用本模块的本地入口，覆盖反向进入 CoreCLR 的过程。独立帧调度测试保留从本地回调地址取委托的路径。尚无实机原版方法拦截安装及登记，以上均无法证明游戏已在这些位置产生回调。

Connect 后、Arm 前以及运行中核对 ReadCallbacks 的本机实装回读，包括方法、实参尺寸、世界代次和每一项回调地址。失败看 callback-registration-mismatch，成功看 callbacks-verified。根回调恢复后才能 Disconnect，要求所有在途回调结束并读回空表，等待期间保留委托并记录一次 callbacks-draining。取消等待时不能重新访问已释放的调度。原版安装器尚未接通。TestCoopSession 的 frames 检查安装错位、房主与客机延迟撤销和回读失败。尚未在游戏中验证 IL2CPP 到 CoreCLR 的跨运行时调用。

### 两端的原版单位和建筑目录

NativePrefabs.Check 在房主冻结采集之后、发图之前运行，客机在锁定已核对的两份文件之后、原版提交之前运行。客机在发送 guest-frame-ready 之前先检查同一菜单世界存在唯一、已创建且非空的目录，记录 menu-prefabs 或 menu-prefabs-failed。不对目录寿命作假设，收到世界后重新打开检查所有对应条目。目录不合格时客机不能让房主先行开图。双方从当前默认世界查询唯一的 Door407.DOTS.Core.Runtime.Components.PrefabsMapSingleton，用本地 ObjectId 构造函数和原版映射按不同编号各查一次。核对实体仍存在、带 Prefab、单位和建筑种类互斥、本地编号一致、不同编号没有指向同一实体，前后检查世界和结构版本。只读，不保留映射、查询或实体。日志 opening-prefabs 给出类型数，opening-prefabs-failed 给出失败阶段和对象编号。单位阵营仍以载入后的实际对象为准。其他对象和游戏规则的本地校验保留，不能凭这一张表信任外来存档。

归档确认了 PrefabsMap 字段和泛型签名，客机在菜单中能否取得唯一完整目录、原版模板的实际组件和底层类型支持还要实测。缺失或不匹配时不调用原版加载器。离线测试覆盖一个模板对应多个同类实例、别名、错误种类和结构改变等情况。

### 客机启动时的运行标记

RunGame 之前和之后独立读取 EntityManager.Version、GameRunningSingleton 的 GetComponentOrderVersion 与数量。版本不变时保持原冻结校验。只在本次拦截到的 RunGame 内两个版本各前进一次、标记从零到一时允许一次复核。标记必须单独成实体且没有卸载请求。客机再次检查原始实体的完整编号和存活情况，再复核开局时间、单位、建筑、视野和指令队列才能发 Ready。没有推进逻辑帧。房主与其他阶段沿用原冻结条件。

双进程测试要求 guest-running-marker 只在客机第零帧且位于首次暂停与开局复核之间。-Scenario opening 覆盖重复标记、多步结构修改和无关版本变化。-Scenario frames 覆盖标记实体混入其他组件、单位消失时不发送 Ready。实际游戏是否通过单一结构操作创建此标记仍待验证，其他情况记录 loader-failed-run-structural-change、guest-run-drift 或 opening-binding 并停止。

### 房主确认新图

NativeStart 仅在 StartNewGame 正常返回后公布本局仍由强引用持有的设置对象。旧版本选择、抛错和释放后的设置都无效。HostFrameGate 每次探测都要带上这份设置。HostReadiness 复核原版加载器的 _currentSettings 属于本局，确认生成完成、游戏运行、原版单例与选图参数。编辑器、正在读入其他世界、卸载请求均中止。原菜单还存在时仍须处于游戏状态。原菜单消失时只接受本次成功提交的同一设置，重复检查期间世界和菜单状态必须稳定。真实游戏若复制了设置对象会拒绝冻结，需要实测确认。

房主在 ReadyToRun 且已出现运行标记后，核对本局提交设置并只读观察加载画面卸载请求。host-wait-scene-exit 期间不采集也不主动调度场景系统。必须先见到指向加载画面的请求，待其消失、目标场景已退出且战场仍在才继续。未观察到请求的异步卸载、整局卸载、设置更换或同类请求多于一个时拒绝。

房主在本局首次观察到运行实体时记下 Entity.m_RawData 的完整 64 位值。后续等待、冻结和最终交接都须匹配，消失或替换分别记录 host-game-lost 和 host-game-replaced。完成任务后、首次采集前通过 NativeWorldDriver 独立读取并核对，同一标识继续用于对局阶段。该值只在本机使用，两端不用相同。TestHostFrameGate 会在场景到达前和最后冻结时分别复用相同低位编号，TestHostReadiness 覆盖空标识、查询期间结构变化和释放。仍需在真实原版加载过程中确认该实体的生命周期。

房主提交开图后，在允许原版模拟执行加载工作的前后各自查询 GameRunningSingleton。若首次在更新返回时发现运行标记，立即登记并记录一次 host-hold-after-loading-step。若在放行前发现，则记录一次 host-hold-simulation。此后只允许初始化和显示继续加载，放行前也要检查标记仍在。加载更新返回时丢失输入保护或世界不再有效，记录 host-loading-step-failed 后停止。TestHostFrameGate 覆盖最后一次加载更新内生成游戏、进入显示前标记消失和输入保护丢失。原版更新内部是否还有战斗系统运行，仍需实机核对。此时还不能采集，继续等原版场景与设置完全就绪后才冻结全部根。标记消失、重复或发生卸载时停止。双进程场景把运行标记提前两次帧回调，检查等待期间零模拟且不采集。

日志中 host-wait-menu、host-wait-loader、host-wait-generation、host-wait-running、host-wait-scene 表示当前等待条件，只在变化时记录，每次开图最多 12 条。异常时对照 host-submit-failed、host-freeze-failed 与会话日志。TestNativeStart、TestHostReadiness、TestHostFrameGate 分别检查提交归属、世界冻结和调度。

### 开图前全员就绪

大厅准备只确认选图。客机的 CoopSession 到达首个受控模拟边界，检查本地调度、拦截和零模拟步数后，在原可靠 Control 连接发送一次 DNE1 类型 5。25 字节消息带 revision、epoch、全员名单掩码、原版保存版本和迷雾格数。房主在开始前监听，按传输层 SourceSlot 记一次，迟到的其他版本或名单不计。相同重复包不增加人数，矛盾或格式不合中止，缺人超过 30 秒不提交。交接前解除订阅，沿用传输层对迟到大厅消息的隔离。这个回执描述本端状态，不能代替对远端世界数据的独立校验。

创建设置前后都在 Room.Tick 后重新核对本局所有客机的回执，采集结束、调用 HostWorldReady 前再核对一次。如果原版尚未接管、设置也已销毁，记录 host-start-not-submitted 并允许按原菜单空闲条件收尾。已经进入 StartNewGame 后抛出的异常仍须等待实际卸载。-Scenario frames 包括全员确认以后、原生调用以前同一客机又提交冲突格数的场景。

等待时不得探测新图或执行房主原版模拟。HostFrameGate 仅在 WorldSubmitted 后执行首次探测，仍能拦住同步生成后的第一步。按相同 epoch 和 revision 核对两端，客机 guest-frame-ready 在 transfer 前，房主 frames-ready 的 mask 须等于 roster 且早于 start-new-game。wait-frames 只在名单变化时记录。用 -Scenario frames 验证提前模拟、冲突、格式不合、重复和迟到，另用 TestHostFrameGate.ps1 核对等待期间零模拟。-ProcessPair 同时验证双端日志次序和实际回环传输。

等待期间掉线时，双方先停输入和会话。停止动作失败记录 stop-pending，保留调度等待重试。只有从未提交世界、未执行模拟、客机未进入载入阶段，且原菜单、原始世界、管理器、任务状态和场景标志都证明仍在空闲菜单，才能记录 cancelled-in-menu 并撤回调度。调度仍须读回，已提交世界或已经启用隔离的客机仍走原卸载和恢复流程。-Scenario frames 还会在双方各自等待时关闭远端真实回环连接，并注入首次停止异常、场景忙和实体管理器变化。

## 暂停后进入游戏

开局先在冻结边界核对本地实体与地图时间，再写 CurrentSessionTimeSingleton，回读成功才能 ConfirmLoaded。暂停、恢复和调速沿用同一单例，只修改 timeSpeed、lastTimeSpeed 和 dirty。按字段名取本机枚举，不能将网络速度直接强转为原版枚举。客机仍禁止运行模拟。写入失败立即中止本局，冻结回调不得再次写入已失效的目标。关闭时先冻结时钟再释放单例和写入器，离开模拟边界后不再写原生组件。

时间指令不依赖当前选中对象。队友拆除建筑或单位阵亡后，旧选择仍可能留在原版界面。-Scenario input 核对双方在这种情况下仍能操作时钟，针对实体的指令继续检查目标。-ProcessPair 覆盖客机选中的建筑在暂停中被房主拆除后再恢复。

用 -Scenario timer 核对双方交叉操作、恢复原速、拒绝错绑及写入失效。双进程日志先查 native-clock-applied，再对照 paused 和 resumed 的 Version、Speed、LastSpeed 和 nativeReadback。客机切换速度时还未对齐的 tick 仅供诊断，最终暂停帧以 pause-aligned 为准。真实 IL2CPP 的泛型方法、dirty 的消费时点和原版速度显示尚待验证。

## 客机世界载入

客机原版入口成功提交 LoadData 和 LoadSceneData 后，NativeLoad 持有本局两个实体值。在受控初始化边界核对世界、序号、原始实体、请求数量和场景状态。NativeLoader 先单独调用 Systems.SceneLoadingSystem.Update，每个初始化边界最多一次。提交后与后续每次场景调度前都用原版 EntityManager.Debug.GetComponentBoxed 在原实体上读回 LoadData 的包装对象、LoadSceneData 的场景索引与 Single 加载模式。出现 scene-enter 后，等待 LoadSceneData 和 LoadSceneInProgress 全部消失。随后使用 GameWorldLoaderSceneIndex 查找原版场景，用 Unity 的 Scene.Equals 核实当前活动场景与目标场景相同，两个值都必须有效且已加载，才释放两个请求的临时引用并记录 scene-ready。载入数据本体继续保持。请求被替换、丢失、重复、与卸载冲突，或者该系统未经过精确分发拦截都会中止。当前假设加载期间原 LoadData 持续存在，异步进度与请求互斥，原版场景完成时加载场景仍处于活动状态，尚待实机确认。检查 loader-request-payload、loader-request-scene、loader-request-detached、loader-request-drift、loader-scene-inactive 和 loader-scene-owner 定位错误，不记录对象地址、场景路径或地图内容。

场景请求完成只解除请求实体的临时引用。原世界、LoadDataManagedWrapper 和经本机受限解码的 SaveContainer 各自保留强引用，确认卸载后才释放。BeforeLoadPickableResources 与 AfterLoadNavigations 两个窗口在动作前后核对当前世界、本次加载器、_loadData 和 LoadedData 的对象身份。偏移时检查 loader-failed-pickables-payload、loader-failed-mapping-payload 或后缀 changed。仍需实测加载器是否在这两个阶段都持有原始包装和容器。

客机交接前按运行库签名核对 LoadPickableResources、LoadNavigations、PrepareSystems、WorldLoadingFinished 和 RunGame。NativeLoader.Expect 保留已核实地图的版本、地图、难度、实际种子、格数、加成与增长规则。前两个挂接点不再由外部传入任意动作。游戏适配器在第一个原版调用前传加载器本身，在第二个调用返回时同步传加载器和装箱的 NativeParallelHashMap<Int32,Entity>。按交接前保留的信息复读本机容器，地图编号与难度、实际生成种子、格数漂移分别记录 loader-failed-world-selection、world-seed、world-grid。复制实体引用的动作由本局 NativeWorldDriver 在受保护的窗口内完成。

NativeReplicaWorld 在场景就绪后解析本局已有的 GameWorldLoaderSystem，调用其 Update。每次调用都要由托管系统分发拦截器回报同一世界和同一实例，只允许一次。正常载入时可见 loader-enter、loader-mapped、loader-held 和 loader-started。异常记录一条 loader-failed- 原因码。载入期间不开放完整初始化组、模拟组或其他系统。LoadNavigations 返回时必须立即复制真实本地实体映射。WorldLoadingFinished 之后登记受控启动。原版 RunGame 的独立拦截必须在客机交接前安装，逐次调用 BeforeReplicaRunGame，返回 false 时跳过本地调用。早到的启动会被拦下并记录一次 run-game-held。只有全员确认后的受控模拟边界，才核实加载器、系统句柄和原版枚举 ReadyToRun，显式调用同一实例的 RunGame 一次。未见对应拦截、来源不符或重入时中止，不发送启动成功。之后仍须核对运行实体与冻结帧。

客机只在隔离生效的 Simulation 边界完成作业并固定本地实体表，先记录 replica-bind-actors，再把同一张表交给 ApplyBaseline。回读 BoundActors、世界、结构版本与冻结帧一致才记录 replica-actors-applied。随后才可以将它交给对局操作。接收端不得自己预造另一张映射，也不能先声明绑定再补实体。frames 注入表丢失和帧号漂移，-ProcessPair 检查实际交给两个阶段的对象一致和日志顺序。回调生产端仍待实测。

PrepareSystems 和 WorldLoadingFinished 可以在不同帧。隔离时为当前已启用、与强引用和完整 SystemHandle 一致的原版世界和场景加载器保留启用位。不主动启用，也不加入普通分发名单。完成最后一次场景请求后下一次隔离检查将两者停住。同类不同实体、非托管实例和错误世界不得继续。-ProcessPair 将两个回调分开，模拟同类型的另一个系统并检查回收时的启用位。

客机没有常规初始化组。若世界加载过程中原版另发场景请求，NativeGameScenes 在初始化边界分别核对 LoadSceneData 和 UnloadSceneData。只接受原版战场、战场在场时附加的人类游戏界面或移除加载场景。LoadSceneInProgress 和 UnloadSceneInProgress 只有异步操作，没有目标编号。允许已载入战场时并行附加界面与退出加载场景，分别跟踪两项原版请求、异步阶段和完成标志。两项使用不同的实体。未先观察到请求、重复目标、指向其他场景或其他并发请求时停止。在这段时间只调度同一实例的 SceneLoadingSystem。请求消失后用 Unity 场景查询复核实际结果。即使 WorldLoadingFinished 已返回，也要等待这些步骤完成才能应用初始状态，等待期间不再调用原版世界加载器。日志包含 scene-world、scene-leave-loader、scene-ui 和各自的 scene-transition-ready。

双进程用例模拟映射后载入战场，载入结束回调后同时附加界面与退出过渡场景，界面最后完成。开局专项覆盖相反顺序，帧调度专项保留串行请求。未要求所有地图都按这一顺序产生三次请求。尚未证实实机是否合并多个请求或在 RunGame 内才生成界面请求。-Scenario frames 中的 schedule-guest-inactive-ui 确认界面未激活时停在绑定和运行之前，记录 game-scene-inactive 并等待受保护的退出。

-Scenario opening 验证等待期间关闭调用窗口、拒绝错误世界和回调、重复调用、暂停待确认、丢失拦截或替换加载器。-ProcessPair 通过真实 NativeLaunch.BeforeReplicaManaged 和 NativeLoader 驱动合成的 Update 及四个生命周期回调。仍待安装原版分发及载入拦截，确认场景实际转换及其他流式加载依赖、RunGame 相对 WorldLoadingFinished 和 ReadyToRun 的真实顺序、冻结时实体版本和系统启用状态。未观察到预期回调时不得放开模拟。

## 版本与最终选图

NativeBuild 从大厅已有六项文件摘要派生本机游戏和模组指纹，保持原握手值。Room 和 NativeMatch 须使用同一份版本信息。房间提交后，用当前本地 WorldContract 键表和双方确认的 MapContentHash 生成本局清单，换图前的值不得沿用。清单仅表示输入一致，不能替代格式、文件及实际世界复核。TestEntry 使用独立目录和合成文件验证组合顺序，-ProcessPair 使用测试程序及依赖走同一路径，并检验开局时采用客机换图后的内容标识。

## 开图对象登记

在双方各自的冻结世界中，房主从实际采集映射取实体，客机从本地 LoadNavigations 的映射取实体。核验两份载入文件后，在首次暂停回读及发送 Hello 前，游戏适配器通过 OpeningActors 取得本地只读目录。UnitToken、MatchesUnit 和 BuildingToken 提供原始单位、阵营、建筑和田地的初始身份。对象死亡后应由生命周期登记返回已退役，不能用开图目录推断对象仍存活。实际读写保留本机完整代次、EntityManager.Exists 和组件校验。对象编号不写入网络消息。

两端应各出现一次 opening-actors-registered。中途丢失目录会停止该局，退出后原目录不能再次使用。-Scenario index 覆盖拒绝登记、对局中丢失登记和过期读取。双进程测试对同一部队和建筑分别使用不同的本地编号，仍要验证真实游戏映射和新生实体回调。

## 按改动选择检查

需要 64 位 Windows、.NET Framework 编译器、.NET 8 和项目匹配的本地构建依赖。脚本按 [Il2CppReferences.ps1](../build/Il2CppReferences.ps1) 定位运行库，并从 `artifacts/build/mod` 引用 DnoCoop.Core、DnoCoop.Transport 和 LiteNetLib。公开源码不附带这些二进制文件。

| 在仓库根目录执行 | 检查范围 |
| --- | --- |
| `.\tests\il2cpp\TestCoopSession.ps1 -Scenario market` | 单项回归。可选 crew、timer、counts、population、opening、bar、pose、queue、hud、stock、visual、index、garrison、walls、farm、upgrade、maintenance、summon、spells、fog、selection、pickup、market、skills、heal、pings、disband、defense、input、production。输出按项目名分目录。驻防、治疗、解散和目标偏好会连跑共享的训练及驻防场景。 |
| `.\tests\il2cpp\TestCoopSession.ps1 -Handoff` | 只跑调度、迷雾、部队和建筑交接的失败场景，包括提前绑定、取消、拦截丢失、世界变化、建筑替换、首批数据冲突。 |
| `.\tests\il2cpp\TestCoopSession.ps1 -Commands` | 双端原版输入、无效命令、战斗目标、目标优先级、解散、生产、农场、建筑升级、维修与城门、驻防、治疗、技能、市场、地面拾取、人类全局法术和 J 标记专项。 |
| `.\tests\il2cpp\TestCoopSession.ps1 -ProcessPair` | 启动两个本机测试进程，客机通过 UDP 选图并开局，验证冻结、重建、首批城镇、暂停发令、恢复、单次伤害和退出。 |
| `.\tests\il2cpp\TestCoopSession.ps1` | 会话改动跨多个系统时复查多人、城镇、战斗、控制和异常退出，包含上述交接失败场景。双进程另跑。 |

改动地图解析时再跑同目录的 TestWorldSchemaCheck、TestWorldRecordReader 和 TestNativeSaveCodec。改动根回调时再跑 TestRootDispatch、TestHostFrameGate 和 TestReplicaFrameGate。输出的 Checks passed 累计断言次数，包括按字段、截断点和玩家循环的检查。比较行为时以具体场景和两端记录为准。

## 诊断顺序

1. 按 epoch、revision 和 pair 对照两端。注册、绑定和解除应各发生一次，查看角色、tick 和 elapsedMs。Unity 可以延后发布 PlayerLoop，取消时需等受控回调出现并核对移除完成。无法证明原世界身份时保留保护。
2. 房主提交新图当帧就检查生成状态，完成作业后再次核对实体版本。客机只在隔离中重建并写回比较受限记录，原始网络字节不得交给通用读档器。加载和卸载只在初始化边界推进。客机 localSteps 始终为 0。
3. `replica-mapping-copied` 只出现在客机载入期间。两端的 `opening-entities-bound` 总数应一致。每端只按本地 Unity 实体和完整版本读取，禁止比较或传输本地实体编号。部队在 hello、ready 两次核对，建筑在 baseline 再核对一次。核对预制体、所属阵营、坐标、朝向或生命值失败时查 `frozen-unit-failed`、`frozen-building-failed` 和 `failure`。首批城镇同步完成时应有 `opening-entities-released`。
4. 对照 `ui-command`、房主的 `commit` 和发起方的 `result`。输入带有显示时的城镇版本、序号和接受结果。按角色、槽位、指令序号和房主执行顺序匹配。replay 表示重复，stale-selection 和 stale-target 表示本地对象已失效。ui-command 仅表示请求进入队列，资源不足等拒绝以回执为准。诊断按类别限频，不记录原始地址、昵称和指令正文。
5. 查看 `artifacts/il2cpp-session-pair/verified-pair.json`。第 0 帧两人轮流建造和拆除对方的建筑，五次城镇状态中木材应为 50、20、50、20、50，石材应为 8、6、8、6、8。两次暂停帧号可随网络时序变化，同一轮两端必须相等。目标 71 的生命值只从 100 降到 75 一次。可靠删除后再次攻击应在客机拒绝。

## 冻结时的单位和建筑

房主编码后按本地映射读取每个单位和建筑的 ObjectId、LocalTransform、Health、Disabled，并沿 HealthBarReference.Bar 取得 BarFillPercent.Value。没有血条引用时保留空值，已有非空引用必须存活且指向有效显示组件。房主发送前对照地图内容，客机在加载回调之前另存一份预期值。两端在 Hello 和 Ready 前重读，首批城镇同步时再核对建筑。田地单独按农场及其子实体核对。

-Scenario visual 覆盖血条错误、受击计时、禁用状态、高度和二次确认前的变化。房主应在 capture-frozen-fog 前记录一次 capture-visuals。故障查 capture-visual-failed、opening-bar、opening-display 和原有单位、建筑事件。不传输本地血条实体值。underAttackTimerEnd 对应 AttackTimer、空引用的含义、血条比例范围和载入后是否立即可读仍需实机核对。原版 UI 与渲染仍需实测。

## 房主提交移动与攻击

双方都可以对同一支部队下达移动、攻击移动和巡逻。PrepareMovement 负责原版导航、模式与容量检查。通过后，替换和追加由房主的 NativeBattle 直接调度，限速模式仍需 CommitQueued。客机不运行队列作业。

1. 房主先逐人读取本局 UnitQueueCommand 缓冲，核对实体代次，拒绝已有本次组号的队列。追加时复制原队列的组号、动作、技能、完整目标、坐标和朝向。有人已达到本模块的单兵队列上限就整队返回 QueueFull，不开始阵形计算或入队。
2. EnqueueCommand 本身不含目的地。NativeDestination 用原版 UnitCommandSystem 的初始化数据创建本次独立的 TempJob 阵形。ResetStates 接收点击坐标、选中人数以及拖拽时的目标方向。依次完成 ScheduleParallelPrepareFormationJob 和 ProcessFormations，从 Reader.TryGetUnitPosition 读取每个人的实际落点。拖拽时还从 GetTargetDirection 读取朝向，允许向量归一化，反向或偏转时停止。
3. 多选时只在计算阵形期间借用 FormationFactor 和 FormationDensity，写入并回读发令人确认时的宽度、人数基准和密度。作业结束后再次核对原世界、系统、结构版本和两处存储身份，入队前恢复房主原值。异常时先排空相关作业，遇到容器替换或其他人的新设置就停止，不覆盖新值。兵种优先顺序和对齐偏好仍未应用到房主的原版容器。
4. 核对选区和组号后只调度一次入队作业。逐人回读，替换后只允许一条新指令，追加后必须逐行保留原队列，末尾恰好多一条。新行须有正确的组号、动作、空目标、无技能、该单位的落点和本次拖拽的实际朝向。恢复房主预览、鼠标悬停和选区后才确认成功。失败时不重试，已发生的原版写入无法撤回。

核对 host-unit-queue 的 slot、Sequence、group、adapter、destinationVerified 和 ms。无法取得某个落点时查看 host-move-point-failed 的 id 和 index。队列异常看 host-move-readback-failed 的 phase、submitted 和 count。input 专项覆盖最后一人队列已满、旧行被改写、漏单、错误朝向和阵形恢复异常。selection 专项在确认后更改房主的选区和阵形，验证两端发出的指令均能恢复房主新预览。

两种 UDP 双进程测试都从位置 3 暂停发令。房主先点 13，客机再点 83。默认测试验证替换，恢复后五步直接到 83。加 `-LocalHooks` 验证追加，恢复后六步依次到 13 和 83。合成作业把路点写入队列，房主按队列推进，客机只接收位置。两次测试均在之后追加攻击。还须在游戏中验证原版导航、阵形作业、队列写入时机与 UI 恢复。若队列要等命令缓冲回放才写入，应在已确认的回放后核对，不能另行回放。

### 同一支部队的指定目标攻击

普通替换和追加攻击在 PrepareAttack、目标可见性与本地实体校验通过后，由 NativeBattle 直接调度。房主在作业前后检查目标仍存活、位置未变、完整代次和敌方标志相同，复核原版选区、组号和世界版本。先检查整队，每人的旧队列都不允许已有新组号。追加时任何人已满就整队返回 QueueFull。作业完成后，替换只能有一行新攻击。追加须原样保留旧行的组号、动作、技能、目标、位置和朝向，在尾部恰好多一行。新行必须指向本地目标并与构造时的攻击组、技能和位置相同。核对失败时停止，不重放也不补写。

host-unit-queue 的 adapter=false、attackVerified=true 只表明已核对入队结果。实际伤害仍按房主后续模拟同步，暂停期间不扣血。排障看 host-attack-readback-failed 的 Sequence、id、target、phase、submitted 和 count。input 使用不同长度的两支单位队列，覆盖第二人已满、部分写入、目标代次改变及丢失旧行。两种本机双进程路径均让客机在暂停时追加攻击，恢复后只结算一次。仍需在 1.0.223_r 确认原版在作业完成时是否保留攻击位置、旧行与目标。Limited 模式仍借助适配器。

在创建上下文后核对原版 ChangeEcb、DestroyEcb 已创建且允许回放。只借用两者，不调用 Playback 或 Dispose。房主用本局 World.TimeSingleton 读取 WorldTime.Time.DeltaTime，已回读暂停时传零。异常阶段为 change-buffer、destroy-buffer 或 world-time。结构版本发生变化必须停止本条命令。若仍是原世界、完整代次未丢失且选择未被其他操作替换，允许在清理阶段恢复原选择，禁止向已退役的实体写标志。

NativeBattle 在房主收到移动、攻击移动、巡逻或指定敌人攻击时，从本局已有的 UnitCommandSystem 读取 Dependency，等待原前置作业完成，核对系统、世界和启用状态。用这一个系统调用原版 CreateContext，复核返回对象的 System 仍是同一实例。临时读取原版 _selectedUnitQueue，检查数量和每个单位的完整本地实体代次，不改查询、不释放原版查询。创建上下文前后两次核验敌人和选中对象，按原签名调用 ScheduleParallelQueueCommandJob 并等待完成。只有一次调度和对应的全部成功回执可以确认执行。异常看 host-queue-failed 的阶段、序列、操作、数量和错误类型。绝不拿界面显示成功代替原版作业结果。

双进程和多人测试用替身实现原版上下文工厂与调度器，客机不提交原版作业。原版 CreateContext 在暂停和帧间是否能取得有效命令缓冲仍待实测，不能把房主正在操作的选择和鼠标位置直接用在队友的请求上。

NativeBattle 同时构造原版 UnitQueueCommand 和 UnitCommandSystem.EnqueueCommand。移动、攻击移动与巡逻使用无目标构造，攻击用房主本地的实际目标。以原版操作携带的队列模式决定是否追加，限速仍按编队参数处理。提交前回读 HasCommand、IsEnqueue、目标完整代次、技能和操作类型，并再次检查单位、目标可见性和世界。仍经 CommitQueued 的指令仅在回调内借用原版值。房主按序号记录 host-unit-queue，异常区分 order-mode-create 和 order-mode-readback。

两端发送的指令都按确认当刻的稳定编号办理。NativeSelection.WithUnits 在房主执行前等待当前作业，读取本机原有 Selected 标签，按完整本地实体代次只改变差集。仅读写原版已有且可启停的零尺寸标签，不增加、删除组件，也不改 UI 缓存。执行前检查完整选区，原版作业调用前另查系统自己的选中队列。结束时等待作业，逆序恢复已尝试的修改并重新核对原选区。出现异常查 host-selection-failed 和 host-queue-failed。若世界或结构版本改变则停止对旧对象写入。实机需确认 Selected 为可启停标签、客机与房主交叉操作后 UI 和镜头保持各自原选择。

## 新图原有的指令队列

WorldTransfer 按 v112 键 50 逐条解析组号、地点、目标引用、指令种类、技能和朝向。每个单位至多 128 条，总计至多 262144 条。房主从原始记录生成 CommandCheckpoint。双方从地图文件独立重读后核对内容和顺序，客机准备回调返回时再核对一次。原有指令由受限载入链恢复，不作为玩家新输入重发，客机禁止自行执行队列。

双方还会在 Hello 和 Ready 前对每个原始单位只读访问实际 UnitQueueCommand 缓冲，逐项核对命令类型、技能、组号、位置、方向、顺序和目标的本机完整实体代次。没有保存队列的单位同样不能凭空多出指令。核对结束释放临时 GetBuffer 闭合方法，进入战斗时释放开局目录。目标仅支持已登记的单位、建筑和农田。未登记的目标会停止开局，避免重放到其他实体。

观察房主 capture-queues、双方 opening-queues-verified、order-buffers-verified，失败查 map-order、opening-queue、opening-queue-target 和 order-buffer-failed 的 phase、id、index。-Scenario queue 在两端间传输两个有序样例，并验证目标替换、增删、调序和回调修改等失败路径。实际原版中 0 和 -1 暂按无目标处理，正值必须存在于地图引用目录。指令和技能的原始数值保留。仍需确认这些约定、空队列和队首状态、原版装载后是否保序，以及拾取物序号和其他特殊引用。暂不推断拾取序号。

## 开局实体的本局索引

两端在各自的 Unity 世界中复制原始 Entity 值，使用一个本局持有的 Unity.Entities.Entity 数组。开局映射关闭前按槽逐个回读完整代次。首次城镇同步后释放原始装箱和临时组件，单位、建筑和农田仍可在同一局查询。读取时检查类型、世界和代次，再由组件读取方核对 Exists 和当前版本。开局对象失效不会改查新出生对象。原生登记端仍需提供独立的 UnitGeneration 和 BuildingToken 核对。

-Scenario index 覆盖短数组、类型不符、错位、低位相同但代次不同、跨世界和销毁后访问。两进程日志中 opening-index-bound 应各出现一次，早于同步暂停。opening-entities-released 仅解除开局临时引用，退出时 opening-index-released 汇总读取次数。opening-index 表示本局索引校验失败。实际游戏中仍需核验 Entity 数组装箱开销和释放时机。

## 冻结时的两层战争迷雾

FrozenVisibility 在原生世界冻结后等待 FogMapDynamicDependency 完成，核对两个闭合 NativeArray 的类型、创建状态和格数，再通过 ToArray 和 Int32 数组的 Marshal.Copy 重载复制。已探索层仍须匹配随地图编码的 fogMapStatic。房主不接受适配器提供的第二套迷雾。

双方在 hello 和 ready 前分别回读已探索层和当前可见层。客机在 PrepareReplica 前保留独立副本。查看 capture-frozen-fog、frozen-fog-verified、frozen-fog-failed 和 failure，按 phase 与 layer 区分首轮不一致及等待期间漂移。只记录层名和格数。双端都不能靠补零或忽略长度差继续。-Scenario fog 用合成数据核对依赖任务、闭合类型、长度、释放、复制、世界漂移、载入改写和后续变化。静态字段、泛型实例、原生复制重载及计算任务完成时机仍待实机验证。

进入对局后，NativeFogSource 在房主模拟边界等视野任务完成，按 FogSender 实际访问的格子读取。每页覆盖 512 个协议区域，每个区域 112 格。两层分别保留当前页，跨运行库的传输数组按整页和尾页各复用一份。每次扫描结束立即作废两层页内容，不持有游戏 NativeArray 视图。发送额度、扫描位置和去重仍由原版联机协议处理。世界失效或复制失败终止本次同步。

-Scenario fog 另用完整页与 1,048,593 格合成地图，对照整图输入的发送器，连续 30 轮交替使用 1 和 16 个发送额度，比较版本、偏移、格数及两层内容。大图的 76 个包一致，单轮最多复制 458,752 个整数。这个数是替身记录的复制量，真实游戏的时间和内存开销待测。

客机在世界隔离且迷雾系统禁用时，通过 NativeFogView 上传初始双层数组。核对现有系统所属的世界、启用位、两个 ComputeBuffer 的身份、格数、步长及可用性。复制给原生地图和渲染缓冲区的数据来自同一份已核验数组。后续只借用变更区域的 GetSubArray 视图，按原偏移上传并回读同一区间。释放包装引用时不释放游戏持有的分配。绝不调用迷雾计算的 OnUpdate。

开局仅客机有 frozen-fog-uploaded，双方都有两次 frozen-fog-verified。开始后的 fog-publish 和 fog-apply 按版本和偏移对照。fog-system 表示系统被启用或换了世界，fog-buffer 表示缓冲区被换掉或规格不符，fog-upload 表示上传失败，fog-display 表示 CPU 地图回读不符。发生部分写入时停止会话并卸载，无本地修补或继续模拟。

离线测试检查空白客机收到初图、暂停中探索和失去视野、非零偏移及相邻格保护、错误上传和系统更换。只核对 CPU 回读、原生调用契约及模拟显存。真实 ComputeBuffer 布局、禁用系统后的刷新资格、渲染管线重建、小地图和实际画面待测。

## 部队和驻军目标偏好

原版 H 键走 UnitSwitchStateCommand。按 UnitStateCommandType 的枚举名称区分最近、最强、停止和坚守。优先级只在确认时展开塔内人员，与直接选中的部队去重。旧面板、空塔、无可用单位和预览事件不得产生操作。多人可以交叉改变同一支部队的偏好。

房主读取 UnitSearchFilterState，执行后核对实际值。初始及变更状态沿可靠 World 通道按单位发送 Defense 记录，版本从 1 连续递增。观察 `defense-commit`、`defense-publish`、`defense-apply`。客机只更新显示。当前假定原版操作在同一回调内可回读。若实机延迟生效，须在对应系统执行后再核对，不可提前回成功。仍需验证塔内父子关系、无筛选组件的兵种和原版按钮显示。

## 客机单位的位置和朝向

客机按本地完整代次找到实体，在模拟已隔离的边界复制现有 LocalTransform。保留 Scale，填入房主传来的位置和四元数。与场景载入器共用 SetComponentData 的精确 Entity 重载选择，排除同参数数量的 SystemHandle 重载。仅在本局内缓存闭合方法。调用前后复核原实体、世界与版本，重新读取全部七个数值及原缩放后才允许显示回调。

房主也会在普通暂停时刷新原版 UIUpdateHandler。必须先结束对齐且停在受控 Simulation 边界。调用前后核对当前世界与完整句柄，保留原启用位。此时没有指令生产者，界面自身不得发起模拟。正常推进时继续使用原有系统组。日志 host-hud-refresh、host-hud-disabled、host-hud-missing 和 host-hud-failed 适用于房主。双进程回归检查初次刷新、禁用和恢复。

客机每个有效模拟边界在状态同步和矩阵更新之后，单独调度当前世界已启用的 Systems.GameStateSystems.UIUpdateHandler 一次。这个系统负责原版界面消费者，保留托管更新拦截、世界版本与句柄核验。此时禁止确认命令。不调度 UIBridge、GameStateUpdateHandler 或经济与战斗逻辑。日志 guest-hud-refresh、guest-hud-disabled、guest-hud-missing 只在状态变化时记录，guest-hud-failed 中止本次调度。未确认具体消费者是否已注册及其选择数据是否齐全。TestNativeReplicaAccess 覆盖遗漏回调、重复、异世界和结构变化。双进程覆盖原版停用和恢复。

客机不调度原版模拟组。单位位置有新写入且暂停对齐完成时，客机在当前受控边界结束前仅调用已登记、原本启用的 Unity.Transforms.LocalToWorldSystem。通过 SystemHandle.Update(WorldUnmanaged) 更新原版世界矩阵。多次位置写入合并一次刷新。再次检查本局系统清单、完整句柄和所属世界，要求非托管拦截器仅放行这一次调用。系统缺失、被替换、停用、调用未经过拦截或重入都会关闭调度。这里不开放普通非托管更新。检查 transform-matrices 首次刷新和 transform-matrices-failed 失败记录。原版变换任务与渲染依赖顺序、父子物体显示仍待实测。

观察客机首次 transform-applied，故障查 transform-failed、transform-readback 和 stale-combat-entity。-Scenario pose 包含连续显示、代次漂移、写后实体消失、位置、旋转与缩放错误。TestNativeLoad.ps1 通过真实 CLR 反射调用替代重载。游戏中泛型预编译是否可用、变换系统是否刷新、插值和动画仍待验证。

## 受伤、治疗和原版血条

出生通知只提供候选对象。房主和客机核验本机实际单位的 ObjectId、Enemy、Dead、DelayedDestroy 和 LocalTransform，先复核实体与世界代次，再在客机应用可靠出生包内的首个显示状态，最后才允许确认。这样最后一台客机还未报到时，已经收到的单位也能在正确位置显示，无需自行开始移动。-Scenario birth 单独检查同帧退场、三人延迟确认、双方模板或阵营不符、位置写回失败。对照 spawn-native-mismatch、unit-fog-applied、spawn-position-applied 与 spawn-ack-queued。单位发现、实例化和删除已接入部分原版接口，仍需要完整的操作与显示登记。

客机载入地图后在唯一的 ApplyBaseline 调用内按映射核对原版位置、生命值、阵营、禁用与血条存在状态。只在这些内容一致时恢复尚未同步的 underAttackTimerEnd 和血条填充量，回读成功再登记。普通边界在此期间保持关闭，不能借此递归运行模拟。replica-display-bound 记录总数及实际写入数量，replica-display-failed 给出失败阶段。双进程测试以客机初始显示为零覆盖恢复，调度用例覆盖写入不生效、生命值改变和代次漂移。真实组件与写入时机待验证。

客机仅在本局已启动、模拟组边界隔离有效且本地步数为零时，从本地 PrefabsMapSingleton 查出生单位。完成作业后核对模板，释放查询后调用 EntityManager.Instantiate。登记前再次检查世界、类型、阵营、代次与模板标记。血条非空时需确认根和新血条在副本 LinkedEntityGroup 各出现一次，不能沿用模板血条。登记前把新实体直接复制到本局 Entity[]，每页 256 个。RegisterInfantry 只借用新实体完成登记。失败记录 spawn-create-failed 和阶段，交给原版卸载，避免销毁身份不明的实体。双进程核对 spawn-instantiated 早于可见性、位置和确认。模拟模板包含独立血条，真实模板层级、复制后的初始状态及安全退场仍待验证。

当新兵的 LinkedEntityGroup 只有两个成员，按顺序恰好是本地士兵和从模板新建的血条，且血条没有嵌套组时，客机在本局登记二者完整代次。血条占用本地编号但不能作为玩家的指令目标。解绑前后各读一次组，核对顺序、数量、父级和 BarFillPercent 组件。释放动态缓冲后只对根调用一次 DestroyEntity，逐个回读士兵及血条是否已经消失。关联组改变记 unit-retire-group，血条残留记 unit-retire-bar-live。复杂层级仍交给显示适配器。本机双进程用带血条的敌兵核对出生、受伤、退场与拒绝再次攻击，birth 补充血条与现有单位冲突、解绑后替换关联对象和删除后残留。真实模板是否采用这一层级及原版递归清除时机尚待验证。

原有单位由开局索引解析，新增单位按递增编号查本机创建时保存的实体。客机不再通过 ReadUnitEntity 另取实体，每次访问仍校验本地完整代次、EntityManager 和世界。可靠退场在同样的隔离边界二次核对模板与阵营。RemoveVisual 仅借用这次检查的原实体，须同时注销本机显示登记。对本局从模板创建的独立士兵和仅带已核验血条的士兵，先完成作业，再以 detachOnly 解除显示与选择。检查世界、结构版本、完整代次、模板、阵营以及关联组、血条和乘员等没有变化后，仅调用一次 EntityManager.DestroyEntity。开局单位和复杂关联物由显示适配器负责移除。两条路径都回读 Exists 并复核登记，若实体仍在则报 unit-retire-live 并结束，禁止重试。unit-retire-confirmed 限频记录 direct 和耗时，失败还记录具体阶段。退场成功后撤销新单位索引，本局不复用槽位。会话退出统一释放数组。日志 unit-retire-failed 配合 unit-retire-root、unit-retire-bound 或 unit-retire-boundary 定位原因，误绑、未解除登记都停止，避免重试误删。-Scenario birth 覆盖错误数组、错绑、退场模板改变与解绑失败。birth 另测解除登记后新增关联组、结构版本变化、销毁不生效与复杂关联物残留。真实原版选择解绑、实体销毁和复杂关联物的处理仍待验证，尚无大规模跨页实测。

出生、移动、暂停共用客机单位生命值写入。NativeBattle 仅在模拟隔离有效时操作本局已核验的单位根，使用房主的绝对值替换本机 Components.Health 副本的 currentHealth 并写回。回读时同时核对 underAttackTimerEnd 未变，不启动伤害、治疗或死亡处理。没有血条时仍要同步生命值。相同值不重复写入，零生命值也需等房主的可靠退场消息。DisplayUnit 不负责结算或代填生命值。

对照房主和客机 health-drop 及客机限频的 unit-health-applied。出生值须在 spawn-ack-queued 之前应用。unit-health-failed 记录编号、版本、房主时间和异常类型，结合 unit-health-missing、unit-health-readback 和 stale-combat-entity 排查。-Scenario bar 覆盖无血条、缺失组件、写入未生效、计时被改和代次失效。-ProcessPair 的合成模板生命值特意与出生包不同，验证客机按房主结果更新且没有本地模拟。实际 UI 读取时机、显示刷新及退出隔离后的清理待双机验证。

房主在开局首轮和 Components.Unit 的 GetComponentOrderVersion 改变时，完成作业后用本机 EntityQuery 和临时数组枚举单位。结构次序不变时不重查。登记过的对象不再次出生，跳过子物体、模板、建筑、失活和已在退场的对象。对新根核对本机模板、阵营、位置与生命组件。临时数组及查询必须先释放，登记前后复核默认世界、管理器版本和结构次序。RegisterHostUnit 只用本地实体和本局共用的编号分配登记，不能复制一个新兵或运行模拟。保留 CollectChanges 处理同一边界内出生和退场等瞬时事件。客机不扫描。两端都从各自保存的本机实体读取。映射失效时中止。

查询里缺少已登记单位时，房主取回开局或出生时保存的本地实体并核对完整代次。查询过滤、禁用或隐藏都不能单独证明死亡。原实体已不存在且 UnitGeneration 已解除登记，才沿用可靠退场和迟到通知去重。实体与登记冲突时报 unit-retirement-stale 并中止。未持有实体的瞬时事件依赖原始通知。真实延迟销毁和注销顺序仍待游戏内核对。

host-units-discovered 记录首轮、新增或退场时的数量、游戏时刻和耗时，host-discovery-failed 给出阶段。-Scenario birth 覆盖编号重用、缺组件和查询中途换代。双进程用合成单位列表先提供初始友军，随后加入新的敌人，核对房主只发现一次，随后从本机查询确认退场，客机从未执行查询。另有过滤仍存活单位、实体消失但登记未解除、退场通知迟到的离线用例。真实游戏需要核对该组件的版本变化、查询覆盖和大规模波次耗时，确认实际全局编号登记与同帧通知来源。

新建普通工地在房主首次采集和客机实例化时，把本机实际 Entity 值复制到本局的 IL2CPP Entity[]，每页 128 项。写入立刻按完整代次回读。后续显示、血量采集和拆除直接取回该值。原版开局对象仍使用冻结目录。释放的是存储位置，本局已经用过的网络编号和本地代次都不能再分配。不能从网络编号或模板重造本地实体。退出时释放所有数组。首次取得房主工地仍需游戏端提供实体，原版界面目标的登记和撤销也仍需游戏端完成。

房主在发布城镇版本前检查普通建造或拆除的原版结果。建造返回的编号必须对应本批新建的同一模板、朝向和有效实体。拆除目标须从登记中消失。对本局索引内的工地及完工建筑，房主还要查询原实体，核实它已经不存在或带有原版 Dead、DelayedDestroy。仅有 BuildingDestroyRequest 不确认拆除。失败时日志可查 construction-index、construction-retire-failed、construction-live、construction-unbound 和 removal-unconfirmed。中止本局，不能重试已经执行过的命令或把未核实的退款发给队友。这里无法撤回原版已经发生的副作用。实机还需要核对原版退款和销毁标记出现的顺序及时间。

房主按已完成的模拟帧轮询本局新建的普通工地和完工建筑。即使没有城镇通知，也能从 Health.currentHealth 发现受损和修复。每轮至多 8 栋，共用一次作业等待和同一结构版本。平时按数量每 50 至 500 毫秒轮转，帧号未变不重复采集。只缓存本局内部解码后的建筑记录，删除时移出轮转。遇到退场组件仍等可靠删除，不据此拆除或退款。变化时先收取原版事件，有事件优先处理，无事件才按原来的编号重新采集并附带库存和人口。不会重放购买。

玩家暂停后，房主分批复核这些建筑，等最后的城镇版本收到全员回执，再发送暂停帧的单位位置和战斗结果。日志 construction-poll 包含帧、批次、检查与变化数量、耗时及是否正在收尾。construction-pause、construction-pause-sampled 对应开始和采集结束，完成回执另看 pause-aligned。异常看 construction-pause-failed 及 construction-capture-failed 的 poll 和阶段。三人离线用例覆盖两位玩家先后建造、无通知损伤与修复、交叉拆除后仍可更新、九栋同时受损后分两批冻结。此路径只刷新已登记的普通建筑生命值，仍需原版提供出生、完工、拆除或战毁等事件。

普通工地及其后续建筑更新由房主在 CaptureTown 枚举结束后、批次入队前重读。核对本局完整代次、模板、阵营、平面坐标和朝向，采集 LocalTransform 的实际高度、四元数及 Health.currentHealth。已删除的登记不能继续存在。记录 construction-captured，失败记录 construction-capture-failed、阶段、对象、批次、耗时和异常类型。客机使用已登记的本地根，核实位置和方向后只在生命有变化时写回，保持原缩放和受击计时，construction-health 或 construction-health-failed 可定位更新。实际确认在 town-apply 之后。双进程通知用高度 0 和生命 50，合成房主实体提供高度 2.75 和生命 43 以及不同旋转。三人场景核对同一工地完工、受损和拆除。此处依赖游戏端提供变更通知、建筑实体登记、工地模型与施工状态。尚未验证实机事件覆盖、组件可用性和画面。

普通单体施工在客机按可靠城镇批次处理。起始建筑已有本地实体，田地、墙段、门和升级替换继续各自处理。新增工地在客机隔离且模拟步数为零时，以本地 PrefabsMapSingleton 查找房主确认的 ObjectId，完成作业后由 EntityManager.Instantiate 创建本地根。检查 BuildingBase、阵营、类型、独立血条和本地代次。按房主数据写入并回读位置、四元数、四向朝向和当前生命，保留缩放和受击计时。RegisterConstruction 只借用本机实体登记选取目标，PresentTown 接收更新，避免再生成一座。刷新矩阵计数含暂停中的建筑。失败停止本局，不向客机开放扣费或建造模拟。按 construction-placed、construction-create-failed、construction-place-failed 和 town-apply 对照建筑号、批次、阶段和用时。用 TestCoopSession.ps1 -Scenario construction 验证错误根、复用代次、缺组件、写回失效、结构变化和漏登记。真实模板是否具备这些组件、施工模型和进度显示、房主原生结算以及实际游戏端的登记和载入仍待接通验证。

客机为本局新建的普通工地保留本地实体、完整代次和模板号。无关联组且无血条引用的根收到房主删除批次后，在隔离边界完成跟踪作业，借用当前建筑实体复核类型、模板、存活和代次。UnregisterConstruction 只负责解除本地选取、面板与登记，不能写 ECS 或退款。复查结构版本、组件和目标已经注销，再调用精确的 EntityManager.DestroyEntity(Entity)，Exists 仍为真即停止，禁止重试。处理过的删除不再交给 PresentTown，但本批资源照常送达。LinkedEntityGroup 或血条引用交给显示端，回读登记是否清除，尚未验证子实体清理。construction-removed 应早于对应 town-apply。construction-remove-failed 标记 root、detach 或 destroy，construction-linked 表示交由显示端，construction-still-bound 表示显示后仍能解析目标。

房主按开图登记和全员确认过的出生名单采样，跳过未确认和已退场单位。出生、运动、暂停共用房主原版对局时钟，乘员等待也在登记出生前采样。普通状态与出生只保留本地编号和版本，位置、旋转、生命、血条、动画、显示隐藏、驻留和移动限制等从本次 ECS 读取。标记和可选值在每次采样重新建立，缺血条不将默认零写入客机。pose 验证组件出现及移除，暂停用例让本地登记丢失并要求中止。尚未接通所有原版单位的创建和退场通知、动画和渲染应用。新版未按旧版 NonUniformScale 假设写入缩放。

房主从本地单位的 Components.RawComponents.HideUnitInFog.Value 取得可见性，覆盖适配层原始标记。敌人缺组件、值越界时停止同步。客机创建后先按本地完整代次在同一单位上确认组件，再经 SetComponentData 写入并读回，成功后才确认出生。后续位姿和暂停沿用此路径，值未变化跳过写入。不放开客机视野计算、目标搜索、伤害或死亡系统。日志 unit-fog-applied 首次记录，unit-fog、unit-fog-readback、missing-fog 区分异常。pose 专项含缺失、越界、写入未生效和代次变化，-ProcessPair 核对首次出生与后续暂停的写入次数。实际原版组件范围、渲染器和选择系统仍需实测。

冻结和战斗共用 HealthBarReference.Bar 查找本机的显示实体。房主有原版条时采集 BarFillPercent.Value，沿用现有 StateRecord.BarFill。血条比例可能与当前生命值除以 100 不同。无引用时沿用既有采样，客机缺条或空引用时跳过显示写入。血条填充值只写客机已有的显示组件，不参与推算生命值。检查范围、目标存活、完整代次、类型及可选 Parent，写入前后复查引用和所属单位。与现值相同时省略写入。

观察首次 bar-applied、会话结束 barUpdates、失败 bar-failed 及 unit-bar、bar-readback。-Scenario bar 在接收初始暂停帧后再注入故障，覆盖错绑、父对象不符、换代、缺失组件和写回不生效。-ProcessPair 同时检查友军与敌军的独立数值。仍需确认真实血条创建时序、父级结构、泛型实例及渲染刷新，尚未安装游戏回调。

## 原版启动后的暂停核验

确认开局时先核对冻结帧和原版 elapsedTime，再回读 timeSpeed 与 lastTimeSpeed。只有客机运行了原版启动、模拟步数仍为零、时间和世界均未漂移，且速度仍是已识别枚举时，才允许修复被原版重设的暂停。只重写一次并立即核对。房主偏移、客机时间推进或读回失败时中止，不发 Ready。opening-pause-verified 的 restored 区分是否补写，失败查 opening-pause-failed 与 skill-clock-failed。-Scenario timer 覆盖重设速度、重设时间和写入未生效。重设条件是假设，实际是否发生仍待观察。

## 原菜单销毁后的客机隔离

原菜单存在时继续检查 inGame 和 inMapEditor。菜单已销毁时，必须已提交本次地图，并在 LoadNavigations 返回后成功复制本机实体映射、再次核对本次 LoadData 才能访问系统。每次还检查本地代次、客机身份、卸载状态、世界归属和各项拦截。映射之前先出现 PrepareSystems 仍会停止，需要实测顺序。已通过 TestNativeReplicaAccess 和双进程合成回环。

## 同一世界中的对局切换

Unity 的默认世界可能跨地图复用。客机通知启动完成前、双方开始处理对局前、每次模拟边界处理排队指令前和房主执行一步后，检查本端原版游戏是否仍有效。EntityManager.Version 变化时重新读取唯一的 GameRunningSingleton，核对完整实体代次和 BeginGameWorldUnloadingSingleton。两端编号各自保存，不互相比较。丢失本局后队列失效，关停时不得向替代世界补写暂停。首次绑定记录 running-world-bound，异常记录 running-world-lost 或 unexpected-unload。仍需实测原版在过场、暂停和载入完成后是否保持同一运行实体。

## 移动、攻击移动和巡逻

移动和攻击的目标已在命令中确定。为防止房主悬停的资源或敌军改变任一玩家的指令，房主原版队列作业在已完成前置作业并核对本机选择后，暂时将 GameState.RayState.Value 置为原版默认值。完成作业后恢复并回读，原值已空则不写。异常时等待已跟踪作业，不向替代世界或后来的新输入写回。日志 host-queue-failed 的 command-ray、restore-ray 和 order-ray-drift、order-ray-restore 用于定位。此处假设 Unity 主线程在一次同步调用中持有同一引用，其他作业不会并发读取。不同于旧版独立光标容器，真实接入前必须实测这一点。

决定部队如何排队的兵种分组和游戏每次分配的指令编号分开处理。房主通过本局检查后，在原版移动或攻击命令构造之前等待已跟踪作业，使用 FormationEnvironmentContainer.GroupId 构造本机 GetGroupIdJob 并调用一次 Execute。假设旧值非负且执行后恰好加一，排入原版队列前重读。不同步时记录 order-group-drift，停止提交。host-unit-queue 包含 group。后续失败不回拨编号。客机既不分配也不上传该编号。原版构造、作业时序和编号规律待测。

两端的分组都取自本局 FormationEnvironmentContainer.SubGroupMap。按本地已注册的存活单位找兵种 ObjectId，按兵种去重再查。沿用原适配器的 TryGetFirstValue 语义，存在子分组取首个分组，不存在时用原兵种。新版键、结果均为 ObjectId，第三个参数使用原版泛型迭代器。房主准备前后核对收到的完整分组集合。日志 formation-world 和 formation-missing 用于定位本机容器失效。尚需核实 IL2CPP 泛型装箱和引用参数。

在确认时框选多兵或拖拽朝向，移动、攻击移动和巡逻可直接读取本机 FormationEnvironmentSingleton。按 PriorityMap 顺序只保留所选兵种分组，读取 AlignUnitHashSet、FormationFactor 的宽度和人数基准、FormationDensity。仅复制数值，不保留原版容器。队形缺失或无效时拒绝这次命令，不能按房主当前选中对象重建。日志 formation-captured、formation-unavailable 分开限流。框选专项在同一批士兵上交替由客机与房主下令，确认后马上改变本机选择与宽度，核对主机接收的朝向和完整队形。原生泛型实例、作业完成时点和游戏中的操作仍待验证。

单兵直接点地时若原版未给出编队预览，双方从本机已绑定的存活友军读取当前分组，并再次核对实体代次。单人宽度和人数均为 1，密度暂用 0.5，待实机核对。拖拽朝向、多选和未解析的分组不做推断。双进程回归在冻结时依次从双方原版命令替身点地，恢复后房主按已确认的路点顺序推进替身坐标，客机仅接收。该检查未覆盖原生寻路、入队作业或游戏界面的实际输入拦截。

三种原版指令分别使用 ForceMove、AttackInMove、Patrol 枚举，沿用 Replace、Append 和 Limited 模式。双方可以交叉指挥同一编队。房主在 PrepareMovement 中检查队列容量和可达性并取得原版组号，再用 UnitQueueCommand.Create 末尾两个参数都为 float2 的重载生成命令值。回读组号、类型、None 技能、空实体、目的地和拖拽朝向。准备与构造后都复核队伍成员和编队分组，替换和追加均由房主直接调度，限速模式还需 CommitQueued。仍需游戏端提供导航和容量检查，枚举含义、原版寻路和编队效果待实测。

按玩家和序号对照 movement-submit 与 movement-commit，另有 tick、模式、位置、方向、分组数和结果。日志独立限频。异常查 movement-create 和 movement-readback。-Scenario input 模拟原版工厂返回错误和中途换组。-Scenario production 在三端逐项比对 12 次指令的来源和参数，包含房主拒绝的编队不匹配请求。

## 目标攻击

房主根据已登记的敌方实体读取生命和当前位置，获取原版组号并调用 UnitQueueCommand.Create。提交给执行器之前，回读新建值的完整目标代次、组号、Attack 类型、None 技能和目标位置，再核对可见性、目标阵营和指令发起单位。异常查 native-attack-failed 或 attack-readback。-Scenario input 使用替代工厂注入六种不一致并检查零入队和对象释放。原版写入执行器、攻击时机与游戏内伤害仍待实测。

## 原版选择和指令确认

客机在全员进图且城镇基线确认后，主线程依次读取原版 PlayerInputSystem、UIInputHandler、ObjectSelectionSystem。原版暂停时仍读输入，暂停对齐期间暂缓。三个系统必须都已启用，系统清单、世界和实例与原生调用一致，每个系统只允许一次 Update，缺少回调、重入、越界或切换世界会中止。任一停用时保持原状，跳过整个输入批次。客机不执行原版指令处理器、命令缓冲回放、模拟组或伤害系统。仅在已核实的输入回调内允许同步复制操作，三次更新完成并再次核对世界后才提交。

双方调用原版确认回调都要传入正在执行的 UIInputHandler 实例。客机使用本次已准许的第 2 个输入系统实例，原始采样、选区更新和 HUD 都不能确认。读取借用的事件实体前先核对来源，入队后复查同一回调仍有效。首次成功入队只记录一次 original-input-queued，包含角色、局号、帧和耗时。该记录只表示已接收本机意图，建造或拆除是否生效仍见房主回执和双方库存。双进程验证两端都能从第 0 帧开始操作，并以空实例、原始采样系统、选区系统检查误传来源时不会读取事件。

guest-input 记录本机启用位，位 1、2、4 分别对应上述三个系统，只在变化时限频记录。guest-input-failed 记录本机帧与异常类型。TestNativeReplicaAccess 核对方法、实例、顺序及隔离，TestCoopSession -ProcessPair 在这一窗口内测试暂停、倍速和攻击。原版三个系统的依赖顺序、作业完成时机、确认拦截与实际选择效果待游戏核实，不能由测试替身推断。

房主在第 0 帧和普通暂停时不会调用原版模拟组。由 NativeLaunch.ReadPausedInput 核对本局三个原版输入实例、系统句柄和启用状态后依次调用，只有正在执行的 UIInputHandler 可以交接模拟操作。停用任一系统就跳过这一批，暂停对齐期间也不采样。若本次边界已单独处理输入又收到恢复，下一次边界才重新调用原版模拟，避免同一轮读取两次点击。日志 host-paused-input 的启用位与客机相同，暂停确认带 hostPaused。实机需要验证暂停期间原版输入能否完成作业和交出临时事件。

房主在原版模拟内收到确认时，必须同时传入实际的 UIInputHandler 实例。只有 HostFrameGate 正在调用原版模拟、来源与本局已有实例一致、系统已启用并且独立输入拦截在位才接收。只复制意图，下一次边界才由房主队列执行。ui-confirm.hostStep 为真时，对照同一 Serial 的 ui-command.tick 应增加 1。双进程测试由客机先选最强目标，房主在运行时再将同一单位切回最近目标，双方看到相同的三次偏好版本。

两端都可用 `NativeLaunch.ConsumeConfirmed` 交接原版按钮或快捷键已经确认的操作。游戏适配器要先截住本地执行，再在主线程、帧写入窗口外、命令实体有效期间同步调用。传入原版 World、递增事件序号、面板版本、命令实体、建造和编队预览。Queued 表示已经排队，Suppressed 表示拒绝。两种返回都要阻止原版处理器再次执行。命令实体默认由拦截方回收。预览和本地选择操作不走模拟入口。

只有原版最后一个生产者在所有作业结束、独占且已移交本地临时实体时，才能传入 `ownsEvent:true`。严禁按网络编号或遍历世界推测所有权。联机层在复制前后核对本地代次、完整实体标记、结构版本、唯一操作类型及组件总数，拒绝映射到单位或建筑的实体。选择查询已释放后，已入队和被拒绝的事件都由原版 EntityManager.DestroyEntity(Entity) 消费，核对 Exists 并采样 ui-command-retired。回收失败会清空待发队列、停止会话并记录 ui-retire-failed。独立进程使用合成实体检查双方消费顺序，原版独占时点与 GetComponentCount 是否排除实体自身还需要实测。未安装原版拦截前不启用。

`NativeCommand.AtDispatch` 从现场读取命令实体。`NativeSelection` 在本次回调所属的 EntityManager 中查询 Selected，使用 Unity 的 Temp 数组读取完整实体编号。逐个检查存在性、代次和重复项，再映射到本局稳定编号。空选择和过大选择都不会分配实体数组。查询中长度或管理器版本变化时立即停止，先释放数组再释放查询。

确认后只保留已解析的值，帧间队列最多 64 个意图。下一模拟边界和现有时间、指令请求一起按顺序交给房主，解散仍按整次点击预留批次。两条路径复用事件序号，保留最近 256 个命令实体的完整本地代次以防止改序号重投。队列溢出同样消耗事件序号。查看 ui-confirm 的 queued、depth 和 reason，再按 Serial 对照 ui-command 的实际提交结果和网络序号。日志限频，排队或提交均不能代替房主的执行回执。

这个入口只用于确认当下。延迟事件必须带确认时已复制的本机编号，不能临时重查当前选择。原版拦截点仍需接入，需实测 Selected 标签在命令产生前后的时序。离线验证覆盖三端不同实体编号、传输中换选、查询漂移和清理。

## 器械乘员

新图 v112 键 52 的单位与乘员关系同键 16 的居民、所属单位和预制体交叉核对。选取有 isGhostCitizen 标志的居民进入两端本地实体索引。在 Hello 和 Ready 前按原版 GhostCitizenReference 只读缓冲逐人核对完整实体代次、Citizen、ObjectId 以及 GhostCitizen.rootUnit 的反向关系。不同进程的本地编号可以不同。当前只接受友方单位持有居民的关系，每组最多七人。没有证据的单位持有其他单位场景保持拦截。建筑持有的记录不作为器械乘员。

第一批城镇记录以可靠 Resident.CrewOwner 表达同一关系，允许居民有住所，禁止同时在建筑工作。归属丢失、换人、换预制体或器械先于乘员退场均停止同步。客机只消费完整版本，不开经济和死亡结算。-Scenario crew 覆盖断链、跨端编号、代次变化、重复、超员和错误首批居民。日志按角色和阶段对照 crew-buffers-verified、crew-buffer-failed、crew-publish、crew-apply、crew-rejected 与 crew-retirement-blocked。原生乘员标志、加载时序、人物外观以及战斗中动态乘员变化仍待接入或实测。

### 新训练的器械

居民记录与刚出生的器械可能由不同回调采集。若异步城镇变更先报出新归属，房主暂存这一整版的独立数据副本，继续处理心跳和可靠出生，等待全员确认。等待期间不执行下一步模拟、命令结算或对外发布半版居民。若当次没有实际出生、归属指向已退场的单位、出生确认为敌人或召唤物、超时超过 30 秒，则停止会话。命令本身的已执行结算不使用该等待路径。

房主由 ReadCrewCitizen 取得登记过的居民实体，校验完整代次、预制体、双向关系及原始缓冲名单。允许此前已有居民加入刚出现的器械，禁止把已占用的人直接换到另一台器械。仅在乘坐期间持有本地盒装引用，解散或退场后释放。客机收到可靠出生并确认后才会接到带乘员的城镇版本。

对照 crew-birth-wait、spawn-all-ack、crew-bound、crew-birth-ready 与客机 crew-apply。失败查 crew-bind-failed 和 crew-birth-timeout。-Scenario crew 包括三人延后最后一端、同帧出生、后到乘员、缺失登记、重复实体及其他队友解散。原版出生与居民采集时序、ReadCrewCitizen 适配以及器械预制体能否按现有单位类型显示仍需游戏核对。

### 器械战毁

房主将同一器械中消失的居民和幸存的居民一起提交。幸存者须保留身份、解除 GhostCitizen 并出现在这一版。死亡者须已被原版移除或带有 Dead。还要用原版器械的完整代次核对它确已死亡或移除，单独丢失本地登记不能算作死亡。战毁不会调用解散和退款。房主等全部客机确认居民结果后发送器械删除，再次观察到同一条原生移除时不会重复删除。

对照房主 crew-loss 和客机 crew-detached 的 revision、dead、survivors，再查 crew-release-acked。crew-detached 也会出现在正常解散。crew-loss-failed、crew-outcome、crew-retirement-blocked 表示名单不全或原生状态不一致。-Scenario crew 包含原生死亡标志、完整移除、幸存、错误移除、假死、失效解散等路径。当前假设城镇采集能在器械退场时提供同一轮完整名单，未确认真实游戏的延迟销毁和乘员结算先后。

### 器械解散和退还人口

原版 UnitDisbandCommand 对两端走同一条队列。房主按已确认的乘员名单逐人读取原实体、预制体、GhostCitizen.rootUnit 以及器械上的 GhostCitizenReference 缓冲。若原版禁止解散、乘员未登记或人口报价不符，不执行。成功要求原版空闲人数增加一名驾驶员加所有乘员，六种资源按实际报价只变化一次。驾驶员应创建一名新居民，乘员应保留原身份并解除标记，全部在同一版城镇更新里出现。收到全部客机对该版的回执后，房主才发送器械删除。原命令回执和已完成的删除分开核对。

对照 crew-disband、disband、crew-release-acked，核对 id、slot、序号、人口与版本。crew-native、disband-population 和 crew-rejected 表示原生双向关系、人口或人员名单异常。失败时即使原版已执行也不能假定回滚或重发。-Scenario crew 和 disband 共用解散用例。双进程原有建造和战斗场景使用一名乘员，同时检查五个城镇版本。

仅适用于已完成双向乘员核对的友方器械。驾驶员新建、乘员保留实体、同步解除标记和即时返还空闲人口均为适配假设，真实执行和解散动画待测。

## 普通人类士兵解散

仅消费原版确认后的 UnitDisbandCommand，原版长按和取消仍由输入拦截器区分。整次选择先去重并核对队列容量，按 p103 每批最多 96 人发出，每批独立回执。房主逐个检查军籍、生命、驻军及原版 disbandDisabled，按原版报价处理一次人口和资源变化。混合选择可返回部分成功。新居民以独立编号登记，旧士兵通过可靠删除退场。新居民不沿用士兵的选择或编队标记。客机只接收城镇与部队结果。

`disband` 记录请求者、序号、版本和数量。disband-population、disband-resident、disband-binding 分别表示返还人口、居民登记或单位移除异常，均须停止同步，不能盲目重试。普通士兵按一人结算。未登记的乘员缓冲、驻军、召唤物及特殊阵营结算仍受保护。原版是否在本次回调内完成退场、释放人口和创建有效居民仍需实测。

## J 键战场标记

双方按 J 使用当前鼠标地面坐标。输入框、界面、小地图和地图外部会拦截标记。每个玩家每秒最多一次，保留最后一次，按真实时间显示六秒，暂停也能用。沿用旧版 PingWire 和可靠 Control 通道，房主只转发房间成员本人发出的有效请求。客机收到房主回送后显示。标记不占指令队列，也不参与心跳、视野或伤害计算。

`ping-send`、`ping-receive` 和 `ping-dropped` 记录发送者槽位和序号，无坐标或输入内容。`ping-disabled` 记录不可用的阶段和异常类型。相机暂时消失或者转到背面会隐藏标记，显示故障不影响转发。离线测试用合成相机和 uGUI 调用，实际 HUD 使用按槽位着色的十字和感叹号。游戏中的主相机、全屏叠加层缩放、亮度和遮挡还需确认。

## 指定友军治疗

双方原版 UnitCastHealCommand 都走 HealTarget。部队和驻军选择先按显示版本展开到固定单位，再由房主检查友军目标、生命、治疗者组件和执行时身份。混合选择只提交可用治疗者。按原版参数保留替换、追加和受限队列模式。原生代码用四参数 UnitQueueCommand.Create 构造 Cast / Heal，核对本机目标的完整编号、技能、操作和组号，临时对象只在提交期间有效。

`heal-queue` 是施法排队结果。两端的 `health-gain` 只记录房主实测生命值和客机应用值的增加，可能包含其他恢复来源。队列与生命值分别限流，汇总中 healthGains 是本端观察到的变化次数。丢包或快照合并时按最终数值比对。构造、回读或回执异常分别记为 heal-create、heal-readback、heal-receipt。

`PrepareHeal` 和 `Commit` 的原版执行器仍待接入，需确认治疗范围、职业限制、队列空间、塔内施法、冷却与满血行为。离线三人测试中的两次各 15 点来自合成执行器，插件不直接替原版添加血量。

## 主动技能和自动治疗

冻结的 v112 键 19 提供 sessionTime.elapsedTime，双方在 Hello 和 Ready 前读取同一世界唯一的 CurrentSessionTimeSingleton 核对，载入后客机不再读取本机计时器。房主每次模拟边界取一次经过时间供全体技能和自动施放回读使用，管理器结构变化时重新查单例并核对实体代次。禁止时间回退、无逻辑步时计时前进和非有限值。浮点秒数只用于技能时间，暂停对齐仍用原版调度器已完成的步数。

-Scenario timer 验证非零开局时间、时间缩放、暂停、换代、丢失或重复的计时实体及技能到期重用。日志看 skill-clock-verified、skill-clock-failed、map-time、skill-clock-binding、skill-clock。需实测原生载入何时恢复经过时间、暂停期间是否稳定，以及场景切换时单例的生命期。

双方都可从部队或驻军选择发起 MassHeal、Berserk、Rage、LastStand、Speeds、HorseDose、ExplosiveArrows。自动治疗将显示状态转换成明确的开启或关闭请求。同一时刻两人都要求开启时，房主只写一次。房主核对本机组件、被禁用的技能、公共冷却和每项技能的持续时间。自动治疗必须再读回匹配的状态。实际范围、资源与目标选择等原版条件仍由执行器核对。

沿用可靠 World 通道的 Skills 记录。每个友方单位独立编号，从版本 1 起连续应用。出生确认后才会发送，退场后不能再应用。主机按部队采样轮换检查变动，操作后优先刷新。状态不变时不重发，技能被移除时清空客机显示。客机不能执行技能或推进计时。日志按单位和版本对照 `skills-publish` 与 `skills-apply`，再查 `skill-commit` 的 selected、unchanged 和 applied。错误原因见 skill-clock、skill-revision、skill-mask、skill-readback 和 skill-receipt。

离线已覆盖三方交叉操作、并发开关、暂停与恢复、失效和失败回执。原版 UnitAutoCastCommand 的参数暂按 Heal 枚举值识别，未知值拒绝。技能时间字段暂按剩余秒数换算成房主模拟截止时间。仍需在游戏核对参数、计时单位、原版施法及冷却 UI，实际写入和显示由待接入的 INativeMapWorld 提供。

## 共享库存和原版资源容器

房主在初次同步时读取 Utility.ResourceUtility.EntityContainer，核对 IsInitialized 和六个原始实体。食物、木材、石料、铁、金币和灵魂各自按当前世界唯一的 Current 组件查询，再与原版容器对应。每次发布、扣费或退款前后，在同一世界版本内读取 value、valueContainer 和每日收支。可用数量由原生 CurrentAmount 计算。读取完再复核容器、实体存活和完整代次。原版执行前检查余额，执行后核对实际变化，不追加扣费或自动重试。

开局双方确认库存后，房主每半秒复核人口及六类原版库存。若没有城镇事件，采集、消耗和每日收支变化也能触发同一可靠批次。探测值只用于比较，发送前在城镇记录取完后统一重读。记录 town-counters 的 resources 按上述资源顺序从低位标识变化，people 表示人口变化。测试覆盖无事件变化和失效实体，客机没有独立采集或结算。

双方建造和拆除都由房主在调用 QuoteTown 前采集六种库存。报价返回后、处理任何接受或拒绝结果前，逐项比较 CurrentAmount 与原始值、容器值、每日增加和每日减少。只有报价期间完全未变才可沿用该余额执行。执行后照常核对净扣费或退款。一次报价多读一次库存，空闲帧不增加工作。若已发生写入则停止对局，不再执行、不发布该次更新、不补写退款，避免重复结算。无法撤回报价过程中原版可能已经做出的更改。

检查 construction-quote-changed 的 slot、Sequence、build、resource、field 与 amount。field 为第一个变化的原始字段序号（0 至 3），只有可用量变化时为 -1，amount 表示 CurrentAmount 是否变化。失败分类为 site-quote。construction 用房主建造、客机交叉拆除、只改收支和报价拒绝时扣费四个合成故障验证不会再次结算。原版的配方报价、建造和拆除执行仍需要真实适配器。

房主应有且仅有一次 stock-bound。stock-failed 的 phase 区分 poll、publish、before、quote 和 after，resource 指向具体资源或整个目录。两端按相同城镇版本对照 town-publish 和 town-apply 的六种库存。-Scenario stock 注入资源目录替换、查询结果不唯一、缺失组件和错误结算，复用三人暂停建造与交叉退款场景。原版实体是否始终唯一、延迟结算、资源上限、人口、原始配方报价和执行器仍需游戏侧核验。

## 空闲居民与人口不足

由房主进程读取同一世界 GameStateUpdateHandler 的 _unemployedCitizensQuery。调用 EntityManager.IsQueryValid，按原版过滤结果 CalculateEntityCount，复查系统实例、世界、管理器版本和查询有效性。只借用系统持有的查询，不释放原查询，不用 UI 数值做结算。建筑或单张训练订单有 peoplePrice 时先检查可用人数。普通士兵解散前后核对净增一人，失败不能增加。资源扣费和模拟仍走房主的原版执行接口。

-Scenario population 检查两端建造、训练人口不足、恢复空闲后重试、失效和替换的查询、系统及世界变化。查 population-bound、population-short、population-failed 或 population-binding。仍需实机确认此查询与原版征兵、疾病、工人调度的可用人数规则是否一致，以及解散后的查询刷新时点。客机人口栏的原版刷新仍待实测。

### 人口栏与资源包

工作区的可靠 World 通道使用 DNTS 版本 1 封装原有 Resources 终包和总人口、容量、空闲居民三项界面值。原有 Core 包内容不变。两端需使用同一构建，旧的单独资源包不能结束新版城镇同步。Ready 之后若先收到 World 终包，仍按同一规则入队，暂停确认前不写界面。拒绝客机伪造、错误通道、过期会话、负数和缺失的资源记录。允许住房损失后的超容量显示。仅人口变化时，房主最多每半秒检查一次是否需要发布，常规结算直接随本版发送。

房主从 GameState.CommonState 读三个显示字段。客机在隔离边界复制本机结构，原有字段未变化时只改人口三项，写前后比较整个装箱值。未变化时不写。计数用于显示，实际消费仍依赖原版查询。-Scenario counts、TestLaunch.ps1 和 -ProcessPair 覆盖人口单独变动、暂停时共享建造、资源与人口同版、旧包及错包、局部字段被覆盖和漏写。查 town-publish / town-apply 的 Total、Capacity、Free 和 population-display。实机仍需核对 CommonState 刷新时机、静态写入导出和装箱值相等比较。

## 客机原版资源栏

客机只在受保护的模拟边界、通过城镇版本和对象核对之后更新 GameState.ResourceState。将每种资源的四个整数复制到临时值，调用原版 CurrentAmount，得到资源栏总量。保留本地容量和其他阵营的数值。写回前核对原始副本未被改动，写回后重读所有 14 个字段。失配时不确认本批。客机不访问 ResourceUtility.EntityContainer 或运行资源结算。

-Scenario hud 注入字段类型变化、提交前竞争、写入无效、容量被覆盖、后续建造更新错误。-Scenario stock 还会交叉验证房主库存。两个原始数值在测试中刻意相差 7。首次更新应仅在客机记录 stock-display-bound，失败查 stock-display-failed 和城镇版本。游戏运行库是否导出 il2cpp_field_static_set_value、原版总量的含义、UI 刷新时序及容量显示仍待核对。正式入口未接通。

## 市场与飞艇

`MarketDealCommand` 读取本地交易窗口的类型和卖出数量。只支持原人类市场的食物、木材、石料、铁和金币。客户端的预估收入不参加结算。双方使用同一房主报价，检查目标市场、施工状态、原版交易条件、飞艇是否可用、当前库存和卖出数量。扣费后同步交易及共享库存，原版实际卸货再更新库存。重复交易开关使用明确的目标值，多人同时开启不会触发第二次反转。

`market-commit` 的 op 区分交易和设置，repeatEnabled 表示执行后的开关值。按城镇版本对照 `market-publish`、`market-apply` 和资源记录。market-quote 表示原版报价与卖出意图矛盾，market-settle 表示成交记录缺失或不符，均不得自动重试。合成场景中面板预估 999，房主实际成交 5 木材换 3 石料，只有卸货后才能见到这 3 石料。

真实适配还需确认原版 UIState 读取时点、确认命令是否仍保留打开状态、市场建筑识别、汇率及飞艇原生生命周期。当前执行器约定每次成交立即提供唯一权威市场记录。卸货动画、自动续单和在途拆除的实际时序待测。

## 地面资源拾取

拾取目标需同时存在于本局登记表和本机 ECS，原版实体必须带 PickableResource，且完整代次仍匹配。地面物品复用可靠 Pickable 和 PickableDelete，随同城镇库存版本批量应用。物品更新需保持原版类型、资源类别、子物体数量和时间顺序。已删除编号禁止重用，普通地面拾取不处理任务物品。玩家没有物品归属限制。

两端以 Pickup 提交目标和选中部队，保留替换、追加和受限模式。原版队列已有同一目标时拒绝重复派遣，取消后任意队友可重新派遣。入队必须不改库存，只有后续房主模拟能触发正式删除和到账。按序号查看 `pickup-queue`，按城镇版本比对 `drop-publish`、`drop-apply` 和共享库存。队列回读或库存异常立即停止。

仍须核对原版点物品时具体使用的命令，当前识别带实体目标的 UnitMoveCommand 和 UnitAttackCommand。原版按键、队列认领和取消的真实回调、自动拾取及动画未验证。开局 PickableResourcesSaveData 没有独立引用编号，实机还要绑定已加载物品并排除重复生成。客机不能运行 PickableResourceSystem。

## 新图开局的法术状态

已移除游戏侧提供整份基线的 CaptureSpellBaseline。由会话在冻结窗口内创建 MapReplica，填入原版指令、显示、法术和迷雾。当前新图按第一次玩家施法之前冻结处理。房主采集时，双方 Hello 和 Ready 之前，从同一世界和实体管理器版本查询陨石、陨石雨目标、死亡射线、法术效果、召唤任务及召唤点。六项都为空才接受空 SpellCheckpoint。接收文件验证后、进入 PrepareReplica 回调后再次核对法术记录。首个城镇版本允许法术参数，不允许凭空出现活动射线和特效。正常开局后沿用共享施法流程。

-Scenario opening 覆盖真实查询调用路径的替身、查询故障、版本漂移、准备前迟到的施法、载入回调改写和首包注入。查 opening-spells-clear、opening-spell-failed 和 opening-spells，按阶段、组件与数量定位。原版查询默认过滤范围、各地图是否自带进行中的法术仍待实测。如有未结算法术，当前停止开局，尚未实现从该状态恢复持续效果。测试不再给已移除的回调注入整份显示、指令和迷雾。

## 全局法术与队友共享操作

双方从 CommonState.activeSpellType 按枚举名称读取陨石、治疗、召唤和死亡射线。SpellCastCommand 只提交地面坐标，不携带部队选择或价格。选择法术和预览不收费。死亡射线活动期间，暂按 SpellTargetMoveCommand 移动目标、再次确认固定和 SpellCancelCommand 取消处理。该对应关系和合法坐标仍须实机核验。射线的 Owner 只记录首次施放槽位，队友都能操作同一编号。固定后不接受拖动，结束的编号不得重用。旧页面、过期射线和重复请求在执行前挡住。

游戏侧 CaptureTown 在可用时提供 GlobalSpellState 的初始状态，并在施放、控制、到期和科技变化时回报。新法术由房主 QuoteTown 核对解锁、状态、位置和真实价格，ExecuteTown 只执行一次。移动、固定和取消不带价格。房主核对共享库存变化及唯一状态回执，从 SpellsSettingSingleton 读取研究后的五个参数。死亡射线还核对新编号、坐标、固定状态和初始槽位。World 通道把状态与同版库存一起交给客机。查看 spell-commit、spell-publish、spell-apply、stock-mismatch 和 spell-settle。

-Scenario spells 覆盖三人交叉操作、原版标签与枚举、资源不足、迟到取消、错误扣费和回执异常。测试使用替身报价与执行器。普通法术的扣费和状态回读不能证明实际伤害、治疗、召唤或特效生效。仍缺真实执行器、施法及结束时序、施法目标显示和场景对象绑定。

### 法术特效及原生射线回读

同一城镇版本的 SpellVisual、SpellVisualState 和 SpellVisualDelete 按可靠 World 批次处理，库存记录结束该版本。特效编号与单位、建筑和掉落共用保留表，删除后不回收。两端先查本地特效目录，核对弹道来源、预制体和时间，禁止同版重复变更或向已删除对象补发更新。客机只创建显示对象，不触发原版伤害和计时。游戏侧需提供 KnownSpellVisual、SpellVisualToken、ReadRayEntity 和 PresentTown 的真实绑定。

暂定 DeathRay 的稳定编号就是持续特效编号。开始、控制和取消时全局状态和持续特效必须在同一版一致。原生射线暂限没有父节点的根对象，两端按本地实体完整代次回读 ObjectId 和 LocalTransform.Position，房主另读 DeathRay.isFixed 和 timeToEnd。当前按后者是剩余时间、根位置等于目标点处理。真实时间单位、根位置含义、加载时已有特效、发射物和退出时序仍待测。与实测不符时保留门禁并按真实语义改适配。

成功交接后对照 effect-publish、effect-apply 和 spell-commit。目录、生命周期或编号冲突查看 spell-visual。射线原生回读失败查看 ray-readback-failed、ray-entity 和当时的城镇版本。-Scenario spells 包含交叉控制、移除、非法复用、计时和坐标漂移，以及实体失效或替换。

### 召唤步兵

房主在既有可靠出生流程读取原生 Summoned 标记，保持该实体整段生命周期的解散限制。退场时先清标记也不能返还居民。客机只接收出生、状态和一次终止删除，不启动计时。初次生成和到期仍由房主的原版系统通过 CollectChanges 报告，不根据施法请求自行生成单位或猜测寿命。

-Scenario summon 从客机暂停施法开始，另一名客机恢复，房主报告出生。三人轮流指挥同一支部队，清除标记后再尝试解散，最后核对共享库存、人口、到期删除和旧指令。查看房主 summon-born、summon-retired 及两端 spawn、retire。当前只覆盖符合原有无乘员、无父实体步兵约束的新增单位。真实预制体和原生生成时序待测。

## 城门、维修和自动维修

GateToggleCommand、GateAllOpenCloseCommand、BuildingRepairCommand、BuildingAutoRepairCommand 和 AutoRepairGlobalCommand 都从原版确认事件进入。单门按正在前往的状态取反，多选在全部已开启时关闭，否则统一开启。全图开关按 GateParameterType 的 Open 和 Close 取值。全局操作不依赖当前选择。请求携带绝对目标，两个客机同时开门只执行一次。不同玩家可交叉操作同一建筑。全图开门只作用于本阵营已建成的城门。

暂按 GateVisualState.Flags 的 1、2、4、8 位值表示存在、已开、移动中和正打开。BuildingManagementRecord.Flags 的 32、64 是单栋维修和自动维修，128 用于全局自动维修。房主从 CommonState.globalAutoRepairOn 核对原版开关。维修核对原版此次立即收取或实际可退的报价，后续消耗继续由房主模拟。更新缺项、方向错误或账目不符会终止交接。两端比对 building-control、gate-publish、gate-apply、management-publish 和 management-apply，失败查 building-control-mismatch。

ReadBuildingEntity 按本地登记表提供完整实体。已接双方 EntityManager 与原版 GateState.opened、OpenCloseGateProcess.toOpen 和 time 的回读。暂按 time 等于同批 ProcessTime 处理。房主还读 Enemy、InRepair 和 AutoRepair 标记，先核对可操作阵营，回执再核对实际维修状态。客机不需要维修模拟标记。对照 building-readback-failed 和 building-entity 定位版本及建筑编号。真实游戏仍缺实体登记和 UI 绑定，原版标记生效时点及门动画时间单位待核实。

-Scenario maintenance 覆盖同时开门、旧选择、跨玩家撤销、余额不足、暂停、多选及异常回执。合成报价与动画标志只验证联机契约，游戏的操作参数、原版执行器、价格、动画时序和显示仍待实测。

## 驻防原版回读

房主每次收到本机新的完整驻防状态，在对外发送前读取原版 TowerPlaceReference 和 PlaceTowerReference，核对建筑与塔位对象的双向绑定。再按实际 PlaceElement 缓冲区逐个核对空间位置、占用单位的完整本地代次、PlaceElementsMetadata 记录的兵种尺寸和人数。最后核对士兵 UnitOnTower 的 PlacesHolder 与 PositionIndex，离塔后不能再有旧驻防标记。不同塔不能共用同一个位置对象。客机只使用可靠的整批驻防记录，禁止独立运行驻军模拟。

日志查 tower-frame、tower-verified 和 tower-readback-failed。-Scenario garrison 包含三人操作同一士兵的进塔、换位、转移、出塔和九类房主回读故障。假定原版槽位从零编号，位置坐标系及兵种尺寸枚举与协议相同，命令结算后当批可见。真实组件时序、预占位置、合并城墙塔位和原版建筑面板仍待实测。

## 城墙连建与共享模型

新图的 v112 键 35 wallMergeSaveData 先按两端建筑引用建立无向边。拒绝重复、反向重复、自连和越界坐标。两端独立核对本机预制体配对。初次发布和显示前必须与冻结记录的边数、端点、主模型和附加模型的地面位置、朝向完全一致。只在首次城镇版本使用该表，之后沿用增量及原版缓冲核验。第一版核对通过时记录 frozen-walls-verified。错误看 map-wall、wall-failed 的 opening-count、opening-edge、opening-primary 和 opening-secondary。

-Scenario walls 另测自带两段墙的地图，反向列出端点、客机拆除与一次退款，及零坐标但存在旋转的附加模型。暂按原版仅保存一条无向边、附加位置、旋转和朝向全零表示无附加模型处理。现有墙段协议没有四元数，原始旋转仅用于判断附加模型存在，实际渲染及这些假设待真实新图核实。

分段建造逐格报价，保留每格的成功和失败回执。城墙连接使用 WallLink 和 WallLinkDelete，和本次建筑变更共用一份可靠城镇版本与库存终止记录。先撤销退役边，再核对新连接两端的建筑、预制体配对、数量和模型目录。禁止重复边、重用旧连接编号、无删除记录就改变两端、删除端点后留下悬空连接。没有声明连接的相邻格不会自行连墙。

主模型和附加模型共用原有 WallModelLedger。同一版本内同一模型的状态必须一致。刷新已有连接不增加引用数，删除一个使用者时保留邻墙仍用的当前模型。最后一个引用归零才应消失。两端从适配器回读显示，按 wall-publish、wall-apply 对照版本、增删数及活跃模型数。失败查 wall-failed 的 phase 和 id，再查 wall-link。

-Scenario walls 覆盖多人暂停连建、独立扣费、交叉拆墙和退款、同一模型变更与释放、失效端点、重复编号、快照冲突和显示残留。房主在发布前只读核对涉及变化的墙体两端。NativeReadBuffer 精确选择 EntityManager.GetBuffer<T>(Entity, bool)，要求只读和闭合的 DynamicBuffer<T>。只保留方法引用，单次读取不保留缓冲区或元素。每个元素前后检查当前世界、版本和原实体代次，检查长度变化和容量。NativeWalls 对照 WallMergeGroup 的 TargetEntity、MergeEntity 和 AdditionalMergeEntity，按完整实体编号核对两侧邻接关系与模型。失败查 wall-buffer-failed、native-buffer 和 wall-entity。客机不打开建造缓冲区。

这部分在模拟运行库上测试。游戏侧必须提供实际墙段和城门的连接目录、连接变化采集、模型编号绑定、构造与回读。还要实测 IL2CPP 闭合泛型、两边是否都有镜像记录、主次模型顺序以及撤销时机。真实视觉、开局原有墙和城墙投石车仍待验证。

## 建筑升级与取消

BuildingUpgradeCommand 和 BuildingCancelUpgradeCommand 支持双方操作相同建筑和多选。确认时冻结选择和玩家看到的城镇版本。ManageBuilding.Value 使用这个正整数版本，既不传价格也不指定升级配方。房主按建筑记录最近的施工、升级和 OverrideNextLevel 变化，阻止旧消息取消新一轮升级。普通进度更新不影响在途取消。超过 Int32 版本上限时停止创建该类请求。

升级和取消分别由原版报价与实际退款结算。整批确认必须同时包含每栋的 Building 和 BuildingManagement，核对一次共享库存。暂按 BuildingRecord.Flags 位值 2 表示升级中，进度存在位值 32。房主从原生 InUpgrade 和 OverrideNextLevel.objectId 回读。实际 NextLevelBase 的默认配方、解锁和可升级条件仍由游戏侧 QuoteTown 提供。回执异常查 upgrade-settlement、building-entity 或 stock-mismatch，正常两端查看 upgrade-commit、upgrade-publish、upgrade-apply。

-Scenario upgrade 验证三人同时请求、跨玩家取消、进度刷新、旧轮次和更换配方、资源不足、错误扣费及组件不符。升级完成时，房主必须在同一城镇版本内提供原版明确报告的 EntityReplacement、旧编号 Delete、新编号 BuildingSpawn 和新管理记录。没有明确替换关系的普通死亡不转移本地选择。两端先核对原建筑的升级状态、原版覆盖配方或本地 DefaultUpgrade、地面位置和朝向。禁止匹配附近建筑、复用旧编号、重复或交叉替换。客机先核对旧实体，再应用建筑变更。两端通过原版组件检查新代次、预制体和三维位置，最后调用 RemapBuildingViews 交接本地面板和编队。原有指令的目标保持不变。

正常查 upgrade-replace-publish、upgrade-replace-apply。异常查 upgrade-replace-failed 的 phase、previous 和 current，再核对 upgrade-replacement 或 building-entity。替换诊断独立限频。多人离线验证含三种不同面板和编队、迟到取消、重复和缺失记录、错位、错误配方及显示失败。实际原版替换通知、默认配方查询、面板和编队写入仍缺游戏适配器，驻军、生产队列及附属对象随升级的行为也待验证。实机未开放。

## 新建农场和田地

沿用原版建造确认的五个 BuildPlacement 和一份整体报价。房主从本地农场目录 FarmFieldPrefab 核对田地类型和数量，交给 QuoteTown 复查每块位置、地形与价格。田地及主建筑须在同一城镇版本齐全，按槽位核对落点和朝向。全组只扣一次，队友可从已绑定田地选中农场，拆除时只退原版核定的总额。

可靠 FarmField 与 FarmDelete 复用 World 批次，允许田地先于主建筑到达。两端用当地实体代次、FarmField.farm、Farm、ObjectId 和 LocalTransform 核对归属与位置。共享令牌登记防止复用已退场对象。当前按田地是无变换父节点的独立根、建造预览已吸附、原版列表下标与网络槽位一致处理。房主完成采集，客机只做显示。真实游戏的田地目录、实际预览、季节和产粮系统、读写回调及原始地图田地还要核实。

-Scenario farm 验证交叉建造、余额不足、暂停取消、受损、完工拆除、部分缺失及代次错误。对照 farm-publish、farm-apply，检查 farm-layout、farm-entity、farm-readback-failed。

### 新地图已有田地

新版 v112 新图第 17 项按 FarmSaveData 处理。原生采集和独立二进制读取都保留田地编号、预制体、父建筑编号和 float2 地面坐标。沿用整图格式验证、受限构造和重写比对。房主从采集映射、客机从导航载入回调复制对应实体。绑定和第一批 World 都要核对预制体目录、田地数量和原始编号。旧版 JSON 的身份规则没有改动。

Hello、Ready 与首批数据前复核世界版本、完整本地实体代次、原生父对象和横向坐标。此时不猜测海拔，正式接收田地记录后再核对三维位置。第一版确认后释放开局对象，保留本局的稳定编号。通过 frozen-fields-verified、frozen-field-failed 查看阶段和编号。farm-catalog 表示开局目录或数量错误，farm-entity 表示原生回读不符，farm-layout 表示交接批次有误。-Scenario farm 另含原始地图田地和导航映射故障。

仍须实测田地是否全部有独立正编号并出现在两端映射，目录数量与父引用是否稳定，原始旋转和 UI 槽位如何对应。不能用实体下标或最近地块补缺。

## 客机非托管系统启停

NativeReplicaAccess 现在在本机 WorldUnmanaged 上调用 ResolveSystemStateChecked，按完整 SystemHandle 核对原版 SystemState 所属世界、句柄以及没有托管实例。只在原有任务屏障、拦截和库存校验都通过时使用 Enabled 的原版读写方法。写完重新解析并回读。原先关闭的系统保持关闭，停止时必须确认同一局卸载才能恢复原始值。原有失败回滚和拒绝跨世界写入保留。

假设该运行库的 IL2CPP 调用将 SystemState* 返回成 System.Reflection.Pointer。必须核对类型和元素类型，并通过运行库字段接口临时读取地址。没有手算偏移，不保留该地址。原版接口实际装箱方式、字段导出、空托管实例及启用位读写仍待实机确认。类型或身份不符、方法异常和写入未生效时停止交接。日志查 replica-state-type、replica-state-identity、replica-state-call 和 replica-state-write。

TestNativeReplicaAccess 在合成世界检查初始化、反复隔离、卸载恢复、换世界、指针类型不符、句柄漂移、写入失败和回滚。它替代运行库调用，不会操作任何真实游戏进程。

## 客机逐系统拦截

原版更新回调应将当前 World 和托管系统实例交给 NativeLaunch.BeforeReplicaManaged，非托管系统交给 BeforeReplicaUnmanaged 并提供装箱的完整 SystemHandle。普通显示分发只在主线程、原版显示根组内、冻结清单版本仍匹配时核对所属世界、完整句柄、类型和程序集。托管实例还要等于原始列表位置的那个对象。显示回调不开放写入窗口，不清空任务队列，不修改 Enabled。即便同帧被重新启用，死亡处理、经济、迷雾计算和非托管模拟也不能运行。只有下一次任务屏障才能重新关闭启用位。

首次允许显示或拦截各记一条 managed-display、managed-blocked、unmanaged-blocked。来源错配时记录 managed-update-invalid 或 unmanaged-update-invalid 与 display-identity，立即关闭后续显示并走原有卸载流程。离线测试覆盖了原版接口替身、回调套用错误实例、切回菜单、换世界、跨线程、拦截丢失和独立双进程。实际安装两个原版回调及覆盖所有更新入口仍待完成。

## 仍缺的原生适配

- NativeLaunch 和 NativeReplicaWorld 已对接调度。NativeMapWorld 已实现 INativeReplicaHooks 的调度和登记。仍要为 NativeGamePort 接入本机状态、控制来源和真实 INativeGameplay 实现，安装逐系统更新拦截器、接入原版确认拦截和命令回收及加载器回调，实测非托管系统启用位。客机必须在 LoadNavigations 回调有效期间提供真实映射。不得从网络编号拼装实体。
- NativeOpening 和 NativeBattle 通过 EntityManager 核对实体存在性并读取组件副本。还需要实测原版运行库的装箱接口、对象目录、根实体和世界切换。开局后新生成对象的 ReadUnitEntity 和 ReadBuildingEntity 必须返回本地登记的实体。客机只接收变换和显示数据，不能自行计算伤害、AI 和经济。
- NativeCommandReader 辨认命令标签并读取坐标、参数、修饰键和目标。原版拦截器仍要提供命令实体、建造预览、编队和确认时版本。延迟事件还要提供选中对象的完整本地编号。请求被拒绝也不能退回本地模拟。原生队列提交、资源结算和其他显示适配仍需接入。

建筑记录按 v112 键 13 的 float2 对应 X、Z 处理，朝向暂限 0 至 3。需用真实地形、施工、城墙及敌方建筑验证这些假设，再核对加载和卸载是否替换默认世界。实机仍保留 ConfigureSelectionOnly，双进程回环没有验证两台电脑上的游戏。
