using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace SoftKitty
{
    public partial class SkillWorkbench
    {
        [SerializeField] private GraphObject formulaGraph;
        [SerializeField] private string formulaUid;
        [SerializeField] private bool formulaFromBuff;
        [SerializeField] private string formulaActionUid;
        private readonly Dictionary<string, float> sampleNumbers = new Dictionary<string, float>();

        internal static Root CreateConditionalHeal(string requiredStatus)
        {
            var root = EmptyRoot();
            root.Position = new Vector2(280, -410);
            var condition = AddCondition(root, "OverTimeEffect");
            condition.StringValues[0] = requiredStatus;
            root.Entities[0].Position = new Vector2(-1100, -720);
            condition.Position = new Vector2(-760, -720);
            root.Triggers[0].Position = new Vector2(-340, -670);
            AddCappedHeal(root, 0, 1.2f, true);
            return root;
        }

        // Author a normal MCC expression. All inputs and conditions remain editable graph nodes.
        private static Action AddCappedHeal(Root root, float time, float amount, bool scaleByAttack = false)
        {
            var heal = AddAction(root, "AttributeChange", time);
            heal.StringValues[0] = "chp";
            heal.IntValues[0] = (int)AttributeChangeAction.operations.Override;
            Vector2 origin = heal.Position;
            var recipient = BoundEntityOnPort(root, heal, 1);
            var oldDefaultVar = BoundVariableOnPort(root, heal, 2);
            if (oldDefaultVar != null)
            {
                oldDefaultVar.outputPort[0].uid.Remove(heal.Uid + "#2");
                if (oldDefaultVar.outputPort.All(p => p.uid.Count == 0))
                    root.Variables.Remove(oldDefaultVar);
            }
            heal.inputPort[2].uid.Clear();
            var value = GetOrCreatePooledVariable(root, VariableType.Constant, amount, origin + new Vector2(-1680, 1240));

            var guard = AddActionCondition(root, heal, "EntityExist");
            guard.IntValues[0] = (int)EntityExistHandler.logics.Interactable;
            guard.Position = origin + new Vector2(-336, -144);
            var guardEntity = BoundEntityOnPort(root, guard, 0);
            if (guardEntity != recipient)
            {
                if (guardEntity != null)
                {
                    guardEntity.outputPort[0].uid.Remove(guard.Uid + "#0");
                    if (guardEntity.outputPort.All(p => p.uid.Count == 0))
                        root.Entities.Remove(guardEntity);
                }
                guard.inputPort[0].uid.Clear();
                if (recipient != null) Wire(recipient, guard, 0);
            }

            VariableClass Attribute(string key, int y)
            {
                var node = new VariableClass(root) { Type = VariableType.Attribute, AttributeKey = key,
                    Position = origin + new Vector2(-1680, y) };
                root.Variables.Add(node);
                Wire(recipient, node, 0);
                return node;
            }
            MathClass Combine(MathType type, NodeBase a, NodeBase b, int x, int y)
            {
                var node = new MathClass(root) { Type = type, Position = origin + new Vector2(x, y) };
                root.Maths.Add(node);
                Wire(a, node, 0);
                Wire(b, node, 1);
                return node;
            }

            NodeBase gain = value;
            if (scaleByAttack)
            {
                recipient.Type = EntityType.Dealer;
                value.Type = VariableType.DynamicVariable;
                value.VariableUid = "healRatio";
                gain = Combine(MathType.Multiply, Attribute("atk", 1000), value, -1344, 1120);
            }
            var zero = new VariableClass(root) { Position = origin + new Vector2(-1344, 1440) };
            root.Variables.Add(zero);
            var positive = Combine(MathType.Max, gain, zero, -1008, 1000);
            var total = Combine(MathType.Add, Attribute("chp", 720), positive, -672, 720);
            Wire(Combine(MathType.Min, Attribute("hp", 480), total, -336, 480), heal, 2);
            return heal;
        }

        private void OpenFormulas(GraphObject source, bool fromBuff)
        {
            formulaGraph = source;
            formulaFromBuff = fromBuff;
            formulaUid = source is SkillFormula formula ? formula.outputUid : null;
            sampleNumbers.Clear();
            page = FormulaPage;
        }

        private void DrawFormulaPage()
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                if (!EditorApplication.isPlaying && GUILayout.Button("新建数值公式"))
                {
                    string path = GameSkillContentEditor.SaveAssetPath("新建数值公式", "数值公式", "asset", "选择公式的保存位置");
                    if (!string.IsNullOrEmpty(path))
                    {
                        OpenFormulas(CreateFormulaAsset(path), false);
                        GUIUtility.ExitGUI();
                    }
                }
                if (graph && GUILayout.Button("使用当前技能图")) OpenFormulas(graph, false);
                var db = GameManager.OverTimeEffectData;
                var effect = db ? db.overTimeEffects.Find(e => e.uid == selectedBuffUid) : null;
                if (effect != null && effect.DesignGraph is GraphObject asset && GUILayout.Button("使用选中 Buff 的效果图"))
                    OpenFormulas(asset, true);
            }
            var source = (GraphObject)SkillFieldHelp.ObjectField("公式所在图", formulaGraph, typeof(GraphObject), false, "选择要查看和试算的图。可在这张图里选择一个数值节点作为试算输出。");
            if (source != formulaGraph) OpenFormulas(source, false);
            if (!source || source.RootSet == null)
            {
                if (source is SkillFormula && !EditorApplication.isPlaying && GUILayout.Button("初始化公式节点树"))
                {
                    Undo.RecordObject(source, "初始化公式图");
                    source.RootSet = EmptyRoot();
                    EditorUtility.SetDirty(source);
                }
                EditorGUILayout.HelpBox("选择一张原生技能图或状态效果图，查看数值来源并试算。", MessageType.Info);
                return;
            }
            if (MasterGraphWindow.IsEditing(source))
            {
                if (GUILayout.Button("保存节点树并返回试算")) MasterGraphWindow.CloseIfEditing(source);
                return;
            }
            var root = source.RootSet;
            if (EditorApplication.isPlaying) EditorGUILayout.HelpBox("Play 中可以更改试算输入。退出 Play 后可修改公式资产和连线。", MessageType.Info);
            if (source is OriginalSkillGraph original) DrawOriginalDamageReference(original);
            bool showsDamage = DrawDamageSources(source);
            var nodes = root.Maths.Cast<NodeBase>().Concat(root.Variables).ToList();
            if (nodes.Count == 0)
            {
                if (!showsDamage) EditorGUILayout.HelpBox("图中没有变量或数学节点。", MessageType.Info);
            }
            else
            {
                int index = Mathf.Max(0, nodes.FindIndex(n => n.Uid == formulaUid));
                index = SkillFieldHelp.Popup("试算输出", index, nodes.Select(n => NumericLabel(root, n)).ToArray(), "选择要计算的数值节点。工作台使用下方输入重新计算并显示结果。");
                var result = nodes[index];
                formulaUid = result.Uid;
                if (source is SkillFormula formula)
                {
                    EditorGUILayout.LabelField("运行时算式", EditorStyles.boldLabel);
                    EditorGUILayout.LabelField(FormulaExpression(formula), EditorStyles.wordWrappedLabel);
                    using (new SkillFieldHelp.Row("运行时公式输出", SkillDamageHelp.Output))
                        EditorGUILayout.LabelField("运行时公式输出", formula.outputUid);
                    if (!EditorApplication.isPlaying && formula.outputUid != result.Uid && GUILayout.Button("把当前节点设为运行时输出"))
                    {
                        Undo.RecordObject(formula, "选择公式输出");
                        formula.outputUid = result.Uid;
                        formula.Invalidate();
                        EditorUtility.SetDirty(formula);
                    }
                }
                EditorGUILayout.LabelField("输入树", EditorStyles.boldLabel);
                var inputs = new Dictionary<string, float>();
                var db = GameManager.OverTimeEffectData;
                var effect = formulaFromBuff && db ? db.overTimeEffects.Find(e => e.uid == selectedBuffUid && e.DesignGraph == source) : null;
                try
                {
                    var drawn = new HashSet<NodeBase>();
                    DrawExpression(root, result, inputs, new HashSet<NodeBase>(), drawn, effect);
                    float value = EvaluateFormula(root, result, inputs);
                    using (new SkillFieldHelp.Row("当前试算结果", "这一次试算用上面的样本输入算出了多少。若这张公式用于触发概率，0.3 就是 30%。更换试算输入可以再看一次结果。"))
                        EditorGUILayout.LabelField("当前试算结果", value.ToString("G7"), EditorStyles.boldLabel);
                }
                catch (InvalidOperationException error) { EditorGUILayout.HelpBox(error.Message, MessageType.Warning); }
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                if (sampleNumbers.Count > 0 && GUILayout.Button("重置试算输入")) sampleNumbers.Clear();
                if (!EditorApplication.isPlaying && GUILayout.Button("用原生节点树编辑连线")) MasterGraphWindow.OpenWindow(source, formulaUid);
                if (!EditorApplication.isPlaying && GUILayout.Button("保存图资产")) SaveSkillAndLevels(source);
            }
        }

        private bool DrawDamageSources(GraphObject source)
        {
            bool shown = false, usesPreviewDamage = false;
            var actions = source.RootSet.Actions;
            bool hasCallback = source is OriginalSkillGraph || actions.Any(SkillProjectile.IsLaunch);
            var configured = actions.Find(a => a.ClassName == "FormulaImpact" && a.Uid == formulaActionUid)
                ?? actions.Find(a => a.ClassName == "FormulaImpact");
            foreach (var action in actions)
            {
                string origin;
                bool canConnect = false;
                if (SkillProjectile.IsImpactLaunch(action))
                {
                    origin = "投射物配置 · " + (action.projectileSnap ? action.projectileSnap.name : "未绑定") +
                        " → " + (action.ClassName == "FormulaImpact" ? CalculationSource(action) : "伤害输入");
                }
                else if (IsHitSource(action, source) && !action.EmitsSettledHit)
                {
                    var links = action.outputPort.FirstOrDefault()?.uid;
                    if (links != null && links.Count > 0)
                        origin = "命中后执行 " + string.Join("、", links.Select(link =>
                        {
                            string uid = link.Split('#')[0];
                            var target = actions.Find(a => a.Uid == uid);
                            return target == null ? uid : HitActionLabel(target);
                        }));
                    else
                    {
                        string requirement = HitActionPrerequisite(action, source);
                        origin = requirement ?? ("事件尚未连接动作" + (hasCallback ? "，试放时使用每段预览来伤" : ""));
                        canConnect = requirement == null;
                        usesPreviewDamage |= canConnect && hasCallback;
                    }
                }
                else if (action.ClassName == "FormulaImpact")
                {
                    var c = action.calculation;
                    if (c != null && c.EffectiveMode == SkillCalculation.Mode.NativeGraph)
                        origin = "MCC 伤害图 " + (c.nativeGraph ? c.nativeGraph.name : "未绑定");
                    else if (c != null && c.ActiveFlow)
                        origin = "技能伤害流程 " + c.ActiveFlow.name +
                            (c.independentSegment ? " · 逻辑段 " + c.logicIndex : "");
                    else if (c != null && c.UsesLinkedAssets)
                        origin = "技能伤害流程 · 沿用本招的公式引用";
                    else origin = "技能伤害流程未绑定";
                }
                else continue;

                if (!shown) EditorGUILayout.LabelField("命中与伤害来源", EditorStyles.boldLabel);
                shown = true;
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.LabelField(ActionName(action) + " · " + action.Uid + "　" + origin, EditorStyles.wordWrappedLabel);
                    using (new EditorGUI.DisabledScope(EditorApplication.isPlaying))
                    {
                        if (canConnect && GUILayout.Button("接入伤害流程", GUILayout.Width(100)))
                        {
                            if (graph != source) { SelectGraph(source); OpenFormulas(source, false); }
                            Change(() => formulaActionUid = AddConfiguredAction(source.RootSet, "FormulaImpact", 0, 0, action, isHitReaction: source is HitReactionGraph).Uid);
                            GUIUtility.ExitGUI();
                        }
                    }
                    if (action.ClassName == "FormulaImpact" && (configured != action || graph != source) &&
                        GUILayout.Button("编辑流程", GUILayout.Width(78)))
                    {
                        if (graph != source) { SelectGraph(source); OpenFormulas(source, false); }
                        formulaActionUid = action.Uid;
                        GUIUtility.ExitGUI();
                    }
                    if (GUILayout.Button("定位动作", GUILayout.Width(78))) OpenAction(source, action.Uid);
                }
            }
            if (configured != null && graph == source)
            {
                using (new EditorGUI.DisabledScope(EditorApplication.isPlaying))
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    EditorGUILayout.LabelField("伤害流程 · " + configured.Uid, EditorStyles.boldLabel);
                    DrawAttackCalculation(configured);
                    if (configured.calculation?.levels) DrawLevelTable(configured.calculation.levels);
                }
            }
            if (!shown && source == graph && !(source is SkillFormula) && !formulaFromBuff)
            {
                using (new EditorGUI.DisabledScope(EditorApplication.isPlaying))
                    if (GUILayout.Button("添加直接结算的伤害动作"))
                    {
                        Change(() => formulaActionUid = AddConfiguredAction(source.RootSet, "FormulaImpact", 0, 0, isHitReaction: source is HitReactionGraph).Uid);
                        GUIUtility.ExitGUI();
                    }
            }
            if (usesPreviewDamage)
            {
                DrawPreviewDamageInput();
                EditorGUILayout.HelpBox("工作台用此值作为一次命中的来伤。有效易伤先放大并四舍五入，护盾吸收后再扣生命，最多扣到零。飘字显示实际生命损失。", MessageType.Info);
            }
            return shown;
        }

        private static string NumericLabel(Root root, NodeBase node)
        {
            var variable = node as VariableClass;
            string type = variable != null ? GraphEditorText.Localize(variable.Type.ToString())
                : GraphEditorText.Localize(((MathClass)node).Type.ToString());
            if (variable != null && variable.Type == VariableType.Attribute) type += " · " + InputKey(root, variable);
            if (variable?.Type == VariableType.BuffState) type += " · " + variable.BuffStateLabel;
            if (variable != null && variable.Type == VariableType.DynamicVariable) type += " · " + variable.VariableUid;
            string name = node.Name != "Math" && node.Name != "Variable" && !string.IsNullOrEmpty(node.Name) ? node.Name + " · " : "";
            return node.Uid + "  " + name + type;
        }

        private static string InputKey(Root root, VariableClass variable)
        {
            if (variable.Type == VariableType.DynamicVariable) return "参数/" + variable.VariableUid;
            if (variable.Type == VariableType.BuffState)
            {
                string link = variable.inputPort[0].uid.FirstOrDefault();
                var selector = root.Entities.Find(entity => link == entity.Uid + "#0");
                return selector == null ? variable.Uid : SkillFormula.BuffStateInputKey(selector, variable);
            }
            if (variable.Type != VariableType.Attribute) return variable.Uid;
            string id = variable.inputPort[0].uid.FirstOrDefault();
            var owner = root.Entities.Find(e => id == e.Uid + "#0");
            string entity = id == null ? "玩家" : owner == null ? id :
                owner.Type == EntityType.Specified ? owner.EntityUid : GraphEditorText.Localize(owner.Type.ToString());
            return entity + "/" + variable.AttributeKey;
        }

        private static NodeBase NumericInput(Root root, MathClass math, int port)
        {
            string link = math.inputPort.ElementAtOrDefault(port)?.uid.FirstOrDefault();
            NodeBase input = root.Variables.Find(v => link == v.Uid + "#0");
            if (input == null) input = root.Maths.Find(m => link == m.Uid + "#0");
            if (input == null) throw new InvalidOperationException(math.Uid + " 的输入 " + (char)('A' + port)
                + (link == null ? " 尚未接线。" : " 来自分支或其他节点，请在原生节点图中查看。"));
            return input;
        }

        private static int Arity(MathClass math) => math.ValueC_Visible() ? 3 : math.ValueB_Visible() ? 2 : 1;

        // Read the saved runtime output and its actual ports. Never evaluate a formula while drawing the overview.
        internal static string FormulaExpression(SkillFormula formula, SkillLevelTable.Row level = null)
        {
            if (!formula) return "缺少公式";
            var root = formula.RootSet;
            NodeBase output = root?.Maths.Find(n => n.Uid == formula.outputUid);
            if (output == null) output = root?.Variables.Find(n => n.Uid == formula.outputUid);
            if (output == null) return "缺少运行时输出节点";
            var visiting = new HashSet<NodeBase>();
            int remaining = 96;
            string Read(NodeBase node)
            {
                if (--remaining < 0) return "〔见节点 " + node.Uid + "〕";
                if (node is VariableClass v)
                {
                    switch (v.Type)
                    {
                        case VariableType.Constant: return v.Constant.ToString("G7");
                        case VariableType.Random: return $"随机({v.Constant:G7}, {v.Max:G7})";
                        case VariableType.BuffState: return v.BuffStateLabel;
                        case VariableType.Attribute:
                            var link = v.inputPort.FirstOrDefault()?.uid.FirstOrDefault();
                            var entity = root.Entities.Find(e => link == e.Uid + "#0");
                            if (entity == null) return "〔属性缺少实体 · " + v.Uid + "〕";
                            var owner = entity.Type == EntityType.Dealer ? "施法者快照" : entity.Type == EntityType.Specified
                                ? entity.EntityUid : GraphEditorText.Localize(entity.Type.ToString());
                            var settings = GameSkillPaths.Current?.mccSettings;
                            var definition = settings ? settings.GetData<AttributeObject>()?.AttributeList.Find(a => a.uid == v.AttributeKey) : null;
                            return owner + "." + (string.IsNullOrEmpty(definition?.name) ? v.AttributeKey : definition.name);
                        case VariableType.DynamicVariable:
                            var key = v.VariableUid;
                            if (key == "hit.raw" || key == "hit.value") return "上一步伤害";
                            if (key == "hit.total") return "基础伤害";
                            if (key == "hit.share") return "当前段系数";
                            if (key == SkillDynamicVariables.CastTargetCountKey) return "本次施法选中人数";
                            if (key == SkillDynamicVariables.CastTargetDistanceKey) return "本次施法主目标距离";
                            if (key == SkillDynamicVariables.SelectedTargetCountKey) return "本次选择目标人数";
                            if (key == SkillDynamicVariables.SelectedTargetDistanceKey) return "当前选中目标距离";
                            if (key == SkillDynamicVariables.SelectedNearestDistanceKey) return "本次选出最近距离";
                            if (key == SkillDynamicVariables.CountedTargetCountKey) return "统计目标人数";
                            if (key == SkillDynamicVariables.CountedNearestDistanceKey) return "统计最近目标距离";
                            if (key == null || !key.StartsWith("level.", StringComparison.Ordinal)) return key ?? "〔未指定参数〕";
                            string column = key.Substring("level.".Length);
                            var caption = LevelColumns.FirstOrDefault(c => c.key == column).title;
                            string label = caption == null ? key : caption.text.Split('（')[0];
                            var field = level?.fields?.Find(f => f != null && f.key == column);
                            return field == null ? label : $"{label}[{field.value:G7}]";
                        default: return v.Type.ToString();
                    }
                }
                if (!visiting.Add(node)) throw new InvalidOperationException(node.Uid + " 连线成环");
                var math = (MathClass)node;
                var args = Enumerable.Range(0, Arity(math)).Select(i => Read(NumericInput(root, math, i))).ToArray();
                visiting.Remove(node);
                switch (math.Type)
                {
                    case MathType.Add: return $"({args[0]} + {args[1]})";
                    case MathType.Substract: return $"({args[0]} − {args[1]})";
                    case MathType.Multiply: return $"({args[0]} × {args[1]})";
                    case MathType.Divide: return $"安全除法({args[0]}, {args[1]})";
                    case MathType.OneMinus: return $"(1 − {args[0]})";
                    case MathType.DivRem: return $"({args[0]} % {args[1]})";
                    default: return math.Type.ToString().ToLowerInvariant() + "(" + string.Join(", ", args) + ")";
                }
            }
            try { return Read(output); }
            catch (InvalidOperationException e) { return e.Message; }
        }

        private void InspectStageFormula(SkillFormula formula, SkillLevelTable.Row row)
        {
            OpenFormulas(formula, false);
            if (row?.fields != null)
                foreach (var field in row.fields)
                    if (field != null) sampleNumbers["参数/level." + field.key] = field.value;
        }

        internal static void InspectFormulaAsset(SkillFormula formula)
        {
            var window = GetWindow<SkillWorkbench>("技能工作台");
            window.OpenFormulas(formula, false);
            window.Show();
            window.Repaint();
        }

        private void DrawExpression(Root root, NodeBase node, Dictionary<string, float> inputs,
            HashSet<NodeBase> active, HashSet<NodeBase> drawn, OverTimeEffect effect)
        {
            if (active.Contains(node)) throw new InvalidOperationException(node.Uid + " 的输入形成循环。");
            if (!drawn.Add(node)) { EditorGUILayout.LabelField("共用 " + node.Uid); return; }
            EditorGUILayout.LabelField(NumericLabel(root, node));
            if (node is MathClass math)
            {
                active.Add(node);
                using (new EditorGUI.IndentLevelScope())
                    for (int i = 0; i < Arity(math); i++)
                        DrawExpression(root, NumericInput(root, math, i), inputs, active, drawn, effect);
                active.Remove(node);
                return;
            }
            var variable = (VariableClass)node;
            if (variable.Type == VariableType.BuffState)
            {
                using var disabled = new EditorGUI.DisabledScope(EditorApplication.isPlaying);
                DrawBuffStateFields(variable, write => EditGraphVariables(formulaGraph, write));
            }
            if (variable.Type == VariableType.Constant || variable.Type == VariableType.DynamicVariable)
            {
                using (new EditorGUI.DisabledScope(EditorApplication.isPlaying))
                {
                    DrawDeclaredVariablePicker(formulaGraph, variable, pickedKey =>
                    {
                        Undo.RegisterCompleteObjectUndo(formulaGraph, "选择公式读取变量");
                        variable.Type = VariableType.DynamicVariable;
                        variable.VariableUid = pickedKey;
                        if (formulaGraph is SkillFormula edited) edited.Invalidate();
                        EditorUtility.SetDirty(formulaGraph);
                    }, contextNode: variable, clearToConstant: () =>
                    {
                        Undo.RegisterCompleteObjectUndo(formulaGraph, "切换公式变量为常量");
                        variable.Type = VariableType.Constant;
                        if (formulaGraph is SkillFormula edited) edited.Invalidate();
                        EditorUtility.SetDirty(formulaGraph);
                    });
                    float saved = SkillFieldHelp.DelayedFloatField("图内默认值", variable.Constant, "保存到图资产中的数值。常量直接使用该值；动态变量没有收到外部输入时使用该值。");
                    if (saved != variable.Constant)
                    {
                        Undo.RegisterCompleteObjectUndo(formulaGraph, "修改公式数值");
                        variable.Constant = saved;
                        if (formulaGraph is SkillFormula editedFormula) editedFormula.Invalidate();
                        EditorUtility.SetDirty(formulaGraph);
                    }
                }
            }
            if (variable.Type == VariableType.Constant) return;
            string key = InputKey(root, variable);
            if (inputs.ContainsKey(key)) return;
            var parameter = effect?.DynamicVariables.Find(v => v.uid == variable.VariableUid);
            float fallback = variable.Type == VariableType.Attribute ? 0 : variable.Constant;
            if (variable.Type == VariableType.DynamicVariable && parameter != null) fallback = parameter.value;
            if (variable.Type == VariableType.DynamicVariable && variable.VariableUid == "Layer") fallback = 1;
            float sample = sampleNumbers.TryGetValue(key, out var existing) ? existing : fallback;
            float next = SkillFieldHelp.DelayedFloatField("试算输入 · " + key, sample, "给这个输入临时指定一个样本值，并重新计算选中节点的结果。只用于当前试算。");
            if (next != sample) sampleNumbers[key] = next;
            inputs[key] = next;
        }

        // Only compile the selected pure expression. Never execute actions, change entity
        // attributes or advance the game's random stream while rendering the editor.
        internal static float EvaluateFormula(Root root, NodeBase result, IDictionary<string, float> samples)
        {
            var copies = new Dictionary<NodeBase, NodeBase>();
            var active = new HashSet<NodeBase>();
            NodeBase Build(NodeBase source)
            {
                if (copies.TryGetValue(source, out var existing)) return existing;
                if (!active.Add(source)) throw new InvalidOperationException(source.Uid + " 的输入形成循环。");
                NodeBase copy;
                if (source is VariableClass variable)
                {
                    if (variable.Type == VariableType.Attribute) AttributeObject.RequireDefinition(variable.AttributeKey, variable.Uid);
                    if (variable.Type == VariableType.BuffState &&
                        (variable.inputPort[0].uid.Count != 1 ||
                        !root.Entities.Exists(entity => variable.inputPort[0].uid[0] == entity.Uid + "#0") ||
                        string.IsNullOrWhiteSpace(variable.buffKey) || (variable.buffMetric == BuffValueMetric.RemainingVariableTicks &&
                        string.IsNullOrWhiteSpace(variable.buffVariableUid))))
                        throw new InvalidOperationException(variable.Uid + " 缺少状态、标签、状态变量名或实体连线。");
                    float value = variable.Constant;
                    if (variable.Type != VariableType.Constant && !samples.TryGetValue(InputKey(root, variable), out value))
                        throw new InvalidOperationException("缺少试算输入 " + InputKey(root, variable));
                    copy = new VariableClass { mType = NodeType.Variable, Type = VariableType.Constant, Constant = value };
                }
                else if (source is MathClass math)
                {
                    var op = new MathClass { mType = NodeType.Math, Type = math.Type };
                    for (int i = 0; i < Arity(math); i++)
                    {
                        var port = new PortSetting("输入", "MathIn", new[] { "Variable" }, false);
                        port.connectedNodes.Add(Build(NumericInput(root, math, i)));
                        op.inputPort.Add(port);
                    }
                    copy = op;
                }
                else throw new InvalidOperationException("此节点没有可试算的数值输出。");
                active.Remove(source);
                copy.NodeIndex = copies.Count;
                copies.Add(source, copy);
                return copy;
            }
            var output = Build(result);
            var state = new GraphRuntimeState { Hash = 1, NodeStates = new NodeRuntimeState[copies.Count] };
            for (int i = 0; i < copies.Count; i++) state.NodeStates[i] = new NodeRuntimeState();
            float answer = output.GetVariableValue(state);
            if (float.IsNaN(answer) || float.IsInfinity(answer)) throw new InvalidOperationException("试算结果不是有限数值。");
            return answer;
        }
    }
}
