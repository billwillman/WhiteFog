# Unity 技能系统现状评估与演进建议

> 评估基线：`Assets/CombatFramework`（`GameplayTags` / `MCC` / `SkillWorkbench`）、`Assets/Tests` 及 `Assets/Resources/宗师之上/逻辑资源` 现状快照。

## 一、规模快照

| 模块 | 文件数（`.cs`） | 代码行数 | 职责定位 |
|---|---:|---:|---|
| `Assets/CombatFramework/GameplayTags` | 5 | 364 | 共享标签库与父子层级匹配 |
| `Assets/CombatFramework/MCC` | 168 | 33,057 | 底层战斗核心、实体/属性/伤害/节点图内核 |
| `Assets/CombatFramework/SkillWorkbench` | 100 | 26,430 | 通用技能工作台、导入/烘焙/图优化/试放、被动与受击运行时 |
| **合计** | **273** | **59,851** | 通用技能框架与编辑器平台 |

- **游戏逻辑资产体量**（`Assets/Resources/宗师之上/逻辑资源`）：主动技能 **347** 个、被动技能 **40** 个、公式 **57** 个、角色 **21** 个、受击配置 **1** 套。
- **自动化回归测试**（`Assets/Tests`）：1 组 Runtime 回归（`SkillRuntimeRegression.cs`）+ 17 组 Editor 专项回归（异步加载、被动、受击、环绕投射物、扇形/分级选人、图优化、实体重绑、挂点烘焙、Jobs 生命周期等）。

---

## 二、总体定性

当前 Unity 技能系统已经**远超原型/Demo 阶段，达到中重度商业动作/卡牌项目可用的生产级管线水位**。系统的核心价值不仅在于“能表达复杂技能”，而在于已经将**数据驱动、严谨的运行时战斗语义、策划生产工作流以及自动化回归护城河**串成了闭环。

---

## 三、核心优势

### 1. 战斗语义严谨，避开了多数自研技能系统的典型暗坑
- **实例级 `RuntimeId` 解耦**：施法上下文、投射物锁定、穿透/续飞记录与延迟回调统一通过 `RuntimeId` 查询场内实体，避免协程或投射物长期持有 `Entity` / 组件 / 骨骼引用导致的 GC 泄漏或同模板重生串台。
- **逻辑判定与表现加载解耦**：`NsLibSkillAssetLoader.cs` 支持同步/异步双模式加载表现资源；命中盒、投射物与扣血按原时间轴推进，表现回调负责显示、播放与追帧，表现晚到或缺失不影响结算结果。
- **超长与多段施法生命周期安全**：已补齐延迟/重复投射物发射超过动画时长后的协程宿主追踪与清理。
- **被动与受击体系独立成章**：`PassiveSkillRunner.cs` + `CombatPassiveEventBus.cs`、`HitReactionRunner.cs`、`SkillCooldownService.cs` 职责清晰，配合 `SkillDynamicVariables.cs` 与 `GameplayTags` 共享标签库，支撑了复杂战斗机制而未滑向硬编码或节点穷举。

### 2. 跨游戏复用与数据驱动架构清晰
- 以 `GameSkillPaths.cs` 作为工程唯一「游戏技能路径总配置」入口，编辑、导入、核对、试放与导出全部读取同一配置。
- 正式运行时、框架与编辑器代码不硬编码具体游戏名、技能 ID、Buff UID 或资产路径，具备良好的跨工程复用基础。

### 3. 策划生产管线与“图健康”治理成熟
- 覆盖原包导入 → 卡片式工作台编辑 → 挂点烘焙（`SkillWorkbench.SocketBake.cs`，v4 跨平台确定性内容哈希与可取消进度条）→ 图结构优化（`SkillWorkbench.GraphOptimize.cs`，消除 `mRoot` 双重序列化、自动合并同构命中子图与池化输入）→ 一键修复 → 试放预览 → H5 导出全链路。
- 表现资产引用同时记录路径与 `.meta` GUID，支持文件/目录重命名与迁移自动校正，避免打包后隐性断链或同名误绑。

### 4. 自动化回归护城河扎实
- `Assets/Tests` 下 18 组专项回归覆盖了最容易退化的高频雷区（异步加载、被动触发与变量、受击反应、环绕投射物、目标数与扇形选人、图优化等价性、实体重绑、Jobs 生命周期等），大幅降低了持续迭代的回归风险。

---

## 四、当前主要短板与演进风险

### 1. 缺少 `.asmdef` 程序集边界（编译耗时与依赖护栏缺位）
- 当前 `Assets/CombatFramework` 下没有任何 `.asmdef` 文件，近 6 万行框架与编辑器代码全部编译在默认程序集中：
  - 修改工作台任意 UI 代码会触发整包 `Assembly-CSharp-Editor` 重编译，随着业务代码增长，日常迭代编译耗时将持续上升；
  - “通用框架不得反向依赖游戏侧代码”目前仅靠文档规范与人工审查，缺少编译器级强制隔离。

### 2. `SkillWorkbench` 存在巨型 `partial` God Class 倾向
- `SkillWorkbench` 已拆分为 **26 个 `partial class` 文件**，多个单文件超过千行：
  - `SkillWorkbench.cs`（1,484 行）
  - `SkillWorkbench.TargetSelection.cs`（1,153 行）
  - `SkillWorkbench.Projectile.cs`（1,093 行）
  - `SkillWorkbench.Demo.cs`（1,058 行）
  - `SkillWorkbench.GraphOptimize.cs`（1,011 行）
- `partial` 仅做了文件级拆分，所有子功能仍共享同一个 `EditorWindow` 实例的内部字段与隐式状态。多人并行开发或继续扩展新页签时，状态串扰与维护成本会快速上升。

### 3. MCC 底层与项目扩展层的“双轨心智负担”
- 底层 `MCC`（168 文件、3.3 万行，核心 `Entity.cs` 1,668 行、`CombatDamage.cs` 1,070 行）与上层 `SkillWorkbench` 叠加后，存在一定的双轨概念（如原生伤害图 vs 共享/专用伤害流程、原生 GraphView 节点图 vs 工作台卡片式封装）。熟悉项目的开发者效率很高，但新成员接手和排查跨层连线问题时上手曲线较陡。

### 4. 运行时热点类职责偏重与高并发压测缺口
- `SkillPrefabPlayback.cs` 达 **1,050 行**，同时承担表现资源加载、挂点附着、时间轴追帧、偏移旋转缩放与生命周期回收，职责偏集中。
- 若后续业务扩展至同屏数十单位高频施法（大型团战/割草场景），仍需围绕协程分配、事件总线派发、`SkillDynamicVariables` 读写以及特效/投射物对象池命中率建立 Profiler 压测基线。

### 5. Unity ↔ H5 双端语义对齐的长期维护税
- 每当 Unity 侧新增节点能力（例如 `AreaWarning`、分级选目标、普通特效偏移旋转缩放、外部目标接口），都需要同步维护一份 H5 侧运行时实现与 parity 测试。节点种类越多，双引擎语义对齐的持续同步成本越高。

---

## 五、按投入产出比排序的演进建议

1. **优先（高 ROI）：分两阶段落地 `.asmdef` 程序集隔离**
   - **第一阶段（先落地 · 三层 `.asmdef`，`0` 业务源码搬迁）**：
     - 鉴于 Unity 自定义 `.asmdef` 先于默认 `Assembly-CSharp` 编译（无法单拆 `Editor` 引用默认程序集），且当前 `MCC Runtime → SkillWorkbench.Runtime` 存在 `62` 个类型（`466` 处引用）的双向耦合、`GameplayTags` 的节点适配器也继承 `MCC` 的 `Action/Handler`，一期先采用 **三层隔离结构**：
       1. `CombatFramework.Runtime`（位于 `Assets/CombatFramework/`，合并 `GameplayTags + MCC + SkillWorkbench/Runtime`，仅依赖 `SoftKitty.CombatRandom`、`ResLib.Runtime`、`UnityEngine.UI`、`Unity.RenderPipelines.Core.Runtime`、`Unity.RenderPipelines.Universal.Runtime`）；
       2. `CombatFramework.Editor`（主 `.asmdef` 位于 `SkillWorkbench/Editor/`，其余 4 个框架 `Editor/` 目录通过 `.asmref` 聚合进同一 Editor 程序集，保持原目录与 `.meta` GUID 不动）；
       3. `CombatFramework.Tests.Runtime` / `CombatFramework.Tests.Editor`（通过 `InternalsVisibleTo` 访问框架内部成员），游戏侧代码（`GameContent` / `FogOfWar` 等）留在 `Assembly-CSharp`。
     - **存量资产兼容**：全仓含 `asm: Assembly-CSharp` 的 `[SerializeReference]` 类型统一补齐 `[MovedFrom(true, "SoftKitty", "Assembly-CSharp")]` 并通过全量资产反序列化完整性门禁（`HasManagedReferencesWithMissingTypes`）。
     - **直接收益**：改工作台 UI、改测试、改游戏业务均不再触发 `3.07` 万行框架 Runtime 重编译，并在编译器层锁死「通用框架零反向依赖游戏业务代码」。
   - **第二阶段（按需演进 · 拆细框架内部 Runtime 层）**：
     - 对 `MCC Runtime → SkillWorkbench.Runtime` 的 `62` 个跨层类型按性质分三类解耦后再拆为 `GameplayTags → MCC → SkillWorkbench.Runtime`：
       1. **行为与服务层（~45%）**：如 `PassiveSkillRunner`、`CombatPassiveEventBus`、`HitReactionRunner`、`NsLibSkillAssetLoader`、`UnitHitLagDriver`，抽离接口/事件钩子由上层启动注入；
       2. **Unity 序列化数据契约（~35%）**：挂在 `Action / Handler / OverTimeEffect` 上的 DTO、枚举与 `ScriptableObject` 抽象基类（如 `SkillDynamicVariableDef`、`SkillPrefabBinding`、`PassiveConditionAssetBase`、`GeneratedDamageProgram`），因 Unity 默认序列化不支持 `interface`，直接下沉到底层契约层；
       3. **后期扩展节点实现（~20%）**：`MCC/Shared/Scripts/CustomClass/Action/` 下的 `AreaWarningAction`、`TriggerHitReactionAction` 等扩展动作（及 `GameplayTags` 中的 `CheckUnitTagHandler` / `SetUnitTagAction`）连同 `.meta` 上移回上层模块。
2. **中期（架构降熵）：拆薄两大巨型模块**
   - 将 `SkillWorkbench` 中最重的几个 `partial`（选目标、投射物、试放 Demo、图优化）逐步抽离为独立的视图/逻辑控制器类，显式传递上下文状态而非共享窗体字段；
   - 将 `SkillPrefabPlayback.cs` 拆分为「资源加载适配器」「挂点与变换驱动」「实例托管与回收池」2~3 个单一职责组件。
3. **上线前必做（性能与跨端护栏）**
   - 建立多单位高并发施法 Profiler 基准用例（关注每帧 GC Alloc、协程数量、异步加载峰值与池化复用率）；
   - 冻结并版本化一份 Unity ↔ H5 共享的节点 Schema 清单，控制双端能力漂移。
