using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Kind = SoftKitty.SkillDamageFlow.Kind;
using Stage = SoftKitty.SkillDamageFlow.Stage;

namespace SoftKitty
{
    public partial class SkillWorkbench
    {
        private SkillDamageFlow editingDamageFlow;
        private string editingStageCondition;

        private static string StageLabel(Kind kind)
        {
            switch (kind)
            {
                case Kind.BaseDamage: return "基础伤害";
                case Kind.ReportedResult: return "历史战报回放";
                case Kind.SegmentShare: return "分段占比";
                case Kind.HitChance: return "命中判定";
                case Kind.ModifyDamage: return "数值修正";
                case Kind.Vulnerability: return "易伤";
                case Kind.Shield: return "护盾吸收";
                case Kind.ApplyHealth: return "扣减生命";
                default: return kind.ToString();
            }
        }

        private static bool UsesStageFormula(Kind kind)
            => kind == Kind.BaseDamage || kind == Kind.HitChance || kind == Kind.ModifyDamage;

        internal static string SettlementRule(Stage stage, SkillLevelTable.Row level)
        {
            switch (stage.kind)
            {
                case Kind.BaseDamage: return "伤害 = max(0, " + FormulaExpression(stage.formula, level) + ")";
                case Kind.SegmentShare: return "当前段系数 = 本段倍率 ÷ 100；伤害 = 上一步伤害 × 当前段系数";
                case Kind.HitChance: return "命中概率 = " + FormulaExpression(stage.formula, level) + "；未命中则结束本段";
                case Kind.ModifyDamage:
                    var condition = stage.conditionChance ? "按概率 " + FormulaExpression(stage.conditionChance, level) +
                        " 触发，未触发则沿用上一步伤害；触发时" : "";
                    return condition + "伤害 = " + FormulaExpression(stage.formula, level);
                case Kind.Vulnerability: return "易伤生效时，伤害 = floor(max(0, 上一步伤害) × (1 + 易伤百分比 ÷ 100) + 0.5)；平时取 max(0, 上一步伤害)";
                case Kind.Shield: return "吸收量 = min(有效护盾余量, max(0, 上一步伤害))；伤害 = 上一步伤害 − 吸收量";
                case Kind.ApplyHealth: return "实扣生命 = clamp(上一步伤害, 0, 目标当前生命)；剩余生命 = 目标当前生命 − 实扣生命";
                case Kind.ReportedResult: return "伤害 = 战报命中前生命 − 命中后生命，耗盾取该段战报记录";
                default: return "未知环节 " + stage.kind;
            }
        }

        internal static void DrawSettlementRules(IReadOnlyList<Stage> stages, SkillCalculation config,
            SkillLevelTable.Row level, System.Action<SkillFormula> open)
        {
            if (stages == null || stages.Count == 0) return;
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField("整体结算公式", EditorStyles.boldLabel);
                EditorGUILayout.LabelField("按以下顺序逐段计算。每一步的输出传给下一步，当前段系数初始为 1。", EditorStyles.wordWrappedMiniLabel);
                int index = 0;
                foreach (var stage in stages)
                {
                    if (stage == null || (config != null && !config.IsStageEnabled(stage.id))) continue;
                    string title = ++index + ". " + stage.label;
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        EditorGUILayout.LabelField(title, EditorStyles.boldLabel);
                        if (UsesStageFormula(stage.kind) && stage.formula && GUILayout.Button("查看公式", GUILayout.Width(72)))
                        {
                            open(stage.formula);
                            GUIUtility.ExitGUI();
                        }
                        if (stage.kind == Kind.ModifyDamage && stage.conditionChance && GUILayout.Button("查看概率", GUILayout.Width(72)))
                        {
                            open(stage.conditionChance);
                            GUIUtility.ExitGUI();
                        }
                    }
                    EditorGUILayout.LabelField(SettlementRule(stage, level), EditorStyles.wordWrappedLabel);
                    if (stage.kind == Kind.SegmentShare && config?.segmentPercent != null)
                        EditorGUILayout.LabelField("本动作各段倍率　" + string.Join("、", config.segmentPercent.Select(p => p.ToString("G7") + "%")), EditorStyles.wordWrappedMiniLabel);
                }
            }
        }

        internal static SkillDamageFlow CreateDamageFlowAsset(string path, SkillCalculation config = null)
        {
            var flow = CreateInstance<SkillDamageFlow>();
            InitializeDamageFlow(flow, config);
            AssetDatabase.CreateAsset(flow, AssetDatabase.GenerateUniqueAssetPath(path));
            return flow;
        }

        private static void InitializeDamageFlow(SkillDamageFlow flow, SkillCalculation config)
        {
            var defaults = GameSkillPaths.Current;
            flow.stages = new List<Stage>();
            void Add(Kind kind, string id, SkillFormula formula = null, string label = null)
            {
                flow.stages.Add(new Stage { id = id, kind = kind, label = label ?? StageLabel(kind), formula = formula });
            }

            Add(Kind.BaseDamage, "base", config?.damage ? config.damage : defaults?.damageFormula);
            bool hasLegacyFormulas = config != null && (config.damage || config.accuracy || config.settlement);
            if (hasLegacyFormulas) Add(Kind.SegmentShare, "share");
            Add(Kind.HitChance, "accuracy", config?.accuracy ? config.accuracy : defaults?.accuracyFormula);
            if (!hasLegacyFormulas) Add(Kind.SegmentShare, "share");
            Add(Kind.ModifyDamage, "defence", config?.settlement ? config.settlement : defaults?.defenceFormula, "目标防御");
            Add(Kind.Vulnerability, "vulnerability");
            Add(Kind.Shield, "shield");
            Add(Kind.ApplyHealth, "health");
        }

        private static void EditDamageFlow(SkillDamageFlow flow, System.Action edit)
        {
            Undo.RegisterCompleteObjectUndo(flow, "编辑本招专用流程");
            edit();
            EditorUtility.SetDirty(flow);
        }

        private void DrawNativeDamageGraph(SkillCalculation config)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                var next = (GraphObject)SkillFieldHelp.ObjectField("原生伤害图", config.nativeGraph, typeof(GraphObject), false, "选择每段命中时执行的 MCC Combat 图。图会收到本段的施法者、受击者和结算参数。");
                if (next != config.nativeGraph)
                {
                    if (!next || next != graph && !(next is SkillFormula) && !(next is OriginalSkillGraph) && !(next is HitReactionGraph) && next.RootSet?.ClassName == "Combat")
                        Change(() => { config.nativeGraph = next; nativeDamageGraphs = null; });
                    else ShowNotification(new GUIContent("请选择独立的 MCC Combat 图资产"));
                }
                if (GUILayout.Button("新建图", GUILayout.Width(58)))
                {
                    string path = GameSkillContentEditor.SaveAssetPath("新建 MCC 伤害图", graph.name + "_伤害图", "asset", "选择保存位置");
                    if (!string.IsNullOrEmpty(path))
                    {
                        var created = CreateInstance<GraphObject>();
                        created.RootSet = EmptyRoot();
                        AssetDatabase.CreateAsset(created, AssetDatabase.GenerateUniqueAssetPath(path));
                        Change(() => { config.nativeGraph = created; nativeDamageGraphs = null; });
                        MasterGraphWindow.OpenWindow(created);
                        GUIUtility.ExitGUI();
                    }
                }
                if (config.nativeGraph && GUILayout.Button("打开节点图", GUILayout.Width(85)))
                    MasterGraphWindow.OpenWindow(config.nativeGraph);
            }
            var root = config.nativeGraph ? config.nativeGraph.RootSet : null;
            if (root == null)
            {
                EditorGUILayout.HelpBox("绑定包含根节点的原生伤害图后，可配置该图的结算输入。", MessageType.Info);
                if (config.nativeParameters != null)
                    foreach (var field in config.nativeParameters.Where(f => f != null)) EditorGUILayout.LabelField("已存覆盖 · " + field.key, field.value.ToString("G6"));
                return;
            }
            var inputs = root.GetDynamicFloatList();
            EditorGUILayout.LabelField(inputs.Count == 0 ? "此图未声明动态数值参数。" :
                "参数取自施放上下文或图中默认值。勾选后，本招传入指定数值。", EditorStyles.wordWrappedMiniLabel);
            foreach (var input in inputs)
            {
                string key = input.uid;
                if (string.IsNullOrWhiteSpace(key)) continue;
                if (SkillCalculation.IsNativeParameterReserved(key))
                {
                    EditorGUILayout.LabelField(key, "由本次结算提供");
                    continue;
                }
                var field = config.nativeParameters?.Find(p => p != null && p.key == key);
                using (new EditorGUILayout.HorizontalScope())
                {
                    bool enabled = EditorGUILayout.ToggleLeft(key, field != null, GUILayout.MinWidth(80));
                    SkillFieldHelp.Button(key, "勾选后用本技能填写的数值覆盖原生伤害图的同名动态参数。取消勾选后沿用施放上下文或图的默认值。");
                    if (enabled != (field != null))
                        Change(() =>
                        {
                            if (enabled)
                            {
                                if (config.nativeParameters == null) config.nativeParameters = new List<SkillLevelTable.Field>();
                                config.nativeParameters.Add(new SkillLevelTable.Field { key = key, value = input.value });
                            }
                            else config.nativeParameters.Remove(field);
                        });
                    if (field == null) EditorGUILayout.LabelField("图默认值 " + input.value.ToString("G6"));
                    else
                    {
                        float value = EditorGUILayout.DelayedFloatField(field.value);
                        if (value != field.value && !float.IsNaN(value) && !float.IsInfinity(value))
                            Change(() => field.value = value);
                    }
                }
            }
            if (config.nativeParameters != null)
                foreach (var field in config.nativeParameters.ToArray())
                    if (field != null && inputs.All(input => input.uid != field.key))
                        using (new EditorGUILayout.HorizontalScope())
                        {
                            EditorGUILayout.LabelField(field.key, "图中未声明 · 覆盖值 " + field.value.ToString("G6"));
                            if (GUILayout.Button("移除", GUILayout.Width(45))) Change(() => config.nativeParameters.Remove(field));
                        }
            try { config.ValidateFlow(); }
            catch (InvalidOperationException e) { EditorGUILayout.HelpBox(e.Message, MessageType.Warning); }
        }

        private void DrawDamageFlow(SkillCalculation config)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                var selected = (SkillDamageFlow)SkillFieldHelp.ObjectField("流程资产", config.ActiveFlow, typeof(SkillDamageFlow), false, "选择此动作使用的伤害流程。流程决定命中、基础伤害、分段及扣血等环节的执行次序。");
                if (selected != config.ActiveFlow)
                    Change(() => { config.SetActiveFlow(selected); config.ActiveDisabledStageIds.Clear(); });
                if (config.ActiveFlow && GUILayout.Button("定位资源", GUILayout.Width(76)))
                {
                    Selection.activeObject = config.ActiveFlow;
                    EditorGUIUtility.PingObject(config.ActiveFlow);
                }
                if (GUILayout.Button("新建公共流程", GUILayout.Width(98)))
                {
                    string path = GameSkillContentEditor.SaveAssetPath("新建共享伤害流程", graph.name + "_伤害流程", "asset", "选择保存位置");
                    if (!string.IsNullOrEmpty(path))
                    {
                        var created = CreateDamageFlowAsset(path);
                        Change(() => { config.SetActiveFlow(created); config.ActiveDisabledStageIds.Clear(); });
                    }
                }
                if ((config.ActiveFlow || config.UsesLinkedAssets) && GUILayout.Button("制作本招专用流程", GUILayout.Width(124)))
                {
                    string path = GameSkillContentEditor.SaveAssetPath("保存本招专用流程及公式",
                        graph.name + "_专用流程", "asset", "选择保存位置");
                    if (!string.IsNullOrEmpty(path))
                    {
                        var copy = CreatePrivateDamageFlowAsset(config, path);
                        if (copy)
                        {
                            Change(() => config.SetActiveFlow(copy));
                            editingDamageFlow = copy;
                        }
                    }
                }
            }
            var flow = config.ActiveFlow;
            if (flow) DamageProgramExport.Draw(flow);
            if (!flow && !config.UsesLinkedAssets)
            {
                EditorGUILayout.HelpBox("选用公共流程后，可直接勾选本招参与的环节。制作本招专用流程后，可单独编辑环节顺序和公式。", MessageType.Info);
                if (GUILayout.Button("使用项目的通用伤害流程"))
                {
                    var shared = GameSkillPaths.Current?.defaultDamageFlow;
                    if (shared) Change(() => { config.SetActiveFlow(shared); config.ActiveDisabledStageIds.Clear(); });
                    else ShowNotification(new GUIContent("请在「流程资产」选择工程中的伤害流程"));
                }
                return;
            }
            if (flow && (flow.stages == null || flow.stages.Count == 0))
            {
                if (flow.ownsFormulas)
                {
                    if (GUILayout.Button("为此空流程创建完整环节"))
                        EditDamageFlow(flow, () => InitializeDamageFlow(flow, config));
                }
                else EditorGUILayout.HelpBox("此公共流程没有结算环节。请定位资源后在 Inspector 中配置。", MessageType.Warning);
                return;
            }

            if (config.ReadsDamageReport)
            {
                int index = Mathf.Max(1, SkillFieldHelp.DelayedIntField("回放逻辑段号", config.logicIndex, "在战报回放中按这个段号查找对应命中记录。应与原战报里的逻辑段号一致。"));
                if (index != config.logicIndex) Change(() => config.logicIndex = index);
                EditorGUILayout.HelpBox("此资产用于重放旧战报。可在上方选择属性伤害流程用于实战。", MessageType.Info);
                return;
            }
            if (!flow)
                EditorGUILayout.HelpBox("当前使用动作里已保存的环节与公式。可以直接选择参与环节，或制作本招专用流程以修改顺序和公式。", MessageType.Info);
            var row = config.levels ? config.levels.rows.Find(r => r.level == formulaSampleLevel) : null;
            DrawSettlementRules(config.GetStageEntries(), config, row, formula => InspectStageFormula(formula, row));
            if (flow && !flow.ownsFormulas)
                EditorGUILayout.HelpBox("此动作引用公共流程。修改公共公式会影响所有引用它的技能。只改本招时，选择「制作本招专用流程」。", MessageType.Info);
            EditorGUILayout.LabelField("本次结算参与的环节", EditorStyles.boldLabel);
            foreach (var stage in config.GetStageEntries())
            {
                if (stage == null) continue;
                bool required = stage.kind == Kind.BaseDamage || stage.kind == Kind.ApplyHealth;
                bool enabled = config.IsStageEnabled(stage.id);
                using (new EditorGUI.DisabledScope(required))
                {
                    string label = required ? stage.label + "（必需）" : stage.label;
                    if (!flow && stage.formula) label += " · " + stage.formula.name;
                    bool next = SkillFieldHelp.ToggleLeft(label, enabled, "勾选后，本动作在结算中执行这一环节。标记为必需的环节始终参与执行。");
                    if (next != enabled)
                        Change(() => config.SetStageEnabled(stage.id, next));
                }
            }
            try { config.ValidateFlow(); }
            catch (InvalidOperationException e) { EditorGUILayout.HelpBox(e.Message, MessageType.Warning); }

            if (!flow || !flow.ownsFormulas) return;
            bool expanded;
            using (new SkillFieldHelp.Row("编辑伤害流程", SkillDamageHelp.Stages))
                expanded = EditorGUILayout.Foldout(editingDamageFlow == flow,
                    "编辑本招专用流程 · " + flow.name, true);
            if (expanded) editingDamageFlow = flow;
            else if (editingDamageFlow == flow) editingDamageFlow = null;
            if (!expanded) return;
            EditorGUILayout.LabelField("首尾环节固定。命中判定须位于易伤和护盾结算之前。", EditorStyles.wordWrappedMiniLabel);
            for (int index = 0; index < flow.stages.Count; index++)
            {
                var stage = flow.stages[index];
                if (stage == null) continue;
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        string label = SkillFieldHelp.DelayedTextField((index + 1) + ". " + StageLabel(stage.kind), stage.label, "修改流程中这个环节的显示名，便于区分各个步骤。环节的计算类型由创建时的选择决定。");
                        if (!string.IsNullOrWhiteSpace(label) && label != stage.label)
                            EditDamageFlow(flow, () => stage.label = label);
                        if (CanMoveStage(flow.stages, index, -1) && GUILayout.Button("上移", GUILayout.Width(42))) MoveStage(flow, index, -1);
                        if (CanMoveStage(flow.stages, index, 1) && GUILayout.Button("下移", GUILayout.Width(42))) MoveStage(flow, index, 1);
                        if (index > 0 && index < flow.stages.Count - 1 && GUILayout.Button("移除", GUILayout.Width(42)))
                        {
                            EditDamageFlow(flow, () => flow.stages.RemoveAt(index));
                            GUIUtility.ExitGUI();
                        }
                    }
                    if (UsesStageFormula(stage.kind))
                        DrawFormulaSlot("公式", stage.formula, config.levels, f => stage.formula = f, flow, SkillDamageHelp.Formula(stage.kind));
                    if (stage.kind == Kind.ModifyDamage)
                    {
                        bool showCondition;
                        using (new SkillFieldHelp.Row("触发概率（Condition Chance）", SkillDamageHelp.Condition))
                            showCondition = EditorGUILayout.Foldout(editingStageCondition == stage.id,
                                stage.conditionChance ? "触发概率 · " + stage.conditionChance.name : "触发概率 · 每次执行", true);
                        if (showCondition)
                        {
                            editingStageCondition = stage.id;
                            DrawFormulaSlot("触发概率（0～1）", stage.conditionChance, config.levels, f => stage.conditionChance = f, flow, SkillDamageHelp.Condition);
                            EditorGUILayout.LabelField("概率可以来自角色属性、目标属性或常量。未触发时，沿用上一环节的伤害继续结算。", EditorStyles.wordWrappedMiniLabel);
                            if (stage.conditionChance && GUILayout.Button("清除条件，改为每次执行"))
                                EditDamageFlow(flow, () => stage.conditionChance = null);
                        }
                        else if (editingStageCondition == stage.id) editingStageCondition = null;
                        if (stage.conditionChance)
                        {
                            bool critical = EditorGUILayout.Toggle(new GUIContent("触发时标记暴击", SkillDamageHelp.Critical), stage.markCritical);
                            if (critical != stage.markCritical) EditDamageFlow(flow, () => stage.markCritical = critical);
                        }
                    }
                }
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("添加环节")) ShowAddStageMenu(flow);
                if (GUILayout.Button("保存流程")) AssetDatabase.SaveAssetIfDirty(flow);
            }
        }

        internal static SkillDamageFlow CopyDamageFlowAsset(SkillDamageFlow flow, string path)
        {
            if (flow.ownsFormulas) AssetDatabase.SaveAssetIfDirty(flow);
            return SavePrivateDamageFlow(Instantiate(flow), path);
        }

        internal static SkillDamageFlow CreatePrivateDamageFlowAsset(SkillCalculation config, string path)
        {
            if (config.ActiveFlow) return CopyDamageFlowAsset(config.ActiveFlow, path);
            var copy = CreateInstance<SkillDamageFlow>();
            foreach (var stage in config.GetStageEntries())
                copy.stages.Add(new Stage { id = stage.id, label = stage.label, kind = stage.kind,
                    formula = stage.formula, conditionChance = stage.conditionChance, markCritical = stage.markCritical });
            return SavePrivateDamageFlow(copy, path);
        }

        private static SkillDamageFlow SavePrivateDamageFlow(SkillDamageFlow copy, string path)
        {
            path = AssetDatabase.GenerateUniqueAssetPath(path);
            copy.ownsFormulas = true;
            copy.generatedType = "";
            AssetDatabase.CreateAsset(copy, path);
            try
            {
                var formulas = new Dictionary<SkillFormula, SkillFormula>();
                SkillFormula Local(SkillFormula source)
                {
                    if (!source) return null;
                    if (!formulas.TryGetValue(source, out var local))
                    {
                        local = EmbedFormulaCopy(copy, source);
                        formulas.Add(source, local);
                    }
                    return local;
                }
                foreach (var stage in copy.stages)
                {
                    stage.formula = Local(stage.formula);
                    stage.conditionChance = Local(stage.conditionChance);
                }
                EditorUtility.SetDirty(copy);
                AssetDatabase.SaveAssetIfDirty(copy);
                return copy;
            }
            catch
            {
                if (AssetDatabase.GetAssetPath(copy) == path) AssetDatabase.DeleteAsset(path);
                throw;
            }
        }

        private static SkillFormula EmbedFormulaCopy(SkillDamageFlow flow, SkillFormula source)
        {
            MasterGraphWindow.CloseIfEditing(source);
            var copy = Instantiate(source);
            copy.name = source.name;
            AssetDatabase.AddObjectToAsset(copy, flow);
            return copy;
        }

        private static bool CanMoveStage(List<Stage> stages, int index, int direction)
        {
            int other = index + direction;
            if (index <= 0 || index >= stages.Count - 1 || other <= 0 || other >= stages.Count - 1) return false;
            var before = stages[direction > 0 ? index : other];
            var after = stages[direction > 0 ? other : index];
            return before != null && after != null &&
                !(before.kind == Kind.HitChance && (after.kind == Kind.Shield || after.kind == Kind.Vulnerability));
        }

        private static void MoveStage(SkillDamageFlow flow, int index, int direction)
        {
            EditDamageFlow(flow, () =>
            {
                var stage = flow.stages[index];
                flow.stages.RemoveAt(index);
                flow.stages.Insert(index + direction, stage);
            });
            GUIUtility.ExitGUI();
        }

        private void ShowAddStageMenu(SkillDamageFlow flow)
        {
            var menu = new GenericMenu();
            void Item(Kind kind, string title, bool showCondition = false)
            {
                if (kind != Kind.ModifyDamage && flow.stages.Any(s => s != null && s.kind == kind))
                {
                    menu.AddDisabledItem(new GUIContent(title));
                    return;
                }
                menu.AddItem(new GUIContent(title), false, () =>
                {
                    int index = flow.stages.FindIndex(s => s != null && (s.kind == Kind.ApplyHealth ||
                        kind == Kind.HitChance && (s.kind == Kind.Vulnerability || s.kind == Kind.Shield)));
                    var added = new Stage { id = Guid.NewGuid().ToString("N"), label = StageLabel(kind), kind = kind };
                    EditDamageFlow(flow, () => flow.stages.Insert(index >= 0 ? index : flow.stages.Count, added));
                    if (showCondition) editingStageCondition = added.id;
                    Repaint();
                });
            }
            Item(Kind.HitChance, StageLabel(Kind.HitChance));
            Item(Kind.SegmentShare, StageLabel(Kind.SegmentShare));
            Item(Kind.ModifyDamage, "数值修正/每次执行");
            Item(Kind.ModifyDamage, "数值修正/概率触发（如暴击、格挡）", true);
            Item(Kind.Vulnerability, StageLabel(Kind.Vulnerability));
            Item(Kind.Shield, StageLabel(Kind.Shield));
            menu.ShowAsContext();
        }
    }
}
