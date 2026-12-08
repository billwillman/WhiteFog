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
            if (graph?.RootSet?.Actions != null && !string.IsNullOrWhiteSpace(oldKey))
            {
                foreach (var act in graph.RootSet.Actions)
                {
                    if (act == null) continue;
                    if (act.buffAddLayersVariableUid == oldKey) act.buffAddLayersVariableUid = newKey;
                    if (act.buffVariableOverrides != null)
                        foreach (var item in act.buffVariableOverrides)
                            if (item != null)
                            {
                                if (item.sourceVariableUid == oldKey) item.sourceVariableUid = newKey;
                                if (item.savedSourceVariableUid == oldKey) item.savedSourceVariableUid = newKey;
                            }
                    if (!(SkillProjectile.IsLaunch(act) || SkillProjectile.IsImpactLaunch(act))) continue;
                    var effective = SkillProjectile.For(act, graph).WithOverrides(act);
                    if (effective.orbitSpeedVariableUid == oldKey)
                    {
                        var updated = effective.Copy();
                        updated.orbitSpeedVariableUid = newKey;
                        act.SetProjectileOverride(SkillProjectile.Field.OrbitSpeedVariable, updated);
                    }
                }
            }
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
                if (graph?.RootSet?.Actions != null && !string.IsNullOrEmpty(def.uid))
                {
                    users.AddRange(graph.RootSet.Actions
                        .Where(a => a != null && (SkillProjectile.IsLaunch(a) || SkillProjectile.IsImpactLaunch(a)) &&
                            SkillProjectile.For(a, graph).WithOverrides(a).orbitSpeedVariableUid == def.uid)
                        .Select(a => "投射物公转角速度 " + a.Uid));
                }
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
            List<SkillDynamicVariableOverride> overrides, System.Action<System.Action> change,
            string[] sourceKeys = null)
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
                string source = current?.sourceVariableUid ?? "";
                string nextSource = source;
                using var row = new EditorGUILayout.VerticalScope(EditorStyles.helpBox);
                string display = def.type == SkillDynamicVariableType.Bool ? (def.defaultValue != 0 ? "True" : "False") : def.defaultValue.ToString("G");
                EditorGUILayout.LabelField($"{def.uid} · {def.type} · {display}", GUILayout.MinWidth(75));
                bool enabled = GUILayout.Toggle(wasEnabled, "本次传入");
                float old = current?.value ?? def.defaultValue;
                float value = old;
                if (enabled)
                {
                    if (sourceKeys != null)
                    {
                        var choices = sourceKeys.Append(current?.savedSourceVariableUid ?? "")
                            .Where(key => key.Length > 0).Distinct().ToArray();
                        int nextMode = EditorGUILayout.Popup("取值方式", source.Length == 0 ? 0 : 1,
                            new[] { "固定数值", "读取变量" });
                        if (nextMode == 0) nextSource = "";
                        else
                        {
                            string selected = source.Length > 0 ? source : current?.savedSourceVariableUid;
                            if (string.IsNullOrEmpty(selected)) selected = choices.FirstOrDefault() ?? "";
                            if (choices.Length > 0 || selected.Length > 0)
                                nextSource = PickStatusSource("来源变量", selected, choices, includeConstant: false);
                        }
                    }
                    if (nextSource.Length > 0) EditorGUILayout.LabelField("查不到变量时使用下方回退值");
                    value = DrawVariableValue(old, def.type);
                }
                else GUILayout.Label("使用默认值");
                if (enabled == wasEnabled && value == old && nextSource == source) continue;
                change(() =>
                {
                    if (current == null) overrides.Add(new SkillDynamicVariableOverride { uid = def.uid, value = value, enabled = enabled, sourceVariableUid = nextSource });
                    else
                    {
                        current.enabled = enabled;
                        current.value = value;
                        if (source.Length > 0 && nextSource.Length == 0) current.savedSourceVariableUid = source;
                        current.sourceVariableUid = nextSource;
                    }
                });
            }
        }

        private static string PickStatusSource(string label, string current, string[] available, bool includeConstant = true)
        {
            var keys = available.Append(current ?? "").Where(key => key.Length > 0).Distinct();
            if (includeConstant) keys = keys.Prepend("");
            var options = keys.ToArray();
            int selected = System.Array.IndexOf(options, current ?? "");
            var labels = options.Select(key => key.Length == 0 ? "固定数值" : key).ToArray();
            return options[EditorGUILayout.Popup(label, selected, labels)];
        }

        private static string[] StatusSourceKeys(GraphObject owner, Action action)
        {
            var keys = (owner.dynamicVariables ?? new List<SkillDynamicVariableDef>())
                .Where(def => def != null).Select(def => def.uid)
                .Concat(BoundLevelTables(owner).SelectMany(table => table.rows ?? new List<SkillLevelTable.Row>())
                    .Where(row => row?.fields != null).SelectMany(row => row.fields)
                    .Where(field => field != null && !string.IsNullOrWhiteSpace(field.key))
                    .Select(field => "level." + field.key))
                .Concat(GetContextBuiltInVariables(owner, action).Select(item => item.uid))
                .Append("skill.level");
            if (owner is PassiveSkillGraph)
                keys = keys.Concat(new[] { "passive.value", "passive.damage", "passive.raw", "passive.shield",
                    "passive.flag", "passive.hpRatio", "passive.isCrit", "passive.stacks", "passive.removedStacks",
                    "passive.removeReason", "passive.triggerCount", "passive.chainDepth" });
            if (HasUpstreamAction(owner, action, "FormulaImpact", impact => impact.EmitsSettledHit))
                keys = keys.Concat(new[] { "hit.total", "hit.raw", "hit.value", "hit.share" });
            return keys.Where(key => !string.IsNullOrWhiteSpace(key)).Distinct().ToArray();
        }

        internal static void DrawBuffOverrides(GraphObject owner, Action action, System.Action<System.Action> change)
        {
            if (action.ClassName != "OverTimeEffect" || action.IntValues.Count == 0 ||
                action.IntValues[0] != (int)OverTimeEffectAction.actions.Add_Effect || action.inputPort.Count <= 2) return;
            var id = owner.RootSet.Variables.Find(v => v.Type == VariableType.Constant && action.inputPort[2].uid.Contains(v.Uid + "#0"));
            if (id == null || GameManager.GetOverTimeEffect(Mathf.FloorToInt(id.Constant)) is not OverTimeEffect effect) return;
            var sources = StatusSourceKeys(owner, action);
            if (effect.layered)
            {
                int layers = Mathf.Max(1, EditorGUILayout.DelayedIntField("单次施加层数", Mathf.Max(1, action.buffAddLayers)));
                string source = PickStatusSource("施加层数来源", action.buffAddLayersVariableUid, sources);
                if (layers != Mathf.Max(1, action.buffAddLayers) || source != (action.buffAddLayersVariableUid ?? ""))
                    change(() => { action.buffAddLayers = layers; action.buffAddLayersVariableUid = source; });
            }
            var list = action.buffVariableOverrides ?? new List<SkillDynamicVariableOverride>();
            DrawVariableOverrides(BuffInputs(effect), list, write => change(() =>
            {
                action.buffVariableOverrides = list;
                write();
            }), sources);
        }

        private static bool ActionUsesFormula(Action a, SkillFormula formula) =>
            a != null && formula && (a.ClassName == "FormulaImpact" && a.calculation != null &&
                a.calculation.ActiveStages().Any(s => s != null && (s.formula == formula || s.conditionChance == formula)) ||
                a.ClassName == "ModifySkillCooldown" && a.cooldownModify?.amountFormula == formula ||
                a.ClassName == "SampleAreaPoints" && a.areaPointSample?.pointCountFormula == formula);

        private static bool GraphUsesFormula(GraphObject owner, SkillFormula formula)
            => owner && formula && owner.RootSet != null && owner.RootSet.Actions.Any(a => ActionUsesFormula(a, formula));

        internal static bool IsBuffDesignGraph(GraphObject asset) =>
            asset && !(asset is PassiveSkillGraph or HitReactionGraph or SkillFormula) &&
            (GameManager.OverTimeEffectData?.overTimeEffects?.Any(e => e != null && e.DesignGraph == asset) == true ||
             Resources.FindObjectsOfTypeAll<SkillWorkbench>().Any(w => w && w.page == BuffPage && w.graph == asset));

        internal static bool HasCastTargetRoster(GraphObject asset) =>
            asset && !(asset is PassiveSkillGraph or HitReactionGraph or SkillFormula) &&
            !asset.castWithoutTarget && !IsBuffDesignGraph(asset) && !IsNativeDamageGraph(asset);

        internal static bool CanCreateTargetCountAction(GraphObject asset, string actionClassName)
        {
            if (!asset || asset is SkillFormula) return false;
            if (asset is PassiveSkillGraph) return PassiveSkillGraph.IsAllowedActionClass(actionClassName);
            return actionClassName is "SelectTarget" or "CountTargets";
        }

        private static IEnumerable<(GraphObject owner, Action action)> FindFormulaActionOwners(SkillFormula formula)
        {
            if (!formula) yield break;
            var seen = new HashSet<(GraphObject, string)>();
            foreach (var w in Resources.FindObjectsOfTypeAll<SkillWorkbench>())
            {
                if (!w || !w.graph || w.graph.RootSet == null || w.graph is SkillFormula) continue;
                if (w.formulaGraph == formula && !string.IsNullOrEmpty(w.formulaActionUid) &&
                    w.graph.RootSet.Actions.Find(a => a.Uid == w.formulaActionUid) is Action focused &&
                    seen.Add((w.graph, focused.Uid)))
                    yield return (w.graph, focused);
            }
            var candidates = Resources.FindObjectsOfTypeAll<GraphObject>()
                .Concat(GameManager.OverTimeEffectData?.overTimeEffects?.Select(e => e?.DesignGraph as GraphObject)
                    ?? Enumerable.Empty<GraphObject>())
                .Where(g => g && !(g is SkillFormula) && g.RootSet?.Actions != null)
                .Distinct();
            foreach (var g in candidates)
                foreach (var a in g.RootSet.Actions)
                    if (ActionUsesFormula(a, formula) && seen.Add((g, a.Uid)))
                        yield return (g, a);
        }

        private static IEnumerable<(GraphObject owner, Action action)> FindNativeDamageGraphOwners(GraphObject nativeGraph)
        {
            if (!nativeGraph) yield break;
            foreach (var g in Resources.FindObjectsOfTypeAll<GraphObject>())
            {
                if (!g || g == nativeGraph || g.RootSet?.Actions == null) continue;
                foreach (var a in g.RootSet.Actions)
                    if (a != null && a.ClassName == "FormulaImpact" &&
                        a.calculation?.EffectiveMode == SkillCalculation.Mode.NativeGraph &&
                        a.calculation.nativeGraph == nativeGraph)
                        yield return (g, a);
            }
        }

        internal static bool CanReadCastTargetCount(GraphObject asset)
        {
            if (!asset || asset is PassiveSkillGraph or HitReactionGraph || IsBuffDesignGraph(asset)) return false;
            if (asset is SkillFormula formula)
            {
                var owners = FindFormulaActionOwners(formula).ToArray();
                if (owners.Length > 0) return owners.Any(pair => CanReadCastTargetCount(pair.owner));
                return Resources.FindObjectsOfTypeAll<SkillWorkbench>()
                    .Any(w => w && !w.formulaFromBuff && w.graph && !(w.graph is SkillFormula) && CanReadCastTargetCount(w.graph));
            }
            if (IsNativeDamageGraph(asset))
                return FindNativeDamageGraphOwners(asset).Any(pair => CanReadCastTargetCount(pair.owner));
            return !asset.castWithoutTarget;
        }

        internal static bool HasUpstreamAction(GraphObject asset, NodeBase contextNode, string actionClassName)
            => HasUpstreamAction(asset, contextNode, actionClassName, null);

        internal static bool HasUpstreamStatusRemoval(GraphObject graph, NodeBase contextNode) =>
            HasUpstreamAction(graph, contextNode, "OverTimeEffect", action => action.ProducesStatusRemovalResult);

        private static bool HasUpstreamAction(GraphObject asset, NodeBase contextNode, string actionClassName,
            System.Predicate<Action> predicate)
        {
            if (!asset || string.IsNullOrEmpty(actionClassName)) return false;
            bool Matches(Action action) => action != null && action.ClassName == actionClassName &&
                (predicate == null || predicate(action));
            if (asset is SkillFormula formula)
                return FindFormulaActionOwners(formula).Any(pair => HasUpstreamAction(pair.owner, pair.action, actionClassName, predicate));
            var root = asset.RootSet;
            if (root == null) return false;
            if (contextNode is Trigger or Root) return false;

            bool WalkExecutionParents(NodeBase start)
            {
                var sources = ExecutionSources(root);
                var pending = new Stack<NodeBase>();
                var visited = new HashSet<NodeBase>();
                void PushParents(NodeBase n)
                {
                    for (int p = 0; p < n.inputPort.Count; p++)
                        foreach (var parent in sources[n.Uid + "#" + p])
                            pending.Push(parent);
                }
                PushParents(start);
                while (pending.Count > 0)
                {
                    var parent = pending.Pop();
                    if (!visited.Add(parent)) continue;
                    if (parent is Action a && Matches(a)) return true;
                    if (parent is Root or Trigger) continue;
                    PushParents(parent);
                }
                return IsNativeDamageGraph(asset) &&
                    FindNativeDamageGraphOwners(asset).Any(pair => HasUpstreamAction(pair.owner, pair.action, actionClassName, predicate));
            }

            if (contextNode is Action or Branch)
                return WalkExecutionParents(contextNode);

            if (contextNode != null)
            {
                var nodes = LayoutNodes(root).ToLookup(n => n.Uid);
                var forward = new Stack<NodeBase>();
                var seen = new HashSet<NodeBase>();
                var consumers = new List<NodeBase>();
                forward.Push(contextNode);
                while (forward.Count > 0)
                {
                    var current = forward.Pop();
                    if (!seen.Add(current)) continue;
                    if (current is Trigger or Action or Branch { Type: BranchType.Action })
                    {
                        consumers.Add(current);
                        continue;
                    }
                    foreach (var link in current.outputPort.SelectMany(p => p.uid))
                        foreach (var next in nodes[root.GetNodeName(link)])
                            forward.Push(next);
                }
                if (consumers.Count > 0)
                    return consumers.Any(c => !(c is Trigger) && WalkExecutionParents(c));
                return root.Actions.Exists(Matches);
            }
            return false;
        }

        internal static IReadOnlyList<(string uid, string label)> GetContextBuiltInVariables(GraphObject graph, NodeBase contextNode)
        {
            var list = new List<(string uid, string label)>(7);
            if (CanReadCastTargetCount(graph))
            {
                list.Add((SkillDynamicVariables.CastTargetCountKey, "本次施法选中人数 (" + SkillDynamicVariables.CastTargetCountKey + ")"));
                list.Add((SkillDynamicVariables.CastTargetDistanceKey, "本次施法主目标距离（米） (" + SkillDynamicVariables.CastTargetDistanceKey + ")"));
            }
            if (HasUpstreamAction(graph, contextNode, "SelectTarget"))
            {
                list.Add((SkillDynamicVariables.SelectedTargetCountKey, "本次选择目标实际人数 (" + SkillDynamicVariables.SelectedTargetCountKey + ")"));
                list.Add((SkillDynamicVariables.SelectedTargetDistanceKey, "当前选中目标距中心距离（米） (" + SkillDynamicVariables.SelectedTargetDistanceKey + ")"));
                list.Add((SkillDynamicVariables.SelectedNearestDistanceKey, "本次选出目标最近距离（米） (" + SkillDynamicVariables.SelectedNearestDistanceKey + ")"));
            }
            if (HasUpstreamAction(graph, contextNode, "CountTargets"))
            {
                list.Add((SkillDynamicVariables.CountedTargetCountKey, "统计目标实际人数 (" + SkillDynamicVariables.CountedTargetCountKey + ")"));
                list.Add((SkillDynamicVariables.CountedNearestDistanceKey, "统计范围内最近目标距离（米） (" + SkillDynamicVariables.CountedNearestDistanceKey + ")"));
            }
            if (HasUpstreamStatusRemoval(graph, contextNode))
            {
                list.Add((SkillDynamicVariables.RemovedStatusLayersKey, "本次移除状态总层数"));
                list.Add((SkillDynamicVariables.RemovedStatusCountKey, "本次移除状态种数"));
            }
            if (HasUpstreamAction(graph, contextNode, "SampleAreaPoints"))
            {
                list.Add((SkillDynamicVariables.SamplePointIndexKey, "当前采样位置序号 1..N (" + SkillDynamicVariables.SamplePointIndexKey + ")"));
                list.Add((SkillDynamicVariables.SamplePointCountKey, "本次采样总位置数 N (" + SkillDynamicVariables.SamplePointCountKey + ")"));
                list.Add((SkillDynamicVariables.SamplePointDistanceKey, "当前采样位置距区域中心米数 (" + SkillDynamicVariables.SamplePointDistanceKey + ")"));
            }
            return list;
        }

        internal static string TargetCountVariableIssue(GraphObject graph, NodeBase contextNode, string variableUid)
        {
            if (string.IsNullOrEmpty(variableUid)) return null;
            if ((variableUid == SkillDynamicVariables.SamplePointIndexKey ||
                 variableUid == SkillDynamicVariables.SamplePointCountKey ||
                 variableUid == SkillDynamicVariables.SamplePointDistanceKey) &&
                !HasUpstreamAction(graph, contextNode, "SampleAreaPoints"))
                return "当前位置上游未经过『区域采样取点』动作，" + variableUid + " 在此上下文未生成（运行时回退使用默认值；连入『区域采样取点』下游后生效）。";
            if ((variableUid == SkillDynamicVariables.RemovedStatusCountKey || variableUid == SkillDynamicVariables.RemovedStatusLayersKey) &&
                !HasUpstreamStatusRemoval(graph, contextNode))
                return "当前位置上游没有驱散或移除状态的动作，运行时使用回退值。";
            if ((variableUid == SkillDynamicVariables.CastTargetCountKey || variableUid == SkillDynamicVariables.CastTargetDistanceKey) &&
                !CanReadCastTargetCount(graph))
                return graph && !(graph is PassiveSkillGraph or HitReactionGraph or SkillFormula) && !IsBuffDesignGraph(graph) && graph.castWithoutTarget
                    ? "当前技能设为『无需目标，直接出招』，不会执行施法选目标（运行时回退使用默认值；切回『先选目标再出招』后生效）。"
                    : "当前图没有主动施法选目标名单，" + variableUid + " 在此上下文不会生成（运行时回退使用默认值）。";
            if ((variableUid == SkillDynamicVariables.SelectedTargetCountKey ||
                 variableUid == SkillDynamicVariables.SelectedTargetDistanceKey ||
                 variableUid == SkillDynamicVariables.SelectedNearestDistanceKey) &&
                !HasUpstreamAction(graph, contextNode, "SelectTarget"))
                return "当前位置上游未经过『选择目标』动作，" + variableUid + " 在此上下文未生成（运行时回退使用默认值；连入『选择目标』下游后生效）。";
            if ((variableUid == SkillDynamicVariables.CountedTargetCountKey ||
                 variableUid == SkillDynamicVariables.CountedNearestDistanceKey) &&
                !HasUpstreamAction(graph, contextNode, "CountTargets"))
                return "当前位置上游未经过『统计目标人数』动作，" + variableUid + " 在此上下文未生成（运行时回退使用默认值；连入『统计目标人数』下游后生效）。";
            return null;
        }

        internal static void DrawDeclaredVariablePicker(GraphObject graph, VariableClass node,
            System.Action<string> select, NodeBase contextNode = null, System.Action clearToConstant = null)
        {
            if (!graph || (node.Type != VariableType.Constant && node.Type != VariableType.DynamicVariable)) return;
            IEnumerable<SkillDynamicVariableDef> choices;
            if (graph is PassiveSkillGraph passive)
                choices = passive.dynamicVariables;
            else if (graph is SkillFormula formula)
            {
                var owners = FindFormulaActionOwners(formula).ToArray();
                var fromGraphSkills = owners
                    .Select(pair => pair.owner)
                    .Where(g => g && !(g is HitReactionGraph or SkillFormula) && !IsBuffDesignGraph(g) && g.dynamicVariables != null)
                    .SelectMany(g => g.dynamicVariables);
                var fromBuffs = GameManager.OverTimeEffectData?.overTimeEffects
                    .Where(e => e.DesignGraph is GraphObject dg && GraphUsesFormula(dg, formula))
                    .SelectMany(BuffInputs) ?? Enumerable.Empty<SkillDynamicVariableDef>();
                choices = fromGraphSkills.Concat(fromBuffs);
            }
            else if (!(graph is HitReactionGraph) && !IsBuffDesignGraph(graph) && !IsNativeDamageGraph(graph))
                choices = graph.dynamicVariables;
            else
                choices = GameManager.OverTimeEffectData?.overTimeEffects.Where(e => e.DesignGraph == graph)
                    .SelectMany(BuffInputs);

            var builtIns = GetContextBuiltInVariables(graph, contextNode ?? node);
            var defs = (choices ?? Enumerable.Empty<SkillDynamicVariableDef>())
                .Where(d => d != null && !SkillDynamicVariables.IsReservedKey(d.uid, false))
                .GroupBy(d => d.uid).Select(g => g.First()).ToArray();
            string issue = node.Type == VariableType.DynamicVariable
                ? TargetCountVariableIssue(graph, contextNode ?? node, node.VariableUid) : null;
            if (builtIns.Count == 0 && defs.Length == 0 && issue == null) return;

            var keys = new List<string> { "" };
            var labels = new List<string> { clearToConstant != null ? "固定常量" : "选择可读变量" };
            foreach (var item in builtIns)
            {
                keys.Add(item.uid);
                labels.Add(item.label);
            }
            foreach (var def in defs)
            {
                keys.Add(def.uid);
                labels.Add($"{def.uid} ({def.type})");
            }
            int current = 0;
            if (node.Type == VariableType.DynamicVariable)
            {
                int found = keys.FindIndex(1, k => k == node.VariableUid);
                if (found > 0) current = found;
                else if (!string.IsNullOrEmpty(node.VariableUid))
                {
                    if (clearToConstant != null)
                    {
                        current = keys.Count;
                        keys.Add(node.VariableUid);
                        labels.Add("当前：" + node.VariableUid + (issue != null ? "（未启用）" : ""));
                    }
                    else labels[0] = "当前：" + node.VariableUid + (issue != null ? "（未启用）" : "");
                }
            }
            int picked = EditorGUILayout.Popup("读取变量", current, labels.ToArray());
            if (picked != current)
            {
                if (picked == 0 && clearToConstant != null) clearToConstant();
                else if (picked > 0 && !string.IsNullOrEmpty(keys[picked])) select(keys[picked]);
            }
            if (issue != null) EditorGUILayout.HelpBox(issue, MessageType.Warning);
        }

        internal static void EditGraphVariables(GraphObject graph, System.Action write)
        {
            Undo.RegisterCompleteObjectUndo(graph, "编辑动态变量引用");
            write();
            graph.InvalidateCompiledGraph();
            if (graph is SkillFormula formula) formula.Invalidate();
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

        internal static string DrawOrbitSpeedVariableField(GraphObject graph, string current, string help)
        {
            current = (current ?? "").Trim();
            if (!graph)
                return SkillFieldHelp.DelayedTextField("角速度读取变量（可选）", current, help).Trim();

            IEnumerable<SkillDynamicVariableDef> defs = Enumerable.Empty<SkillDynamicVariableDef>();
            if (IsBuffDesignGraph(graph))
                defs = GameManager.OverTimeEffectData?.overTimeEffects.Where(e => e.DesignGraph == graph).SelectMany(BuffInputs)
                    ?? Enumerable.Empty<SkillDynamicVariableDef>();
            else if (!(graph is HitReactionGraph or SkillFormula) && !IsNativeDamageGraph(graph) && graph.dynamicVariables != null)
                defs = graph.dynamicVariables;

            var available = defs
                .Where(d => d != null && d.type != SkillDynamicVariableType.Bool && !SkillDynamicVariables.IsReservedKey(d.uid, false))
                .Select(d => d.uid)
                .Distinct()
                .ToArray();
            return VariablePopup("角速度读取变量", current, available, "使用上方固定角速度", help);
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
                    "可选绑定一个已声明的数值变量作为本次施加的持续时间（秒）。有效值 > 0 时优先生效，例如不同技能阶段分别传入 2 秒或 3 秒持续时间。");
                if (duration != (effect.durationVariableUid ?? "")) ChangeBuff(() => effect.durationVariableUid = duration);
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField("状态期属性修正", EditorStyles.boldLabel);
                SkillFieldHelp.Button("状态期属性修正",
                    "状态存续期间对受术者数值属性施加临时修正（如状态期减攻 atk · Multiply · 读取倍率变量）。\n" +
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
