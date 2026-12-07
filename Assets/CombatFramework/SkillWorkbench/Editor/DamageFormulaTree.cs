using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace SoftKitty
{
    // Resolve saved MCC ports starting at the runtime output. Shared inputs are emitted once per formula.
    internal sealed class DamageFormulaTree
    {
        internal sealed class Term
        {
            internal NodeBase node;
            internal EntityClass owner;
            internal Term[] inputs;
            internal string local;
        }

        internal readonly List<Term> ordered = new List<Term>();
        internal readonly Term output;
        internal DamageFormulaTree(SkillFormula formula)
        {
            var root = formula ? formula.RootSet : null;
            if (root == null) throw new InvalidDataException("缺少数值公式或根节点。");
            if (root.Actions.Count + root.Triggers.Count + root.Handlers.Count + root.Branchs.Count + root.ConditionGroups.Count != 0)
                throw new InvalidDataException(formula.name + " 只能包含实体、数值和数学节点。");
            var nodes = root.Maths.Cast<NodeBase>().Concat(root.Variables).ToDictionary(n => n.Uid);
            var done = new Dictionary<string, Term>();
            var visiting = new HashSet<string>();
            string Input(NodeBase n, int port)
            {
                var links = n.inputPort.ElementAtOrDefault(port)?.uid;
                if (links == null || links.Count != 1 || !links[0].EndsWith("#0", StringComparison.Ordinal))
                    throw new InvalidDataException($"{formula.name} · {n.Uid} 输入 {port + 1} 需要一条数值或实体连线。");
                return links[0].Substring(0, links[0].Length - 2);
            }
            Term Read(string uid)
            {
                if (string.IsNullOrEmpty(uid) || !nodes.TryGetValue(uid, out var node))
                    throw new InvalidDataException(formula.name + " 缺少数值节点：" + uid);
                if (done.TryGetValue(uid, out var saved)) return saved;
                if (!visiting.Add(uid)) throw new InvalidDataException(formula.name + " 存在循环：" + uid);
                var term = new Term { node = node, inputs = Array.Empty<Term>() };
                if (node is MathClass m)
                    term.inputs = Enumerable.Range(0, m.ValueC_Visible() ? 3 : m.ValueB_Visible() ? 2 : 1)
                        .Select(i => Read(Input(m, i))).ToArray();
                else if (node is VariableClass v && (v.Type == VariableType.Attribute || v.Type == VariableType.BuffState))
                {
                    string entity = Input(v, 0);
                    term.owner = root.Entities.Find(e => e.Uid == entity) ?? throw new InvalidDataException(formula.name + " 的属性缺少实体：" + uid);
                    if (v.Type == VariableType.BuffState && (string.IsNullOrWhiteSpace(v.buffKey) ||
                        (v.buffMetric == BuffValueMetric.RemainingVariableTicks && string.IsNullOrWhiteSpace(v.buffVariableUid))))
                        throw new InvalidDataException(formula.name + " 缺少状态、标签或状态变量名：" + uid);
                    if (v.Type == VariableType.Attribute && string.IsNullOrWhiteSpace(v.AttributeKey)) throw new InvalidDataException(formula.name + " 属性 UID 为空。");
                }
                else if (node is VariableClass p && p.Type == VariableType.DynamicVariable && string.IsNullOrWhiteSpace(p.VariableUid))
                    throw new InvalidDataException(formula.name + " 动态参数名为空。");
                term.local = "value" + (ordered.Count + 1);
                visiting.Remove(uid);
                ordered.Add(term);
                done.Add(uid, term);
                return term;
            }
            output = Read(formula.outputUid);
        }

        internal static string Literal(string value)
        {
            var text = new StringBuilder("\"");
            foreach (char c in value ?? "")
            {
                if (c == '\\' || c == '"') text.Append('\\').Append(c);
                else if (char.IsControl(c) || char.IsSurrogate(c) || c == '\u2028' || c == '\u2029')
                    text.Append("\\u").Append(((int)c).ToString("x4"));
                else text.Append(c);
            }
            return text.Append('"').ToString();
        }

        private static string Number(float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) throw new InvalidDataException("公式中存在非有限常量。");
            return value.ToString("R", CultureInfo.InvariantCulture) + "f";
        }

        internal string WriteMethod(string name)
        {
            var code = new StringBuilder();
            foreach (var t in ordered.Where(x => x.owner != null))
            {
                if (!Enum.IsDefined(typeof(EntityType), t.owner.Type)) throw new InvalidDataException("未知实体类型。");
                code.AppendLine($"        private static readonly EntityClass {name}_{t.local}Owner = new EntityClass {{ Type = EntityType.{t.owner.Type}, EntityUid = {Literal(t.owner.EntityUid)} }};");
            }
            code.AppendLine($"        private static float {name}(Inputs input)");
            code.AppendLine("        {");
            foreach (var t in ordered)
            {
                string expr;
                if (t.node is VariableClass v)
                {
                    expr = v.Type switch {
                        VariableType.BuffState => $"input.BuffState({name}_{t.local}Owner, (BuffValueScope){(int)v.buffScope}, (BuffValueMetric){(int)v.buffMetric}, {Literal(v.buffKey)}, {Literal(v.buffVariableUid)}, {Number(v.Constant)})",
                        VariableType.Attribute => $"input.Attribute({name}_{t.local}Owner, {Literal(v.AttributeKey)})",
                        VariableType.DynamicVariable => $"input.Parameter({Literal(v.VariableUid)}, {Number(v.Constant)})",
                        VariableType.Constant => Number(v.Constant),
                        VariableType.Random => $"input.Random({Literal(v.Uid)}, {Number(v.Constant)}, {Number(v.Max)})",
                        _ => throw new InvalidDataException("未知的变量类型：" + v.Type)
                    };
                }
                else
                {
                    var op = ((MathClass)t.node).Type;
                    string a = t.inputs[0].local, b = t.inputs.ElementAtOrDefault(1)?.local;
                    expr = op switch {
                        MathType.Add => $"{a} + {b}", MathType.Substract => $"{a} - {b}",
                        MathType.Multiply => $"{a} * {b}", MathType.Divide => $"{b} == 0f ? 0f : {a} / {b}",
                        MathType.OneMinus => $"1f - {a}", MathType.DivRem => $"{a} % {b}",
                        MathType.Power => $"Mathf.Pow({a}, {b})",
                        MathType.Sqrt or MathType.Floor or MathType.Ceil or MathType.Round or MathType.Abs
                            or MathType.Min or MathType.Max or MathType.Clamp or MathType.Lerp =>
                            $"Mathf.{op}({string.Join(", ", t.inputs.Select(x => x.local))})",
                        _ => throw new InvalidDataException("未知的数学运算：" + op)
                    };
                }
                code.AppendLine($"            float {t.local} = {expr};");
            }
            code.AppendLine($"            return Inputs.Finite({output.local});");
            return code.AppendLine("        }").ToString();
        }
    }
}
