# 技能四模块统一 Tag 规则设计方案

## 1. 背景与目标

参考 `D:\AnimancerV8_SkillFramework`（`AnimancerAbility` / `AnimancerAbilityAgent` / `GameplayTagContainer`）中的原始技能 Tag 准入、阻挡、取消与激活期临时标签规则，在不引入 Animancer 和输入缓冲（`CanBufferAbilitiesTag`）的前提下，基于本工程现有的共享标签库 `Taco.Gameplay.GameplayTagData` 与 `SoftKitty.UnitGameplayTags`，将同一套 Tag 规则**统一补齐到四个模块**：

1. **普通主动技能**（`GraphObject` / `OriginalSkillGraph` + `CombatDamage`）
2. **被动技能**（`PassiveSkillGraph` + `PassiveSkillRunner` + `PassiveSkillHost`）
3. **Buff 状态**（`OverTimeEffect` + `Entity`）
4. **受击图**（`HitReactionGraph` + `HitReactionRunner`，平滑兼容已有 `scopedReactionTag`）

同时严格保证：**绝不误伤或破坏底层 `Entity.Tags` 原有的阵营槽位（0 号槽 `friendly` / `hostile`）、角色出生固有标签（如 `character`、种族/Boss 标签）以及节点图 `SetUnitTag` 显式增删的标签**，且运行时严格遵守无协程约束（走 `SkillScheduler` + `CombatClock`）。

---

## 2. 两大 Tag 域划分：角色状态域 vs 招式运行租约域

所有字段均从工程统一标签库（`GameSkillPaths.Current.tags`）选取 GUID，统一支持 `.` 分隔的父子层级匹配（`GameplayTagData.IsAtOrBelow(childOrSelf, parentOrSelf)`，与 `D:\AnimancerV8_SkillFramework` 的 `StartTagIs` 完全一致），但在运行时严格划分为两个不互相污染的域：

### 2.1 角色状态域（`Entity.Tags`）——「底盘固有层 + `ActiveTags` 引用计数层」

表达**角色当前处于什么属性/状态**，供 `RequiredTags`、`BlockedByTags`、选目标过滤器和节点图条件判断读取：

1. **底盘固有/显式层（`baselineKeys`，布尔持有）**
   - 来源：角色模板初始配置的 `Entity.Tags`（含 0 号阵营槽 `friendly` / `hostile`、`character`、Boss 固有标签等），以及战斗中通过 `修改角色标签 (SetUnitTagAction)` 显式设置（`remove = false`）的标签。
   - 保护规则：任何技能/被动/Buff/受击在激活与结束时，只要某标签被 `baselineKeys` 持有，临时租约归零时**绝不从 `Entity.Tags` 中删除该标签**。
   - 若节点图显式执行 `SetUnitTag(remove = true)`：从 `baselineKeys` 移除；若此时仍有活跃租约通过 `ActiveTags` 赋予该标签（`scopedCount > 0`），保留至所有相关临时租约结束后再从 `Entity.Tags` 移除。
2. **临时赋予层（`ActiveTags` / `EquippedActiveTags`，按活跃租约做引用计数 `RefCount`）**
   - 计数 `0 -> 1`：检查当前 `Entity.Tags` 是否已存在该 `StorageKey`；若已存在则登记入 `baselineKeys` 且不重复追加；若不存在则通过墓碑槽位安全写入 `Entity.Tags`（绝不移动已有槽位下标），并派发 `CombatPassiveEventBus.NotifyUnitTagChanged(unit, key, removed: false)`。
   - 计数 `1 -> N -> 1`：多个并发实例（如「眩晕 Buff」与「受击硬直」同时赋予 `State.Control.Stun`）共享同一个引用计数，不重复写入 `Entity.Tags`，任一实例先结束时计数 `> 0` 保持标签存在。
   - 计数 `1 -> 0`：仅当 `!baselineKeys.Contains(key)` 时，使用 `UnitGameplayTags` 墓碑移除槽位清理该标签，并派发 `CombatPassiveEventBus.NotifyUnitTagChanged(unit, key, removed: true)`。

### 2.2 招式/状态运行租约域（`SkillTagRuntime` 活跃租约表）—— 不写入 `Entity.Tags`

`AbilityTags`、`BlockAbilitiesWithTag`、`CancelAbilitiesWithTag` 描述的是**招式/被动/Buff/受击自身的分类标识与运行态互斥关系**，仅保存在角色的活跃运行租约表（`EntityTagLedger`）中，**绝不写入 `Entity.Tags`**：

- **`AbilityTags`**：当前运行项自身的分类身份证（静态集合，无计数）。
- **`BlockAbilitiesWithTag`**：跟随当前活跃运行租约生效（多个运行项同时封锁同一标签时等效引用计数，全部结束才解除封锁）。
- **`CancelAbilitiesWithTag`**：新项确认启动瞬间执行一次取消扫描（瞬时动作，不驻留）。

---

## 3. 统一字段定义、层级匹配公式与工作台「？」说明文案

共享序列化结构 `SkillTagRuleSet` 包含 **6 个标准字段**（原框架 5 个字段 + 与 `RequiredTags` 成对的 `BlockedByTags`），被动技能入口额外包含 **1 个装备期常驻字段 `EquippedActiveTags`**。

### 3.1 `BlockAbilitiesWithTag` 与 `BlockedByTags` 的边界对照

| 对比项 | `BlockAbilitiesWithTag`（激活期封锁其他招式） | `BlockedByTags`（角色状态禁止启动/免疫） |
| :--- | :--- | :--- |
| **配置在谁身上** | 配置在**已经在运行的旧技能 / Buff / 受击**上 | 配置在**准备启动或挂载的新技能 / Buff / 被动 / 受击**自己身上 |
| **检查谁的什么集合** | 检查新来候选者的 **`AbilityTags`（自身分类标签）** | 检查目标角色当前的 **`Entity.Tags`（固有标签 + ActiveTags）** |
| **解决的核心问题** | 运行中招式主动封锁其他招式（如「沉默 Buff」封锁所有 `Ability.Spell`） | 与 `RequiredTags` 成对，直接识别角色天生静态 `Entity.Tags`（如 `Unit.Boss` 天生免疫击退/浮空，无需挂常驻技能实例）或状态标签 |

### 3.2 每个字段的精确匹配公式与工作台「？」按钮说明

工作台中每个 Tag 字段标题右侧均提供可点击的 **`?` 说明按钮**（复用 `SkillFieldHelp` / `SkillFieldHelpWindow`），文案规范如下：

1. **自身标签 `AbilityTags`**
   - **匹配作用**：供其他项的 `BlockAbilitiesWithTag` 和 `CancelAbilitiesWithTag` 识别本项身份；**不会**写进角色的 `Entity.Tags`。
   - **`?` 详细说明**：
     > **【自身标签 AbilityTags】**
     > 贴在本技能 / 被动 / Buff / 受击**自己身上**的分类身份证标签（不会添加到角色的 Unit Tags 中）。
     > - **谁会读取它**：其他正在运行项的「激活期封锁标签 (BlockAbilitiesWithTag)」，以及新启动项的「启动时取消标签 (CancelAbilitiesWithTag)」。
     > - **父子层级规则**：子标签会自动命中父标签规则。例如本项配了 `Ability.Skill.Dash`，则别人封锁或取消 `Ability.Skill` 时会一并命中本项。
     > - **示例**：普攻配 `Ability.Attack.Normal`，位移技配 `Ability.Skill.Dash`，控制类 Buff 配 `Buff.Control.Stun`。

2. **启动必须标签 `RequiredTags`**
   - **匹配公式**：对 `RequiredTags` 中的**每一个** `reqTag`，目标角色当前有效 `Entity.Tags` 中必须至少存在一个 `heldTag` 满足 `IsAtOrBelow(heldTag, reqTag)`（全部满足才放行）。
   - **`?` 详细说明**：
     > **【启动必须标签 RequiredTags】**
     > 启动或挂载本项的前置条件：检查目标角色当前的 **Unit Tags（`Entity.Tags`，含角色天生固有标签、节点图修改标签及当前生效的 ActiveTags）**。
     > - **判定规则**：列表中的所有标签必须**全部满足**才允许启动/挂载；任一缺失则直接跳过（主动技能不扣冷却）。
     > - **父子层级规则**：角色持有子标签可满足父标签要求。例如此处要求 `Weapon.Sword`，角色身上持有 `Weapon.Sword` 或 `Weapon.Sword.Heavy` 均视为满足。
     > - **适用主体**：主动技能查施法者，被动技能查被动持有者，Buff 查承受该 Buff 的目标角色，受击图查受击者。

3. **角色禁止/免疫标签 `BlockedByTags`**
   - **匹配公式**：对 `BlockedByTags` 中的**任意一个** `forbidTag`，若目标角色当前有效 `Entity.Tags` 中存在 `heldTag` 满足 `IsAtOrBelow(heldTag, forbidTag)`，则禁止启动/免疫挂载。
   - **`?` 详细说明**：
     > **【角色禁止/免疫标签 BlockedByTags】**
     > 与「启动必须标签 (RequiredTags)」成对的反义前置条件：检查目标角色当前的 **Unit Tags（`Entity.Tags`）** 中是否含有忌讳/免疫标签。
     > - **判定规则**：角色身上只要持有列表中的**任意一个**标签（或其子标签），本项就禁止启动或免疫挂载。
     > - **与「激活期封锁其他招式 (BlockAbilitiesWithTag)」的区别**：
     >   · `BlockedByTags` 配在**准备启动的新招式/新 Buff 自己身上**，查的是**角色身上的 `Entity.Tags`**（特别适合识别角色天生静态标签，如 `Unit.Boss` 免疫浮空受击，或 `State.SuperArmor` 免疫控制 Buff）；
     >   · `BlockAbilitiesWithTag` 配在**已经在运行的旧招式/旧 Buff 身上**，查的是新招式的 **`AbilityTags`**（如沉默 Buff 封锁所有法术技能）。

4. **激活期封锁标签 `BlockAbilitiesWithTag`**
   - **匹配公式**：角色身上任一当前活跃租约声明了 `blockTag`，当新候选者的 `AbilityTags` 中存在 `ownTag` 满足 `IsAtOrBelow(ownTag, blockTag)` 时，拦截该候选者启动/挂载。
   - **`?` 详细说明**：
     > **【激活期封锁标签 BlockAbilitiesWithTag】**
     > 本项处于激活/存续期间，主动封锁该角色启动或挂载其他带有指定 **自身标签 (`AbilityTags`)** 的技能、被动触发、Buff 或受击。
     > - **检查对象**：检查新来候选者的 **`AbilityTags`**（不是查角色的 `Entity.Tags`）。
     > - **生命周期与叠加**：仅在本项激活期内生效，多个运行项同时封锁同一标签时按活跃租约叠加，全部结束后才解除封锁。
     > - **父子层级规则**：封锁父标签会自动封锁其所有子标签。例如「沉默 Buff」在此处配 `Ability.Spell`，存续期间所有 `AbilityTags` 为 `Ability.Spell.Fire`、`Ability.Spell.Heal` 的技能均无法释放。

5. **启动时取消标签 `CancelAbilitiesWithTag`**
   - **匹配公式**：当本项通过全部前置检查并确认启动/挂载时，快照扫描该角色当前所有其他活跃租约；凡是对方 `AbilityTags` 中存在 `ownTag` 满足 `IsAtOrBelow(ownTag, cancelTag)` 的租约，**全部执行取消**（修复原框架找到首个即 `break` 的遗漏）。
   - **`?` 详细说明**：
     > **【启动时取消标签 CancelAbilitiesWithTag】**
     > 当本项通过全部条件、**真正启动或挂载的那一瞬间**，立即打断/取消该角色身上所有正在运行且 **`AbilityTags`** 命中此列表的实例。
     > - **注意时机**：若本项自身因 `RequiredTags` 不足、被 Block 或未通过触发条件而启动失败，绝不会误触发取消。
     > - **各模块取消行为**：
     >   · 命中运行中的**主动技能** → 打断施法并立即回收其 `ActiveTags` 与封锁租约；
     >   · 命中运行中的**受击图** → 终止该受击运行并回收租约；
     >   · 命中运行中的**被动触发实例** → 取消该次被动宿主执行（不会卸载被动装备本身）；
     >   · 命中生效中的**Buff** → 移除该 Buff 全部层数并回收其属性修饰与 `ActiveTags`。
     > - **示例**：闪避技能配 `CancelAbilitiesWithTag = [Ability.Attack.Normal]`，可在出招瞬间取消普攻后摇。

6. **激活期赋予标签 `ActiveTags`**
   - **匹配行为**：在本项激活期内向目标角色的 `Entity.Tags` 赋予这些标签（引用计数 `+1`），结束/打断/移除/退场时自动回收（引用计数 `-1`）。
   - **`?` 详细说明**：
     > **【激活期赋予标签 ActiveTags】**
     > 本项处于激活/存续期间，自动向角色临时添加的 **Unit Tags（写入 `Entity.Tags`）**，本项结束、被打断、到期、驱散或退场时自动移除。
     > - **引用计数与底盘保护**：多个技能/Buff 同时赋予同一标签时按引用计数叠加，最后一个结束时才移除；若角色出生固有标签或 `SetUnitTag` 节点原本就持有该标签，结束时**绝不会误删原有标签**。
     > - **各模块存续区间**：
     >   · **主动技能**：施法开始 → 施法时间轴与施法角色动作结束（或被打断/取消/手动指定时长到期，**不等待脱手飞行的投射物**）；
     >   · **被动技能**：被动触发开始 → 本次被动节点图执行完毕或取消；
     >   · **Buff 状态**：Buff 首次挂上角色 → Buff 层数归零/自然到期/被驱散移除（同一 Buff 叠多层共享 1 份租约）；
     >   · **受击图**：进入受击 → 受击时长结束、被新受击顶掉或被取消。

7. **（仅被动技能附加）装备期常驻赋予标签 `EquippedActiveTags`**
   - **`?` 详细说明**：
     > **【装备期常驻赋予标签 EquippedActiveTags】**
     > 被动技能装备到角色身上并进入战斗（`Equip / Enter`）期间**全程常驻赋予**给持有者的 Unit Tags（写入 `Entity.Tags`），在被动卸载（`Unequip`）或角色退场时自动按引用计数回收。
     > - 适合表达“装备某心法/天赋后角色常驻带有某种流派或免疫状态标签”；而下方「激活期赋予标签 (ActiveTags)」则仅在被动事件触发执行期间临时赋予。

---

## 4. 四大模块生命周期与接入规范

### 4.1 统一执行顺序（零副作用门禁）

任何模块启动/挂载时严格遵循以下 5 步顺序，前 3 步任一不通过立即返回失败，**绝不触发 `CancelAbilitiesWithTag`、绝不消耗冷却或计数器、绝不残留租约**：

1. **Tag 准入检查（`SkillTagRuntime.CanActivate`）**：
   - 检查 `RequiredTags`（全部满足）；
   - 检查 `BlockedByTags`（无任一命中）；
   - 检查目标当前所有活跃租约的 `BlockAbilitiesWithTag`（不封锁本项 `AbilityTags`）。
2. **模块自身条件检查**：
   - 主动技能：`AvailableForInteraction`、入口 Trigger 条件节点；
   - 被动技能：事件视角匹配、`PassiveConditionAsset`、宿主 `Prepare`、`triggerEveryN`、`procChance`；
   - Buff：目标有效、`OverTimeEffect` 配置存在；
   - 受击图：`AllowsHitReaction`、`HitReactionConditionAsset`、`CanEnter` 重入优先级。
3. **执行 `CancelAbilitiesWithTag`（`SkillTagRuntime.CancelMatching`）**：
   - 快照当前命中的所有活跃租约并逐一安全取消（重入保护防止循环互删）。
   - *主动技能关键时序*：先执行 `CancelMatching`（若取消了旧施法会推进 `CastInterruptionVersion`），再为本次新施法建立 `ForCast` 快照与新 `CastVersion`，确保新施法不会误判自己被打断。
4. **登记活跃租约并写入 `ActiveTags`（`BeginLease`）**：
   - 当本项配有 `AbilityTags`、`BlockAbilitiesWithTag` 或 `ActiveTags` 时登记租约，立即将 `ActiveTags` 引用计数 `+1` 同步至 `Entity.Tags`。
5. **结束/取消/退场回收（`EndLease`）**：
   - 正常结束、被打断、被其他项 Cancel、角色注销（`GameManager.RuntimeEntityUnregistering`）或工作台试放重置（`ResetPreviewEntity` / `SkillPreviewTrial.ResetActor`）时幂等释放租约，引用计数 `-1`。

### 4.2 各模块激活期边界细节

1. **普通主动技能（`GraphObject` + `CombatDamage`）**
   - 识别条件：`UsesActiveCastTargetCount && !mRuntime.isBuffTick && !(mGraph is SkillFormula)`（排除受击图、被动图、公式图、Buff 设计图 Tick、独立命中结算图及已脱手物理投射物碰撞图）。
   - 冷却联动：在 `CanStartCast` 与 `isTriggered` 阶段即校验 `SkillTagRuntime.CanActivate`，因此被 Tag 拦截时 `SkillCooldownService.TryCast` 返回 `false`，**不扣除技能 CD**。
   - **激活持续时长（对齐 `D:\AnimancerV8_SkillFramework` 的 Timeline / 动画 `OnEnd` 语义）**：
     - 默认自动推算：遍历技能根入口直连的施法期动作链（排除 `产生投射物` 命中口等脱手命中后分支），取动作触发时间点/区间与施法者自身动作（`SkillMotion`）时长的最大值；若施法者 `EntityComponent` 在该 `CastVersion` 下仍有正在播放的 `SkillClipPlayer` 或技能 Animator 状态，则在预设时间点后继续由 `SkillScheduler` 帧通道守候至该施法动作自然结束，**绝不等待脱手飞行的投射物**。
     - 手动复写：在工作台「技能属性与入口条件」中提供 `手动指定施法标签持续时长 (overrideActiveDuration / manualActiveDuration)`（遵循前置收敛原则：仅当配置了 `AbilityTags`、`BlockAbilitiesWithTag` 或 `ActiveTags` 时展示该复写开关）。
     - 提前终止：施法者 `CastInterruptionVersion` 变化（调用 `Entity.InterruptCast` 或节点图触发 `InterruptCast` 事件）、被其他项 `CancelAbilitiesWithTag` 命中、角色退场或试放重置时立即结束租约。

2. **被动技能（`PassiveSkillGraph` + `PassiveSkillRunner`）**
   - `Enter(Slot)` 时申请 `equippedActiveTags` 装备期租约，`Unequip` / `OnExit` / `ClearAll` 时释放。
   - `Evaluate` 时先校验 `SkillTagRuntime.CanActivate(owner, entry.tagRules)`（不通过则不累加 `matchedCounter`、不消耗 `rollOrdinal` 与冷却）；确认 `committed` 后执行 `CancelMatching` 并绑定 `run` 级租约，在 `PassiveSkillRunner.EndRun(run)`（`PassiveSkillHost` 空闲归还或取消销毁）时自动释放。

3. **Buff 状态（`OverTimeEffect` + `Entity`）**
   - `OverTimeEffect` 新增 `public SkillTagRuleSet tagRules = new SkillTagRuleSet();` 并在 `Copy()` 中深拷贝；保留原有字符串 `category` 与 `tags` 状态分类字段不变。
   - `Entity.AddOverTimeEffect` 入口校验 `SkillTagRuntime.CanActivate(this, setting.tagRules, ignoreBuffId: existing ? _id : (int?)null)`（已挂载 Buff 叠层/刷新时忽略自身租约的 `BlockAbilitiesWithTag`，但仍受外部封锁与 `RequiredTags`/`BlockedByTags` 约束）。
   - 校验通过后执行 `CancelMatching`（排除自身 `_id`），并在 `added` 时建立 `(Entity, _id)` 唯一 Buff 租约；同一 Buff 无论共享层数还是独立层数实例，存续期间维持 1 份租约，直到 `RemoveOverTimeEffectInternal`（自然到期、驱散归零或强制移除）或实体重置/注销时释放租约。
   - 若其他模块通过 `CancelAbilitiesWithTag` 命中该 Buff 的 `AbilityTags`，调用 `entity.RemoveOverTimeEffect(_id)` 走标准移除流程（自动清理属性修饰器、派发移除事件并回收租约）。

4. **受击图（`HitReactionGraph` + `HitReactionRunner`）**
   - `HitReactionEntrySettings` 新增 `public SkillTagRuleSet tagRules = new SkillTagRuleSet();`，保留原序列化字段 `scopedReactionTag` 向后兼容：运行时与工作台自动将非空 `scopedReactionTag` 合入有效 `ActiveTags` 计算，编辑器修改保存时平滑归一化到 `tagRules.activeTags` 并清空旧冗余串，既有 `.asset` 零丢失。
   - `HitReactionRunner.StartRun` 在 `AllowsHitReaction` 之后立即校验 `SkillTagRuntime.CanActivate(context.Victim, entry.tagRules)`；确认进入并登记新 `runId` 后执行 `CancelMatching` 与 `BeginHitReactionLease`；`HitReactionRunner.Cancel` 中统一调用 `EndHitReactionLease`（移除原先与外部隔离的局部 `state.tags` 计数，消除与 Buff/技能共用同一 Tag 时的计数冲突）。

---

## 5. 代码落点与验收矩阵

### 5.1 涉及文件清单

- **运行时核心（GameplayTags / MCC / SkillWorkbench）**
  - `Assets/CombatFramework/GameplayTags/Runtime/SkillTagRules.cs`（新建：`SkillTagRuleSet` 数据结构与 `SkillTagRuntime` 统一租约、层级匹配、底盘保护与无协程调度器）
  - `Assets/CombatFramework/GameplayTags/Runtime/UnitGameplayTags.cs`（接入 `SkillTagRuntime` 底盘标签同步与墓碑槽位内部复用接口）
  - `Assets/CombatFramework/MCC/Shared/Scripts/Core/Graph/GraphObject.cs`（新增主动技能 `tagRules`、`overrideActiveDuration`、`manualActiveDuration`）
  - `Assets/CombatFramework/MCC/MasterCombatCore/Scripts/Core/CombatDamage.cs`（主动技能准入校验、冷却保护、`CancelMatching` 时序与施法期激活租约启动）
  - `Assets/CombatFramework/SkillWorkbench/Runtime/Passive/PassiveSkillGraph.cs` & `PassiveSkillRunner.cs`（被动技能 `equippedActiveTags` + `tagRules` 接入）
  - `Assets/CombatFramework/MCC/Shared/Scripts/Core/DataObject/OverTimeEffect.cs` & `Entity.cs` & `EntityManagerObject.cs`（Buff `tagRules` 拷贝、挂载拦截、取消移除与预览重置清理）
  - `Assets/CombatFramework/SkillWorkbench/Runtime/HitReaction/HitReactionGraph.cs` & `HitReactionRunner.cs`（受击图 `tagRules` 接入与 `scopedReactionTag` 兼容统一）
  - `Assets/CombatFramework/SkillWorkbench/Runtime/Preview/SkillPreviewTrial.cs`（试放重置演员时清理残留租约、保留模板固有 `Entity.Tags`）
- **编辑器工作台界面（SkillWorkbench/Editor）**
  - `Assets/CombatFramework/SkillWorkbench/Editor/SkillTagRulesGui.cs`（新建：四模块共用的 Tag 规则折叠面板、标签芯片增删、缺失 GUID 提示及每个字段独立的 `?` 中文说明弹窗）
  - `Assets/CombatFramework/SkillWorkbench/Editor/SkillWorkbench.cs`（主动技能「技能属性与入口条件」接入）
  - `Assets/CombatFramework/SkillWorkbench/Editor/SkillWorkbench.PassiveConditions.cs`（被动技能入口接入）
  - `Assets/CombatFramework/SkillWorkbench/Editor/SkillWorkbench.Buffs.cs`（Buff 编辑页接入）
  - `Assets/CombatFramework/SkillWorkbench/Editor/SkillWorkbench.HitReaction.cs`（受击图入口接入并兼容旧 `scopedReactionTag`）
- **自动化回归测试（Assets/Tests）**
  - `Assets/Tests/EditMode/SkillUnifiedTagRulesTests.cs`（新建：覆盖四模块准入/封锁/全量取消/引用计数、父子层级匹配、底盘 `Entity.Tags` 0 号阵营槽与 `SetUnitTag` 零误伤、脱手投射物不拖长主动技能 `ActiveTags`、旧受击图 `scopedReactionTag` 兼容，以及 `SkillPlayback.LegacyCoroutineLaunchCount == 0` 断言）

### 5.2 核心验收用例

1. **底盘 `Entity.Tags` 零误伤**：角色初始携带 `["friendly", "character", "Unit.Boss"]`，经历主动技能/Buff/受击反复赋予并回收同名 `Unit.Boss` 或其他子标签，以及 `SetUnitTag` 动态增删后，0 号槽下标不变、固有标签绝不丢失。
2. **父子层级匹配一致性**：角色持有 `Weapon.Sword.Heavy` 可满足 `RequiredTags = [Weapon.Sword]`；运行项配置 `BlockAbilitiesWithTag = [Ability.Skill]` 可拦截 `AbilityTags = [Ability.Skill.Dash]`；`BlockedByTags = [Unit.Boss]` 在目标持有 `Unit.Boss.Elite` 时免疫挂载。
3. **跨模块全量 `CancelAbilitiesWithTag`**：同时存在运行中的主动技能（`Ability.Action.Attack`）、受击图（`Ability.Action.Hit`）与 Buff（`Ability.Action.Channel`），新项配置 `CancelAbilitiesWithTag = [Ability.Action]` 启动时，三者全部被取消且各自 `ActiveTags` 归零（启动失败时则一个都不取消）。
4. **跨模块 `ActiveTags` 引用计数**：Buff A 与受击 B 同时赋予 `State.Control.Stun`，计数升至 2；受击 B 结束时 `State.Control.Stun` 仍在 `Entity.Tags` 中；Buff A 到期或被驱散后计数归 0 并精确移除，且触发 `OnUnitTagAdded` / `OnUnitTagRemoved` 各一次。
5. **主动技能激活期与脱手投射物解耦 + 无协程门禁**：主动技能施法时长 0.3s 并发射飞行 2.0s 的投射物，0.3s 收招后 `ActiveTags` 立即释放，投射物继续飞行命中正常结算，全程 `SkillPlayback.LegacyCoroutineLaunchCount == 0`。
