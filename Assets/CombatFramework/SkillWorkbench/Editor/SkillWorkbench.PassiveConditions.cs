using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Timing = SoftKitty.HitReactionSubTiming;

namespace SoftKitty
{
    public partial class SkillWorkbench
    {
        private static readonly string[] BuffRemoveReasonLabels = { "自然到期", "被驱散", "被提前移除 / 引爆" };

        private static string FormatBuffRemoveReasons(PassiveBuffRemoveReasonFlags flags)
        {
            if (flags == PassiveBuffRemoveReasonFlags.None) return "未勾选";
            var names = new List<string>(3);
            if ((flags & PassiveBuffRemoveReasonFlags.Expired) != 0) names.Add(BuffRemoveReasonLabels[0]);
            if ((flags & PassiveBuffRemoveReasonFlags.Dispelled) != 0) names.Add(BuffRemoveReasonLabels[1]);
            if ((flags & PassiveBuffRemoveReasonFlags.Cleared) != 0) names.Add(BuffRemoveReasonLabels[2]);
            return string.Join("、", names);
        }

        private static T ResourcePicker<T>(string label, T current) where T : UnityEngine.Object
        {
            var next = (T)EditorGUILayout.ObjectField(label, current, typeof(T), false);
            if (!next || next == current || SkillPassiveField.ValidPath(AssetDatabase.GetAssetPath(next))) return next;
            EditorWindow.focusedWindow?.ShowNotification(new GUIContent("请选择 Assets/Resources/ 下的配置"));
            return current;
        }

        private void CreatePassiveCondition()
        {
            var path = GameSkillContentEditor.SaveAssetPath("新建被动条件配置", "被动条件", "asset", "保存条件配置", GameSkillPaths.PathOf(GameSkillPaths.Current.passiveSkillFolder));
            if (string.IsNullOrEmpty(path)) return;
            var asset = CreateInstance<PassiveConditionAsset>();
            AssetDatabase.CreateAsset(asset, AssetDatabase.GenerateUniqueAssetPath(path));
            if (passiveGraph) Change(() => passiveGraph.entry.conditionAsset = asset);
            showPassiveCondition = true;
            LocateMotion(asset);
        }

        private void DrawPassiveEntry(PassiveSkillGraph asset)
        {
            EditorGUILayout.LabelField("基础信息与技能等级表", EditorStyles.boldLabel);
            var role = ResourcePicker("所属角色", asset.libraryCharacter);
            if (role != asset.libraryCharacter) Change(() => asset.libraryCharacter = role);
            var table = ResourcePicker("被动技能等级表", asset.levels);
            if (table != asset.levels) Change(() => asset.levels = table);
            if (!table && GUILayout.Button("新建并绑定技能等级表"))
            {
                string path = GameSkillContentEditor.SaveAssetPath("新建技能等级表", asset.name + "_等级", "asset", "选择等级表位置", GameSkillPaths.PathOf(GameSkillPaths.Current.passiveSkillFolder));
                if (!string.IsNullOrEmpty(path))
                {
                    table = CreateInstance<SkillLevelTable>();
                    AddLevel(table);
                    AssetDatabase.CreateAsset(table, AssetDatabase.GenerateUniqueAssetPath(path));
                    Change(() => asset.levels = table);
                }
            }
            foreach (var bound in BoundLevelTables(asset)) DrawLevelTable(bound);
            DrawVariableDeclarations(asset.dynamicVariables, asset, BoundLevelTables(asset), Change);
            using (var data = new SerializedObject(asset))
            {
                var entry = data.FindProperty("entry");
                SerializedProperty P(string name) => entry.FindPropertyRelative(name);
                void Field(string key, string label) => EditorGUILayout.PropertyField(P(key), new GUIContent(label));
                void Popup(string key, string label, params string[] names) =>
                    P(key).intValue = EditorGUILayout.Popup(label, P(key).intValue, names);
                void Scope(string key) => P(key).intValue = EditorGUILayout.MaskField("监听对象", P(key).intValue, new[] { "自己", "队友", "敌方" }) & 7;
                void Target(string key, string first, PassiveTargetBindingMode defaultMode, string second, PassiveTargetBindingMode otherMode)
                {
                    var p = P(key);
                    int old = p.intValue == (int)otherMode ? 1 : 0;
                    int pick = EditorGUILayout.Popup("事件目标", old, new[] { first, second });
                    if (pick != old) p.intValue = (int)(pick == 0 ? defaultMode : otherMode);
                }

                EditorGUILayout.LabelField("监听触发源", EditorStyles.boldLabel);
                Field("eventType", "触发时机");
                switch ((PassiveTriggerEvent)P("eventType").intValue)
                {
                    case PassiveTriggerEvent.OnCombatStage:
                        Popup("stagePerspective", "监听视角", "自己打出", "队友打出", "自己受击", "其他队友受击", "己方任意受击");
                        var perspective = (PassiveStagePerspective)P("stagePerspective").intValue;
                        if (perspective is PassiveStagePerspective.VictimOtherAlly or PassiveStagePerspective.VictimAnyAlly)
                            Target("allyVictimTargetMode", "受伤队友", PassiveTargetBindingMode.DamagedAlly, "打击凶手", PassiveTargetBindingMode.Attacker);
                        var flow = (SkillDamageFlow)P("referenceDamageFlow").objectReferenceValue;
                        P("referenceDamageFlow").objectReferenceValue = ResourcePicker("参考伤害流程", flow);
                        flow = (SkillDamageFlow)P("referenceDamageFlow").objectReferenceValue;
                        if (!flow)
                        {
                            flow = GameSkillPaths.Current.defaultDamageFlow;
                            EditorGUILayout.LabelField("总配置默认流程", flow ? flow.name : "未绑定");
                        }
                        DrawPassiveStages(entry, flow);
                        if (perspective is PassiveStagePerspective.AttackerSelf or PassiveStagePerspective.AttackerAlly)
                        {
                            Field("overrideDerivedDamageRule", "覆盖派生伤害触发规则");
                            if (P("overrideDerivedDamageRule").boolValue) Field("allowDerivedDamageTrigger", "允许派生伤害触发");
                        }
                        break;
                    case PassiveTriggerEvent.OnSkillCast:
                        Scope("castScope");
                        if ((P("castScope").intValue & 6) != 0)
                            Target("otherCastTargetMode", "本次出招者", PassiveTargetBindingMode.CastActor, "施法主目标", PassiveTargetBindingMode.CastPrimaryTarget);
                        EditorGUILayout.HelpBox("限定来源技能时，在入口条件中添加「触发技能判断」。", MessageType.None);
                        break;
                    case PassiveTriggerEvent.OnBattleEnter: Field("battleEnterDelay", "入场延迟（秒）"); break;
                    case PassiveTriggerEvent.OnPeriodicTimer: Field("periodicInterval", "触发周期（秒）"); break;
                    case PassiveTriggerEvent.OnAttributeChanged:
                        Scope("attributeScope");
                        DrawUidPopup(P("attributeUid"), "监听属性", GameManager.AttributeData?.AttributeList.Where(a => !a.stringValue).Select(a => (a.uid, a.name)), null);
                        Popup("changeDirection", "变化方向", "任意变化", "减少", "增加");
                        break;
                    case PassiveTriggerEvent.OnBuffChanged:
                        Scope("buffScope");
                        DrawUidPopup(P("buffUid"), "监听状态", GameManager.OverTimeEffectData?.overTimeEffects.Select(b => (b.uid, b.name)), "任意状态");
                        Popup("buffTiming", "变化时机", "获得或刷新", "层数变化", "移除");
                        var reasons = P("buffRemoveReasons");
                        int savedMask = reasons.intValue & (int)PassiveBuffRemoveReasonFlags.All;
                        if ((PassiveBuffChangeTiming)P("buffTiming").intValue == PassiveBuffChangeTiming.Removed)
                        {
                            reasons.intValue = SkillFieldHelp.MaskField("移除原因", savedMask, BuffRemoveReasonLabels,
                                "可多选组合允许触发此被动的移除原因：\n" +
                                "• 自然到期：状态倒计时走完归零结束\n" +
                                "• 被驱散：被『驱散一层（Dispell）』扣至 0 层\n" +
                                "• 被提前移除 / 引爆：被『移除整个状态（Remove）』直接清空或引爆\n" +
                                "默认全选（任意原因移除均触发，兼容旧配置）。") & (int)PassiveBuffRemoveReasonFlags.All;
                            if (reasons.intValue == 0)
                                EditorGUILayout.HelpBox("未勾选任何移除原因，此被动当前不会触发。", MessageType.Warning);
                        }
                        else if (savedMask != (int)PassiveBuffRemoveReasonFlags.All)
                            EditorGUILayout.LabelField("已存移除原因",
                                FormatBuffRemoveReasons((PassiveBuffRemoveReasonFlags)savedMask) + "（切回「移除」时生效）",
                                EditorStyles.wordWrappedMiniLabel);
                        break;
                    case PassiveTriggerEvent.OnUnitTagChanged:
                        Scope("tagScope");
                        var tag = P("unitTagGuid");
                        tag.stringValue = GameplayTagEditor.Field(EditorGUILayout.GetControlRect(), tag.stringValue, string.IsNullOrEmpty(tag.stringValue) ? "任意标签" : null);
                        P("onTagRemoved").boolValue = EditorGUILayout.Popup("变化时机", P("onTagRemoved").boolValue ? 1 : 0, new[] { "获得标签", "失去标签" }) == 1;
                        break;
                    case PassiveTriggerEvent.OnDeathOrKill:
                        Popup("deathScope", "阵亡视角", "自己击杀", "队友击杀", "敌方阵亡", "队友阵亡", "自身亡语");
                        if ((PassiveDeathScope)P("deathScope").intValue is PassiveDeathScope.AllyDeath or PassiveDeathScope.SelfLethalOrDeath)
                            Target("deathTargetMode", "阵亡单位", PassiveTargetBindingMode.Default, "击杀凶手", PassiveTargetBindingMode.Attacker);
                        break;
                    case PassiveTriggerEvent.OnCustomEvent:
                        Field("customEventUid", "事件名");
                        if (GUILayout.Button("从已有事件中选择"))
                        {
                            var menu = new GenericMenu();
                            var events = AssetDatabase.FindAssets("t:GraphObject", new[] { "Assets/Resources" }).Select(AssetDatabase.GUIDToAssetPath)
                                .Select(AssetDatabase.LoadAssetAtPath<GraphObject>).Where(g => g && g.RootSet != null)
                                .SelectMany(g => g.RootSet.Actions).Where(a => a.ClassName == "Event").Select(a => a.StringValues.FirstOrDefault())
                                .Where(uid => !string.IsNullOrEmpty(uid)).Distinct().OrderBy(uid => uid).ToArray();
                            foreach (var uid in events) menu.AddItem(new GUIContent(uid), uid == asset.entry.customEventUid, () => Change(() => asset.entry.customEventUid = uid));
                            if (events.Length == 0) menu.AddDisabledItem(new GUIContent("未找到已配置的事件"));
                            menu.ShowAsContext();
                        }
                        Field("acceptSameCampBroadcast", "接收同阵营广播");
                        break;
                }
                showPassiveVariables = EditorGUILayout.Foldout(showPassiveVariables, "可读取的动态变量", true);
                if (showPassiveVariables) EditorGUILayout.HelpBox("skill.level 装备等级 · level.<列名> 等级表数值\npassive.value / passive.damage 事件值 · passive.raw 原始伤害 · passive.shield 吸收量 · passive.hpRatio 生命比例 · passive.isCrit 暴击 · passive.stacks 层数 · passive.removedStacks 本次移除层数 · passive.removeReason 移除原因(1自然到期/2被驱散/4提前移除) · passive.flag 布尔参数 · passive.triggerCount 次数 · passive.chainDepth 链深\nselect.count 选择目标分支实际人数 · target.count 统计目标人数分支结果", MessageType.None);
                EditorGUILayout.LabelField("触发闸门、内置冷却与优先级", EditorStyles.boldLabel);
                Field("priority", "优先级（高值先执行）"); Field("triggerEveryN", "每满足几次触发"); Field("procChance", "触发概率");
                Field("cooldownSeconds", "内置冷却（秒）"); Field("perTargetCooldownSeconds", "单目标冷却（秒）");
                Field("maxTriggersPerCast", "单次施法触发上限"); Field("maxTriggersPerBattle", "单场触发上限");
                Popup("concurrencyMode", "重复触发", "允许并发", "执行期间忽略", "重新开始");
                if (P("concurrencyMode").intValue != (int)PassiveConcurrencyMode.AllowConcurrent &&
                    !asset.RootSet.Actions.Exists(a => a.WaitTime > 0f || a.Type != ActionType.Only_Once || a.ClassName == "TriggerDerivedSkill"))
                    EditorGUILayout.HelpBox("瞬时逻辑被动在同一帧内结束。延迟、分次执行或派生技能可延长执行时间。", MessageType.Info);
                if (data.ApplyModifiedProperties()) asset.InvalidateCompiledGraph();
            }
            EditorGUILayout.LabelField("被动入口条件与条件组", EditorStyles.boldLabel);
            SkillTagRulesGui.DrawPassiveSkill(asset, Change);
            var condition = ResourcePicker("通用/自定义被动条件配置", asset.entry.conditionAsset);
            if (condition != asset.entry.conditionAsset) Change(() => asset.entry.conditionAsset = condition);
            if (condition && GUILayout.Button("定位条件配置")) LocateMotion(condition);
            if (condition is PassiveConditionAsset standard)
            {
                showPassiveCondition = EditorGUILayout.Foldout(showPassiveCondition, "编辑被动条件配置", true);
                if (showPassiveCondition) DrawPassiveConditionAsset(standard);
            }
            DrawEntryConditions(asset.RootSet, asset.RootSet.Triggers.Where(t => asset.RootSet.inputPort[0].uid.Contains(t.Uid + "#0")).ToList());
        }

        private static void DrawUidPopup(SerializedProperty field, string label, IEnumerable<(string uid, string name)> choices, string any)
        {
            var items = choices?.ToList() ?? new List<(string uid, string name)>();
            if (any != null) items.Insert(0, ("", any));
            string value = field.stringValue;
            if (items.All(i => i.uid != value)) items.Insert(0, (value, "待选择 · " + value));
            field.stringValue = items[EditorGUILayout.Popup(label, items.FindIndex(i => i.uid == value),
                items.Select(i => i.name).ToArray())].uid;
        }

        internal static IEnumerable<(string label, Timing timing)> PassiveTimings(SkillDamageFlow.Stage stage)
        {
            switch (stage.kind)
            {
                case SkillDamageFlow.Kind.HitChance: yield return ("命中检定通过", Timing.HitChancePass); yield return ("未命中", Timing.HitChanceMiss); break;
                case SkillDamageFlow.Kind.ModifyDamage:
                    yield return stage.conditionChance ? ("概率触发", Timing.ModifyChanceTriggered) : ("环节完成", Timing.ModifyCompleted); break;
                case SkillDamageFlow.Kind.Vulnerability: yield return ("易伤生效", Timing.VulnerabilityApplied); break;
                case SkillDamageFlow.Kind.Shield: yield return ("吸收未穿盾", Timing.ShieldAbsorbedAll); yield return ("护盾击破", Timing.ShieldBroken); break;
                case SkillDamageFlow.Kind.ApplyHealth:
                    yield return ("实际扣血", Timing.HealthLost); yield return ("致命一击", Timing.LethalHit); yield return ("零伤害", Timing.ZeroHealthLoss); break;
            }
        }

        private static void DrawPassiveStages(SerializedProperty entry, SkillDamageFlow flow)
        {
            var mode = entry.FindPropertyRelative("stageMode");
            var id = entry.FindPropertyRelative("stageId");
            var timing = entry.FindPropertyRelative("stageTiming");
            bool matched = false;
            void Radio(string text, PassiveStageMode type, string stage = "", Timing when = Timing.HealthLost)
            {
                bool on = mode.intValue == (int)type && (type != PassiveStageMode.DamageFlowStage ||
                    timing.intValue == (int)when && (id.stringValue == stage || !matched && id.stringValue == "" && when == Timing.HealthLost));
                matched |= on;
                if (GUILayout.Toggle(on, text, EditorStyles.radioButton) && !on)
                {
                    mode.intValue = (int)type;
                    if (type == PassiveStageMode.DamageFlowStage) { id.stringValue = stage; timing.intValue = (int)when; }
                }
            }
            Radio("接触有效受击体时", PassiveStageMode.Contact);
            if (flow) foreach (var stage in flow.stages.Where(s => s != null))
                foreach (var option in PassiveTimings(stage)) Radio(stage.label + " · " + option.label, PassiveStageMode.DamageFlowStage, stage.id, option.timing);
            Radio("自定义环节标签", PassiveStageMode.CustomStageTag);
            if (mode.intValue == (int)PassiveStageMode.CustomStageTag)
                EditorGUILayout.PropertyField(entry.FindPropertyRelative("customStageTag"), new GUIContent("环节标签"));
            if (!matched && mode.intValue == (int)PassiveStageMode.DamageFlowStage)
                EditorGUILayout.HelpBox("当前参考流程未提供已选时机：" + id.stringValue + " · " + (Timing)timing.intValue, MessageType.Info);
        }

        internal static void DrawPassiveHandler(GraphObject owner, Handler handler, System.Action<System.Action> change)
        {
            if (owner is PassiveSkillGraph passive && handler.ClassName == "AttributeValue")
                DrawPassiveConditionSnapshotField(passive, handler.passiveSnapshotMode, mode => change(() => handler.passiveSnapshotMode = mode));
            if (handler.ClassName == "TriggerSkill")
            {
                var f = handler.skillFilter;
                int mode = EditorGUILayout.Popup("触发技能判断", (int)f.matchMode, new[] { "指定技能列表", "按技能冷却标签" });
                if (mode != (int)f.matchMode) change(() => f.matchMode = (TriggerSkillFilterSettings.MatchMode)mode);
                if (mode == 0) DrawSkills(f.skills, skills => change(() => f.skills = skills));
                else CooldownTag(f.cooldownTag, tag => change(() => f.cooldownTag = tag));
            }
            if (handler.ClassName == "PassiveConditionAsset")
            {
                var asset = ResourcePicker("被动条件配置", handler.passiveConditionAsset);
                if (asset != handler.passiveConditionAsset) change(() => handler.passiveConditionAsset = asset);
                if (asset is PassiveConditionAsset standard)
                {
                    string key = "PassiveCondition." + owner.GetInstanceID() + handler.Uid;
                    bool open = EditorGUILayout.Foldout(SessionState.GetBool(key, false), "编辑引用条件", true);
                    SessionState.SetBool(key, open);
                    if (open) DrawPassiveConditionAsset(standard);
                }
            }
        }

        private static void DrawSkills(SkillGraphBinding[] skills, System.Action<SkillGraphBinding[]> set)
        {
            skills ??= Array.Empty<SkillGraphBinding>();
            for (int i = 0; i < skills.Length; i++)
            {
                int index = i;
                using var row = new EditorGUILayout.HorizontalScope();
                SkillPassiveField.Draw("指定技能", skills[i], picked => {
                    var copy = (SkillGraphBinding[])skills.Clone(); copy[index] = picked; set(copy);
                });
                if (GUILayout.Button("移除", GUILayout.Width(48))) { set(skills.Where((_, j) => index != j).ToArray()); break; }
            }
            if (GUILayout.Button("添加指定技能")) set(skills.Append(new SkillGraphBinding()).ToArray());
        }

        private static void CooldownTag(string value, System.Action<string> set)
        {
            string next = EditorGUILayout.DelayedTextField("冷却标签", value ?? "");
            if (next != (value ?? "")) set(next);
            if (GUILayout.Button("从技能冷却配置选择标签"))
            {
                var menu = new GenericMenu();
                var tags = GameSkillPaths.Current?.cooldownCatalog?.skills?.Where(s => s?.tags != null)
                    .SelectMany(s => s.tags).Where(t => !string.IsNullOrEmpty(t)).Distinct().OrderBy(t => t).ToArray() ?? Array.Empty<string>();
                foreach (var tag in tags) menu.AddItem(new GUIContent(tag), value == tag, () => set(tag));
                if (tags.Length == 0) menu.AddDisabledItem(new GUIContent("尚未配置冷却标签"));
                menu.ShowAsContext();
            }
        }

        internal static bool UsesPassiveSnapshotActive(Action node) => node.ClassName switch
        {
            "FormulaImpact" or "TriggerDerivedSkill" => true,
            "OverTimeEffect" => node.IntValues.FirstOrDefault() == (int)OverTimeEffectAction.actions.Add_Effect,
            "ModifySkillCooldown" => node.cooldownModify?.mode != SkillCooldownModifySettings.Mode.ResetCooldown && node.cooldownModify?.amountFormula,
            "SampleAreaPoints" => node.areaPointSample?.pointCountFormula,
            _ => false
        };

        internal static bool SupportsPassiveSnapshotSetting(Action node) =>
            node.ClassName is "FormulaImpact" or "TriggerDerivedSkill" or "OverTimeEffect" or "ModifySkillCooldown" or "SampleAreaPoints";

        internal static void DrawPassiveConditionSnapshotField(PassiveSkillGraph passive, PassiveSnapshotMode current,
            System.Action<PassiveSnapshotMode> set)
        {
            if (!PassiveSkillGraph.EventCanCarrySourceSnapshot(passive.entry.eventType))
            {
                if (current == PassiveSnapshotMode.SourceSnapshotOrLive)
                    EditorGUILayout.LabelField("取值时机", "当前触发时机无上游施法快照，自动取实时值（已保留原设置）", EditorStyles.wordWrappedMiniLabel);
                return;
            }
            int next = SkillFieldHelp.Popup("取值时机", (int)current,
                new[] { "触发当下实时值", "触发源施法快照（无快照时取实时值）" },
                "默认读取触发当下的实时属性（如当前残血 chp）；切为「触发源施法快照」时优先读取飞箭或来源技能脱手时的属性快照。");
            if (next != (int)current) set((PassiveSnapshotMode)next);
        }

        internal static void DrawPassiveActionSnapshotField(PassiveSkillGraph passive, Action node, System.Action<System.Action> change)
        {
            if (!SupportsPassiveSnapshotSetting(node)) return;
            bool eventSupports = PassiveSkillGraph.EventCanCarrySourceSnapshot(passive.entry.eventType);
            bool nodeActive = UsesPassiveSnapshotActive(node);
            if (!eventSupports || !nodeActive)
            {
                if (node.passiveSnapshotMode == PassiveSnapshotMode.SourceSnapshotOrLive)
                {
                    string reason = !eventSupports ? "当前触发时机无上游施法快照，自动取实时属性（已保留原设置）" :
                        node.ClassName == "OverTimeEffect" ? "仅「添加状态」模式使用属性快照（已保留原设置）" :
                        "绑定「调整数值公式」后生效（已保留原设置）";
                    EditorGUILayout.LabelField("属性快照来源", reason, EditorStyles.wordWrappedMiniLabel);
                }
                return;
            }
            string liveLabel = node.ClassName == "TriggerDerivedSkill" ? "按派生释放当下重拍" : "按被动触发当下实时属性";
            int next = SkillFieldHelp.Popup("属性快照来源", (int)node.passiveSnapshotMode,
                new[] { liveLabel, "沿用触发源施法快照（无快照时取当前值）" },
                node.ClassName == "TriggerDerivedSkill"
                    ? "默认将派生技能视为新一次独立出招，按释放当下实时面板重拍快照；做飞箭分裂或同源追击时可选沿用触发源施法快照。"
                    : "选择本次结算或挂载状态使用的面板来源：沿用触发源飞箭/技能脱手时的快照（无快照时自动取当前值），或按被动触发当下实时面板计算。");
            if (next != (int)node.passiveSnapshotMode) change(() => node.passiveSnapshotMode = (PassiveSnapshotMode)next);
        }

        private void DrawPassiveActionOptions(Action node)
        {
            if (graph is PassiveSkillGraph passive) DrawPassiveActionSnapshotField(passive, node, Change);
            if (node.ClassName == "ModifySkillCooldown")
            {
                var s = node.cooldownModify;
                int scope = EditorGUILayout.Popup("目标技能范围", (int)s.scope, new[] { "指定技能", "按冷却标签", "全部冷却中技能", "随机一个冷却中技能" });
                if (scope != (int)s.scope) Change(() => s.scope = (SkillCooldownModifySettings.Scope)scope);
                if (scope == 0) SkillPassiveField.Draw("指定技能", s.targetSkill, v => Change(() => { s.targetSkill = v; s.targetSourceId = 0; }));
                if (scope == 1) CooldownTag(s.cooldownTag, v => Change(() => s.cooldownTag = v));
                int mode = EditorGUILayout.Popup("调整方式", (int)s.mode, new[] { "缩减固定秒数", "缩减基础冷却百分比", "缩减剩余冷却百分比", "重置冷却", "延长固定秒数" });
                if (mode != (int)s.mode) Change(() => s.mode = (SkillCooldownModifySettings.Mode)mode);
                if (mode != (int)SkillCooldownModifySettings.Mode.ResetCooldown)
                {
                    var formula = ResourcePicker("调整数值公式", s.amountFormula);
                    if (formula != s.amountFormula) Change(() => s.amountFormula = formula);
                    if (GUILayout.Button("在公式与数值页配置公式 / 等级成长")) OpenFormulas(formula ? formula : graph, false);
                }
            }
            if (node.ClassName == "TriggerDerivedSkill")
            {
                var s = node.derivedSkill;
                SkillPassiveField.Draw("派生技能", s.skillBinding, v => Change(() => s.skillBinding = v));
                var active = SkillPassiveField.Resolve(s.skillBinding);
                if (active && GUILayout.Button("打开派生技能")) { Open(active); GUIUtility.ExitGUI(); }
                bool gate = EditorGUILayout.Toggle("走常规主动施法冷却与打断门控", s.useNormalCastGate);
                if (gate != s.useNormalCastGate) Change(() => s.useNormalCastGate = gate);
                bool reselect = EditorGUILayout.Toggle("按派生技能自身选人规则重选目标", s.reselectTargetsWithSkillRule);
                if (reselect != s.reselectTargetsWithSkillRule) Change(() => s.reselectTargetsWithSkillRule = reselect);
                var level = graph.RootSet.Variables.Find(v => node.inputPort[3].uid.Contains(v.Uid + "#0"));
                if (level != null && level.Type is VariableType.Constant or VariableType.DynamicVariable)
                {
                    bool follow = EditorGUILayout.Toggle("跟随被动技能等级", level.Type == VariableType.DynamicVariable && level.VariableUid == "skill.level");
                    if (follow != (level.Type == VariableType.DynamicVariable && level.VariableUid == "skill.level"))
                        Change(() => MutateBoundVariable(graph.RootSet, node, 3, v =>
                        {
                            v.Type = follow ? VariableType.DynamicVariable : VariableType.Constant;
                            v.VariableUid = follow ? "skill.level" : "";
                        }));
                }
            }
        }

        internal static void DrawPassiveConditionAsset(PassiveConditionAsset asset)
        {
            using var data = new SerializedObject(asset);
            SerializedProperty P(string name) => data.FindProperty(name);
            void Field(string name, string label) => EditorGUILayout.PropertyField(P(name), new GUIContent(label));
            void Queries(string name, string label)
            {
                var list = P(name);
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.LabelField(label + " · " + list.arraySize);
                    if (GUILayout.Button("添加标签", GUILayout.Width(76)))
                    {
                        int index = list.arraySize++;
                        var item = list.GetArrayElementAtIndex(index);
                        item.FindPropertyRelative("guid").stringValue = "";
                        item.FindPropertyRelative("legacyKey").stringValue = "";
                        item.FindPropertyRelative("includeChildren").boolValue = false;
                        item.FindPropertyRelative("exclude").boolValue = false;
                    }
                }
                for (int i = 0; i < list.arraySize; i++)
                {
                    var item = list.GetArrayElementAtIndex(i);
                    var guid = item.FindPropertyRelative("guid");
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        var legacy = item.FindPropertyRelative("legacyKey");
                        var next = GameplayTagEditor.Field(EditorGUILayout.GetControlRect(), guid.stringValue,
                            string.IsNullOrEmpty(guid.stringValue) && !string.IsNullOrEmpty(legacy.stringValue) ? legacy.stringValue : null);
                        if (next != guid.stringValue) { guid.stringValue = next; legacy.stringValue = ""; }
                        if (!P("includeParentTags").boolValue)
                        {
                            var children = item.FindPropertyRelative("includeChildren");
                            children.boolValue = GUILayout.Toggle(children.boolValue, "包含子标签");
                        }
                        if (GUILayout.Button("移除", GUILayout.Width(48))) { list.DeleteArrayElementAtIndex(i); break; }
                    }
                }
            }
            void Participant(string prefix, string label)
            {
                Queries(prefix + "RequireTags", label + "必须持有");
                if (P(prefix + "RequireTags").arraySize > 1) Field(prefix + "RequireAny", "满足任意一项即可（OR）");
                Queries(prefix + "ForbidTags", label + "禁止持有");
            }
            Field("includeParentTags", "所有条件包含子标签");

            Participant("owner", "被动持有者");
            Field("checkTargetTags", "检查事件目标标签");
            if (P("checkTargetTags").boolValue) Participant("target", "事件目标");
            Field("enableHpRatioCheck", "限制事件主体生命比例");
            if (P("enableHpRatioCheck").boolValue)
            {
                Field("minHpRatio", "最低比例");
                Field("maxHpRatio", "最高比例");
                P("maxHpRatio").floatValue = Mathf.Max(P("minHpRatio").floatValue, P("maxHpRatio").floatValue);
            }
            var shield = P("shieldRequirement");
            shield.intValue = EditorGUILayout.Popup("护盾条件", shield.intValue, new[] { "不限", "有护盾", "无护盾" });
            var crit = P("critRequirement");
            crit.intValue = EditorGUILayout.Popup("暴击条件", crit.intValue, new[] { "不限", "仅暴击", "仅非暴击" });
            Field("minValueAmount", "最小事件数值");
            Field("filterSourceSkills", "筛选触发技能");
            Field("requiredCooldownTags", "必须具有的冷却标签");
            data.ApplyModifiedProperties();
            if (asset.filterSourceSkills)
                DrawSkills(asset.allowedSkills, skills => {
                    Undo.RecordObject(asset, "修改被动来源技能"); asset.allowedSkills = skills; EditorUtility.SetDirty(asset);
                });
        }
    }

    [CustomEditor(typeof(PassiveConditionAsset))]
    internal sealed class PassiveConditionInspector : Editor
    {
        public override void OnInspectorGUI() => SkillWorkbench.DrawPassiveConditionAsset((PassiveConditionAsset)target);
    }
}
