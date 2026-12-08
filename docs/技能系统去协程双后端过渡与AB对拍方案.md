# 技能系统去协程双后端过渡与 A/B 对拍重构方案

## 1. 目标与收敛边界

在不引入 `#if` 条件编译宏、不修改任何 `.asset` 技能配置与编辑器界面的前提下，将技能系统运行时的全部 **9 处 Unity 协程（`StartCoroutine`）** 平滑迁移至集中式无协程调度组件 **`SkillScheduler : MonoBehaviour`**：

1. **本次不拆纯 C# 内核与驱动壳抽象层（收敛复杂度与销毁风险）**：
   - `SkillScheduler` 直接作为按战斗 `Scene` 自动按需挂载的 `MonoBehaviour` 组件，直接利用 Unity 原生组件判空（`owner && owner.isActiveAndEnabled`）、`OnDestroy()` 随场景卸载自动清理以及直接管理表现节点销毁，不引入多余的跨层委托与包装接口；
2. **直接复用并补齐工程现有的内部战斗时钟 [CombatClock.cs](../Assets/CombatFramework/MCC/Shared/Scripts/Core/Gameplay/CombatClock.cs)（不另造新时钟类）**：
   - 工程中 `PassiveSkillRunner`、`HitReactionRunner`、`AreaWarningAction`、`SkillClipPlayer`、`SkillPrefabPlayback`、`SkillSoundPlayback` 等模块**已经统一在使用 `CombatClock.Now()`**；
   - 本次直接沿用 `CombatClock`，仅在其中补齐 `DeltaTime`、`FixedDeltaTime`、`FrameCount`（默认透传引擎帧时间，同时支持外部注入虚拟逻辑时钟步进），`SkillScheduler` 内部所有定时队列到期比较、重复间隔推进、帧边界判断与连续步进统一走 `CombatClock`，不再另造第二套时钟；
3. **两套后端同时参与编译（无 `#if` 盲区）+ 总配置/测试双控**：
   - 传统协程后端（`LegacyCoroutine`）与无协程调度后端（`CoroutineFreeScheduler`）同时编译进程序集；
   - 沿用 [GameSkillPaths.cs](../Assets/CombatFramework/SkillWorkbench/Runtime/GameSkillPaths.cs) 的 `SkillPresentationLoadMode` 模式，提供 Inspector 配置项与静态测试覆盖接口 `SetScheduleModeOverride`，支持在**同一次自动化测试进程**中用同一随机种子连续跑「旧协程 vs 新调度器」做 A/B 对拍验证；
4. **单点底座收口，未来一键删旧**：
   - 分流判断仅收口在底层调度入口（`SkillPlayback`、`GraphInstance`、`ProjectileAction` 发射驱动、`HitKnockback` / `EntityComponent` 位移驱动），后续实战稳定后只需删掉底座中的 `LegacyCoroutine` 旧分支即可。

---

## 2. 复用现有内部时钟（`CombatClock`）与双后端开关

### 2.1 扩展现有 `CombatClock`

沿用 [CombatClock.cs](../Assets/CombatFramework/MCC/Shared/Scripts/Core/Gameplay/CombatClock.cs) 已有的 `CombatClock.Now()` 入口，仅补齐帧步长与帧序号访问（未开启手动虚拟时钟时直接读引擎时间，开启虚拟时钟时由外部推进，零额外开销）：

```csharp
public static class CombatClock
{
    private static bool useManualClock;
    private static double manualNow;
    private static float manualDeltaTime;
    private static float manualFixedDeltaTime;
    private static int manualFrameCount;

    public static double Now() => useManualClock ? manualNow : Time.timeAsDouble;
    public static float DeltaTime => useManualClock ? manualDeltaTime : Time.deltaTime;
    public static float FixedDeltaTime => useManualClock ? manualFixedDeltaTime : Time.fixedDeltaTime;
    public static int FrameCount => useManualClock ? manualFrameCount : Time.frameCount;
}
```

### 2.2 `GameSkillPaths` 调度后端开关

在 [GameSkillPaths.cs](../Assets/CombatFramework/SkillWorkbench/Runtime/GameSkillPaths.cs) 中新增：

```csharp
public enum SkillScheduleMode
{
    [InspectorName("传统协程调度（Unity Coroutine · 过渡保留）")] LegacyCoroutine = 0,
    [InspectorName("无协程集中调度器（SkillScheduler · 零协程）")] CoroutineFreeScheduler = 1,
}
```

- 总配置字段：`public SkillScheduleMode scheduleMode = SkillScheduleMode.CoroutineFreeScheduler;`
- 运行时属性与测试覆盖：`GameSkillPaths.UseCoroutineFreeScheduler` + `GameSkillPaths.SetScheduleModeOverride(SkillScheduleMode? mode)`（在 `SubsystemRegistration` 的 `ResetStaticOverrides` 中自动复位）。

---

## 3. 全系统 9 处协程的收口通道（`SkillScheduler : MonoBehaviour`）

每个战斗 `Scene` 按需懒加载唯一一个 `SkillScheduler` 组件，内部统一通过 `CombatClock` 驱动 **3 个无协程通道**（`BoneHitboxAction` 原有的 `SkillPlayback.LateUpdate` 动画后扫掠本身已是无 `StartCoroutine` 实现，保持不变）：

### 3.1 通道一：最小堆定时与重复事件队列（`Update` · 数组二叉最小堆）

元素为值类型 `struct ScheduledTimer`，消除 `WaitForSeconds` 与协程迭代器 GC：

1. **[GraphInstance.cs](../Assets/CombatFramework/MCC/Shared/Scripts/Core/Graph/GraphInstance.cs#L58) `ActionCo`**：通用动作 `WaitTime`、`Multiple_Time`、`For_X_Seconds`、顿帧累积延迟补偿（`UnitHitLagDriver.AccumulatedDelay`）与受击打断检测；到期执行后若仍有剩余次数则原位更新 `dueTime += interval` 重新入堆。
2. **[SkillPlayback.cs](../Assets/CombatFramework/MCC/MasterCombatCore/Scripts/Core/SkillPlayback.cs#L98) `WaitForRelease`**：`Projectile`、`FormulaImpact`、`SkillImpact`、`BoneHitbox`、轨道特效的释放前等待、重复释放与施法者可交互/打断检查。
3. **[OriginalSkillVisualAction.cs](../Assets/CombatFramework/MCC/Shared/Scripts/CustomClass/Action/OriginalSkillVisualAction.cs#L212) `DelayedHit`**：轨道特效 `hitDelay` 延迟命中盒重叠判定。
4. **[CombatDamage.cs](../Assets/CombatFramework/MCC/MasterCombatCore/Scripts/Core/CombatDamage.cs#L211) `AutoDisableLater` / `DebugCo`**：原生碰撞器定时关闭与调试收尾，以及投射物残余拖尾 `trailSeconds` 到点释放 `trailSlot` 并销毁节点。

> **帧边界对齐**：入队时记录 `enqueueFrame = CombatClock.FrameCount`，要求 `CombatClock.FrameCount > enqueueFrame && CombatClock.Now() >= dueTime` 才触发，与旧协程 `yield return null / WaitForSeconds(0)` 的下一帧唤醒边界 100% 一致。

### 3.2 通道二：`Update` 连续步进状态机池（池化对象 + Swap-Remove `O(1)` 退场）

5. **`ActiveProjectileTask`（替代 [ProjectileAction.cs](../Assets/CombatFramework/MCC/Shared/Scripts/CustomClass/Action/ProjectileAction.cs#L387) `Fly`）**：池化管理 `Orbiting`（公转）、`FlyingLeg`（直线/正弦/路点/追踪航段）、`WaitingRedirect`（轮询 `nested.Waiting` / `previousLeg.Waiting` 等待延迟转向决策）三阶段状态机。
6. **`ActiveStrikeTask`（替代 [FormulaImpactAction.cs](../Assets/CombatFramework/MCC/Shared/Scripts/CustomClass/Action/FormulaImpactAction.cs#L139) 与 [SkillImpactAction.cs](../Assets/CombatFramework/MCC/Shared/Scripts/CustomClass/Action/SkillImpactAction.cs#L70) `Strike` 及 `SkillPlayback.Flight`）**：支持被动瞬发直伤 `synchronous: true` 同栈执行首段，后续延迟段/多段间隔/简易弧线飞行在调度器中按 `CombatClock` 推进。
7. **`ActiveKnockbackTask`（替代 [HitKnockbackAction.cs](../Assets/CombatFramework/MCC/Shared/Scripts/CustomClass/Action/HitKnockbackAction.cs#L40) `Move`）**：受击击退逐帧位移与防穿墙检测。
8. **`ActiveTransformTask` & `ActivePulseTask`（替代 [EntityComponent.cs](../Assets/CombatFramework/MCC/Shared/Scripts/Core/Gameplay/EntityComponent.cs#L442) `RotateCo / ScaleCo` 与 [SkillPlayback.cs](../Assets/CombatFramework/MCC/MasterCombatCore/Scripts/Core/SkillPlayback.cs#L278) `Pulse`）**：平滑旋转、缩放与提示圆环插值。

### 3.3 通道三：`FixedUpdate` 物理步进队列

9. **`ActiveFixedMoveTask`（替代 [EntityComponent.cs](../Assets/CombatFramework/MCC/Shared/Scripts/Core/Gameplay/EntityComponent.cs#L459) `MoveCo`）**：在 `SkillScheduler.FixedUpdate` 中按 `CombatClock.FixedDeltaTime` 步进 `CharacterController.Move` / `Rigidbody.MovePosition` 及物理步后位移打断检查。

---

## 4. 销毁与生命周期保障（直接复用 Unity 原生语义）

由于保留了 `SkillScheduler : MonoBehaviour` 的 Unity 组件形态，销毁闭环非常简洁直接：

1. **关联宿主失活 / 销毁**：每条任务直接持有宿主 `MonoBehaviour owner` 引用；唤醒或 `Step` 前若 `!owner || !owner.gameObject.activeInHierarchy`（对齐 Unity 原生 `StartCoroutine` 存活语义，兼容 `CombatDamage` 施法宿主故意设 `enabled = false` 的机制），立即取消该任务并调 `Dispose()` 归还资源槽与计数，定时器堆中的长定时器也会在同帧立即释放 `BusyHost` 引用计数。
2. **宿主 `RetireAfter` 保活**：`SkillPlayback` 维护 `scheduledCount`（任务入队 `+1`、`Dispose` 严格 `-1`），`Busy` 为 `running > 0 || scheduledCount > 0 || afterAnimation?.Count > 0`，`!Busy && CombatClock.Now() >= retireAt` 时照常 `Destroy(gameObject)`。
3. **切场景 / 场景卸载**：`SkillScheduler` 挂在所属战斗 `Scene` 中，场景卸载自动触发 `SkillScheduler.OnDestroy()`，遍历所有队列执行 `Dispose()` 归还全部 `SkillOwnedPrefabSlot`、`HitReactionGraphReference`、`PassiveGraphReference` 引用计数。
4. **工作台快速试放重开**：`SkillScheduler` 创建时接入 `SkillPlayback.TrackTemporaryObject`（或在 `SkillPreviewTrial.BeginQuickPreview` 中调用 `SkillScheduler.ClearScene(scene)`），点击「再次试放」时立即排空并释放上一轮残留任务。
5. **单任务异常隔离**：每条任务执行包裹 `try / catch (Exception e) { Debug.LogException(e, owner); }` 并确保 `Dispose()` 执行，单招报错不影响全局队列。

---

## 5. 分两步实施与 A/B 对拍验证计划

1. **第一步（`SkillScheduler` + 复用 `CombatClock` + 定时队列与位移/多段结算双后端）**：
   - 落地 `GameSkillPaths.SkillScheduleMode`、扩展现有 `CombatClock`、新增 `SkillScheduler : MonoBehaviour`；
   - 接入除 `ProjectileAction.Fly` 外的其余 8 处协程双后端分流，跑通全套既有回归测试。
2. **第二步（投射物 `ProjectileAction.Fly` 池化状态机双后端 + `SchedulerParityRegression` A/B 对拍门禁）**：
   - 将 `ProjectileAction.Fly` 拆为池化 `ActiveProjectileTask` 接入双后端，实现新后端下技能系统内部 **0 `StartCoroutine`**；
   - 新增 `SchedulerParityRegression`：在同一测试进程中固定随机种子，切换 `LegacyCoroutine` 与 `CoroutineFreeScheduler` 对多波次发射、弹射延迟转向、多段公式伤害、顿帧补偿、受击击退撞墙、施法打断、宿主中途销毁做 A/B 对拍断言，并全量通过全仓所有回归套件 + 101 招异步回归（`leakedRefCounts == 0`）。

---

## 6. 第一步（一期隔离）落地与全量回归验证记录

一期在**不删除、不改动原有 `IEnumerator` 协程方法**的前提下，完成了基础架构与除 `ProjectileAction.Fly` 外其余 8 类协程入口的双后端分流，并通过同种子 A/B 对拍对齐了三处关键 Unity PlayerLoop 细节：

1. **施法宿主存活判定对齐**：`CombatDamage` 在运行时通过 `enabled = false` 阻止 `Start()` 重置图状态，`SkillScheduler.IsOwnerAlive` 使用 `owner && owner.gameObject.activeInHierarchy`，与 Unity 原生协程存活语义完全一致。
2. **同帧跨通道严格按 `(dueTime, sequence)` 时间序唤醒**：逐帧任务（`yield return null` 等价物）先按 FIFO 执行，定时等待任务（`GraphActionTask`、`ReleaseScheduleTask`、`RoutineStepperTask` 的 `SkillWaitSeconds` 以及小顶堆定时器）合并按 `(dueTime, sequence)` 先后唤醒，既对齐 Unity `DelayedCallManager`，又保证 4fps（`dt = 0.25s`）极端掉帧下 `0.00s` 起手动画仍严格先于 `0.10s` 骨骼命中盒执行。
3. **PlayerLoop 执行序对齐 `[DefaultExecutionOrder(10000)]`**：`SkillScheduler` 排在所有常规 `MonoBehaviour.Update / FixedUpdate`（如 `UnitHitLagDriver`、粒子宿主）之后、`LateUpdate`（如 `BoneHitbox` 采样窗口）之前，消除顿帧触发帧的跨组件半帧偏差。

### 全量门禁通过清单（共 18 项全部 PASS）

- `SchedulerParityRegression`（受控时钟 + 小顶堆 FIFO + 一期零协程复合技能同种子 A/B 对拍 + 打断对拍 + 位移/旋转/缩放/自动关闭对拍 + 销毁/`SetActive(false)`/`ClearScene` 清理 + 《万佛朝宗》混合期对拍）
- `SocketBakeRegression`（含 4fps 低帧率烘焙命中盒回归）
- `GraphOptimizationRegression`（37 assertions）
- `SectorSelectionRegression`
- `SoftKittyJobsLifetimeRegression`
- `SkillEntityRebindRegression`
- `RecipientRuleRegression`
- `EffectPlaybackTimeRegression`
- `AreaWarningRegression`（21 assertions，`leakedRefCounts=0`）
- `DualTargetReplayRegression` & Standalone Windows Player `SKILL_REGRESSION`（`Run-SkillRuntimeRegression.ps1` 独立打包 `Regression.exe`）
- `OrbitProjectileRegression`（140 assertions，`leakedRefCounts=0`）
- `TargetCountRegression`（170 assertions，`leakedRefCounts=0`）
- `BuffAndPassiveVariableRegression`（353 assertions，`leakedRefCounts=0`）
- `PassiveSkillRegression`（273 assertions，`leakedRefCounts=0`）
- `HitReactionRegression`（637 assertions，`leakedRefCounts=0`）
- `AllSkillsAsyncRegression`（101/101 招全量异步试放，`leakedRefCounts=0, pendingAsync=0, loaderMaps=0`）
- `H5SkillParity.cjs`（65 个技能导出包与图标对拍）

---

## 7. 第二步（二期投射物隔离与全系统 100% 零协程收口）验证记录

二期在**完整保留原 `ProjectileAction.Fly` 协程**不动的前提下，完成了池化状态机 `ActiveProjectileTask` 双后端分流，并将「技能制作平台一律禁用 `StartCoroutine`、统一走 `SkillScheduler` + `CombatClock`」硬性规则写入 [AGENTS.md](../AGENTS.md)：

1. **池化多阶段投射物状态机 `ActiveProjectileTask`**：完整覆盖 `Orbiting`（公转子步进与顿帧感知）、`FlyingLeg`（直线/曲线/路点/追踪 120Hz 扫掠）、`WaitingNestedRedirect` 与 `WaitingLegRedirect`（延迟弹射续飞决策等待），并在回池前隔离已共享给下游命中分支 `ProjectileContact` 的 `visited` 集合，以及在 `SkillScheduler.DisposeSlot` 调用 `OnDisposed()` 前预先捕获 `BusyHost` 确保派生技能占用计数精确归零。
2. **全技能系统 100% 零协程对拍达成**：
   - 《隐风刺》同种子对拍：`legacy=(loss=18.00, legacy=14, sched=0, marks=4)` vs `sched=(loss=18.00, legacy=0, sched=14, marks=4)`；
   - 《万佛朝宗》同种子对拍：`legacy=(loss=114.50, legacy=33, sched=0, marks=3)` vs `sched=(loss=114.50, legacy=0, sched=33, marks=3)`；
   - 新后端下 `SkillPlayback.LegacyCoroutineLaunchCount == 0` 且场景 `ProjectileHost().Busy` 正常归零。
3. **全仓 18 项回归门禁二次全量复跑通过**：上述全部 18 项套件（含 140 项公转飞剑、273 项被动派生、637 项受击顿帧击退、101/101 招全量异步试放 `leakedRefCounts=0`、独立 Windows Player `Regression.exe` 与 65 个 H5 技能包）100% PASS。
