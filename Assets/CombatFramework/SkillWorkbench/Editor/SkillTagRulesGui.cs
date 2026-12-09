using System;
using System.Collections.Generic;
using Taco.Gameplay;
using UnityEditor;
using UnityEngine;

namespace SoftKitty
{
    internal static class SkillTagRulesGui
    {
        private static readonly HashSet<int> expandedKeys = new HashSet<int>();

        internal const string OverviewHelp =
            "【统一 Tag 规则总览（对齐 GAS / Ability 原始标签体系）】\n\n" +
            "所有标签均从本工程共享标签库（GameplayTagData）选取，支持「A.B.C」点分父子层级匹配，在运行时严格分为两个互不污染的域：\n\n" +
            "1. 角色身上的状态标签域（Entity.Tags）：\n" +
            "   • 由「角色出生固有标签 / SetUnitTag 显式标签」+ 各模块激活期临时赋予的「ActiveTags（按引用计数叠加）」共同组成。\n" +
            "   • 供「启动必须标签 RequiredTags」和「角色禁止/免疫标签 BlockedByTags」在启动前只读检查。\n" +
            "   • 底盘保护：临时标签结束回收时按引用计数 -1，绝不会误删角色 0 号阵营槽（friendly/hostile）或出生固有标签。\n\n" +
            "2. 招式/状态自身的运行租约域（不写入 Entity.Tags）：\n" +
            "   • 「自身标签 AbilityTags」贴在招式/被动/Buff/受击自己身上，回答“我是哪类招式/状态”。\n" +
            "   • 供其他运行项的「激活期封锁标签 BlockAbilitiesWithTag」拦截启动，或供新启动项的「启动时取消标签 CancelAbilitiesWithTag」瞬间打断/移除。\n\n" +
            "执行顺序：先查 RequiredTags / BlockedByTags / BlockAbilitiesWithTag → 再查模块自身条件 → 确认启动瞬间执行 CancelAbilitiesWithTag → 挂入激活租约并赋予 ActiveTags（启动失败绝无副作用）。";

        internal const string AbilityTagsHelp =
            "【自身标签 AbilityTags —— 贴在本项自己身上的分类身份证】\n\n" +
            "• 归属位置：挂在本主动技能 / 被动 / Buff / 受击实例自己名下，【不会】写进角色的 Entity.Tags。\n" +
            "• 谁会匹配它：\n" +
            "  1) 角色身上其他正在运行项的「激活期封锁标签 (BlockAbilitiesWithTag)」；\n" +
            "  2) 新启动项的「启动时取消标签 (CancelAbilitiesWithTag)」。\n" +
            "• 父子层级规则：子标签会自动命中父标签规则。\n" +
            "  例如：本技能配了 Ability.Skill.Dash，当角色身上的沉默/定身状态封锁 Ability.Skill 时，本技能会被自动封锁。\n" +
            "• 配表示例：\n" +
            "  普攻 → Ability.Attack.Normal\n" +
            "  突进技 → Ability.Skill.Dash\n" +
            "  控制 Buff → Buff.Control.Stun\n" +
            "  轻受击 → Reaction.Hit.Light";

        internal const string RequiredTagsHelp =
            "【启动必须标签 RequiredTags —— 检查角色当前必须持有的 Unit Tags】\n\n" +
            "• 检查对象：只读检查目标角色当前的 Entity.Tags（包含角色天生固有标签、节点图 SetUnitTag 标签、以及当前生效的 ActiveTags）。\n" +
            "  （主动技能查施法者，被动查持有者，Buff 查承受目标，受击图查受击者。）\n" +
            "• 判定规则：列表中配置的【每一项】标签都必须满足才允许启动或挂载；缺少任意一项则直接跳过（主动技能不会扣冷却）。\n" +
            "• 父子层级规则：角色持有【子标签】可满足此处的【父标签】要求。\n" +
            "  例如：此处要求 Weapon.Sword，角色身上持有 Weapon.Sword 或 Weapon.Sword.Heavy 均视为满足。\n" +
            "• 配表示例：需要角色处于「持剑姿态 State.Stance.Sword」或目标处于「灼烧状态 State.Debuff.Burn」才可触发。";

        internal const string BlockedByTagsHelp =
            "【角色禁止/免疫标签 BlockedByTags —— 检查角色身上不能持有的 Unit Tags】\n\n" +
            "• 检查对象：与 RequiredTags 成对（一正一反），只读检查目标角色当前的 Entity.Tags（固有标签 + ActiveTags）。\n" +
            "• 判定规则：角色当前只要持有列表中的【任意一项】标签（或其子标签），本项立即禁止启动或免疫挂载。\n" +
            "• 父子层级规则：禁止父标签会自动禁止其所有子标签。\n" +
            "  例如：此处配 State.Immune.Control，角色持有 State.Immune.Control 或 State.Immune.Control.Stun 时均会免疫本项。\n\n" +
            "★ 与「激活期封锁标签 BlockAbilitiesWithTag」的核心区别：\n" +
            "  • BlockedByTags 配在【准备启动的新招式/新 Buff 自己身上】，查的是【角色身上的 Entity.Tags】——特别适合识别没有运行实例的角色天生静态标签（如 Boss 天生带 Unit.Boss 标签免疫浮空受击/击退 Buff，或霸体状态标签 State.SuperArmor）。\n" +
            "  • BlockAbilitiesWithTag 配在【已经在运行的旧招式/旧 Buff 身上】，查的是新招式的【AbilityTags】（如沉默 Buff 主动封锁所有法术技能 Ability.Spell）。";

        internal const string BlockAbilitiesHelp =
            "【激活期封锁标签 BlockAbilitiesWithTag —— 运行期间主动封锁其他招式/状态】\n\n" +
            "• 配置在谁身上：配置在当前正在运行的技能 / 被动运行实例 / Buff / 受击上。\n" +
            "• 检查对象：检查后续尝试在该角色身上启动或挂载的新项的【自身标签 (AbilityTags)】（不是查角色的 Entity.Tags）。\n" +
            "• 存续与叠加：仅在本项处于激活/存续期间生效；多个并发实例同时封锁同一标签时按活跃租约叠加，全部结束后才解除封锁。\n" +
            "• 父子层级规则：封锁父标签会自动拦住其所有子标签。\n" +
            "  例如：「沉默 Buff」在此处配 Ability.Spell，则 Buff 存续期间所有 AbilityTags 为 Ability.Spell.Fire、Ability.Spell.Heal 的技能均无法释放（且不扣冷却）。\n\n" +
            "★ 与「角色禁止/免疫标签 BlockedByTags」的区别：\n" +
            "  BlockAbilitiesWithTag 是“运行中的老实例主动封锁带某 AbilityTags 的新实例”；BlockedByTags 是“新实例启动前看一眼角色 Entity.Tags 里有没有忌讳标签”。";

        internal const string CancelAbilitiesHelp =
            "【启动时取消标签 CancelAbilitiesWithTag —— 启动瞬间打断/移除匹配的运行项】\n\n" +
            "• 触发时机：仅当本项通过了全部前置条件（RequiredTags / BlockedByTags / BlockAbilitiesWithTag 及模块自身条件）、【真正确认启动或挂载的那一瞬间】执行一次。若启动失败，绝不会误取消任何运行项。\n" +
            "• 匹配规则：扫描该角色当前【所有】正在运行的活跃租约，凡是对方「自身标签 (AbilityTags)」等于此处标签或是其子标签的实例，【全部取消】（不会只取消第一个）。\n" +
            "• 各模块被取消时的行为：\n" +
            "  1) 命中运行中的主动技能 → 打断当前施法并立即回收其 ActiveTags 与封锁租约；\n" +
            "  2) 命中运行中的受击图 → 终止该受击运行并回收租约；\n" +
            "  3) 命中运行中的被动触发实例 → 取消该次被动宿主运行（不会卸载被动装备本身）；\n" +
            "  4) 命中生效中的 Buff → 完整移除该 Buff（清空层数、移除属性修饰器并回收 ActiveTags）。\n" +
            "• 配表示例：闪避技配 CancelAbilitiesWithTag = [Ability.Attack.Normal] 可取消普攻后摇；净化 Buff 配 [Buff.Debuff] 可在挂载瞬间清除同类负面状态。";

        internal const string ActiveTagsHelp =
            "【激活期赋予标签 ActiveTags —— 激活期间自动挂到角色身上的临时 Unit Tags】\n\n" +
            "• 写入目标：在本项激活/存续期间自动写入目标角色的 Entity.Tags（引用计数 +1），结束、被打断、被取消、到期、驱散或退场时自动回收（引用计数 -1）。\n" +
            "• 引用计数与底盘安全保护：\n" +
            "  1) 多个来源（例如眩晕 Buff + 受击硬直）同时赋予同一个标签时共享引用计数，只有最后一个来源结束时才从 Entity.Tags 移除；\n" +
            "  2) 若角色天生固有标签（含 0 号阵营槽）或 SetUnitTag 节点原本就持有该标签，临时租约结束时【绝不会误删】原有标签；\n" +
            "  3) 计数 0→1 与 1→0 时自动派发被动监听所需的 UnitTag 增删事件。\n" +
            "• 四大模块的存续区间：\n" +
            "  • 主动技能：施法开始 → 施法时间轴与施法角色动作结束（或被打断/取消/手动时长到期，【不等待脱手飞行的投射物】）；\n" +
            "  • 被动技能：本次被动触发开始 → 被动节点图执行完毕或被取消；\n" +
            "  • Buff 状态：Buff 首次挂上角色 → 层数归零/自然到期/被移除（同一 Buff 叠多层共用 1 份租约）；\n" +
            "  • 受击图：进入受击 → 受击结束、被更高优先级受击替换或被取消。";

        internal const string EquippedActiveTagsHelp =
            "【装备期常驻赋予标签 EquippedActiveTags —— 被动装备期间全程持有的 Unit Tags】\n\n" +
            "• 存续区间：当该被动技能装备到角色身上并进入战斗（Equip / Enter）时立即向持有者 Entity.Tags 赋予（引用计数 +1），在被动卸载（Unequip）或角色退场时自动回收（引用计数 -1）。\n" +
            "• 与下方「激活期赋予标签 (ActiveTags)」的区别：\n" +
            "  • EquippedActiveTags：只要装备着这个被动就一直挂在角色身上（例如“装备重甲精通心法后常驻获得 State.Trait.HeavyArmor”）；\n" +
            "  • ActiveTags：只有当被动监听事件被触发、节点图正在执行的那段时间内才临时挂在角色身上。";

        internal const string ActiveCastDurationHelp =
            "【主动技能激活期时长（决定 ActiveTags / BlockAbilitiesWithTag / AbilityTags 维持多久）】\n\n" +
            "• 默认自动推算（与 Timeline / 动作 OnEnd 规则一致）：\n" +
            "  按本技能根入口直连的施法期时间轴与施法角色动作（AnimationClip / 技能状态）结束时刻自动收尾，【不会等待已脱手飞行的投射物】。\n" +
            "• 手动指定时长：勾选后按固定秒数维持本技能的激活租约（若中途施法被打断或被其他项 CancelAbilitiesWithTag 取消，仍会立即提前结束回收）。";

        internal static void DrawActiveSkill(GraphObject skill, System.Action<System.Action> change)
        {
            if (!skill) return;
            skill.tagRules ??= new SkillTagRuleSet();
            int key = skill.GetInstanceID() ^ 0x11A5;
            int total = CountAll(skill.tagRules);
            if (!DrawSectionFoldout(key, "技能标签规则（Ability / Require / Block / Cancel / Active Tags）", total))
                return;

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                DrawRuleSetCore(skill.tagRules, change, subjectLabel: "施法者");
                if (skill.tagRules.RequiresActiveLease || skill.overrideActiveDuration)
                {
                    EditorGUILayout.Space(4);
                    bool manual = SkillFieldHelp.Toggle("手动指定施法标签持续时长", skill.overrideActiveDuration, ActiveCastDurationHelp);
                    if (manual != skill.overrideActiveDuration)
                        change(() => skill.overrideActiveDuration = manual);
                    if (skill.overrideActiveDuration)
                    {
                        float next = Mathf.Max(0f, SkillFieldHelp.DelayedFloatField("手动施法标签时长（秒）", skill.manualActiveDuration, ActiveCastDurationHelp));
                        if (!Mathf.Approximately(next, skill.manualActiveDuration))
                            change(() => skill.manualActiveDuration = next);
                    }
                    else
                    {
                        float autoSeconds = skill.ComputeAutoCastDuration();
                        using (new SkillFieldHelp.Row("自动推算激活时长", ActiveCastDurationHelp))
                            EditorGUILayout.LabelField("自动推算激活时长",
                                $"{autoSeconds:0.###} 秒（随施法动作/时间轴收招结束，不等待脱手投射物）");
                    }
                }
            }
        }

        internal static void DrawPassiveSkill(PassiveSkillGraph passive, System.Action<System.Action> change)
        {
            if (!passive || passive.entry == null) return;
            passive.tagRules ??= new SkillTagRuleSet();
            passive.entry.equippedActiveTags ??= new List<string>();
            int key = passive.GetInstanceID() ^ 0x22B6;
            int total = CountAll(passive.tagRules) + CountList(passive.entry.equippedActiveTags);
            if (!DrawSectionFoldout(key, "被动标签规则（装备常驻 / Require / Block / Cancel / Active Tags）", total))
                return;

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                DrawTagList(
                    "装备期常驻赋予标签 (EquippedActiveTags)",
                    "被动装备在场期间全程写入持有者 Entity.Tags，卸载或退场时按引用计数回收",
                    EquippedActiveTagsHelp,
                    passive.entry.equippedActiveTags,
                    change);
                EditorGUILayout.Space(4);
                DrawRuleSetCore(passive.tagRules, change, subjectLabel: "被动持有者");
            }
        }

        internal static void DrawBuff(OverTimeEffectObject db, OverTimeEffect effect, System.Action<System.Action> change)
        {
            if (!db || effect == null) return;
            effect.tagRules ??= new SkillTagRuleSet();
            int key = (db.GetInstanceID() * 397) ^ (effect.uid != null ? effect.uid.GetHashCode() : 0) ^ 0x33C7;
            int total = CountAll(effect.tagRules);
            if (!DrawSectionFoldout(key, "状态战斗标签规则（Ability / Require / Block / Cancel / Active Tags）", total))
                return;

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField("注：上方「状态分类标签」仅用于状态库文本分类/驱散检索；下方规则接入共享 Unit Tag 库参与准入、免疫、封锁、取消与 ActiveTags 引用计数。", EditorStyles.wordWrappedMiniLabel);
                EditorGUILayout.Space(2);
                DrawRuleSetCore(effect.tagRules, change, subjectLabel: "承受该 Buff 的角色");
            }
        }

        internal static void DrawHitReaction(HitReactionGraph reaction, System.Action<System.Action> change)
        {
            if (!reaction || reaction.entry == null) return;
            reaction.tagRules ??= new SkillTagRuleSet();
            string legacyRaw = reaction.entry.scopedReactionTag;
            bool hasLegacy = !string.IsNullOrWhiteSpace(legacyRaw);
            int key = reaction.GetInstanceID() ^ 0x44D8;
            int total = CountAll(reaction.tagRules) + (hasLegacy && !ContainsLegacyInActive(reaction.tagRules.activeTags, legacyRaw) ? 1 : 0);
            if (!DrawSectionFoldout(key, "受击标签规则（Ability / Require / Block / Cancel / Active Tags）", total))
                return;

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                if (hasLegacy)
                {
                    var library = GameplayTagData.Shared;
                    var resolved = SkillTagRuntime.ResolveDefinition(library, legacyRaw);
                    string display = resolved != null ? resolved.Name : legacyRaw;
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        EditorGUILayout.HelpBox(
                            resolved != null
                                ? $"兼容旧版「受击期间标签」：{display}（运行时已自动按 ActiveTags 引用计数生效，点右侧可并入下方列表）"
                                : $"旧版「受击期间标签」在当前标签库中缺失：{legacyRaw}",
                            resolved != null ? MessageType.Info : MessageType.Warning);
                        using (new EditorGUILayout.VerticalScope(GUILayout.Width(84)))
                        {
                            if (resolved != null && GUILayout.Button("并入列表"))
                            {
                                change(() =>
                                {
                                    reaction.tagRules.activeTags ??= new List<string>();
                                    if (!reaction.tagRules.activeTags.Contains(resolved.Guid))
                                        reaction.tagRules.activeTags.Add(resolved.Guid);
                                    reaction.entry.scopedReactionTag = "";
                                });
                            }
                            if (GUILayout.Button("清空旧项"))
                                change(() => reaction.entry.scopedReactionTag = "");
                        }
                    }
                }
                DrawRuleSetCore(reaction.tagRules, change, subjectLabel: "受击者");
            }
        }

        private static bool ContainsLegacyInActive(List<string> activeTags, string legacyRaw)
        {
            if (!SkillTagRuleSet.HasNonEmpty(activeTags) || string.IsNullOrWhiteSpace(legacyRaw)) return false;
            var library = GameplayTagData.Shared;
            var legacyDef = SkillTagRuntime.ResolveDefinition(library, legacyRaw);
            string targetGuid = legacyDef != null ? legacyDef.Guid : legacyRaw.Trim();
            return activeTags.Contains(targetGuid);
        }

        private static bool DrawSectionFoldout(int key, string title, int configuredCount)
        {
            bool defaultOpen = configuredCount > 0;
            bool isOpen = expandedKeys.Contains(key) || defaultOpen && !expandedKeys.Contains(~key);
            string header = configuredCount > 0 ? $"{title}   （已配 {configuredCount} 项）" : title;
            using (new EditorGUILayout.HorizontalScope())
            {
                bool next = EditorGUILayout.Foldout(isOpen, header, true);
                if (next != isOpen)
                {
                    if (next)
                    {
                        expandedKeys.Add(key);
                        expandedKeys.Remove(~key);
                    }
                    else
                    {
                        expandedKeys.Remove(key);
                        expandedKeys.Add(~key);
                    }
                    isOpen = next;
                }
                SkillFieldHelp.Button("统一 Tag 规则总览", OverviewHelp);
            }
            return isOpen;
        }

        private static void DrawRuleSetCore(SkillTagRuleSet rules, System.Action<System.Action> change, string subjectLabel)
        {
            rules.abilityTags ??= new List<string>();
            rules.requiredTags ??= new List<string>();
            rules.blockedByTags ??= new List<string>();
            rules.blockAbilitiesWithTag ??= new List<string>();
            rules.cancelAbilitiesWithTag ??= new List<string>();
            rules.activeTags ??= new List<string>();

            DrawTagList(
                "自身标签 (AbilityTags)",
                "本项自己的分类标识（不写入角色 Entity.Tags），供其他项的 Block / Cancel 匹配",
                AbilityTagsHelp,
                rules.abilityTags,
                change);

            DrawTagList(
                "启动必须标签 (RequiredTags)",
                $"检查{subjectLabel}当前 Entity.Tags：必须全部满足（持有子标签可满足父标签）",
                RequiredTagsHelp,
                rules.requiredTags,
                change);

            DrawTagList(
                "角色禁止/免疫标签 (BlockedByTags)",
                $"检查{subjectLabel}当前 Entity.Tags：持有任一标签（含子标签，支持固有静态标签）则禁止/免疫",
                BlockedByTagsHelp,
                rules.blockedByTags,
                change);

            DrawTagList(
                "激活期封锁标签 (BlockAbilitiesWithTag)",
                $"本项存续期间，主动封锁{subjectLabel}启动其他 AbilityTags 命中此列表（含子标签）的项",
                BlockAbilitiesHelp,
                rules.blockAbilitiesWithTag,
                change);

            DrawTagList(
                "启动时取消标签 (CancelAbilitiesWithTag)",
                $"本项确认启动瞬间，取消{subjectLabel}身上所有正在运行且 AbilityTags 命中此列表的实例",
                CancelAbilitiesHelp,
                rules.cancelAbilitiesWithTag,
                change);

            DrawTagList(
                "激活期赋予标签 (ActiveTags)",
                $"本项存续期间临时写入{subjectLabel} Entity.Tags（按引用计数叠加，绝不误删固有标签）",
                ActiveTagsHelp,
                rules.activeTags,
                change);
        }

        private static void DrawTagList(string title, string subtitle, string helpText, List<string> list,
            System.Action<System.Action> change)
        {
            var library = GameplayTagData.Shared;
            int count = CountList(list);
            using (new EditorGUILayout.VerticalScope( GUI.skin.box ))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.LabelField(count > 0 ? $"{title} · {count}" : title, EditorStyles.boldLabel);
                    SkillFieldHelp.Button(title, helpText);
                }
                EditorGUILayout.LabelField(subtitle, EditorStyles.wordWrappedMiniLabel);

                if (!library)
                {
                    if (count > 0)
                        EditorGUILayout.LabelField("已保存 GUID：" + string.Join(", ", list), EditorStyles.wordWrappedMiniLabel);
                    EditorGUILayout.HelpBox("请先在「标签」页绑定或创建本工程的共享 GameplayTagData 标签库。", MessageType.Info);
                    return;
                }

                for (int i = 0; i < list.Count; i++)
                {
                    int index = i;
                    string currentGuid = list[index];
                    var info = library.Find(currentGuid);
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        GameplayTagEditor.FieldAsync(EditorGUILayout.GetControlRect(), currentGuid, null, nextGuid =>
                        {
                            if (!string.IsNullOrEmpty(nextGuid) && nextGuid != currentGuid && !list.Contains(nextGuid) &&
                                index >= 0 && index < list.Count)
                                change(() => list[index] = nextGuid);
                        });
                        if (GUILayout.Button("移除", GUILayout.Width(46)))
                        {
                            change(() => list.RemoveAt(index));
                            break;
                        }
                    }
                    if (info == null && !string.IsNullOrEmpty(currentGuid))
                        EditorGUILayout.HelpBox("当前共享标签库中缺少已保存标签 GUID：" + currentGuid, MessageType.Warning);
                }

                using (new EditorGUILayout.HorizontalScope())
                {
                    Rect addRect = EditorGUILayout.GetControlRect(GUILayout.Width(132));
                    GameplayTagEditor.FieldAsync(addRect, null, "+ 添加标签…", added =>
                    {
                        if (!string.IsNullOrEmpty(added) && !list.Contains(added))
                            change(() => list.Add(added));
                    });
                    GUILayout.FlexibleSpace();
                    if (list.Count > 1 && GUILayout.Button("清空本栏", EditorStyles.miniButton, GUILayout.Width(64)))
                        change(() => list.Clear());
                }
            }
        }

        private static int CountAll(SkillTagRuleSet rules)
        {
            if (rules == null) return 0;
            return CountList(rules.abilityTags)
                + CountList(rules.requiredTags)
                + CountList(rules.blockedByTags)
                + CountList(rules.blockAbilitiesWithTag)
                + CountList(rules.cancelAbilitiesWithTag)
                + CountList(rules.activeTags);
        }

        private static int CountList(List<string> list)
        {
            if (list == null) return 0;
            int n = 0;
            for (int i = 0; i < list.Count; i++)
                if (!string.IsNullOrWhiteSpace(list[i])) n++;
            return n;
        }
    }
}
