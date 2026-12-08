using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SoftKitty.MasterCombatCore;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace SoftKitty.Tests
{
    [InitializeOnLoad]
    public static class SkillFormulaBranchRegression
    {
        private const string Key = "SoftKitty.Tests.SkillFormulaBranch.";

        private static string Folder => SessionState.GetString(Key + "folder", "");
        private static readonly Stack<IEnumerator> routines = new();
        private static int assertions;
        private static int lastFrame;
        private static double deadline;
        private static string failure;
        private static Scene battle;
        private static string templateUid;

        static SkillFormulaBranchRegression()
        {
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
            EditorApplication.update += PollPendingPhase;
        }

        private static void Check(bool condition, string label)
        {
            if (!condition) throw new InvalidOperationException("断言失败：" + label);
            assertions++;
        }

        private static void ExpectThrows<TException>(System.Action call, string expectedSubstring, string label)
            where TException : Exception
        {
            try
            {
                call();
            }
            catch (TException ex)
            {
                Check(string.IsNullOrEmpty(expectedSubstring) || ex.Message.Contains(expectedSubstring),
                    $"{label} (异常信息: {ex.Message})");
                return;
            }
            throw new InvalidOperationException($"预期抛出 {typeof(TException).Name} 但未抛出：{label}");
        }

        private static T SaveAsset<T>(T obj, string name) where T : Object
        {
            obj.name = name;
            string path = Folder + "/" + name + ".asset";
            AssetDatabase.CreateAsset(obj, path);
            return obj;
        }

        private static void Wire(NodeBase from, int outPort, NodeBase to, int inPort)
        {
            string outRef = to.Uid + "#" + inPort;
            string inRef = from.Uid + "#" + outPort;
            if (!from.outputPort[outPort].uid.Contains(outRef))
                from.outputPort[outPort].uid.Add(outRef);
            if (!to.inputPort[inPort].uid.Contains(inRef))
                to.inputPort[inPort].uid.Add(inRef);
        }

        private static VariableClass AddConst(Root root, float value)
        {
            var v = new VariableClass(root) { Type = VariableType.Constant, Constant = value };
            root.Variables.Add(v);
            return v;
        }

        private static VariableClass AddDyn(Root root, string key, float fallback = 0f)
        {
            var v = new VariableClass(root) { Type = VariableType.DynamicVariable, VariableUid = key, Constant = fallback };
            root.Variables.Add(v);
            return v;
        }

        private static VariableClass AddAttr(Root root, EntityClass entity, string attrKey)
        {
            var v = new VariableClass(root) { Type = VariableType.Attribute, AttributeKey = attrKey };
            root.Variables.Add(v);
            Wire(entity, 0, v, 0);
            return v;
        }

        private static MathClass AddMath(Root root, MathType op, NodeBase a, NodeBase b = null)
        {
            var m = new MathClass(root) { Type = op };
            root.Maths.Add(m);
            Wire(a, 0, m, 0);
            if (b != null) Wire(b, 0, m, 1);
            return m;
        }

        private static Handler AddRange(Root root, NodeBase x, NodeBase lo, NodeBase hi,
            VariableRangeHandler.BoundaryModes boundary,
            VariableRangeHandler.RangeScopes scope = VariableRangeHandler.RangeScopes.Inside)
        {
            var h = new Handler(root) { ClassName = "VariableRange", StateType = HandlerStateType.Default };
            h.ResetInputPortSetting();
            h.IntValues = new List<int> { (int)boundary, (int)scope };
            root.Handlers.Add(h);
            Wire(x, 0, h, 0);
            Wire(lo, 0, h, 1);
            Wire(hi, 0, h, 2);
            return h;
        }

        private static Handler AddCompare(Root root, NodeBase a, NodeBase b, VariableCompareHandler.logics logic)
        {
            var h = new Handler(root) { ClassName = "VariableCompare", StateType = HandlerStateType.Default };
            h.ResetInputPortSetting();
            h.IntValues = new List<int> { (int)logic };
            root.Handlers.Add(h);
            Wire(a, 0, h, 0);
            Wire(b, 0, h, 1);
            return h;
        }

        private static ConditionGroup AddGroup(Root root, LogicType logic, params NodeBase[] conditions)
        {
            var g = new ConditionGroup(root) { Type = logic };
            root.ConditionGroups.Add(g);
            foreach (var c in conditions)
                Wire(c, 0, g, 0);
            return g;
        }

        private static Branch AddVarBranch(Root root, NodeBase condition, NodeBase whenTrue, NodeBase whenFalse)
        {
            var b = new Branch(root) { Type = BranchType.Variable };
            b.FormatPort();
            root.Branchs.Add(b);
            Wire(condition, 0, b, 0);
            Wire(whenTrue, 0, b, 1);
            Wire(whenFalse, 0, b, 2);
            return b;
        }

        private static SkillFormula NewEmptyFormula(string name)
        {
            var f = ScriptableObject.CreateInstance<SkillFormula>();
            f.name = name;
            f.RootSet = SkillWorkbench.CreateSkillRoot(0, false);
            return f;
        }

        public static void RunFromCommandLine()
        {
            if (!Application.isBatchMode)
                throw new InvalidOperationException("Batch mode required.");

            string project = Path.GetDirectoryName(Path.GetFullPath(Application.dataPath));
            string tempRoot = Path.GetFullPath(Path.GetTempPath());
            if (project == null || !project.StartsWith(tempRoot, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("必须在 $env:TEMP 隔离镜像工程中运行 SkillFormulaBranchRegression。");

            assertions = 0;
            failure = null;
            try
            {
                string folder = "__FormulaBranchTest" + Guid.NewGuid().ToString("N");
                AssetDatabase.CreateFolder("Assets/Resources", folder);
                SessionState.SetString(Key + "folder", "Assets/Resources/" + folder);

                // 0. Guarantee zero diff on all existing committed DamageFlow_*.cs files!
                DamageProgramExport.CheckBuild();
                assertions++;

                RunWhitelistNegativeChecks();
                RunThreeConsumerPiecewiseAndXorChecks();
                PrepareRuntimeAndGeneratedFlowFixtures();

                var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                Check(EditorSceneManager.SaveScene(scene, Folder + "/FormulaBranchBattle.unity"), "保存分段公式测试场景");
                EditorSceneManager.playModeStartScene = AssetDatabase.LoadAssetAtPath<SceneAsset>(Folder + "/FormulaBranchBattle.unity");

                SessionState.SetInt(Key + "assertions", assertions);
                SessionState.SetString(Key + "phase", "wait_compile");
                AssetDatabase.Refresh(ImportAssetOptions.ForceUpdate);
            }
            catch (Exception ex)
            {
                Finish(ex.ToString());
            }
        }

        private static void PollPendingPhase()
        {
            string phase = SessionState.GetString(Key + "phase", "");
            if (phase != "wait_compile") return;
            if (EditorApplication.isCompiling || EditorApplication.isUpdating) return;

            try
            {
                assertions = SessionState.GetInt(Key + "assertions", 0);
                var flow = AssetDatabase.LoadAssetAtPath<SkillDamageFlow>(Folder + "/RuntimePiecewiseFlow.asset");
                Check(flow != null && !string.IsNullOrEmpty(flow.generatedType), "加载生成的分段伤害流程");
                var program = GeneratedDamageProgram.Resolve(flow.generatedType);
                Check(program != null, "Roslyn 编译并注册分段伤害流程 GeneratedDamageProgram 成功");

                SessionState.SetInt(Key + "assertions", assertions);
                SessionState.SetString(Key + "phase", "playing");
                EditorApplication.EnterPlaymode();
            }
            catch (Exception ex)
            {
                SessionState.SetString(Key + "phase", "");
                Finish(ex.ToString());
            }
        }

        private static void RunWhitelistNegativeChecks()
        {
            var ctx = new RootRuntimeState { DynamicVariableDic = new Dictionary<string, float>() };

            // 1. Disallowed Action node
            {
                var f = NewEmptyFormula("BadActionFormula");
                var c = AddConst(f.RootSet, 1f);
                f.RootSet.Actions.Add(new Action(f.RootSet));
                f.outputUid = c.Uid;
                ExpectThrows<InvalidOperationException>(() => f.Evaluate(ctx), "不能包含动作或触发器", "拒绝 Action");
                ExpectThrows<InvalidDataException>(() => _ = new DamageFormulaTree(f), "不能包含动作或触发器", "DamageFormulaTree 拒绝 Action");
                Object.DestroyImmediate(f);
            }

            // 2. Disallowed BranchType.Action & BranchType.Entity
            foreach (var badType in new[] { BranchType.Action, BranchType.Entity })
            {
                var f = NewEmptyFormula("BadBranchFormula_" + badType);
                var c = AddConst(f.RootSet, 1f);
                var br = new Branch(f.RootSet) { Type = badType };
                br.FormatPort();
                f.RootSet.Branchs.Add(br);
                f.outputUid = c.Uid;
                ExpectThrows<InvalidOperationException>(() => f.Evaluate(ctx), "数值分支", $"拒绝 Branch({badType})");
                ExpectThrows<InvalidDataException>(() => _ = new DamageFormulaTree(f), "数值分支", $"DamageFormulaTree 拒绝 Branch({badType})");
                Object.DestroyImmediate(f);
            }

            // 3. Disallowed Handler classes (Raycast, Distance, Tag, AttributeValue, OverTimeEffect)
            foreach (string badClass in new[] { "Raycast", "Distance", "Tag", "AttributeValue", "OverTimeEffect" })
            {
                var f = NewEmptyFormula("BadHandler_" + badClass);
                var c = AddConst(f.RootSet, 1f);
                var h = new Handler(f.RootSet) { ClassName = badClass, StateType = HandlerStateType.Default };
                f.RootSet.Handlers.Add(h);
                f.outputUid = c.Uid;
                ExpectThrows<InvalidOperationException>(() => f.Evaluate(ctx), "只支持区间判断或比较变量", $"拒绝 Handler({badClass})");
                ExpectThrows<InvalidDataException>(() => _ = new DamageFormulaTree(f), "只支持区间判断或比较变量", $"DamageFormulaTree 拒绝 Handler({badClass})");
                Object.DestroyImmediate(f);
            }

            // 4. Disallowed stateful HandlerStateType on VariableRange / VariableCompare
            foreach (var badState in new[] { HandlerStateType.Every_X_Time, HandlerStateType.Switch, HandlerStateType.Keep_5_Frame })
            {
                var f = NewEmptyFormula("BadState_" + badState);
                var c1 = AddConst(f.RootSet, 1f);
                var c2 = AddConst(f.RootSet, 2f);
                var cmp = AddCompare(f.RootSet, c1, c2, VariableCompareHandler.logics.Less);
                cmp.StateType = badState;
                var br = AddVarBranch(f.RootSet, cmp, c1, c2);
                f.outputUid = br.Uid;
                ExpectThrows<InvalidOperationException>(() => f.Evaluate(ctx), "Default", $"拒绝 StateType={badState}");
                ExpectThrows<InvalidDataException>(() => _ = new DamageFormulaTree(f), "Default", $"DamageFormulaTree 拒绝 StateType={badState}");
                Object.DestroyImmediate(f);
            }

            // 5. Cross condition-numeric cycle: Branch -> VariableRange -> Branch
            {
                var f = NewEmptyFormula("BadCycleFormula");
                var lo = AddConst(f.RootSet, 0f);
                var hi = AddConst(f.RootSet, 1f);
                var dummy = AddConst(f.RootSet, 5f);
                var rng = new Handler(f.RootSet) { ClassName = "VariableRange", StateType = HandlerStateType.Default };
                rng.ResetInputPortSetting();
                f.RootSet.Handlers.Add(rng);
                Wire(lo, 0, rng, 1);
                Wire(hi, 0, rng, 2);
                var br = AddVarBranch(f.RootSet, rng, dummy, lo);
                Wire(br, 0, rng, 0); // cycle!
                f.outputUid = br.Uid;
                ExpectThrows<InvalidOperationException>(() => f.Evaluate(ctx), "成环", "检测跨分支-条件环");
                ExpectThrows<InvalidDataException>(() => _ = new DamageFormulaTree(f), "循环", "DamageFormulaTree 检测跨分支-条件环");
                Object.DestroyImmediate(f);
            }
        }

        private static SkillFormula BuildPiecewiseFormulaAsset(string name)
        {
            // Shared ratio r = Target.chp / Target.hp
            // Segment 1: r in [0, 0.3) AND level.tier >= 2  => atk * 3.0
            // Segment 2: r in [0.3, 0.7]                     => atk * 2.0
            // Segment 3: r > 0.7                             => atk * 1.0
            // Fallback (e.g. r < 0 or tier < 2 in [0, 0.3)) => atk * 1.25
            var f = SaveAsset(NewEmptyFormula(name), name);
            var root = f.RootSet;

            var dealer = new EntityClass(root) { Type = EntityType.Dealer };
            root.Entities.Add(dealer);
            var target = new EntityClass(root) { Type = EntityType.Target };
            root.Entities.Add(target);

            var atk = AddAttr(root, dealer, "atk");
            var chp = AddAttr(root, target, "chp");
            var hp = AddAttr(root, target, "hp");
            var ratio = AddMath(root, MathType.Divide, chp, hp); // shared DAG sub-expression!

            var tier = AddDyn(root, "level.tier", 1f);
            var c0 = AddConst(root, 0f);
            var c03 = AddConst(root, 0.3f);
            var c07 = AddConst(root, 0.7f);
            var c1 = AddConst(root, 1f);
            var c125 = AddConst(root, 1.25f);
            var c2 = AddConst(root, 2f);
            var c3 = AddConst(root, 3f);

            var lowHpRange = AddRange(root, ratio, c0, c03, VariableRangeHandler.BoundaryModes.LeftClosedRightOpen);
            var highTierCmp = AddCompare(root, tier, c2, VariableCompareHandler.logics.Greater_Or_Equal);
            var seg1Group = AddGroup(root, LogicType.And, lowHpRange, highTierCmp);

            var midHpRange = AddRange(root, ratio, c03, c07, VariableRangeHandler.BoundaryModes.Closed);
            var highHpCmp = AddCompare(root, ratio, c07, VariableCompareHandler.logics.Greater);

            var dmg3 = AddMath(root, MathType.Multiply, atk, c3);
            var dmg2 = AddMath(root, MathType.Multiply, atk, c2);
            var dmg1 = AddMath(root, MathType.Multiply, atk, c1);
            var dmg125 = AddMath(root, MathType.Multiply, atk, c125);

            var branchHigh = AddVarBranch(root, highHpCmp, dmg1, dmg125);
            var branchMid = AddVarBranch(root, midHpRange, dmg2, branchHigh);
            var branchTop = AddVarBranch(root, seg1Group, dmg3, branchMid);

            f.outputUid = branchTop.Uid;
            EditorUtility.SetDirty(f);
            return f;
        }

        private static void RunThreeConsumerPiecewiseAndXorChecks()
        {
            var piecewise = BuildPiecewiseFormulaAsset("EditorPiecewiseFormula");
            string expr = SkillWorkbench.FormulaExpression(piecewise);
            Check(expr.Contains("∈ [0, 0.3)") && expr.Contains("∈ [0.3, 0.7]") && expr.Contains("?") && expr.Contains(":"),
                "FormulaExpression 渲染分段区间算式: " + expr);

            var outputBranch = piecewise.RootSet.Branchs.Single(b => b.Uid == piecewise.outputUid);
            var cases = new (float atk, float chp, float hp, float tier, float expected)[]
            {
                (100f, 0f, 1000f, 2f, 300f),     // r=0.0 in [0, 0.3) & tier=2 >= 2 => 3.0x
                (100f, 299f, 1000f, 3f, 300f),   // r=0.299 in [0, 0.3) & tier=3 >= 2 => 3.0x
                (100f, 200f, 1000f, 1f, 125f),   // r=0.2 in [0, 0.3) but tier=1 < 2 => falls through to fallback 1.25x!
                (100f, 300f, 1000f, 2f, 200f),   // r=0.3 excluded by [0, 0.3), included by [0.3, 0.7] => 2.0x!
                (100f, 700f, 1000f, 1f, 200f),   // r=0.7 included by [0.3, 0.7] => 2.0x!
                (100f, 701f, 1000f, 2f, 100f),   // r=0.701 > 0.7 => 1.0x!
                (100f, 1000f, 1000f, 2f, 100f),  // r=1.0 > 0.7 => 1.0x!
            };

            foreach (var tc in cases)
            {
                // 1) SkillFormula.Evaluate with sampleInputs
                var ctx = new RootRuntimeState { DynamicVariableDic = new Dictionary<string, float>() };
                var runtimeSamples = new Dictionary<string, float>
                {
                    ["Dealer.atk"] = tc.atk,
                    ["Target.chp"] = tc.chp,
                    ["Target.hp"] = tc.hp,
                    ["level.tier"] = tc.tier
                };
                float evalRes = piecewise.Evaluate(ctx, runtimeSamples);
                Check(Mathf.Abs(evalRes - tc.expected) < 0.01f,
                    $"SkillFormula.Evaluate chp={tc.chp} tier={tc.tier} expected={tc.expected} got={evalRes}");

                // 2) SkillWorkbench.EvaluateFormula offline calculator
                var wbSamples = new Dictionary<string, float>
                {
                    [GraphEditorText.Localize("Dealer") + "/atk"] = tc.atk,
                    [GraphEditorText.Localize("Target") + "/chp"] = tc.chp,
                    [GraphEditorText.Localize("Target") + "/hp"] = tc.hp,
                    ["参数/level.tier"] = tc.tier
                };
                float wbRes = SkillWorkbench.EvaluateFormula(piecewise.RootSet, outputBranch, wbSamples);
                Check(Mathf.Abs(wbRes - tc.expected) < 0.01f,
                    $"SkillWorkbench.EvaluateFormula chp={tc.chp} tier={tc.tier} expected={tc.expected} got={wbRes}");
            }

            // 3) Short-circuit lazy evaluation check: unselected branch has missing required level.unselectedRequired!
            {
                var lazyF = NewEmptyFormula("ShortCircuitFormula");
                var x = AddDyn(lazyF.RootSet, "probe", 0f);
                var c0 = AddConst(lazyF.RootSet, 0f);
                var c10 = AddConst(lazyF.RootSet, 10f);
                var safeVal = AddConst(lazyF.RootSet, 42f);
                var missingOnFalse = AddDyn(lazyF.RootSet, "level.unselectedRequired", 0f);
                var rng = AddRange(lazyF.RootSet, x, c0, c10, VariableRangeHandler.BoundaryModes.Closed);
                var br = AddVarBranch(lazyF.RootSet, rng, safeVal, missingOnFalse);
                lazyF.outputUid = br.Uid;

                // When probe=5 (True branch taken), missing level.unselectedRequired on False branch MUST NOT be evaluated!
                var ctxTrue = new RootRuntimeState { DynamicVariableDic = new Dictionary<string, float> { ["probe"] = 5f } };
                Check(Mathf.Approximately(lazyF.Evaluate(ctxTrue), 42f), "SkillFormula.Evaluate 短路跳过未命中的 False 分支");
                Check(Mathf.Approximately(SkillWorkbench.EvaluateFormula(lazyF.RootSet, br, new Dictionary<string, float> { ["参数/probe"] = 5f }), 42f),
                    "SkillWorkbench.EvaluateFormula 短路跳过未命中的 False 分支");

                // When probe=99 (False branch taken), missing level.unselectedRequired MUST throw!
                var ctxFalse = new RootRuntimeState { DynamicVariableDic = new Dictionary<string, float> { ["probe"] = 99f } };
                ExpectThrows<InvalidOperationException>(() => lazyF.Evaluate(ctxFalse), "缺少输入 level.unselectedRequired", "命中 False 分支时校验缺失输入");
                Object.DestroyImmediate(lazyF);
            }

            // 4) 3-ary ConditionGroup (And / Or / Nor / Xor) parity check (specifically verifying 3-true Xor == false!)
            foreach (LogicType logic in Enum.GetValues(typeof(LogicType)))
            {
                var gf = NewEmptyFormula("GroupFormula_" + logic);
                var b1 = AddDyn(gf.RootSet, "b1", 0f);
                var b2 = AddDyn(gf.RootSet, "b2", 0f);
                var b3 = AddDyn(gf.RootSet, "b3", 0f);
                var half = AddConst(gf.RootSet, 0.5f);
                var c1 = AddCompare(gf.RootSet, b1, half, VariableCompareHandler.logics.Greater);
                var c2 = AddCompare(gf.RootSet, b2, half, VariableCompareHandler.logics.Greater);
                var c3 = AddCompare(gf.RootSet, b3, half, VariableCompareHandler.logics.Greater);
                var grp = AddGroup(gf.RootSet, logic, c1, c2, c3);
                var yes = AddConst(gf.RootSet, 10f);
                var no = AddConst(gf.RootSet, 20f);
                var br = AddVarBranch(gf.RootSet, grp, yes, no);
                gf.outputUid = br.Uid;

                var treeCode = new DamageFormulaTree(gf).WriteMethod("TestGroup");
                if (logic == LogicType.Xor)
                    Check(treeCode.Contains("match > 0 && match < 3"), "DamageFormulaTree 3输入 Xor 使用 MCC/H5 一致语义");

                for (int mask = 0; mask < 8; mask++)
                {
                    bool v1 = (mask & 1) != 0, v2 = (mask & 2) != 0, v3 = (mask & 4) != 0;
                    int trues = (v1 ? 1 : 0) + (v2 ? 1 : 0) + (v3 ? 1 : 0);
                    bool expectedBool = logic switch
                    {
                        LogicType.And => trues == 3,
                        LogicType.Or => trues >= 1,
                        LogicType.Nor => trues == 0,
                        LogicType.Xor => trues > 0 && trues < 3,
                        _ => false
                    };
                    float expectedVal = expectedBool ? 10f : 20f;
                    var ctx = new RootRuntimeState
                    {
                        DynamicVariableDic = new Dictionary<string, float>
                        {
                            ["b1"] = v1 ? 1f : 0f,
                            ["b2"] = v2 ? 1f : 0f,
                            ["b3"] = v3 ? 1f : 0f
                        }
                    };
                    Check(Mathf.Approximately(gf.Evaluate(ctx), expectedVal),
                        $"ConditionGroup {logic} mask={mask} SkillFormula.Evaluate");
                    Check(Mathf.Approximately(SkillWorkbench.EvaluateFormula(gf.RootSet, br, new Dictionary<string, float>
                    {
                        ["参数/b1"] = v1 ? 1f : 0f,
                        ["参数/b2"] = v2 ? 1f : 0f,
                        ["参数/b3"] = v3 ? 1f : 0f
                    }), expectedVal), $"ConditionGroup {logic} mask={mask} SkillWorkbench.EvaluateFormula");
                }
                Object.DestroyImmediate(gf);
            }
        }

        private static void PrepareRuntimeAndGeneratedFlowFixtures()
        {
            var piecewiseFormula = BuildPiecewiseFormulaAsset("RuntimePiecewiseFormula");

            // Level table with tier=1 at level 1 and tier=2 at level 2
            var levelTable = SaveAsset(ScriptableObject.CreateInstance<SkillLevelTable>(), "RuntimePiecewiseLevels");
            levelTable.rows = new List<SkillLevelTable.Row>
            {
                new SkillLevelTable.Row
                {
                    level = 1,
                    fields = new List<SkillLevelTable.Field> { new SkillLevelTable.Field { key = "tier", value = 1f } }
                },
                new SkillLevelTable.Row
                {
                    level = 2,
                    fields = new List<SkillLevelTable.Field> { new SkillLevelTable.Field { key = "tier", value = 2f } }
                }
            };

            // DamageFlow compiled into real C# via DamageProgramExport.Generate!
            var flow = SaveAsset(ScriptableObject.CreateInstance<SkillDamageFlow>(), "RuntimePiecewiseFlow");
            flow.stages = new List<SkillDamageFlow.Stage>
            {
                new SkillDamageFlow.Stage { id = "damage", label = "基础伤害", kind = SkillDamageFlow.Kind.BaseDamage, formula = piecewiseFormula },
                new SkillDamageFlow.Stage { id = "health", label = "写入生命", kind = SkillDamageFlow.Kind.ApplyHealth }
            };
            EditorUtility.SetDirty(flow);
            AssetDatabase.SaveAssets();

            string generatedPath = DamageProgramExport.Generate(flow);
            Check(File.Exists(generatedPath), "生成分段伤害流程 C# 文件: " + generatedPath);
            string generatedSource = File.ReadAllText(generatedPath);
            Check(generatedSource.Contains("VariableRangeHandler.Evaluate") && generatedSource.Contains("Eval_cond"),
                "生成 C# 包含短路求值局部函数与 VariableRangeHandler.Evaluate");

            var testCastRule = new SkillTargetSelection
            {
                sceneEnemies = true,
                maxTargets = 1,
                filters = new List<TargetFilter> { new TargetAlive() },
                priorities = new List<TargetPriority> { new TargetNearest() }
            };

            // Skill A: executes compiled GeneratedDamageProgram (SharedFlow)
            var compiledSkill = SaveAsset(ScriptableObject.CreateInstance<OriginalSkillGraph>(), "RuntimeCompiledPiecewiseSkill");
            compiledSkill.RootSet = SkillWorkbench.CreateSkillRoot(0, false);
            compiledSkill.sourceId = 99851;
            compiledSkill.useLocalCastRule = true;
            compiledSkill.localCastRule = testCastRule;
            var hitA = SkillWorkbench.AddConfiguredAction(compiledSkill.RootSet, "FormulaImpact", 0, 0f);
            hitA.IntValues[0] = (int)SkillPlayback.Style.Direct;
            SkillWorkbench.BindEntityRole(compiledSkill.RootSet, hitA, 1, EntityType.Dealer);
            SkillWorkbench.BindEntityRole(compiledSkill.RootSet, hitA, 2, EntityType.Target);
            hitA.calculation.mode = SkillCalculation.Mode.SharedFlow;
            hitA.calculation.flow = flow;
            hitA.calculation.levels = levelTable;

            // Verify H5 CompileToJson succeeds on the compiled piecewise damage skill!
            string h5PkgJson = LocalBattleSkillExport.CompileToJson(compiledSkill);
            Check(h5PkgJson.Contains("\"op\":\"Branch\"") && h5PkgJson.Contains("\"key\":\"Variable\"") &&
                  h5PkgJson.Contains("\"op\":\"VariableRange\"") && h5PkgJson.Contains("\"op\":\"VariableCompare\"") &&
                  h5PkgJson.Contains("\"op\":\"ConditionGroup\""),
                "H5 LocalBattleSkillExport 完整导出分段 SkillFormula (Branch+VariableRange+VariableCompare+ConditionGroup)");

            // Skill B: executes interpreted SkillFormula.EvaluateWithAttributes (Legacy / LinkedAssets without ActiveFlow)
            var interpretedSkill = SaveAsset(ScriptableObject.CreateInstance<OriginalSkillGraph>(), "RuntimeInterpretedPiecewiseSkill");
            interpretedSkill.RootSet = SkillWorkbench.CreateSkillRoot(0, false);
            interpretedSkill.sourceId = 99852;
            interpretedSkill.useLocalCastRule = true;
            interpretedSkill.localCastRule = new SkillTargetSelection
            {
                sceneEnemies = true,
                maxTargets = 1,
                filters = new List<TargetFilter> { new TargetAlive() },
                priorities = new List<TargetPriority> { new TargetNearest() }
            };
            var hitB = SkillWorkbench.AddConfiguredAction(interpretedSkill.RootSet, "FormulaImpact", 0, 0f);
            hitB.IntValues[0] = (int)SkillPlayback.Style.Direct;
            SkillWorkbench.BindEntityRole(interpretedSkill.RootSet, hitB, 1, EntityType.Dealer);
            SkillWorkbench.BindEntityRole(interpretedSkill.RootSet, hitB, 2, EntityType.Target);
            hitB.calculation.mode = SkillCalculation.Mode.Legacy;
            hitB.calculation.damage = piecewiseFormula;
            hitB.calculation.levels = levelTable;
            hitB.calculation.SetStageEnabled("share", false);
            hitB.calculation.SetStageEnabled("accuracy", false);
            hitB.calculation.SetStageEnabled("settlement", false);
            hitB.calculation.SetStageEnabled("vulnerability", false);
            hitB.calculation.SetStageEnabled("shield", false);

            // Skill C: SampleAreaPoints bound to a piecewise pointCountFormula ([1, 2) -> 2 pts, [2, 4] -> 4 pts, >4 -> 6 pts)
            var countFormula = SaveAsset(NewEmptyFormula("RuntimePointCountPiecewiseFormula"), "RuntimePointCountPiecewiseFormula");
            var lvlVar = AddDyn(countFormula.RootSet, "skill.level", 1f);
            var n1 = AddConst(countFormula.RootSet, 1f);
            var n2 = AddConst(countFormula.RootSet, 2f);
            var n4 = AddConst(countFormula.RootSet, 4f);
            var n6 = AddConst(countFormula.RootSet, 6f);
            var rLow = AddRange(countFormula.RootSet, lvlVar, n1, n2, VariableRangeHandler.BoundaryModes.LeftClosedRightOpen);
            var rMid = AddRange(countFormula.RootSet, lvlVar, n2, n4, VariableRangeHandler.BoundaryModes.Closed);
            var brMid = AddVarBranch(countFormula.RootSet, rMid, n4, n6);
            var brRoot = AddVarBranch(countFormula.RootSet, rLow, n2, brMid);
            countFormula.outputUid = brRoot.Uid;

            var sampleSkill = SaveAsset(ScriptableObject.CreateInstance<OriginalSkillGraph>(), "RuntimePiecewiseSampleSkill");
            sampleSkill.RootSet = SkillWorkbench.CreateSkillRoot(0, false);
            sampleSkill.castWithoutTarget = true;
            var sampler = SkillWorkbench.AddConfiguredAction(sampleSkill.RootSet, "SampleAreaPoints", 0, 0f);
            SkillWorkbench.BindEntityRole(sampleSkill.RootSet, sampler, 1, EntityType.Dealer);
            sampler.areaPointSample.pointCountFormula = countFormula;
            sampler.areaPointSample.projectToGround = false;
            var addHp = SkillWorkbench.AddConfiguredAction(sampleSkill.RootSet, "AttributeChange", 0, 0f, sampler);
            addHp.StringValues[0] = "chp";
            addHp.IntValues[0] = (int)AttributeChangeAction.operations.Add;
            SkillWorkbench.BindEntityRole(sampleSkill.RootSet, addHp, 1, EntityType.Dealer);
            string addVarLink = addHp.inputPort[2].uid.Single();
            sampleSkill.RootSet.Variables.Single(v => v.Uid + "#0" == addVarLink).Constant = 10f;

            foreach (var dirty in new Object[] { piecewiseFormula, levelTable, flow, compiledSkill, interpretedSkill, countFormula, sampleSkill })
                EditorUtility.SetDirty(dirty);
            AssetDatabase.SaveAssets();
        }

        private static void OnPlayModeChanged(PlayModeStateChange mode)
        {
            if (SessionState.GetString(Key + "phase", "") != "playing") return;
            if (mode == PlayModeStateChange.EnteredPlayMode)
            {
                assertions = SessionState.GetInt(Key + "assertions", 0);
                failure = null;
                lastFrame = -1;
                deadline = EditorApplication.timeSinceStartup + 60;
                Application.logMessageReceived += OnLog;
                routines.Clear();
                routines.Push(RunPlayModeChecks());
                EditorApplication.update += Step;
            }
            else if (mode == PlayModeStateChange.EnteredEditMode)
            {
                SessionState.SetString(Key + "phase", "");
                Finish(SessionState.GetString(Key + "result", ""));
            }
        }

        private static void OnLog(string condition, string stackTrace, LogType type)
        {
            if (type is LogType.Error or LogType.Exception or LogType.Assert && string.IsNullOrEmpty(failure))
                failure = condition + "\n" + stackTrace;
        }

        private static void Step()
        {
            if (Time.frameCount == lastFrame) return;
            lastFrame = Time.frameCount;
            try
            {
                if (!string.IsNullOrEmpty(failure)) throw new InvalidOperationException(failure);
                if (EditorApplication.timeSinceStartup > deadline) throw new TimeoutException("SkillFormulaBranchRegression 超时");
                while (routines.Count > 0)
                {
                    var top = routines.Peek();
                    if (!top.MoveNext())
                    {
                        (routines.Pop() as IDisposable)?.Dispose();
                        continue;
                    }
                    if (top.Current is IEnumerator nested) routines.Push(nested);
                    else break;
                }
                if (routines.Count > 0) return;
            }
            catch (Exception ex)
            {
                failure = ex.ToString();
            }

            EditorApplication.update -= Step;
            Application.logMessageReceived -= OnLog;
            SessionState.SetInt(Key + "assertions", assertions);
            SessionState.SetString(Key + "result", failure ?? "");
            EditorApplication.ExitPlaymode();
        }

        private static EntityComponent SpawnActor(string campTag, Vector3 pos, string id)
        {
            var go = new GameObject(id);
            go.SetActive(false);
            SceneManager.MoveGameObjectToScene(go, battle);
            var actor = go.AddComponent<EntityComponent>();
            actor.uid = templateUid;
            var col = go.AddComponent<BoxCollider>();
            col.center = Vector3.up * 0.85f;
            col.size = new Vector3(0.6f, 1.7f, 0.6f);
            go.AddComponent<DamageReciever>();
            go.SetActive(true);
            actor.SetPosition(pos, false);
            actor.mData.CombatInstanceId = id;
            actor.mData.Tags.Clear();
            actor.mData.Tags.Add(campTag);
            actor.mData.SetAttributeValue("hp", 1000f);
            actor.mData.SetAttributeValue("chp", 1000f);
            actor.mData.SetAttributeValue("atk", 100f);
            Physics.SyncTransforms();
            return actor;
        }

        private static CombatDamage CreateEmitter(GraphObject skill, int skillLevel = 1)
        {
            var impact = skill.RootSet.Actions.FirstOrDefault(a => a.ClassName == "FormulaImpact");
            if (impact != null && impact.inputPort.Count > 3 && impact.inputPort[3].uid.Count == 1)
            {
                string lvlVarUid = impact.inputPort[3].uid[0].Split('#')[0];
                var lvlVar = skill.RootSet.Variables.FirstOrDefault(v => v.Uid == lvlVarUid);
                if (lvlVar != null) lvlVar.Constant = skillLevel;
                skill.InvalidateCompiledGraph();
            }
            var go = new GameObject("Emitter_" + skill.name + "_L" + skillLevel);
            SceneManager.MoveGameObjectToScene(go, battle);
            var emitter = go.AddComponent<CombatDamage>();
            emitter.enabled = false;
            emitter.PhysicsDetection = false;
            emitter.mGraph = skill;
            emitter.Init();
            return emitter;
        }

        private static IEnumerator WaitUntilReady(Func<bool> predicate, string label, float seconds = 3f)
        {
            float until = Time.realtimeSinceStartup + seconds;
            while (!predicate())
            {
                if (Time.realtimeSinceStartup >= until) throw new TimeoutException(label);
                yield return null;
            }
        }

        private static IEnumerator RunPlayModeChecks()
        {
            battle = SceneManager.GetActiveScene();
            GameSkillPaths.SetScheduleModeOverride(SkillScheduleMode.CoroutineFreeScheduler);
            SkillPlayback.ResetDiagnosticCounters();
            try
            {
                SkillPreviewResources.EnsureInitialized();
                yield return WaitUntilReady(() => !SkillPreviewResources.IsLoading, "等待预览资源初始化");

                var seed = GameManager.EntityManagerData.EntityData.EntityList.Select(e => GameManager.GetEntity(e.uid))
                    .First(e => e != null && !GameManager.GetEntityInstance(e.uid) &&
                                e.GetAttributeData("chp") != null && e.GetAttributeData("atk") != null);
                templateUid = seed.uid;
                seed.MultipleInstances = true;

                var hero = SpawnActor("friendly", Vector3.zero, "Hero");
                var foe = SpawnActor("hostile", new Vector3(0f, 0f, 3f), "Foe");
                yield return null;

                T Load<T>(string name) where T : Object => AssetDatabase.LoadAssetAtPath<T>(Folder + "/" + name + ".asset");
                var compiledSkill = Load<OriginalSkillGraph>("RuntimeCompiledPiecewiseSkill");
                var interpretedSkill = Load<OriginalSkillGraph>("RuntimeInterpretedPiecewiseSkill");
                var sampleSkill = Load<OriginalSkillGraph>("RuntimePiecewiseSampleSkill");

                // Test compiled GeneratedDamageProgram vs interpreted SkillFormula across all segments & levels!
                var runtimeCases = new (int level, float startChp, float expectedDamage)[]
                {
                    (2, 250f, 300f > 250f ? 250f : 300f), // wait: let's set hp=1000, atk=50 so damage never clamps at 0!
                };

                hero.mData.SetAttributeValue("atk", 50f);
                foe.mData.SetAttributeValue("hp", 1000f);

                // With atk=50, hp=1000:
                // Segment 1: chp/hp in [0, 0.3) & tier>=2 (level 2) => 50 * 3.0 = 150 dmg
                // Fallback:  chp/hp in [0, 0.3) & tier<2  (level 1) => 50 * 1.25 = 62.5 dmg
                // Segment 2: chp/hp in [0.3, 0.7]                   => 50 * 2.0 = 100 dmg
                // Segment 3: chp/hp > 0.7                           => 50 * 1.0 = 50 dmg
                foreach (var (lvl, initChp, expLoss) in new (int, float, float)[]
                {
                    (2, 200f, 150f),   // r=0.2 in [0, 0.3), level 2 (tier=2) => 150 -> chp=50
                    (1, 200f, 62.5f),  // r=0.2 in [0, 0.3), level 1 (tier=1) => 62.5 -> chp=137.5
                    (2, 300f, 100f),   // r=0.3 boundary in [0.3, 0.7]        => 100 -> chp=200
                    (1, 700f, 100f),   // r=0.7 boundary in [0.3, 0.7]        => 100 -> chp=600
                    (2, 800f, 50f),    // r=0.8 > 0.7                         => 50 -> chp=750
                })
                {
                    // A. Compiled GeneratedDamageProgram
                    var emitCompiled = CreateEmitter(compiledSkill, lvl);
                    emitCompiled.SetDynamicValue("skill.level", lvl);
                    foe.mData.SetAttributeValue("chp", initChp);
                    Check(emitCompiled.TryCastSkill(hero.mData, foe.mData), $"Compiled cast L{lvl} chp={initChp}");
                    yield return WaitUntilReady(() => Mathf.Abs(foe.GetAttributeFloat("chp") - (initChp - expLoss)) < 0.05f,
                        $"Compiled L{lvl} chp={initChp} expected={initChp - expLoss}, got={foe.GetAttributeFloat("chp")}");

                    // B. Interpreted SkillFormula.EvaluateWithAttributes
                    var emitInterp = CreateEmitter(interpretedSkill, lvl);
                    emitInterp.SetDynamicValue("skill.level", lvl);
                    foe.mData.SetAttributeValue("chp", initChp);
                    Check(emitInterp.TryCastSkill(hero.mData, foe.mData), $"Interpreted cast L{lvl} chp={initChp}");
                    yield return WaitUntilReady(() => Mathf.Abs(foe.GetAttributeFloat("chp") - (initChp - expLoss)) < 0.05f,
                        $"Interpreted L{lvl} chp={initChp} expected={initChp - expLoss}, got={foe.GetAttributeFloat("chp")}");
                }

                // C. SampleAreaPoints with piecewise pointCountFormula ([1,2)->2, [2,4]->4, >4->6; +10 HP per point)
                var emitSample = CreateEmitter(sampleSkill);
                foreach (var (lvl, expectedPts) in new[] { (1f, 2), (2f, 4), (4f, 4), (5f, 6) })
                {
                    hero.mData.SetAttributeValue("chp", 100f);
                    emitSample.SetDynamicValue("skill.level", lvl);
                    Check(emitSample.TryCastSkill(hero.mData, null), $"SampleAreaPoints piecewise cast level={lvl}");
                    float targetHp = 100f + expectedPts * 10f;
                    yield return WaitUntilReady(() => Mathf.Abs(hero.GetAttributeFloat("chp") - targetHp) < 0.05f,
                        $"SampleAreaPoints piecewise level={lvl} expected={targetHp}, got={hero.GetAttributeFloat("chp")}");
                }

                Check(SkillPlayback.LegacyCoroutineLaunchCount == 0,
                    $"违反零协程规范! LegacyCoroutineLaunchCount={SkillPlayback.LegacyCoroutineLaunchCount}");
            }
            finally
            {
                GameSkillPaths.SetScheduleModeOverride(null);
            }
        }

        private static void Finish(string error)
        {
            EditorSceneManager.playModeStartScene = null;
            assertions = Mathf.Max(assertions, SessionState.GetInt(Key + "assertions", 0));
            if (string.IsNullOrEmpty(error))
                Debug.Log($"SkillFormulaBranchRegression PASS assertions={assertions} legacyCoroutines={SkillPlayback.LegacyCoroutineLaunchCount}");
            else
                Debug.LogError("SkillFormulaBranchRegression FAIL\n" + error);
            EditorApplication.Exit(string.IsNullOrEmpty(error) ? 0 : 1);
        }
    }
}
