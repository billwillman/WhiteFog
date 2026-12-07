# WhiteFog 美术与音频差异核查

> 迁移说明（2026-12-07）：本报告由 `E:/zszs_restore/WhiteFog美术与音频差异核查.md` 迁入 WhiteFog 的 `docs` 目录，保留原核查结论与范围，未在迁移时重新核查 WhiteFog 后续提交。文中“本工程”“本批迁入”均指 `zszs_restore` 还原工程，不代表 WhiteFog 已完成相应修复。WhiteFog 内的资产链接已改为仓库相对路径；指向 `E:/zszs_restore/` 的审计证据仍是本地外部文件，未随本文提交，在线阅读时需在该还原工程查看。

更新日期：2026-12-07。范围：本批 33 个技能的已收集资源；仅检查 WhiteFog 的美术和音频，不参考或移植它的技能框架、技能逻辑、战斗规则。

## 核查依据与结论

原版依据为 `E:/zszs_1.3.0_20261118_043440_4d006` 中的真实资源对象、原动画压缩曲线、材质和 Shader 程序、音频解码数据。WhiteFog 是候选资源来源，不作为原版行为或视觉正确性的证明。

- 已确认 14 份同名 WhiteFog 动画与正式资源的曲线结构或根运动设置不一致；未直接复制这些动画。
- 已确认 WhiteFog 的 `OriginalParticle.shader` 含 H5 专用实现；没有用它覆盖原版技能 Shader。
- 本轮核对的 100 个 WhiteFog 美术 WAV 均找到了原版 PCM 完全一致的音频，未发现音频内容差异。本批复用其中 48 个，其余 67 个所需音效从原包补齐。
- 已完成 79 个 WhiteFog 预制体候选的逐节点、粒子模块和非零引用审查，具体差异见下文；对象编号变化本身不构成视觉错误。

曲线重新采样、序列化版本变化或对象编号变化不必然造成画面差异。下文记录的是源数据不一致及复用风险；实际视觉影响未逐项完成 Unity 复现，不把静态差异数量当作视觉错误数量。

## 已确认：动画源数据不一致

| 技能动作 | 旋转曲线数量：原还原 / WhiteFog | 根运动或循环设置差异 | WhiteFog 文件 |
|---|---:|---|---|
| chr_male_001@quan_zuiquan_24040 | 112 / 59 | `m_LoopBlendOrientation`：1 → 0；`m_LoopBlendPositionY`：1 → 0；`m_LoopBlendPositionXZ`：1 → 0；`m_KeepOriginalOrientation`：1 → 0；`m_KeepOriginalPositionXZ`：1 → 0 | [源文件](<../Assets/Resources/宗师之上/表现资源/技能/醉梦罗汉拳/动作/chr_male_001@quan_zuiquan_24040.anim>) |
| chr_male_001@quan_damo_25040 | 125 / 58 | `m_LoopBlendOrientation`：1 → 0；`m_LoopBlendPositionY`：1 → 0；`m_LoopBlendPositionXZ`：1 → 0；`m_KeepOriginalOrientation`：1 → 0；`m_KeepOriginalPositionXZ`：1 → 0 | [源文件](<../Assets/Resources/宗师之上/表现资源/技能/达摩渡世拳/动作/chr_male_001@quan_damo_25040.anim>) |
| chr_male_001@gun_nanming_25020 | 88 / 59 | `m_LoopBlendOrientation`：1 → 0；`m_LoopBlendPositionY`：1 → 0；`m_LoopBlendPositionXZ`：1 → 0；`m_KeepOriginalOrientation`：1 → 0；`m_KeepOriginalPositionXZ`：1 → 0 | [源文件](<../Assets/Resources/宗师之上/表现资源/技能/南明离火棍/动作/chr_male_001@gun_nanming_25020.anim>) |
| chr_male_001@other_liufeng_26140 | 123 / 59 | `m_LoopBlendOrientation`：1 → 0；`m_LoopBlendPositionY`：1 → 0；`m_LoopBlendPositionXZ`：1 → 0；`m_KeepOriginalOrientation`：1 → 0；`m_KeepOriginalPositionXZ`：1 → 0 | [源文件](<../Assets/Resources/宗师之上/表现资源/技能/流风回雪扇/动作/chr_male_001@other_liufeng_26140.anim>) |
| chr_male_001@quan_liedi_24030 | 112 / 59 | `m_LoopBlendOrientation`：1 → 0；`m_LoopBlendPositionY`：1 → 0；`m_LoopBlendPositionXZ`：1 → 0；`m_KeepOriginalOrientation`：1 → 0；`m_KeepOriginalPositionXZ`：1 → 0 | [源文件](<../Assets/Resources/宗师之上/表现资源/技能/裂地神拳/动作/chr_male_001@quan_liedi_24030.anim>) |
| chr_male_001@other_beidouzhen_24050 | 119 / 59 | `m_LoopBlendOrientation`：1 → 0；`m_LoopBlendPositionY`：1 → 0；`m_LoopBlendPositionXZ`：1 → 0；`m_KeepOriginalOrientation`：1 → 0；`m_KeepOriginalPositionXZ`：1 → 0 | [源文件](<../Assets/Resources/宗师之上/表现资源/技能/天罡北斗阵/动作/chr_male_001@other_beidouzhen_24050.anim>) |
| chr_male_001@quan_zhentian_24060 | 123 / 59 | `m_LoopBlendOrientation`：1 → 0；`m_LoopBlendPositionY`：1 → 0；`m_LoopBlendPositionXZ`：1 → 0；`m_KeepOriginalOrientation`：1 → 0；`m_KeepOriginalPositionXZ`：1 → 0 | [源文件](<../Assets/Resources/宗师之上/表现资源/技能/震天铁掌/动作/chr_male_001@quan_zhentian_24060.anim>) |
| chr_male_001@zhang_bagua_24070 | 123 / 59 | `m_LoopBlendOrientation`：1 → 0；`m_LoopBlendPositionY`：1 → 0；`m_LoopBlendPositionXZ`：1 → 0；`m_KeepOriginalOrientation`：1 → 0；`m_KeepOriginalPositionXZ`：1 → 0 | [源文件](<../Assets/Resources/宗师之上/表现资源/技能/九宫八卦掌/动作/chr_male_001@zhang_bagua_24070.anim>) |
| chr_male_001@anqi_qingming_26130 | 102 / 59 | `m_LoopBlendOrientation`：1 → 0；`m_LoopBlendPositionY`：1 → 0；`m_LoopBlendPositionXZ`：1 → 0；`m_KeepOriginalOrientation`：1 → 0；`m_KeepOriginalPositionXZ`：1 → 0 | [源文件](<../Assets/Resources/宗师之上/表现资源/技能/青冥九针/动作/chr_male_001@anqi_qingming_26130.anim>) |
| chr_male_001@zhi_biluo_26150 | 107 / 59 | `m_LoopBlendOrientation`：1 → 0；`m_LoopBlendPositionY`：1 → 0；`m_LoopBlendPositionXZ`：1 → 0；`m_KeepOriginalOrientation`：1 → 0；`m_KeepOriginalPositionXZ`：1 → 0 | [源文件](<../Assets/Resources/宗师之上/表现资源/技能/碧落黄泉手/动作/chr_male_001@zhi_biluo_26150.anim>) |
| chr_male_001@jian_canglang_24110 | 122 / 59 | `m_LoopBlendOrientation`：1 → 0；`m_LoopBlendPositionY`：1 → 0；`m_LoopBlendPositionXZ`：1 → 0；`m_KeepOriginalOrientation`：1 → 0；`m_KeepOriginalPositionXZ`：1 → 0 | [源文件](<../Assets/Resources/宗师之上/表现资源/技能/沧浪剑法/动作/chr_male_001@jian_canglang_24110.anim>) |
| chr_male_001@jian_huanying_24120 | 120 / 59 | `m_LoopBlendOrientation`：1 → 0；`m_LoopBlendPositionY`：1 → 0；`m_LoopBlendPositionXZ`：1 → 0；`m_KeepOriginalOrientation`：1 → 0；`m_KeepOriginalPositionXZ`：1 → 0 | [源文件](<../Assets/Resources/宗师之上/表现资源/技能/幻影剑诀/动作/chr_male_001@jian_huanying_24120.anim>) |
| chr_male_001@zhi_yiyang_25010 | 123 / 59 | `m_LoopBlendOrientation`：1 → 0；`m_LoopBlendPositionY`：1 → 0；`m_LoopBlendPositionXZ`：1 → 0；`m_KeepOriginalOrientation`：1 → 0；`m_KeepOriginalPositionXZ`：1 → 0 | [源文件](<../Assets/Resources/宗师之上/表现资源/技能/一阳指/动作/chr_male_001@zhi_yiyang_25010.anim>) |
| chr_male_001@zhi_wuxiang_26010 | 124 / 59 | `m_LoopBlendOrientation`：1 → 0；`m_LoopBlendPositionY`：1 → 0；`m_LoopBlendPositionXZ`：1 → 0；`m_KeepOriginalOrientation`：1 → 0；`m_KeepOriginalPositionXZ`：1 → 0 | [源文件](<../Assets/Resources/宗师之上/表现资源/技能/无相劫指/动作/chr_male_001@zhi_wuxiang_26010.anim>) |

处理方式：按正式包压缩通道解码为可编辑 AnimationClip，保留原路径、曲线、时长和根运动设置。仅完整解析的动作注册为源资源；无法核实的路径不丢弃、不输出为已完成。

证据：[动画逐项差异及原对象 SHA-256](<E:/zszs_restore/CombatRestore_1.3.0/Index/skill-animation-whitefog-review.json>)；[原动画转换与数值核查](<E:/zszs_restore/CombatRestore_1.3.0/Index/skill-animation-source.json>)。

### 动画未核实项（不是已证实的 WhiteFog 错误）

- 技能 26010、26020 的原动画均有路径哈希 `865869014` 尚未解出：保留为缺项，未注册不完整动画。
- 技能 26030 的原配置请求 `chr_male001@other_dabei_26030.anim`，现原资产索引为 `chr_male_001@other_dabei_26030.anim`；没有自行做相似名别名。
- 技能 27130 的原配置请求 `anqi/chr_male_001@anqi_hanbing_27130.anim`，未在原资产索引命中；没有用同类动作替代。

## 已确认：粒子 Shader 有工程专用改写

WhiteFog 文件：[OriginalParticle.shader](<../Assets/Resources/宗师之上/表现资源/着色器/OriginalParticle.shader>)。

- Shader 名称为 `WhiteFog/Original Skill Particle`，不是原包 `RhinoX/Effect/FX_Standard`。
- 含 `H5_PARTICLE_DEPTH_CAPTURE` 开关、`_H5DepthCapture` 参数及对应深度采集分支。
- 该文件是另一工程维护的 Shader 实现，不能仅因显示相似就认定所有原材质关键字、混合状态和通道均已保留。

处理方式：从正式 Shader 对象中提取材质实际关键字对应的程序，恢复到本工程 `Assets/Restored/OriginalSkillArt/Shaders`；保留原材质贴图引用、绘制状态及通道。没有引入 WhiteFog 的 H5 分支或技能逻辑。

证据：[源 Shader 程序、原对象散列与材质映射](<E:/zszs_restore/CombatRestore_1.3.0/Index/skill-art-shaders.json>)。编译核对仅用于排错，不作为 Unity 源加载或画面验收通过的替代。

## 音频：本轮未发现 PCM 内容不一致

核对采样率、声道、帧数及逐字节 PCM，不用 WAV 文件头或文件总散列不同来判定声音不同。WhiteFog 美术目录的 100 个 WAV 都找到了对应正式 PCM；本批迁入 115 个原地址（48 个复用 WhiteFog、67 个从正式包补齐）。第二轮从正式包重新解码核查 115 个交付源文件，无差异。

证据：[音频来源与映射](<E:/zszs_restore/CombatRestore_1.3.0/Index/skill-audio-source.json>)；[独立二次解码核验](<E:/zszs_restore/CombatRestore_1.3.0/Index/skill-audio-source-audit.json>)。

## 预制体、材质、贴图、网格：二次静态核查已完成

范围：274 个原包预制体中找到 79 个 WhiteFog 候选，79 个已逐项审查。没有候选的 195 个不据此判为 WhiteFog 缺失，因为本次只按已收集资源身份和候选路径检索。

### 已确认的引用与结构差异

- 9 个候选中共有 12 个原非零引用变为零。涉及动画控制器及 ParticleSystemRenderer 网格。
- 16 个候选缺少原 `EffectHSLController` 组件。
- 灼烧 `_lod2` 候选缺少 2 个原节点。

这些差异意味着不能按“同名预制体”直接复用。某些网格槽是否在原 renderMode 下实际使用、缺失节点是否在特定时序显示，仍需 Unity 画面确认；下表不把每个静态差异都写成必然可见缺陷。

| WhiteFog 文件 | 原包地址 | 原非零引用变零的位置 |
|---|---|---|
| [vfx_cha_buff_huixin.prefab](<../Assets/Resources/宗师之上/表现资源/特效/vfx_cha_buff_huixin.prefab>) | `Prefabs/Effect/Buff/vfx_cha_buff_huixin.prefab` | `/huixin#0/Animator#0/m_Controller` |
| [eff_chr_huanyingjianfatrail.prefab](<../Assets/Resources/宗师之上/表现资源/技能/幻影剑诀/特效/eff_chr_huanyingjianfatrail.prefab>) | `Prefabs/Effect/Character/Huanyingjianfa/eff_chr_Huanyingjianfatrail.prefab` | `/01#0/ParticleSystemRenderer#0/m_Mesh` |
| [eff_chr_huanyingjianfatrail.prefab](<../Assets/Resources/宗师之上/表现资源/技能/幻影剑诀/特效/eff_chr_huanyingjianfatrail.prefab>) | `Prefabs/Effect/Character/Huanyingjianfa/eff_chr_Huanyingjianfatrail.prefab` | `/02#0/ParticleSystemRenderer#0/m_Mesh` |
| [eff_chr_huanyingjianfatrail.prefab](<../Assets/Resources/宗师之上/表现资源/技能/幻影剑诀/特效/eff_chr_huanyingjianfatrail.prefab>) | `Prefabs/Effect/Character/Huanyingjianfa/eff_chr_Huanyingjianfatrail.prefab` | `/lod1#0/03#0/ParticleSystemRenderer#0/m_Mesh` |
| [eff_chr_huanyingjianfatrail_d.prefab](<../Assets/Resources/宗师之上/表现资源/技能/幻影剑诀/特效/eff_chr_huanyingjianfatrail_d.prefab>) | `Prefabs/Effect/Character/Huanyingjianfa/eff_chr_Huanyingjianfatrail_d.prefab` | `/02#0/ParticleSystemRenderer#0/m_Mesh` |
| [eff_chr_huanyingjianfatrail_d.prefab](<../Assets/Resources/宗师之上/表现资源/技能/幻影剑诀/特效/eff_chr_huanyingjianfatrail_d.prefab>) | `Prefabs/Effect/Character/Huanyingjianfa/eff_chr_Huanyingjianfatrail_d.prefab` | `/lod1#0/03#0/ParticleSystemRenderer#0/m_Mesh` |
| [Jiugongbaguazhang_hit.prefab](<../Assets/Resources/宗师之上/表现资源/技能/九宫八卦掌/特效/Jiugongbaguazhang_hit.prefab>) | `Prefabs/Effect/Character/Jiugongbaguazhang/Jiugongbaguazhang_hit.prefab` | `/lod2#0/ring03#0/ParticleSystemRenderer#0/m_Mesh` |
| [Jiugongbaguazhang_hit_d.prefab](<../Assets/Resources/宗师之上/表现资源/技能/九宫八卦掌/特效/Jiugongbaguazhang_hit_d.prefab>) | `Prefabs/Effect/Character/Jiugongbaguazhang/Jiugongbaguazhang_hit_d.prefab` | `/lod2#0/ring03#0/ParticleSystemRenderer#0/m_Mesh` |
| [vfx_liufenghuixueshan_shifa02.prefab](<../Assets/Resources/宗师之上/表现资源/技能/流风回雪扇/特效/vfx_liufenghuixueshan_shifa02.prefab>) | `Prefabs/Effect/Character/Liufenghuixueshan/vfx_liufenghuixueshan_shifa02.prefab` | `/root_shanzi#0/wp_shanzi_001#0/Animator#0/m_Controller` |
| [Tiangangbeidouzhen_hit.prefab](<../Assets/Resources/宗师之上/表现资源/技能/天罡北斗阵/特效/Tiangangbeidouzhen_hit.prefab>) | `Prefabs/Effect/Character/Tiangangbeidouzhen/Tiangangbeidouzhen_hit.prefab` | `/lod1#0/06#0/ParticleSystemRenderer#0/m_Mesh` |
| [Tiangangbeidouzhen_hit_d.prefab](<../Assets/Resources/宗师之上/表现资源/技能/天罡北斗阵/特效/Tiangangbeidouzhen_hit_d.prefab>) | `Prefabs/Effect/Character/Tiangangbeidouzhen/Tiangangbeidouzhen_hit_d.prefab` | `/lod1#0/06#0/ParticleSystemRenderer#0/m_Mesh` |
| [eff_chr_Zuiquanhit02.prefab](<../Assets/Resources/宗师之上/表现资源/技能/醉梦罗汉拳/特效/eff_chr_Zuiquanhit02.prefab>) | `Prefabs/Effect/Character/Zuiquan/eff_chr_Zuiquanhit02.prefab` | `/lod2#0/Zuiquanhit02_7#0/ParticleSystemRenderer#0/m_Mesh` |

缺组件/节点的具体条目：

| WhiteFog 文件 | 原包地址 | 已确认差异 |
|---|---|---|
| [vfx_cha_buff_zhuoshao_lod2.prefab](<../Assets/Resources/宗师之上/表现资源/特效/vfx_cha_buff_zhuoshao_lod2.prefab>) | `Prefabs/Effect/Buff/vfx_cha_buff_zhuoshao_lod2.prefab` | missing_node：`/Particle System#0`；missing_node：`/Wanjianguizonghit03 (1)#0` |
| [eff_chr_canglangjianfahit.prefab](<../Assets/Resources/宗师之上/表现资源/技能/沧浪剑法/特效/eff_chr_canglangjianfahit.prefab>) | `Prefabs/Effect/Character/Canglangjianfa/eff_chr_canglangjianfahit.prefab` | missing_component：`` |
| [eff_chr_canglangjianfahit_d.prefab](<../Assets/Resources/宗师之上/表现资源/技能/沧浪剑法/特效/eff_chr_canglangjianfahit_d.prefab>) | `Prefabs/Effect/Character/Canglangjianfa/eff_chr_canglangjianfahit_d.prefab` | missing_component：`` |
| [eff_chr_canglangjianfashifa.prefab](<../Assets/Resources/宗师之上/表现资源/技能/沧浪剑法/特效/eff_chr_canglangjianfashifa.prefab>) | `Prefabs/Effect/Character/Canglangjianfa/eff_chr_canglangjianfashifa.prefab` | missing_component：`` |
| [eff_chr_canglangjianfashifa_d.prefab](<../Assets/Resources/宗师之上/表现资源/技能/沧浪剑法/特效/eff_chr_canglangjianfashifa_d.prefab>) | `Prefabs/Effect/Character/Canglangjianfa/eff_chr_canglangjianfashifa_d.prefab` | missing_component：`` |
| [eff_chr_canglangjianfatrail.prefab](<../Assets/Resources/宗师之上/表现资源/技能/沧浪剑法/特效/eff_chr_canglangjianfatrail.prefab>) | `Prefabs/Effect/Character/Canglangjianfa/eff_chr_canglangjianfatrail.prefab` | missing_component：`` |
| [eff_chr_canglangjianfatrail_d.prefab](<../Assets/Resources/宗师之上/表现资源/技能/沧浪剑法/特效/eff_chr_canglangjianfatrail_d.prefab>) | `Prefabs/Effect/Character/Canglangjianfa/eff_chr_canglangjianfatrail_d.prefab` | missing_component：`` |
| [Effect_empty.prefab](<../Assets/Resources/宗师之上/表现资源/技能/青冥九针/特效/Effect_empty.prefab>) | `Prefabs/Effect/Character/Effect_empty.prefab` | missing_component：`` |
| [eff_chr_huanyingjianfahit01.prefab](<../Assets/Resources/宗师之上/表现资源/技能/幻影剑诀/特效/eff_chr_huanyingjianfahit01.prefab>) | `Prefabs/Effect/Character/Huanyingjianfa/eff_chr_Huanyingjianfahit01.prefab` | missing_component：`` |
| [eff_chr_huanyingjianfahit01_d.prefab](<../Assets/Resources/宗师之上/表现资源/技能/幻影剑诀/特效/eff_chr_huanyingjianfahit01_d.prefab>) | `Prefabs/Effect/Character/Huanyingjianfa/eff_chr_Huanyingjianfahit01_d.prefab` | missing_component：`` |
| [eff_chr_huanyingjianfashifa.prefab](<../Assets/Resources/宗师之上/表现资源/技能/幻影剑诀/特效/eff_chr_huanyingjianfashifa.prefab>) | `Prefabs/Effect/Character/Huanyingjianfa/eff_chr_Huanyingjianfashifa.prefab` | missing_component：`` |
| [eff_chr_huanyingjianfashifa_d.prefab](<../Assets/Resources/宗师之上/表现资源/技能/幻影剑诀/特效/eff_chr_huanyingjianfashifa_d.prefab>) | `Prefabs/Effect/Character/Huanyingjianfa/eff_chr_Huanyingjianfashifa_d.prefab` | missing_component：`` |
| [eff_chr_huanyingjianfatrail.prefab](<../Assets/Resources/宗师之上/表现资源/技能/幻影剑诀/特效/eff_chr_huanyingjianfatrail.prefab>) | `Prefabs/Effect/Character/Huanyingjianfa/eff_chr_Huanyingjianfatrail.prefab` | missing_component：`` |
| [eff_chr_huanyingjianfatrail_d.prefab](<../Assets/Resources/宗师之上/表现资源/技能/幻影剑诀/特效/eff_chr_huanyingjianfatrail_d.prefab>) | `Prefabs/Effect/Character/Huanyingjianfa/eff_chr_Huanyingjianfatrail_d.prefab` | missing_component：`` |
| [Liedishenquan_trail01.prefab](<../Assets/Resources/宗师之上/表现资源/技能/裂地神拳/特效/Liedishenquan_trail01.prefab>) | `Prefabs/Effect/Character/Liedishenquan/Liedishenquan_trail01.prefab` | missing_component：`` |
| [eff_cha_JianPugong_Weapon.prefab](<../Assets/Resources/宗师之上/表现资源/特效/eff_cha_JianPugong_Weapon.prefab>) | `Prefabs/Effect/Character/PuGongJian/eff_cha_JianPugong_Weapon.prefab` | missing_component：`` |
| [vfx_wuxiangjiezhi_trail.prefab](<../Assets/Resources/宗师之上/表现资源/技能/无相劫指/特效/vfx_wuxiangjiezhi_trail.prefab>) | `Prefabs/Effect/Character/Wuxiangjiezhi/vfx_wuxiangjiezhi_trail.prefab` | missing_component：`` |

### 已检查但不能当成视觉错误计数

- 比对约 75.9 万个原标量字段，记录 108 处普通标量差异，主要是排序索引、名称大小写等。具体字段见逐项 JSON。
- 710 处编辑器元数据变化、55,878 处原空数组被编辑器补入默认曲线，已单独分组；不将这些数量视为渲染错误。
- 原数字形态节点名（例如 `05`）按字符串核对，未因通用 YAML 解析器把它改为数字而制造假差异。

### 尚未核实

- 681 条外部引用尚未逐项证明目标对象与原包身份相同。
- 3 个嵌套预制体的 canonical GUID 身份尚未证实。
- 材质原通道与关键字列入报告，但 WhiteFog 的修改版 Shader 不因此认定等同原程序。

处理方式：本批源预制体以正式对象身份重建，原非零引用、层级、粒子参数、控制器和 Shader 依赖重新连接；不把 WhiteFog 的缺引用或删组件版本直接复制进正常加载路径。

完整证据：[79 个候选的逐项差异、样本、材质通道及未核实边界](<E:/zszs_restore/CombatRestore_1.3.0/Index/skill-art-whitefog-review.json>)；[原资源与 WhiteFog 候选索引](<E:/zszs_restore/CombatRestore_1.3.0/Index/skill-art-inventory.json>)。

### 79 个候选索引

| WhiteFog 文件 | 引用变零 | 缺组件 | 缺节点 | 普通标量差异 | 外部身份未核实 |
|---|---:|---:|---:|---:|---:|
| [特效/vfx_cha_buff_huixin.prefab](<../Assets/Resources/宗师之上/表现资源/特效/vfx_cha_buff_huixin.prefab>) | 1 | 0 | 0 | 4 | 6 |
| [特效/vfx_cha_buff_zhongdu.prefab](<../Assets/Resources/宗师之上/表现资源/特效/vfx_cha_buff_zhongdu.prefab>) | 0 | 0 | 0 | 0 | 3 |
| [特效/vfx_cha_buff_zhuoshao_lod2.prefab](<../Assets/Resources/宗师之上/表现资源/特效/vfx_cha_buff_zhuoshao_lod2.prefab>) | 0 | 0 | 2 | 0 | 1 |
| [技能/碧落黄泉手/特效/vfx_biluohuangquanshou_hit01.prefab](<../Assets/Resources/宗师之上/表现资源/技能/碧落黄泉手/特效/vfx_biluohuangquanshou_hit01.prefab>) | 0 | 0 | 0 | 0 | 22 |
| [技能/碧落黄泉手/特效/vfx_biluohuangquanshou_hit01_d.prefab](<../Assets/Resources/宗师之上/表现资源/技能/碧落黄泉手/特效/vfx_biluohuangquanshou_hit01_d.prefab>) | 0 | 0 | 0 | 0 | 22 |
| [技能/碧落黄泉手/特效/vfx_biluohuangquanshou_hit02.prefab](<../Assets/Resources/宗师之上/表现资源/技能/碧落黄泉手/特效/vfx_biluohuangquanshou_hit02.prefab>) | 0 | 0 | 0 | 0 | 4 |
| [技能/碧落黄泉手/特效/vfx_biluohuangquanshou_hit02_d.prefab](<../Assets/Resources/宗师之上/表现资源/技能/碧落黄泉手/特效/vfx_biluohuangquanshou_hit02_d.prefab>) | 0 | 0 | 0 | 0 | 4 |
| [技能/碧落黄泉手/特效/vfx_biluohuangquanshou_shifa01.prefab](<../Assets/Resources/宗师之上/表现资源/技能/碧落黄泉手/特效/vfx_biluohuangquanshou_shifa01.prefab>) | 0 | 0 | 0 | 0 | 9 |
| [技能/碧落黄泉手/特效/vfx_biluohuangquanshou_shifa01_d.prefab](<../Assets/Resources/宗师之上/表现资源/技能/碧落黄泉手/特效/vfx_biluohuangquanshou_shifa01_d.prefab>) | 0 | 0 | 0 | 0 | 9 |
| [技能/碧落黄泉手/特效/vfx_biluohuangquanshou_shifa02.prefab](<../Assets/Resources/宗师之上/表现资源/技能/碧落黄泉手/特效/vfx_biluohuangquanshou_shifa02.prefab>) | 0 | 0 | 0 | 0 | 4 |
| [技能/碧落黄泉手/特效/vfx_biluohuangquanshou_shifa02_d.prefab](<../Assets/Resources/宗师之上/表现资源/技能/碧落黄泉手/特效/vfx_biluohuangquanshou_shifa02_d.prefab>) | 0 | 0 | 0 | 0 | 4 |
| [技能/碧落黄泉手/特效/vfx_biluohuangquanshou_trail01.prefab](<../Assets/Resources/宗师之上/表现资源/技能/碧落黄泉手/特效/vfx_biluohuangquanshou_trail01.prefab>) | 0 | 0 | 0 | 0 | 3 |
| [技能/碧落黄泉手/特效/vfx_biluohuangquanshou_trail01_d.prefab](<../Assets/Resources/宗师之上/表现资源/技能/碧落黄泉手/特效/vfx_biluohuangquanshou_trail01_d.prefab>) | 0 | 0 | 0 | 0 | 3 |
| [技能/碧落黄泉手/特效/vfx_biluohuangquanshou_trail02.prefab](<../Assets/Resources/宗师之上/表现资源/技能/碧落黄泉手/特效/vfx_biluohuangquanshou_trail02.prefab>) | 0 | 0 | 0 | 0 | 15 |
| [技能/碧落黄泉手/特效/vfx_biluohuangquanshou_trail02_d.prefab](<../Assets/Resources/宗师之上/表现资源/技能/碧落黄泉手/特效/vfx_biluohuangquanshou_trail02_d.prefab>) | 0 | 0 | 0 | 0 | 15 |
| [技能/沧浪剑法/特效/eff_chr_canglangjianfahit.prefab](<../Assets/Resources/宗师之上/表现资源/技能/沧浪剑法/特效/eff_chr_canglangjianfahit.prefab>) | 0 | 1 | 0 | 4 | 7 |
| [技能/沧浪剑法/特效/eff_chr_canglangjianfahit_d.prefab](<../Assets/Resources/宗师之上/表现资源/技能/沧浪剑法/特效/eff_chr_canglangjianfahit_d.prefab>) | 0 | 1 | 0 | 4 | 7 |
| [技能/沧浪剑法/特效/eff_chr_canglangjianfashifa.prefab](<../Assets/Resources/宗师之上/表现资源/技能/沧浪剑法/特效/eff_chr_canglangjianfashifa.prefab>) | 0 | 1 | 0 | 7 | 14 |
| [技能/沧浪剑法/特效/eff_chr_canglangjianfashifa_d.prefab](<../Assets/Resources/宗师之上/表现资源/技能/沧浪剑法/特效/eff_chr_canglangjianfashifa_d.prefab>) | 0 | 1 | 0 | 7 | 14 |
| [技能/沧浪剑法/特效/eff_chr_canglangjianfatrail.prefab](<../Assets/Resources/宗师之上/表现资源/技能/沧浪剑法/特效/eff_chr_canglangjianfatrail.prefab>) | 0 | 1 | 0 | 0 | 13 |
| [技能/沧浪剑法/特效/eff_chr_canglangjianfatrail_d.prefab](<../Assets/Resources/宗师之上/表现资源/技能/沧浪剑法/特效/eff_chr_canglangjianfatrail_d.prefab>) | 0 | 1 | 0 | 0 | 13 |
| [技能/达摩渡世拳/特效/vfx_cha_damodushiquan_hit.prefab](<../Assets/Resources/宗师之上/表现资源/技能/达摩渡世拳/特效/vfx_cha_damodushiquan_hit.prefab>) | 0 | 0 | 0 | 0 | 7 |
| [技能/达摩渡世拳/特效/vfx_cha_damodushiquan_shifa01.prefab](<../Assets/Resources/宗师之上/表现资源/技能/达摩渡世拳/特效/vfx_cha_damodushiquan_shifa01.prefab>) | 0 | 0 | 0 | 0 | 14 |
| [技能/达摩渡世拳/特效/vfx_cha_damodushiquan_trail01.prefab](<../Assets/Resources/宗师之上/表现资源/技能/达摩渡世拳/特效/vfx_cha_damodushiquan_trail01.prefab>) | 0 | 0 | 0 | 0 | 12 |
| [技能/达摩渡世拳/特效/vfx_cha_damodushiquan_trail02.prefab](<../Assets/Resources/宗师之上/表现资源/技能/达摩渡世拳/特效/vfx_cha_damodushiquan_trail02.prefab>) | 0 | 0 | 0 | 0 | 6 |
| [技能/青冥九针/特效/Effect_empty.prefab](<../Assets/Resources/宗师之上/表现资源/技能/青冥九针/特效/Effect_empty.prefab>) | 0 | 1 | 0 | 0 | 0 |
| [技能/幻影剑诀/特效/eff_chr_huanyingjianfahit01.prefab](<../Assets/Resources/宗师之上/表现资源/技能/幻影剑诀/特效/eff_chr_huanyingjianfahit01.prefab>) | 0 | 1 | 0 | 5 | 4 |
| [技能/幻影剑诀/特效/eff_chr_huanyingjianfahit01_d.prefab](<../Assets/Resources/宗师之上/表现资源/技能/幻影剑诀/特效/eff_chr_huanyingjianfahit01_d.prefab>) | 0 | 1 | 0 | 5 | 4 |
| [技能/幻影剑诀/特效/eff_chr_huanyingjianfashifa.prefab](<../Assets/Resources/宗师之上/表现资源/技能/幻影剑诀/特效/eff_chr_huanyingjianfashifa.prefab>) | 0 | 1 | 0 | 1 | 6 |
| [技能/幻影剑诀/特效/eff_chr_huanyingjianfashifa_d.prefab](<../Assets/Resources/宗师之上/表现资源/技能/幻影剑诀/特效/eff_chr_huanyingjianfashifa_d.prefab>) | 0 | 1 | 0 | 1 | 6 |
| [技能/幻影剑诀/特效/eff_chr_huanyingjianfatrail.prefab](<../Assets/Resources/宗师之上/表现资源/技能/幻影剑诀/特效/eff_chr_huanyingjianfatrail.prefab>) | 3 | 1 | 0 | 2 | 4 |
| [技能/幻影剑诀/特效/eff_chr_huanyingjianfatrail_d.prefab](<../Assets/Resources/宗师之上/表现资源/技能/幻影剑诀/特效/eff_chr_huanyingjianfatrail_d.prefab>) | 2 | 1 | 0 | 2 | 5 |
| [技能/九宫八卦掌/特效/Jiugongbaguazhang_hit.prefab](<../Assets/Resources/宗师之上/表现资源/技能/九宫八卦掌/特效/Jiugongbaguazhang_hit.prefab>) | 1 | 0 | 0 | 0 | 8 |
| [技能/九宫八卦掌/特效/Jiugongbaguazhang_hit_d.prefab](<../Assets/Resources/宗师之上/表现资源/技能/九宫八卦掌/特效/Jiugongbaguazhang_hit_d.prefab>) | 1 | 0 | 0 | 0 | 8 |
| [技能/九宫八卦掌/特效/Jiugongbaguazhang_shifa.prefab](<../Assets/Resources/宗师之上/表现资源/技能/九宫八卦掌/特效/Jiugongbaguazhang_shifa.prefab>) | 0 | 0 | 0 | 0 | 12 |
| [技能/九宫八卦掌/特效/Jiugongbaguazhang_shifa_d.prefab](<../Assets/Resources/宗师之上/表现资源/技能/九宫八卦掌/特效/Jiugongbaguazhang_shifa_d.prefab>) | 0 | 0 | 0 | 0 | 12 |
| [技能/九宫八卦掌/特效/Jiugongbaguazhang_trail.prefab](<../Assets/Resources/宗师之上/表现资源/技能/九宫八卦掌/特效/Jiugongbaguazhang_trail.prefab>) | 0 | 0 | 0 | 0 | 14 |
| [技能/九宫八卦掌/特效/Jiugongbaguazhang_trail_d.prefab](<../Assets/Resources/宗师之上/表现资源/技能/九宫八卦掌/特效/Jiugongbaguazhang_trail_d.prefab>) | 0 | 0 | 0 | 0 | 14 |
| [技能/裂地神拳/特效/Liedishenquan_hit.prefab](<../Assets/Resources/宗师之上/表现资源/技能/裂地神拳/特效/Liedishenquan_hit.prefab>) | 0 | 0 | 0 | 0 | 13 |
| [技能/裂地神拳/特效/Liedishenquan_hit_d.prefab](<../Assets/Resources/宗师之上/表现资源/技能/裂地神拳/特效/Liedishenquan_hit_d.prefab>) | 0 | 0 | 0 | 0 | 13 |
| [技能/裂地神拳/特效/Liedishenquan_shifa01.prefab](<../Assets/Resources/宗师之上/表现资源/技能/裂地神拳/特效/Liedishenquan_shifa01.prefab>) | 0 | 0 | 0 | 0 | 11 |
| [技能/裂地神拳/特效/Liedishenquan_shifa02.prefab](<../Assets/Resources/宗师之上/表现资源/技能/裂地神拳/特效/Liedishenquan_shifa02.prefab>) | 0 | 0 | 0 | 2 | 3 |
| [技能/裂地神拳/特效/Liedishenquan_trail.prefab](<../Assets/Resources/宗师之上/表现资源/技能/裂地神拳/特效/Liedishenquan_trail.prefab>) | 0 | 0 | 0 | 4 | 7 |
| [技能/裂地神拳/特效/Liedishenquan_trail01.prefab](<../Assets/Resources/宗师之上/表现资源/技能/裂地神拳/特效/Liedishenquan_trail01.prefab>) | 0 | 1 | 0 | 0 | 0 |
| [技能/裂地神拳/特效/Liedishenquan_trail_d.prefab](<../Assets/Resources/宗师之上/表现资源/技能/裂地神拳/特效/Liedishenquan_trail_d.prefab>) | 0 | 0 | 0 | 4 | 7 |
| [技能/流风回雪扇/特效/vfx_liufenghuixueshan_hit.prefab](<../Assets/Resources/宗师之上/表现资源/技能/流风回雪扇/特效/vfx_liufenghuixueshan_hit.prefab>) | 0 | 0 | 0 | 0 | 7 |
| [技能/流风回雪扇/特效/vfx_liufenghuixueshan_shifa01.prefab](<../Assets/Resources/宗师之上/表现资源/技能/流风回雪扇/特效/vfx_liufenghuixueshan_shifa01.prefab>) | 0 | 0 | 0 | 0 | 11 |
| [技能/流风回雪扇/特效/vfx_liufenghuixueshan_shifa02.prefab](<../Assets/Resources/宗师之上/表现资源/技能/流风回雪扇/特效/vfx_liufenghuixueshan_shifa02.prefab>) | 1 | 0 | 0 | 0 | 5 |
| [技能/流风回雪扇/特效/vfx_liufenghuixueshan_trail01.prefab](<../Assets/Resources/宗师之上/表现资源/技能/流风回雪扇/特效/vfx_liufenghuixueshan_trail01.prefab>) | 0 | 0 | 0 | 0 | 4 |
| [技能/流风回雪扇/特效/vfx_liufenghuixueshan_trail02.prefab](<../Assets/Resources/宗师之上/表现资源/技能/流风回雪扇/特效/vfx_liufenghuixueshan_trail02.prefab>) | 0 | 0 | 0 | 0 | 12 |
| [技能/南明离火棍/特效/eff_cha_nanminglihuo_hit.prefab](<../Assets/Resources/宗师之上/表现资源/技能/南明离火棍/特效/eff_cha_nanminglihuo_hit.prefab>) | 0 | 0 | 0 | 3 | 5 |
| [技能/南明离火棍/特效/eff_cha_nanminglihuo_shifa.prefab](<../Assets/Resources/宗师之上/表现资源/技能/南明离火棍/特效/eff_cha_nanminglihuo_shifa.prefab>) | 0 | 0 | 0 | 1 | 11 |
| [技能/南明离火棍/特效/eff_cha_nanminglihuo_shifa02.prefab](<../Assets/Resources/宗师之上/表现资源/技能/南明离火棍/特效/eff_cha_nanminglihuo_shifa02.prefab>) | 0 | 0 | 0 | 4 | 10 |
| [技能/南明离火棍/特效/eff_cha_nanminglihuo_trail01.prefab](<../Assets/Resources/宗师之上/表现资源/技能/南明离火棍/特效/eff_cha_nanminglihuo_trail01.prefab>) | 0 | 0 | 0 | 0 | 7 |
| [技能/南明离火棍/特效/eff_cha_nanminglihuo_trail02.prefab](<../Assets/Resources/宗师之上/表现资源/技能/南明离火棍/特效/eff_cha_nanminglihuo_trail02.prefab>) | 0 | 0 | 0 | 0 | 7 |
| [特效/eff_cha_JianPugong_Weapon.prefab](<../Assets/Resources/宗师之上/表现资源/特效/eff_cha_JianPugong_Weapon.prefab>) | 0 | 1 | 0 | 0 | 2 |
| [技能/青冥九针/特效/eff_chr_qingmingjiuzhen_hit.prefab](<../Assets/Resources/宗师之上/表现资源/技能/青冥九针/特效/eff_chr_qingmingjiuzhen_hit.prefab>) | 0 | 0 | 0 | 0 | 6 |
| [技能/青冥九针/特效/eff_chr_qingmingjiuzhen_shifa.prefab](<../Assets/Resources/宗师之上/表现资源/技能/青冥九针/特效/eff_chr_qingmingjiuzhen_shifa.prefab>) | 0 | 0 | 0 | 2 | 24 |
| [技能/青冥九针/特效/eff_chr_qingmingjiuzhen_trail.prefab](<../Assets/Resources/宗师之上/表现资源/技能/青冥九针/特效/eff_chr_qingmingjiuzhen_trail.prefab>) | 0 | 0 | 0 | 0 | 7 |
| [技能/天罡北斗阵/特效/Tiangangbeidouzhen_hit.prefab](<../Assets/Resources/宗师之上/表现资源/技能/天罡北斗阵/特效/Tiangangbeidouzhen_hit.prefab>) | 1 | 0 | 0 | 0 | 11 |
| [技能/天罡北斗阵/特效/Tiangangbeidouzhen_hit_d.prefab](<../Assets/Resources/宗师之上/表现资源/技能/天罡北斗阵/特效/Tiangangbeidouzhen_hit_d.prefab>) | 1 | 0 | 0 | 0 | 11 |
| [技能/天罡北斗阵/特效/Tiangangbeidouzhen_shifa.prefab](<../Assets/Resources/宗师之上/表现资源/技能/天罡北斗阵/特效/Tiangangbeidouzhen_shifa.prefab>) | 0 | 0 | 0 | 0 | 5 |
| [技能/无相劫指/特效/vfx_wuxiangjiezhi_hit.prefab](<../Assets/Resources/宗师之上/表现资源/技能/无相劫指/特效/vfx_wuxiangjiezhi_hit.prefab>) | 0 | 0 | 0 | 0 | 13 |
| [技能/无相劫指/特效/vfx_wuxiangjiezhi_shifa.prefab](<../Assets/Resources/宗师之上/表现资源/技能/无相劫指/特效/vfx_wuxiangjiezhi_shifa.prefab>) | 0 | 0 | 0 | 1 | 24 |
| [技能/无相劫指/特效/vfx_wuxiangjiezhi_trail.prefab](<../Assets/Resources/宗师之上/表现资源/技能/无相劫指/特效/vfx_wuxiangjiezhi_trail.prefab>) | 0 | 1 | 0 | 0 | 3 |
| [技能/一阳指/特效/eff_cha_yiyangzhi_hit.prefab](<../Assets/Resources/宗师之上/表现资源/技能/一阳指/特效/eff_cha_yiyangzhi_hit.prefab>) | 0 | 0 | 0 | 4 | 7 |
| [技能/一阳指/特效/eff_cha_yiyangzhi_shifa.prefab](<../Assets/Resources/宗师之上/表现资源/技能/一阳指/特效/eff_cha_yiyangzhi_shifa.prefab>) | 0 | 0 | 0 | 1 | 11 |
| [技能/一阳指/特效/eff_cha_yiyangzhitrail.prefab](<../Assets/Resources/宗师之上/表现资源/技能/一阳指/特效/eff_cha_yiyangzhitrail.prefab>) | 0 | 0 | 0 | 0 | 6 |
| [技能/震天铁掌/特效/Zhentiantiezhang_hit.prefab](<../Assets/Resources/宗师之上/表现资源/技能/震天铁掌/特效/Zhentiantiezhang_hit.prefab>) | 0 | 0 | 0 | 7 | 9 |
| [技能/震天铁掌/特效/Zhentiantiezhang_hit_d.prefab](<../Assets/Resources/宗师之上/表现资源/技能/震天铁掌/特效/Zhentiantiezhang_hit_d.prefab>) | 0 | 0 | 0 | 7 | 9 |
| [技能/震天铁掌/特效/Zhentiantiezhang_shifa_L.prefab](<../Assets/Resources/宗师之上/表现资源/技能/震天铁掌/特效/Zhentiantiezhang_shifa_L.prefab>) | 0 | 0 | 0 | 4 | 6 |
| [技能/震天铁掌/特效/Zhentiantiezhang_trail.prefab](<../Assets/Resources/宗师之上/表现资源/技能/震天铁掌/特效/Zhentiantiezhang_trail.prefab>) | 0 | 0 | 0 | 0 | 10 |
| [技能/震天铁掌/特效/Zhentiantiezhang_trail_d.prefab](<../Assets/Resources/宗师之上/表现资源/技能/震天铁掌/特效/Zhentiantiezhang_trail_d.prefab>) | 0 | 0 | 0 | 0 | 10 |
| [技能/醉梦罗汉拳/特效/eff_chr_Zuiquanhit01.prefab](<../Assets/Resources/宗师之上/表现资源/技能/醉梦罗汉拳/特效/eff_chr_Zuiquanhit01.prefab>) | 0 | 0 | 0 | 7 | 11 |
| [技能/醉梦罗汉拳/特效/eff_chr_Zuiquanhit02.prefab](<../Assets/Resources/宗师之上/表现资源/技能/醉梦罗汉拳/特效/eff_chr_Zuiquanhit02.prefab>) | 1 | 0 | 0 | 10 | 19 |
| [技能/醉梦罗汉拳/特效/eff_chr_Zuiquanshifa01.prefab](<../Assets/Resources/宗师之上/表现资源/技能/醉梦罗汉拳/特效/eff_chr_Zuiquanshifa01.prefab>) | 0 | 0 | 0 | 3 | 6 |
| [技能/醉梦罗汉拳/特效/eff_chr_Zuiquanshifa02.prefab](<../Assets/Resources/宗师之上/表现资源/技能/醉梦罗汉拳/特效/eff_chr_Zuiquanshifa02.prefab>) | 0 | 0 | 0 | 0 | 2 |
| [技能/醉梦罗汉拳/特效/eff_chr_Zuiquantrail.prefab](<../Assets/Resources/宗师之上/表现资源/技能/醉梦罗汉拳/特效/eff_chr_Zuiquantrail.prefab>) | 0 | 0 | 0 | 2 | 5 |
| [特效/vfx_gvg_common_trail.prefab](<../Assets/Resources/宗师之上/表现资源/特效/vfx_gvg_common_trail.prefab>) | 0 | 0 | 0 | 0 | 3 |

## 验收状态

本文件记录资源差异和处理依据，不表示这 33 个技能全部还原完成。Unity 源加载、实际技能释放画面和原玩家流程分别记录；未确认的动画路径、原包缺失程序和未触发分支继续保留为缺项。
