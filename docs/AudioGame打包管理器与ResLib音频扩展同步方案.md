# AudioGame 打包管理器与 ResLib 音频扩展同步方案

2026-12-13 · 同步方向为 AudioGame → WhiteFog。先记录方案，再合并代码。本文区分源码同步、隔离回归、主工程验证和微信真机验证。

## 1. 目标与基线

把 AudioGame 已实现的通用发布修复、原始文件与音频直拷能力、ResLib 音频加载及播放接口带入 WhiteFog。已有资源的分包、地址、技能音效和生命周期保持兼容。没有配置音频直拷规则时，沿用现有 AudioClip 路径。

| 项目 | 根目录 | 分支与比对提交 |
| --- | --- | --- |
| 来源 AudioGame | `C:\AudioGame` | `main` · `2d7298991a74f3aed5fb190fb092ec680b0833a5` |
| 目标 WhiteFog | `E:\Tuanjie19_WhiteFog` | `main` · `60817d50326b64926a69dbbf14bf6e18cc5e47be` |

两边项目版本均为团结 1.9.3（2022.3.62t11）。比对时 WhiteFog 工作区干净。AudioGame 本地的 `ProjectSettings/ProjectSettings.asset` 变动不纳入同步。两边 ResLib 的 C# 差异为 13 个已有文件和 2 个新增文件。另有两份项目独立的构建图资产，继续保留 WhiteFog 版本。

## 2. 范围和兼容要求

本次已授权的源码范围为下列 15 个文件。先核对目标分支差异，再合并同名实现。保留既有文件的 GUID，新增脚本的元数据由团结编辑器生成。若另需改动 SDK、其他加载器、业务层或项目设置，先列出原因、影响和文件另行确认。

### 2.1 打包管理器与微信导出

以下 9 个文件均位于 `Assets/3rd/ResLib/BuildGraph/Editor/`。

| 文件 | 合并内容及验证重点 |
| --- | --- |
| `ABBuildGraph.cs` | 引入 `ABAudioDirectCopyRule`、`audioDirectCopyRules` 与 `AppliesToTarget`。保留已有 `rawCopyRules`，兼容没有新字段的旧图。 |
| `ABGraphAnalysis.cs` | 把直拷规则纳入预检快照和变更判断，扫描匹配文件，从 AB 入口剔除，报告硬引用、非法目录和规则冲突。 |
| `ABGraphPlan.cs` | 记录 `PlannedDirectAudio`、分发阶段与下载分组，检查只有直拷项时的计划。 |
| `ABGraphBuilder.cs` | 计算直拷文件内容 MD5，输出保留扩展名的文件及 `raw:` 清单。验证本地与 CDN 的清单、增量复用和内容变更。 |
| `ABProjectPublisher.cs` | 普通复制、单文件例外和依赖预检统一识别直拷文件。保留工程内本地包实际目录，按原包 ID 写入相对依赖，检测目标目录冲突，防止微信模板丢失。 |
| `ABPublishPanel.RawFiles.cs` | 在现有原始文件配置旁增加音频目录规则，支持递归、包含与排除、目标平台、分发阶段、分组和开关。 |
| `ABPublishPanel.cs` | 接入音频规则编辑，修改后使旧预览失效，保留普通复制与 StreamingAssets 原始文件入口。 |
| `ABWeixinMiniGameSetup.cs` | 在 `ABProjectPublisher.Preview` 前执行 `SavePlayerSettingsBeforePreview`，避免构建期间写回设置使 SHA-256 快照失效。保留真实内容变化的拦截。 |
| `ABWeixinWasmSplitter.cs` | 过滤 Node 输出的压缩源码和超长行，区分分包验签、未配置公钥、JSON 解析与白名单提示。发现疑似代码上传密钥时提示核对。 |

历史修复对应 AudioGame 的 `8a5d4b7`、`953cb08`、`2d72989`。WhiteFog 已有的固定索引构建路径、URP 元数据过滤、完整 CDN 预加载 URL 等行为要继续保留。

### 2.2 ResLib 加载、清单与音频

以下 6 个文件相对 `Assets/3rd/ResLib/`。

| 文件 | 操作 | 关键入口与影响 |
| --- | --- | --- |
| `BaseResLoader.cs` | 合并 | `LoadDirectAudioIfMapped`、`RetainMappedAudio`、`ReleaseStoredObject` 与槽位清理。分别处理 AB 对象、下载得到的 AudioClip 和直拷句柄，保留单条 `ClearAudioClip`。 |
| `BaseResLoaderAsyncMono.cs` | 合并 | 扩展 `LoadAudioClipAsync`、`PlayAudioAsync`、`StopAudio` 和清理逻辑。核对请求登记、失败清理、取消、迟到回调、命名槽位和外部 AudioSource 的归还。保持原 Prefab 接口及监听器契约。 |
| `MiniGame/FileListDataLoader.cs` | 合并 | 解析和校验 `raw:` 地址、内容文件名及分发元数据，支持 `TryGetRawEntry`，确保旧 AB 清单仍可读。 |
| `MiniGame/MiniGame_ResProxy.cs` | 合并 | `TryResolveDirectAudio`、本地与 CDN 地址、预加载、微信本地缓存探测和过期文件回收。不得把直拷项当作 AB 解包。 |
| `ResDirectAudioAsset.cs` | 新增 | 直拷 URL、缓存路径、引用计数、播放适配接口和 `DirectAudioLeaseRegistry`。最后一个引用释放后回收关联资源。 |
| `AudioManager.cs` | 新增 | `PlaySE`、`PlayBGM`、`PlayPreview` 及对应停止接口。音效、背景音乐、试听通道分别管理，保留可选的 `ConfigureDirectStreams` 接口。 |

## 3. 数据流与项目差异

1. **普通原始文件**沿用 WhiteFog 已有的 `rawCopyRules`。检查目标目录、必需文件与冲突校验，保留原始文件到隔离工程 StreamingAssets 的复制语义。
2. **音频直拷**在「发布工程 / Player 出包」页配置。命中有效规则的音频从 AB 与 `Proj/Assets/Resources` 两处剔除，清单使用 `raw:<逻辑地址>`，内容文件名为 `<contentMd5><原扩展名>`。未命中或规则未生效时保持既有资源路径。不要把 AudioGame 的歌曲目录和匹配模式写进 WhiteFog。
3. **运行期**由清单和代理解析地址。支持直拷句柄的调用方负责归还引用，普通 AudioClip 调用方走兼容路径。WhiteFog 现有技能音效仍使用自己的加载宿主，保留异步晚到、冷加载超时、受击者退场和场景销毁行为。
4. **平台依赖**保留 WhiteFog 的 `com.qq.weixin.minigame` 本地包、`Wx` 程序集引用和子平台设置。核对微信适配点和无平台宏时的 Unity 回退。AudioGame 的 `ResLibAudioBridge` 依赖音游平台注册表，不复制进 WhiteFog。对可选 URL 流播放与 AudioClip 回退分别验证，不能用编辑器回退结果代替微信真机结论。
5. **发布与缓存**保留 WhiteFog 自己的 `ABBuildGraph.asset`、`ABBuildGraph_WebGL.asset`、入口场景、分包策略、应用标识及发布参数。首次验证应重新生成隔离工程，复用老 `Proj` 会沿用历史包目录和清单。分包诊断改动不自动更换密钥或执行云端上传。

## 4. 执行与验收清单

| 检查项 | 方法与通过条件 | 初始状态 |
| --- | --- | --- |
| 差异与范围 | 对比 15 个脚本，保护目标独有实现，不改两份构建图、SDK、业务资产和现有 GUID | 已完成初步比对 |
| 编译 | 检查编辑器、Standalone 和 MiniGame 目标的 ResLib 运行时与编辑器程序集，核对依赖和同名类型 | 待验证 |
| 常规发布 | 空直拷规则兼容旧图，原始文件可复制，URP 元数据过滤不放过真实 Editor-only 依赖 | 待验证 |
| 直拷构建 | 在独立样例中覆盖命中、排除、平台回退、同内容复用、内容变化、冲突与硬引用拦截。核对清单、MD5、AB 和隔离工程双剔除 | 待验证 |
| 加载与释放 | 对比 AB AudioClip 和直拷两种路径，覆盖并发、替换、停止、失败、取消、对象池复用与销毁。验证无重复回调、串音及残留引用 | 待验证 |
| 微信发布 | 首次修改设置后再预检及重试均稳定，真正变动继续阻断。复核本地包路径、模板、产物、WASM 日志诊断 | 待验证 |
| 主工程及真机 | 分开记录 WhiteFog 主工程、隔离工程、微信开发者工具和真机结果，未运行的项目明确标注 | 待验证 |

按阶段记录测试命令或入口、目标版本、通过与失败项。现有项目不直接试改业务打包配置。若需回退，先对照上方目标提交和当前工作区差异，按 WhiteFog 约定确认具体文件；不清空无关改动。

## 5. 相关文档

- [微信小游戏 SDK 本地包固化与 ResLib 程序集引用修复说明](微信小游戏SDK本地包固化与ResLib程序集引用修复说明.md)
- [ResLib 构建图 URP 内置元数据依赖过滤方案](ResLib构建图URP内置元数据依赖过滤方案.md)
- [技能音效异步加载方案](技能音效异步加载方案.md)


## 6. 2026-12-13 实施结果

本地同步已完成。第 4 节保留实施前的检查清单，实际验证结果见下表。13 个已有脚本和 2 个新脚本的 SHA-256 逐个与来源一致。两个新增脚本的 `.meta` 由团结 1.9.3 在 WhiteFog 隔离副本导入时生成，随脚本迁入。未变更已有 GUID、两份构建图、SDK、项目设置、技能业务代码或资源。

**启用方式**　两份旧图读取后音频规则均为空，发布行为保持原样。需要直拷的构建图可在打包管理器发布面板的「音频目录直拷」中选择「添加音频目录直拷规则」，指定 WhiteFog 的源目录、匹配条件和分发阶段。新规则默认只对小游戏和 WebGL 生效。先预览并处理硬引用报错，再生成新的隔离工程。普通数据文件继续通过原始文件规则配置。未迁入 AudioGame 专用的曲目路径和播放桥接器。

| 验证环境与入口 | 结果 |
| --- | --- |
| WhiteFog 主工程源码，团结 Roslyn | 复用本机 Bee 编译参数，仅在临时目录补齐旧清单遗漏的 3 个既有编辑器脚本和 2 个新增运行时脚本。ResLib 的 3 个程序集、CombatFramework 的 4 个程序集和 2 个 Assembly-CSharp 程序集共 9 项编译成功。其他文件仍有旧 API 等编译警告。未关闭或重启正在运行的 WhiteFog 编辑器。 |
| 隔离工程，`PlayerBuildInterface.CompilePlayerScripts` | StandaloneWindows64 和 MiniGame 均成功生成 `ResLib.Runtime.dll`。小游戏 Player 编译参数包含 `UNITY_WEIXINMINIGAME`。 |
| `ABGraphReview.RunRawFiles` | 原测试排除了全部包，WhiteFog 的 URP 设置仍引用该包，原版与同步版均在预览时报同一错误。仅在隔离用例中保留工程包依赖并使用独立输出目录，42 项断言通过，实际生成 AB 和 Proj。未修改仓库内的测试。 |
| 隔离样例 `WFDirect` 和 `WFDigest` | 验证旧图空规则、桌面默认走 AB、排除项、分组冲突和 Prefab 硬引用拦截。命中的两个同内容 WAV 均未进入 AB 或隔离工程的 Resources，只生成一份内容文件，实测 MD5 与文件名一致。改动一个字节后旧快照复制被拒绝，重新计算得到新文件名。验证了本地清单映射、共享引用和缓存路径失效。 |
| 隔离播放模式 `WFPlay` | 使用实际构建清单、模拟 URL 播放器和本地 WAV 解码，验证 BGM 与试听共享、切换、停止、打开失败、取消后加载、重新播放、宿主销毁。结束后活动直拷引用为零。 |
| 微信发布相关检查 | 隔离工程修改 WebGL 数据缓存后，首次保存和重复预检前保存结果一致。同大小、同时间戳的内容变动仍被 SHA-256 拦截。隔离 Proj 的 manifest 指向 `file:com.qq.weixin.minigame`，`Runtime/wechat-default` 下 83 个非元数据文件均与 WhiteFog 原包一致。模拟超长日志中验签失败和 JSON 错误可分别识别，脚本中的伪错误码未触发提示。 |

隔离样例使用 WhiteFog 的 ResLib、Packages 和项目版本及 Player 设置，业务资产由专用测试资源替代。临时测试入口和日志位于本机 `%TEMP%\ABGraphValidation-WF1213`，未加入仓库。主工程未执行完整业务资源构建、战斗场景对象池回归或微信完整出包。实际 CDN 下载、微信开发者工具、真机播放和缓存淘汰仍待验证。未更换密钥、未上传或发布。
