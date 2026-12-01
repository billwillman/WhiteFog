# Unity 技能冷却与 MCC 事件接入

## 配置入口

打开游戏的「游戏技能路径总配置」，在「技能冷却配置」定位或替换 `SkillCooldownCatalog`。一个工程使用一份。`skills` 每行可直接引用 `GraphObject`；对原作还原图也可填写 `sourceId`，图完成后按原作 ID 匹配。`baseSeconds` 是基础冷却秒数，`tags` 是供事件筛选的游戏内容标签。没有匹配行的技能暂按无冷却处理。

《宗师之上》1.3.0 的配置在 `Assets/Resources/宗师之上/逻辑资源/技能/共用/技能冷却配置.asset`。其中 21 张现有主角图和 5 招待制作图的冷却来自原作 `skill_info`；分类数据在同目录的 `冷却分类.json`。原作等级变体若换了运行技能编号，应在养成系统选出实际技能图后再查对应行。

## 施放顺序

```text
选择技能、施法者和目标
  → SkillCooldownService 查本施法者、本技能的剩余冷却
  → 冷却中：拒绝本次施放，不调用 MCC
  → 已就绪：调用 MCC CombatDamage.TryCastSkill
  → MCC 入口条件失败：不启动冷却
  → MCC 接受本次施放：启动基础冷却，技能图继续执行动作
```

工作台 Preview 和 Unity 网页预览战斗入口已改走 `SkillCooldownService.TryCast`，前者显示剩余秒数。其他游戏代码如果直接调用 MCC 原始 `CombatDamage.TryCastSkill`，不会经过项目侧冷却门禁；正式战斗入口也应统一走这层服务。MCC 的 `DamageCoolDown` 是命中组件对同一目标的短时间接触限制，不是技能冷却。

## 幻影剑诀使用 MCC 原生 EventAction

建好幻影剑诀 `OriginalSkillGraph` 并填写原作编号 `24120` 后，在技能工作台的「施法时间轴」点「添加动作 → 施放时冷却事件 → zszs.skill.24120.reduce_other_purple_jian」。这个入口来自游戏总配置绑定的冷却表，只在该技能图上出现。它调用 MCC 原生 `EventAction`，自动把接收实体连到施法者、浮点常量设为 `1`、时点设为施放开始；同一 UID 已存在时菜单项禁用。若手动添加普通「触发事件」节点，应逐项核对以下设置：

| 字段 | 填法 |
| --- | --- |
| 接收实体 | 施法者 |
| 事件 UID | `zszs.skill.24120.reduce_other_purple_jian` |
| 启用浮点参数 | 是 |
| 浮点参数 | `1`，单位秒 |
| 触发位置 | 每次施放一次；不能接每个目标或每段命中事件 |

在 `技能冷却配置.asset` 的事件规则里，`emitterGraph` 或 `emitterSourceId` 指定显示上述入口的技能；`eventUid` 和 `amountSeconds` 填入生成动作的参数；`excludeSourceId` 与 `requiredTags` 指定被调整的技能集合。示例分类的来源文件是 `冷却分类.json`。改已存在的配置资产请在 Inspector 中改；生成脚本不会覆盖它。

游戏侧冷却服务通过 `Entity.RegisterEntityEventCallback` 收到该事件，查 `eventRules`，要求目标技能同时有 `quality.purple` 和 `school.jian` 标签，排除幻影剑诀自身 `24120`，把每招剩余 CD 减少 1 秒，最小为零。事件不改其他属性、命中或扣血。`EventAction` 的节点配置必须真的接进幻影剑诀图，只有 `eventRules` 资产不会自行触发。

## 验收口径

同一施法者立刻重复释放应被挡住；另一名施法者不共享冷却；入口条件失败不启动冷却；幻影事件只影响正在冷却的其他紫色剑阁武学；非剑阁、非紫色和幻影自身不变；减冷却不能出现负数。当前独立运行验证覆盖了这些状态逻辑。**幻影剑诀图尚未制作，事件动作尚未落到实际技能图**；需在该图做好后，于 Unity Preview 核对原生 `EventAction` 的实际回调。
