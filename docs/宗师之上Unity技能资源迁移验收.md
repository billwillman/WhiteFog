# 《宗师之上》Unity 技能资源迁移与验收

2026-12-01。先迁破空剑法，再迁其余 36 招。技能库的 37 张战斗图全部可在工作台打开。主工程与验收副本中的 1,330 个迁移文件及各自的 `.meta` 逐件比对一致。

## 工作台在哪里找资源

[游戏技能路径总配置](../Assets/GameContent/宗师之上/游戏技能路径总配置.asset) 继续使用原 Asset。配置中的「技能目录」「角色目录」「公式目录」「美术资源目录」分别指向以下目录。

| 配置项 | Unity 目录 | 内容 |
| --- | --- | --- |
| 技能目录 | [技能](../Assets/Resources/宗师之上/技能/) | 每招一目录，技能图、专用投射物、数值和表现资源随招归档。「共用」目录内有技能冷却配置。 |
| 角色目录 | [角色](../Assets/Resources/宗师之上/角色/) | 工作台使用的角色定义。 |
| 公式目录 | [公式](../Assets/Resources/宗师之上/公式/) | 共用公式、伤害流程和数值对照。 |
| 美术资源目录 | [共用美术](../Assets/Resources/宗师之上/共用美术/) | 模型、图标、共用动作、材质、网格、贴图、着色器与特效。 |

游戏内容根目录继续定位生成的结算 C#、原作导入清单和 Preview 场景。迁移过程中「旧技能目录」参与读取，37 张图全部到位后已清空。GLB 保留原引用。两个原作导入清单、伤害对照数据和 Unity 回归脚本中以字符串保存的路径已同步更新。

## 破空剑法首批

技能 ID 为 `25090`。下表旧路径以 `Assets/GameContent/宗师之上/` 为根，新路径以 [破空剑法](../Assets/Resources/宗师之上/技能/破空剑法/) 为根。

| 用途 | 旧路径 | 新位置 |
| --- | --- | --- |
| 技能图 | `Skills/宗师之上/破空剑法.asset` | `破空剑法.asset` |
| 投射物配置 | `Skills/宗师之上/破空剑法-投射物.asset` | `破空剑法-投射物.asset` |
| 等级表 | `Skills/攻击公式/宗师之上数值/破空剑法25090_原表等级.asset` | `破空剑法25090_原表等级.asset` |
| 起手动作 | `Art/chr_male_001@jian_pokong_25090.anim` | `动作/chr_male_001@jian_pokong_25090.anim` |
| 施法特效 | `Art/vfx_pokongjianfa_shifa.prefab` | `特效/vfx_pokongjianfa_shifa.prefab` |
| 飞行剑身 | `Art/vfx_pokongjianfa_trail.prefab` | `特效/vfx_pokongjianfa_trail.prefab` |
| 飞行拖尾 | `Art/vfx_pokongjianfa_trail01.prefab` | `特效/vfx_pokongjianfa_trail01.prefab` |
| 受击火花 | `Art/vfx_pokongjianfa_hit.prefab` | `特效/vfx_pokongjianfa_hit.prefab` |

首批共 43 项，表中 8 项加上 16 个材质、6 个网格和 13 张专用贴图。按新地址调用 NsLib `ResourceMgr` 全数读回，Unity 查得的 90 项递归依赖 GUID 与首批迁移前一致。工作台 5 米试放出现 Node10、Node13、Node16 三次接触；本次记录有一条生命扣减事件。命中次数、接触次数和扣血分别读取。

## 全量验收

团结编辑器 2022.3.62t13 在独立的主工程副本中运行。先记录首批完成后的全库基线，再对照其余技能全部迁移后的结果。两次均从总配置绑定的 Preview 场景打开工作台，逐招使用快速试放入口。距离 5 米、单个试放对手、固定随机种子 618、每秒 30 帧，每招记录起手后 4.8 秒。比对对象为每个事件的类型、节点、出现顺序和扣血值。这项测试检验迁移一致性，不覆盖动作或特效与原作的逐帧比对。

- 37 张技能图的 GUID 集合一致，每图的递归依赖 GUID 集合一致。
- 37/37 招成功起手，逐招事件序列与基线一致。表中「各次扣血」按工作台记录顺序列出。使用直接结算的技能可以有扣血记录而没有投射物接触事件。
- NsLib 在编辑器 Resources 模式读回全部 1,330 项。回风拂柳剑的特效控制器以 `_Controller.controller` 结尾，避免与同名动画在去掉扩展名后共用地址。
- 单独运行双目标回归。少阳指连续两场均令左侧目标从 80 血变为 72，右侧保持 80。异步预制体回调、缩放与非缩放计时器均通过。
- Windows 独立 Player 成功构建，破空剑法的七轮运行时回归通过，覆盖飞行中离场和打断。Player 回归日志记录的当前加载器为 MCC。

| 技能 | 试放 | 接触次数 | 各次扣血 |
| --- | --- | ---: | --- |
| [玄铁剑法-下](../Assets/Resources/宗师之上/技能/玄铁剑法-下/玄铁剑法-下.asset) | 成功 | 1 | 15 |
| [少阳指](../Assets/Resources/宗师之上/技能/少阳指/少阳指.asset) | 成功 | 1 | 8 |
| [獠牙三连击](../Assets/Resources/宗师之上/技能/獠牙三连击/獠牙三连击.asset) | 成功 | 3 | 15、15、15 |
| [太极剑法](../Assets/Resources/宗师之上/技能/太极剑法/太极剑法.asset) | 成功 | 1 | 29 |
| [冰魄箭](../Assets/Resources/宗师之上/技能/冰魄箭/冰魄箭.asset) | 成功 | 1 | 12 |
| [伏魔棍](../Assets/Resources/宗师之上/技能/伏魔棍/伏魔棍.asset) | 成功 | 1 | 12 |
| [两仪剑](../Assets/Resources/宗师之上/技能/两仪剑/两仪剑.asset) | 成功 | 1 | 12 |
| [杨家枪](../Assets/Resources/宗师之上/技能/杨家枪/杨家枪.asset) | 成功 | 1 | 12 |
| [野狗-技能](../Assets/Resources/宗师之上/技能/野狗-技能/野狗-技能.asset) | 成功 | 0 | 15 |
| [基础刀法](../Assets/Resources/宗师之上/技能/基础刀法/基础刀法.asset) | 成功 | 1 | 4 |
| [回风拂柳剑](../Assets/Resources/宗师之上/技能/回风拂柳剑/回风拂柳剑.asset) | 成功 | 0 | 44 |
| [幻影剑诀](../Assets/Resources/宗师之上/技能/幻影剑诀/幻影剑诀.asset) | 成功 | 1 | 29 |
| [白虹剑](../Assets/Resources/宗师之上/技能/白虹剑/白虹剑.asset) | 成功 | 1 | 7 |
| [金莲玉兔-普攻](../Assets/Resources/宗师之上/技能/金莲玉兔-普攻/金莲玉兔-普攻.asset) | 成功 | 1 | 15 |
| [野猪王-普攻](../Assets/Resources/宗师之上/技能/野猪王-普攻/野猪王-普攻.asset) | 成功 | 1 | 15 |
| [金刚伏魔拳](../Assets/Resources/宗师之上/技能/金刚伏魔拳/金刚伏魔拳.asset) | 成功 | 1 | 29 |
| [劈空掌](../Assets/Resources/宗师之上/技能/劈空掌/劈空掌.asset) | 成功 | 1 | 12、4 |
| [玄铁剑法-上](../Assets/Resources/宗师之上/技能/玄铁剑法-上/玄铁剑法-上.asset) | 成功 | 1 | 15 |
| [破空剑法](../Assets/Resources/宗师之上/技能/破空剑法/破空剑法.asset) | 成功 | 3 | 44 |
| [梅花镖](../Assets/Resources/宗师之上/技能/梅花镖/梅花镖.asset) | 成功 | 1 | 7 |
| [普攻](../Assets/Resources/宗师之上/技能/普攻/普攻.asset) | 成功 | 1 | 15 |
| [落花无情剑](../Assets/Resources/宗师之上/技能/落花无情剑/落花无情剑.asset) | 成功 | 9 | 5.388885、5.388885、5.388889、5.388889、5.388889、5.388889、5.388889、5.388889、5.388889 |
| [基础剑法](../Assets/Resources/宗师之上/技能/基础剑法/基础剑法.asset) | 成功 | 1 | 7 |
| [基础掌法](../Assets/Resources/宗师之上/技能/基础掌法/基础掌法.asset) | 成功 | 1 | 6 |
| [穿心钉](../Assets/Resources/宗师之上/技能/穿心钉/穿心钉.asset) | 成功 | 2 | 3.5、3.5 |
| [流星剑雨](../Assets/Resources/宗师之上/技能/流星剑雨/流星剑雨.asset) | 成功 | 5 | 39.5 |
| [沧浪剑法](../Assets/Resources/宗师之上/技能/沧浪剑法/沧浪剑法.asset) | 成功 | 1 | 26 |
| [燃木刀法](../Assets/Resources/宗师之上/技能/燃木刀法/燃木刀法.asset) | 成功 | 1 | 26、7、7 |
| [玄铁剑法](../Assets/Resources/宗师之上/技能/玄铁剑法/玄铁剑法.asset) | 成功 | 1 | 29 |
| [芙蓉金针](../Assets/Resources/宗师之上/技能/芙蓉金针/芙蓉金针.asset) | 成功 | 1 | 12 |
| [隐风刺](../Assets/Resources/宗师之上/技能/隐风刺/隐风刺.asset) | 成功 | 2 | 9、9 |
| [野猪王-技能1](../Assets/Resources/宗师之上/技能/野猪王-技能1/野猪王-技能1.asset) | 成功 | 0 | 15、15、15 |
| [野狗-普攻](../Assets/Resources/宗师之上/技能/野狗-普攻/野狗-普攻.asset) | 成功 | 0 | 15 |
| [黯然销魂掌](../Assets/Resources/宗师之上/技能/黯然销魂掌/黯然销魂掌.asset) | 成功 | 1 | 15 |
| [獠牙攻击](../Assets/Resources/宗师之上/技能/獠牙攻击/獠牙攻击.asset) | 成功 | 1 | 15 |
| [狂风快剑](../Assets/Resources/宗师之上/技能/狂风快剑/狂风快剑.asset) | 成功 | 1 | 26 |
| [穿云腿](../Assets/Resources/宗师之上/技能/穿云腿/穿云腿.asset) | 成功 | 1 | 9 |

## MCC 加载器切换与复验

旧版 `SoftKitty.AssetLoader` 已标记为弃用，并从「添加组件」菜单隐藏。打开《宗师之上》的 Preview 或进入实际战斗后，首次请求资源会创建一个 `NsLibSkillAssetLoader` 场景实例，后续请求复用它。运行时清空 `CustomLoader` 会在首次请求时报告缺少配置。原版 MCC Demo 显式绑定旧 Prefab 时直接调用该资源上的兼容方法，Hierarchy 中不会出现旧加载器节点。

《宗师之上》的 [SGD_Settings](../Assets/GameContent/宗师之上/Data/SGD_Settings.asset) 通过 `CustomLoader` 绑定 [NsLib 加载器预制体](../Assets/GameContent/宗师之上/Data/NsLibSkillAssetLoader.prefab)。[加载器子类](../Assets/CombatFramework/SkillWorkbench/Runtime/NsLibSkillAssetLoader.cs) 继承 MCC 的 `SoftKitty.AssetLoader`，接管 `LoadResource<T>` 和 `Load<T>`。Preview 和正式战斗读取同一配置。Unity 内置字体继续由引擎提供，已经直接绑定的对象沿用原引用。

MCC 短地址通过地址表还原文件名。编辑器读取当前工程，构建 Player 前刷新预制体中的地址表。完整的 Unity 路径会转换为 NsLib 的索引键，例如 `Assets/Resources/宗师之上/技能/破空剑法/破空剑法.asset` 去掉首段 `Assets/` 后传给 [ResourceMgr.Load<T>](../Assets/3rd/ResLib/ResourceMgr.cs)。运行时使用 `ResourceCacheType.rctRefAdd` 持有资源。同一对象的短地址和完整地址共用加载器持有的引用，释放时只归还本加载器取得的计数。

- 团结编辑器快速试放 37 招，逐招事件序列与原验收基线一致。少阳指双目标试放两轮，均为左侧 80 → 72、右侧 80。异步加载所得的提示预制体与 MCC 通过短地址取得的对象一致。
- Windows 独立 Player 在无 AB 索引时通过 Resources 读回技能图和 Buff 图标。验证了短地址和完整地址重复读取、单项释放、再次加载、清空缓存及保留其他使用者的引用，破空剑法七轮运行时回归通过。
- 同一 Player 部署测试用 NsLib 索引和文本资源包后再次运行，验证了直接地址、运行时包名加 `#对象路径`、错误类型查询和引用归还。该实验覆盖真实包读取，37 招逐招实放使用工程的 Resources 配置。
- 普通读取 `TextAsset` 使用 `rctNone`。显式调用 `PreloadBundle` 时，加载器对包内每个成功加载的资源各持有一份 `rctRefAdd`。选中运行时的加载器实例，在 Inspector 的「当前预加载资源」中可按包查看资源地址和对象。
- 独立 Player 使用含文本、材质各一项的 AB 连续预加载两次，清单保持 2 条。跨帧清理未使用资源后，两项仍可读取。单项普通释放保留预加载记录，释放全部包后清单为 0 条，外部持有者释放材质后计数归零。
