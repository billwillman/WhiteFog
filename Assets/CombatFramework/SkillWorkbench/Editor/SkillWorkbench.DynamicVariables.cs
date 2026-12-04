using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using UnityEditor;
using UnityEngine;

namespace SoftKitty
{
    public partial class SkillWorkbench
    {
        private sealed class VariableNameDraft
        {
            public string key;
        }

        private static readonly ConditionalWeakTable<SkillDynamicVariableDef, VariableNameDraft> variableNameDrafts = new();

        internal static string VariableNameIssue(string key, IEnumerable<SkillDynamicVariableDef> others,
            IEnumerable<SkillLevelTable> tables)
        {
            if (string.IsNullOrWhiteSpace(key)) return "变量名不能为空。";
            if (SkillDynamicVariables.IsReservedKey(key, false)) return "变量名是系统保留字。";
            if (others.Any(v => v != null && v.uid == key)) return "变量名重复。";
            if (tables.Any(t => t && t.rows.Any(r => r.fields.Any(f => f.key == key))))
                return "变量名与已绑定等级表的列重名。";
            return null;
        }

        private static float DrawVariableValue(float value, SkillDynamicVariableType type)
        {
            switch (type)
            {
                case SkillDynamicVariableType.Bool: return EditorGUILayout.Toggle(value != 0, GUILayout.MinWidth(18)) ? 1f : 0f;
                case SkillDynamicVariableType.Int:
                    return Mathf.Clamp(EditorGUILayout.DelayedIntField((int)SkillDynamicVariableDef.Normalize(type, value)),
                        -SkillDynamicVariableDef.MaxExactFloatInt, SkillDynamicVariableDef.MaxExactFloatInt);
                default: return EditorGUILayout.DelayedFloatField(value);
            }
        }

        private static VariableClass[] VariableReferences(GraphObject graph, string key)
            => string.IsNullOrWhiteSpace(key) ? Array.Empty<VariableClass>() :
                graph?.RootSet?.Variables.Where(v => v.Type == VariableType.DynamicVariable && v.VariableUid == key).ToArray()
                    ?? Array.Empty<VariableClass>();

        internal static void RenameVariableReferences(GraphObject graph, OverTimeEffect effect, string oldKey, string newKey)
        {
            foreach (var node in VariableReferences(graph, oldKey)) node.VariableUid = newKey;
            if (effect == null || string.IsNullOrWhiteSpace(oldKey)) return;
            if (effect.durationVariableUid == oldKey) effect.durationVariableUid = newKey;
            foreach (var mod in effect.attributeModifiers)
                if (mod != null && mod.variableUid == oldKey) mod.variableUid = newKey;
        }

        private static void DrawVariableDeclarations(List<SkillDynamicVariableDef> defs, GraphObject graph,
            IEnumerable<SkillLevelTable> tables, System.Action<System.Action> change, OverTimeEffect effect = null, bool sharedGraph = false)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField("动态变量（DynamicVariables）", EditorStyles.boldLabel);
                SkillFieldHelp.Button("动态变量（DynamicVariables）",
                    "声明本配置允许外部传入的实例变量（Float / Int / Bool）及默认值。\n" +
                    "• 主动技能在「施加状态」动作中可按声明勾填本次传入值；\n" +
                    "• 被动技能在挂载槽位（Preview 或代码 Equip）中可传入槽位专属值；\n" +
                    "• 图内条件、动作与公式通过动态变量（DynamicVariable）按名读取当前实例值。");
            }
            for (int i = 0; i < defs.Count; i++)
            {
                var def = defs[i];
                if (def == null) continue;
                var others = defs.Where(d => d != def);
                var references = VariableReferences(graph, def.uid);
                var draft = variableNameDrafts.GetValue(def, _ => new VariableNameDraft());
                string key;
                SkillDynamicVariableType type;
                float value;
                bool remove;
                using (new EditorGUILayout.HorizontalScope())
                {
                    key = EditorGUILayout.DelayedTextField(draft.key ?? def.uid).Trim();
                    type = (SkillDynamicVariableType)EditorGUILayout.EnumPopup(def.type, GUILayout.Width(72));
                    value = DrawVariableValue(def.defaultValue, type);
                    remove = GUILayout.Button("移除", GUILayout.Width(48));
                }
                string issue = VariableNameIssue(key, others, tables);
                draft.key = issue != null && key != def.uid ? key : null;
                if (issue != null) EditorGUILayout.HelpBox(issue, MessageType.Warning);
                if (key != def.uid && issue == null && sharedGraph && references.Length > 0)
                {
                    EditorGUILayout.HelpBox("共用图仍引用此变量。可复制成专用图后改名。节点 " +
                        string.Join("、", references.Select(v => v.Uid)), MessageType.Warning);
                    draft.key = key;
                    key = def.uid;
                }
                if ((key != def.uid && issue == null) || type != def.type || value != def.defaultValue)
                {
                    change(() =>
                    {
                        if (key != def.uid && issue == null)
                        {
                            RenameVariableReferences(sharedGraph ? null : graph, effect, def.uid, key);
                            def.uid = key;
                        }
                        def.type = type;
                        def.defaultValue = SkillDynamicVariableDef.Normalize(type, value);
                    });
                }
                if (!remove) continue;
                var users = references.Select(v => "节点 " + v.Uid).ToList();
                if (effect != null && !string.IsNullOrEmpty(def.uid))
                {
                    if (effect.durationVariableUid == def.uid) users.Add("持续时长变量");
                    users.AddRange(effect.attributeModifiers.Where(m => m != null && m.variableUid == def.uid)
                        .Select(m => "状态期属性修正 " + m.attributeUid));
                }
                if (users.Count != 0 && !EditorUtility.DisplayDialog("变量仍有引用",
                    "读取位置：" + string.Join("、", users), "移除声明", "保留声明")) continue;
                change(() => defs.RemoveAt(i));
                break;
            }
            if (GUILayout.Button("＋ 添加变量")) change(() => defs.Add(new SkillDynamicVariableDef()));
        }

        private static IEnumerable<SkillDynamicVariableDef> BuffInputs(OverTimeEffect effect)
        {
            var definitions = effect.DeclaredVariables ?? new List<SkillDynamicVariableDef>();
            return definitions.Where(d => d != null && !SkillDynamicVariables.IsReservedKey(d.uid, false))
                .Concat((effect.DynamicVariables ?? new List<DynamicFloat>())
                    .Where(v => v != null && !SkillDynamicVariables.IsReservedKey(v.uid, false) &&
                        !definitions.Any(d => d != null && d.uid == v.uid))
                    .Select(v => new SkillDynamicVariableDef { uid = v.uid, defaultValue = v.value }))
                .GroupBy(d => d.uid).Select(g => g.First());
        }

        private static void DrawVariableOverrides(IEnumerable<SkillDynamicVariableDef> definitions,
            List<SkillDynamicVariableOverride> overrides, System.Action<System.Action> change)
        {
            var defs = definitions.Where(d => d != null && !SkillDynamicVariables.IsReservedKey(d.uid, false))
                .GroupBy(d => d.uid).Select(g => g.First()).ToArray();
            if (defs.Length == 0) return;
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField("传入变量", EditorStyles.boldLabel);
                SkillFieldHelp.Button("传入变量",
                    "按目标 Buff 或被动技能声明的变量填写本次实例值。\n" +
                    "• 勾选「本次传入」时使用右侧填写的值（显式传入 0 或 False 同样生效）；\n" +
                    "• 不勾选时跟随定义页声明的默认值，不会修改公共资产。");
            }
            var missing = overrides?.Where(v => v != null && v.enabled && !defs.Any(d => d.uid == v.uid))
                .Select(v => v.uid).Distinct().ToArray();
            if (missing?.Length > 0)
                EditorGUILayout.HelpBox("已存传值缺少同名声明：" + string.Join("、", missing), MessageType.Warning);
            foreach (var def in defs)
            {
                var current = overrides?.FindLast(v => v != null && v.uid == def.uid);
                bool wasEnabled = current?.enabled == true;
                using var row = new EditorGUILayout.HorizontalScope();
                string display = def.type == SkillDynamicVariableType.Bool ? (def.defaultValue != 0 ? "True" : "False") : def.defaultValue.ToString("G");
                EditorGUILayout.LabelField($"{def.uid} · {def.type} · {display}", GUILayout.MinWidth(75));
                bool enabled = GUILayout.Toggle(wasEnabled, "本次传入");
                float old = current?.value ?? def.defaultValue;
                float value = old;
                if (enabled) value = DrawVariableValue(old, def.type);
                else GUILayout.Label("使用默认值");
                if (enabled == wasEnabled && value == old) continue;
                change(() =>
                {
                    if (current == null) overrides.Add(new SkillDynamicVariableOverride { uid = def.uid, value = value, enabled = enabled });
                    else { current.enabled = enabled; current.value = value; }
                });
            }
        }

        internal static void DrawBuffOverrides(GraphObject owner, Action action, System.Action<System.Action> change)
        {
            if (action.ClassName != "OverTimeEffect" || action.IntValues.Count == 0 ||
                action.IntValues[0] != (int)OverTimeEffectAction.actions.Add_Effect || action.inputPort.Count <= 2) return;
            var id = owner.RootSet.Variables.Find(v => v.Type == VariableType.Constant && action.inputPort[2].uid.Contains(v.Uid + "#0"));
            if (id == null || GameManager.GetOverTimeEffect(Mathf.FloorToInt(id.Constant)) is not OverTimeEffect effect) return;
            var list = action.buffVariableOverrides ?? new List<SkillDynamicVariableOverride>();
            DrawVariableOverrides(BuffInputs(effect), list, write => change(() =>
            {
                action.buffVariableOverrides = list;
                write();
            }));
        }

        private static bool GraphUsesFormula(GraphObject owner, SkillFormula formula)
            => owner && formula && owner.RootSet != null && owner.RootSet.Actions.Any(a =>
                a != null && a.ClassName == "FormulaImpact" && a.calculation != null &&
                a.calculation.ActiveStages().Any(s => s.formula == formula));

        internal static void DrawDeclaredVariablePicker(GraphObject graph, VariableClass node,
            System.Action<string> select)
        {
            if (!graph || (node.Type != VariableType.Constant && node.Type != VariableType.DynamicVariable)) return;
            IEnumerable<SkillDynamicVariableDef> choices;
            if (graph is PassiveSkillGraph passive)
                choices = passive.dynamicVariables;
            else if (graph is SkillFormula formula)
            {
                var fromPassives = Resources.FindObjectsOfTypeAll<SkillWorkbench>()
                    .Select(w => w.graph as PassiveSkillGraph)
                    .Where(p => GraphUsesFormula(p, formula))
                    .SelectMany(p => p.dynamicVariables);
                var fromBuffs = GameManager.OverTimeEffectData?.overTimeEffects
                    .Where(e => e.DesignGraph is GraphObject dg && GraphUsesFormula(dg, formula))
                    .SelectMany(BuffInputs) ?? Enumerable.Empty<SkillDynamicVariableDef>();
                choices = fromPassives.Concat(fromBuffs);
            }
            else
                choices = GameManager.OverTimeEffectData?.overTimeEffects.Where(e => e.DesignGraph == graph)
                    .SelectMany(BuffInputs);
            if (choices == null) return;
            var defs = choices.Where(d => d != null && !SkillDynamicVariables.IsReservedKey(d.uid, false))
                .GroupBy(d => d.uid).Select(g => g.First()).ToArray();
            if (defs.Length == 0) return;
            int current = node.Type == VariableType.DynamicVariable
                ? Array.FindIndex(defs, d => d.uid == node.VariableUid) + 1
                : 0;
            string header = node.Type == VariableType.DynamicVariable && current == 0 && !string.IsNullOrEmpty(node.VariableUid)
                ? "当前：" + node.VariableUid
                : "选择已声明变量";
            var labels = defs.Select(d => $"{d.uid} ({d.type})").Prepend(header).ToArray();
            int picked = EditorGUILayout.Popup("读取已声明变量", current, labels);
            if (picked > 0 && picked != current) select(defs[picked - 1].uid);
        }

        internal static void EditGraphVariables(GraphObject graph, System.Action write)
        {
            Undo.RegisterCompleteObjectUndo(graph, "编辑动态变量引用");
            write();
            graph.InvalidateCompiledGraph();
            EditorUtility.SetDirty(graph);
            if (graph.autoSave) graph.pendingSave = true;
        }

        private static string VariablePopup(string label, string current, IEnumerable<string> available, string fallback, string help = null)
        {
            current ??= "";
            var keys = available.Where(k => !SkillDynamicVariables.IsReservedKey(k, false)).Distinct().Prepend("").ToList();
            if (!keys.Contains(current)) keys.Add(current);
            var options = keys.Select(k => k.Length == 0 ? fallback : !available.Contains(k) ? k + "（缺少声明）" : k).ToArray();
            int picked = help == null
                ? EditorGUILayout.Popup(label, keys.IndexOf(current), options)
                : SkillFieldHelp.Popup(label, keys.IndexOf(current), options, help);
            return picked >= 0 ? keys[picked] : current;
        }

        private static void DrawBuffVariables(OverTimeEffectObject db, OverTimeEffect effect, GraphObject graph)
        {
            bool shared = graph && db.overTimeEffects.Count(e => e.DesignGraph == graph) > 1;
            void ChangeBuff(System.Action write)
            {
                Undo.RegisterCompleteObjectUndo(db, "编辑 Buff 动态变量");
                if (graph && !shared) EditGraphVariables(graph, write);
                else write();
                MarkBuffDirty(db);
            }

            DrawVariableDeclarations(effect.DeclaredVariables, graph, graph ? BoundLevelTables(graph) :
                Enumerable.Empty<SkillLevelTable>(), ChangeBuff, effect, shared);
            foreach (var old in effect.DynamicVariables.ToArray())
            {
                if (old == null || SkillDynamicVariables.IsReservedKey(old.uid, false)) continue;
                using var row = new EditorGUILayout.HorizontalScope();
                EditorGUILayout.LabelField("旧参数 · " + old.uid, old.value.ToString("G"));
                if (effect.DeclaredVariables.Any(d => d != null && d.uid == old.uid)) continue;
                using var disabled = new EditorGUI.DisabledScope(graph &&
                    VariableNameIssue(old.uid, effect.DeclaredVariables, BoundLevelTables(graph)) != null);
                if (GUILayout.Button("纳入声明"))
                    ChangeBuff(() =>
                    {
                        effect.DeclaredVariables.Add(new SkillDynamicVariableDef { uid = old.uid, defaultValue = old.value });
                        effect.DynamicVariables.Remove(old);
                    });
            }

            var numbers = effect.DeclaredVariables.Where(d => d != null && d.type != SkillDynamicVariableType.Bool).Select(d => d.uid).ToArray();
            if (!effect.permanent)
            {
                string duration = VariablePopup("持续时长变量", effect.durationVariableUid, numbers, "使用固定持续时间",
                    "可选绑定一个已声明的数值变量作为本次施加的持续时间（秒）。有效值 > 0 时优先生效，例如一阳指不同阶段分别传入 2 秒或 3 秒阳火。");
                if (duration != (effect.durationVariableUid ?? "")) ChangeBuff(() => effect.durationVariableUid = duration);
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField("状态期属性修正", EditorStyles.boldLabel);
                SkillFieldHelp.Button("状态期属性修正",
                    "状态存续期间对受术者数值属性施加临时修正（如阳火减攻 atk · Multiply · 读取 attackRatio）。\n" +
                    "• 每层独立实例下，各层独立挂接并在该层驱散、替换或到期当帧精准移除；\n" +
                    "• 单层或共用层数下按层数合并，状态移除当帧清理。");
            }
            var attributes = GameManager.AttributeData.AttributeList.Where(a => !a.stringValue).Select(a => a.uid).ToArray();
            for (int i = 0; i < effect.attributeModifiers.Count; i++)
            {
                var mod = effect.attributeModifiers[i];
                if (mod == null) continue;
                using var box = new EditorGUILayout.VerticalScope(EditorStyles.helpBox);
                string attr = VariablePopup("属性 UID", mod.attributeUid, attributes, "选择数值属性");
                bool multiply = EditorGUILayout.Popup("修正方式", mod.operation == BasicMathFunction.Add ? 1 : 0, new[] { "Multiply", "Add" }) == 0;
                bool read = EditorGUILayout.Popup("取值方式", mod.readVariable ? 0 : 1, new[] { "读取变量", "固定常数" }) == 0;
                string key = read ? VariablePopup("变量", mod.variableUid, effect.DeclaredVariables.Where(d => d != null).Select(d => d.uid), "选择变量") : mod.variableUid;
                float value = read && !string.IsNullOrEmpty(key) ? mod.constantValue : EditorGUILayout.DelayedFloatField("常数", mod.constantValue);
                var op = multiply ? BasicMathFunction.Multiply : BasicMathFunction.Add;
                if (attr != mod.attributeUid || op != mod.operation || read != mod.readVariable || key != mod.variableUid || value != mod.constantValue)
                    ChangeBuff(() => { mod.attributeUid = attr; mod.operation = op; mod.readVariable = read; mod.variableUid = key; mod.constantValue = value; });
                if (!GUILayout.Button("移除修正")) continue;
                ChangeBuff(() => effect.attributeModifiers.RemoveAt(i));
                break;
            }
            if (GUILayout.Button("添加修正")) ChangeBuff(() => effect.attributeModifiers.Add(new BuffAttributeModifier()));
        }
    }
}
