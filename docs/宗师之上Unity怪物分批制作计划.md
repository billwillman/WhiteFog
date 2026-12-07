# 《宗师之上》1.3.0 Unity 怪物盘点与分批制作计划

更新时间：2026-12-07
执行原则：
1. **先 Unity 主工程**：先在 Unity 主工程按批次完成怪物模型、动作、特效、音效、角色实体与技能节点图制作并通过工作台验收，暂不同步烘焙 H5。
2. **纯资产驱动，改代码必先讨论**：全部怪物与技能优先使用技能工作台现有节点、连线、公式和状态资产配置；**凡遇到现有框架/节点无法表达、需要新增或修改 C# 代码的技能机制，必须先停下与用户讨论方案及影响，确认后再动手**。
3. **工作台角色建档粒度**：`表现资源/模型/` 保留各预制体；对「同骨骼 + 同技能组 + 仅换色」的条目（如 3 色猴、3 色蝙蝠、木/铜/铁人同兵种）在工作台合并为代表角色（`SkillLibraryCharacter`），技能组或兵种不同的变体（如 `独臂木侠` vs `仙·独臂木侠`、`木人-剑` vs `木人-弓`）独立建角色。

---

## 一、全量盘点基线（1.3.0 原表 vs 当前 Unity 工程）

基于《宗师之上》1.3.0 还原工程（`E:/zszs_restore/CombatRestore_1.3.0`）的 `monster_info`（共 174,480 条关卡怪物记录）、`skill-links.json` 与 `windows-enemy-expansion.json` 交叉核对：

- **原表配置敌方模型总数**：**284 个**（另有 **12 个**原包存在但未绑 `monster_info` 的备用 Prefab；剔除 5 个无技能木桩/魔玉仓库与 3 个 1.3.0 原包已物理删除的旧版野猪 `mon_yezhu_001~003` 后，有效有技能模型配置为 **276 个**）。
- **当前 Unity 已制作合计**：**33 个原表模型配置**（19 位持技能敌方角色、**29 张敌方技能图**，全工程共 **101 招技能**、`未归属角色 == 0`）：
  - **基线（Batch 0，6 个模型配置 / 5 位角色 / 11 招敌方技能）**：
    1. [独臂木侠](../Assets/Resources/宗师之上/逻辑资源/角色/独臂木侠.asset)（`boss_dubimuxia_001`，模型 [独臂木侠.prefab](../Assets/Resources/宗师之上/表现资源/模型/独臂木侠.prefab)）：`102410` 普攻、`102411` 玄铁剑法-上、`102412` 玄铁剑法-下、`102413` 黯然销魂掌
    2. [野猪王](../Assets/Resources/宗师之上/逻辑资源/角色/野猪王.asset)（`boss_yezhuwang_001`，模型 [野猪王首领.prefab](../Assets/Resources/宗师之上/表现资源/模型/野猪王首领.prefab)）：`202040` 獠牙攻击、`202041` 獠牙三连击 *(已核实：主表 `202042/202045` 野蛮冲撞与 `202043` 战吼在 `monster_info` 中无任何怪物绑定)*
    3. [野猪精英](../Assets/Resources/宗师之上/逻辑资源/角色/野猪精英.asset)（`jy_yezhuwang_001`，模型 [野猪王.prefab](../Assets/Resources/宗师之上/表现资源/模型/野猪王.prefab)）：`201010` 野猪王-普攻、`201011` 野猪王-技能1
    4. [野狗](../Assets/Resources/宗师之上/逻辑资源/角色/野狗.asset)（覆盖 `mon_yegou_001` 与 `jy_yegou_001`，模型 [野狗.prefab](../Assets/Resources/宗师之上/表现资源/模型/野狗.prefab)）：`200120` 野狗-普攻、`200121` 野狗-技能
    5. [金莲玉兔](../Assets/Resources/宗师之上/逻辑资源/角色/金莲玉兔.asset)（`mon_jinlianyt_001`，模型 [金莲玉兔.prefab](../Assets/Resources/宗师之上/表现资源/技能/金莲玉兔-普攻/模型/金莲玉兔.prefab)）：`206260` 金莲玉兔-普攻
  - **第一批（Batch 1，2026-12-07 已完成验收并入库，27 个新模型 Prefab / 14 位新角色 / 2 个新状态 `43, 44` / 18 招新敌方技能）**：
    - `仙独臂木侠`（`boss_dubimuxia_002`：`206160` 裂虚斩、`206161` 玄元剑诀-上、`206162` 玄元剑诀-下、`206163` 寂灭离殇掌、`206164` 玄元剑诀-上-预警）、`高阶金莲玉兔`（`mon_jinlianyt_002`：`208080`）、`野猪统领`（`jy_yezhuwang_002`）、`猎犬/哮天犬/精英哮天犬`（`mon_liequan_001/002, jy_liequan_002`）、`郊狼/土狼`（`200130`）、`郊狼精英`（`200131`）、`野猪/火灵猪`（`203100`）、`野猪祭司/雷灵猪`（`203201` 治愈）、`蛇/黑蛇`（`203010`）、`海龟`（`203020`）、`灵龟`（`208110`）、`青蛙/土灵蛙/火灼蛙`（`203140`）、`蛤蟆`（`203150`）、`三色蝙蝠`（`204050`）、`三色猴子`（`204060`）、`蝎子小怪`（`205050`）。
  - *(注：[小雕](../Assets/Resources/宗师之上/逻辑资源/角色/小雕.asset) 仅为工作台默认受击靶机 `FlyingTarget.glb.bytes`，不含原版 `神雕` / `小木雕` 模型与攻击技能。)*
- **当前尚未制作合计（Batch 2～Batch 6）**：**243 个有效有技能模型配置**（另 5 个无技能木桩/阵台 + 12 个原包未绑表备用 Prefab），对应 **70 套未制作动画骨骼母体** 与 **281 个未制作敌方技能 ID**。

---

## 二、未制作怪物完整分类清单（278 个原表配置 + 12 个未绑表备用 Prefab）

### 1. 首领 BOSS（18 个模型配置 / 14 位独立 BOSS）

| 原版模型名 | 原表怪物名 | 绑定技能（名称与 ID） |
|---|---|---|
| `boss_shendiao_001` | 木制神雕 / 神雕 | 神雕旋风(`101310`)、小雕飞击(`101311`/`101312`/`101316`) |
| `boss_dashijie_001` | 大师姐 | 普攻(`202010`)、三连击(`202011`)、御剑(`202012`) |
| `boss_jymtanzhu_001` | 九幽盟坛主 / 协阵尊者 | 斩击(`202020`)、半月斩(`202021`)、血战八方(`202022`)、神兵天降(`202024`) |
| `boss_baihu_001` | 白虎 / 九幽盟白虎 / 战兽白虎 | 双重爪击(`202030`)、扑击(`202031`/`202034`)、横扫八方(`202032`)、兽王之怒(`202033`) |
| `boss_duguya_001`、`boss_duguya_002` | 独孤崖 / 守关宗主 / 仙·独孤崖 | 弯月剑影(`203180`/`207010`)、独孤剑阵(`203181`/`207011`)、流星剑雨(`203182`/`203184`/`207012`)、归一剑法(`203183`/`207013`) |
| `boss_xiezi_001`、`boss_xiezi_002` | 毒蝎 / 蝎子 / 锻骨蝎仙 / 锻骨钢蝎 | 毒刺(`203190`/`203196`/`208030`)、巨钳(`203191`/`203194`/`208031`)、烈毒(`203192`/`203195`/`208032`)、狂暴(`203193`/`208033`) |
| `boss_aibieli_001` | 爱别离 | 伞击(`204020`)、御伞术(`204021`)、百鬼夜行(`204022`)、恶鬼乱舞(`204023`)、呼唤帮手(`203185`~`203187`) |
| `boss_hongqigong_001` | 洪七公 | 普攻(`204040`)、飞壶(`204041`)、降龙神掌(`204042`) |
| `boss_zhen_001`~`003` | 鸩 / 赤金玄鸟 / 灵鸟 | 羽击(`205010`/`207030`/`208170`)、乱羽杀(`205011`/`207031`/`208171`)、毒羽(`205012`/`207032`)、毒之华(`205013`/`205014`/`207033`) |
| `boss_yezhudx_001` | 野猪大仙 | 炎刃·斜焰斩(`206010`)、炽光·横燎破(`206011`)、炎息·喷炎击(`206012`/`206014`)、龙旋·炎刃舞(`206013`) |
| `boss_si_001` | 冥烬灵骸 / 死 | 幽爪影袭(`206040`)、碎地击(`206041`)、魔能破碎(`206042`/`206044`)、虚空陨击(`206043`) |
| `boss_xianbaihu_001` | 玄翼魂兽 | 双重爪击(`207020`)、撼雷重击(`207021`)、雷卷风(`207022`)、震云吼(`207023`) |
| `boss_taihengdz_001` | 太恒道祖 / 界域古魔 | 普攻(`208060`)、技能1(`208061`)、技能2(`208062`)、技能3(`208063`) |
| `boss_yuanjunac_001` | 元君敖苍 | 普攻(`208220`)、技能1(`208221`)、技能2(`208222`)、技能3(`208223`) |

### 2. 已制作怪物的同族高阶 / 换色变体（6 个模型配置）

| 原版模型名 | 原表怪物名 | 差异与未制作技能 |
|---|---|---|
| `boss_dubimuxia_002` | 仙·独臂木侠 / 原初木人 | 高阶版独臂木侠，新技能：裂虚斩(`206160`)、玄元剑诀-上(`206161`/`206164`)、玄元剑诀-下(`206162`)、寂灭离殇掌(`206163`) |
| `jy_yezhuwang_002` | 野猪王 / 野猪统领 | 换色版野猪精英，复用 `201010`、`201011` |
| `mon_jinlianyt_002` | 金莲玉兔（高阶） | 换色版金莲玉兔，绑定普攻(`208080`) |
| `mon_liequan_001`、`mon_liequan_002`、`jy_liequan_002` | 猎犬 / 猎犬首领 / 哮天犬 / 精英哮天犬 | 犬系变体模型，复用 `200120`、`200121` |

### 3. 妖兽、仙灵与龙宫水族 · 精英怪 `jy_*`（24 个模型配置 / 16 类）

| 原版模型名 | 原表怪物名 | 绑定技能（名称与 ID） |
|---|---|---|
| `jy_jiaolang_001` | 郊狼精英 / 郊狼统领 | 郊狼-普攻(`200130`)、郊狼-技能(`200131`) |
| `jy_baihu_001` | 白虎精英 | 双重爪击(`201100`)、扫尾攻击(`201101`) |
| `jy_yezhudaxian_001` | 野猪大仙（精英） | 普攻(`201320`)、技能1(`201321`) |
| `jy_xianbaihu_001`、`jy_xianbaihu_002` | 仙·白虎 / 插翅虎 / 灵虎 | 插翅虎-普攻(`206020`/`208160`)、插翅虎-技能1(`206021`/`208161`) |
| `jy_qianhuanmy_001`~`003` | 千幻梦妖 / 精英千幻梦妖 | 千幻梦妖-普攻(`206030`)、千幻梦妖-技能1(`206031`)、普攻(`204030`) |
| `jy_yunxiayao_001`~`003` | 精英云霞鳐 / 垂天鳐 / 浑天鳐 / 玄冰鳐 / 冰晶鳐 | 云霞鳐-普攻(`206050`/`207080`)、云霞鳐-技能1(`206051`/`207081`) |
| `jy_xiaoyuelh_001` | 啸月灵狐 | 啸月灵狐-普攻(`206070`)、啸月灵狐-技能1(`206071`/`206072`) |
| `jy_lishig_001`、`jy_lishig_002` | 巨大砺石怪 / 巨石怪 / 精英砺石怪 | 砺石怪-普攻(`206170`)、砺石怪-技能1(`206171`/`207131`) |
| `jy_wuyinly_001` | 雾隐狼妖 / 雪冥灵狼 | 雾隐狼妖-普攻(`206270`)、雾隐狼妖-技能(`206271`) |
| `jy_lingbing_001`、`jy_lingbing_002` | 精英灵兵 | 精英灵兵-普攻(`207040`)、精英灵兵-技能1(`207041`) |
| `jy_lingjiang_001`、`jy_lingjiang_002` | 精英灵将 | 精英灵将-普攻(`207050`)、精英灵将-技能1(`207051`) |
| `jy_xiabing_001` | 精英虾兵 | 虾兵-普攻(`208010`)、虾兵-技能1(`208011`) |
| `jy_longnv_001` | 精英龙女 | 龙女-普攻(`208040`)、龙女-技能1(`208041`) |
| `jy_xiejiang_001` | 精英蟹将 | 蟹将-普攻(`208130`)、蟹将-技能1(`208131`) |
| `jy_longzi_001` | 精英龙子 | 龙子-普攻(`208180`)、龙子-技能1(`208181`) |
| `jy_qilin_001` | 精英麒麟 / 麒麟 | 普攻(`208200`)、技能(`208201`) |

### 4. 妖兽、仙灵与龙宫水族 · 普通小怪 `mon_*`（54 个模型配置 / 28 类）

| 原版模型名 | 原表怪物名 | 绑定技能（名称与 ID） |
|---|---|---|
| `mon_jiaolang_001` | 狼 / 郊狼 / 郊狼首领 | 郊狼-普攻(`200130`) |
| `mon_tulang_001` | 土狼 / 沙狼 / 郊狼统领 | 郊狼-普攻(`200130`) |
| `mon_yezhu_001`~`003` | 小野猪 / 小豪猪 / 野猪王幼崽（旧版） | 小野猪(`200210`)、小豪猪(`200220`)、野猪王幼崽(`200230`) |
| `mon_yezhu_new_001`~`003` | 野猪 / 小豪猪 / 雷灵猪 / 火灵猪（新版） | 野猪(`203100`)、治愈(`203201`) |
| `mon_she_001`、`mon_she_002` | 蛇 / 黑蛇 / 土蛇 / 沙蛇 | 蛇(`203010`) |
| `mon_wugui_001`、`mon_wugui_002` | 海龟 / 灵龟 | 海龟(`203020`)、普攻(`208110`) |
| `mon_qingwa_001`~`003` | 青蛙 / 土灵蛙 / 火灼蛙 | 青蛙(`203140`) |
| `mon_hama_001` | 蛤蟆 | 蛤蟆(`203150`) |
| `mon_bianfu_001`~`003` | 蝙蝠（蓝 / 黑 / 红 / 血蝙蝠） | 蝙蝠(`204050`) |
| `mon_houzi_001`~`003` | 猴子（棕 / 黄 / 蓝）/ 雪猴 / 雪猴王 | 猴子(`204060`) |
| `mon_xiezi_001` | 蝎子小怪 | 蝎子小怪普攻(`205050`) |
| `mon_qianhuanmy_003`、`mon_qianhuanmy_004` | 千幻梦妖 / 梦妖 / 灵童 | 千幻梦妖-普攻(`206030`)、普攻(`208120`) |
| `mon_yunxiayao_001`~`004` | 云霞鳐 / 浑天鳐 / 碧水鳐 / 玄冰鳐 / 瀚海鳐 | 云霞鳐-普攻(`206050`/`207080`)、普攻(`208100`) |
| `mon_qinghuailw_001` | 青槐灵卫 | 青槐灵卫-普攻(`206060`) |
| `mon_chenmaol_001`~`004` | 嗔毛灵 | 嗔毛灵-普攻(`206150`/`207140`) |
| `mon_lishig_001`~`003` | 小砺石怪 / 砺石怪 / 珊瑚怪 | 砺石怪-普攻(`206170`)、普攻(`208070`) |
| `mon_yushentz_001`、`mon_yushentz_002` | 玉参童子 / 九叶龙衔草 | 玉参童子-普攻(`206190`/`207150`) |
| `mon_qielingyj_001`~`004` | 窃灵妖精 / 大妖精 | 窃灵妖精-普攻(`206200`)、普攻(`208090`) |
| `mon_wuyinly_001` | 雾隐狼妖 | 雾隐狼妖-普攻(`206270`) |
| `mon_lingbing_001`、`mon_lingbing_002` | 灵兵 | 精英灵兵-普攻(`207040`) |
| `mon_lingjiang_001` | 灵将 | 精英灵将-普攻(`207050`) |
| `mon_xiabing_001` | 虾兵 | 虾兵-普攻(`208010`) |
| `mon_longnv_001` | 龙女 | 龙女-普攻(`208040`) |
| `mon_xiejiang_001` | 蟹将 | 蟹将-普攻(`208130`) |
| `mon_xiaojiao_001` | 小蛟 | 小蛟-普攻(`208150`) |
| `mon_longzi_001` | 龙子 | 龙子-普攻(`208180`) |
| `mon_qilin_001` | 麒麟 | 普攻(`208200`) |
| `mon_longjuanfeng_001` | 龙卷风（神雕召唤物） | 龙卷风普攻(`101315`) |

### 5. 江湖匪寇、九幽盟与具名人型敌方（20 个模型配置 / 12 类）

| 原版模型名 | 原表怪物名 | 绑定技能（名称与 ID） |
|---|---|---|
| `mon_liumang_001` / `jy_liumang_001` | 流氓 / 流氓精英 | 流氓-普攻(`200140`)、流氓-技能(`200141`) |
| `mon_feitu_001` / `jy_feitu_001` | 匪徒 / 武当盗匪 / 匪徒首领 / 邪修首领 | 匪徒-普攻(`200150`)、匪徒-技能(`200151`) |
| `mon_eba_001`~`003` / `jy_eba_001` | 恶霸 / 沙匪 / 大恶霸 / 海匪头领 | 恶霸-普攻(`200160`)、基础刀法(`201080`)、裂地刀法(`201081`) |
| `mon_haifei_001` | 海匪 / 海边劫匪 | 海边劫匪(`203110`/`203111`) |
| `mon_dashou_001` | 打手 | 打手(`203130`/`203131`) |
| `jy_biaoshi_001` | 镖师 / 铁砂掌 / 九幽盟看守 | 镖师(`203160`/`203161`) |
| `jy_liuming_001` | 柳溟 | 柳溟(`203170`/`203171`) |
| `jy_aibieli_001` | 假·爱别离 / 爱别离（精英） | 伞击(`204010`)、御伞术(`204011`) |
| `mon_jymbangzhong_001` / `jy_jymbangzhong_001` | 九幽盟帮众 / 九幽盟精英 / 试炼先锋 | 九幽盟帮众-普攻(`200170`)、九幽盟帮众-技能(`200171`) |
| `mon_jymnan_001` / `jy_jymnan_001` | 九幽盟武者 / 九幽盟护法（男） | 穿心钉(`200200`/`201310`)、连发穿心钉(`201311`) |
| `mon_jymnv_001` / `jy_jymnv_001` | 九幽盟刺客 / 九幽盟副坛主（女） | 普攻(`201030`)、戳刺(`201031`)、撤步(`201032`) |
| `jy_jymtanzhu_001` | 九幽盟坛主（精英召唤版） | 普攻(`201110`)、半月斩(`201111`)、撒豆成兵(`202026`~`202028`) |

### 6. 门派武者、弟子、长老与化身英杰（38 个模型配置）

| 原版模型名 | 原表怪物名 | 绑定技能（名称与 ID） |
|---|---|---|
| `mon_wuzhe_001`~`003` / `jy_wuzhe_001`~`002` | 武者 / 蛮横武者 / 流浪武者 / 武灵 / 阵灵 | 武者-剑-普攻1~3(`201020`~`201022`)、基础掌法(`201120`)、劈空掌(`201121`) |
| `mon_wuzhe_sl_001` / `jy_wuzhe_sl_001`~`003` | 少林武者 / 少林护法 / 少林精英 | 燃木刀法(`201150`)、金刚伏魔拳(`201151`)、裂地神拳(`201152`)、醉梦罗汉拳(`201153`)、基础掌法(`201120`)、劈空掌(`201121`) |
| `mon_wuzhe_wd_001` / `jy_wuzhe_wd_001`~`003` | 武当武者 / 武当护法 / 武当精英 | 天罡北斗阵(`201180`)、震天铁掌(`201181`)、九宫八卦掌(`201182`)、太极剑法(`201183`)、基础掌法(`201120`)、劈空掌(`201121`) |
| `mon_wuzhe_jg_001` / `jy_wuzhe_jg_001`~`003` | 剑阁武者 / 剑阁护法 / 剑阁精英 | 狂风快剑(`201210`)、玄铁剑法(`201211`)、沧浪剑法(`201212`)、幻影剑诀(`201213`)、基础掌法(`201120`)、劈空掌(`201121`) |
| `mon_dizi_sl_001` / `mon_dizi_wd_001` / `mon_dizi_jg_001` / `mon_dizi_xy_001` | 少林 / 武当 / 剑阁 / 逍遥弟子 | 少林弟子(`203030`~`203034`)、武当弟子(`203040`~`203044`)、剑阁弟子(`203050`~`203054`)、逍遥弟子(`203060`~`203064`) |
| `mon_dizi_xx_001` / `jy_dizi_xx_001` | 仙修弟子 / 精英仙修 | 复用武当长老技能组(`203080`~`203084`) |
| `mon_dizi_mx_001` / `jy_dizi_mx_001` | 魔修弟子 / 精英魔修 | 复用逍遥长老技能组(`203220`~`203224`) |
| `mon_dizi_sx_001` / `jy_dizi_sx_001` / `mon_dizi_tianchig_001` / `jy_dizi_tianchig_001` | 散修弟子 / 天敕宫弟子 / 精英散修 / 精英天敕 | 复用剑阁长老技能组(`203090`~`203094`) |
| `jy_zhanglao_sl_001` / `wd_001` / `jg_001` / `xy_001` / `lt_001` | 少林 / 武当 / 剑阁 / 逍遥 / 灵体长老 | 少林长老(`203070`~`203074`)、武当长老(`203080`~`203084`)、剑阁长老(`203090`~`203094`)、逍遥长老(`203220`~`203224`)、治愈(`203201`) |
| `chr_male_001_lod2` / `chr_male_001_lod2_yj` / `chr_female_001_lod2` / `chr_female_001_lod2_yj` | 各门派具名对手 / 宗师英杰 / 陆地神仙英杰（步行与御剑版） | 施放主角武学库（男 54 招、女 30 招，需补齐 `剑普攻 1/4`、`北冥神功 27150` 及女角色骨骼 `chr_female_001`） |

### 7. 试炼机关阵：木/铜/铁人、玉人、结晶怪与木桩阵台（118 个模型配置 + 12 个未绑表备用 Prefab）

| 子系列 | 原版模型名 | 原表怪物名 | 绑定技能（名称与 ID） |
|---|---|---|---|
| **小木雕 / 神雕精英 / 机关龟** | `mon_xiaomudiao_001`、`jy_shendiao_001`、`jy_wugui_001`（3 个） | 小木雕、木制神雕/木雕、巨大的机关龟/铁王八/铜王八 | 小木雕普攻(`101314`)；神雕旋风(`101310`)+小雕飞击(`101311`)；普攻(`204030`)+缩壳(`204031`) |
| **木人六兵种 + 头领甲乙** | `mon_muren_001`~`006`、`mon_jinjiemuren_001`~`006`、`jy_muren_001`~`006`、`jy_jinjiemuren_001`~`006`、`jy_murentouling_001`~`002`（26 个） | 基础/进阶/精英/精密木人（空手/棍/刀/剑/暗器/弓）、木人·甲/乙 | 基础六兵种(`100110`~`100160`)、进阶六兵种(`100210`~`100260`)、精英六兵种(`101110`~`101161`、`101210`~`101261`)、头领甲/乙(`101320`~`101331`) |
| **铜人六兵种 + 头领甲乙** | `mon_tongren_001`~`006`、`mon_jinjietongren_001`~`006`、`jy_tongren_001`~`006`、`jy_jinjietongren_001`~`006`、`jy_tongrentouling_001`~`002`（26 个） | 基础/进阶/精英/精密铜人、铜人·甲/乙 | 与木人共用 `100110`~`101331` |
| **铁人六兵种 + 头领甲乙** | `mon_tieren_001`~`006`、`mon_jinjietieren_001`~`006`、`jy_tieren_001`~`006`、`jy_jinjietieren_001`~`006`、`jy_tierentouling_001`~`002`（26 个） | 基础/进阶/精英/精密铁人、铁人·甲/乙 | 与木人共用 `100110`~`101331` |
| **玉人六兵种 + 头领甲乙** | `mon_yuren_001`~`006`、`jy_yuren_001`~`006`、`jy_yurentouling_001`~`002`（14 个） | 玉人（拳/棍/刀/剑/镖/弓）、十二生肖玉人、玉人头领·甲/乙 | 玉人基础/进阶六兵种(`103110`~`103260`)、玉人头领甲/乙(`103310`~`103420`) |
| **五职业特化玉人** | `mon_yuren{db,jk,fs,gs,ck}_001`、`jy_yuren{db,jk,fs,gs,ck}_001`（10 个） | 盾兵、剑客、法师/火焰、蛊师、刺客玉人（普通+精英） | 盾兵(`104110`/`104111`)、剑客(`104130`/`104131`)、法师(`104140`/`104141`)、蛊师(`104150`/`104151`)、刺客(`104160`/`104161`) |
| **结晶机关四兵种** | `mon_jiejing{cq,zc,dr,mx}_001`、`jy_jiejing{cq,zc,dr,mx}_001`（8 个） | 结晶长枪、结晶链锯、结晶道人、结晶魔像（普通+精英） | 戳刺/疾风骤雨(`104210`/`104211`)、链锯/双重链锯(`104220`/`104221`)、符篆/封印符篆(`104230`/`104231`)、重拳(`104240`) |
| **无主动技能木桩与阵台** | `mon_muzhuang_001`~`002`、`jy_muzhuang_001`、`mon_zhenmotai_001`~`002`（5 个） | 破碎的木桩、木桩、魔玉仓库 | 无主动攻击技能 |
| **原包未绑表备用 Prefab** | `jy_muren_001_xinfaz`、`jy_murentouling_001_xinfaz`、`jy_tieren_001_xinfaz`、`jy_tongren_001_xinfaz`、`mon_muzhuang_002_xinfaz`、`jy_yurentl_001`、`jy_yurenzl_001`、`mon_yurenzl_001`、`mon_duguya_001`~`002`、`mon_tianjiesp_001`、`mon_yunya_001`（12 个） | 新手心法木/铜/铁人、玉人统领/长老、独孤崖小怪版、天劫碎片、云鸦 | 原表未启用绑定（默认不纳入正式制作） |

---

## 三、分批制作路线图（共 6 批）

| 批次 | 制作范围 | 模型配置数 | 新增动作骨骼数 | 技能数 | 当前状态 |
|---|---|---:|---:|---:|---|
| **Phase 0** | 全库 311 个敌方技能机制缺口预审 + 已交付敌方序列化基线对齐 + `AreaWarning` 节点落盘（`05163cef`） | — | — | — | 已完成（`05163cef` 已推送） |
| **第一批（Batch 1）** | 已做模型高阶变体（`仙·独臂木侠`、野猪统领、高阶玉兔、猎犬/哮天犬）+ 山野基础妖兽（新版野猪/雷火灵猪、郊狼/土狼、蛇/黑蛇、青蛙/土火蛙、蛤蟆、海龟/灵龟、三色蝙蝠、三色猴、蝎子小怪）*(注：旧版 `mon_yezhu_001~003` 与 `200210/200220/200230` 已在 1.3.0 原包剔除；`203120` 原表 0 怪物绑定)* | 27 | 13 | 18 | ✅ 已完成（Unity 四道门禁全绿） |
| **第二批（Batch 2）** | 中后期仙灵妖兽（白虎精英、插翅虎/灵虎、野猪大仙精英、雾隐狼妖、啸月灵狐、千幻梦妖/灵童、云霞鳐、青槐灵卫、嗔毛灵、砺石怪、玉参童子、窃灵妖精）+ 龙宫水族与天兵（灵兵、灵将、虾兵、蟹将、小蛟、龙女、龙子、麒麟） | 54 | 20 | 44 | 待启动 |
| **第三批（Batch 3）** | 14 位独立首领 BOSS（3A 人形/木雕 BOSS 6 位 + 龙卷风召唤物；3B 巨兽/仙魔 BOSS 8 位） | 19 | 15 | 75 | 待启动 |
| **第四批（Batch 4）** | 江湖匪寇（流氓、匪徒、恶霸、海匪、打手、镖师、柳溟、假·爱别离）+ 九幽盟人形敌方（帮众、男武者、女刺客、精英坛主） | 20 | 12 | 23 | 待启动 |
| **第五批（Batch 5）** | 门派武者/护法（通用/少林/武当/剑阁）+ 八脉弟子 + 五脉长老 + 男女英杰化身（导入 `chr_female_001` 女角骨骼） | 38 | 10 | 60 | 待启动 |
| **第六批（Batch 6）** | 试炼机关阵（6A 小木雕/精英木雕/机关龟 + 木铜铁人六兵种与头领 81 个模型；6B 六兵种玉人/头领 + 五职业特化玉人 + 四兵种结晶机关 32 个模型） | 113 | 13 | 79 | 待启动 |

---

## 四、源资产提取与四道验收门禁

1. **源资产提取保真规范**（依据 [WhiteFog美术与音频差异核查.md](WhiteFog美术与音频差异核查.md)）：
   - 动作 `AnimationClip` 从 1.3.0 原包压缩通道完整解码，保留原曲线与根运动 `m_LoopBlend*` / `m_KeepOriginal*` 设置；
   - 特效 Prefab 保留原非零 `ParticleSystemRenderer.m_Mesh`、子 `Animator.m_Controller`、`m_UseCustomVertexStreams`、`EffectHSLController`，剔除载体弹残留白色占位粒子，流光/遮罩贴图核查 `Clamp` 采样；
   - 音效 WAV 与原包 PCM 对齐，路径 + GUID 双存。
2. **工作台归属与图结构门禁**：
   - 顶层序列化字段与已交付敌方技能基线一致，显式绑定 `libraryCharacter`、`sourceId`、`castSeconds`、`combatRandomId`；
   - 禁止空 `False` 分支 `Branch`、硬编码 ID 或穷举堆叠；
   - 重导 `docs/unity-skill-catalog.js`，核对工作台真实角色分组筛选可见且 `未归属角色 == 0`。
3. **命中结算与异步双模式回归门禁**：
   - 核对目标数上限、`RuntimeId` 受击者、扣血与 Buff 层数；
   - 通过 `SkillRuntimeRegression` 与 `AllSkillsAsyncRegression`。
4. **真实试放场景镜头视觉门禁**：
   - 在 Preview 场景用工作台镜头逐招对照 1.3.0 原包轨道，核查动作、挂点、施法/飞行/受击特效，保留关键帧备查。

---

## 五、Phase 0 全库敌方技能轨道预审结论与 C# 扩展落盘方案

对 1.3.0 全部 336 条敌方 `skill_info` 及其客户端 Lua 轨道（`Lua/app/battle/config/skill/*.luac`）、`SkillActionHandler.lua`、`WarnEffect.lua`、`SkillRelease.lua` 完成静态解码核查（0 解码错误）：

### 1. 全库敌方轨道 `ACTION_TYPE` 分布与状态对齐
- **现有工作台零改代码即可表达的动作**：`END(99)`（336 招）、`ANIMATION(100)`（335 招）、`EFFECT(101)`（235 招）、`HIT(102)`（162 招）、`BULLET(103)`（170 招）、`MOVESKILL(107)`（336 招，收招可移动时点标记）、`AUDIO(112)`，以及 `MULBULLET(108)`（6 招，多发投射物节点即可表达）。
- **特殊机制状态对齐**：
  1. **非投射物特效局部偏移/旋转/缩放（`EffectCue`）—— ✅ 并行会话已完成**：
     - 工作区 [OriginalSkillGraph.cs](../Assets/CombatFramework/SkillWorkbench/Runtime/OriginalSkillGraph.cs) 与 [OriginalSkillVisualAction.cs](../Assets/CombatFramework/MCC/Shared/Scripts/CustomClass/Action/OriginalSkillVisualAction.cs) 已补齐 `EffectCue.offset`、`rotation`、`scale`，本会话无需重复修改。
  2. **同阵营本方群体选目标（`SkillTargetSelection`）—— ✅ 并行会话已完成**：
     - 工作区 [SkillTargetSelection.cs](../Assets/CombatFramework/MCC/Shared/Scripts/Core/Graph/SkillTargetSelection.cs) 与 [SkillWorkbench.TargetSelection.cs](../Assets/CombatFramework/SkillWorkbench/Editor/SkillWorkbench.TargetSelection.cs) 已由并行会话补齐本方候选范围，本会话不触碰相关文件。
  3. **通用「显示范围预警（`AreaWarning`）」动作节点（承接 `ACTION_TYPE.WARN = 110`，全库 19 招，第一批 `206164`）—— 📋 详细技术方案与风险评估见下节**。
  4. **后续批次缺口预留 · 施法冲锋/突进/撤步（`RUSH = 109` 3 招、`DISTANCE = 111` 4 招）与召唤（`撒豆成兵` / `呼唤帮手`）**：
     - **第一批影响**：**0 招**（已核实野猪王 `202042/202043/202045` 在 `monster_info` 中未绑定任何怪物；正式绑定 `RUSH/DISTANCE` 的技能分布在第三、四、六批，届时开工前再专项讨论确认）。

---

## 六、通用动作节点「显示范围预警（`AreaWarning`）」详细设计与风险评估

### 1. 设计目标与原作 1.3.0 校对事实
- **不依赖任何地形/地面检测**：还原源码 `WarnEffect:initTransform` 取起点角色世界坐标 `(pos.x, pos.y + 0.3, pos.z)` 并水平朝向 `(targetPos.x, targetPos.y + 0.3, targetPos.z)`。通用节点严格定义为**基于角色位置 + 局部偏移 + 水平朝向**的范围预警表现，不引入任何地形射线或碰撞层假设。
- **Prefab 完全可自定义，强制采用 `PATH + guid` 双存模式（`SkillPrefabBinding`）**：
  - 严禁在 C# 运行时、框架或编辑器代码中硬编码任何预警 Prefab 路径；
  - 复用 `Action.cs` 已有的 `[SerializeReference] public SkillPrefabBinding prefabBinding;`（同步镜像 `StringValues[0]` 路径），通过工作台标准 `SkillPrefabField` 选择 `Assets/Resources/` 下任意自定义 Prefab；
  - 编辑器侧接入 [SkillPrefabField.cs](../Assets/CombatFramework/SkillWorkbench/Editor/SkillPrefabField.cs) 的 `SyncGraph`（拖动/重命名文件或目录后按 GUID 自动修正路径）与 `ValidateAllBindings`（打包前强校验失效 GUID，同名新资产不误绑）；
  - 运行时通过 `SkillResourceAddresses.TryGetFileName(effectivePath, out string address)` 转成 `ResourceMgr` 标准地址，交由对应角色的 `BaseResLoaderAsyncMono`（`SkillOwnedPrefabSlot.Create`）支持**同步 / 异步双模式加载与引用归还**。

### 2. 原作 6 套共用预警资源归档（框架共用表现资源）
从 1.3.0 `resourcesab/prefabs/indicator.ab` 提取 6 套预警 Prefab 及其材质、贴图、网格与 3 个专用 Shader（`Star03/Indicators/Basic`、`Star03/Indicators/FillLinear`、`Star03/Indicators/FillCone`），按目录规范归入框架共用表现目录 `Assets/Resources/表现资源/Common/Indicators/`：
- `ConeIndicator.prefab` / `ConeIndicator_Gold.prefab`（扇形：`Base` + `LBorder` + `RBorder`）
- `CircularIndicator.prefab` / `CircularIndicator_Gold.prefab`（圆形：`Base` + 隐藏边线，金圈含 `base01` 流光环 `Tube001`）
- `DirectionIndicator.prefab` / `DirectionIndicator_Gold.prefab`（矩形直线：`Base` 使用 `Plane001`）

### 3. 节点配置字段（按前置条件收敛显示）
| 字段 | 存储槽位 | 前置条件与说明 |
|---|---|---|
| **预警 Prefab** | `action.prefabBinding` (`path + guid`) + `StringValues[0]` | 必填，`Assets/Resources/` 下任意预警或特效 Prefab 选择框 |
| **起点对象** | `inputPort[1]` (`EntityIn`) + `SkillPresentationTargets` | 默认 `施加者 (Dealer)`，下拉支持 `目标` 及 **「高级：按规则选目标」** |
| **水平朝向方式** | `IntValues[0]` (`Enum`) | `0 = 水平朝向参考对象（仅 XZ 平面转向，无参考对象时回退起点角色自身朝向）`、`1 = 沿起点对象自身水平朝向` |
| **朝向参考对象** | `inputPort[2]` (`EntityIn`) | 仅当「水平朝向方式 = 水平朝向参考对象」时显示，默认 `目标 (Target)` |
| **水平偏角（度）** | `FloatValues[0]` | 默认 `0`，在计算出的水平 Yaw 上叠加偏转角 |
| **位置偏移 X / Y / Z** | `FloatValues[1..3]` | 相对起点角色水平朝向的局部偏移，默认 `(0, 0.3, 0)` |
| **范围形状模式** | `IntValues[1]` (`Enum`) | `0 = 扇形（半径 + 张角）`、`1 = 圆形（半径）`、`2 = 矩形长条（宽度 + 长度）`、`3 = 保持 Prefab 原尺寸（仅乘整体缩放）` |
| **半径 / 长度（米）** | `FloatValues[4]` | `扇形 / 圆形 / 矩形` 模式显示；扇形/圆形根节点等比缩放 `= 半径 × 2`（对应原作 `targetRange / 50`），矩形 `Z` 缩放 `= 长度`（对应原作 `targetRange / 100`） |
| **扇形总张角（度）** | `FloatValues[5]` | **仅 `扇形` 模式显示**（例如原作半角 `60°` 填总张角 `120°`）；通过 `MaterialPropertyBlock` 写入 `_Expand = Clamp01(张角 / 360)`，并若存在 `LBorder` / `RBorder` 子节点则设局部旋转 `(90, ±张角/2, 0)` |
| **矩形宽度（米）** | `FloatValues[6]` | **仅 `矩形长条` 模式显示**；根节点 `X` 缩放 `= 宽度 × 2`（对应原作 `targetAngle / 50`） |
| **整体缩放倍率** | `FloatValues[7]` | **仅 `保持 Prefab 原尺寸` 模式显示**，默认 `1.0` |
| **显示时长（秒）** | `FloatValues[8]` | 默认 `1.5`（如 `206164` 填 `6.0`），控制存在时长与进度 `0 → 1` 推进周期 |
| **进度材质属性名** | `StringValues[1]` | 默认 `"_Fill"`；非空时用 `MaterialPropertyBlock` 对 `Base` 子节点（无 `Base` 则对含该属性的激活 `Renderer`）每帧推进 `0 → 1`；清空则不改材质属性（兼容纯粒子自定义预警） |
| **施法打断时同步销毁** | `BoolValues[0]` | 默认 `true`；记录施法者 `ulong RuntimeId` 与触发时 `CastInterruptionVersion`，一旦打断或实体注销立即调用 `DisposeSlot()` 销毁并归还资源 |

### 4. 异步加载追帧（Async Catch-Up）与生命周期安全
- **仅存 `ulong RuntimeId`**：运行时驱动逻辑仅持有 `SkillEntityHandle`（`ulong RuntimeId`），绝不持有 `Entity` 或 `EntityComponent` 强引用。
- **异步晚到追帧与超时跳过**：
  - 记录节点实际触发时刻 `startedAt = CombatClock.Now()`；
  - 若 `UseAsyncPresentation = true` 且资源异步加载完成时 `CombatClock.Now() - startedAt >= duration`，`SkillOwnedPrefabSlot` 直接跳过生成并归还引用（杜绝出招结束后才冒出迟到预警框）；
  - 若回调到达时 `0 < elapsed < duration`，首帧立即按真实已流逝比例 `fill = Clamp01((float)(elapsed / duration))` 写入 `MaterialPropertyBlock`，并在剩余 `duration - elapsed` 准点到达 `1.0` 销毁，保证同步与异步模式下预警结束时刻严格一致。
- **不污染 `sharedMaterial`**：全程通过 `Renderer.GetPropertyBlock` / `SetPropertyBlock` 写入 `_Fill` 与 `_Expand`，零材质实例泄漏。

### 5. 风险评估与管控措施
1. **对现有技能与框架运行时的回归风险：低（零侵入）**
   - 新增独立动作类 `AreaWarningAction.cs` + `AreaWarningAction_interface.txt`，**不新增** `Action.cs` 序列化字段（直接复用已有的 `Action.prefabBinding`），对现有 84 个主动/敌方技能 `.asset` 零影响。
   - 纯表现动作（无伤害/状态结算副作用），复用已通过全量异步回归测试的 `SkillOwnedPrefabSlot` 与 `BaseResLoaderAsyncMono` 引用归还机制。
2. **Shader 提取与渲染一致性风险：低（可单测与试放镜头双重校验）**
   - 工程内原本没有 `Star03/Indicators/{Basic,FillLinear,FillCone}` 三个 Shader；需从 1.3.0 原包完整提取对应 Shader / 贴图 / 网格，核对透明队列 `3005`、`_MirrorU` 左右边线镜像、`_Expand` 张角裁剪与 `_Fill` 进度方向与原作一致。
3. **工作区并行会话文件冲突风险：中 → 通过最小触点与错峰修改降至零**
   - 当前工作区存在另一并行对话未提交的文件改动（含 [SkillWorkbench.cs](../Assets/CombatFramework/SkillWorkbench/Editor/SkillWorkbench.cs)、`SkillWorkbench.Projectile.cs`、`SkillWorkbench.TargetSelection.cs`、`OriginalSkillEditorExport.cs` 等）。
   - 本功能涉及文件拆分：
     - **纯新增文件（0 冲突）**：`AreaWarningAction.cs`、`AreaWarningAction_interface.txt`、`Assets/Resources/表现资源/Common/Indicators/*`、`Assets/Tests/Editor/AreaWarningActionTests.cs`。
     - **当前工作区干净文件（0 冲突）**：[GraphEditorText.cs](../Assets/CombatFramework/MCC/Shared/Editor/Graph/UI/GraphEditorText.cs)、[link.xml](../Assets/CombatFramework/MCC/MasterCombatCore/link.xml)、[SkillPresentationTargets.cs](../Assets/CombatFramework/SkillWorkbench/Runtime/SkillPresentationTargets.cs)、[SkillPrefabField.cs](../Assets/CombatFramework/SkillWorkbench/Editor/SkillPrefabField.cs)。
     - **唯一与并行对话重叠的文件（仅 1 处 4 行）**：[SkillWorkbench.cs](../Assets/CombatFramework/SkillWorkbench/Editor/SkillWorkbench.cs) 的 `String_Variable` 检查器分支（将 `AreaWarning` 的 `path` 路由到 `SkillPrefabField`；动作菜单和导出器无需改并行文件，现有机制会自动扫描 `*Action_interface.txt` 与 `CustomInterface.Elements`）。
   - **规避措施**：先完成纯新增资源与干净文件的实现，修改 `SkillWorkbench.cs` 那 4 行前核对文件最新状态做增量单点插入，绝不覆盖并行对话的任何改动。

---

## 七、尚未制作清单汇总与续作交接规范（Batch 2～Batch 6）

### 1. 剩余待制作批次总览（共 243 个有效有技能模型 / 281 招技能）

| 批次 | 剩余制作范围 | 待做模型数 | 待做骨骼数 | 待做技能数 | 潜在 C# 机制缺口提醒（开工前先讨论） |
|---|---|---:|---:|---:|---|
| **第二批（Batch 2）** | 中后期仙灵妖兽（白虎精英、插翅虎/灵虎、野猪大仙精英、雾隐狼妖、啸月灵狐、千幻梦妖/灵童、云霞鳐、青槐灵卫、嗔毛灵、砺石怪、玉参童子、窃灵妖精）+ 龙宫水族与天兵（灵兵、灵将、虾兵、蟹将、小蛟、龙女、龙子、麒麟） | **54** | **20** | **44** | 无已知新增节点阻断（优先核查 `AreaWarning` 预警与群体 Buff/Debuff 参数） |
| **第三批（Batch 3）** | 14 位独立首领 BOSS（3A 人形/木雕 BOSS 6 位 + 龙卷风召唤物；3B 巨兽/仙魔 BOSS 8 位） | **19** | **15** | **75** | 含 `RUSH(109)` 冲锋、`DISTANCE(111)` 撤步/突进与 `呼唤帮手` 召唤机制，需在开工前与用户确认方案 |
| **第四批（Batch 4）** | 江湖匪寇（流氓、匪徒、恶霸、海匪、打手、镖师、柳溟、假·爱别离）+ 九幽盟人形敌方（帮众、男武者、女刺客、精英坛主） | **20** | **12** | **23** | 少量近战突进/位移，开工前逐招核对轨道 |
| **第五批（Batch 5）** | 门派武者/护法（通用/少林/武当/剑阁）+ 八脉弟子 + 五脉长老 + 男女英杰化身（导入 `chr_female_001` 女角骨骼） | **38** | **10** | **60** | 需引入 `chr_female_001` 女角骨骼与补齐缺失主角武学引用 |
| **第六批（Batch 6）** | 试炼机关阵（6A 小木雕/精英木雕/机关龟 + 木铜铁人六兵种与头领 81 个；6B 六兵种玉人/头领 + 五职业特化玉人 + 四兵种结晶机关 32 个；另 5 个无技能木桩/阵台按需） | **112** | **13** | **79** | 高度复用同骨骼换皮与共享技能组，可按兵种批量生成 |
| **合计（剩余未做）** | **Batch 2 ～ Batch 6** | **243** | **70** | **281** | *(已排除 1.3.0 原包物理删除的 `mon_yezhu_001~003` 与 0 绑定的 `203120`)* |

### 2. 第一批沉淀的批量建图与验收硬规范（Batch 2～6 直接沿用）
1. **源资产提取不依赖本地或远端 Codex**：后续直接从本地或局域网共享路径读取 1.3.0 `.ab` 包，利用框架现有 `SkillSourceClipImporter.Bake` + `AnimatorUtility.DeoptimizeTransformHierarchy` 管线批量重建模型、动作与特效，全程不调用任何 Codex CLI。
2. **敌方共享伤害流程**：全部怪物伤害技能的 `FormulaImpact.calculation` 必须显式绑定 `Assets/Resources/宗师之上/逻辑资源/公式/宗师之上数值/宗师之上实战属性伤害.asset`（`GUID: 95ee0b9157c527c4ea3a225ec10be8ad`，`mode = SharedFlow(1)`、`flowSource = FlowAsset(1)`、`linkedStageAsset = null`），禁止误绑主角流程 `通用伤害流程.asset`（`a8a11169...`，要求 `level.agiFactor`）。
3. **关键序列化防坑**：
   - `Animation` 节点强制 `SkillMotion.Source.AnimationClip (1)` 走异步 `SkillClipPlayer`；
   - `SelectTarget.找到目标时` 直接下游绑 `EntityType.SelectedTarget (6)`，而 `FormulaImpact.命中` / `Projectile.命中` 下游强制绑 `EntityType.Target (2)`（因 `ProjectileAction.BuildContactHandler` 触发时会执行 `ClearSelectedTargets()`）；
   - 原表 `target_angle` 为半角，工作台 `TargetInSector` 与 `AreaWarning` 扇形总张角 `= target_angle × 2`；
   - 全工程 `Assets/Resources/` 下 `.prefab / .anim / .wav / .asset` 保持裸文件名全局唯一（防 `ResourceMgr` 撞名）。
