using System;
using System.Collections.Generic;
using UnityEngine;

namespace SoftKitty
{
    // A pure numeric graph. Supports ordinary MCC entity, variable, math, and stateless numeric branch/condition nodes.
    [CreateAssetMenu(menuName = "Soft Kitty/数值公式")]
    public sealed class SkillFormula : GraphObject
    {
        public string outputUid;
        private Root compiled;
        private NodeBase output;

        public static bool IsAllowedHandlerClass(string className) =>
            className == "VariableRange" || className == "VariableCompare";

        public void Invalidate() { compiled = null; }
        public override void InvalidateCompiledGraph()
        {
            base.InvalidateCompiledGraph();
            Invalidate();
        }
        protected override void OnValidate() { base.OnValidate(); Invalidate(); }

        public void ValidateWhitelist()
        {
            if (RootSet == null) throw new InvalidOperationException("缺少公式根节点。");
            if (RootSet.Actions.Count != 0 || RootSet.Triggers.Count != 0)
                throw new InvalidOperationException("公式图不能包含动作或触发器节点。");
            for (int i = 0; i < RootSet.Branchs.Count; i++)
            {
                var branch = RootSet.Branchs[i];
                if (branch == null || branch.Type != BranchType.Variable)
                    throw new InvalidOperationException((branch?.Uid ?? "Branch") + " 在公式图中只能使用数值分支（Variable）。");
            }
            for (int i = 0; i < RootSet.Handlers.Count; i++)
            {
                var handler = RootSet.Handlers[i];
                if (handler == null || !IsAllowedHandlerClass(handler.ClassName))
                    throw new InvalidOperationException((handler?.Uid ?? "Handler") + " 在公式图中只支持区间判断或比较变量条件。");
                if (handler.StateType != HandlerStateType.Default)
                    throw new InvalidOperationException(handler.Uid + " 在公式图中必须使用即时判断（Default）状态模式。");
            }
        }

        private void Compile()
        {
            if (RootSet == null || string.IsNullOrEmpty(outputUid)) throw new InvalidOperationException("请选择结果节点。");
            ValidateWhitelist();
            var root = new Root(RootSet);
            if (!root.NodeDic.TryGetValue(outputUid, out var result)) throw new InvalidOperationException("结果节点已删除，请重新选择。");
            VisitNumeric(result, new HashSet<NodeBase>(), new HashSet<NodeBase>());
            output = result;
            compiled = root;
        }

        private static void VisitNumeric(NodeBase node, HashSet<NodeBase> active, HashSet<NodeBase> done)
        {
            if (!(node is MathClass || node is VariableClass || (node is Branch br && br.Type == BranchType.Variable)))
                throw new InvalidOperationException((node?.Uid ?? "空节点") + " 不是数值节点。");
            if (done.Contains(node)) return;
            if (!active.Add(node)) throw new InvalidOperationException("连线成环：" + node.Uid);
            if (node is MathClass math)
            {
                int arity = math.ValueC_Visible() ? 3 : math.ValueB_Visible() ? 2 : 1;
                for (int i = 0; i < arity; i++)
                {
                    var links = math.inputPort[i].connectedNodes;
                    if (links.Count != 1) throw new InvalidOperationException(math.Uid + " 缺少输入 " + (i + 1));
                    VisitNumeric(links[0], active, done);
                }
            }
            else if (node is VariableClass variable)
            {
                if ((variable.Type == VariableType.Attribute || variable.Type == VariableType.BuffState) && (variable.inputPort[0].connectedNodes.Count != 1 ||
                    !(variable.inputPort[0].connectedNodes[0] is EntityClass)))
                    throw new InvalidOperationException(variable.Uid + " 的属性必须连接一个实体。");
                if (variable.Type == VariableType.DynamicVariable && string.IsNullOrWhiteSpace(variable.VariableUid))
                    throw new InvalidOperationException(variable.Uid + " 的参数名为空。");
                if (variable.Type == VariableType.BuffState &&
                    (string.IsNullOrWhiteSpace(variable.buffKey) ||
                    (variable.buffMetric == BuffValueMetric.RemainingVariableTicks && string.IsNullOrWhiteSpace(variable.buffVariableUid))))
                    throw new InvalidOperationException(variable.Uid + " 缺少状态、标签或状态变量名。");
                if (variable.Type == VariableType.Attribute && string.IsNullOrWhiteSpace(variable.AttributeKey))
                    throw new InvalidOperationException(variable.Uid + " 的属性 UID 为空。");
            }
            else if (node is Branch branch)
            {
                if (branch.inputPort.Count < 3 || branch.inputPort[0].connectedNodes.Count == 0)
                    throw new InvalidOperationException(branch.Uid + " 缺少分支条件连线。");
                for (int i = 0; i < branch.inputPort[0].connectedNodes.Count; i++)
                    VisitCondition(branch.inputPort[0].connectedNodes[i], active, done);
                if (branch.inputPort[1].connectedNodes.Count != 1)
                    throw new InvalidOperationException(branch.Uid + " 缺少成立（True）数值输入。");
                VisitNumeric(branch.inputPort[1].connectedNodes[0], active, done);
                if (branch.inputPort[2].connectedNodes.Count != 1)
                    throw new InvalidOperationException(branch.Uid + " 缺少不成立（False）数值输入。");
                VisitNumeric(branch.inputPort[2].connectedNodes[0], active, done);
            }
            active.Remove(node);
            done.Add(node);
        }

        private static void VisitCondition(NodeBase node, HashSet<NodeBase> active, HashSet<NodeBase> done)
        {
            if (!(node is ConditionGroup || node is Handler))
                throw new InvalidOperationException((node?.Uid ?? "空节点") + " 不是受支持的公式条件节点。");
            if (done.Contains(node)) return;
            if (!active.Add(node)) throw new InvalidOperationException("连线成环：" + node.Uid);
            if (node is ConditionGroup group)
            {
                if (!Enum.IsDefined(typeof(LogicType), group.Type))
                    throw new InvalidOperationException(group.Uid + " 条件组逻辑类型无效。");
                if (group.inputPort.Count == 0 || group.inputPort[0].connectedNodes.Count == 0)
                    throw new InvalidOperationException(group.Uid + " 条件组缺少输入条件。");
                for (int i = 0; i < group.inputPort[0].connectedNodes.Count; i++)
                    VisitCondition(group.inputPort[0].connectedNodes[i], active, done);
            }
            else if (node is Handler handler)
            {
                if (!IsAllowedHandlerClass(handler.ClassName))
                    throw new InvalidOperationException(handler.Uid + " 在公式图中只支持区间判断或比较变量条件。");
                if (handler.StateType != HandlerStateType.Default)
                    throw new InvalidOperationException(handler.Uid + " 在公式图中必须使用即时判断（Default）状态模式。");
                if (handler.ClassName == "VariableCompare")
                {
                    int logicRaw = handler.IntValues != null && handler.IntValues.Count > 0 ? handler.IntValues[0] : 0;
                    if (!Enum.IsDefined(typeof(VariableCompareHandler.logics), logicRaw))
                        throw new InvalidOperationException(handler.Uid + " 比较逻辑无效。");
                    for (int i = 0; i < 2; i++)
                    {
                        if (handler.inputPort.Count <= i || handler.inputPort[i].connectedNodes.Count != 1)
                            throw new InvalidOperationException(handler.Uid + " 缺少比较输入 " + (i + 1));
                        VisitNumeric(handler.inputPort[i].connectedNodes[0], active, done);
                    }
                }
                else if (handler.ClassName == "VariableRange")
                {
                    int modeRaw = handler.IntValues != null && handler.IntValues.Count > 0 ? handler.IntValues[0] : 0;
                    int scopeRaw = handler.IntValues != null && handler.IntValues.Count > 1 ? handler.IntValues[1] : 0;
                    if (!Enum.IsDefined(typeof(VariableRangeHandler.BoundaryModes), modeRaw) ||
                        !Enum.IsDefined(typeof(VariableRangeHandler.RangeScopes), scopeRaw))
                        throw new InvalidOperationException(handler.Uid + " 区间模式无效。");
                    for (int i = 0; i < 3; i++)
                    {
                        if (handler.inputPort.Count <= i || handler.inputPort[i].connectedNodes.Count != 1)
                            throw new InvalidOperationException(handler.Uid + " 缺少区间输入 " + (i + 1));
                        VisitNumeric(handler.inputPort[i].connectedNodes[0], active, done);
                    }
                }
            }
            active.Remove(node);
            done.Add(node);
        }

        // sampleInputs is optional and is used by the standalone calculator without spawning actors.
        public float Evaluate(RootRuntimeState context, IDictionary<string, float> sampleInputs = null)
            => EvaluateInputs(context, sampleInputs, context.CasterSnapshot);

        public float EvaluateWithAttributes(RootRuntimeState context, SkillAttributeSnapshot casterSnapshot)
            => EvaluateInputs(context, null, casterSnapshot);

        private float EvaluateInputs(RootRuntimeState context, IDictionary<string, float> sampleInputs, SkillAttributeSnapshot casterSnapshot)
        {
            if (compiled == null) Compile();
            var state = new GraphRuntimeState();
            compiled.InitRuntimeState(ref state);
            state.RootState = context;
            state.CasterSnapshot = casterSnapshot;
            state.Hash = 1;
            float result = EvalNumeric(output, state, sampleInputs);
            if (float.IsNaN(result) || float.IsInfinity(result)) throw new InvalidOperationException("公式结果不是有限数值。");
            return result;
        }

        private static float EvalNumeric(NodeBase node, GraphRuntimeState state, IDictionary<string, float> sampleInputs)
        {
            if (state.NodeStates[node.NodeIndex].lastHash == state.Hash)
                return state.NodeStates[node.NodeIndex].lastFloat;

            if (node is VariableClass variable)
            {
                float value;
                if (variable.Type == VariableType.Attribute)
                {
                    var owner = (EntityClass)variable.inputPort[0].connectedNodes[0];
                    string key = AttributeInputKey(owner, variable.AttributeKey);
                    if (sampleInputs != null && sampleInputs.TryGetValue(key, out value))
                        AttributeObject.RequireDefinition(variable.AttributeKey, variable.Uid);
                    else
                    {
                        var entity = owner.GetEntity(state);
                        if (entity == null && !state.RootState.isHitReaction && !state.HasSnapshotFor(null, owner))
                            throw new InvalidOperationException("无法读取实体属性 " + key);
                        value = state.ReadAttribute(entity, owner, variable.AttributeKey);
                    }
                }
                else if (variable.Type == VariableType.BuffState)
                {
                    var owner = (EntityClass)variable.inputPort[0].connectedNodes[0];
                    if (sampleInputs == null || !sampleInputs.TryGetValue(BuffStateInputKey(owner, variable), out value))
                        value = Entity.EvaluateBuffState(owner.GetEntity(state), variable.buffScope, variable.buffMetric,
                            variable.buffKey, variable.buffVariableUid, variable.Constant);
                }
                else if (variable.Type == VariableType.DynamicVariable)
                {
                    string key = variable.VariableUid;
                    if (sampleInputs != null && sampleInputs.TryGetValue(key, out value)) { }
                    else if (state.RootState.DynamicVariableDic != null && state.RootState.DynamicVariableDic.TryGetValue(key, out value)) { }
                    else if (key.StartsWith("level.", StringComparison.Ordinal) || key.StartsWith("hit.", StringComparison.Ordinal))
                        throw new InvalidOperationException("缺少输入 " + key);
                    else value = variable.Constant;
                }
                else if (variable.Type == VariableType.Random)
                {
                    if (sampleInputs != null && sampleInputs.TryGetValue(variable.Uid, out value))
                        return state.NodeStates[variable.NodeIndex].SetHashCache(state.Hash, value);
                    return variable.Value(state);
                }
                else
                {
                    value = variable.Constant;
                }
                return state.NodeStates[variable.NodeIndex].SetHashCache(state.Hash, value);
            }

            if (node is MathClass math)
            {
                int arity = math.ValueC_Visible() ? 3 : math.ValueB_Visible() ? 2 : 1;
                for (int i = 0; i < arity; i++)
                    EvalNumeric(math.inputPort[i].connectedNodes[0], state, sampleInputs);
                return state.NodeStates[math.NodeIndex].SetHashCache(state.Hash, math.EqualTo(state));
            }

            var branch = (Branch)node;
            bool matched = true;
            var conditions = branch.inputPort[0].connectedNodes;
            for (int i = 0; i < conditions.Count; i++)
            {
                if (!EvalCondition(conditions[i], state, sampleInputs))
                {
                    matched = false;
                    break;
                }
            }
            float chosen = EvalNumeric(branch.inputPort[matched ? 1 : 2].connectedNodes[0], state, sampleInputs);
            state.NodeStates[branch.NodeIndex].lastBool = matched;
            return state.NodeStates[branch.NodeIndex].SetHashCache(state.Hash, chosen);
        }

        private static bool EvalCondition(NodeBase node, GraphRuntimeState state, IDictionary<string, float> sampleInputs)
        {
            if (state.NodeStates[node.NodeIndex].lastHash == state.Hash)
                return state.NodeStates[node.NodeIndex].lastBool;

            bool result;
            if (node is ConditionGroup group)
            {
                var items = group.inputPort[0].connectedNodes;
                switch (group.Type)
                {
                    case LogicType.And:
                        result = true;
                        for (int i = 0; i < items.Count; i++)
                            if (!EvalCondition(items[i], state, sampleInputs)) { result = false; break; }
                        break;
                    case LogicType.Or:
                        result = false;
                        for (int i = 0; i < items.Count; i++)
                            if (EvalCondition(items[i], state, sampleInputs)) { result = true; break; }
                        break;
                    case LogicType.Nor:
                        result = true;
                        for (int i = 0; i < items.Count; i++)
                            if (EvalCondition(items[i], state, sampleInputs)) { result = false; break; }
                        break;
                    case LogicType.Xor:
                        int match = 0;
                        for (int i = 0; i < items.Count; i++)
                            if (EvalCondition(items[i], state, sampleInputs)) match++;
                        result = match > 0 && match < items.Count;
                        break;
                    default:
                        result = false;
                        break;
                }
            }
            else if (node is VariableRangeHandler range)
            {
                float x = EvalNumeric(range.inputPort[0].connectedNodes[0], state, sampleInputs);
                float a = EvalNumeric(range.inputPort[1].connectedNodes[0], state, sampleInputs);
                float b = EvalNumeric(range.inputPort[2].connectedNodes[0], state, sampleInputs);
                result = VariableRangeHandler.Evaluate(x, a, b, range.boundaryMode, range.rangeScope);
            }
            else
            {
                var compare = (VariableCompareHandler)node;
                float a = EvalNumeric(compare.inputPort[0].connectedNodes[0], state, sampleInputs);
                float b = EvalNumeric(compare.inputPort[1].connectedNodes[0], state, sampleInputs);
                result = compare.logic switch
                {
                    VariableCompareHandler.logics.Greater => a > b,
                    VariableCompareHandler.logics.Greater_Or_Equal => a >= b,
                    VariableCompareHandler.logics.Equal => a == b,
                    VariableCompareHandler.logics.Less_Or_Equal => a <= b,
                    VariableCompareHandler.logics.Less => a < b,
                    VariableCompareHandler.logics.Different => a != b,
                    _ => false
                };
            }
            return state.NodeStates[node.NodeIndex].SetHashCache(state.Hash, result);
        }

        public static string BuffStateInputKey(EntityClass owner, VariableClass variable) =>
            AttributeInputKey(owner, "BuffState." + variable.Uid);

        public static string AttributeInputKey(EntityClass entity, string attribute)
            => (entity.Type == EntityType.Specified ? entity.EntityUid : entity.Type.ToString()) + "." + attribute;
    }
}
