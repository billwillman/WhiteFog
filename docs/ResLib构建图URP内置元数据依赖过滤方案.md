# ResLib 构建图 URP 内置元数据依赖过滤方案

## 1. 问题现象与根因定位

在打开构建图（如 `Assets/3rd/ResLib/BuildGraph/Editor/ABBuildGraph_WebGL.asset`）执行 AB 依赖预检或发布预检时，出现大量如下报错：

```text
运行时资源引用 Editor-only 制作资产 / 脚本，不能静默剔除引用：
Assets/Resources/宗师之上/表现资源/技能/一剑隔世/特效/vfx_yijiangeshi_bullet/material_0.mat
  -> Packages/com.unity.render-pipelines.universal/Editor/AssetVersion.cs
  （Editor-only 程序集 Unity.RenderPipelines.Universal.Editor）
```

### 根因链路

1. **URP 官方 `MaterialPostprocessor` 自动注入隐藏版本子资产**：
   - Unity / 团结引擎 URP 包的 `MaterialPostprocessor.OnPostprocessAllAssets` 在每次导入或保存 `.mat` 材质球时，都会自动通过 `AssetDatabase.AddObjectToAsset(assetVersion, asset)` 向 `.mat` 文件内嵌一个 `UnityEditor.Rendering.Universal.AssetVersion`（`ScriptableObject`，YAML 中 `m_ObjectHideFlags: 11`，含 `HideInHierarchy | HideInInspector | DontSaveInBuild`）子对象，用于记录材质 Shader 升级版本号。
   - **不能通过清洗 `.mat` YAML 解决**：一旦手工删掉该 YAML 段，下次 Unity 导入材质时 `MaterialPostprocessor` 检测到 `!assetVersion` 会立即重新写入并重跑材质升级器。
   - **ShaderGraph 同理**：官方 `ShaderGraphImporter` 也会在导入 `.shadergraph` / `.shadersubgraph`（如 `Assets/Resources/表现资源/Demo/Shader/Frost.shadergraph`）时自动附加 `ShaderGraphMetadata` / `UniversalMetadata` 等 Editor-only 元数据子对象。
2. **引擎构建行为与 `BuildGraph` 静态扫描差异**：
   - Unity C++ `BuildPipeline` 在打 AssetBundle 与 Player 时会原生剥离这些管线内置构建期元数据子对象，绝不会打进运行时产物，也不会产生 `Missing Script`。
   - 但 `AssetDatabase.GetDependencies(path, false)` 在编辑器静态查询依赖时，会把子对象的 `m_Script`（`Packages/com.unity.render-pipelines.universal/Editor/AssetVersion.cs`）一并返回，触发了 `BuildGraph` 的 Editor-only 强拦截门禁。
3. **全工程扫描核实**：
   - 对 `Assets/Resources` 下全部 3,500+ 份 YAML 资产做 `m_Script` 全量扫描，命中 Editor 程序集的引用共 **983 处**，**100% 均为 `.mat -> Packages/com.unity.render-pipelines.universal/Editor/AssetVersion.cs`**，无任何业务侧真实 Editor 脚本泄漏。

---

## 2. 为什么不能把 `Packages/` 目录一刀切全部过滤掉？

在「是否生成独立 AB 包」这一层，`ABGraphAnalysis` 原本就已经跳过了合法的 `Packages/` 运行时资源（`if (dep.StartsWith("Packages/")) continue;`，由引擎内嵌处理）。但**绝不能在依赖采集层把 `Packages/` 整个目录一刀切过滤掉**，否则会破坏以下 4 项核心保护机制：

1. **Player / AB 运行时组件程序集自动收集（`ABPlayerCodeCollector`）**：
   - 场景或仅存在于 AB 中的 Prefab 会挂载 `Packages/` 下的运行时脚本（例如 `Packages/com.unity.ugui/Runtime/.../Image.cs`、TextMeshPro、URP `UniversalAdditionalCameraData.cs` 或自定义本地/内嵌 UPM 包中的 `MonoBehaviour`）。
   - `ABProjectPublisher` 依赖 `BundlePaths` / `PlayerPaths` 中的 `Packages/.../*.cs` 作为 `codeSeeds` 推导完整编译程序集与防裁剪清单；若滤掉 `Packages/`，仅在 AB Prefab 上挂载的包运行时组件会丢失代码种子。
2. **发布面板「排除 Package（`excludedPackageNames`）」冲突校验（`PreparePackages`）**：
   - `ABProjectPublisher.PreparePackages` 会检查所有依赖到的 `Packages/<包名>/...` 是否与用户勾选排除的包冲突（例如构建 Win64/WebGL 时排除某个平台工具包）。一刀切过滤会导致被排除包仍被资源引用时无法报错拦截。
3. **自定义 Shader `#include "Packages/..."` 递归完整性校验（`ABShaderDependencies`）**：
   - 工程 Shader 普遍 `#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"`，需要保留 `Packages/` 路径做静态 include 存在性核验。
4. **`Packages/` 下真实危险的 Editor 脚本泄漏拦截**：
   - 工程 `Packages/manifest.json` 中包含 `com.qq.weixin.minigame`、`cn.tuanjie.codely.bridge` 等含 `Editor/` 脚本与配置的包，后续也可能挂载自定义 UPM 包。
   - 若运行时 Prefab 或 `ScriptableObject` 误挂了这类包 `Editor/` 目录下的组件或配置资产，Unity 出包**不会**无损剥离，而是会在运行时产生 `Missing (Mono Script)` 或断链。这类真泄漏必须继续报错阻止出包。

---

## 3. 精准双锁过滤方案与修改范围

遵循最小授权边界（不触碰 `Assets/3rd/ResLib` 运行时加载/缓存/引用计数，不批量改动 983 个 `.mat` 资产），仅在 `Assets/3rd/ResLib/BuildGraph/Editor/` 的 4 个编辑器文件内增加**「宿主扩展名 + Unity 官方渲染管线内置元数据脚本路径」双锁白名单**：

### 3.1 双锁识别规则（`ABPlayerCodePolicy.IsUnityStrippedPipelineEditorDependency`）

仅当 `(ownerPath, depPath)` 同时满足以下两类官方引擎内嵌元数据组合之一时才返回 `true`：

1. **URP / HDRP 材质版本元数据**：
   - `ownerPath` 为 `.mat`
   - 且 `depPath` 匹配 `Packages/com.unity.render-pipelines.*/Editor/.../AssetVersion.cs`
2. **ShaderGraph 导入器与管线元数据**：
   - `ownerPath` 为 `.shadergraph` 或 `.shadersubgraph`
   - 且 `depPath` 位于 `Packages/com.unity.shadergraph/Editor/`，或匹配 `Packages/com.unity.render-pipelines.*/Editor/ShaderGraph/*`

其余任何情况（包括 `.prefab` / `.asset` / `.unity` 引用任何 Editor 脚本、或 `.mat` 引用工程 `Assets/` / 第三方包内的自定义 Editor 脚本）一律返回 `false`，继续触发原有硬错误拦截。

### 3.2 修改文件清单

| 文件 | 修改说明 |
| --- | --- |
| `Assets/3rd/ResLib/BuildGraph/Editor/ABPlayerCodePolicy.cs` | 新增 `IsUnityStrippedPipelineEditorDependency(string ownerPath, string depPath)` 双锁判定方法 |
| `Assets/3rd/ResLib/BuildGraph/Editor/ABPreviewCache.cs` | `ABPreviewCatalog.Dependencies(string path)` 过滤上述引擎构建期自动剥离的内置元数据脚本，消除 `ABGraphAnalysis.CaptureDependencies` 误报及 `Complete()` 中对 `AssetVersion.cs` 的误导性“包依赖内嵌”警告 |
| `Assets/3rd/ResLib/BuildGraph/Editor/ABProjectPublisher.cs` | `Preview` 检查 Editor-only `codeSeeds` 时，若该脚本的全部直接引用者（`DirectReferrers(seed)`）均满足 `IsUnityStrippedPipelineEditorDependency(r, seed)`，将其从 `codeSeeds` 移除且不计入 `"发布资源依赖 Editor-only 脚本"` 错误（同时完整保留 `ABPublishDependencies` 原始包闭包供 `PreparePackages` 校验） |
| `Assets/3rd/ResLib/BuildGraph/Editor/Tests/ABGraphReview.PlayerCode.cs` | 新增 `VerifyUrpPipelineMetadataPolicy` 与隔离验收入口 `RunUrpPipelineMetadataPolicy`（覆盖正反例断言、真实 URP `.mat` + `Frost.shadergraph` 评估、以及 `ABBuildGraph_WebGL.asset` 全图预检断言，并接入 `ReviewAutomaticCode`） |

---

## 4. 隔离回归验收结果

在独立镜像工程 `%TEMP%\ABGraphValidation-UrpCheck`（不动主工程已打开的团结编辑器会话）中执行团结引擎 `2022.3.62t11 (1.9.3)` 无头批处理回归 `-executeMethod ResourceBuildGraph.Tests.ABGraphReview.RunUrpPipelineMetadataPolicy`：

1. **编译与单元测试矩阵**：
   - `EXIT_CODE=0`，全工程编译 `0 error`，输出 `URP_PIPELINE_METADATA_POLICY_PASS`（执行完已清理 `%TEMP%\ABGraphValidation-UrpCheck`）。
   - 正反例矩阵全部通过：
     - `.mat -> Packages/com.unity.render-pipelines.universal/Editor/AssetVersion.cs`：识别为引擎剥离元数据（豁免）。
     - `.shadergraph -> Packages/com.unity.shadergraph/Editor/Data/Graphs/ShaderGraphMetadata.cs`：识别为引擎剥离元数据（豁免）。
     - 非 `.mat` 资产（如 `.prefab`）引用 `AssetVersion.cs`：**不豁免**（继续报错拦截）。
     - `.mat` 引用工程/自定义 Editor 脚本（如 `Assets/.../Editor/*.cs`）：**不豁免**（继续报错拦截）。
   - 真实资产抽样（`Assets/Resources/宗师之上/表现资源/技能/一剑隔世/特效/vfx_yijiangeshi_bullet/material_0.mat` + `Assets/Resources/表现资源/Demo/Shader/Frost.shadergraph`）：`ABGraphPlanner.Evaluate` `Valid = true`，且不再产生 `AssetVersion.cs` 的误导性内嵌包警告。
2. **`ABBuildGraph_WebGL.asset` 全图预检核实**：
   - 全工程 **983 处** URP `.mat -> AssetVersion.cs` 的 `"运行时资源引用 Editor-only 制作资产 / 脚本"` 误报已**全部清零（983 → 0）**，全图 `Editor-only` 引用报错数为 **0**。
   - 备注：原先由于 `CaptureDependencies` 存在 Editor-only 报错导致 `ABGraphAnalysis.Complete()` 在同名文件检查前提前 `return`；本次清零后，`ABBuildGraph_WebGL.asset` 顺利进入后续分包规则检查，暴露出该图「宗师之上 表现资源」分包节点（`PerSubdirectory` 按一级子目录合包，将整个 `表现资源/技能` 合入单包）下的固有分包配置项（同名材质 `material_0.mat` 合包重名提示与边玩边下单包超 5 MiB 阈值提示），后续按实际分包粒度（如按技能子目录或 `PerDirectory` / `PerAsset`）调整构建图节点配置即可，不属于 Editor-only 引用问题。
