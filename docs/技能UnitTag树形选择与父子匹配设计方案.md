# 技能 Unit Tag 树形选择与父子匹配设计方案

## 1. 背景与目标

当前技能工作台的「标签 Tag」定义页已经按 `.` 分隔路径采用可展开/折叠的树形层级管理标签（如 `Faction` → `Friendly` / `Hostile`），但在各业务模块点击选 Tag 弹出的 **「选择 Unit Tag」（`UnitTagPicker`）** 以及部分事件/条件匹配中仍存在以下缺口：

1. **选择器交互与层级呈现不一致**：弹窗将所有标签平铺成一列按钮，既看不出父子树形层级，又保留了弹窗内新建标签的输入框与按钮（容易在配置招式时误建零散标签）；同时，若改用普通多级下拉菜单（`GenericMenu`）会导致父节点只当目录展开、只能点选叶子节点。
2. **`OnUnitTagChanged` 事件监听缺少父子匹配**：被动技能监听角色标签变化（`PassiveTriggerEvent.OnUnitTagChanged`）原先仅做 `StorageKey` 精确相等比较，配置父标签（如 `State.Control`）时无法监听子标签（如 `State.Control.Stun`）的获得与失去；其他标签查询（`UnitTagQuery`、`CheckUnitTag`）在编辑器新建条目时也默认关闭了「包含子标签」。
3. **部分 Tag 配置项缺少「？」人话说明**：选目标过滤（`UnitTagQueryDrawer`）、被动 `OnUnitTagChanged`、受击/被动共享条件资产、投射物碰撞标签过滤、角色初始单位标签、「标签 Tag」定义页及选择器弹窗本身缺少可点击的 `?` 详细中文说明。

本次改造目标：

- **选择器只负责选择（不内建改库）、支持树形展开/折叠、任意父节点和叶子节点均可直接点击选中**；
- **`OnUnitTagChanged` 默认支持父子层级匹配，同时保留「仅精确匹配」切换能力，且 100% 不破坏任何旧资产存档**；编辑器新建 `UnitTagQuery` / `CheckUnitTag` 条件默认开启「包含子标签」（旧存档原值完整保留）；
- **全工作台所有 Tag 相关配置项补齐 `?` 说明按钮**，点开均展示带实例的通俗「人话」说明。

---

## 2. 树形 Tag 选择器（`UnitTagPicker`）交互规范

所有调用 `GameplayTagEditor.Field` / `GameplayTagEditor.FieldAsync` / `GameplayTagEditor.NativeFilter` 的入口共用升级后的 `UnitTagPicker`：

1. **职责单一（只允许选择）**
   - 移除弹窗底部的「新建并选中 Tag」按钮及新建路径输入逻辑，标签的新增、改名、移动和删除统一收敛到技能工作台顶部的 **「标签 Tag」** 页。
   - 弹窗底部仅提供轻量的只读跳转按钮 `前往「标签 Tag」页管理标签定义`（点击后关闭选择器并定位到工作台「标签 Tag」页，不在选择器内直接修改标签库）。
2. **与「标签 Tag」定义页同构的父子树 + 左右分区点击**
   - 按 `.` 层级排序并按深度缩进（每层 `16px`），与「标签 Tag」页树形视觉保持一致。
   - **左右独立热区（彻底消除展开与选中的点击冲突）**：
     - **左侧 `16px` 折叠热区**：仅当该标签存在子标签（如 `Faction` 下有 `Faction.Friendly`）时绘制 `▸ / ▾` 箭头，点击**只展开/收起子级**，绝不触发选中关窗；顶部工具栏同时提供「全部展开 / 全部收起」快捷按钮。
     - **右侧整行选择热区**：展示当前层级短名（附 ` · 中文说明`，右侧弱化展示完整路径及当前已选标记），**无论该节点是根/父节点（如 `Faction`、`Attack`）、中间节点还是最末端叶子节点（如 `Faction.Friendly`），点击右侧行区域均立即选中该标签并关闭弹窗**。
3. **搜索自动展开上下文**
   - 顶部搜索框按路径与中文说明做不区分大小写匹配；输入关键字后，自动保留命中节点及其所有祖先父节点并展开路径，路径上的父节点和子节点同样均可直接点击选中。
4. **「任意标签（空值）」可选行（按入口前置条件收敛）**
   - 对允许留空表示不限标签的单选入口（如被动 `OnUnitTagChanged` 的 `"任意标签"`），在树列表顶部提供独立可选行 `任意标签（不限具体 Tag）`，方便从某个具体标签切回不限；
   - 对列表添加入口（如 `+ 添加标签…`、角色 `+ 添加单位标签`）不展示空值行。

---

## 3. 父子匹配规则与旧资产零破坏序列化设计

### 3.1 被动技能 `OnUnitTagChanged` 父子匹配与精确开关

- **序列化兼容策略（规避 Unity 新增 `bool` 反序列化为 `false` 陷阱）**：
  - 在 `PassiveTriggerEntrySettings`（`PassiveSkillGraph.cs`）新增字段：
    ```csharp
    public bool unitTagExactMatchOnly;
    ```
  - 默认值 `false`（包括新建资产及磁盘已有被动 `.asset` 反序列化缺省值）代表 **「包含子标签（父子匹配）」**；当策划显式切换为「仅精确匹配此标签」时存为 `true`。
  - 工作台界面（`SkillWorkbench.PassiveConditions.cs`）：仅当 `监听标签 (unitTagGuid)` 选定了具体标签（非「任意标签」）时，按前置条件收敛展示 **`匹配范围`（`包含子标签（默认，子标签变化也触发）` / `仅精确匹配此标签`）** 下拉框与 `?` 说明按钮；切回「任意标签」时隐藏该项并保留已存设置。
- **运行时判定逻辑（`PassiveEventMatch.MatchesUnitTagChange`）**：
  - `unitTagGuid` 为空：匹配任意标签的获得/失去；
  - 精确命中：`c.TagStorageKey == unitTagGuid` 或 `wantedTag.StorageKey == c.TagStorageKey` 时直接命中；
  - 父子层级命中：当 `!entry.unitTagExactMatchOnly`，且共享标签库同时解析出监听标签 `wantedTag` 与本次变化标签 `changedTag`（`library.FromStorage(c.TagStorageKey) ?? library.Find(c.TagStorageKey)`）时，若 `GameplayTagData.IsAtOrBelow(changedTag.Name, wantedTag.Name)` 为真则判定命中（例如监听父标签 `Faction` 或 `State.Control`，角色获得/失去 `Faction.Hostile` 或 `State.Control.Stun` 时自动触发）。
- **试放面板联动（`SkillWorkbench.Demo.cs`）**：
  - 被动试放面板在测试 `OnUnitTagChanged` 时始终展示 `试放增删标签` 选择框（默认自动跟随 `entry.unitTagGuid`，也可手动改选任意子标签），方便在试放场景一键验证“监听父标签、增删子标签”的触发效果。

### 3.2 新建 `UnitTagQuery` 与 `CheckUnitTag` 的默认父子匹配

- **不改动已有数据结构字段名与既有存档值**：
  - `UnitTagQuery.includeChildren` 与 `CheckUnitTagHandler`（`IntValues[1] == 1`）原有序列化协议保持不变，工程内所有已保存资产和 H5 导出协议（`LocalBattleSkillExport.cs`）100% 兼容。
- **编辑器新建条件默认开启父子匹配（保留手动切换“仅精确匹配”）**：
  - 选目标规则「添加 AND 条件 → 候选 Unit 标签判断」（`SkillWorkbench.TargetSelection.cs`）：新建项默认 `query.includeChildren = true`；
  - 受击条件资产 / 被动条件资产点击「添加标签」（`SkillWorkbench.HitReactionConditions.cs`、`SkillWorkbench.PassiveConditions.cs`）：新建项默认 `includeChildren = true`；
  - 投射物「添加可命中标签」及发射选目标条件首次选定 `候选 Unit 标签判断`（`SkillWorkbench.Projectile.cs`）：新建项默认 `includeChildren = true`；
  - 技能工作台与节点图新建 `判断 Unit 标签 (CheckUnitTag)` 条件节点（`SkillWorkbench.cs`、`MasterGraphView.cs`）：新建节点默认 `IntValues[1] = 1`（`匹配范围 = 包含子标签`），下拉框随时可切回 `精确`。

---

## 4. 全工作台 Tag 相关「？」按钮与人话说明覆盖矩阵

所有 `?` 按钮统一复用 `SkillFieldHelp` / `SkillFieldHelpWindow`，杜绝晦涩术语堆砌，统一按 **「这句话干嘛用 → 父子标签怎么算 → 实战配表例子」** 三段人话编写：

| 所在界面 / 模块 | 补齐或升级 `?` 按钮的具体字段 |
| :--- | :--- |
| **Unit Tag 树形选择器弹窗**（`GameplayTagEditor.cs`） | 搜索栏旁 `?`（树形展开 vs 直接选中父/子节点的操作方式、为何只选不建） |
| **通用 Tag 字段 & 原生过滤**（`GameplayTagEditor.cs`） | `Tag` 单选行、`MCC 原生标签过滤`（讲清原生精确槽位与 `判断 Unit 标签` 父子条件的区别） |
| **选目标规则 `UnitTagQueryDrawer`**（`GameplayTagEditor.cs`） | `候选 Unit 的 Tag`、`判断（包含 / 不包含）`、`包含子标签` 三行逐行独立 `?` 说明 |
| **四模块统一 GAS 标签规则**（`SkillTagRulesGui.cs`） | 总览 `?` + `AbilityTags` / `RequiredTags` / `BlockedByTags` / `BlockAbilitiesWithTag` / `CancelAbilitiesWithTag` / `ActiveTags` / `EquippedActiveTags` / `施法标签持续时长`（已有 `?` 保持并核对父子说明） |
| **节点图 / 工作台条件与动作**（`CheckUnitTag` / `SetUnitTag`） | `Unit`、`Tag`、`判断 / 操作`、`匹配范围（精确 / 包含子标签）`（升级 `_interface.txt` 提示词供工作台 `?` 弹窗直接展示详细人话例子） |
| **被动技能 `OnUnitTagChanged` & 试放**（`SkillWorkbench.PassiveConditions.cs` / `Demo.cs`） | `触发方范围`、`监听标签`、`匹配范围（包含子标签 / 仅精确匹配）`、`变化时机（获得 / 失去标签）`、`试放增删标签` |
| **被动 / 受击共享条件资产**（`SkillWorkbench.PassiveConditions.cs` / `HitReactionConditions.cs`） | `所有条件包含子标签`、`必须持有`、`满足任意一项即可`、`禁止持有`、单行 `包含子标签`、`检查事件目标 / 打击者标签` |
| **投射物碰撞与发射条件**（`SkillWorkbench.Projectile.cs`） | `碰撞时检查标签`、`受击者相对施法者`、单条标签条件的 `Tag` / `判断` / `包含子标签`、发射条件 `候选 Unit 标签判断` |
| **角色属性 & 标签 Tag 定义页**（`SkillWorkbench.GameplayTags.cs`） | 角色 `初始单位标签 / 添加单位标签`；标签页 `完整路径（点号分层规则）`、`中文说明`、`已有 MCC 标签` |

---

## 5. 涉及文件与回归验收标准

### 5.1 涉及文件

1. `Assets/CombatFramework/GameplayTags/Editor/GameplayTagEditor.cs`
2. `Assets/CombatFramework/SkillWorkbench/Runtime/Passive/PassiveSkillGraph.cs`
3. `Assets/CombatFramework/SkillWorkbench/Runtime/Passive/PassiveEventMatch.cs`
4. `Assets/CombatFramework/SkillWorkbench/Editor/SkillWorkbench.PassiveConditions.cs`
5. `Assets/CombatFramework/SkillWorkbench/Editor/SkillWorkbench.HitReactionConditions.cs`
6. `Assets/CombatFramework/SkillWorkbench/Editor/SkillWorkbench.Projectile.cs`
7. `Assets/CombatFramework/SkillWorkbench/Editor/SkillWorkbench.TargetSelection.cs`
8. `Assets/CombatFramework/SkillWorkbench/Editor/SkillWorkbench.GameplayTags.cs`
9. `Assets/CombatFramework/SkillWorkbench/Editor/SkillWorkbench.Demo.cs`
10. `Assets/CombatFramework/SkillWorkbench/Editor/SkillWorkbench.cs`
11. `Assets/CombatFramework/MCC/Shared/Editor/Graph/GraphView/MasterGraphView.cs`
12. `Assets/CombatFramework/MCC/Shared/Editor/Graph/Nodes/CustomNodeEditor.cs`
13. `Assets/CombatFramework/MCC/Shared/Scripts/CustomClass/Handler/CheckUnitTagHandler_interface.txt`
14. `Assets/CombatFramework/MCC/Shared/Scripts/CustomClass/Action/SetUnitTagAction_interface.txt`
15. `Assets/Tests/Editor/SkillUnifiedTagRulesRegression.cs`

### 5.2 验收标准

1. **树形选择器结构验收**：给定多级父子标签树（如 `Attack` → `Attack.Melee` → `Attack.Melee.Heavy` 及 `Faction` → `Friendly` / `Hostile`），折叠父节点时子节点隐藏、父节点本身仍可直接选中；展开后父节点、中间节点、叶子节点全部可直接选中；搜索关键字时自动展开祖先路径；允许空值的入口可选择「任意标签」，列表添加入口不出现空值项；弹窗内无新建/改库写操作。
2. **`OnUnitTagChanged` 父子与精确双模式验收**：
   - 默认模式（`unitTagExactMatchOnly == false`，含旧资产反序列化缺省态）：监听父标签 `State.Control` 时，角色通过 `UnitGameplayTags.Set` 或 `ActiveTags` 获得/失去子标签 `State.Control.Stun` 均准确触发，获得无关标签不触发；
   - 精确模式（`unitTagExactMatchOnly == true`）：监听父标签 `State.Control` 时，获得/失去子标签 `State.Control.Stun` 不触发，仅直接获得/失去 `State.Control` 本身时触发。
3. **新建条件默认行为与旧存档零破坏验收**：编辑器新建 `CheckUnitTag`、`TargetUnitTag`、投射物/受击/被动标签条件时默认开启「包含子标签」，随时可手动切为精确匹配；工程已有技能、被动、受击资产加载后原配置保持不变。
4. **全链路回归与无协程门禁**：通过 `SkillUnifiedTagRulesRegression`（EditMode + PlayMode）与 `PassiveSkillRegression`，`SkillPlayback.LegacyCoroutineLaunchCount == 0`。
