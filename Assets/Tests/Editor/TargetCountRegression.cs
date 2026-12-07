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
    public static class TargetCountRegression
    {
        private const string Key = "SoftKitty.Tests.TargetCount.";
        private const string TestBuffUid = "test.target-count.periodic";
        private static string Folder => SessionState.GetString(Key + "folder", "");
        private static readonly Stack<IEnumerator> routines = new();
        private static int assertions;
        private static int lastFrame;
        private static double deadline;
        private static string failure;
        private static Scene battle;
        private static string templateUid;

        static TargetCountRegression() => EditorApplication.playModeStateChanged += OnPlayModeChanged;

        public static void RunFromCommandLine()
        {
            var project = Path.GetDirectoryName(Path.GetFullPath(Application.dataPath));
            if (!Application.isBatchMode || !new[] { "PassiveFullGate", "PassiveFixGate" }.Any(name =>
                string.Equals(project, Path.GetFullPath(Path.Combine(Path.GetTempPath(), name)), StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException("请通过 Tests/Run-PassiveSkillRegression.ps1 在隔离镜像中运行。");

            assertions = 0;
            failure = null;
            try
            {
                string folder = "__TargetCountTest" + Guid.NewGuid().ToString("N");
                AssetDatabase.CreateFolder("Assets/Resources", folder);
                SessionState.SetString(Key + "folder", "Assets/Resources/" + folder);
                RunEditorChecks();
                PrepareRuntimeFixtures();
                var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                Check(EditorSceneManager.SaveScene(scene, Folder + "/TargetCountBattle.unity"), "保存测试场景");
                EditorSceneManager.playModeStartScene = AssetDatabase.LoadAssetAtPath<SceneAsset>(Folder + "/TargetCountBattle.unity");
                SessionState.SetInt(Key + "assertions", assertions);
                SessionState.SetBool(Key + "active", true);
                EditorApplication.EnterPlaymode();
            }
            catch (Exception ex)
            {
                Finish(ex.ToString());
            }
        }

        private static void OnPlayModeChanged(PlayModeStateChange mode)
        {
            if (!SessionState.GetBool(Key + "active", false)) return;
            if (mode == PlayModeStateChange.EnteredPlayMode)
            {
                assertions = SessionState.GetInt(Key + "assertions", 0);
                failure = null;
                lastFrame = -1;
                deadline = EditorApplication.timeSinceStartup + 90;
                Application.logMessageReceived += OnLog;
                routines.Clear();
                routines.Push(RunPlayModeChecks());
                EditorApplication.update += Step;
            }
            else if (mode == PlayModeStateChange.EnteredEditMode)
            {
                Finish(SessionState.GetString(Key + "result", ""));
            }
        }

        private static void OnLog(string condition, string stackTrace, LogType type)
        {
            if (type is LogType.Error or LogType.Exception && string.IsNullOrEmpty(failure))
                failure = condition + "\n" + stackTrace;
        }

        private static void Step()
        {
            if (Time.frameCount == lastFrame) return;
            lastFrame = Time.frameCount;
            try
            {
                if (!string.IsNullOrEmpty(failure)) throw new InvalidOperationException(failure);
                if (EditorApplication.timeSinceStartup > deadline) throw new TimeoutException("TargetCountRegression 超时");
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
            while (routines.Count > 0) (routines.Pop() as IDisposable)?.Dispose();
            SessionState.SetInt(Key + "assertions", assertions);
            SessionState.SetString(Key + "result", failure ?? "");
            EditorApplication.ExitPlaymode();
        }

        private static void Finish(string error)
        {
            int count = Math.Max(assertions, SessionState.GetInt(Key + "assertions", 0));
            int leaked = 0;
            EditorSceneManager.playModeStartScene = null;
            try
            {
                var db = GameManager.OverTimeEffectData;
                if (db)
                {
                    db.overTimeEffects.RemoveAll(e => e != null && (e.uid == TestBuffUid || e.uid == "test.target-count.contagious"));
                    db.IdManager.idToKey.RemoveAll(k => k != null && (k.key == TestBuffUid || k.key == "test.target-count.contagious"));
                    db.GenerateUniqueHash();
                    EditorUtility.SetDirty(db);
                }
                if (!string.IsNullOrEmpty(Folder) && AssetDatabase.IsValidFolder(Folder) && AssetCacheManager.Instance != null)
                {
                    foreach (string guid in AssetDatabase.FindAssets("", new[] { Folder }))
                    {
                        var asset = AssetDatabase.LoadMainAssetAtPath(AssetDatabase.GUIDToAssetPath(guid));
                        if (asset) leaked += AssetCacheManager.Instance.FindOrgObjCache(asset)?.RefCount ?? 0;
                    }
                }
                if (Folder.StartsWith("Assets/Resources/__TargetCountTest", StringComparison.Ordinal) &&
                    AssetDatabase.IsValidFolder(Folder) && !AssetDatabase.DeleteAsset(Folder))
                    throw new IOException("未能清理测试目录：" + Folder);
            }
            catch (Exception cleanup)
            {
                error = string.IsNullOrEmpty(error) ? cleanup.ToString() : error + "\n" + cleanup;
            }

            SessionState.EraseBool(Key + "active");
            SessionState.EraseString(Key + "result");
            if (string.IsNullOrEmpty(error) && leaked == 0)
                Debug.Log($"TARGET_COUNT_REGRESSION PASS assertions={count} leakedRefCounts={leaked}");
            else
            {
                string flat = (error ?? "").Replace("\r", "").Replace("\n", " | ");
                if (flat.Length > 420) flat = flat.Substring(0, 420);
                Debug.LogError($"TARGET_COUNT_REGRESSION FAIL leakedRefCounts={leaked} {flat}");
            }
            EditorApplication.Exit(string.IsNullOrEmpty(error) && leaked == 0 ? 0 : 1);
        }

        private sealed class TestExternalTargetProvider : ISkillExternalTargetProvider
        {
            private readonly List<(Entity entity, SkillExternalTargetInfo info)> entries = new();

            public void Add(Entity entity, int groupOrCampId, int slotIndex, string tag, float customValue = 0f) =>
                entries.Add((entity, new SkillExternalTargetInfo(entries.Count, groupOrCampId, slotIndex, tag, customValue)));

            public int TargetCount => entries.Count;
            public Entity GetTarget(int index) => index >= 0 && index < entries.Count ? entries[index].entity : null;
            public bool TryGetTargetInfo(int index, Entity target, out SkillExternalTargetInfo info)
            {
                if (index >= 0 && index < entries.Count)
                {
                    info = entries[index].info;
                    return true;
                }
                info = default;
                return false;
            }
        }

        private static void Check(bool condition, string reason)
        {
            if (!condition) throw new InvalidOperationException(reason);
            assertions++;
        }

        private static T NewGraph<T>(string name) where T : ScriptableObject
        {
            var asset = ScriptableObject.CreateInstance<T>();
            asset.name = name;
            if (asset is GraphObject graph) graph.RootSet = SkillWorkbench.CreateSkillRoot(0, false);
            return asset;
        }

        private static T SaveAsset<T>(T asset, string name) where T : ScriptableObject
        {
            string path = Folder + "/" + name + ".asset";
            AssetDatabase.CreateAsset(asset, path);
            return asset;
        }

        private static void WireNodes(NodeBase from, NodeBase to, int inputPort, int outputPort = 0)
        {
            from.outputPort[outputPort].uid.Add(to.Uid + "#" + inputPort);
            to.inputPort[inputPort].uid.Add(from.Uid + "#" + outputPort);
        }

        private static VariableClass BoundValue(GraphObject graph, CustomNode node, int port) =>
            graph.RootSet.Variables.Single(v => node.inputPort[port].uid.Contains(v.Uid + "#0"));

        private static SkillFormula CreateDividedConstantFormula(string name, float numerator, string denominatorVarUid, float fallback = 1f)
        {
            var formula = NewGraph<SkillFormula>(name);
            var num = new VariableClass(formula.RootSet) { Type = VariableType.Constant, Constant = numerator };
            formula.RootSet.Variables.Add(num);
            var den = new VariableClass(formula.RootSet)
            {
                Type = VariableType.DynamicVariable,
                VariableUid = denominatorVarUid,
                Constant = fallback
            };
            formula.RootSet.Variables.Add(den);
            var div = new MathClass(formula.RootSet) { Type = MathType.Divide };
            formula.RootSet.Maths.Add(div);
            WireNodes(num, div, 0);
            WireNodes(den, div, 1);
            formula.outputUid = div.Uid;
            return SaveAsset(formula, name);
        }

        private static SkillDamageFlow CreateSimpleFlow(string name, SkillFormula baseFormula)
        {
            var flow = NewGraph<SkillDamageFlow>(name);
            flow.stages.Add(new SkillDamageFlow.Stage
            {
                id = "base",
                label = "基础伤害",
                kind = SkillDamageFlow.Kind.BaseDamage,
                formula = baseFormula
            });
            flow.stages.Add(new SkillDamageFlow.Stage
            {
                id = "apply",
                label = "扣减生命",
                kind = SkillDamageFlow.Kind.ApplyHealth
            });
            return SaveAsset(flow, name);
        }

        private static Action AddGraphAction(GraphObject graph, string key, NodeBase after = null, int output = 0)
        {
            var action = SkillWorkbench.AddConfiguredAction(graph.RootSet, key, 0, 0f, after, output, graph is HitReactionGraph);
            if (graph is PassiveSkillGraph passive) SkillWorkbench.ConfigurePassiveAction(passive, action);
            else if (!(graph is HitReactionGraph) && !SkillWorkbench.HasCastTargetRoster(graph) && action.ClassName is "SelectTarget" or "CountTargets")
                action.selectionRules = SkillTargetSelection.CreateForHitReaction(SkillWorkbench.AfterProjectileContact(graph.RootSet, action));
            return action;
        }

        private static void WireLinearHealthAdd(GraphObject graph, NodeBase parent, int parentOutPort, EntityType targetRole,
            float baseConst, float perCount, string countVarUid, float varFallback = 0f)
        {
            var addHp = SkillWorkbench.AddConfiguredAction(graph.RootSet, "AttributeChange", 0, 0f, parent, parentOutPort, graph is HitReactionGraph);
            if (graph is PassiveSkillGraph passive) SkillWorkbench.ConfigurePassiveAction(passive, addHp);
            SkillWorkbench.BindEntityRole(graph.RootSet, addHp, 1, targetRole);
            addHp.StringValues[0] = "chp";
            addHp.IntValues[0] = (int)AttributeChangeAction.operations.Add;

            var existingVar = BoundValue(graph, addHp, 2);
            existingVar.outputPort[0].uid.Remove(addHp.Uid + "#2");
            addHp.inputPort[2].uid.Clear();

            existingVar.Type = VariableType.Constant;
            existingVar.Constant = baseConst;

            var countVar = new VariableClass(graph.RootSet)
            {
                Type = VariableType.DynamicVariable,
                VariableUid = countVarUid,
                Constant = varFallback
            };
            graph.RootSet.Variables.Add(countVar);
            var coeff = new VariableClass(graph.RootSet)
            {
                Type = VariableType.Constant,
                Constant = perCount
            };
            graph.RootSet.Variables.Add(coeff);
            var mul = new MathClass(graph.RootSet) { Type = MathType.Multiply };
            graph.RootSet.Maths.Add(mul);
            var sum = new MathClass(graph.RootSet) { Type = MathType.Add };
            graph.RootSet.Maths.Add(sum);
            WireNodes(countVar, mul, 0);
            WireNodes(coeff, mul, 1);
            WireNodes(existingVar, sum, 0);
            WireNodes(mul, sum, 1);
            WireNodes(sum, addHp, 2);
        }

        private static void RunEditorChecks()
        {
            // 1. Reserved keys & native parameter guards.
            var emptyDefs = new List<SkillDynamicVariableDef>();
            var emptyTables = Array.Empty<SkillLevelTable>();
            foreach (string reserved in new[]
            {
                SkillDynamicVariables.CastTargetCountKey,
                SkillDynamicVariables.CastTargetDistanceKey,
                SkillDynamicVariables.SelectedTargetCountKey,
                SkillDynamicVariables.SelectedTargetDistanceKey,
                SkillDynamicVariables.SelectedNearestDistanceKey,
                SkillDynamicVariables.CountedTargetCountKey,
                SkillDynamicVariables.CountedNearestDistanceKey,
                SkillDynamicVariables.ExternalTargetCountKey
            })
            {
                Check(SkillDynamicVariables.IsReservedKey(reserved, false), "未拦截保留键 " + reserved);
                Check(SkillDynamicVariables.IsReservedKey(reserved, true), "被动未拦截保留键 " + reserved);
                Check(SkillWorkbench.VariableNameIssue(reserved, emptyDefs, emptyTables) != null, "工作台允许声明保留键 " + reserved);
                Check(SkillCalculation.IsNativeParameterReserved(reserved), "原生伤害图参数未保护保留键 " + reserved);
            }

            // 2. Action creation & ActionClassNames convergence across Active, Passive, Buff, HitReaction, and Formula.
            var active = SaveAsset(NewGraph<GraphObject>("EditorActive"), "EditorActive");
            var freeActive = SaveAsset(NewGraph<GraphObject>("EditorFreeActive"), "EditorFreeActive");
            freeActive.castWithoutTarget = true;
            var passive = SaveAsset(NewGraph<PassiveSkillGraph>("EditorPassive"), "EditorPassive");
            var reaction = SaveAsset(NewGraph<HitReactionGraph>("EditorReaction"), "EditorReaction");
            var buffGraph = SaveAsset(NewGraph<GraphObject>("EditorBuffGraph"), "EditorBuffGraph");
            var formulaOnly = SaveAsset(NewGraph<SkillFormula>("EditorFormulaOnly"), "EditorFormulaOnly");

            var db = GameManager.OverTimeEffectData;
            Check(db != null, "缺少 OverTimeEffectData");
            db.overTimeEffects.Add(new OverTimeEffect
            {
                uid = TestBuffUid,
                name = "人数回归状态",
                duration = 3f,
                DesignGraph = buffGraph
            });
            db.GetId(TestBuffUid);

            foreach (var g in new GraphObject[] { active, freeActive, passive, reaction, buffGraph })
            {
                Check(SkillWorkbench.CanCreateTargetCountAction(g, "SelectTarget"), g.name + " 应允许 SelectTarget");
                Check(SkillWorkbench.CanCreateTargetCountAction(g, "CountTargets"), g.name + " 应允许 CountTargets");
                MasterGraphWindow.OpenWindow(g);
                Check(g.ActionClassNames.Contains("SelectTarget") && g.ActionClassNames.Contains("CountTargets"),
                    g.name + " 节点图动作列表缺少 SelectTarget 或 CountTargets");
                MasterGraphWindow.CloseIfEditing(g);
            }

            Check(!SkillWorkbench.CanCreateTargetCountAction(formulaOnly, "SelectTarget") &&
                  !SkillWorkbench.CanCreateTargetCountAction(formulaOnly, "CountTargets"), "公式图不应允许创建选目标或统计人数动作");
            MasterGraphWindow.OpenWindow(formulaOnly);
            Check(formulaOnly.ActionClassNames.Count == 0 && formulaOnly.HandlerClassNames.Count == 0, "公式图不应暴露动作或条件列表");
            MasterGraphWindow.CloseIfEditing(formulaOnly);

            // 3. Cast roster presence & rule defaults across all 4 graph types + castWithoutTarget.
            Check(SkillWorkbench.HasCastTargetRoster(active), "先选目标主动技能应有施法名单");
            Check(!SkillWorkbench.HasCastTargetRoster(freeActive), "无目标出招技能不应有施法名单");
            Check(!SkillWorkbench.HasCastTargetRoster(passive), "被动技能不应有施法名单");
            Check(!SkillWorkbench.HasCastTargetRoster(reaction), "受击图不应有施法名单");
            Check(SkillWorkbench.IsBuffDesignGraph(buffGraph) && !SkillWorkbench.HasCastTargetRoster(buffGraph), "Buff 周期图不应有施法名单");

            var invalidRosterRule = SaveAsset(NewGraph<SkillTargetRule>("RosterOnlyRule"), "RosterOnlyRule");
            invalidRosterRule.settings = new SkillTargetSelection
            {
                sceneEnemies = false,
                maxTargets = 3,
                filters = { new TargetAlive() },
                priorities = { new TargetListOrder() }
            };
            var validSceneRule = SaveAsset(NewGraph<SkillTargetRule>("SceneEnemyRule"), "SceneEnemyRule");
            validSceneRule.settings = SkillTargetSelection.CreateForHitReaction(false);
            Check(!SkillWorkbench.SceneEnemyRuleAllowed(invalidRosterRule, false) &&
                  SkillWorkbench.SceneEnemyRuleAllowed(validSceneRule, false), "无施法名单规则校验不准确");

            // 4. Context-scoped variable visibility across all 4 graph types, entry triggers, branches, and formulas.
            static string[] Keys(GraphObject g, NodeBase ctx) =>
                SkillWorkbench.GetContextBuiltInVariables(g, ctx).Select(i => i.uid).ToArray();

            // 4a. Active skill (!castWithoutTarget):
            var activeEntryCond = SkillWorkbench.AddCondition(active.RootSet, "VariableCompare");
            var activeTrigger = active.RootSet.Triggers.Single();
            var activeRootAction = AddGraphAction(active, "AttributeChange");
            var activeSelect = AddGraphAction(active, "SelectTarget");
            activeSelect.selectionRules.sceneEnemies = true;
            activeSelect.selectionRules.maxTargets = 3;
            var activeSelectChild = AddGraphAction(active, "FormulaImpact", activeSelect);
            var activeCount = AddGraphAction(active, "CountTargets");
            activeCount.selectionRules.sceneEnemies = true;
            activeCount.selectionRules.maxTargets = 3;
            activeCount.selectionRules.filters.Add(new TargetInRadius { radius = 8f });
            var activeCountBranch = SkillWorkbench.AddExecutionBranch(active.RootSet, activeCount, 0);
            var activeCountChild = AddGraphAction(active, "AttributeChange", activeCountBranch, 0);
            var chainedCountUnderSelect = AddGraphAction(active, "CountTargets", activeSelect);
            var chainedLeaf = AddGraphAction(active, "AttributeChange", chainedCountUnderSelect);

            Check(Keys(active, activeTrigger).SequenceEqual(new[]
                {
                    SkillDynamicVariables.CastTargetCountKey,
                    SkillDynamicVariables.CastTargetDistanceKey,
                    SkillDynamicVariables.ExternalTargetCountKey
                }),
                "主动技能入口条件应暴露 cast.targetCount、cast.targetDistance 与 external.targetCount");
            Check(Keys(active, activeRootAction).SequenceEqual(new[]
                {
                    SkillDynamicVariables.CastTargetCountKey,
                    SkillDynamicVariables.CastTargetDistanceKey,
                    SkillDynamicVariables.ExternalTargetCountKey
                }),
                "主动技能主时间轴动作应暴露 cast.* 与 external.targetCount");
            Check(Keys(active, activeSelectChild).SequenceEqual(new[]
                {
                    SkillDynamicVariables.CastTargetCountKey,
                    SkillDynamicVariables.CastTargetDistanceKey,
                    SkillDynamicVariables.ExternalTargetCountKey,
                    SkillDynamicVariables.SelectedTargetCountKey,
                    SkillDynamicVariables.SelectedTargetDistanceKey,
                    SkillDynamicVariables.SelectedNearestDistanceKey
                }),
                "主动技能 SelectTarget 下游应暴露施法、外部与选目标人数及距离变量");
            Check(Keys(active, activeCountBranch).SequenceEqual(new[]
                {
                    SkillDynamicVariables.CastTargetCountKey,
                    SkillDynamicVariables.CastTargetDistanceKey,
                    SkillDynamicVariables.ExternalTargetCountKey,
                    SkillDynamicVariables.CountedTargetCountKey,
                    SkillDynamicVariables.CountedNearestDistanceKey
                }) &&
                  Keys(active, activeCountChild).SequenceEqual(new[]
                {
                    SkillDynamicVariables.CastTargetCountKey,
                    SkillDynamicVariables.CastTargetDistanceKey,
                    SkillDynamicVariables.ExternalTargetCountKey,
                    SkillDynamicVariables.CountedTargetCountKey,
                    SkillDynamicVariables.CountedNearestDistanceKey
                }),
                "主动技能 CountTargets 下游分支与动作应暴露 cast.*、external.* 与 target.* 变量");
            Check(Keys(active, chainedLeaf).SequenceEqual(new[]
                {
                    SkillDynamicVariables.CastTargetCountKey,
                    SkillDynamicVariables.CastTargetDistanceKey,
                    SkillDynamicVariables.ExternalTargetCountKey,
                    SkillDynamicVariables.SelectedTargetCountKey,
                    SkillDynamicVariables.SelectedTargetDistanceKey,
                    SkillDynamicVariables.SelectedNearestDistanceKey,
                    SkillDynamicVariables.CountedTargetCountKey,
                    SkillDynamicVariables.CountedNearestDistanceKey
                }), "SelectTarget -> CountTargets 串联下游应同时暴露全部人数与距离变量");

            // SelectedTarget entity role must be available after SelectTarget (and preserved through CountTargets),
            // but NEVER fabricated by standalone CountTargets.
            var activeSources = SkillWorkbench.ExecutionSources(active.RootSet);
            SkillWorkbench.TargetSourceText(active, activeSelectChild, activeSources, EntityType.SelectedTarget, out bool selectHasRole);
            SkillWorkbench.TargetSourceText(active, activeCountChild, activeSources, EntityType.SelectedTarget, out bool countHasRole);
            SkillWorkbench.TargetSourceText(active, chainedLeaf, activeSources, EntityType.SelectedTarget, out bool chainedHasRole);
            Check(selectHasRole && !countHasRole && chainedHasRole,
                "CountTargets 不应伪造 SelectedTarget，且串联时应保留上游 SelectedTarget");

            // Switching active skill to castWithoutTarget hides cast.targetCount, reports issue on existing binding, and restores cleanly.
            var entryVar = BoundValue(active, activeEntryCond, 0);
            entryVar.Type = VariableType.DynamicVariable;
            entryVar.VariableUid = SkillDynamicVariables.CastTargetCountKey;
            Check(SkillWorkbench.TargetCountVariableIssue(active, activeTrigger, entryVar.VariableUid) == null &&
                  SkillWorkbench.TargetCountVariableIssue(active, activeTrigger, SkillDynamicVariables.CastTargetDistanceKey) == null,
                "启用选目标时不应误报 cast.targetCount / cast.targetDistance 问题");
            active.castWithoutTarget = true;
            Check(Keys(active, activeTrigger).Length == 0 &&
                  Keys(active, activeCountChild).SequenceEqual(new[]
                      { SkillDynamicVariables.CountedTargetCountKey, SkillDynamicVariables.CountedNearestDistanceKey }),
                "切为无需目标出招后应隐藏 cast.targetCount 与 cast.targetDistance");
            Check(SkillWorkbench.TargetCountVariableIssue(active, activeTrigger, entryVar.VariableUid) != null &&
                  SkillWorkbench.TargetCountVariableIssue(active, activeTrigger, SkillDynamicVariables.CastTargetDistanceKey) != null &&
                  entryVar.VariableUid == SkillDynamicVariables.CastTargetCountKey,
                "切为无需目标出招后应保留原绑定并提示未启用原因");
            active.castWithoutTarget = false;
            Check(SkillWorkbench.TargetCountVariableIssue(active, activeTrigger, entryVar.VariableUid) == null,
                "切回先选目标出招后应恢复 cast.targetCount 有效状态");

            // 4b. Passive, Buff, and HitReaction graphs:
            foreach (var g in new GraphObject[] { passive, buffGraph, reaction })
            {
                SkillWorkbench.AddCondition(g.RootSet, "VariableCompare");
                var trig = g.RootSet.Triggers.Single();
                var rootAct = AddGraphAction(g, "AttributeChange");
                var sel = AddGraphAction(g, "SelectTarget");
                var selChild = AddGraphAction(g, "FormulaImpact", sel);
                var cnt = AddGraphAction(g, "CountTargets");
                var cntChild = AddGraphAction(g, "AttributeChange", cnt);

                Check(sel.selectionRules != null && sel.selectionRules.sceneEnemies &&
                      cnt.selectionRules != null && cnt.selectionRules.sceneEnemies,
                    g.name + " 的 SelectTarget/CountTargets 必须默认使用场景敌方实体");
                Check(Keys(g, trig).Length == 0 && Keys(g, rootAct).Length == 0,
                    g.name + " 入口条件与根动作不应暴露任何选目标人数或距离变量");
                Check(Keys(g, selChild).SequenceEqual(new[]
                    {
                        SkillDynamicVariables.SelectedTargetCountKey,
                        SkillDynamicVariables.SelectedTargetDistanceKey,
                        SkillDynamicVariables.SelectedNearestDistanceKey
                    }),
                    g.name + " SelectTarget 下游应仅暴露 select.* 人数与距离变量");
                Check(Keys(g, cntChild).SequenceEqual(new[]
                    {
                        SkillDynamicVariables.CountedTargetCountKey,
                        SkillDynamicVariables.CountedNearestDistanceKey
                    }),
                    g.name + " CountTargets 下游应仅暴露 target.* 人数与距离变量");

                var src = SkillWorkbench.ExecutionSources(g.RootSet);
                SkillWorkbench.TargetSourceText(g, selChild, src, EntityType.SelectedTarget, out bool sRole);
                SkillWorkbench.TargetSourceText(g, cntChild, src, EntityType.SelectedTarget, out bool cRole);
                Check(sRole && !cRole, g.name + " SelectedTarget 可用性校验失败");
            }

            // 4c. SkillFormula context inheritance & expression labels:
            var activeSelectFormula = CreateDividedConstantFormula("EditorActiveSelectFormula", 100f, SkillDynamicVariables.SelectedTargetCountKey);
            activeSelectChild.calculation.flow = CreateSimpleFlow("EditorActiveSelectFlow", activeSelectFormula);

            var reactionRootImpact = AddGraphAction(reaction, "FormulaImpact");
            var reactionRootFormula = CreateDividedConstantFormula("EditorReactionRootFormula", 50f, SkillDynamicVariables.CastTargetCountKey);
            reactionRootImpact.calculation.flow = CreateSimpleFlow("EditorReactionRootFlow", reactionRootFormula);

            var reactionCount = reaction.RootSet.Actions.First(a => a.ClassName == "CountTargets");
            var reactionCountImpact = AddGraphAction(reaction, "FormulaImpact", reactionCount);
            var reactionCountFormula = CreateDividedConstantFormula("EditorReactionCountFormula", 50f, SkillDynamicVariables.CountedTargetCountKey);
            reactionCountImpact.calculation.flow = CreateSimpleFlow("EditorReactionCountFlow", reactionCountFormula);

            Check(Keys(activeSelectFormula, null).SequenceEqual(new[]
                {
                    SkillDynamicVariables.CastTargetCountKey,
                    SkillDynamicVariables.CastTargetDistanceKey,
                    SkillDynamicVariables.ExternalTargetCountKey,
                    SkillDynamicVariables.SelectedTargetCountKey,
                    SkillDynamicVariables.SelectedTargetDistanceKey,
                    SkillDynamicVariables.SelectedNearestDistanceKey
                }),
                "绑定主动技能 SelectTarget 下游的公式应暴露 cast.*、external.* 与 select.* 变量");
            Check(Keys(reactionRootFormula, null).Length == 0 &&
                  SkillWorkbench.TargetCountVariableIssue(reactionRootFormula, null, SkillDynamicVariables.CastTargetCountKey) != null &&
                  SkillWorkbench.TargetCountVariableIssue(reactionRootFormula, null, SkillDynamicVariables.CastTargetDistanceKey) != null,
                "绑定受击图根动作的公式不应暴露选目标人数或距离变量");
            Check(Keys(reactionCountFormula, null).SequenceEqual(new[]
                { SkillDynamicVariables.CountedTargetCountKey, SkillDynamicVariables.CountedNearestDistanceKey }),
                "绑定受击图 CountTargets 下游的公式应仅暴露 target.* 人数与距离变量");

            // 4d. Universal CandidatePool backward compatibility & shared rule permissions across all graph types:
            var legacyRosterRule = new SkillTargetSelection { sceneEnemies = false };
            var legacyEnemyRule = new SkillTargetSelection { sceneEnemies = true };
            Check(legacyRosterRule.EffectivePool == SkillTargetSelection.CandidatePool.CastRoster && !legacyRosterRule.UsesScenePool,
                "旧字段 sceneEnemies=false 必须兼容映射为 CastRoster");
            Check(legacyEnemyRule.EffectivePool == SkillTargetSelection.CandidatePool.SceneEnemies && legacyEnemyRule.UsesScenePool,
                "旧字段 sceneEnemies=true 必须兼容映射为 SceneEnemies");
            foreach (var pool in new[] {
                SkillTargetSelection.CandidatePool.SceneAlliesIncludeSelf,
                SkillTargetSelection.CandidatePool.SceneAlliesExcludeSelf,
                SkillTargetSelection.CandidatePool.SceneAllEntities })
            {
                var sharedAllyRule = SaveAsset(ScriptableObject.CreateInstance<SkillTargetRule>(), "EditorPoolRule_" + pool);
                sharedAllyRule.settings = new SkillTargetSelection
                {
                    maxTargets = 2,
                    filters = new List<TargetFilter> { new TargetAlive() },
                    priorities = new List<TargetPriority> { new TargetLeastHealthPercent() }
                };
                sharedAllyRule.settings.SetPool(pool);
                EditorUtility.SetDirty(sharedAllyRule);
                AssetDatabase.SaveAssets();
                var reloadedRule = AssetDatabase.LoadAssetAtPath<SkillTargetRule>(Folder + "/EditorPoolRule_" + pool + ".asset");
                Check(reloadedRule.settings.EffectivePool == pool && reloadedRule.settings.UsesScenePool && !reloadedRule.settings.sceneEnemies,
                    "共用规则 YAML 序列化后必须完整保留候选范围 " + pool);
                Check(SkillWorkbench.PassiveRuleAllowed(reloadedRule) && SkillWorkbench.SceneEnemyRuleAllowed(reloadedRule, false),
                    "被动图、受击图与状态周期图必须允许绑定同阵营/全阵营共用选目标规则 " + pool);
            }

            var distFormula = CreateDividedConstantFormula("EditorDistFormula", 10f, SkillDynamicVariables.SelectedTargetDistanceKey);
            var castDistFormula = CreateDividedConstantFormula("EditorCastDistFormula", 10f, SkillDynamicVariables.CastTargetDistanceKey);
            var countDistFormula = CreateDividedConstantFormula("EditorCountDistFormula", 10f, SkillDynamicVariables.CountedNearestDistanceKey);
            Check(SkillWorkbench.FormulaExpression(activeSelectFormula).Contains("本次选择目标人数") &&
                  SkillWorkbench.FormulaExpression(reactionRootFormula).Contains("本次施法选中人数") &&
                  SkillWorkbench.FormulaExpression(reactionCountFormula).Contains("统计目标人数") &&
                  SkillWorkbench.FormulaExpression(distFormula).Contains("当前选中目标距离") &&
                  SkillWorkbench.FormulaExpression(castDistFormula).Contains("本次施法主目标距离") &&
                  SkillWorkbench.FormulaExpression(countDistFormula).Contains("统计最近目标距离"),
                "公式可读表达式未显示中文目标人数或距离标签");

            // 4e. Clone() deep copy, shared EntityClass forking on selectedListIndex, and YAML persistence of new fields:
            var sourceRule = new SkillTargetSelection
            {
                unlimitedTargets = true,
                maxTargets = 4,
                centerReference = SkillTargetSelection.CenterReference.CurrentTarget,
                excludeCenterTarget = true,
                centerMaxDistance = 5.5f,
                executionMode = SkillTargetSelection.SelectionExecutionMode.PassOrderedList,
                filters = new List<TargetFilter> { new TargetAlive(), new TargetInRadius { radius = 7f } },
                priorities = new List<TargetPriority>
                {
                    new TargetLeastHealth { descending = true },
                    new TargetAttributePriority { attributeUid = "atk", descending = true },
                    new TargetNearest { descending = false }
                }
            };
            sourceRule.SetPool(SkillTargetSelection.CandidatePool.SceneEnemies);
            var clonedRule = sourceRule.Clone();
            Check(clonedRule != sourceRule &&
                  clonedRule.unlimitedTargets &&
                  clonedRule.centerReference == SkillTargetSelection.CenterReference.CurrentTarget &&
                  clonedRule.excludeCenterTarget &&
                  Mathf.Approximately(clonedRule.centerMaxDistance, 5.5f) &&
                  clonedRule.executionMode == SkillTargetSelection.SelectionExecutionMode.PassOrderedList &&
                  clonedRule.priorities.Count == 3 &&
                  clonedRule.priorities[0] != sourceRule.priorities[0] &&
                  clonedRule.priorities[0].descending &&
                  clonedRule.priorities[1] is TargetAttributePriority { attributeUid: "atk", descending: true },
                "SkillTargetSelection.Clone() 未深拷贝分级选目标与双向优先级配置");

            // Shared EntityClass fork safety when setting selectedListIndex:
            var forkGraph = SaveAsset(NewGraph<GraphObject>("EditorSharedEntityFork"), "EditorSharedEntityFork");
            var forkSel = AddGraphAction(forkGraph, "SelectTarget");
            var forkA = AddGraphAction(forkGraph, "AttributeChange", forkSel);
            var forkB = AddGraphAction(forkGraph, "AttributeChange", forkSel);
            var sharedEntity = SkillWorkbench.BindEntityRole(forkGraph.RootSet, forkA, 1, EntityType.SelectedTarget);
            foreach (var n in forkGraph.RootSet.Entities.Where(e => forkB.inputPort[1].uid.Contains(e.Uid + "#0")).ToList())
            {
                n.outputPort[0].uid.Remove(forkB.Uid + "#1");
                forkB.inputPort[1].uid.Remove(n.Uid + "#0");
            }
            WireNodes(sharedEntity, forkB, 1);
            Check(sharedEntity.outputPort[0].uid.Count == 2, "构造共享实体前置失败");
            var forkedEntity = SkillWorkbench.BindEntityRole(forkGraph.RootSet, forkB, 1, EntityType.SelectedTarget, selectedListIndex: 2);
            Check(forkedEntity != sharedEntity && sharedEntity.selectedListIndex == 0 && forkedEntity.selectedListIndex == 2,
                "修改共享实体的第 N 个人序号时未自动拆分独立实体节点");

            var savedGradedRuleAsset = SaveAsset(ScriptableObject.CreateInstance<SkillTargetRule>(), "EditorGradedRuleAsset");
            savedGradedRuleAsset.settings = clonedRule;
            EditorUtility.SetDirty(savedGradedRuleAsset);
            EditorUtility.SetDirty(forkGraph);

            // 5. Save, unload, and reload persistence check for CountTargets.
            EditorUtility.SetDirty(active);
            AssetDatabase.SaveAssets();
            string activePath = AssetDatabase.GetAssetPath(active);
            string countUid = activeCount.Uid;
            Resources.UnloadAsset(active);
            var reloaded = AssetDatabase.LoadAssetAtPath<GraphObject>(activePath);
            var reloadedCount = reloaded.RootSet.Actions.Single(a => a.Uid == countUid);
            Check(reloadedCount.ClassName == "CountTargets" &&
                  reloadedCount.outputPort.Count == 1 &&
                  reloadedCount.outputPort[0].Name == "统计完成后" &&
                  reloadedCount.selectionRules.Limit == 3 &&
                  reloadedCount.selectionRules.filters.Any(f => f is TargetInRadius r && Mathf.Approximately(r.radius, 8f)),
                "保存重开后 CountTargets 端口或规则丢失");

            Resources.UnloadAsset(savedGradedRuleAsset);
            var reloadedGraded = AssetDatabase.LoadAssetAtPath<SkillTargetRule>(Folder + "/EditorGradedRuleAsset.asset");
            Check(reloadedGraded &&
                  reloadedGraded.settings.unlimitedTargets &&
                  reloadedGraded.settings.centerReference == SkillTargetSelection.CenterReference.CurrentTarget &&
                  reloadedGraded.settings.excludeCenterTarget &&
                  Mathf.Approximately(reloadedGraded.settings.centerMaxDistance, 5.5f) &&
                  reloadedGraded.settings.executionMode == SkillTargetSelection.SelectionExecutionMode.PassOrderedList &&
                  reloadedGraded.settings.priorities.Count == 3 &&
                  reloadedGraded.settings.priorities[0].descending &&
                  reloadedGraded.settings.priorities[1] is TargetAttributePriority { attributeUid: "atk", descending: true },
                "保存重开后共用规则 Asset 分级中心或双向排序优先级丢失");
        }

        public static void UpgradeYiyangzhiAsset()
        {
            const string assetPath = "Assets/Resources/宗师之上/逻辑资源/技能/一阳指/一阳指.asset";
            var graph = AssetDatabase.LoadAssetAtPath<OriginalSkillGraph>(assetPath);
            if (!graph) throw new InvalidOperationException("未找到一阳指资产：" + assetPath);
            var root = graph.RootSet;
            graph.castTargetLimit = 1;
            graph.useLocalCastRule = false;
            graph.primaryTargetRule = null;

            var projectile = root.Actions.Single(a => a.Uid == "Node12" && a.ClassName == "Projectile");
            var redirect = root.Actions.Single(a => a.Uid == "Node28" && a.ClassName == "RedirectProjectile");
            var redirectEntity = root.Entities.Single(e => e.Uid == "Node29");

            // Remove legacy NextCastTarget EntityExist condition (Node30 + Node31) if still present.
            var oldHandler = root.Handlers.Find(h => h.Uid == "Node30");
            if (oldHandler != null)
            {
                redirect.inputPort[2].uid.Remove(oldHandler.Uid + "#0");
                root.Handlers.Remove(oldHandler);
            }
            var oldEntity = root.Entities.Find(e => e.Uid == "Node31");
            if (oldEntity != null) root.Entities.Remove(oldEntity);
            redirect.inputPort[2].uid.Clear();

            // Insert or update SelectTarget between Node12#0 and Node28#0.
            var existingSelect = root.Actions.Find(a => a.ClassName == "SelectTarget" &&
                projectile.outputPort[0].uid.Contains(a.Uid + "#0"));
            if (existingSelect == null)
            {
                projectile.outputPort[0].uid.Remove(redirect.Uid + "#0");
                redirect.inputPort[0].uid.Clear();

                existingSelect = new Action(root)
                {
                    ClassName = "SelectTarget",
                    Position = new Vector2(752f, 5672f),
                    WaitTime = 0f,
                    projectileHitNumber = 1
                };
                existingSelect.ResetInputPortSetting();
                existingSelect.EnsureArrivalPort();
                root.Actions.Add(existingSelect);

                projectile.outputPort[0].uid.Add(existingSelect.Uid + "#0");
                existingSelect.inputPort[0].uid.Add(projectile.Uid + "#0");

                existingSelect.outputPort[0].uid.Add(redirect.Uid + "#0");
                redirect.inputPort[0].uid.Add(existingSelect.Uid + "#0");
                redirect.Position = new Vector2(1212f, 5672f);
            }

            existingSelect.projectileHitNumber = 1;
            existingSelect.selectionRuleAsset = null;
            existingSelect.selectionRules = new SkillTargetSelection
            {
                sceneEnemies = true,
                maxTargets = 1,
                unlimitedTargets = false,
                centerReference = SkillTargetSelection.CenterReference.CurrentTarget,
                excludeCenterTarget = true,
                centerMaxDistance = 5f,
                executionMode = SkillTargetSelection.SelectionExecutionMode.PassOrderedList,
                filters = new List<TargetFilter> { new TargetAlive(), new TargetUnhit() },
                priorities = new List<TargetPriority> { new TargetNearest { descending = false } }
            };

            redirect.projectileHitNumber = 0;
            redirectEntity.Type = EntityType.SelectedTarget;
            redirectEntity.selectedListIndex = 1;
            redirectEntity.selectedListShortfall = Action.RosterShortfall.Skip;
            redirectEntity.Position = new Vector2(820f, 6180f);

            graph.InvalidateCompiledGraph();
            EditorUtility.SetDirty(graph);
            AssetDatabase.SaveAssets();
            Debug.Log("YIYANGZHI_UPGRADE_OK selectUid=" + existingSelect.Uid);
        }

        private static void PrepareRuntimeFixtures()
        {
            var castShareFlow = CreateSimpleFlow("CastShareFlow",
                CreateDividedConstantFormula("CastShareFormula", 60f, SkillDynamicVariables.CastTargetCountKey));
            var selectShareFlow60 = CreateSimpleFlow("SelectShareFlow60",
                CreateDividedConstantFormula("SelectShareFormula60", 60f, SkillDynamicVariables.SelectedTargetCountKey));
            var selectShareFlow30 = CreateSimpleFlow("SelectShareFlow30",
                CreateDividedConstantFormula("SelectShareFormula30", 30f, SkillDynamicVariables.SelectedTargetCountKey));
            var selectShareFlow12 = CreateSimpleFlow("SelectShareFlow12",
                CreateDividedConstantFormula("SelectShareFormula12", 12f, SkillDynamicVariables.SelectedTargetCountKey));

            // Runtime 1A: Active skill with CastSelection (limit 3) + Entry Trigger Condition (cast.targetCount >= 2) + 60 / cast.targetCount.
            var gatedCast = SaveAsset(NewGraph<GraphObject>("RuntimeGatedCast"), "RuntimeGatedCast");
            gatedCast.useLocalCastRule = true;
            gatedCast.localCastRule = new SkillTargetSelection
            {
                sceneEnemies = true,
                maxTargets = 3,
                filters = { new TargetAlive() },
                priorities = { new TargetNearest() }
            };
            var gateCond = SkillWorkbench.AddCondition(gatedCast.RootSet, "VariableCompare");
            gateCond.IntValues[0] = (int)VariableCompareHandler.logics.Greater_Or_Equal;
            var gateVar = BoundValue(gatedCast, gateCond, 0);
            gateVar.Type = VariableType.DynamicVariable;
            gateVar.VariableUid = SkillDynamicVariables.CastTargetCountKey;
            BoundValue(gatedCast, gateCond, 1).Constant = 2f;
            var gatedImpact = AddGraphAction(gatedCast, "FormulaImpact");
            gatedImpact.IntValues[0] = (int)SkillPlayback.Style.Direct;
            gatedImpact.calculation.flow = castShareFlow;

            // Runtime 1B: Active skill without entry gate (limit 3) + 60 / cast.targetCount (handles 1-target full 60 damage).
            var ungatedCast = SaveAsset(NewGraph<GraphObject>("RuntimeUngatedCast"), "RuntimeUngatedCast");
            ungatedCast.useLocalCastRule = true;
            ungatedCast.localCastRule = new SkillTargetSelection
            {
                sceneEnemies = true,
                maxTargets = 3,
                filters = { new TargetAlive() },
                priorities = { new TargetNearest() }
            };
            var ungatedImpact = AddGraphAction(ungatedCast, "FormulaImpact");
            ungatedImpact.IntValues[0] = (int)SkillPlayback.Style.Direct;
            ungatedImpact.calculation.flow = castShareFlow;

            // Runtime 2: Active skill SelectTarget (limit 3) -> 60 / select.count on each SelectedTarget, plus sibling isolation check.
            var selectSkill = SaveAsset(NewGraph<GraphObject>("RuntimeSelectSkill"), "RuntimeSelectSkill");
            selectSkill.useLocalCastRule = true;
            selectSkill.localCastRule = SkillTargetSelection.CreateForHitReaction(false);
            var selectNode = AddGraphAction(selectSkill, "SelectTarget");
            selectNode.selectionRules = new SkillTargetSelection
            {
                sceneEnemies = true,
                maxTargets = 3,
                filters = { new TargetAlive() },
                priorities = { new TargetNearest() }
            };
            var selectImpact = AddGraphAction(selectSkill, "FormulaImpact", selectNode);
            selectImpact.IntValues[0] = (int)SkillPlayback.Style.Direct;
            SkillWorkbench.BindEntityRole(selectSkill.RootSet, selectImpact, 1, EntityType.Dealer);
            SkillWorkbench.BindEntityRole(selectSkill.RootSet, selectImpact, 2, EntityType.SelectedTarget);
            selectImpact.calculation.flow = selectShareFlow60;
            // Sibling root action reads select.count with fallback 7 (must stay 7 because sibling is NOT under SelectTarget!).
            var siblingCheck = AddGraphAction(selectSkill, "AttributeChange");
            siblingCheck.WaitTime = 0.02f;
            SkillWorkbench.BindEntityRole(selectSkill.RootSet, siblingCheck, 1, EntityType.Dealer);
            siblingCheck.StringValues[0] = "chp";
            siblingCheck.IntValues[0] = (int)AttributeChangeAction.operations.Add;
            var siblingVar = BoundValue(selectSkill, siblingCheck, 2);
            siblingVar.Type = VariableType.DynamicVariable;
            siblingVar.VariableUid = SkillDynamicVariables.SelectedTargetCountKey;
            siblingVar.Constant = 7f;

            // Runtime 2B: SelectTarget with Limit == 1 (single-target branch isolation & select.count == 1).
            var singleSelectSkill = SaveAsset(NewGraph<GraphObject>("RuntimeSingleSelectSkill"), "RuntimeSingleSelectSkill");
            singleSelectSkill.useLocalCastRule = true;
            singleSelectSkill.localCastRule = SkillTargetSelection.CreateForHitReaction(false);
            var singleSelect = AddGraphAction(singleSelectSkill, "SelectTarget");
            singleSelect.selectionRules = new SkillTargetSelection
            {
                sceneEnemies = true,
                maxTargets = 1,
                filters = { new TargetAlive() },
                priorities = { new TargetNearest() }
            };
            var singleImpact = AddGraphAction(singleSelectSkill, "FormulaImpact", singleSelect);
            singleImpact.IntValues[0] = (int)SkillPlayback.Style.Direct;
            SkillWorkbench.BindEntityRole(singleSelectSkill.RootSet, singleImpact, 1, EntityType.Dealer);
            SkillWorkbench.BindEntityRole(singleSelectSkill.RootSet, singleImpact, 2, EntityType.SelectedTarget);
            singleImpact.calculation.flow = selectShareFlow60;

            // Runtime 3: Active skill (castWithoutTarget = true) CountTargets (limit 3, radius 6m) -> single execution (10 + 20 * target.count) + Branch (target.count == 0 ? +5 : +1).
            var countSkill = SaveAsset(NewGraph<GraphObject>("RuntimeCountSkill"), "RuntimeCountSkill");
            countSkill.castWithoutTarget = true;
            var countNode = AddGraphAction(countSkill, "CountTargets");
            countNode.selectionRules = new SkillTargetSelection
            {
                sceneEnemies = true,
                maxTargets = 3,
                filters = { new TargetAlive(), new TargetInRadius { radius = 6f } },
                priorities = { new TargetNearest() }
            };
            WireLinearHealthAdd(countSkill, countNode, 0, EntityType.Dealer, 10f, 20f, SkillDynamicVariables.CountedTargetCountKey, -99f);
            var zeroBranch = SkillWorkbench.AddExecutionBranch(countSkill.RootSet, countNode, 0);
            var zeroCond = SkillWorkbench.AddHandler(countSkill.RootSet, zeroBranch, "VariableCompare", 0);
            zeroCond.IntValues[0] = (int)VariableCompareHandler.logics.Equal;
            var zeroLeft = BoundValue(countSkill, zeroCond, 0);
            zeroLeft.Type = VariableType.DynamicVariable;
            zeroLeft.VariableUid = SkillDynamicVariables.CountedTargetCountKey;
            zeroLeft.Constant = -1f;
            BoundValue(countSkill, zeroCond, 1).Constant = 0f;
            WireLinearHealthAdd(countSkill, zeroBranch, 0, EntityType.Dealer, 5f, 0f, SkillDynamicVariables.CountedTargetCountKey);
            WireLinearHealthAdd(countSkill, zeroBranch, 1, EntityType.Dealer, 1f, 0f, SkillDynamicVariables.CountedTargetCountKey);

            // Runtime 4: PassiveSkillGraph with CountTargets (10 * target.count + 0-target +3 branch) & SelectTarget (30 / select.count).
            var runtimePassive = SaveAsset(NewGraph<PassiveSkillGraph>("RuntimePassiveTargetCount"), "RuntimePassiveTargetCount");
            runtimePassive.entry.eventType = PassiveTriggerEvent.OnCustomEvent;
            runtimePassive.entry.customEventUid = "target-count-passive";
            var pCount = AddGraphAction(runtimePassive, "CountTargets");
            pCount.selectionRules.maxTargets = 3;
            WireLinearHealthAdd(runtimePassive, pCount, 0, EntityType.Dealer, 0f, 10f, SkillDynamicVariables.CountedTargetCountKey, -99f);
            var pZeroBranch = SkillWorkbench.AddExecutionBranch(runtimePassive.RootSet, pCount, 0);
            var pZeroCond = SkillWorkbench.AddHandler(runtimePassive.RootSet, pZeroBranch, "VariableCompare", 0);
            SkillWorkbench.ConfigurePassiveHandler(runtimePassive, pZeroCond);
            pZeroCond.IntValues[0] = (int)VariableCompareHandler.logics.Equal;
            var pZeroVar = BoundValue(runtimePassive, pZeroCond, 0);
            pZeroVar.Type = VariableType.DynamicVariable;
            pZeroVar.VariableUid = SkillDynamicVariables.CountedTargetCountKey;
            pZeroVar.Constant = -1f;
            BoundValue(runtimePassive, pZeroCond, 1).Constant = 0f;
            WireLinearHealthAdd(runtimePassive, pZeroBranch, 0, EntityType.Dealer, 3f, 0f, SkillDynamicVariables.CountedTargetCountKey);

            var pSelect = AddGraphAction(runtimePassive, "SelectTarget");
            pSelect.selectionRules.maxTargets = 3;
            var pImpact = AddGraphAction(runtimePassive, "FormulaImpact", pSelect);
            SkillWorkbench.BindEntityRole(runtimePassive.RootSet, pImpact, 1, EntityType.Dealer);
            SkillWorkbench.BindEntityRole(runtimePassive.RootSet, pImpact, 2, EntityType.SelectedTarget);
            pImpact.calculation.flow = selectShareFlow30;

            // Runtime 5: Buff periodic DesignGraph with CountTargets (4 * target.count, +2 when 0) & SelectTarget (12 / select.count).
            var runtimeBuffGraph = SaveAsset(NewGraph<GraphObject>("RuntimeBuffTargetCount"), "RuntimeBuffTargetCount");
            var db = GameManager.OverTimeEffectData;
            var buff = db.overTimeEffects.Single(e => e.uid == TestBuffUid);
            buff.DesignGraph = runtimeBuffGraph;
            var bCount = AddGraphAction(runtimeBuffGraph, "CountTargets");
            bCount.selectionRules.maxTargets = 3;
            WireLinearHealthAdd(runtimeBuffGraph, bCount, 0, EntityType.Target, 0f, 4f, SkillDynamicVariables.CountedTargetCountKey, -99f);
            var bZeroBranch = SkillWorkbench.AddExecutionBranch(runtimeBuffGraph.RootSet, bCount, 0);
            var bZeroCond = SkillWorkbench.AddHandler(runtimeBuffGraph.RootSet, bZeroBranch, "VariableCompare", 0);
            bZeroCond.IntValues[0] = (int)VariableCompareHandler.logics.Equal;
            var bZeroVar = BoundValue(runtimeBuffGraph, bZeroCond, 0);
            bZeroVar.Type = VariableType.DynamicVariable;
            bZeroVar.VariableUid = SkillDynamicVariables.CountedTargetCountKey;
            bZeroVar.Constant = -1f;
            BoundValue(runtimeBuffGraph, bZeroCond, 1).Constant = 0f;
            WireLinearHealthAdd(runtimeBuffGraph, bZeroBranch, 0, EntityType.Target, 2f, 0f, SkillDynamicVariables.CountedTargetCountKey);

            var bSelect = AddGraphAction(runtimeBuffGraph, "SelectTarget");
            bSelect.selectionRules.maxTargets = 3;
            var bImpact = AddGraphAction(runtimeBuffGraph, "FormulaImpact", bSelect);
            bImpact.IntValues[0] = (int)SkillPlayback.Style.Direct;
            SkillWorkbench.BindEntityRole(runtimeBuffGraph.RootSet, bImpact, 1, EntityType.Dealer);
            SkillWorkbench.BindEntityRole(runtimeBuffGraph.RootSet, bImpact, 2, EntityType.SelectedTarget);
            bImpact.calculation.flow = selectShareFlow12;
            db.GenerateUniqueHash();
            EditorUtility.SetDirty(db);

            // Runtime 6: HitReactionGraph with CountTargets (5 * target.count, +2 when 0) & SelectTarget (30 / select.count).
            var runtimeReaction = SaveAsset(NewGraph<HitReactionGraph>("RuntimeReactionTargetCount"), "RuntimeReactionTargetCount");
            runtimeReaction.entry.minTriggerInterval = 0f;
            runtimeReaction.entry.overrideDuration = true;
            runtimeReaction.entry.manualDuration = 0.05f;
            var rCount = AddGraphAction(runtimeReaction, "CountTargets");
            rCount.selectionRules.maxTargets = 3;
            WireLinearHealthAdd(runtimeReaction, rCount, 0, EntityType.Dealer, 0f, 5f, SkillDynamicVariables.CountedTargetCountKey, -99f);
            var rZeroBranch = SkillWorkbench.AddExecutionBranch(runtimeReaction.RootSet, rCount, 0);
            var rZeroCond = SkillWorkbench.AddHandler(runtimeReaction.RootSet, rZeroBranch, "VariableCompare", 0, isHitReaction: true);
            rZeroCond.IntValues[0] = (int)VariableCompareHandler.logics.Equal;
            var rZeroVar = BoundValue(runtimeReaction, rZeroCond, 0);
            rZeroVar.Type = VariableType.DynamicVariable;
            rZeroVar.VariableUid = SkillDynamicVariables.CountedTargetCountKey;
            rZeroVar.Constant = -1f;
            BoundValue(runtimeReaction, rZeroCond, 1).Constant = 0f;
            WireLinearHealthAdd(runtimeReaction, rZeroBranch, 0, EntityType.Dealer, 2f, 0f, SkillDynamicVariables.CountedTargetCountKey);

            var rSelect = AddGraphAction(runtimeReaction, "SelectTarget");
            rSelect.selectionRules.maxTargets = 3;
            var rImpact = AddGraphAction(runtimeReaction, "FormulaImpact", rSelect);
            rImpact.IntValues[0] = (int)SkillPlayback.Style.Direct;
            SkillWorkbench.BindEntityRole(runtimeReaction.RootSet, rImpact, 1, EntityType.Dealer);
            SkillWorkbench.BindEntityRole(runtimeReaction.RootSet, rImpact, 2, EntityType.SelectedTarget);
            rImpact.calculation.flow = selectShareFlow30;

            // Runtime 7A: Active heal skill selecting lowest-HP% same-faction ally INCLUDING self (e.g. 治愈).
            var healIncludeSelf = SaveAsset(NewGraph<GraphObject>("RuntimeHealAllyIncludeSelf"), "RuntimeHealAllyIncludeSelf");
            healIncludeSelf.useLocalCastRule = true;
            healIncludeSelf.localCastRule = new SkillTargetSelection
            {
                maxTargets = 1,
                filters = new List<TargetFilter> { new TargetAlive() },
                priorities = new List<TargetPriority> { new TargetLeastHealthPercent() }
            };
            healIncludeSelf.localCastRule.SetPool(SkillTargetSelection.CandidatePool.SceneAlliesIncludeSelf);
            WireLinearHealthAdd(healIncludeSelf, healIncludeSelf.RootSet, 0, EntityType.Target, 50f, 0f, SkillDynamicVariables.CastTargetCountKey);

            // Runtime 7B: Active support skill selecting same-faction OTHER allies EXCLUDING self (e.g. 郊狼-技能), plus SelectTarget & Flash presentation rule.
            var supportOtherAllies = SaveAsset(NewGraph<GraphObject>("RuntimeSupportOtherAllies"), "RuntimeSupportOtherAllies");
            supportOtherAllies.useLocalCastRule = true;
            supportOtherAllies.localCastRule = new SkillTargetSelection
            {
                maxTargets = 2,
                filters = new List<TargetFilter> { new TargetAlive() },
                priorities = new List<TargetPriority> { new TargetLeastHealthPercent() }
            };
            supportOtherAllies.localCastRule.SetPool(SkillTargetSelection.CandidatePool.SceneAlliesExcludeSelf);
            var supportSelect = AddGraphAction(supportOtherAllies, "SelectTarget");
            supportSelect.selectionRules = new SkillTargetSelection
            {
                maxTargets = 2,
                filters = new List<TargetFilter> { new TargetAlive() },
                priorities = new List<TargetPriority> { new TargetLeastHealthPercent() }
            };
            supportSelect.selectionRules.SetPool(SkillTargetSelection.CandidatePool.SceneAlliesExcludeSelf);
            WireLinearHealthAdd(supportOtherAllies, supportSelect, 0, EntityType.SelectedTarget, 25f, 10f, SkillDynamicVariables.SelectedTargetCountKey);
            var allyFlash = AddGraphAction(supportOtherAllies, "Flash");
            SkillPresentationTargets.SetRuleMode(allyFlash, true);
            allyFlash.selectionRules = new SkillTargetSelection
            {
                maxTargets = 3,
                filters = new List<TargetFilter> { new TargetAlive() },
                priorities = new List<TargetPriority> { new TargetNearest() }
            };
            allyFlash.selectionRules.SetPool(SkillTargetSelection.CandidatePool.SceneAlliesExcludeSelf);

            // Runtime 7C: Active skill counting ALL scene entities (both allies and enemies).
            var countAllEntities = SaveAsset(NewGraph<GraphObject>("RuntimeCountAllEntities"), "RuntimeCountAllEntities");
            countAllEntities.castWithoutTarget = true;
            var countAllNode = AddGraphAction(countAllEntities, "CountTargets");
            countAllNode.selectionRules = new SkillTargetSelection
            {
                maxTargets = 10,
                filters = new List<TargetFilter> { new TargetAlive() },
                priorities = new List<TargetPriority> { new TargetNearest() }
            };
            countAllNode.selectionRules.SetPool(SkillTargetSelection.CandidatePool.SceneAllEntities);
            WireLinearHealthAdd(countAllEntities, countAllNode, 0, EntityType.Dealer, 0f, 10f, SkillDynamicVariables.CountedTargetCountKey, -99f);

            // Runtime 7D: PassiveSkillGraph & HitReactionGraph & Projectile AimRule targeting same-faction allies.
            var passiveAllyHeal = SaveAsset(NewGraph<PassiveSkillGraph>("RuntimePassiveAllyHeal"), "RuntimePassiveAllyHeal");
            passiveAllyHeal.entry.eventType = PassiveTriggerEvent.OnCustomEvent;
            passiveAllyHeal.entry.customEventUid = "ally-heal-passive";
            var pAllySelect = AddGraphAction(passiveAllyHeal, "SelectTarget");
            pAllySelect.selectionRules.maxTargets = 3;
            pAllySelect.selectionRules.SetPool(SkillTargetSelection.CandidatePool.SceneAlliesExcludeSelf);
            WireLinearHealthAdd(passiveAllyHeal, pAllySelect, 0, EntityType.SelectedTarget, 15f, 0f, SkillDynamicVariables.SelectedTargetCountKey);

            var reactionAllyHeal = SaveAsset(NewGraph<HitReactionGraph>("RuntimeReactionAllyHeal"), "RuntimeReactionAllyHeal");
            reactionAllyHeal.entry.minTriggerInterval = 0f;
            reactionAllyHeal.entry.overrideDuration = true;
            reactionAllyHeal.entry.manualDuration = 0.05f;
            var rAllySelect = AddGraphAction(reactionAllyHeal, "SelectTarget");
            rAllySelect.selectionRules.maxTargets = 3;
            rAllySelect.selectionRules.SetPool(SkillTargetSelection.CandidatePool.SceneAlliesIncludeSelf);
            WireLinearHealthAdd(reactionAllyHeal, rAllySelect, 0, EntityType.SelectedTarget, 10f, 0f, SkillDynamicVariables.SelectedTargetCountKey);

            var projectileAllyAimRule = SaveAsset(ScriptableObject.CreateInstance<SkillTargetRule>(), "RuntimeProjectileAllyAimRule");
            projectileAllyAimRule.settings = new SkillTargetSelection
            {
                maxTargets = 1,
                filters = new List<TargetFilter> { new TargetAlive() },
                priorities = new List<TargetPriority> { new TargetLeastHealthPercent() }
            };
            projectileAllyAimRule.settings.SetPool(SkillTargetSelection.CandidatePool.SceneAlliesExcludeSelf);
            var projectileAllySnap = SaveAsset(ScriptableObject.CreateInstance<SkillProjectileSnap>(), "RuntimeProjectileAllySnap");
            projectileAllySnap.settings = new SkillProjectile
            {
                speed = 40f,
                path = SkillProjectile.FlightPath.FollowTarget,
                hitRecipients = SkillProjectile.HitRecipients.DesignatedTarget,
                hitBoxSize = new Vector3(1.5f, 1.5f, 1.5f)
            };
            var projectileAllyHeal = SaveAsset(NewGraph<GraphObject>("RuntimeProjectileAllyHeal"), "RuntimeProjectileAllyHeal");
            projectileAllyHeal.castWithoutTarget = true;
            var projNode = AddGraphAction(projectileAllyHeal, "Projectile");
            projNode.projectileSnap = projectileAllySnap;
            projNode.requiresProjectileSnap = true;
            projNode.useAimRule = true;
            projNode.aimRule = projectileAllyAimRule;
            WireLinearHealthAdd(projectileAllyHeal, projNode, 0, EntityType.Target, 45f, 0f, SkillDynamicVariables.CastTargetCountKey);

            // Runtime 8A: Cast distance verification (adds 10 * cast.targetDistance to Dealer HP).
            var castDistanceSkill = SaveAsset(NewGraph<GraphObject>("RuntimeCastDistanceSkill"), "RuntimeCastDistanceSkill");
            castDistanceSkill.useLocalCastRule = true;
            castDistanceSkill.localCastRule = new SkillTargetSelection
            {
                sceneEnemies = true,
                maxTargets = 1,
                filters = new List<TargetFilter> { new TargetAlive() },
                priorities = new List<TargetPriority> { new TargetNearest { descending = false } }
            };
            WireLinearHealthAdd(castDistanceSkill, castDistanceSkill.RootSet, 0, EntityType.Dealer, 0f, 10f, SkillDynamicVariables.CastTargetDistanceKey, -99f);

            // Runtime 8B: Target-centered 5m shared rule Asset + unlimitedTargets + bidirectional multi-priority (HP desc -> ATK desc)
            // + PassOrderedList + downstream N-th targets (1st, 2nd, 3rd, 4th=Skip) + select.distance & select.nearestDistance + unlimited CountTargets.
            var gradedSharedRule = SaveAsset(ScriptableObject.CreateInstance<SkillTargetRule>(), "RuntimeGradedSharedRule");
            gradedSharedRule.settings = new SkillTargetSelection
            {
                sceneEnemies = true,
                maxTargets = 1,
                unlimitedTargets = true,
                centerReference = SkillTargetSelection.CenterReference.CurrentTarget,
                excludeCenterTarget = true,
                centerMaxDistance = 5f,
                executionMode = SkillTargetSelection.SelectionExecutionMode.PassOrderedList,
                filters = new List<TargetFilter> { new TargetAlive() },
                priorities = new List<TargetPriority>
                {
                    new TargetLeastHealth { descending = true },
                    new TargetAttributePriority { attributeUid = "atk", descending = true }
                }
            };
            var gradedSplashSkill = SaveAsset(NewGraph<GraphObject>("RuntimeGradedSplashSkill"), "RuntimeGradedSplashSkill");
            var gradedSelect = AddGraphAction(gradedSplashSkill, "SelectTarget");
            gradedSelect.selectionRuleAsset = gradedSharedRule;

            void AddIndexedHpChange(GraphObject g, NodeBase parent, int ordinal, float delta)
            {
                var act = AddGraphAction(g, "AttributeChange", parent);
                SkillWorkbench.BindEntityRole(g.RootSet, act, 1, EntityType.SelectedTarget, selectedListIndex: ordinal);
                act.StringValues[0] = "chp";
                act.IntValues[0] = (int)AttributeChangeAction.operations.Add;
                BoundValue(g, act, 2).Constant = delta;
            }
            AddIndexedHpChange(gradedSplashSkill, gradedSelect, 1, -50f);
            AddIndexedHpChange(gradedSplashSkill, gradedSelect, 2, -30f);
            AddIndexedHpChange(gradedSplashSkill, gradedSelect, 3, -10f);
            AddIndexedHpChange(gradedSplashSkill, gradedSelect, 4, -99f); // 4th must Skip when only 3 in 5m!
            // Record 10 * select.distance + 100 * select.nearestDistance onto Dealer HP:
            WireLinearHealthAdd(gradedSplashSkill, gradedSelect, 0, EntityType.Dealer, 0f, 10f, SkillDynamicVariables.SelectedTargetDistanceKey, -1f);
            WireLinearHealthAdd(gradedSplashSkill, gradedSelect, 0, EntityType.Dealer, 0f, 100f, SkillDynamicVariables.SelectedNearestDistanceKey, -1f);

            var unlimitedCountAroundTarget = SaveAsset(NewGraph<GraphObject>("RuntimeUnlimitedCountAroundTarget"), "RuntimeUnlimitedCountAroundTarget");
            var uCount = AddGraphAction(unlimitedCountAroundTarget, "CountTargets");
            uCount.selectionRules = new SkillTargetSelection
            {
                sceneEnemies = true,
                maxTargets = 1,
                unlimitedTargets = true,
                centerReference = SkillTargetSelection.CenterReference.CurrentTarget,
                excludeCenterTarget = true,
                centerMaxDistance = 5f,
                filters = new List<TargetFilter> { new TargetAlive() },
                priorities = new List<TargetPriority> { new TargetNearest() }
            };
            WireLinearHealthAdd(unlimitedCountAroundTarget, uCount, 0, EntityType.Dealer, 0f, 10f, SkillDynamicVariables.CountedTargetCountKey, -1f);
            WireLinearHealthAdd(unlimitedCountAroundTarget, uCount, 0, EntityType.Dealer, 0f, 100f, SkillDynamicVariables.CountedNearestDistanceKey, -1f);

            // Runtime 8C: Buff, Passive, and HitReaction target-centered PassOrderedList + N-th person + dead-caster RuntimeId safety:
            const string contagiousBuffUid = "test.target-count.contagious";
            var contagiousBuffGraph = SaveAsset(NewGraph<GraphObject>("RuntimeContagiousBuffGraph"), "RuntimeContagiousBuffGraph");
            db.overTimeEffects.RemoveAll(e => e != null && e.uid == contagiousBuffUid);
            db.overTimeEffects.Add(new OverTimeEffect
            {
                uid = contagiousBuffUid,
                name = "中心传染回归状态",
                duration = 3f,
                DesignGraph = contagiousBuffGraph
            });
            db.GetId(contagiousBuffUid);
            var cbSelect = AddGraphAction(contagiousBuffGraph, "SelectTarget");
            cbSelect.selectionRules = new SkillTargetSelection
            {
                sceneEnemies = true,
                maxTargets = 2,
                centerReference = SkillTargetSelection.CenterReference.CurrentTarget,
                excludeCenterTarget = true,
                centerMaxDistance = 5f,
                executionMode = SkillTargetSelection.SelectionExecutionMode.PassOrderedList,
                filters = new List<TargetFilter> { new TargetAlive() },
                priorities = new List<TargetPriority> { new TargetNearest { descending = true } } // Furthest within 5m first!
            };
            AddIndexedHpChange(contagiousBuffGraph, cbSelect, 1, -25f);
            AddIndexedHpChange(contagiousBuffGraph, cbSelect, 2, -15f);

            var passiveGraded = SaveAsset(NewGraph<PassiveSkillGraph>("RuntimePassiveGraded"), "RuntimePassiveGraded");
            passiveGraded.entry.eventType = PassiveTriggerEvent.OnCustomEvent;
            passiveGraded.entry.customEventUid = "graded-passive-event";
            var pgSelect = AddGraphAction(passiveGraded, "SelectTarget");
            pgSelect.selectionRules = new SkillTargetSelection
            {
                sceneEnemies = true,
                maxTargets = 2,
                centerReference = SkillTargetSelection.CenterReference.CurrentTarget,
                excludeCenterTarget = true,
                centerMaxDistance = 5f,
                executionMode = SkillTargetSelection.SelectionExecutionMode.PassOrderedList,
                filters = new List<TargetFilter> { new TargetAlive() },
                priorities = new List<TargetPriority> { new TargetNearest { descending = false } }
            };
            AddIndexedHpChange(passiveGraded, pgSelect, 1, -40f);
            AddIndexedHpChange(passiveGraded, pgSelect, 2, -20f);
            WireLinearHealthAdd(passiveGraded, pgSelect, 0, EntityType.Dealer, 0f, 10f, SkillDynamicVariables.SelectedNearestDistanceKey, -1f);

            var reactionGraded = SaveAsset(NewGraph<HitReactionGraph>("RuntimeReactionGraded"), "RuntimeReactionGraded");
            reactionGraded.entry.minTriggerInterval = 0f;
            reactionGraded.entry.overrideDuration = true;
            reactionGraded.entry.manualDuration = 0.05f;
            var rgSelect = AddGraphAction(reactionGraded, "SelectTarget");
            rgSelect.selectionRules = new SkillTargetSelection
            {
                sceneEnemies = true,
                maxTargets = 2,
                centerReference = SkillTargetSelection.CenterReference.CurrentTarget,
                excludeCenterTarget = true,
                centerMaxDistance = 5f,
                executionMode = SkillTargetSelection.SelectionExecutionMode.PassOrderedList,
                filters = new List<TargetFilter> { new TargetAlive() },
                priorities = new List<TargetPriority> { new TargetNearest { descending = false } }
            };
            AddIndexedHpChange(reactionGraded, rgSelect, 1, -35f);
            AddIndexedHpChange(reactionGraded, rgSelect, 2, -15f);

            foreach (var dirty in new Object[] { gatedCast, ungatedCast, selectSkill, singleSelectSkill, countSkill, runtimePassive, runtimeBuffGraph, runtimeReaction,
                healIncludeSelf, supportOtherAllies, countAllEntities, passiveAllyHeal, reactionAllyHeal, projectileAllyAimRule, projectileAllySnap, projectileAllyHeal,
                castDistanceSkill, gradedSharedRule, gradedSplashSkill, unlimitedCountAroundTarget, contagiousBuffGraph, passiveGraded, reactionGraded, db })
                if (dirty) EditorUtility.SetDirty(dirty);
            AssetDatabase.SaveAssets();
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
            actor.mData.SetAttributeValue("hp", 500f);
            actor.mData.SetAttributeValue("chp", 500f);
            if (actor.mData.GetAttributeData("def") != null) actor.mData.SetAttributeValue("def", 0f);
            Physics.SyncTransforms();
            return actor;
        }

        private static IEnumerator WaitUntilReady(Func<bool> predicate, string label, float seconds = 4f)
        {
            float until = Time.realtimeSinceStartup + seconds;
            while (!predicate())
            {
                if (Time.realtimeSinceStartup >= until) throw new TimeoutException(label);
                yield return null;
            }
        }

        private static CombatDamage CreateEmitter(GraphObject skill)
        {
            var go = new GameObject("Emitter_" + skill.name);
            SceneManager.MoveGameObjectToScene(go, battle);
            var emitter = go.AddComponent<CombatDamage>();
            emitter.enabled = false;
            emitter.PhysicsDetection = false;
            emitter.mGraph = skill;
            emitter.Init();
            return emitter;
        }

        private static void ResetHp(float heroHp, EntityComponent hero, params EntityComponent[] enemies)
        {
            hero.mData.SetAttributeValue("chp", heroHp);
            foreach (var e in enemies)
                if (e && e.gameObject.activeSelf) e.mData.SetAttributeValue("chp", 200f);
        }

        private static IEnumerator RunPlayModeChecks()
        {
            battle = SceneManager.GetActiveScene();
            float originalInterval = GameManager.OverTimeEffectData.OverTimeEffectInterval;
            GameManager.OverTimeEffectData.OverTimeEffectInterval = 100f;
            try
            {
            SkillPreviewResources.EnsureInitialized();
            yield return WaitUntilReady(() => !SkillPreviewResources.IsLoading, "等待预览资源初始化");

            var seed = GameManager.EntityManagerData.EntityData.EntityList.Select(e => GameManager.GetEntity(e.uid))
                .First(e => e != null && !GameManager.GetEntityInstance(e.uid) && e.GetAttributeData("chp") != null);
            templateUid = seed.uid;
            seed.MultipleInstances = true;

            var hero = SpawnActor("friendly", Vector3.zero, "Hero");
            var e1 = SpawnActor("hostile", new Vector3(0, 0, 2f), "E1");
            var e2 = SpawnActor("hostile", new Vector3(0, 0, 3f), "E2");
            var e3 = SpawnActor("hostile", new Vector3(0, 0, 4f), "E3");
            var e4 = SpawnActor("hostile", new Vector3(0, 0, 5f), "E4");
            yield return null;

            T Load<T>(string name) where T : Object => AssetDatabase.LoadAssetAtPath<T>(Folder + "/" + name + ".asset");

            // =========================================================================
            // 1. Active Skill CastSelection (limit 3) + Entry Condition + cast.targetCount (4 -> 3 -> 2 -> 1)
            // =========================================================================
            var gatedCast = Load<GraphObject>("RuntimeGatedCast");
            var ungatedCast = Load<GraphObject>("RuntimeUngatedCast");
            var gatedEmitter = CreateEmitter(gatedCast);
            var ungatedEmitter = CreateEmitter(ungatedCast);

            // 4 live enemies -> capped at limit 3 -> cast.targetCount == 3 -> primary E1 loses 60 / 3 = 20 HP.
            ResetHp(100f, hero, e1, e2, e3, e4);
            Check(gatedEmitter.TryCastSkill(hero.mData, null), "4 怪时入口条件 cast.targetCount>=2 应通过");
            yield return WaitUntilReady(() => Mathf.Abs(e1.GetAttributeFloat("chp") - 180f) < 0.05f, "4 怪截断为 3 人时主目标扣血 20");

            // Kill E4 -> 3 live enemies -> cast.targetCount == 3 -> E1 loses 20 HP.
            e4.mData.SetAttributeValue("chp", 0f);
            ResetHp(100f, hero, e1, e2, e3);
            Check(gatedEmitter.TryCastSkill(hero.mData, null), "3 怪时入口条件应通过");
            yield return WaitUntilReady(() => Mathf.Abs(e1.GetAttributeFloat("chp") - 180f) < 0.05f, "3 怪时主目标扣血 20");

            // Kill E3 -> 2 live enemies -> cast.targetCount == 2 -> E1 loses 60 / 2 = 30 HP.
            e3.mData.SetAttributeValue("chp", 0f);
            ResetHp(100f, hero, e1, e2);
            Check(gatedEmitter.TryCastSkill(hero.mData, null), "2 怪时入口条件应通过");
            yield return WaitUntilReady(() => Mathf.Abs(e1.GetAttributeFloat("chp") - 170f) < 0.05f, "2 怪时主目标扣血 30");

            // Kill E2 -> 1 live enemy -> cast.targetCount == 1 -> blocked by entry condition cast.targetCount >= 2!
            e2.mData.SetAttributeValue("chp", 0f);
            ResetHp(100f, hero, e1);
            Check(!gatedEmitter.TryCastSkill(hero.mData, null), "仅剩 1 怪时技能入口条件 cast.targetCount>=2 必须拦截施法");
            yield return null;
            yield return null;
            Check(Mathf.Abs(e1.GetAttributeFloat("chp") - 200f) < 0.05f, "被技能入口条件拦截后不应扣血");

            // Ungated cast with 1 live enemy -> cast.targetCount == 1 -> E1 takes full 60 / 1 = 60 HP!
            Check(ungatedEmitter.TryCastSkill(hero.mData, null), "无门槛主动技能在 1 怪时应正常释放");
            yield return WaitUntilReady(() => Mathf.Abs(e1.GetAttributeFloat("chp") - 140f) < 0.05f, "1 怪时 cast.targetCount=1 应吃满 60 伤害");

            // =========================================================================
            // 2. Active Skill SelectTarget (select.count = 3 / 2 / 1 + sibling isolation + Limit=1)
            // =========================================================================
            var selectEmitter = CreateEmitter(Load<GraphObject>("RuntimeSelectSkill"));
            var singleSelectEmitter = CreateEmitter(Load<GraphObject>("RuntimeSingleSelectSkill"));

            // Revive all 4 -> SelectTarget (limit 3) hits E1, E2, E3 for 20 each, E4 untouched, hero gains fallback +7 (unpolluted).
            ResetHp(100f, hero, e1, e2, e3, e4);
            Check(selectEmitter.TryCastSkill(hero.mData, null), "释放 SelectTarget 技能 (4 怪)");
            yield return WaitUntilReady(() =>
                Mathf.Abs(e1.GetAttributeFloat("chp") - 180f) < 0.05f &&
                Mathf.Abs(e2.GetAttributeFloat("chp") - 180f) < 0.05f &&
                Mathf.Abs(e3.GetAttributeFloat("chp") - 180f) < 0.05f &&
                Mathf.Abs(hero.GetAttributeFloat("chp") - 107f) < 0.05f, "SelectTarget 4->3 分摊与旁路隔离");
            Check(Mathf.Abs(e4.GetAttributeFloat("chp") - 200f) < 0.05f, "第 4 个怪不应被上限 3 的 SelectTarget 选中");

            // 2 live enemies -> E1 & E2 lose 30 each, hero +7.
            e3.mData.SetAttributeValue("chp", 0f);
            e4.mData.SetAttributeValue("chp", 0f);
            ResetHp(100f, hero, e1, e2);
            Check(selectEmitter.TryCastSkill(hero.mData, null), "释放 SelectTarget 技能 (2 怪)");
            yield return WaitUntilReady(() =>
                Mathf.Abs(e1.GetAttributeFloat("chp") - 170f) < 0.05f &&
                Mathf.Abs(e2.GetAttributeFloat("chp") - 170f) < 0.05f &&
                Mathf.Abs(hero.GetAttributeFloat("chp") - 107f) < 0.05f, "SelectTarget 2 人分摊各 30");

            // 1 live enemy -> E1 loses 60, hero +7; also verify Limit=1 SelectTarget deals 60.
            e2.mData.SetAttributeValue("chp", 0f);
            ResetHp(100f, hero, e1);
            Check(selectEmitter.TryCastSkill(hero.mData, null), "释放 SelectTarget 技能 (1 怪)");
            yield return WaitUntilReady(() =>
                Mathf.Abs(e1.GetAttributeFloat("chp") - 140f) < 0.05f &&
                Mathf.Abs(hero.GetAttributeFloat("chp") - 107f) < 0.05f, "SelectTarget 1 人吃满 60");

            ResetHp(100f, hero, e1);
            Check(singleSelectEmitter.TryCastSkill(hero.mData, null), "释放 Limit=1 SelectTarget 技能");
            yield return WaitUntilReady(() => Mathf.Abs(e1.GetAttributeFloat("chp") - 140f) < 0.05f, "Limit=1 SelectTarget 应写入 select.count=1");

            // =========================================================================
            // 3. Active Skill CountTargets (target.count = 3 / 2 / 1 / 0, single execution!)
            // =========================================================================
            var countEmitter = CreateEmitter(Load<GraphObject>("RuntimeCountSkill"));

            // 4 live enemies within 6m -> capped at 3 -> hero gains (10 + 20*3) + 1 = +71 ONCE!
            ResetHp(100f, hero, e1, e2, e3, e4);
            Check(countEmitter.TryCastSkill(hero.mData, null), "释放 CountTargets 技能 (4 怪)");
            yield return WaitUntilReady(() => Mathf.Abs(hero.GetAttributeFloat("chp") - 171f) < 0.05f, "CountTargets 4->3 单次执行应加 71");

            // Move E3 & E4 outside 6m radius -> 2 enemies in radius -> hero gains (10 + 20*2) + 1 = +51.
            e3.SetPosition(new Vector3(0, 0, 10f), false);
            e4.SetPosition(new Vector3(0, 0, 11f), false);
            Physics.SyncTransforms();
            ResetHp(100f, hero, e1, e2, e3, e4);
            Check(countEmitter.TryCastSkill(hero.mData, null), "释放 CountTargets 技能 (半径内 2 怪)");
            yield return WaitUntilReady(() => Mathf.Abs(hero.GetAttributeFloat("chp") - 151f) < 0.05f, "CountTargets 2 人应加 51");

            // Kill E2 -> 1 enemy in radius -> hero gains (10 + 20*1) + 1 = +31.
            e2.mData.SetAttributeValue("chp", 0f);
            ResetHp(100f, hero, e1);
            Check(countEmitter.TryCastSkill(hero.mData, null), "释放 CountTargets 技能 (半径内 1 怪)");
            yield return WaitUntilReady(() => Mathf.Abs(hero.GetAttributeFloat("chp") - 131f) < 0.05f, "CountTargets 1 人应加 31");

            // Kill E1 -> 0 enemies in radius -> target.count == 0 -> hero gains (10 + 0) + 5 = +15!
            e1.mData.SetAttributeValue("chp", 0f);
            hero.mData.SetAttributeValue("chp", 100f);
            Check(countEmitter.TryCastSkill(hero.mData, null), "释放 CountTargets 技能 (0 怪)");
            yield return WaitUntilReady(() => Mathf.Abs(hero.GetAttributeFloat("chp") - 115f) < 0.05f, "CountTargets 0 人仍执行一次并命中 ==0 分支 (+15)");

            // Restore positions for E3, E4.
            e3.SetPosition(new Vector3(0, 0, 4f), false);
            e4.SetPosition(new Vector3(0, 0, 5f), false);
            Physics.SyncTransforms();

            // =========================================================================
            // 4. PassiveSkillGraph: CountTargets (target.count) & SelectTarget (select.count) across 3 / 2 / 1 / 0
            // =========================================================================
            var passiveGraph = Load<PassiveSkillGraph>("RuntimePassiveTargetCount");
            ulong passiveSlot = PassiveSkillRunner.Equip(hero.mData.RuntimeId, passiveGraph, 1);
            Check(passiveSlot != 0, "装备人数测试被动失败");

            // 3 enemies: hero +30, each enemy -10.
            e4.mData.SetAttributeValue("chp", 0f);
            ResetHp(100f, hero, e1, e2, e3);
            CombatPassiveEventBus.NotifyCustomEvent(hero.mData, "target-count-passive", 0f, null, false);
            yield return WaitUntilReady(() =>
                Mathf.Abs(hero.GetAttributeFloat("chp") - 130f) < 0.05f &&
                Mathf.Abs(e1.GetAttributeFloat("chp") - 190f) < 0.05f &&
                Mathf.Abs(e2.GetAttributeFloat("chp") - 190f) < 0.05f &&
                Mathf.Abs(e3.GetAttributeFloat("chp") - 190f) < 0.05f, "被动 3 怪统计与分摊");

            // 2 enemies: hero +20, E1 & E2 -15 each.
            e3.mData.SetAttributeValue("chp", 0f);
            ResetHp(100f, hero, e1, e2);
            CombatPassiveEventBus.NotifyCustomEvent(hero.mData, "target-count-passive", 0f, null, false);
            yield return WaitUntilReady(() =>
                Mathf.Abs(hero.GetAttributeFloat("chp") - 120f) < 0.05f &&
                Mathf.Abs(e1.GetAttributeFloat("chp") - 185f) < 0.05f &&
                Mathf.Abs(e2.GetAttributeFloat("chp") - 185f) < 0.05f, "被动 2 怪统计与分摊");

            // 1 enemy: hero +10, E1 -30.
            e2.mData.SetAttributeValue("chp", 0f);
            ResetHp(100f, hero, e1);
            CombatPassiveEventBus.NotifyCustomEvent(hero.mData, "target-count-passive", 0f, null, false);
            yield return WaitUntilReady(() =>
                Mathf.Abs(hero.GetAttributeFloat("chp") - 110f) < 0.05f &&
                Mathf.Abs(e1.GetAttributeFloat("chp") - 170f) < 0.05f, "被动 1 怪统计与分摊");

            // 0 enemies: hero +3 via target.count == 0 branch!
            e1.mData.SetAttributeValue("chp", 0f);
            hero.mData.SetAttributeValue("chp", 100f);
            CombatPassiveEventBus.NotifyCustomEvent(hero.mData, "target-count-passive", 0f, null, false);
            yield return WaitUntilReady(() => Mathf.Abs(hero.GetAttributeFloat("chp") - 103f) < 0.05f, "被动 0 怪统计分支");
            PassiveSkillRunner.ClearEquipped(hero.mData.RuntimeId);

            // =========================================================================
            // 5. Buff Periodic DesignGraph: CountTargets (target.count) & SelectTarget (select.count) across 3 / 2 / 1 / 0
            // =========================================================================
            var buffSetting = GameManager.OverTimeEffectData.overTimeEffects.Single(e => e.uid == TestBuffUid);
            var buffInstance = new OverTimeEffectInstance(buffSetting);
            hero.mData.AddOverTimeEffect(TestBuffUid, hero.mData);

            // 3 enemies: hero +12, E1/E2/E3 -4 each.
            e4.mData.SetAttributeValue("chp", 0f);
            ResetHp(100f, hero, e1, e2, e3);
            buffInstance.Execute(TestBuffUid, 1, hero.mData, hero.mData);
            yield return WaitUntilReady(() =>
                Mathf.Abs(hero.GetAttributeFloat("chp") - 112f) < 0.05f &&
                Mathf.Abs(e1.GetAttributeFloat("chp") - 196f) < 0.05f &&
                Mathf.Abs(e2.GetAttributeFloat("chp") - 196f) < 0.05f &&
                Mathf.Abs(e3.GetAttributeFloat("chp") - 196f) < 0.05f, "Buff 周期图 3 怪统计与分摊");

            // 2 enemies: hero +8, E1/E2 -6 each.
            e3.mData.SetAttributeValue("chp", 0f);
            ResetHp(100f, hero, e1, e2);
            buffInstance.Execute(TestBuffUid, 1, hero.mData, hero.mData);
            yield return WaitUntilReady(() =>
                Mathf.Abs(hero.GetAttributeFloat("chp") - 108f) < 0.05f &&
                Mathf.Abs(e1.GetAttributeFloat("chp") - 194f) < 0.05f &&
                Mathf.Abs(e2.GetAttributeFloat("chp") - 194f) < 0.05f, "Buff 周期图 2 怪统计与分摊");

            // 1 enemy: hero +4, E1 -12.
            e2.mData.SetAttributeValue("chp", 0f);
            ResetHp(100f, hero, e1);
            buffInstance.Execute(TestBuffUid, 1, hero.mData, hero.mData);
            yield return WaitUntilReady(() =>
                Mathf.Abs(hero.GetAttributeFloat("chp") - 104f) < 0.05f &&
                Mathf.Abs(e1.GetAttributeFloat("chp") - 188f) < 0.05f, "Buff 周期图 1 怪统计与分摊");

            // 0 enemies: hero +2 via target.count == 0 branch!
            e1.mData.SetAttributeValue("chp", 0f);
            hero.mData.SetAttributeValue("chp", 100f);
            buffInstance.Execute(TestBuffUid, 1, hero.mData, hero.mData);
            yield return WaitUntilReady(() => Mathf.Abs(hero.GetAttributeFloat("chp") - 102f) < 0.05f, "Buff 周期图 0 怪统计分支");
            hero.mData.RemoveOverTimeEffect(TestBuffUid);

            // =========================================================================
            // 6. HitReactionGraph: CountTargets (target.count) & SelectTarget (select.count) across 3 / 2 / 1 / 0
            // =========================================================================
            var reactionGraph = Load<HitReactionGraph>("RuntimeReactionTargetCount");
            HitReactionContext MakeHit(EntityComponent attacker) => new()
            {
                VictimRuntimeId = hero.mData.RuntimeId,
                AttackerRuntimeId = attacker ? attacker.mData.RuntimeId : 0,
                HitDirection = -hero.transform.forward,
                HitPoint = hero.transform.position,
                DamageAmount = 5f,
                CombatEventSeed = 99,
                HitSegment = 1,
                SourceCastVersion = 42
            };

            // 3 enemies: hero +15, E1/E2/E3 -10 each.
            e4.mData.SetAttributeValue("chp", 0f);
            ResetHp(100f, hero, e1, e2, e3);
            Check(HitReactionRunner.TryStart(reactionGraph, MakeHit(e1), out ulong rRun1) && rRun1 != 0, "启动受击图 (3 怪)");
            yield return WaitUntilReady(() =>
                Mathf.Abs(hero.GetAttributeFloat("chp") - 115f) < 0.05f &&
                Mathf.Abs(e1.GetAttributeFloat("chp") - 190f) < 0.05f &&
                Mathf.Abs(e2.GetAttributeFloat("chp") - 190f) < 0.05f &&
                Mathf.Abs(e3.GetAttributeFloat("chp") - 190f) < 0.05f, "受击图 3 怪统计与反击分摊");
            HitReactionRunner.Cancel(hero.mData.RuntimeId, rRun1);

            // 2 enemies: hero +10, E1/E2 -15 each.
            e3.mData.SetAttributeValue("chp", 0f);
            ResetHp(100f, hero, e1, e2);
            Check(HitReactionRunner.TryStart(reactionGraph, MakeHit(e1), out ulong rRun2) && rRun2 != 0, "启动受击图 (2 怪)");
            yield return WaitUntilReady(() =>
                Mathf.Abs(hero.GetAttributeFloat("chp") - 110f) < 0.05f &&
                Mathf.Abs(e1.GetAttributeFloat("chp") - 185f) < 0.05f &&
                Mathf.Abs(e2.GetAttributeFloat("chp") - 185f) < 0.05f, "受击图 2 怪统计与反击分摊");
            HitReactionRunner.Cancel(hero.mData.RuntimeId, rRun2);

            // 1 enemy: hero +5, E1 -30.
            e2.mData.SetAttributeValue("chp", 0f);
            ResetHp(100f, hero, e1);
            Check(HitReactionRunner.TryStart(reactionGraph, MakeHit(e1), out ulong rRun3) && rRun3 != 0, "启动受击图 (1 怪)");
            yield return WaitUntilReady(() =>
                Mathf.Abs(hero.GetAttributeFloat("chp") - 105f) < 0.05f &&
                Mathf.Abs(e1.GetAttributeFloat("chp") - 170f) < 0.05f, "受击图 1 怪统计与反击分摊");
            HitReactionRunner.Cancel(hero.mData.RuntimeId, rRun3);

            // 0 enemies: hero +2 via target.count == 0 branch!
            e1.mData.SetAttributeValue("chp", 0f);
            hero.mData.SetAttributeValue("chp", 100f);
            Check(HitReactionRunner.TryStart(reactionGraph, MakeHit(null), out ulong rRun4) && rRun4 != 0, "启动受击图 (0 怪)");
            yield return WaitUntilReady(() => Mathf.Abs(hero.GetAttributeFloat("chp") - 102f) < 0.05f, "受击图 0 怪统计分支");
            HitReactionRunner.Cancel(hero.mData.RuntimeId, rRun4);

            // =========================================================================
            // 7. Universal Same-Faction Ally & All-Entities Target Selection Across All Entry Points
            // =========================================================================
            var ally1 = SpawnActor("friendly", new Vector3(-2.5f, 0f, 1.5f), "Ally1");
            var ally2 = SpawnActor("friendly", new Vector3(2.5f, 0f, 2.5f), "Ally2");
            var healIncludeSelfEmitter = CreateEmitter(Load<GraphObject>("RuntimeHealAllyIncludeSelf"));
            var supportOtherAlliesSkill = Load<GraphObject>("RuntimeSupportOtherAllies");
            var supportOtherAlliesEmitter = CreateEmitter(supportOtherAlliesSkill);
            var countAllEmitter = CreateEmitter(Load<GraphObject>("RuntimeCountAllEntities"));
            var projectileAllyEmitter = CreateEmitter(Load<GraphObject>("RuntimeProjectileAllyHeal"));

            // 7A. Cast Entry SceneAlliesIncludeSelf: ignores lower-HP enemy e1 (5/500), picks lowest-HP% ally including self.
            e1.mData.SetAttributeValue("chp", 5f);
            e2.mData.SetAttributeValue("chp", 80f);
            e3.mData.SetAttributeValue("chp", 0f);
            e4.mData.SetAttributeValue("chp", 0f);
            hero.mData.SetAttributeValue("chp", 20f);
            ally1.mData.SetAttributeValue("chp", 40f);
            ally2.mData.SetAttributeValue("chp", 120f);
            var selfHealTargets = SkillCastTargets.Resolve(healIncludeSelfEmitter.mGraph, hero.mData, e1.mData);
            Check(selfHealTargets.Primary == hero.mData && selfHealTargets.Ordered.Count == 1,
                "同阵营（含自身）施法入口应忽略残血敌方并选中血量最低的施法者自身");
            Check(healIncludeSelfEmitter.TryCastSkill(selfHealTargets), "同阵营（含自身）对自身施放治疗");
            yield return WaitUntilReady(() => Mathf.Abs(hero.GetAttributeFloat("chp") - 70f) < 0.05f, "同阵营（含自身）治疗自身 +50");
            Check(Mathf.Abs(ally1.GetAttributeFloat("chp") - 40f) < 0.05f && Mathf.Abs(e1.GetAttributeFloat("chp") - 5f) < 0.05f,
                "同阵营（含自身）治疗自身时不应影响其他队友或敌方");

            // Now hero is at 70/500, ally1 is lowest at 40/500 -> SceneAlliesIncludeSelf picks ally1!
            var allyHealTargets = SkillCastTargets.Resolve(healIncludeSelfEmitter.mGraph, hero.mData, e1.mData);
            Check(allyHealTargets.Primary == ally1.mData, "同阵营（含自身）在队友血量更低时应自动切到队友");
            Check(healIncludeSelfEmitter.TryCastSkill(allyHealTargets), "同阵营（含自身）对残血队友施放治疗");
            yield return WaitUntilReady(() => Mathf.Abs(ally1.GetAttributeFloat("chp") - 90f) < 0.05f, "同阵营（含自身）治疗队友 +50");

            // 7B. Cast Entry & SelectTarget & Presentation Rule SceneAlliesExcludeSelf: excludes self even when self is lowest HP (20/500)!
            hero.mData.SetAttributeValue("chp", 20f);
            ally1.mData.SetAttributeValue("chp", 40f);
            ally2.mData.SetAttributeValue("chp", 120f);
            var otherAllyTargets = SkillCastTargets.Resolve(supportOtherAlliesSkill, hero.mData, e1.mData);
            Check(otherAllyTargets.Primary == ally1.mData && otherAllyTargets.Ordered.Count == 2 &&
                  otherAllyTargets.Ordered[1] == ally2.mData,
                "同阵营其他友方（不含自身）应排除施法者自身并按血量比例排序队友");
            var flashAction = supportOtherAlliesSkill.RootSet.Actions.Single(a => a.ClassName == "Flash");
            var presentationState = new GraphRuntimeState
            {
                RootState = new RootRuntimeState
                {
                    InvolvedEntityDic = new Dictionary<string, ulong> { ["Dealer"] = hero.mData.RuntimeId }
                }
            };
            var flashActors = SkillPresentationTargets.Select(flashAction, presentationState).ToArray();
            Check(flashActors.Length == 2 && flashActors[0] == ally1 && flashActors[1] == ally2,
                "表现动作『高级：按规则选目标』选同阵营其他友方时应仅返回队友 Ally1、Ally2");
            Check(supportOtherAlliesEmitter.TryCastSkill(otherAllyTargets), "同阵营其他友方（不含自身）群体支援施放");
            // select.count == 2 -> each selected teammate heals 25 + 10 * 2 = +45! Hero stays at 20, e1 stays at 5!
            yield return WaitUntilReady(() =>
                Mathf.Abs(ally1.GetAttributeFloat("chp") - 85f) < 0.05f &&
                Mathf.Abs(ally2.GetAttributeFloat("chp") - 165f) < 0.05f,
                "同阵营其他友方（不含自身）SelectTarget 为两名队友各回血 +45");
            Check(Mathf.Abs(hero.GetAttributeFloat("chp") - 20f) < 0.05f && Mathf.Abs(e1.GetAttributeFloat("chp") - 5f) < 0.05f,
                "同阵营其他友方（不含自身）不应影响施法者自身或敌方");

            // Hostile faction symmetry: monster e1 ("hostile") casts SceneAlliesExcludeSelf -> selects monster e2 ("hostile") only!
            var monsterSupportTargets = SkillCastTargets.Resolve(supportOtherAlliesSkill, e1.mData, hero.mData);
            Check(monsterSupportTargets.Primary == e2.mData && monsterSupportTargets.Ordered.Count == 1,
                "敌方怪物施放同阵营其他友方技能时应选中同阵营怪物队友 e2");
            Check(supportOtherAlliesEmitter.TryCastSkill(monsterSupportTargets), "敌方怪物同阵营支援施放");
            // select.count == 1 -> e2 heals 25 + 10 * 1 = +35 (80 -> 115)!
            yield return WaitUntilReady(() => Mathf.Abs(e2.GetAttributeFloat("chp") - 115f) < 0.05f,
                "敌方怪物同阵营支援为怪物队友 e2 回血 +35");
            Check(Mathf.Abs(e1.GetAttributeFloat("chp") - 5f) < 0.05f && Mathf.Abs(hero.GetAttributeFloat("chp") - 20f) < 0.05f,
                "敌方怪物同阵营（不含自身）不应影响自身 e1 或玩家阵营");

            // 7C. SceneAllEntities CountTargets: 3 live friendly (hero, ally1, ally2) + 2 live hostile (e1, e2) = 5 total live entities -> hero +50!
            hero.mData.SetAttributeValue("chp", 100f);
            Check(countAllEmitter.TryCastSkill(hero.mData, null), "当前场景全部实体统计施放");
            yield return WaitUntilReady(() => Mathf.Abs(hero.GetAttributeFloat("chp") - 150f) < 0.05f,
                "当前场景全部实体应同时统计敌我双方共 5 名存活实体");

            // 7D. PassiveSkillGraph (SceneAlliesExcludeSelf), HitReactionGraph (SceneAlliesIncludeSelf), and Projectile AimRule (SceneAlliesExcludeSelf):
            var passiveAllyGraph = Load<PassiveSkillGraph>("RuntimePassiveAllyHeal");
            ulong allyPassiveSlot = PassiveSkillRunner.Equip(hero.mData.RuntimeId, passiveAllyGraph, 1);
            Check(allyPassiveSlot != 0, "挂载同阵营治疗被动");
            try
            {
                hero.mData.SetAttributeValue("chp", 100f);
                ally1.mData.SetAttributeValue("chp", 50f);
                ally2.mData.SetAttributeValue("chp", 60f);
                CombatPassiveEventBus.NotifyCustomEvent(hero.mData, "ally-heal-passive", 0f, null, false);
                yield return WaitUntilReady(() =>
                    Mathf.Abs(ally1.GetAttributeFloat("chp") - 65f) < 0.05f &&
                    Mathf.Abs(ally2.GetAttributeFloat("chp") - 75f) < 0.05f,
                    "被动技能同阵营其他友方为两名队友各回血 +15");
                Check(Mathf.Abs(hero.GetAttributeFloat("chp") - 100f) < 0.05f, "被动技能同阵营其他友方不作用于自身");
            }
            finally
            {
                PassiveSkillRunner.ClearEquipped(hero.mData.RuntimeId);
            }

            var reactionAllyGraph = Load<HitReactionGraph>("RuntimeReactionAllyHeal");
            hero.mData.SetAttributeValue("chp", 100f);
            ally1.mData.SetAttributeValue("chp", 50f);
            ally2.mData.SetAttributeValue("chp", 60f);
            Check(HitReactionRunner.TryStart(reactionAllyGraph, MakeHit(e1), out ulong rAllyRun) && rAllyRun != 0, "启动同阵营治疗受击图");
            yield return WaitUntilReady(() =>
                Mathf.Abs(hero.GetAttributeFloat("chp") - 110f) < 0.05f &&
                Mathf.Abs(ally1.GetAttributeFloat("chp") - 60f) < 0.05f &&
                Mathf.Abs(ally2.GetAttributeFloat("chp") - 70f) < 0.05f,
                "受击图同阵营（含自身）为自身与两名队友各回血 +10");
            HitReactionRunner.Cancel(hero.mData.RuntimeId, rAllyRun);

            // Projectile AimRule targeting injured teammate ally1 (50/500 < ally2 70/500): flies to ally1 and heals +45 on contact!
            ally1.mData.SetAttributeValue("chp", 50f);
            ally2.mData.SetAttributeValue("chp", 70f);
            Check(projectileAllyEmitter.TryCastSkill(hero.mData, null), "投射物按规则瞄准残血队友发射");
            yield return WaitUntilReady(() => Mathf.Abs(ally1.GetAttributeFloat("chp") - 95f) < 0.05f,
                "投射物命中同阵营残血队友 Ally1 并回血 +45");
            Check(Mathf.Abs(ally2.GetAttributeFloat("chp") - 70f) < 0.05f && Mathf.Abs(e1.GetAttributeFloat("chp") - 5f) < 0.05f,
                "投射物按规则命中指定队友时不应误伤其他角色");

            // =========================================================================
            // 8. Graded Target-Centered Selection, Bidirectional Priorities, N-th Person, Distances, RuntimeId GC, and 一阳指
            // =========================================================================
            // 8A. Cast Entry Distance (cast.targetDistance & SkillCastTargets.PrimaryDistance):
            hero.SetPosition(Vector3.zero, false);
            e1.SetPosition(new Vector3(0f, 0f, 3.5f), false);
            e2.mData.SetAttributeValue("chp", 0f);
            e3.mData.SetAttributeValue("chp", 0f);
            e4.mData.SetAttributeValue("chp", 0f);
            e1.mData.SetAttributeValue("chp", 200f);
            hero.mData.SetAttributeValue("chp", 100f);
            Physics.SyncTransforms();

            var castDistEmitter = CreateEmitter(Load<GraphObject>("RuntimeCastDistanceSkill"));
            var resolvedDistCast = SkillCastTargets.Resolve(castDistEmitter.mGraph, hero.mData, null);
            Check(resolvedDistCast.Primary == e1.mData && Mathf.Abs(resolvedDistCast.PrimaryDistance - 3.5f) < 0.02f,
                $"SkillCastTargets.PrimaryDistance 应为 3.5 米 (实际 {resolvedDistCast.PrimaryDistance})");
            Check(castDistEmitter.TryCastSkill(resolvedDistCast), "释放施法距离校验技能");
            yield return WaitUntilReady(() => Mathf.Abs(hero.GetAttributeFloat("chp") - 135f) < 0.1f,
                $"cast.targetDistance=3.5 米应使施法者生命 +35 (实际 {hero.GetAttributeFloat("chp")})");

            // 8B. Target-centered 5m shared rule Asset + unlimitedTargets + bidirectional multi-priority (HP desc -> ATK desc)
            // + PassOrderedList + downstream N-th person (1st, 2nd, 3rd, 4th=Skip) + select.distance & select.nearestDistance:
            var centerFoe = e1;
            var nearA = e2;
            var nearB = e3;
            var nearC = e4;
            var outD = SpawnActor("hostile", new Vector3(0f, 0f, 10.5f), "OutD");

            centerFoe.SetPosition(new Vector3(0f, 0f, 4f), false); // center!
            nearA.SetPosition(new Vector3(3f, 0f, 4f), false);     // 3.0m from centerFoe, HP=120, ATK=30 -> rank #3
            nearB.SetPosition(new Vector3(0f, 0f, 8f), false);     // 4.0m from centerFoe, HP=120, ATK=90 -> rank #2 (tie-broken by ATK desc!)
            nearC.SetPosition(new Vector3(-4.5f, 0f, 4f), false);  // 4.5m from centerFoe, HP=260, ATK=50 -> rank #1 (highest HP!)
            outD.SetPosition(new Vector3(0f, 0f, 10.5f), false);   // 6.5m from centerFoe (> 5m -> excluded!)
            Physics.SyncTransforms();

            centerFoe.mData.SetAttributeValue("chp", 300f);
            nearA.mData.SetAttributeValue("chp", 120f);
            nearB.mData.SetAttributeValue("chp", 120f);
            nearC.mData.SetAttributeValue("chp", 260f);
            outD.mData.SetAttributeValue("chp", 400f);
            if (nearA.mData.GetAttributeData("atk") != null)
            {
                nearA.mData.SetAttributeValue("atk", 30f);
                nearB.mData.SetAttributeValue("atk", 90f);
                nearC.mData.SetAttributeValue("atk", 50f);
                outD.mData.SetAttributeValue("atk", 999f);
            }
            hero.mData.SetAttributeValue("chp", 100f);

            var gradedSplashEmitter = CreateEmitter(Load<GraphObject>("RuntimeGradedSplashSkill"));
            Check(gradedSplashEmitter.TryCastSkill(SkillCastTargets.Direct(gradedSplashEmitter.mGraph, hero.mData, centerFoe.mData)),
                "释放以主目标为中心分级多级排序 + 第 N 个人技能");
            // Expected:
            // - centerFoe excluded (stays 300), outD >5m excluded (stays 400)
            // - #1 nearC (HP 260, dist 4.5m): 260 - 50 = 210
            // - #2 nearB (HP 120, ATK 90, dist 4.0m): 120 - 30 = 90
            // - #3 nearA (HP 120, ATK 30, dist 3.0m): 120 - 10 = 110
            // - #4 skipped!
            // - hero HP: 100 + 10 * select.distance(4.5) + 100 * select.nearestDistance(3.0) = 100 + 45 + 300 = 445!
            yield return WaitUntilReady(() =>
                Mathf.Abs(nearC.GetAttributeFloat("chp") - 210f) < 0.1f &&
                Mathf.Abs(nearB.GetAttributeFloat("chp") - 90f) < 0.1f &&
                Mathf.Abs(nearA.GetAttributeFloat("chp") - 110f) < 0.1f &&
                Mathf.Abs(hero.GetAttributeFloat("chp") - 445f) < 0.2f,
                $"分级多级排序与第 N 个人结算校验失败 (C={nearC.GetAttributeFloat("chp")}, B={nearB.GetAttributeFloat("chp")}, A={nearA.GetAttributeFloat("chp")}, Hero={hero.GetAttributeFloat("chp")})");
            Check(Mathf.Abs(centerFoe.GetAttributeFloat("chp") - 300f) < 0.1f &&
                  Mathf.Abs(outD.GetAttributeFloat("chp") - 400f) < 0.1f,
                "中心目标自身与超过 5 米的目标不应被选中");

            // Unlimited CountTargets around centerFoe (maxTargets=1 overridden by unlimitedTargets=true -> counts all 3 within 5m, nearest=3.0m):
            hero.mData.SetAttributeValue("chp", 100f);
            var unlimitedCountEmitter = CreateEmitter(Load<GraphObject>("RuntimeUnlimitedCountAroundTarget"));
            Check(unlimitedCountEmitter.TryCastSkill(SkillCastTargets.Direct(unlimitedCountEmitter.mGraph, hero.mData, centerFoe.mData)),
                "释放以目标为中心不限人数 CountTargets");
            // hero HP: 100 + 10 * 3 + 100 * 3.0 = 430!
            yield return WaitUntilReady(() => Mathf.Abs(hero.GetAttributeFloat("chp") - 430f) < 0.2f,
                $"不限人数 CountTargets 应统计 3 人且最近 3.0 米 (Hero={hero.GetAttributeFloat("chp")})");

            // 8C-1. PassiveSkillGraph target-centered PassOrderedList + 1st & 2nd person + select.nearestDistance:
            var passiveGradedGraph = Load<PassiveSkillGraph>("RuntimePassiveGraded");
            ulong pgSlot = PassiveSkillRunner.Equip(hero.mData.RuntimeId, passiveGradedGraph, 1);
            Check(pgSlot != 0, "挂载分级选目标被动失败");
            try
            {
                centerFoe.mData.SetAttributeValue("chp", 300f);
                nearA.mData.SetAttributeValue("chp", 200f); // 3.0m -> #1 (-40 -> 160)
                nearB.mData.SetAttributeValue("chp", 200f); // 4.0m -> #2 (-20 -> 180)
                nearC.mData.SetAttributeValue("chp", 200f); // 4.5m -> #3 (untouched)
                hero.mData.SetAttributeValue("chp", 100f);  // +10 * 3.0m = 130
                CombatPassiveEventBus.NotifyCustomEvent(hero.mData, "graded-passive-event", 0f, centerFoe.mData, false);
                yield return WaitUntilReady(() =>
                    Mathf.Abs(nearA.GetAttributeFloat("chp") - 160f) < 0.1f &&
                    Mathf.Abs(nearB.GetAttributeFloat("chp") - 180f) < 0.1f &&
                    Mathf.Abs(hero.GetAttributeFloat("chp") - 130f) < 0.2f,
                    "被动技能以事件目标为中心选第 1/2 个人及最近距离校验失败");
                Check(Mathf.Abs(centerFoe.GetAttributeFloat("chp") - 300f) < 0.1f &&
                      Mathf.Abs(nearC.GetAttributeFloat("chp") - 200f) < 0.1f,
                    "被动技能应排除中心目标自身与名额外的第 3 人");
            }
            finally
            {
                PassiveSkillRunner.ClearEquipped(hero.mData.RuntimeId);
            }

            // 8C-2. HitReactionGraph target-centered (around Attacker = centerFoe) PassOrderedList + 1st & 2nd person:
            var reactionGradedGraph = Load<HitReactionGraph>("RuntimeReactionGraded");
            centerFoe.mData.SetAttributeValue("chp", 300f);
            nearA.mData.SetAttributeValue("chp", 200f); // 3.0m from attacker centerFoe -> #1 (-35 -> 165)
            nearB.mData.SetAttributeValue("chp", 200f); // 4.0m from attacker centerFoe -> #2 (-15 -> 185)
            nearC.mData.SetAttributeValue("chp", 200f);
            Check(HitReactionRunner.TryStart(reactionGradedGraph, MakeHit(centerFoe), out ulong rgRun) && rgRun != 0, "启动分级受击反击图");
            yield return WaitUntilReady(() =>
                Mathf.Abs(nearA.GetAttributeFloat("chp") - 165f) < 0.1f &&
                Mathf.Abs(nearB.GetAttributeFloat("chp") - 185f) < 0.1f,
                "受击图以攻击来源为中心选第 1/2 个人反击校验失败");
            Check(Mathf.Abs(centerFoe.GetAttributeFloat("chp") - 300f) < 0.1f &&
                  Mathf.Abs(nearC.GetAttributeFloat("chp") - 200f) < 0.1f,
                "受击图应排除攻击来源中心自身与名额外敌人");
            HitReactionRunner.Cancel(hero.mData.RuntimeId, rgRun);

            // 8C-3. Buff Periodic DesignGraph target-centered (around Buff holder = centerFoe, sorted Distance DESCENDING!)
            // + Dead-caster RuntimeId retirement & same-template respawn safety:
            const string contagiousUid = "test.target-count.contagious";
            var tempCaster = SpawnActor("friendly", new Vector3(-2f, 0f, 0f), "TempCaster");
            ulong retiredCasterId = tempCaster.mData.RuntimeId;
            var contagiousSetting = GameManager.OverTimeEffectData.overTimeEffects.Single(e => e.uid == contagiousUid);
            var contagiousInstance = new OverTimeEffectInstance(contagiousSetting);
            centerFoe.mData.AddOverTimeEffect(contagiousUid, tempCaster.mData);

            // Retire tempCaster AND spawn a brand-new actor from the same templateUid before Buff ticks!
            Object.DestroyImmediate(tempCaster.gameObject);
            Check(GameManager.GetEntityByRuntimeId(retiredCasterId) == null, "退场施法者旧 RuntimeId 必须已注销");
            var respawnedSameTemplate = SpawnActor("friendly", new Vector3(-2f, 0f, 0f), "RespawnedHero");
            Check(respawnedSameTemplate.mData.RuntimeId != retiredCasterId, "同模板重生实例必须分配新 RuntimeId");

            centerFoe.mData.SetAttributeValue("chp", 300f);
            nearA.mData.SetAttributeValue("chp", 200f); // 3.0m
            nearB.mData.SetAttributeValue("chp", 200f); // 4.0m -> #2 furthest within 5m (-15 -> 185)
            nearC.mData.SetAttributeValue("chp", 200f); // 4.5m -> #1 furthest within 5m (-25 -> 175)
            outD.mData.SetAttributeValue("chp", 400f);  // 6.5m (>5m excluded)
            contagiousInstance.Execute(contagiousUid, 1, null, centerFoe.mData);
            yield return WaitUntilReady(() =>
                Mathf.Abs(nearC.GetAttributeFloat("chp") - 175f) < 0.1f &&
                Mathf.Abs(nearB.GetAttributeFloat("chp") - 185f) < 0.1f,
                "Buff 周期图在原施法者退场后仍应以状态持有者为中心按距离从大到小命中第 1/2 个人");
            Check(Mathf.Abs(centerFoe.GetAttributeFloat("chp") - 300f) < 0.1f &&
                  Mathf.Abs(nearA.GetAttributeFloat("chp") - 200f) < 0.1f &&
                  Mathf.Abs(outD.GetAttributeFloat("chp") - 400f) < 0.1f,
                "Buff 周期图距离从大到小应排除中心自身、近处第 3 人及 5 米外目标");
            centerFoe.mData.RemoveOverTimeEffect(contagiousUid);
            Object.DestroyImmediate(respawnedSameTemplate.gameObject);

            // 8D. Real 一阳指.asset (25010): castTargetLimit == 1, 1st hit bounces to nearest enemy within 5m of hit target, >5m does NOT bounce!
            var yiyangzhi = AssetDatabase.LoadAssetAtPath<OriginalSkillGraph>("Assets/Resources/宗师之上/逻辑资源/技能/一阳指/一阳指.asset");
            Check(yiyangzhi != null && yiyangzhi.castTargetLimit == 1, "一阳指 castTargetLimit 必须为 1");
            var yyzSelect = yiyangzhi.RootSet.Actions.SingleOrDefault(a => a.ClassName == "SelectTarget");
            var yyzRedirect = yiyangzhi.RootSet.Actions.SingleOrDefault(a => a.ClassName == "RedirectProjectile");
            Check(yyzSelect != null && yyzSelect.projectileHitNumber == 1 &&
                  yyzSelect.selectionRules != null &&
                  yyzSelect.selectionRules.centerReference == SkillTargetSelection.CenterReference.CurrentTarget &&
                  yyzSelect.selectionRules.excludeCenterTarget &&
                  Mathf.Approximately(yyzSelect.selectionRules.centerMaxDistance, 5f) &&
                  yyzSelect.selectionRules.executionMode == SkillTargetSelection.SelectionExecutionMode.PassOrderedList &&
                  yyzRedirect != null &&
                  !yiyangzhi.RootSet.Entities.Any(e => e.Type == EntityType.NextCastTarget) &&
                  !yiyangzhi.RootSet.Branchs.Any(b => b.Type == BranchType.Action && b.outputPort.Count > 1 && b.outputPort[1].uid.Count == 0),
                "一阳指节点图结构必须符合单目标起手 + 第 1 次命中以受击目标为中心 5 米弹射第 1 人且无废弃节点");

            var yyzCaster = SpawnActor("friendly", new Vector3(0f, 0f, 30f), "YyzCaster");
            var yyzFoe1 = SpawnActor("hostile", new Vector3(0f, 0f, 35f), "YyzFoe1");      // 5.0m from caster
            var yyzFoe2 = SpawnActor("hostile", new Vector3(3.2f, 0f, 37.4f), "YyzFoe2");  // 4.0m from Foe1 (<= 5m -> bounces!)
            var yyzFoe3 = SpawnActor("hostile", new Vector3(4.2f, 0f, 38.4f), "YyzFoe3");  // ~1.4m from Foe2 (must NOT bounce a 2nd time!)
            yyzCaster.mData.SetAttributeValue("atk", 10f);
            foreach (var f in new[] { yyzFoe1, yyzFoe2, yyzFoe3 })
            {
                f.mData.SetAttributeValue("hp", 10000f);
                f.mData.SetAttributeValue("chp", 10000f);
                f.mData.SetAttributeValue("def", 1f);
            }
            // Move earlier test enemies far away so Resolve picks yyzFoe1 cleanly:
            foreach (var old in new[] { centerFoe, nearA, nearB, nearC, outD }) old.mData.SetAttributeValue("chp", 0f);
            Physics.SyncTransforms();

            var yyzEmitter1 = CreateEmitter(yiyangzhi);
            yyzEmitter1.SetDynamicValue("skill.level", 1);
            var yyzCast1Targets = SkillCastTargets.Resolve(yiyangzhi, yyzCaster.mData, null);
            Check(yyzCast1Targets.Ordered.Count == 1 && yyzCast1Targets.Primary == yyzFoe1.mData &&
                  Mathf.Abs(yyzCast1Targets.PrimaryDistance - 5f) < 0.05f,
                "一阳指起手选目标应只锁最近 1 个主目标并返回 5 米距离");
            Check(yyzEmitter1.TryCastSkill(yyzCast1Targets), "释放一阳指（5 米内有第 2 个敌人）");
            yield return WaitUntilReady(() =>
                yyzFoe1.GetAttributeFloat("chp") < 9999f &&
                yyzFoe2.GetAttributeFloat("chp") < 9999f,
                "一阳指命中第 1 个目标后应弹射命中 4 米外的第 2 个目标");
            yield return new WaitForSeconds(0.25f);
            Check(Mathf.Abs(yyzFoe3.GetAttributeFloat("chp") - 10000f) < 0.05f,
                "一阳指仅第 1 次命中弹射，不应继续弹射第 3 个目标");

            // Beyond 5m (6.5m from Foe1): must NOT bounce!
            yyzFoe1.mData.RemoveOverTimeEffect("zszs.yanghuo");
            yyzFoe2.mData.RemoveOverTimeEffect("zszs.yanghuo");
            yyzFoe1.mData.SetAttributeValue("chp", 10000f);
            yyzFoe2.mData.SetAttributeValue("chp", 10000f);
            yyzFoe2.SetPosition(new Vector3(0f, 0f, 41.5f), false); // 6.5m > 5m from Foe1!
            yyzFoe3.mData.SetAttributeValue("chp", 0f);
            Physics.SyncTransforms();

            var yyzEmitter2 = CreateEmitter(yiyangzhi);
            yyzEmitter2.SetDynamicValue("skill.level", 1);
            Check(yyzEmitter2.TryCastSkill(SkillCastTargets.Resolve(yiyangzhi, yyzCaster.mData, null)),
                "释放一阳指（第 2 个敌人超出 5 米）");
            yield return WaitUntilReady(() => yyzFoe1.GetAttributeFloat("chp") < 9999f, "一阳指第二次施放命中主目标");
            yield return new WaitForSeconds(0.35f);
            Check(Mathf.Abs(yyzFoe2.GetAttributeFloat("chp") - 10000f) < 0.05f,
                "第 2 个目标距主目标 6.5 米（> 5 米）时一阳指不应弹射");

            // =========================================================================
            // 9. ISkillExternalTargetProvider Interface: Unassigned RuntimeId Auto-Allocation & Multi-Battle Scope Isolation
            // =========================================================================
            // 9A. Pure-data external Entities created by external logic WITHOUT RuntimeId (RegisteredId == 0):
            var rawCaster = seed.Copy();
            rawCaster.Tags.Clear();
            rawCaster.Tags.Add("friendly");
            rawCaster.Position = new Vector3(100f, 0f, 0f);
            rawCaster.SetAttributeValue("hp", 500f);
            rawCaster.SetAttributeValue("chp", 100f);

            var rawEnemyFar = seed.Copy();
            rawEnemyFar.Tags.Clear();
            rawEnemyFar.Tags.Add("hostile");
            rawEnemyFar.Position = new Vector3(100f, 0f, 4f); // 4.0m from rawCaster
            rawEnemyFar.SetAttributeValue("hp", 500f);
            rawEnemyFar.SetAttributeValue("chp", 200f);

            var rawAlly = seed.Copy();
            rawAlly.Tags.Clear();
            rawAlly.Tags.Add("friendly");
            rawAlly.Position = new Vector3(102f, 0f, 0f); // 2.0m from rawCaster
            rawAlly.SetAttributeValue("hp", 500f);
            rawAlly.SetAttributeValue("chp", 150f);

            Check(rawCaster.RegisteredId == 0 && rawEnemyFar.RegisteredId == 0 && rawAlly.RegisteredId == 0,
                "外部新建 Entity 在传入技能系统前 RegisteredId 应为 0（外部不负责分配）");

            var pureExternalProvider = new TestExternalTargetProvider();
            pureExternalProvider.Add(rawCaster, groupOrCampId: 1, slotIndex: 0, tag: "Leader", customValue: 11f);
            pureExternalProvider.Add(rawEnemyFar, groupOrCampId: 2, slotIndex: 3, tag: "Boss", customValue: 99f);
            pureExternalProvider.Add(rawAlly, groupOrCampId: 1, slotIndex: 1, tag: "Partner", customValue: 22f);

            var pureResolved = SkillCastTargets.ResolveFromProvider(castDistEmitter.mGraph, rawCaster, pureExternalProvider);
            Check(rawCaster.RegisteredId != 0 && rawEnemyFar.RegisteredId != 0 && rawAlly.RegisteredId != 0 &&
                  GameManager.GetEntityByRuntimeId(rawEnemyFar.RegisteredId) == rawEnemyFar,
                "技能系统接收 ISkillExternalTargetProvider 时必须自动为未赋值的 Entity 分配并注册 RuntimeId");
            Check(pureResolved.HasExternalTargets && pureResolved.ExternalTargetCount == 3 &&
                  pureResolved.Primary == rawEnemyFar && Mathf.Abs(pureResolved.PrimaryDistance - 4f) < 0.02f,
                "纯外部接口目标池应正确筛选敌方主目标并返回总人数 3 与主目标距离 4 米");
            Check(pureResolved.TryGetExternalTargetInfo(rawEnemyFar, out var bossInfo) &&
                  bossInfo.ExternalIndex == 1 && bossInfo.GroupOrCampId == 2 && bossInfo.SlotIndex == 3 &&
                  bossInfo.Tag == "Boss" && Mathf.Approximately(bossInfo.CustomValue, 99f),
                "应能通过选出的目标查询外部接口对应的序号、阵营槽位与扩展信息");
            GameManager.UnregisterRuntimeEntity(rawCaster.RegisteredId);
            GameManager.UnregisterRuntimeEntity(rawEnemyFar.RegisteredId);
            GameManager.UnregisterRuntimeEntity(rawAlly.RegisteredId);

            // 9B. Multi-Battle Scene Isolation across Cast Entry, 一阳指 5m Bounce, SelectTarget (Enemy/Ally/All), CountTargets, Buff, Passive, HitReaction:
            // Spawn TWO battles side-by-side in the SAME Unity scene:
            // - Battle A (in externalProvider): extCaster at (0,0,60), extEnemy1 at (0,0,64) [4m], extEnemy2 at (3,0,64) [3m from extEnemy1], extAlly at (-2,0,60)
            // - Battle B (OUTSIDE externalProvider, standing EVEN CLOSER!): bystanderEnemyA at (0,0,61.5) [1.5m from extCaster!],
            //   bystanderBounceEnemy at (1,0,64) [1.0m from extEnemy1!], bystanderInjuredAlly at (-1,0,60) [HP=10/500, lowest in scene!]
            var extCaster = SpawnActor("friendly", new Vector3(0f, 0f, 60f), "ExtCaster");
            var extAlly = SpawnActor("friendly", new Vector3(-2f, 0f, 60f), "ExtAlly");
            var extEnemy1 = SpawnActor("hostile", new Vector3(0f, 0f, 64f), "ExtEnemy1");
            var extEnemy2 = SpawnActor("hostile", new Vector3(3f, 0f, 64f), "ExtEnemy2");

            var bystanderEnemyNearCaster = SpawnActor("hostile", new Vector3(0f, 0f, 61.5f), "BystanderNearCaster");
            var bystanderEnemyNearHit = SpawnActor("hostile", new Vector3(1f, 0f, 64f), "BystanderNearHit");
            var bystanderInjuredAlly = SpawnActor("friendly", new Vector3(-1f, 0f, 60f), "BystanderInjuredAlly");

            extCaster.mData.SetAttributeValue("atk", 10f);
            extCaster.mData.SetAttributeValue("chp", 200f);
            extAlly.mData.SetAttributeValue("chp", 120f);
            bystanderInjuredAlly.mData.SetAttributeValue("chp", 10f); // Much lower HP than extAlly, but NOT in externalProvider!
            foreach (var f in new[] { extEnemy1, extEnemy2, bystanderEnemyNearCaster, bystanderEnemyNearHit })
            {
                f.mData.SetAttributeValue("hp", 10000f);
                f.mData.SetAttributeValue("chp", 10000f);
                f.mData.SetAttributeValue("def", 1f);
            }
            Physics.SyncTransforms();

            var battleAProvider = new TestExternalTargetProvider();
            battleAProvider.Add(extCaster.mData, 1, 0, "BattleA_Caster");
            battleAProvider.Add(extAlly.mData, 1, 1, "BattleA_Ally");
            battleAProvider.Add(extEnemy1.mData, 2, 0, "BattleA_E1");
            battleAProvider.Add(extEnemy2.mData, 2, 1, "BattleA_E2");

            // 1) Cast 一阳指 with battleAProvider:
            // Even though bystanderEnemyNearCaster is at 1.5m (right in front of extCaster!) and bystanderEnemyNearHit is 1.0m from extEnemy1,
            // 一阳指 MUST lock extEnemy1 (4.0m), fly past bystanderEnemyNearCaster without colliding with it, hit extEnemy1,
            // and bounce to extEnemy2 (3.0m) while completely ignoring bystanderEnemyNearHit (1.0m)!
            var yyzExtEmitter = CreateEmitter(yiyangzhi);
            yyzExtEmitter.SetDynamicValue("skill.level", 1);
            var yyzExtTargets = SkillCastTargets.ResolveFromProvider(yiyangzhi, extCaster.mData, battleAProvider);
            Check(yyzExtTargets.Primary == extEnemy1.mData && Mathf.Abs(yyzExtTargets.PrimaryDistance - 4f) < 0.05f &&
                  yyzExtTargets.ExternalTargetCount == 4,
                "传入外部接口时，一阳指起手选目标必须忽略场景中更近的局外敌人而锁定外部范围内的 ExtEnemy1");
            Check(yyzExtEmitter.TryCastSkill(yyzExtTargets), "使用外部目标提供接口释放一阳指");
            yield return WaitUntilReady(() =>
                extEnemy1.GetAttributeFloat("chp") < 9999f &&
                extEnemy2.GetAttributeFloat("chp") < 9999f,
                "外部目标接口下，一阳指命中 ExtEnemy1 后必须在外部范围内弹射命中 ExtEnemy2");
            Check(Mathf.Abs(bystanderEnemyNearCaster.GetAttributeFloat("chp") - 10000f) < 0.05f &&
                  Mathf.Abs(bystanderEnemyNearHit.GetAttributeFloat("chp") - 10000f) < 0.05f,
                "局外更近敌人不得被一阳指碰撞拦截或弹射选中");

            // 2) Same-faction heal & All-entities count with battleAProvider:
            // supportOtherAllies (SceneAlliesExcludeSelf) MUST heal ONLY extAlly (+35 -> 155) and ignore bystanderInjuredAlly (stays 10)!
            supportOtherAlliesEmitter.ExternalTargetProvider = battleAProvider;
            Check(supportOtherAlliesEmitter.TryCastSkill(extCaster.mData, (Entity)null), "使用 ExternalTargetProvider 施放同阵营支援");
            yield return WaitUntilReady(() => Mathf.Abs(extAlly.GetAttributeFloat("chp") - 155f) < 0.05f,
                "外部目标接口下，本方其他友方技能应仅治疗外部范围内的 ExtAlly");
            Check(Mathf.Abs(bystanderInjuredAlly.GetAttributeFloat("chp") - 10f) < 0.05f,
                "外部目标接口下，局外残血友方不得被选中");
            supportOtherAlliesEmitter.ExternalTargetProvider = null;

            // countAllEntities (SceneAllEntities) with battleAProvider: counts ONLY the 4 units in battleAProvider (+40 HP), NOT all 7+ scene actors!
            extCaster.mData.SetAttributeValue("chp", 100f);
            Check(countAllEmitter.TryCastSkillFromProvider(extCaster.mData, battleAProvider), "使用外部目标接口施放全部实体统计技能");
            yield return WaitUntilReady(() => Mathf.Abs(extCaster.GetAttributeFloat("chp") - 140f) < 0.05f,
                $"外部目标接口下，全部目标统计应只统计接口内的 4 人 (+40 -> 140，实际 {extCaster.GetAttributeFloat("chp")})");

            // 3) Fallback check: when NO external provider is passed (null), casting from extCaster falls back to scene and picks bystanderEnemyNearCaster (1.5m)!
            var fallbackSceneTargets = SkillCastTargets.ResolveFromProvider(yiyangzhi, extCaster.mData, null);
            Check(!fallbackSceneTargets.HasExternalTargets && fallbackSceneTargets.Primary == bystanderEnemyNearCaster.mData,
                "未传入外部目标接口时，必须自动回退使用当前场景选出最近的 1.5 米敌人");

            // 4) Passive & HitReaction & Buff inheriting external targets:
            ulong extPassiveSlot = PassiveSkillRunner.Equip(extCaster.mData.RuntimeId, passiveGradedGraph, 1);
            PassiveSkillRunner.SetExternalTargets(extCaster.mData.RuntimeId, battleAProvider);
            try
            {
                extEnemy1.mData.SetAttributeValue("chp", 10000f);
                extEnemy2.mData.SetAttributeValue("chp", 10000f);
                bystanderEnemyNearHit.mData.SetAttributeValue("chp", 10000f);
                CombatPassiveEventBus.NotifyCustomEvent(extCaster.mData, "graded-passive-event", 0f, extEnemy1.mData, false);
                yield return WaitUntilReady(() => Mathf.Abs(extEnemy2.GetAttributeFloat("chp") - 9960f) < 0.1f,
                    "绑定外部目标接口的被动技能应命中外部范围内的 ExtEnemy2 (-40)");
                Check(Mathf.Abs(bystanderEnemyNearHit.GetAttributeFloat("chp") - 10000f) < 0.05f,
                    "绑定外部目标接口的被动技能必须忽略局外 1 米处的敌人");
            }
            finally
            {
                PassiveSkillRunner.ClearEquipped(extCaster.mData.RuntimeId);
            }

            extEnemy2.mData.SetAttributeValue("chp", 10000f);
            bystanderEnemyNearHit.mData.SetAttributeValue("chp", 10000f);
            var extHitCtx = new HitReactionContext
            {
                VictimRuntimeId = extCaster.mData.RuntimeId,
                AttackerRuntimeId = extEnemy1.mData.RuntimeId,
                ExternalTargets = battleAProvider,
                HitDirection = -extCaster.transform.forward,
                HitPoint = extCaster.transform.position,
                DamageAmount = 5f,
                CombatEventSeed = 77,
                HitSegment = 1,
                SourceCastVersion = 88
            };
            Check(HitReactionRunner.TryStart(reactionGradedGraph, extHitCtx, out ulong extReactionRun) && extReactionRun != 0,
                "启动带外部目标接口的受击图");
            yield return WaitUntilReady(() => Mathf.Abs(extEnemy2.GetAttributeFloat("chp") - 9965f) < 0.1f,
                "带外部目标接口的受击图应反击外部范围内的 ExtEnemy2 (-35)");
            Check(Mathf.Abs(bystanderEnemyNearHit.GetAttributeFloat("chp") - 10000f) < 0.05f,
                "带外部目标接口的受击图必须忽略局外 1 米处的敌人");
            HitReactionRunner.Cancel(extCaster.mData.RuntimeId, extReactionRun);

            Object.DestroyImmediate(yyzExtEmitter.gameObject);
            Object.DestroyImmediate(yyzEmitter1.gameObject);
            Object.DestroyImmediate(yyzEmitter2.gameObject);
            Object.DestroyImmediate(castDistEmitter.gameObject);
            Object.DestroyImmediate(gradedSplashEmitter.gameObject);
            Object.DestroyImmediate(unlimitedCountEmitter.gameObject);

            Object.DestroyImmediate(healIncludeSelfEmitter.gameObject);
            Object.DestroyImmediate(supportOtherAlliesEmitter.gameObject);
            Object.DestroyImmediate(countAllEmitter.gameObject);
            Object.DestroyImmediate(projectileAllyEmitter.gameObject);
            Object.DestroyImmediate(gatedEmitter.gameObject);
            Object.DestroyImmediate(ungatedEmitter.gameObject);
            Object.DestroyImmediate(selectEmitter.gameObject);
            Object.DestroyImmediate(singleSelectEmitter.gameObject);
            Object.DestroyImmediate(countEmitter.gameObject);
            GameManager.DeleteAllEntityInstance();
            yield return null;
            yield return null;
            }
            finally
            {
                GameManager.OverTimeEffectData.OverTimeEffectInterval = originalInterval;
            }
        }
    }
}
