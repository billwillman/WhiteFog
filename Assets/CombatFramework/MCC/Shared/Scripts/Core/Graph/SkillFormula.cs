using System;
using System.Collections.Generic;
using UnityEngine;

namespace SoftKitty
{
    // A pure numeric graph. The graph editor stores ordinary MCC entity, variable and math nodes.
    [CreateAssetMenu(menuName = "Soft Kitty/数值公式")]
    public sealed class SkillFormula : GraphObject
    {
        public string outputUid;
        private Root compiled;
        private NodeBase output;
        private readonly List<VariableClass> inputs = new List<VariableClass>();

        public void Invalidate() { compiled = null; }
        protected override void OnValidate() { base.OnValidate(); Invalidate(); }

        private void Compile()
        {
            if (RootSet == null || string.IsNullOrEmpty(outputUid)) throw new InvalidOperationException("请选择结果节点。");
            if (RootSet.Actions.Count + RootSet.Triggers.Count + RootSet.Handlers.Count + RootSet.Branchs.Count + RootSet.ConditionGroups.Count != 0)
                throw new InvalidOperationException("公式图只接受实体、变量和数学节点。");
            var root = new Root(RootSet);
            if (!root.NodeDic.TryGetValue(outputUid, out var result)) throw new InvalidOperationException("结果节点已删除，请重新选择。");
            inputs.Clear();
            Visit(result, new HashSet<NodeBase>(), new HashSet<NodeBase>());
            output = result;
            compiled = root;
        }

        private void Visit(NodeBase node, HashSet<NodeBase> active, HashSet<NodeBase> done)
        {
            if (done.Contains(node)) return;
            if (!active.Add(node)) throw new InvalidOperationException("连线成环：" + node.Uid);
            if (node is MathClass math)
            {
                int arity = math.ValueC_Visible() ? 3 : math.ValueB_Visible() ? 2 : 1;
                for (int i = 0; i < arity; i++)
                {
                    var links = math.inputPort[i].connectedNodes;
                    if (links.Count != 1) throw new InvalidOperationException(math.Uid + " 缺少输入 " + (i + 1));
                    Visit(links[0], active, done);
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
                inputs.Add(variable);
            }
            else throw new InvalidOperationException(node.Uid + " 不是数值节点。");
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
            foreach (var variable in inputs)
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
                    else if (context.DynamicVariableDic != null && context.DynamicVariableDic.TryGetValue(key, out value)) { }
                    else if (key.StartsWith("level.", StringComparison.Ordinal) || key.StartsWith("hit.", StringComparison.Ordinal))
                        throw new InvalidOperationException("缺少输入 " + key);
                    else value = variable.Constant;
                }
                else continue;
                state.NodeStates[variable.NodeIndex].SetHashCache(state.Hash, value);
            }
            float result = output.GetVariableValue(state);
            if (float.IsNaN(result) || float.IsInfinity(result)) throw new InvalidOperationException("公式结果不是有限数值。");
            return result;
        }

        public static string BuffStateInputKey(EntityClass owner, VariableClass variable) =>
            AttributeInputKey(owner, "BuffState." + variable.Uid);

        public static string AttributeInputKey(EntityClass entity, string attribute)
            => (entity.Type == EntityType.Specified ? entity.EntityUid : entity.Type.ToString()) + "." + attribute;
    }
}
