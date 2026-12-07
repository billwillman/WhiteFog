using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace SoftKitty
{
    public partial class SkillWorkbench
    {
        private int formulaSampleLevel = 1;
        private static readonly (string key, GUIContent title, float scale)[] LevelColumns =
        {
            ("ratio", new GUIContent("攻击倍率（倍）", "0.55 表示最终攻击的 55%"), 1f),
            ("flat", new GUIContent("固定加值", "计算整招伤害时，加在攻击乘倍率之后的点数"), 1f),
            ("accuracy", new GUIContent("基础命中率（%）", "95 表示 95%"), 100f),
            ("agiFactor", new GUIContent("身法修正（百分点）", "双方每相差 1 点身法，命中率变化的百分点"), 100f)
        };

        private static IEnumerable<SkillLevelTable> BoundLevelTables(GraphObject skill)
        {
            if (!skill || skill.RootSet == null) return Enumerable.Empty<SkillLevelTable>();
            var tables = skill.RootSet.Actions.Where(a => a.ClassName == "FormulaImpact")
                .Select(a => a.calculation?.levels).Where(table => table);
            if (skill.skillLevelTable) tables = tables.Append(skill.skillLevelTable);
            if (skill is PassiveSkillGraph passive && passive.levels) tables = tables.Append(passive.levels);
            return tables.Distinct();
        }

        private static void SaveSkillAndLevels(GraphObject skill)
        {
            foreach (var table in BoundLevelTables(skill)) AssetDatabase.SaveAssetIfDirty(table);
            if (skill && skill.RootSet != null)
                foreach (var flow in skill.RootSet.Actions.Select(a => a.calculation?.ActiveFlow).Where(f => f && f.ownsFormulas).Distinct())
                    AssetDatabase.SaveAssetIfDirty(flow);
            OptimizeGraph(skill);
            RefreshSocketsBeforeSave(skill);
            AssetDatabase.SaveAssetIfDirty(skill);
        }

        private void DrawLevelTable(SkillLevelTable table)
        {
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.LabelField(new GUIContent("技能等级表 · " + table.name, AssetDatabase.GetAssetPath(table)), EditorStyles.boldLabel);
                    if (GUILayout.Button("新增一级", EditorStyles.miniButton, GUILayout.Width(68))) AddLevel(table);
                }

                if (table.rows.Count == 0)
                {
                    EditorGUILayout.HelpBox("等级表为空。点「新增一级」创建 1 级后，公式才能读取该级数值。", MessageType.Info);
                    return;
                }

                var keys = table.rows.SelectMany(row => row.fields).Select(field => field.key)
                    .Where(key => !string.IsNullOrWhiteSpace(key)).Distinct().ToList();
                var columns = LevelColumns.Where(col => keys.Contains(col.key)).ToList();
                foreach (string key in keys)
                    if (!columns.Exists(col => col.key == key)) columns.Add((key, new GUIContent(key), 1f));

                const float levelWidth = 48f;
                const float deleteWidth = 44f;
                Rect RowRect() => EditorGUILayout.GetControlRect(false, EditorGUIUtility.singleLineHeight,
                    GUILayout.MinWidth(levelWidth + columns.Count * 105f + deleteWidth));
                Rect Cell(Rect row, int index)
                {
                    if (index < 0) return new Rect(row.x, row.y, levelWidth, row.height);
                    float width = (row.width - levelWidth - deleteWidth) / columns.Count;
                    return new Rect(row.x + levelWidth + index * width, row.y, width - 5f, row.height);
                }

                var header = RowRect();
                EditorGUI.LabelField(Cell(header, -1), "等级", EditorStyles.miniBoldLabel);
                for (int i = 0; i < columns.Count; i++)
                {
                    var column = columns[i];
                    var rect = Cell(header, i);
                    var button = new Rect(rect.xMax - 22, rect.y, 22, rect.height);
                    rect.xMax = button.xMin;
                    EditorGUI.LabelField(rect, column.title, EditorStyles.miniBoldLabel);
                    SkillFieldHelp.Button(button, column.title.text, string.IsNullOrEmpty(column.title.tooltip)
                        ? "该等级自定义参数的值，公式可按字段名读取这一列。" : column.title.tooltip);
                }

                SkillLevelTable.Row toDelete = null;
                foreach (var level in table.rows.OrderBy(row => row.level))
                {
                    var row = RowRect();
                    EditorGUI.LabelField(Cell(row, -1), level.level + " 级");
                    for (int i = 0; i < columns.Count; i++)
                    {
                        var col = columns[i];
                        var field = level.fields.Find(f => f.key == col.key);
                        var rect = Cell(row, i);
                        if (field == null)
                        {
                            if (GUI.Button(rect, "补值", EditorStyles.miniButton))
                            {
                                Undo.RegisterCompleteObjectUndo(table, "补充等级数值");
                                level.fields.Add(new SkillLevelTable.Field { key = col.key });
                                EditorUtility.SetDirty(table);
                            }
                            continue;
                        }
                        EditorGUI.BeginChangeCheck();
                        float input = EditorGUI.FloatField(rect, field.value * col.scale);
                        if (EditorGUI.EndChangeCheck() && !float.IsNaN(input) && !float.IsInfinity(input))
                        {
                            Undo.RecordObject(table, "修改技能等级数值");
                            field.value = input / col.scale;
                            EditorUtility.SetDirty(table);
                        }
                    }
                    var deleteRect = new Rect(row.xMax - deleteWidth, row.y, deleteWidth, row.height);
                    var deleteLabel = new GUIContent("删除", $"删除这张等级表的 {level.level} 级，可撤销。其他等级保留原编号。");
                    if (GUI.Button(deleteRect, deleteLabel, EditorStyles.miniButton)) toDelete = level;
                }
                if (toDelete != null)
                {
                    Undo.RegisterCompleteObjectUndo(table, "删除技能等级");
                    table.rows.Remove(toDelete);
                    EditorUtility.SetDirty(table);
                }
            }
        }

        private static void AddLevel(SkillLevelTable table)
        {
            var last = table.rows.OrderBy(row => row.level).LastOrDefault();
            var next = new SkillLevelTable.Row();
            if (last != null)
            {
                next.level = last.level + 1;
                foreach (var field in last.fields)
                    next.fields.Add(new SkillLevelTable.Field { key = field.key, value = field.value });
            }
            else
            {
                foreach (var col in LevelColumns)
                    next.fields.Add(new SkillLevelTable.Field { key = col.key, value = col.key == "ratio" || col.key == "accuracy" ? 1f : 0f });
            }
            Undo.RegisterCompleteObjectUndo(table, "新增技能等级");
            table.rows.Add(next);
            EditorUtility.SetDirty(table);
        }

        private void DrawAttackCalculation(Action action)
        {
            var config = action.calculation;
            if (config == null)
            {
                if (GUILayout.Button("配置伤害结算")) Change(() => action.calculation = new SkillCalculation { mode = SkillCalculation.Mode.SharedFlow });
                return;
            }
            EditorGUILayout.LabelField("攻击公式与技能等级", EditorStyles.boldLabel);
            bool wasNative = config.EffectiveMode == SkillCalculation.Mode.NativeGraph;
            bool native = SkillFieldHelp.Popup("计算方式", wasNative ? 1 : 0, new[] { "技能伤害流程", "MCC 原生伤害图" }, "决定命中后使用配置的技能伤害流程，还是运行一张 MCC 原生伤害图。") == 1;
            if (native != wasNative)
                Change(() => config.SetMode(native ? SkillCalculation.Mode.NativeGraph : SkillCalculation.Mode.SharedFlow));
            if (!native && config.nativeGraph) EditorGUILayout.LabelField("已存 MCC 伤害图", config.nativeGraph.name + "（原生图模式生效）");
            if (native && config.ActiveFlow) EditorGUILayout.LabelField("已存伤害流程", config.ActiveFlow.name + "（技能伤害流程模式生效）");
            var table = (SkillLevelTable)SkillFieldHelp.ObjectField("技能等级表", config.levels, typeof(SkillLevelTable), false, "提供不同等级的攻击倍率、固定加值等参数。本动作按施放等级读取相应行。");
            if (table != config.levels) Change(() => config.levels = table);
            if (!config.levels && GUILayout.Button("新建本技能等级表"))
            {
                string path = GameSkillContentEditor.SaveAssetPath("新建技能等级表", graph.name + "_等级表", "asset", "选择保存位置");
                if (!string.IsNullOrEmpty(path))
                {
                    table = CreateInstance<SkillLevelTable>();
                    AssetDatabase.CreateAsset(table, AssetDatabase.GenerateUniqueAssetPath(path));
                    AddLevel(table);
                    AssetDatabase.SaveAssetIfDirty(table);
                    Change(() => config.levels = table);
                }
            }
            if (!native && table && table.rows.Count > 0)
            {
                var levels = table.rows.Select(row => row.level).Distinct().OrderBy(level => level).ToArray();
                if (!levels.Contains(formulaSampleLevel)) formulaSampleLevel = levels[0];
                formulaSampleLevel = SkillFieldHelp.IntPopup("公式试算等级", formulaSampleLevel,
                    levels.Select(level => level + " 级").ToArray(), levels, "选择在工作台试算公式时要读取哪一级的数值。");
            }
            if (native) DrawNativeDamageGraph(config);
            else DrawDamageFlow(config);
            if (native ? !config.nativeGraph || config.nativeGraph.RootSet == null :
                config.GetStageEntries()?.Any(s => s != null && s.kind == SkillDamageFlow.Kind.SegmentShare && config.IsStageEnabled(s.id)) != true)
            {
                if (config.segmentPercent != null && config.segmentPercent.Count > 0)
                    EditorGUILayout.LabelField("已存分段配置", "起始段 " + config.logicIndex + " · " + string.Join("、", config.segmentPercent.Select(v => v + "%"))
                        + (native ? "（绑定有效的原生伤害图后可编辑）" : "（启用分段环节后可编辑）"), EditorStyles.wordWrappedLabel);
                return;
            }
            int count = FormulaImpactAction.SegmentCount(action);
            if (native)
                EditorGUILayout.LabelField("每段执行一次原生图。本段序号与占比分别通过 hit.index、hit.share 传给图内节点。", EditorStyles.wordWrappedMiniLabel);
            if (!native)
            {
                bool independent = SkillFieldHelp.Toggle("独立命中段倍率", config.independentSegment, "启用后，每个逻辑段使用自己填写的倍率；关闭时，多段按整招伤害的占比分配。");
                if (independent != config.independentSegment) Change(() => config.independentSegment = independent);
            }
            if (config.independentSegment)
            {
                int index = Mathf.Max(1, SkillFieldHelp.DelayedIntField("起始逻辑段号", config.logicIndex, "给本动作的第一段命中指定编号。动作执行多段时后续段号依次递增，用于对照命中记录。"));
                if (index != config.logicIndex) Change(() => config.logicIndex = index);
                if (config.segmentPercent.Count != count && GUILayout.Button("匹配执行次数，保留已有倍率"))
                    Change(() => config.segmentPercent = Enumerable.Range(0, count)
                        .Select(i => i < config.segmentPercent.Count ? config.segmentPercent[i] : 0f).ToList());
            }
            else if (GUILayout.Button("按当前 " + count + " 段均分 100%"))
                Change(() => config.segmentPercent = Enumerable.Repeat(100f / count, count).ToList());
            for (int i = 0; i < config.segmentPercent.Count; i++)
            {
                int segment = i;
                float old = config.segmentPercent[i];
                string label = config.independentSegment ? "逻辑段 " + (config.logicIndex + i) + " 倍率（%）" : "第 " + (i + 1) + " 段占比（%）";
                float next = SkillFieldHelp.DelayedFloatField(label, old, config.independentSegment ? "这个逻辑段单独使用的倍率。100 表示按完整基础值计算，50 表示一半。" : "这段分到整招伤害的百分比。各段占比应合计 100%。");
                if (next != old) Change(() => config.segmentPercent[segment] = next);
            }
            try { config.ValidateShares(count); }
            catch (InvalidOperationException e) { EditorGUILayout.HelpBox(e.Message, MessageType.Warning); }
        }

        internal static SkillFormula CreateFormulaAsset(string path)
        {
            var formula = BlankFormula();
            AssetDatabase.CreateAsset(formula, AssetDatabase.GenerateUniqueAssetPath(path));
            return formula;
        }

        private static SkillFormula BlankFormula()
        {
            var formula = CreateInstance<SkillFormula>();
            formula.RootSet = EmptyRoot();
            var output = new VariableClass(formula.RootSet) { Type = VariableType.Constant };
            formula.RootSet.Variables.Add(output);
            formula.outputUid = output.Uid;
            return formula;
        }

        private void DrawFormulaSlot(string label, SkillFormula current, SkillLevelTable table,
            System.Action<SkillFormula> assign, SkillDamageFlow owner, string help)
        {
            SkillFormula Bind(SkillFormula value)
            {
                if (value && owner.ownsFormulas && AssetDatabase.GetAssetPath(value) != AssetDatabase.GetAssetPath(owner))
                    value = EmbedFormulaCopy(owner, value);
                EditDamageFlow(owner, () => assign(value));
                return value;
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                var next = (SkillFormula)SkillFieldHelp.ObjectField(label, current, typeof(SkillFormula), false, help);
                if (next != current) Bind(next);
                if (!current && GUILayout.Button("新建公式", GUILayout.Width(68)))
                {
                    SkillFormula created = null;
                    if (owner.ownsFormulas)
                    {
                        created = BlankFormula();
                        created.name = label;
                        AssetDatabase.AddObjectToAsset(created, owner);
                    }
                    else
                    {
                        string path = GameSkillContentEditor.SaveAssetPath("新建数值公式", owner.name + "_公式", "asset", "选择保存位置");
                        if (!string.IsNullOrEmpty(path)) created = CreateFormulaAsset(path);
                    }
                    if (created)
                    {
                        OpenFormulas(Bind(created), false);
                        GUIUtility.ExitGUI();
                    }
                }
                if (current)
                {
                    if (GUILayout.Button("看公式", GUILayout.Width(56)))
                    {
                        var editable = owner.ownsFormulas && AssetDatabase.GetAssetPath(current) != AssetDatabase.GetAssetPath(owner)
                            ? Bind(current) : current;
                        var row = table ? table.rows.Find(r => r.level == formulaSampleLevel) : null;
                        InspectStageFormula(editable, row);
                    }
                    if (GUILayout.Button("复制公式", GUILayout.Width(68)))
                    {
                        if (owner.ownsFormulas)
                        {
                            var copy = EmbedFormulaCopy(owner, current);
                            copy.name = current.name + "_副本";
                            Bind(copy);
                            return;
                        }
                        string path = GameSkillContentEditor.SaveAssetPath("保存公式副本", owner.name + "_" + current.name, "asset", "选择保存位置");
                        if (string.IsNullOrEmpty(path)) return;
                        MasterGraphWindow.CloseIfEditing(current);
                        AssetDatabase.SaveAssetIfDirty(current);
                        path = AssetDatabase.GenerateUniqueAssetPath(path);
                        var external = Instantiate(current);
                        AssetDatabase.CreateAsset(external, path);
                        Bind(external);
                    }
                }
            }
        }
    }
}
