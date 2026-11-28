using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;

namespace SoftKitty
{
    public partial class SkillWorkbench
    {
        private static string BattleTargetDefault => SkillTargetRule.DistanceDefault
            ? "通用默认 · " + SkillTargetRule.DistanceDefault.name : "缺少通用选目标规则";

        // Branches forward the incoming entities. Selection only replaces SelectedTarget.
        // Contact and settlement events start a new context with the victim as Target.
        internal static string TargetSourceText(GraphObject skill, NodeBase owner, ILookup<string, NodeBase> sources, bool selected)
        {
            var descriptions = new List<string>();
            var visited = new HashSet<NodeBase>();
            var pending = new Queue<NodeBase>();
            void TraceInputs(NodeBase node)
            {
                for (int port = 0; port < node.inputPort.Count; port++)
                    foreach (var parent in sources[node.Uid + "#" + port]) pending.Enqueue(parent);
            }
            if (owner is Trigger || owner is Root) pending.Enqueue(skill.RootSet);
            else TraceInputs(owner);
            while (pending.Count > 0)
            {
                var parent = pending.Dequeue();
                if (!visited.Add(parent)) continue;
                if (parent is Root)
                    descriptions.Add(selected ? "这条施法入口没有执行「选择目标」动作" : skill.castWithoutTarget ? "直接出招，本次没有主目标" : skill.primaryTargetRule ? "「" + skill.primaryTargetRule.name + "」选出的第一人" : BattleTargetDefault);
                else if (parent is Action action && action.ClassName == "SelectTarget" && selected)
                    descriptions.Add(SelectionDescription(action));
                else if (parent is Action hit && hit.ClassName != "SelectTarget" && IsHitSource(hit, skill))
                    descriptions.Add(selected ? hit.Uid + " 命中后尚未重新选目标" :
                        hit.EmitsSettledHit ? hit.Uid + " 刚判定命中的角色" :
                        (hit.ClassName == "BoneHitbox" ? "骨骼命中盒 " : hit.ClassName == "OriginalSkillVisual" && !SkillProjectile.IsLaunch(hit) ? "轨道特效 " : "投射物 ") +
                        hit.Uid + " 刚碰到的角色");
                else TraceInputs(parent);
            }
            return descriptions.Count == 0 ? "未找到触发此动作的连线" : string.Join(" / ", descriptions.Distinct());
        }

        private static string SelectionDescription(Action action)
        {
            var rule = action.EffectiveSelection;
            if (rule == null) return action.Uid + " 尚未配置选目标规则";
            var parts = new List<string> { action.Uid + (rule.sceneEnemies ? " 从场上敌人中选" : " 从本次施法名单中选") };
            if (rule.filters.Count > 0) parts.Add(string.Join(" 且 ", rule.filters.Select(FilterDescription)));
            if (rule.priorities.Count > 0) parts.Add(string.Join(" → ", rule.priorities.Select(p => p?.Label ?? "缺失排序规则")));
            parts.Add($"最多 {rule.Limit} 人，此处取当前选中的那一人");
            return string.Join("，", parts) + "。";
        }

        private static string FilterDescription(TargetFilter filter) => filter switch {
            TargetInRadius radius => $"距离 {radius.radius:0.##} 米以内",
            TargetLowHealth health => $"生命比例 ≤ {health.percent:0.##}%",
            _ => filter?.Label ?? "缺失筛选条件"
        };

        private void DrawCastTargetRulePicker(SkillTargetRule current, System.Action<SkillTargetRule> select)
        {
            const string label = "施法选目标规则";
            using (new SkillFieldHelp.Row(label, "施法前按此规则筛选目标并排序。通用默认从近到远选存活敌人，人数上限在本技能填写。选用其他共用规则时，人数上限取自规则资产。"))
            {
                var field = EditorGUI.PrefixLabel(EditorGUILayout.GetControlRect(), new GUIContent(label));
                var evt = Event.current;
                if (field.Contains(evt.mousePosition) && (evt.type == EventType.DragUpdated || evt.type == EventType.DragPerform)
                    && DragAndDrop.objectReferences.Length == 1 && DragAndDrop.objectReferences[0] is SkillTargetRule dragged)
                {
                    DragAndDrop.visualMode = DragAndDropVisualMode.Link;
                    if (evt.type == EventType.DragPerform)
                    {
                        DragAndDrop.AcceptDrag();
                        if (dragged != current) select(dragged);
                    }
                    evt.Use();
                }
                if (EditorGUI.DropdownButton(field, new GUIContent(current ? current.name : BattleTargetDefault), FocusType.Keyboard))
                {
                    var menu = new GenericMenu();
                    menu.AddItem(new GUIContent(BattleTargetDefault), !current, () => select(null));
                    menu.AddSeparator("");
                    var rules = AssetDatabase.FindAssets("t:SkillTargetRule")
                        .Select(AssetDatabase.GUIDToAssetPath).OrderBy(path => path, StringComparer.Ordinal)
                        .Select(AssetDatabase.LoadAssetAtPath<SkillTargetRule>).Where(rule => rule);
                    foreach (var group in rules.GroupBy(rule => rule.name))
                    {
                        bool duplicate = group.Count() > 1;
                        foreach (var rule in group)
                        {
                            string item = duplicate ? AssetDatabase.GetAssetPath(rule) : rule.name;
                            menu.AddItem(new GUIContent(item), rule == current, () => select(rule));
                        }
                    }
                    menu.DropDown(field);
                }
            }
        }

        private void DrawRuleReference(Action node = null)
        {
            bool entry = node == null;
            var current = entry ? graph.primaryTargetRule : node.selectionRuleAsset;
            void BindRule(SkillTargetRule value) => Change(() =>
            {
                if (entry) graph.primaryTargetRule = value;
                else node.selectionRuleAsset = value;
            });
            if (entry)
                DrawCastTargetRulePicker(current, BindRule);
            else
            {
                var picked = (SkillTargetRule)SkillFieldHelp.ObjectField("共用选目标规则", current, typeof(SkillTargetRule), false,
                    "这个动作执行时按引用的规则重新挑人。清空后使用节点原有的规则。");
                if (picked != current) { BindRule(picked); current = picked; }
            }
            var ruleAsset = entry ? graph.EffectiveTargetRule : current;
            if (entry && ruleAsset && ruleAsset.settings != null)
            {
                EditorGUILayout.LabelField($"本次施法最多选 {graph.CastTargetLimit} 人，排序后的第 1 人是主目标。无人符合时，本次不施放。", EditorStyles.wordWrappedLabel);
                if (timelineTrialSkill == graph && lastReceiver)
                    EditorGUILayout.LabelField("上次试放的主目标", PreviewActorName(lastReceiver) + " · " + lastReceiver.mData?.CombatRandomId);
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                if (!current && GUILayout.Button(entry || node.selectionRules == null ? "新建选目标规则" : "将节点规则另存为共用规则"))
                {
                    string path = EditorUtility.SaveFilePanelInProject("新建选目标规则", "选目标规则", "asset", "选择共用规则的保存位置。");
                    if (!string.IsNullOrEmpty(path))
                    {
                        var created = CreateInstance<SkillTargetRule>();
                        if (!entry && node.selectionRules != null)
                            created.settings = JsonUtility.FromJson<SkillTargetSelection>(JsonUtility.ToJson(node.selectionRules));
                        AssetDatabase.CreateAsset(created, AssetDatabase.GenerateUniqueAssetPath(path));
                        if (AssetDatabase.Contains(created)) { BindRule(created); current = ruleAsset = created; }
                        else DestroyImmediate(created);
                    }
                }
                if (ruleAsset && GUILayout.Button("打开共用规则")) EditorUtility.OpenPropertyEditor(ruleAsset);
            }
            if (!current && !entry) return;
            var rule = ruleAsset ? ruleAsset.settings : null;
            if (rule == null) { EditorGUILayout.HelpBox("这份规则缺少选目标设置。", MessageType.Warning); return; }
            EditorGUILayout.LabelField("从哪里选", rule.sceneEnemies ? "施法者所在场景中的敌方角色" : "战斗提供的候选名单");
            EditorGUILayout.LabelField("筛选条件", rule.filters.Count == 0 ? "所有候选者" : string.Join(" 且 ", rule.filters.Select(FilterDescription)), EditorStyles.wordWrappedLabel);
            var order = rule.priorities.Select(p => entry && p is TargetNearest ? "离施法者最近" : p?.Label ?? "缺失排序规则")
                .Concat(new[] { "并列时按战斗实体标识" });
            EditorGUILayout.LabelField("选择顺序", string.Join(" → ", order), EditorStyles.wordWrappedLabel);
            if (entry && !current)
            {
                int limit = Mathf.Max(1, SkillFieldHelp.DelayedIntField("最多选几个", graph.CastTargetLimit,
                    "通用规则先将合格目标排序，再取前几人。填 1 只取最近的一人，填 2 取最近的两人。"));
                if (limit != graph.CastTargetLimit) Change(() => graph.castTargetLimit = limit);
            }
            else if (!entry) EditorGUILayout.LabelField("最多选几个", rule.Limit.ToString());
        }

        private void DrawTargetSelection(Action action)
        {
            EditorGUILayout.LabelField("选目标规则", EditorStyles.boldLabel);
            DrawRuleReference(action);
            if (action.selectionRuleAsset) return;
            var rules = action.selectionRules;
            if (rules == null)
            {
                if (GUILayout.Button("配置选择目标")) Change(() => action.selectionRules = new SkillTargetSelection());
                return;
            }
            using (var asset = new SerializedObject(graph))
            {
                var actions = asset.FindProperty("RootSet.Actions");
                var config = actions.GetArrayElementAtIndex(graph.RootSet.Actions.IndexOf(action)).FindPropertyRelative("selectionRules");
                DrawRuleSettings(rules, config, Change);
                asset.ApplyModifiedProperties();
            }
            EditorGUILayout.LabelField("无候选目标时，本分支结束。", EditorStyles.wordWrappedMiniLabel);
        }

        internal static void DrawRuleSettings(SkillTargetSelection rules, SerializedProperty config, System.Action<System.Action> change)
        {
            int limit = Mathf.Max(1, SkillFieldHelp.DelayedIntField("最多选几个", rules.Limit,
                "先筛选，再排序，最后取前几人。用在技能入口时第一人是主目标。用在「选择目标」动作时，对每个入选角色执行一次后续动作。"));
            if (limit != rules.Limit) change(() => rules.maxTargets = limit);
            var pool = SkillFieldHelp.Popup("候选范围", rules.sceneEnemies ? 1 : 0,
                new[] { "本次施法目标名单", "当前场景敌方实体" },
                "当前场景用施法者的 friendly / hostile 标签识别对方。投射物接触后距离从接触点计算，其他情况从施法者计算。");
            if ((pool == 1) != rules.sceneEnemies) change(() => rules.sceneEnemies = pool == 1);
            DrawRuleList("筛选条件 · 全部满足（AND）", rules.filters, config.FindPropertyRelative("filters"), false, change);
            DrawRuleList("排序优先级 · 并列时看下一项", rules.priorities, config.FindPropertyRelative("priorities"), true, change);
        }

        private static void DrawRuleList<T>(string heading, List<T> list, SerializedProperty property, bool ordered, System.Action<System.Action> change) where T : TargetRule
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField(heading, EditorStyles.boldLabel);
                SkillFieldHelp.Button(heading, ordered ? "先比较第一项，仅在相等时比较下一项。全部并列时按战斗实体标识决定。" :
                    "候选者必须通过这里的每个条件。空列表允许全部候选。只有实际接触到的实体才会计入投射物命中记录。");
            }
            for (int i = 0; i < list.Count; i++)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.LabelField((ordered ? (i + 1) + ". " : "") + (list[i]?.Label ?? "缺失规则类型"));
                    if (ordered && i > 0 && GUILayout.Button("上移", GUILayout.Width(42)))
                    {
                        int row = i;
                        change(() => { var item = list[row]; list.RemoveAt(row); list.Insert(row - 1, item); });
                        GUIUtility.ExitGUI();
                    }
                    if (GUILayout.Button("移除", GUILayout.Width(44)))
                    {
                        int row = i;
                        change(() => list.RemoveAt(row));
                        GUIUtility.ExitGUI();
                    }
                }
                var field = property.GetArrayElementAtIndex(i).Copy();
                var end = field.GetEndProperty();
                if (field.NextVisible(true))
                    while (!SerializedProperty.EqualContents(field, end))
                    {
                        var info = list[i]?.GetType().GetField(field.name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                        string label = info?.GetCustomAttribute<InspectorNameAttribute>()?.displayName ?? field.displayName;
                        EditorGUILayout.PropertyField(field, new GUIContent(label, field.tooltip), true);
                        if (!field.NextVisible(false)) break;
                    }
            }
            if (GUILayout.Button(ordered ? "添加排序优先级" : "添加 AND 条件"))
            {
                var menu = new GenericMenu();
                foreach (var type in TypeCache.GetTypesDerivedFrom<T>().Where(t => !t.IsAbstract && t.IsSerializable && t.GetConstructor(Type.EmptyTypes) != null)
                             .OrderBy(t => t.Name, StringComparer.Ordinal))
                {
                    var item = (T)Activator.CreateInstance(type);
                    menu.AddItem(new GUIContent(item.Label), false, () => change(() => list.Add(item)));
                }
                menu.ShowAsContext();
            }
        }
    }

    [CustomEditor(typeof(SkillTargetRule))]
    internal sealed class SkillTargetRuleEditor : Editor
    {
        public override void OnInspectorGUI()
        {
            var asset = (SkillTargetRule)target;
            serializedObject.Update();
            SkillWorkbench.DrawRuleSettings(asset.settings, serializedObject.FindProperty("settings"), write =>
            {
                Undo.RegisterCompleteObjectUndo(asset, "编辑共用选目标规则");
                write();
                EditorUtility.SetDirty(asset);
                Repaint();
            });
            serializedObject.ApplyModifiedProperties();
        }
    }
}
