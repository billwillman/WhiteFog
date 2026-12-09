# AB 节点分包与二/三段式热更、收集锁定及缓存治理设计方案

## 一、实施边界与红线约束

1. **零触碰技能框架**：本次修改严格聚焦于 `Assets/3rd/ResLib/BuildGraph/Editor/` 及下方获批的外围更新/小游戏代理文件，**绝不修改 `Assets/CombatFramework/` 下的任何文件**，也不触碰工作区中用户正在编辑的其他资产。
2. **核心资源加载与缓存底层 `0` 修改**：
   - [ResourceMgr.cs](file:///d:/WhiteFog/Assets/3rd/ResLib/ResourceMgr.cs)、[AssetLoader.cs](file:///d:/WhiteFog/Assets/3rd/ResLib/AssetLoader.cs)、[ResourcesLoader.cs](file:///d:/WhiteFog/Assets/3rd/ResLib/ResourcesLoader.cs)、[AssetCache.cs](file:///d:/WhiteFog/Assets/3rd/ResLib/AssetCache.cs)、[TaskList.cs](file:///d:/WhiteFog/Assets/3rd/ResLib/TaskList.cs)、`BaseResLoader*.cs`、[DependBinaryFile.cs](file:///d:/WhiteFog/Assets/3rd/ResLib/DependBinaryFile.cs)、[FilePathMgr.cs](file:///d:/WhiteFog/Assets/3rd/ResLib/FilePathMgr.cs)、`HttpClient*.cs`、`Utils/*` **全部 0 修改**。
3. **非编辑器（Runtime）`.cs` 严格锁定范围（共 6 改 + 1 新增）**：
   1. [ResListFile.cs](file:///d:/WhiteFog/Assets/3rd/ResLib/ResListFile.cs)（修改）
   2. [AutoUpdateMgr.cs](file:///d:/WhiteFog/Assets/3rd/ResLib/AutoUpdate/AutoUpdateMgr.cs)（修改）
   3. [AutoUpdateGetFileListState.cs](file:///d:/WhiteFog/Assets/3rd/ResLib/AutoUpdate/AutoUpdateGetFileListState.cs)（修改）
   4. [AutoUpdateFinishState.cs](file:///d:/WhiteFog/Assets/3rd/ResLib/AutoUpdate/AutoUpdateFinishState.cs)（修改）
   5. `Assets/3rd/ResLib/AutoUpdate/AutoUpdateMaintenanceStates.cs`（新增）
   6. [FileListDataLoader.cs](file:///d:/WhiteFog/Assets/3rd/ResLib/MiniGame/FileListDataLoader.cs)（修改）
   7. [MiniGame_ResProxy.cs](file:///d:/WhiteFog/Assets/3rd/ResLib/MiniGame/MiniGame_ResProxy.cs)（修改）
   - **硬性中止规则**：实施过程中一旦发现任何需要触碰上述 7 个文件以外的非编辑器 `.cs` 脚本的情况，**立即停止编码并与用户讨论确认**，绝不自行越界。

---

## 二、三种打包交付模式与画布角色化 Output 设计

在 [ABBuildGraph.cs](file:///d:/WhiteFog/Assets/3rd/ResLib/BuildGraph/Editor/ABBuildGraph.cs) 中引入交付模式 `ABDeliveryMode` 与输出节点角色 `ABDeliveryTier`：

| 交付模式 | 适用平台 | 画布固定 `Output` 节点 | `Proj/Assets/StreamingAssets/<Platform>/` 产物 | CDN `outPath/` 产物 |
| :--- | :--- | :--- | :--- | :--- |
| **`FullLocal`**（默认，100% 兼容既有配置） | 任意平台 | 1 个：`校验 / 构建输出` | 完整 `AssetBundles.xml` + 全量 AB + `<hash>.txt` + `version.txt`（保持原行为） | `outPath/<ver>/`：全量内容 MD5 AB + `<hash>.txt` + `version.txt` |
| **`AppSplit`**（App 二段式） | APK / IPA / PC 等原生包 | 固定 2 个：<br>1. `首包输出`<br>2. `二次下载输出` | 完整 `AssetBundles.xml` + **仅首包（含提权依赖）AB** + **固定文件名 `fileList.txt`**（仅含首包条目）+ `version.txt`（`fileList=<首包fileList内容MD5>`） | `outPath/<ver>/`：完整 `AssetBundles.xml`（内容 MD5）+ **全量 AB**（内容 MD5）+ `<全量主清单MD5>.txt` + `version.txt` |
| **`WeixinMiniGameThreeStage`**（微信小游戏三段式，强绑定 `WeixinMiniGame` 平台） | 仅微信小游戏 | 固定 3 个：<br>1. `首包输出`<br>2. `二次下载输出`（支持章节组 `downloadGroup`）<br>3. `边玩边下输出` | **AB 置空**（不拷入任何 AB / 清单，仅保留显式 `rawCopyRules` 原始文件如有） | **极简 CDN 布局（只需顶层 `version.txt` + `ab/`）**：<br>• `outPath/version.txt`：顶层版本指针（`res=<ver>` + `fileList=<全量主清单MD5>`）<br>• `outPath/ab/`：全量内容 MD5 AB + `AssetBundles.xml`（内容 MD5）+ `<全量主清单MD5>.txt`（含第 4 列 `<Tier>:<Groups>`，跨版本共用 `ab/`，不生成 `outPath/<ver>/` 子目录） |

### 关键规则
1. **角色化 Output 节点生命周期**：
   - 在 `AppSplit`（2 输出）与 `WeixinMiniGameThreeStage`（3 输出）下，系统自动维护固定角色 `Output` 节点（不允许手工删少或多建孤立 `Output`；每个 `Pack` 节点最多连入 1 个 `Output` 节点，可随时通过右键或下拉框在 2/3 个 `Output` 之间切换挪动）。
   - `WeixinMiniGameThreeStage` 模式下强绑定 `WeixinMiniGame` 构建目标（若当前平台不是 `WeixinMiniGame`，界面明确提示并禁止跨非小游戏平台误构建）。
2. **共享依赖自动提权（Dependency Tier Promotion）**：
   - 层级优先级：`FirstPackage (1) < Secondary (2) < OnDemand (3)`（数字越小越早下载）。
   - 构建/预览按反向引用闭包自动提权：`bundle.effectiveTier = min(自身显式 Tier, 所有直接/间接依赖它的父包 effectiveTier)`。
   - 若某共享依赖被多个 `Secondary` 分章节包引用，其 `effectiveGroups` 取各引用方 `downloadGroup` 的并集（若被 `base` 引用则直接归入 `base`），并在 `DeliveryTiers.tsv` 与节点详情中注明提权原因链。
3. **单张权威主清单（Master `fileList`）第 4 列协议**：
   - 行格式：`<filenameMd5_or_AssetBundles.xml>=<contentMd5>;<fileSize>;<isFirstDown>;<Tier>:<Groups>`
   - 示例：
     - `AssetBundles.xml=<md5>;<size>;True;1:base`
     - `<abKey1>=<md5>;<size>;True;1:base`（首包）
     - `<abKey2>=<md5>;<size>;False;2:base`（登录完默认二次下载）
     - `<abKey3>=<md5>;<size>;False;2:chapter2|chapter3`（分章节二次下载）
     - `<abKey4>=<md5>;<size>;False;3:ondemand`（边玩边下载）
   - 旧 3 列解析器与新 4 列解析器双向兼容（缺省第 4 列时按 `isFirstDown ? Tier 1 : Tier 2 (base)` 处理）。

---

## 三、PlayMode 运行登录收集锁定机制（100% `BuildGraph/Editor/` 实现）

1. **收集目标映射**：
   - **二段式（`AppSplit`）与三段式（`WeixinMiniGameThreeStage`）统一锁定至 `首包输出`**：无论是 APK/IPA 装包离线启动，还是小游戏首次进入走完首包 Loading 条后打开登录界面，登录界面本身的资源都必须在首包就位；运行登录界面收集 → 自动生成/刷新专用的锁定输入与分包节点，统一固定连入 **`首包输出`**。
2. **无侵入 Editor-only 采集方式**：
   - 在 `Assets/3rd/ResLib/BuildGraph/Editor/ABLoginCollectionTracker.cs` 中通过 `EditorApplication.playModeStateChanged` + `EditorApplication.update` + `SceneManager` 只读采样 PlayMode 运行期间：
     - `AssetCacheManager.Instance.UsedCacheList` / `NotUsedCacheList`（以及只读反射 `mTempAssetList` 覆盖 `rctNone` 无缓存加载资源）；
     - 已加载场景根物体与 `BaseResLoader` 持有资源引用；
   - 自动过滤脚本与内置/包内资源，转换为稳定的 `Assets/...` GUID 列表写入锁定收集节点（若某些收集到的 GUID 已被用户其他自定义节点包含，则在收集完成或预览时清晰提示/自动去重归属，避免重复分包冲突）。
3. **禁止删除、原因提醒与节点标识**：
   - **画布节点标识**：锁定收集节点与连向目标 `Output` 的必需分包节点绘制专属金色/琥珀色锁定边框与徽标：`🔒 登录收集 · 首包必需`（二段式）或 `🔒 登录收集 · 二次下载必需`（三段式）；Inspector 资源列表中每条收集资源带 `🔒 收集锁定` 标签。
   - **全入口防删拦截与明确提醒**：
     - 拦截：`Delete` 键删除节点、Inspector「删除选中节点」、断开收集链路连线、切换收集 `Pack` 到更晚的 `Output`、「批量断开 / 删除接入路径」弹窗（`ABOutputBranchEditor` / `ABOutputBranchesWindow`）、以及移除收集节点内的锁定 GUID。
     - 触发任意删除/断开操作时弹出对话框并说明原因（同时在 Inspector 顶部常驻说明）：解释该资源为登录/核心进入流程运行收集的必需 AB，删除将导致首包或进入后缺包黑屏/报错；如需更新请点击「重新运行收集更新」。

---

## 四、小游戏「边玩边下载」AB 单包大小阈值与双阶段告警（100% `BuildGraph/Editor/` 实现）

1. **配置参数（仅在 `WeixinMiniGameThreeStage` 显示）**：
   - `onDemandWarnMB`（默认 `2.0f` MiB）：边玩边下单包告警阈值；
   - `onDemandErrorMB`（默认 `5.0f` MiB）：边玩边下单包严重超限阈值，附可选开关 `blockBuildOnOversizeOnDemand`（默认仅严重告警不强行阻断，勾选后超严重阈值直接阻断构建）。
2. **双阶段告警闭环**：
   - **编辑器预览阶段**：对 `effectiveTier == OnDemand` 的每个 `PlannedBundle` 检查大小（优先取上次构建缓存的真实 AB 字节数，未构建过则按 `sourceBytes` 预估并标注“预估源大小”）：
     - 超阈值时，所属 `Pack` 节点卡片在画布上直接绘制琥珀色/红色告警条 `⚠ 边玩边下超阈值 N 包 (最大 X.X MiB)`；
     - 在「资源明细 / 校验」页签置顶展示超阈值包清单（包名、体积、阈值、所属 `Pack` 节点、前 3 大子资产）并提供一键定位按钮。
   - **正式打包阶段**：在 `BuildPipeline.BuildAssetBundles` 产出真实压缩后 AB 文件后，读取 `effectiveTier == OnDemand` 的 **真实物理 AB 字节数** 复核：
     - 超阈值包写入 `plan.warnings`（勾选阻断且超严重阈值时写入 `plan.errors`）、输出 `Debug.LogWarning` 到 Unity Console、并在构建报告 `DeliveryTiers.tsv` / `Warnings.txt` 完整落盘。

---

## 五、外围更新、带进度条过期淘汰与资源修复设计（严格限定 6 改 + 1 新增）

1. **[ResListFile.cs](file:///d:/WhiteFog/Assets/3rd/ResLib/ResListFile.cs)**：
   - `ResInfo` 增加 `byte deliveryTier`（`1=FirstPackage, 2=Secondary, 3=OnDemand`）与 `string downloadGroups`（如 `"base"`、`"chapter2|chapter3"`）。
   - `Load` / `SaveToFile` 兼容 3 列与 4 列；新增 `ShouldDownloadForScope(ResInfo, byte maxTier, ICollection<string> activeGroups)`、`GetScopedDiffInfos(...)` 与 `GetObsoleteLocalKeys(...)`（涵盖：① 远端总表已移除的包；② 本地有旧版 `V1`、远端已变为 `V2` 且因处于 `Tier 3` 或未激活章节本次不预下的过期脏包）。
2. **[AutoUpdateMgr.cs](file:///d:/WhiteFog/Assets/3rd/ResLib/AutoUpdate/AutoUpdateMgr.cs)**、**[AutoUpdateGetFileListState.cs](file:///d:/WhiteFog/Assets/3rd/ResLib/AutoUpdate/AutoUpdateGetFileListState.cs)**、**[AutoUpdateFinishState.cs](file:///d:/WhiteFog/Assets/3rd/ResLib/AutoUpdate/AutoUpdateFinishState.cs)** + 新增 **`AutoUpdateMaintenanceStates.cs`**：
   - `AutoUpdateState` 增加 `auVerifyLocal`（本地校验）与 `auCleanObsolete`（带进度条淘汰清理）。
   - `AutoUpdateMgr` 暴露：
     - 进度属性：`VerifyProcess (0..1)`、`CleanProcess (0..1)`、`CleanedFileCount`、`TotalCleanFileCount`、`CorruptedFileCount`；
     - 已激活章节持久化（保存在 `WritePath/activated_groups.txt`，默认含 `base`）：`ActivateDownloadGroup(string group)`、`StartGroupAutoUpdate(string group, string url, ...)` —— 一旦某章节被激活过，后续任何版本例行 `AutoUpdate` 自动将该章节并入二次下载差异更新；
     - 资源修复入口：`StartRepairAutoUpdate(string url, float connectTimeout = 5f, int httpBufSize = 65536, int threadCount = 2, bool fullReset = false)`：
       - 默认增量修复（`fullReset = false`）：拉取远端最新 `version.txt` 与总表 → 进入 `auVerifyLocal` 分帧校验本地已记录文件（同时结合只读 `StreamingAssets/fileList.txt` 基线避免误重下完好的首包内置 AB）及孤儿残留文件，实时推进 `VerifyProcess` → 进入 `auCleanObsolete` 带进度条清理损坏/过期/孤儿文件 → 仅将缺失与损坏的目标范围文件送入 `auUpdateFileProcess` 精准重下；
       - 彻底重置修复（`fullReset = true`）：先通过 `auCleanObsolete` 带进度条清空 `WritePath` 全部缓存文件并回到 `StreamingAssets` 出厂基线，再走标准二次下载。
   - **本地 `fileList.txt` 精确合并（`CommitClientManifestAndVersion`）**：更新完成写回 `WritePath/fileList.txt` 时，只写入本地实际已拥有且 `contentMd5` 匹配最新总表的条目（绝不把尚未下载的 `Tier 3` 或未激活章节条目虚报进本地 `fileList.txt`）。
3. **[FileListDataLoader.cs](file:///d:/WhiteFog/Assets/3rd/ResLib/MiniGame/FileListDataLoader.cs)** 与 **[MiniGame_ResProxy.cs](file:///d:/WhiteFog/Assets/3rd/ResLib/MiniGame/MiniGame_ResProxy.cs)**：
   - `FileListDataLoader` 解析 `contentMd5`、`fileSize`、`deliveryTier`、`downloadGroups`，提供按阶段/章节提取待预热包列表及有效 `contentMd5` 集合的方法（`IWebAssetBundleMapper.GetCDNFileName` 保持 100% 兼容）。
   - `MiniGame_ResProxyMgr`：
     - 在微信小游戏（`_USE_WX` / 微信共享 `ab` 模式）下将 `WXAssetBundleAsyncTask.CDN_RootDir` 设为 `<CDNRoot>/ab`，顶层拉取 `<CDNRoot>/version.txt`，单张权威总表直接从 `<CDNRoot>/ab/<fileListMd5>.txt` 拉取（CDN 部署只需顶层 `version.txt` + `ab/` 目录，无需 `<版本号>/` 目录）；
     - 提供带 `0..1` 进度回调的分阶段预下载协程（`PreloadStageBundlesAsync`：首包 `Tier 1` / 二次下载 `Tier 2 + 已激活章节` / 指定新章节激活）、微信本地缓存过期淘汰协程（`CleanObsoleteCacheAsync`，带 `CleanProcess` 分帧进度）与资源修复协程（`RepairCacheAsync`，带 `VerifyProcess` / `CleanProcess` / `DownloadProcess`）。

---

## 六、微信小游戏转换插件与【微信开发者工具】一键配置及联调工具

新增纯编辑器一键化工具 [ABWeixinMiniGameSetup.cs](file:///d:/WhiteFog/Assets/3rd/ResLib/BuildGraph/Editor/ABWeixinMiniGameSetup.cs)（入口：菜单 `Tools → ResourceManager → 微信小游戏三段式一键配置与联调` 或节点窗口右侧 `⚡ 微信小游戏全套配置一键向导…` 按钮）：

1. **三段式 AB 节点配置一键生成/升级**：
   - 自动创建或加载 `ABBuildGraph_WeixinMiniGame.asset`，切换为 `WeixinMiniGameThreeStage` 三段式（自动补齐 `首包输出` / `二次下载输出` / `边玩边下输出`），强绑定 `WeixinMiniGame` 平台、自动将 `LZMA` 纠正为 `LZ4`，并写入边玩边下大小告警/严重阈值。
2. **团结/Unity 微信转换插件 (`MiniGameConfig.asset` / `WXConvertCore`) 自动同步**：
   - 通过无程序集硬耦合反射读取 `WeChatWASM.UnityUtil.GetEditorConf()`：
     - `bundlePathIdentifier` 自动补齐 `ab;StreamingAssets;`（确保 `outPath/ab/<contentMd5>` 100% 命中微信 `__GAME_FILE_CACHE` 本地持久化缓存）；
     - `bundleExcludeExtensions` 自动补齐 `json;txt;`（严防 `version.txt` 与 `<fileListMd5>.txt` 被微信强缓存导致热更卡死旧版本）；
     - `bundleHashLength = 32`、`assetLoadType = 0 (CDN)`、`CompileOptions.DeleteStreamingAssets = true`；
     - 可选将最近构建出的 **首包输出 (`Tier 1`)** `/ab/<contentMd5>` 自动写入微信 `preloadFiles`（在微信启动封面下载编译 WASM 期间并行预加载首包 AB）；
     - 自动关闭 `PlayerSettings.WebGL.dataCaching` 避免 IndexedDB 与微信文件系统双份缓存。
3. **与【微信开发者工具】(WeChat DevTools) 联调流水线结合**：
   - **一键构建 AB + 调用 `WXConvertCore.DoExport()` 导出小游戏 + 合并 CDN**：自动把微信转换导出的 `<DST>/webgl/*.webgl.data.unityweb.bin.txt/.br` 首包数据合并进 `outPath/` CDN 根目录，形成单一可直接上传或本地托管的完整 CDN 目录；
   - **内置本地联调 HTTP CDN 测试服（带 CORS 头）**：无需额外部署 Nginx/Python，一键在 Editor 启动 `http://127.0.0.1:<端口>` 托管 `outPath/` 并回填 `DATA_CDN`；
   - **微信开发者工具 CLI 直连与免域名校验**：自动探测本机 `微信web开发者工具/cli.bat`，支持一键修改 `<DST>/minigame/project.config.json` 的 `urlCheck: false`（本地联调免配白名单）并直接拉起微信开发者工具打开 `<DST>/minigame` 工程。

---

## 七、分步推进计划与自动化验收

- **Step 1（约 20~25 分钟）**：完成 `Assets/3rd/ResLib/BuildGraph/Editor/` 全部可视化打包工具改造（二/三段式配置与 2/3 Output 画布、共享依赖自动提权、`StreamingAssets/fileList.txt` 恢复、微信小游戏 `StreamingAssets` 置空 + `outPath/ab/` + 第 4 列总表、PlayMode 登录运行收集与防删锁定节点、小游戏边玩边下包大小阈值双阶段告警）。
- **Step 2（约 10~15 分钟）**：完成上述严格锁定的 `6 改 + 1 新增` 外围运行时文件改造。
- **Step 3（约 5~10 分钟）**：在 `$env:TEMP` 隔离镜像工程（保护当前打开的主工程编辑器）执行 BatchMode 编译、运行原有 `ABGraphReview` 兼容回归 + 新增全链路自动化验收测试（覆盖二/三段式产物结构、跨版本首包→边玩边下未改复用/已改淘汰、分章节激活并入后续热更、人为破坏文件后的资源修复、登录收集节点防删拦截与边玩边下超阈值告警）。
- **总预计耗时**：**约 35 ~ 50 分钟**。
