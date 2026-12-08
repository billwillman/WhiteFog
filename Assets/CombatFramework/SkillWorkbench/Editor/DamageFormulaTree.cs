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
            internal Term[] conditions = Array.Empty<Term>();
            internal Term[] values = Array.Empty<Term>();
            internal Term[] inputs = Array.Empty<Term>();
            internal bool isCondition;
            internal string local;
        }

        internal readonly List<Term> ordered = new List<Term>();
        internal readonly Term output;
        internal DamageFormulaTree(SkillFormula formula)
        {
            var root = formula ? formula.RootSet : null;
            if (root == null) throw new InvalidDataException("缺少数值公式或根节点。");
            try { formula.ValidateWhitelist(); }
            catch (InvalidOperationException ex) { throw new InvalidDataException(formula.name + " · " + ex.Message, ex); }

            var numericNodes = root.Maths.Cast<NodeBase>()
                .Concat(root.Variables)
                .Concat(root.Branchs.Where(b => b != null && b.Type == BranchType.Variable))
                .ToDictionary(n => n.Uid);
            var conditionNodes = root.Handlers.Cast<NodeBase>()
                .Concat(root.ConditionGroups)
                .ToDictionary(n => n.Uid);

            var done = new Dictionary<string, Term>();
            var visiting = new HashSet<string>();
            int numericCount = 0, conditionCount = 0;

            string ExtractUid(string link, NodeBase n, int port, bool allowBranchSecondPort)
            {
                int hash = string.IsNullOrEmpty(link) ? -1 : link.IndexOf('#');
                string uid = hash > 0 ? link.Substring(0, hash) : null;
                string suffix = hash > 0 ? link.Substring(hash + 1) : null;
                bool validPort = suffix == "0" ||
                    (allowBranchSecondPort && suffix == "1" && uid != null && numericNodes.TryGetValue(uid, out var src) && src is Branch);
                if (!validPort)
                    throw new InvalidDataException($"{formula.name} · {n.Uid} 输入 {port + 1} 需要一条有效连线。");
                return uid;
            }

            string Input(NodeBase n, int port, bool allowBranchSecondPort = true)
            {
                var links = n.inputPort.ElementAtOrDefault(port)?.uid;
                if (links == null || links.Count != 1)
                    throw new InvalidDataException($"{formula.name} · {n.Uid} 输入 {port + 1} 需要一条数值或实体连线。");
                return ExtractUid(links[0], n, port, allowBranchSecondPort);
            }

            string[] ConditionInputs(NodeBase n, int port)
            {
                var links = n.inputPort.ElementAtOrDefault(port)?.uid;
                if (links == null || links.Count == 0)
                    throw new InvalidDataException($"{formula.name} · {n.Uid} 缺少条件连线。");
                var uids = new string[links.Count];
                for (int i = 0; i < links.Count; i++)
                    uids[i] = ExtractUid(links[i], n, port, false);
                return uids;
            }

            Term ReadCondition(string uid)
            {
                if (string.IsNullOrEmpty(uid) || !conditionNodes.TryGetValue(uid, out var node))
                    throw new InvalidDataException(formula.name + " 缺少条件节点：" + uid);
                if (done.TryGetValue(uid, out var saved)) return saved;
                if (!visiting.Add(uid)) throw new InvalidDataException(formula.name + " 存在循环：" + uid);

                var term = new Term { node = node, isCondition = true };
                if (node is ConditionGroup cg)
                {
                    if (!Enum.IsDefined(typeof(LogicType), cg.Type))
                        throw new InvalidDataException(formula.name + " 条件组逻辑类型无效：" + uid);
                    term.conditions = ConditionInputs(cg, 0).Select(ReadCondition).ToArray();
                    term.inputs = term.conditions;
                }
                else if (node is Handler h)
                {
                    if (h.ClassName == "VariableCompare")
                    {
                        int logicRaw = h.IntValues != null && h.IntValues.Count > 0 ? h.IntValues[0] : 0;
                        if (!Enum.IsDefined(typeof(VariableCompareHandler.logics), logicRaw))
                            throw new InvalidDataException(formula.name + " 比较逻辑无效：" + uid);
                        term.values = new[] { ReadNumeric(Input(h, 0)), ReadNumeric(Input(h, 1)) };
                        term.inputs = term.values;
                    }
                    else if (h.ClassName == "VariableRange")
                    {
                        int modeRaw = h.IntValues != null && h.IntValues.Count > 0 ? h.IntValues[0] : 0;
                        int scopeRaw = h.IntValues != null && h.IntValues.Count > 1 ? h.IntValues[1] : 0;
                        if (!Enum.IsDefined(typeof(VariableRangeHandler.BoundaryModes), modeRaw) ||
                            !Enum.IsDefined(typeof(VariableRangeHandler.RangeScopes), scopeRaw))
                            throw new InvalidDataException(formula.name + " 区间模式无效：" + uid);
                        term.values = new[] { ReadNumeric(Input(h, 0)), ReadNumeric(Input(h, 1)), ReadNumeric(Input(h, 2)) };
                        term.inputs = term.values;
                    }
                    else
                    {
                        throw new InvalidDataException(formula.name + " 不支持的公式条件：" + h.ClassName);
                    }
                }
                term.local = "cond" + (++conditionCount);
                visiting.Remove(uid);
                ordered.Add(term);
                done.Add(uid, term);
                return term;
            }

            Term ReadNumeric(string uid)
            {
                if (string.IsNullOrEmpty(uid) || !numericNodes.TryGetValue(uid, out var node))
                    throw new InvalidDataException(formula.name + " 缺少数值节点：" + uid);
                if (done.TryGetValue(uid, out var saved)) return saved;
                if (!visiting.Add(uid)) throw new InvalidDataException(formula.name + " 存在循环：" + uid);
                var term = new Term { node = node };
                if (node is MathClass m)
                {
                    term.values = Enumerable.Range(0, m.ValueC_Visible() ? 3 : m.ValueB_Visible() ? 2 : 1)
                        .Select(i => ReadNumeric(Input(m, i))).ToArray();
                    term.inputs = term.values;
                }
                else if (node is Branch b)
                {
                    term.conditions = ConditionInputs(b, 0).Select(ReadCondition).ToArray();
                    term.values = new[] { ReadNumeric(Input(b, 1)), ReadNumeric(Input(b, 2)) };
                    term.inputs = term.conditions.Concat(term.values).ToArray();
                }
                else if (node is VariableClass v && (v.Type == VariableType.Attribute || v.Type == VariableType.BuffState))
                {
                    string entity = Input(v, 0, false);
                    term.owner = root.Entities.Find(e => e.Uid == entity) ?? throw new InvalidDataException(formula.name + " 的属性缺少实体：" + uid);
                    if (v.Type == VariableType.BuffState && (string.IsNullOrWhiteSpace(v.buffKey) ||
                        (v.buffMetric == BuffValueMetric.RemainingVariableTicks && string.IsNullOrWhiteSpace(v.buffVariableUid))))
                        throw new InvalidDataException(formula.name + " 缺少状态、标签或状态变量名：" + uid);
                    if (v.Type == VariableType.Attribute && string.IsNullOrWhiteSpace(v.AttributeKey)) throw new InvalidDataException(formula.name + " 属性 UID 为空。");
                }
                else if (node is VariableClass p && p.Type == VariableType.DynamicVariable && string.IsNullOrWhiteSpace(p.VariableUid))
                    throw new InvalidDataException(formula.name + " 动态参数名为空。");
                term.local = "value" + (++numericCount);
                visiting.Remove(uid);
                ordered.Add(term);
                done.Add(uid, term);
                return term;
            }
            output = ReadNumeric(formula.outputUid);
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

        private static string VariableExpr(string name, Term t, VariableClass v) => v.Type switch
        {
            VariableType.BuffState => $"input.BuffState({name}_{t.local}Owner, (BuffValueScope){(int)v.buffScope}, (BuffValueMetric){(int)v.buffMetric}, {Literal(v.buffKey)}, {Literal(v.buffVariableUid)}, {Number(v.Constant)})",
            VariableType.Attribute => $"input.Attribute({name}_{t.local}Owner, {Literal(v.AttributeKey)})",
            VariableType.DynamicVariable => $"input.Parameter({Literal(v.VariableUid)}, {Number(v.Constant)})",
            VariableType.Constant => Number(v.Constant),
            VariableType.Random => $"input.Random({Literal(v.Uid)}, {Number(v.Constant)}, {Number(v.Max)})",
            _ => throw new InvalidDataException("未知的变量类型：" + v.Type)
        };

        private static string MathExpr(MathType op, IReadOnlyList<string> args)
        {
            string a = args[0], b = args.Count > 1 ? args[1] : null;
            return op switch
            {
                MathType.Add => $"{a} + {b}",
                MathType.Substract => $"{a} - {b}",
                MathType.Multiply => $"{a} * {b}",
                MathType.Divide => $"{b} == 0f ? 0f : {a} / {b}",
                MathType.OneMinus => $"1f - {a}",
                MathType.DivRem => $"{a} % {b}",
                MathType.Power => $"Mathf.Pow({a}, {b})",
                MathType.Sqrt or MathType.Floor or MathType.Ceil or MathType.Round or MathType.Abs
                    or MathType.Min or MathType.Max or MathType.Clamp or MathType.Lerp =>
                    $"Mathf.{op}({string.Join(", ", args)})",
                _ => throw new InvalidDataException("未知的数学运算：" + op)
            };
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

            bool hasBranches = ordered.Any(t => t.isCondition || t.node is Branch);
            if (!hasBranches)
            {
                foreach (var t in ordered)
                {
                    string expr = t.node is VariableClass v
                        ? VariableExpr(name, t, v)
                        : MathExpr(((MathClass)t.node).Type, t.inputs.Select(x => x.local).ToArray());
                    code.AppendLine($"            float {t.local} = {expr};");
                }
                code.AppendLine($"            return Inputs.Finite({output.local});");
                return code.AppendLine("        }").ToString();
            }

            foreach (var t in ordered)
            {
                string valType = t.isCondition ? "bool" : "float";
                string initVal = t.isCondition ? "false" : "0f";
                code.AppendLine($"            bool has_{t.local} = false; {valType} cache_{t.local} = {initVal};");
            }

            foreach (var t in ordered)
            {
                string retType = t.isCondition ? "bool" : "float";
                code.AppendLine($"            {retType} Eval_{t.local}()");
                code.AppendLine("            {");
                code.AppendLine($"                if (has_{t.local}) return cache_{t.local};");
                if (t.node is VariableClass v)
                {
                    code.AppendLine($"                float result = {VariableExpr(name, t, v)};");
                }
                else if (t.node is MathClass math)
                {
                    var argNames = new string[t.values.Length];
                    for (int i = 0; i < t.values.Length; i++)
                    {
                        argNames[i] = "arg" + i;
                        code.AppendLine($"                float {argNames[i]} = Eval_{t.values[i].local}();");
                    }
                    code.AppendLine($"                float result = {MathExpr(math.Type, argNames)};");
                }
                else if (t.node is Branch)
                {
                    string condExpr = string.Join(" && ", t.conditions.Select(c => $"Eval_{c.local}()"));
                    code.AppendLine($"                bool matched = {condExpr};");
                    code.AppendLine($"                float result = matched ? Eval_{t.values[0].local}() : Eval_{t.values[1].local}();");
                }
                else if (t.node is ConditionGroup cg)
                {
                    if (cg.Type == LogicType.Xor)
                    {
                        code.AppendLine("                int match = 0;");
                        foreach (var c in t.conditions)
                            code.AppendLine($"                if (Eval_{c.local}()) match++;");
                        code.AppendLine($"                bool result = match > 0 && match < {t.conditions.Length};");
                    }
                    else
                    {
                        string expr = cg.Type switch
                        {
                            LogicType.And => string.Join(" && ", t.conditions.Select(c => $"Eval_{c.local}()")),
                            LogicType.Or => string.Join(" || ", t.conditions.Select(c => $"Eval_{c.local}()")),
                            LogicType.Nor => $"!({string.Join(" || ", t.conditions.Select(c => $"Eval_{c.local}()"))})",
                            _ => throw new InvalidDataException("未知的条件组逻辑：" + cg.Type)
                        };
                        code.AppendLine($"                bool result = {expr};");
                    }
                }
                else if (t.node is Handler h)
                {
                    if (h.ClassName == "VariableCompare")
                    {
                        var logic = (VariableCompareHandler.logics)(h.IntValues != null && h.IntValues.Count > 0 ? h.IntValues[0] : 0);
                        string cmpOp = logic switch
                        {
                            VariableCompareHandler.logics.Greater => ">",
                            VariableCompareHandler.logics.Greater_Or_Equal => ">=",
                            VariableCompareHandler.logics.Equal => "==",
                            VariableCompareHandler.logics.Less_Or_Equal => "<=",
                            VariableCompareHandler.logics.Less => "<",
                            VariableCompareHandler.logics.Different => "!=",
                            _ => throw new InvalidDataException("未知的比较逻辑：" + logic)
                        };
                        code.AppendLine($"                float lhs = Eval_{t.values[0].local}(), rhs = Eval_{t.values[1].local}();");
                        code.AppendLine($"                bool result = lhs {cmpOp} rhs;");
                    }
                    else
                    {
                        int mode = h.IntValues != null && h.IntValues.Count > 0 ? h.IntValues[0] : 0;
                        int scope = h.IntValues != null && h.IntValues.Count > 1 ? h.IntValues[1] : 0;
                        code.AppendLine($"                float x = Eval_{t.values[0].local}(), lo = Eval_{t.values[1].local}(), hi = Eval_{t.values[2].local}();");
                        code.AppendLine($"                bool result = VariableRangeHandler.Evaluate(x, lo, hi, (VariableRangeHandler.BoundaryModes){mode}, (VariableRangeHandler.RangeScopes){scope});");
                    }
                }
                code.AppendLine($"                has_{t.local} = true;");
                code.AppendLine($"                return cache_{t.local} = result;");
                code.AppendLine("            }");
            }
            code.AppendLine($"            return Inputs.Finite(Eval_{output.local}());");
            return code.AppendLine("        }").ToString();
        }
    }
}
