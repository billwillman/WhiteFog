using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using SoftKitty.MasterCombatCore;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace SoftKitty.Tests
{
    [InitializeOnLoad]
    public static class AreaPointSamplingRegression
    {
        private const string Key = "SoftKitty.Tests.AreaPointSampling.";
        private const string TestPeriodicBuffUid = "test.area-sample.periodic";
        private const string TestStackBuffUid = "test.area-sample.stacks";
        private static readonly BindingFlags AllFlags = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        private static string Folder => SessionState.GetString(Key + "folder", "");
        private static readonly Stack<IEnumerator> routines = new();
        private static int assertions;
        private static int lastFrame;
        private static double deadline;
        private static string failure;
        private static Scene battle;
        private static string templateUid;

        static AreaPointSamplingRegression() => EditorApplication.playModeStateChanged += OnPlayModeChanged;

        public static void RunFromCommandLine()
        {
            if (!Application.isBatchMode)
                throw new InvalidOperationException("Batch mode required.");

            string project = Path.GetDirectoryName(Path.GetFullPath(Application.dataPath));
            string tempRoot = Path.GetFullPath(Path.GetTempPath());
            if (project == null || !project.StartsWith(tempRoot, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("必须在 $env:TEMP 隔离镜像工程中运行 AreaPointSamplingRegression。");

            assertions = 0;
            failure = null;
            try
            {
                string folder = "__AreaPointSampleTest" + Guid.NewGuid().ToString("N");
                AssetDatabase.CreateFolder("Assets/Resources", folder);
                SessionState.SetString(Key + "folder", "Assets/Resources/" + folder);

                RunEditorChecks();
                RunGeometryAndDeterminismChecks();
                PrepareRuntimeFixtures();

                var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                Check(EditorSceneManager.SaveScene(scene, Folder + "/AreaPointSampleBattle.unity"), "保存区域采样测试场景");
                EditorSceneManager.playModeStartScene = AssetDatabase.LoadAssetAtPath<SceneAsset>(Folder + "/AreaPointSampleBattle.unity");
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
                string err = SessionState.GetString(Key + "result", "");
                if (string.IsNullOrEmpty(err) && SkillWorkbench.IsPlayModeLocked)
                    err = "退出 Play 回到编辑态后 IsPlayModeLocked 应立即恢复为 false";
                Finish(err);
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
                if (EditorApplication.timeSinceStartup > deadline) throw new TimeoutException("AreaPointSamplingRegression 超时");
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
            EditorSceneManager.playModeStartScene = null;
            try
            {
                var db = GameManager.OverTimeEffectData;
                if (db)
                {
                    db.overTimeEffects.RemoveAll(e => e != null && (e.uid == TestPeriodicBuffUid || e.uid == TestStackBuffUid));
                    db.GenerateUniqueHash();
                    EditorUtility.SetDirty(db);
                }
                if (!string.IsNullOrEmpty(Folder) && AssetDatabase.IsValidFolder(Folder))
                    AssetDatabase.DeleteAsset(Folder);
                AssetDatabase.SaveAssets();
            }
            catch (Exception cleanupEx)
            {
                if (string.IsNullOrEmpty(error)) error = cleanupEx.ToString();
            }

            SessionState.EraseBool(Key + "active");
            SessionState.EraseString(Key + "folder");
            SessionState.EraseString(Key + "result");
            SessionState.EraseInt(Key + "assertions");

            if (string.IsNullOrEmpty(error))
                Debug.Log($"AreaPointSamplingRegression PASS assertions={count} legacyCoroutines=0");
            else
                Debug.LogError("AreaPointSamplingRegression FAIL " + error);

            EditorApplication.Exit(string.IsNullOrEmpty(error) ? 0 : 1);
        }

        private static void Check(bool ok, string message)
        {
            if (!ok) throw new InvalidOperationException(message);
            assertions++;
        }

        private static T NewGraph<T>(string name) where T : GraphObject
        {
            var obj = ScriptableObject.CreateInstance<T>();
            obj.name = name;
            obj.RootSet = SkillWorkbench.CreateSkillRoot(0, false);
            return obj;
        }

        private static T SaveAsset<T>(T asset, string fileName) where T : Object
        {
            AssetDatabase.CreateAsset(asset, Folder + "/" + fileName + ".asset");
            return asset;
        }

        private static Action AddGraphAction(GraphObject graph, string key, NodeBase after = null)
        {
            var action = SkillWorkbench.AddConfiguredAction(graph.RootSet, key, 0, 0f, after, isHitReaction: graph is HitReactionGraph);
            if (graph is PassiveSkillGraph passive) SkillWorkbench.ConfigurePassiveAction(passive, action);
            return action;
        }

        private static VariableClass BoundValue(GraphObject graph, CustomNode node, int port) =>
            graph.RootSet.Variables.Single(v => node.inputPort[port].uid.Contains(v.Uid + "#0"));

        private static void EnsureTestBuffDefinitions()
        {
            var db = GameManager.OverTimeEffectData;
            Check(db != null, "缺少 OverTimeEffectObject 数据库");
            db.overTimeEffects.RemoveAll(e => e != null && (e.uid == TestPeriodicBuffUid || e.uid == TestStackBuffUid));
            db.overTimeEffects.Add(new OverTimeEffect
            {
                uid = TestPeriodicBuffUid,
                name = "区域采样周期测试状态",
                layered = true,
                maxLayer = 10,
                duration = 30
            });
            db.overTimeEffects.Add(new OverTimeEffect
            {
                uid = TestStackBuffUid,
                name = "区域采样层数测试状态",
                layered = true,
                maxLayer = 10,
                duration = 30
            });
            db.GetId(TestPeriodicBuffUid);
            db.GetId(TestStackBuffUid);
            db.GenerateUniqueHash();
            EditorUtility.SetDirty(db);
        }

        // =========================================================================
        // 1. Editor, All-4-Timeline Convergence, Save/Reload & GraphOptimize Checks
        // =========================================================================
        private static void RunEditorChecks()
        {
            EnsureTestBuffDefinitions();

            Check(GraphEditorText.Localize("SampleAreaPoints") == "区域采样取点", "SampleAreaPoints 中文名应为 区域采样取点");
            Check(PassiveSkillGraph.IsAllowedActionClass("SampleAreaPoints"), "被动白名单应允许 SampleAreaPoints");

            var active = SaveAsset(NewGraph<OriginalSkillGraph>("EditorActiveSample"), "EditorActiveSample");
            var passive = SaveAsset(NewGraph<PassiveSkillGraph>("EditorPassiveSample"), "EditorPassiveSample");
            var reaction = SaveAsset(NewGraph<HitReactionGraph>("EditorReactionSample"), "EditorReactionSample");
            var buffGraph = SaveAsset(NewGraph<GraphObject>("EditorBuffSample"), "EditorBuffSample");
            GameManager.OverTimeEffectData.overTimeEffects.Single(e => e.uid == TestPeriodicBuffUid).DesignGraph = buffGraph;
            var formulaOnly = SaveAsset(NewGraph<SkillFormula>("EditorFormulaOnly"), "EditorFormulaOnly");

            foreach (var g in new GraphObject[] { active, passive, reaction, buffGraph })
            {
                MasterGraphWindow.OpenWindow(g);
                Check(g.ActionClassNames.Contains("SampleAreaPoints"), g.name + " 节点图应包含 SampleAreaPoints");
                MasterGraphWindow.CloseIfEditing(g);
            }
            MasterGraphWindow.OpenWindow(formulaOnly);
            Check(!formulaOnly.ActionClassNames.Contains("SampleAreaPoints") && formulaOnly.ActionClassNames.Count == 0,
                "纯数值公式图不应暴露 SampleAreaPoints");
            MasterGraphWindow.CloseIfEditing(formulaOnly);

            // Default port bindings & auto-default sampledPointUsage on all 5 downstream consumer types.
            var sampler = AddGraphAction(active, "SampleAreaPoints");
            Check(SkillWorkbench.IsHitSource(sampler, active) && SkillWorkbench.HitEventName(sampler) == "每个采样位置",
                "SampleAreaPoints 应识别为事件源且事件名为 每个采样位置");
            Check(Mathf.Approximately(BoundValue(active, sampler, 3).Constant, 4f), "新建 SampleAreaPoints 默认采样数量应为 4");

            var warnChild = AddGraphAction(active, "AreaWarning", sampler);
            var visualChild = SkillWorkbench.AddConfiguredAction(active.RootSet, "OriginalSkillVisual", 6, 0f, sampler);
            var soundChild = AddGraphAction(active, "PlaySound", sampler);
            var projChild = AddGraphAction(active, "Projectile", sampler);
            var selChild = AddGraphAction(active, "SelectTarget", sampler);
            var cntChild = AddGraphAction(active, "CountTargets", sampler);
            var secSamplerChild = AddGraphAction(active, "SampleAreaPoints", sampler);
            var orphanWarn = AddGraphAction(active, "AreaWarning");

            Check(warnChild.sampledPointUsage == SampledPointUsageMode.AtSampledPoint, "下游 AreaWarning 默认应绑定 AtSampledPoint");
            Check(visualChild.sampledPointUsage == SampledPointUsageMode.AtSampledPoint, "下游 OriginalSkillVisual 默认应绑定 AtSampledPoint");
            Check(soundChild.sampledPointUsage == SampledPointUsageMode.AtSampledPoint && soundChild.BoolValues.FirstOrDefault(),
                "下游 PlaySound 默认应开启 3D 音效并绑定 AtSampledPoint");
            Check(projChild.sampledPointUsage == SampledPointUsageMode.DropFromAboveSampledPoint && projChild.triggerOnPointArrival,
                "下游 Projectile 默认应绑定天降落点且开启抵达触发下游");
            Check(selChild.selectionRules?.centerReference == SkillTargetSelection.CenterReference.SampledPoint &&
                  selChild.selectionRules.centerMaxDistance > 0f,
                "下游 SelectTarget 默认应以采样落点为圆心并开启半径");
            Check(cntChild.selectionRules?.centerReference == SkillTargetSelection.CenterReference.SampledPoint,
                "下游 CountTargets 默认应以采样落点为圆心");
            Check(secSamplerChild.areaPointSample?.centerMode == AreaPointSampleSettings.CenterMode.UpstreamPoint,
                "下游二次散射 SampleAreaPoints 默认应设为 UpstreamPoint");
            Check(orphanWarn.sampledPointUsage == SampledPointUsageMode.None, "非采样下游的 AreaWarning 应保持 None");

            // Strict downstream ActionNode menu & GraphView port filtering checks
            Check(SkillWorkbench.IsSampledPointOnlyParent(active.RootSet, sampler), "SampleAreaPoints 应识别为纯采样点父节点");
            var branchUnderSampler = SkillWorkbench.AddExecutionBranch(active.RootSet, sampler, 0);
            Check(SkillWorkbench.IsSampledPointOnlyParent(active.RootSet, branchUnderSampler), "SampleAreaPoints 下的条件分支仍应继承纯采样点约束");
            Check(!SkillWorkbench.IsSampledPointOnlyParent(active.RootSet, selChild), "SelectTarget 选出角色后应解除纯采样点约束");
            Check(!SkillWorkbench.IsSampledPointOnlyParent(active.RootSet, projChild), "Projectile 命中事件应解除纯采样点约束");
            Check(!SkillWorkbench.CanContinueProjectile(active.RootSet, sampler), "SampleAreaPoints 不得允许上游单发投射物续飞转向");

            var wbWindow = ScriptableObject.CreateInstance<SkillWorkbench>();
            var graphField = typeof(SkillWorkbench).GetField("graph", AllFlags);
            var addChoicesMethod = typeof(SkillWorkbench).GetMethod("AddActionChoices", AllFlags);
            Check(wbWindow != null && graphField != null && addChoicesMethod != null, "定位 SkillWorkbench.AddActionChoices");
            Check(!SkillWorkbench.IsPlayModeLocked && wbWindow.CanShowNodeMoveButtons,
                "编辑态下应允许显示时间轴节点上下移动按钮");
            try
            {
                List<(string key, int stage)> CollectMenuChoices(GraphObject g, NodeBase parent)
                {
                    graphField.SetValue(wbWindow, g);
                    var menu = new GenericMenu();
                    var picked = new List<(string key, int stage)>();
                    System.Action<string, int> cb = (k, st) => picked.Add((k, st));
                    addChoicesMethod.Invoke(wbWindow, new object[] { menu, cb, SkillWorkbench.CanContinueProjectile(g.RootSet, parent), parent });
                    var itemsField = typeof(GenericMenu).GetField("menuItems", AllFlags) ?? typeof(GenericMenu).GetField("m_MenuItems", AllFlags);
                    var items = itemsField?.GetValue(menu) as IEnumerable;
                    if (items != null)
                    {
                        foreach (var item in items)
                        {
                            var funcField = item.GetType().GetField("func", AllFlags);
                            var fn = funcField?.GetValue(item) as GenericMenu.MenuFunction;
                            fn?.Invoke();
                        }
                    }
                    return picked;
                }

                var activeSamplerMenu = CollectMenuChoices(active, sampler);
                var activeExpected = new HashSet<string> { "AreaWarning", "OriginalSkillVisual", "Projectile", "PlaySound", "SelectTarget", "CountTargets", "SampleAreaPoints" };
                Check(activeSamplerMenu.Count == 7 && activeSamplerMenu.All(x => activeExpected.Contains(x.key)) &&
                      activeSamplerMenu.Where(x => x.key == "OriginalSkillVisual").All(x => x.stage == 6),
                    "主动技能 SampleAreaPoints 下游菜单必须严格收敛为 7 类空间消费动作: " + string.Join(",", activeSamplerMenu.Select(x => x.key + "#" + x.stage)));

                var branchMenu = CollectMenuChoices(active, branchUnderSampler);
                Check(branchMenu.Count == 7 && branchMenu.All(x => activeExpected.Contains(x.key)),
                    "SampleAreaPoints -> 条件分支 下游菜单同样必须收敛为 7 类空间消费动作");

                var afterSelectMenu = CollectMenuChoices(active, selChild);
                Check(afterSelectMenu.Any(x => x.key == "FormulaImpact") && afterSelectMenu.Any(x => x.key == "OverTimeEffect") &&
                      afterSelectMenu.Any(x => x.key == "Flash"),
                    "SampleAreaPoints -> SelectTarget 选出角色后必须正常开放伤害结算、Buff、闪白等角色动作");

                var rMenuSampler = AddGraphAction(reaction, "SampleAreaPoints");
                var reactionSamplerMenu = CollectMenuChoices(reaction, rMenuSampler);
                Check(reactionSamplerMenu.All(x => activeExpected.Contains(x.key)) &&
                      reactionSamplerMenu.Where(x => x.key == "OriginalSkillVisual").All(x => x.stage == 6),
                    "受击图 SampleAreaPoints 下游菜单不得混入受击微移/顿帧或施法/武器骨骼特效");
                active.RootSet.Branchs.Remove(branchUnderSampler);
                sampler.outputPort[0].uid.Remove(branchUnderSampler.Uid + "#1");
                reaction.RootSet.Actions.Remove(rMenuSampler);
                reaction.RootSet.outputPort[0].uid.Remove(rMenuSampler.Uid + "#0");

                var pMenuSampler = AddGraphAction(passive, "SampleAreaPoints");
                var passiveSamplerMenu = CollectMenuChoices(passive, pMenuSampler);
                var passiveExpected = new HashSet<string> { "SelectTarget", "CountTargets", "SampleAreaPoints" };
                Check(passiveSamplerMenu.Count == 3 && passiveSamplerMenu.All(x => passiveExpected.Contains(x.key)),
                    "被动图 SampleAreaPoints 下游菜单必须收敛为 SelectTarget / CountTargets / SampleAreaPoints");
                passive.RootSet.Actions.Remove(pMenuSampler);
                passive.RootSet.outputPort[0].uid.Remove(pMenuSampler.Uid + "#0");
            }
            finally
            {
                Object.DestroyImmediate(wbWindow);
            }

            // GraphView port compatibility check
            var badFlash = AddGraphAction(active, "Flash");
            var badCastVfx = SkillWorkbench.AddConfiguredAction(active.RootSet, "OriginalSkillVisual", 1, 0f);
            Check(SkillWorkbench.CanAcceptSampledPointParent(warnChild) &&
                  SkillWorkbench.CanAcceptSampledPointParent(visualChild) &&
                  SkillWorkbench.CanAcceptSampledPointParent(projChild) &&
                  SkillWorkbench.CanAcceptSampledPointParent(selChild) &&
                  !SkillWorkbench.CanAcceptSampledPointParent(badFlash) &&
                  !SkillWorkbench.CanAcceptSampledPointParent(badCastVfx),
                "节点图端口兼容性判定必须拒绝非空间动作与非轨道挂点特效");

            // Scoped dynamic variables: sample.index / sample.count / sample.distance
            var builtInMethod = typeof(SkillWorkbench).GetMethod("BuiltInDynamicVariables", AllFlags)
                ?? typeof(SkillWorkbench).GetMethods(AllFlags).FirstOrDefault(m =>
                    m.ReturnType == typeof(List<(string uid, string label)>) && m.GetParameters().Length == 2);
            if (builtInMethod != null)
            {
                var downstreamVars = (List<(string uid, string label)>)builtInMethod.Invoke(null, new object[] { active, warnChild });
                var upstreamVars = (List<(string uid, string label)>)builtInMethod.Invoke(null, new object[] { active, orphanWarn });
                Check(downstreamVars.Any(v => v.uid == SkillDynamicVariables.SamplePointIndexKey) &&
                      downstreamVars.Any(v => v.uid == SkillDynamicVariables.SamplePointCountKey) &&
                      downstreamVars.Any(v => v.uid == SkillDynamicVariables.SamplePointDistanceKey),
                    "SampleAreaPoints 下游应暴露 sample.index / sample.count / sample.distance");
                Check(!upstreamVars.Any(v => v.uid == SkillDynamicVariables.SamplePointIndexKey),
                    "非 SampleAreaPoints 下游不应暴露 sample.* 变量");
            }
            Check(SkillWorkbench.TargetCountVariableIssue(active, warnChild, SkillDynamicVariables.SamplePointIndexKey) == null,
                "采样下游使用 sample.index 不应报错");
            Check(SkillWorkbench.TargetCountVariableIssue(active, orphanWarn, SkillDynamicVariables.SamplePointIndexKey) != null,
                "非采样下游使用 sample.index 应给出断连提示");

            // UsesSkillLevel detects skill.level inside SampleAreaPoints.areaPointSample.pointCountFormula
            var levelCountFormula = BuildCountFormula("EditorLevelCountFormula", includeSkillLevel: true, includeStackBuff: false, customVarKey: null);
            sampler.areaPointSample.pointCountFormula = levelCountFormula;
            var usesLevelMethod = typeof(SkillWorkbench).GetMethod("UsesSkillLevel", AllFlags);
            Check(usesLevelMethod != null && (bool)usesLevelMethod.Invoke(null, new object[] { active }),
                "UsesSkillLevel 应识别 SampleAreaPoints.pointCountFormula 中的 skill.level");

            // HitReactionGraph auto-duration accounts for pointInterval * (N - 1)
            var rSampler = AddGraphAction(reaction, "SampleAreaPoints");
            rSampler.WaitTime = 0.2f;
            rSampler.areaPointSample.pointInterval = 0.1f;
            BoundValue(reaction, rSampler, 3).Constant = 5f; // span = 4 * 0.1 = 0.4s => end = 0.2 + 0.4 = 0.6s
            Check(Mathf.Abs(reaction.ComputeAutoDuration() - 0.6f) < 0.001f,
                $"受击图自动时长应计入逐点采样跨度 (期望 0.6s, 实际 {reaction.ComputeAutoDuration():0.###}s)");

            // GraphOptimize signature check: two otherwise identical downstream actions with DIFFERENT samplePointFilterMode
            // ("1,3" vs LastPoint) MUST NOT be merged together on SaveAssets / OptimizeAndCleanSkillGraph!
            var optGraph = SaveAsset(NewGraph<OriginalSkillGraph>("EditorOptimizeFilterKeep"), "EditorOptimizeFilterKeep");
            var optSampler1 = AddGraphAction(optGraph, "SampleAreaPoints");
            var optSampler2 = AddGraphAction(optGraph, "SampleAreaPoints");
            var childSpecific = AddGraphAction(optGraph, "AttributeChange", optSampler1);
            childSpecific.StringValues[0] = "chp";
            childSpecific.samplePointFilterMode = SamplePointFilterMode.SpecificIndices;
            childSpecific.samplePointIndicesSpec = "1,3";
            BoundValue(optGraph, childSpecific, 2).Constant = 7f;

            var childLast = AddGraphAction(optGraph, "AttributeChange", optSampler2);
            childLast.StringValues[0] = "chp";
            childLast.samplePointFilterMode = SamplePointFilterMode.LastPoint;
            BoundValue(optGraph, childLast, 2).Constant = 7f;

            EditorUtility.SetDirty(optGraph);
            EditorUtility.SetDirty(active);
            AssetDatabase.SaveAssets();

            string optPath = AssetDatabase.GetAssetPath(optGraph);
            Resources.UnloadAsset(optGraph);
            var reloadedOpt = AssetDatabase.LoadAssetAtPath<OriginalSkillGraph>(optPath);
            var reloadedAttrChildren = reloadedOpt.RootSet.Actions.Where(a => a.ClassName == "AttributeChange").ToList();
            Check(reloadedAttrChildren.Count == 2 &&
                  reloadedAttrChildren.Any(a => a.samplePointFilterMode == SamplePointFilterMode.SpecificIndices && a.samplePointIndicesSpec == "1,3") &&
                  reloadedAttrChildren.Any(a => a.samplePointFilterMode == SamplePointFilterMode.LastPoint),
                "GraphOptimize 保存时绝不能把不同采样位置筛选的子动作错误合并，且序列化字段须完整持久化");

            // Exporters safely accept SampleAreaPoints without throwing
            var compile = typeof(LocalBattleSkillExport).GetMethod("Compile", AllFlags);
            var packageType = typeof(LocalBattleSkillExport).GetNestedType("Package", AllFlags);
            var package = Activator.CreateInstance(packageType, true);
            compile.Invoke(null, new[] { package, reloadedOpt });
            assertions++;

            // Workbench Inspector 2D Top-Down Distribution Preview sampler verification across all 4 shapes
            foreach (var shape in new[]
            {
                AreaPointSampleSettings.ShapeMode.Circle,
                AreaPointSampleSettings.ShapeMode.Ellipse,
                AreaPointSampleSettings.ShapeMode.Sector,
                AreaPointSampleSettings.ShapeMode.Rectangle
            })
            {
                var previewSettings = new AreaPointSampleSettings
                {
                    shape = shape,
                    outerRadius = 5f,
                    innerRadius = 1.5f,
                    ellipseRadiusX = 3f,
                    ellipseRadiusZ = 5f,
                    innerRatio = 0.3f,
                    sectorAngle = 120f,
                    rectWidth = 4f,
                    rectLength = 6f,
                    yawOffsetDegrees = 30f,
                    localOffset = new Vector3(1f, 0f, 2f),
                    minPointSpacing = 0.8f
                };
                var p1 = SampleAreaPointsAction.PreviewSampleLocalPoints(previewSettings, 6, 20261208u);
                var p2 = SampleAreaPointsAction.PreviewSampleLocalPoints(previewSettings, 6, 20261208u);
                var p3 = SampleAreaPointsAction.PreviewSampleLocalPoints(previewSettings, 6, 99887766u);
                Check(p1.Length == 6 && p2.Length == 6 && p3.Length == 6, "编辑器俯视预演图应按请求数量生成预览点");
                Check(p1.Select(x => x.position).SequenceEqual(p2.Select(x => x.position)), "同预演种子应稳定重绘一致点位");
                Check(!p1.Select(x => x.position).SequenceEqual(p3.Select(x => x.position)), "点击『换一组随机种子』后应切换新随机点位");
            }
        }

        // =========================================================================
        // 2. Geometric Shapes, Anti-Overlap, Stratified Jitter & Seed Determinism
        // =========================================================================
        private static void RunGeometryAndDeterminismChecks()
        {
            Action DummyFilter(SamplePointFilterMode mode, string spec = "") =>
                new Action { samplePointFilterMode = mode, samplePointIndicesSpec = spec };
            Check(SampleAreaPointsAction.MatchesPointFilter(DummyFilter(SamplePointFilterMode.EveryPoint), 2, 5), "EveryPoint 应匹配任意位置");
            Check(SampleAreaPointsAction.MatchesPointFilter(DummyFilter(SamplePointFilterMode.SpecificIndices, "1, 3, 5-6"), 1, 6) &&
                  SampleAreaPointsAction.MatchesPointFilter(DummyFilter(SamplePointFilterMode.SpecificIndices, "1, 3, 5-6"), 3, 6) &&
                  SampleAreaPointsAction.MatchesPointFilter(DummyFilter(SamplePointFilterMode.SpecificIndices, "1, 3, 5-6"), 5, 6) &&
                  SampleAreaPointsAction.MatchesPointFilter(DummyFilter(SamplePointFilterMode.SpecificIndices, "1, 3, 5-6"), 6, 6) &&
                  !SampleAreaPointsAction.MatchesPointFilter(DummyFilter(SamplePointFilterMode.SpecificIndices, "1, 3, 5-6"), 2, 6) &&
                  !SampleAreaPointsAction.MatchesPointFilter(DummyFilter(SamplePointFilterMode.SpecificIndices, "1, 3, 5-6"), 4, 6),
                "SpecificIndices 应支持逗号列表与区间语法");
            Check(!SampleAreaPointsAction.MatchesPointFilter(DummyFilter(SamplePointFilterMode.LastPoint), 3, 4) &&
                  SampleAreaPointsAction.MatchesPointFilter(DummyFilter(SamplePointFilterMode.LastPoint), 4, 4) &&
                  SampleAreaPointsAction.MatchesPointFilter(DummyFilter(SamplePointFilterMode.LastPoint), 7, 7),
                "LastPoint 应仅匹配动态总点数 N 的最后一个位置");

            var generateMethod = typeof(SampleAreaPointsAction).GetMethod("GeneratePoints", AllFlags);
            var anchorType = typeof(SampleAreaPointsAction).GetNestedType("CenterAnchor", AllFlags);
            Check(generateMethod != null && anchorType != null, "定位 SampleAreaPointsAction.GeneratePoints");

            SampledPointContext[] Sample(AreaPointSampleSettings settings, Vector3 origin, Quaternion basis, int count, uint battleSeed)
            {
                CombatRandom.BeginBattle(battleSeed);
                object anchor = Activator.CreateInstance(anchorType);
                anchorType.GetField("scene").SetValue(anchor, SceneManager.GetActiveScene());
                anchorType.GetField("origin").SetValue(anchor, origin);
                anchorType.GetField("basisRotation").SetValue(anchor, basis);
                anchorType.GetField("centerEntityId").SetValue(anchor, 0UL);
                var roll = new CombatRoll().With(battleSeed).With("geoTest");
                return (SampledPointContext[])generateMethod.Invoke(null, new[] { settings, anchor, count, (object)roll });
            }

            Vector3 originPos = new Vector3(10f, 0f, -5f);
            Quaternion rot30 = Quaternion.Euler(0f, 30f, 0f);

            // A. Annulus (inner 2m, outer 5m) + minPointSpacing 1.1m + seed determinism
            var annulus = new AreaPointSampleSettings
            {
                shape = AreaPointSampleSettings.ShapeMode.Circle,
                innerRadius = 2f,
                outerRadius = 5f,
                distribution = AreaPointSampleSettings.DistributionMode.UniformRandom,
                minPointSpacing = 1.1f,
                projectToGround = false
            };
            var ptsA1 = Sample(annulus, originPos, rot30, 12, 20261208u);
            var ptsA2 = Sample(annulus, originPos, rot30, 12, 20261208u);
            var ptsDiff = Sample(annulus, originPos, rot30, 12, 99999991u);
            Check(ptsA1.Length == 12, "圆环应生成 12 个点");
            bool anyDifferent = false;
            for (int i = 0; i < ptsA1.Length; i++)
            {
                Check(ptsA1[i].position == ptsA2[i].position && ptsA1[i].index == i + 1 && ptsA1[i].count == 12,
                    "同战斗随机种子必须产出完全一致的采样坐标");
                if ((ptsA1[i].position - ptsDiff[i].position).sqrMagnitude > 1e-4f) anyDifferent = true;
                float r = Vector2.Distance(new Vector2(ptsA1[i].position.x, ptsA1[i].position.z), new Vector2(originPos.x, originPos.z));
                Check(r >= 2f - 1e-3f && r <= 5f + 1e-3f && Mathf.Abs(r - ptsA1[i].distance) < 1e-3f,
                    $"圆环采样点半径越界: r={r:0.###}");
                for (int j = 0; j < i; j++)
                {
                    float pairDist = Vector3.Distance(ptsA1[i].position, ptsA1[j].position);
                    Check(pairDist >= 1.05f, $"最小间距防重叠未生效: pairDist={pairDist:0.###}");
                }
            }
            Check(anyDifferent, "不同随机种子应生成不同的随机采样点");

            // B. Elliptical Ring (Rx = 6m, Rz = 2.5m, innerRatio = 0.4)
            var ellipse = new AreaPointSampleSettings
            {
                shape = AreaPointSampleSettings.ShapeMode.Ellipse,
                ellipseRadiusX = 6f,
                ellipseRadiusZ = 2.5f,
                innerRatio = 0.4f,
                projectToGround = false
            };
            foreach (var pt in Sample(ellipse, originPos, rot30, 24, 20261208u))
            {
                Vector3 local = Quaternion.Inverse(rot30) * (pt.position - originPos);
                float normSq = (local.x / 6f) * (local.x / 6f) + (local.z / 2.5f) * (local.z / 2.5f);
                Check(normSq >= 0.16f - 1e-3f && normSq <= 1.0f + 1e-3f, $"椭圆环采样越界: normSq={normSq:0.###}");
            }

            // C. Sector Ring (inner 1.5m, outer 6m, angle 90 deg => [-45, +45])
            var sector = new AreaPointSampleSettings
            {
                shape = AreaPointSampleSettings.ShapeMode.Sector,
                innerRadius = 1.5f,
                outerRadius = 6f,
                sectorAngle = 90f,
                projectToGround = false
            };
            Vector3 fwd = rot30 * Vector3.forward;
            foreach (var pt in Sample(sector, originPos, rot30, 24, 20261208u))
            {
                Vector3 delta = pt.position - originPos;
                delta.y = 0f;
                float r = delta.magnitude;
                float ang = Vector3.Angle(fwd, delta);
                Check(r >= 1.5f - 1e-3f && r <= 6f + 1e-3f && ang <= 45f + 0.05f,
                    $"扇环采样越界: r={r:0.###}, angle={ang:0.###}");
            }

            // D. Rectangle (width 4m, length 8m)
            var rect = new AreaPointSampleSettings
            {
                shape = AreaPointSampleSettings.ShapeMode.Rectangle,
                rectWidth = 4f,
                rectLength = 8f,
                projectToGround = false
            };
            foreach (var pt in Sample(rect, originPos, rot30, 24, 20261208u))
            {
                Vector3 local = Quaternion.Inverse(rot30) * (pt.position - originPos);
                Check(Mathf.Abs(local.x) <= 2f + 1e-3f && Mathf.Abs(local.z) <= 4f + 1e-3f,
                    $"矩形采样越界: local=({local.x:0.###}, {local.z:0.###})");
            }

            // E. EvenStratifiedJitter (jitter = 0 => exact 90-degree cardinal directions at radius 4m)
            var ring4 = new AreaPointSampleSettings
            {
                shape = AreaPointSampleSettings.ShapeMode.Circle,
                innerRadius = 4f,
                outerRadius = 4f,
                distribution = AreaPointSampleSettings.DistributionMode.EvenStratifiedJitter,
                jitterRatio = 0f,
                projectToGround = false
            };
            var ringPts = Sample(ring4, Vector3.zero, Quaternion.identity, 4, 20261208u);
            Check(ringPts.Length == 4, "等分圆环应生成 4 个点");
            for (int i = 0; i < 4; i++)
            {
                float expectedAngle = (i + 0.5f) / 4f * Mathf.PI * 2f;
                Vector3 expected = new Vector3(4f * Mathf.Sin(expectedAngle), 0f, 4f * Mathf.Cos(expectedAngle));
                Check(Vector3.Distance(ringPts[i].position, expected) < 1e-3f,
                    $"零抖动等分点 {i + 1} 坐标不符: actual={ringPts[i].position}, expected={expected}");
            }
        }

        // =========================================================================
        // 3. Build Runtime Fixtures (Formula, Active, Consumers, Timed, Passive, Buff, HitReaction)
        // =========================================================================
        private static SkillFormula BuildCountFormula(string name, bool includeSkillLevel, bool includeStackBuff, string customVarKey)
        {
            var formula = SaveAsset(NewGraph<SkillFormula>(name), name);
            var root = formula.RootSet;

            // Output = baseConstOrDyn + (skill.level - 1) + Target Buff(TestStackBuffUid) layers
            NodeBase acc;
            if (!string.IsNullOrEmpty(customVarKey))
            {
                var dyn = new VariableClass(root) { Type = VariableType.DynamicVariable, VariableUid = customVarKey, Constant = 2f };
                root.Variables.Add(dyn);
                acc = dyn;
            }
            else
            {
                var c = new VariableClass(root) { Type = VariableType.Constant, Constant = 2f };
                root.Variables.Add(c);
                acc = c;
            }

            NodeBase AddNodes(NodeBase left, NodeBase right, MathType fn = MathType.Add)
            {
                var math = new MathClass(root) { Type = fn };
                root.Maths.Add(math);
                left.outputPort[0].uid.Add(math.Uid + "#0");
                math.inputPort[0].uid.Add(left.Uid + "#0");
                right.outputPort[0].uid.Add(math.Uid + "#1");
                math.inputPort[1].uid.Add(right.Uid + "#0");
                return math;
            }

            if (includeSkillLevel)
            {
                var lvl = new VariableClass(root) { Type = VariableType.DynamicVariable, VariableUid = "skill.level", Constant = 1f };
                root.Variables.Add(lvl);
                var one = new VariableClass(root) { Type = VariableType.Constant, Constant = 1f };
                root.Variables.Add(one);
                var lvlMinusOne = AddNodes(lvl, one, MathType.Substract);
                acc = AddNodes(acc, lvlMinusOne, MathType.Add);
            }

            if (includeStackBuff)
            {
                var targetEnt = new EntityClass(root) { Type = EntityType.Target };
                root.Entities.Add(targetEnt);
                var buffVar = new VariableClass(root)
                {
                    Type = VariableType.BuffState,
                    buffScope = BuffValueScope.ByUid,
                    buffMetric = BuffValueMetric.TotalLayers,
                    buffKey = TestStackBuffUid
                };
                while (buffVar.inputPort.Count == 0)
                    buffVar.inputPort.Add(new PortSetting("Entity", "Entity", new[] { "EntityIn" }, false));
                root.Variables.Add(buffVar);
                targetEnt.outputPort[0].uid.Add(buffVar.Uid + "#0");
                buffVar.inputPort[0].uid.Add(targetEnt.Uid + "#0");
                acc = AddNodes(acc, buffVar, MathType.Add);
            }

            formula.outputUid = acc.Uid;
            formula.Invalidate();
            EditorUtility.SetDirty(formula);
            return formula;
        }

        private static Action AddFlatHpChange(GraphObject graph, NodeBase parent, EntityType role, float delta,
            SamplePointFilterMode filter = SamplePointFilterMode.EveryPoint, string filterSpec = "1")
        {
            var act = AddGraphAction(graph, "AttributeChange", parent);
            act.StringValues[0] = "chp";
            act.IntValues[0] = delta >= 0f ? (int)AttributeChangeAction.operations.Add : (int)AttributeChangeAction.operations.Substract;
            act.samplePointFilterMode = filter;
            act.samplePointIndicesSpec = filterSpec;
            SkillWorkbench.BindEntityRole(graph.RootSet, act, 1, role);
            BoundValue(graph, act, 2).Constant = Mathf.Abs(delta);
            return act;
        }

        private static Action AddDynamicVarHpAdd(GraphObject graph, NodeBase parent, EntityType role, string varKey, float multiplier,
            SamplePointFilterMode filter = SamplePointFilterMode.EveryPoint, string filterSpec = "1")
        {
            var act = AddGraphAction(graph, "AttributeChange", parent);
            act.StringValues[0] = "chp";
            act.IntValues[0] = (int)AttributeChangeAction.operations.Add;
            act.samplePointFilterMode = filter;
            act.samplePointIndicesSpec = filterSpec;
            SkillWorkbench.BindEntityRole(graph.RootSet, act, 1, role);

            var root = graph.RootSet;
            var oldVar = BoundValue(graph, act, 2);
            oldVar.outputPort[0].uid.Remove(act.Uid + "#2");
            act.inputPort[2].uid.Clear();

            var dyn = new VariableClass(root) { Type = VariableType.DynamicVariable, VariableUid = varKey, Constant = 0f };
            root.Variables.Add(dyn);
            var mulConst = new VariableClass(root) { Type = VariableType.Constant, Constant = multiplier };
            root.Variables.Add(mulConst);
            var mul = new MathClass(root) { Type = MathType.Multiply };
            root.Maths.Add(mul);

            dyn.outputPort[0].uid.Add(mul.Uid + "#0");
            mul.inputPort[0].uid.Add(dyn.Uid + "#0");
            mulConst.outputPort[0].uid.Add(mul.Uid + "#1");
            mul.inputPort[1].uid.Add(mulConst.Uid + "#0");
            mul.outputPort[0].uid.Add(act.Uid + "#2");
            act.inputPort[2].uid.Add(mul.Uid + "#0");
            return act;
        }

        private static void PrepareRuntimeFixtures()
        {
            var skyDropSnap = SaveAsset(ScriptableObject.CreateInstance<SkillProjectileSnap>(), "RuntimeSkyDropProjectile");
            skyDropSnap.settings = new SkillProjectile
            {
                speed = 32f,
                launchDirection = SkillProjectile.LaunchDirection.AimAtActor,
                path = SkillProjectile.FlightPath.LaunchPositionToTargetPosition,
                trajectory = SkillProjectile.TrajectoryType.Straight,
                maxDistance = 20f,
                hitBoxSize = new Vector3(1.2f, 1.2f, 1.2f),
                pierce = false
            };

            // Fixture 1: SkillFormula point count (baseCount + (skill.level - 1) + Target Buff stacks)
            // + Rule multi-target inheritance (all matched targets vs onlyFirstRuleTarget)
            var countFormula = BuildCountFormula("RuntimePointCountFormula", includeSkillLevel: true, includeStackBuff: true, customVarKey: "extraPoints");

            var formulaMultiSkill = SaveAsset(NewGraph<OriginalSkillGraph>("RuntimeFormulaMultiTargetSkill"), "RuntimeFormulaMultiTargetSkill");
            formulaMultiSkill.castWithoutTarget = true;
            formulaMultiSkill.dynamicVariables.Add(new SkillDynamicVariableDef { uid = "extraPoints", defaultValue = 2f });
            var fmSampler = AddGraphAction(formulaMultiSkill, "SampleAreaPoints");
            SkillPresentationTargets.SetRuleMode(fmSampler, true);
            fmSampler.selectionRules = new SkillTargetSelection
            {
                sceneEnemies = true,
                maxTargets = 2,
                filters = new List<TargetFilter> { new TargetAlive() },
                priorities = new List<TargetPriority> { new TargetNearest { descending = false } }
            };
            fmSampler.areaPointSample.pointCountFormula = countFormula;
            fmSampler.areaPointSample.onlyFirstRuleTarget = false;
            fmSampler.areaPointSample.outerRadius = 2.5f;
            fmSampler.areaPointSample.projectToGround = false;
            // Subtract 5 HP from each center target (SelectedTarget) per sampled point around it
            AddFlatHpChange(formulaMultiSkill, fmSampler, EntityType.SelectedTarget, -5f);

            var formulaFirstOnlySkill = SaveAsset(Object.Instantiate(formulaMultiSkill), "RuntimeFormulaFirstTargetOnlySkill");
            formulaFirstOnlySkill.RootSet.Actions.Single(a => a.ClassName == "SampleAreaPoints").areaPointSample.onlyFirstRuleTarget = true;

            // Fixture 2: Downstream filter modes (EveryPoint +1, SpecificIndices "1,3" +10, LastPoint +100*sample.index + 1000*sample.count)
            var filterSkill = SaveAsset(NewGraph<OriginalSkillGraph>("RuntimeFilterAndSampleVarsSkill"), "RuntimeFilterAndSampleVarsSkill");
            filterSkill.castWithoutTarget = true;
            filterSkill.dynamicVariables.Add(new SkillDynamicVariableDef { uid = "extraPoints", defaultValue = 4f });
            var fltSampler = AddGraphAction(filterSkill, "SampleAreaPoints");
            SkillWorkbench.BindEntityRole(filterSkill.RootSet, fltSampler, 1, EntityType.Dealer);
            fltSampler.areaPointSample.pointCountFormula = countFormula; // count = extraPoints(4) + (skill.level - 1) + 0
            fltSampler.areaPointSample.outerRadius = 3f;
            fltSampler.areaPointSample.projectToGround = false;
            AddFlatHpChange(filterSkill, fltSampler, EntityType.Dealer, +1f, SamplePointFilterMode.EveryPoint);
            AddFlatHpChange(filterSkill, fltSampler, EntityType.Dealer, +10f, SamplePointFilterMode.SpecificIndices, "1,3");
            AddDynamicVarHpAdd(filterSkill, fltSampler, EntityType.Dealer, SkillDynamicVariables.SamplePointIndexKey, 100f, SamplePointFilterMode.LastPoint);
            AddDynamicVarHpAdd(filterSkill, fltSampler, EntityType.Dealer, SkillDynamicVariables.SamplePointCountKey, 1000f, SamplePointFilterMode.LastPoint);

            // Fixture 3: All 5 Consumers + Secondary Scatter (Deterministic 4-point zero-jitter ring at radius 4m around Hero (0,0,0)):
            // Angles (i+0.5)/4 * 360 deg = 45° (+2.828, 0, +2.828), 135° (+2.828, 0, -2.828), 225° (-2.828, 0, -2.828), 315° (-2.828, 0, +2.828)
            var consumersSkill = SaveAsset(NewGraph<OriginalSkillGraph>("RuntimeAllConsumersSkill"), "RuntimeAllConsumersSkill");
            consumersSkill.castWithoutTarget = true;
            var conSampler = AddGraphAction(consumersSkill, "SampleAreaPoints");
            SkillWorkbench.BindEntityRole(consumersSkill.RootSet, conSampler, 1, EntityType.Dealer);
            BoundValue(consumersSkill, conSampler, 3).Constant = 4f;
            conSampler.areaPointSample.shape = AreaPointSampleSettings.ShapeMode.Circle;
            conSampler.areaPointSample.innerRadius = 4f;
            conSampler.areaPointSample.outerRadius = 4f;
            conSampler.areaPointSample.distribution = AreaPointSampleSettings.DistributionMode.EvenStratifiedJitter;
            conSampler.areaPointSample.jitterRatio = 0f;
            conSampler.areaPointSample.facingMode = AreaPointSampleSettings.FacingMode.WorldForward;
            conSampler.areaPointSample.projectToGround = false;

            // Consumer 1 (Point 1 only -> NE (2.828, 0, 2.828)): AreaWarning
            var cWarn = AddGraphAction(consumersSkill, "AreaWarning", conSampler);
            cWarn.samplePointFilterMode = SamplePointFilterMode.SpecificIndices;
            cWarn.samplePointIndicesSpec = "1";
            AreaWarningAction.EnsureDefaults(cWarn);

            // Consumer 2 (Point 2 only -> SE (2.828, 0, -2.828)): OriginalSkillVisual delayed hitbox (delay 0.03s, box 2.4m) -> -25 HP
            var cVisual = SkillWorkbench.AddConfiguredAction(consumersSkill.RootSet, "OriginalSkillVisual", 6, 0f, conSampler);
            cVisual.samplePointFilterMode = SamplePointFilterMode.SpecificIndices;
            cVisual.samplePointIndicesSpec = "2";
            cVisual.sampledPointUsage = SampledPointUsageMode.AtSampledPoint;
            cVisual.visualEffect = new OriginalSkillGraph.EffectCue
            {
                followBone = false,
                triggerHit = true,
                hitDelay = 0.03f,
                hitBoxSize = new Vector3(2.4f, 3f, 2.4f)
            };
            AddFlatHpChange(consumersSkill, cVisual, EntityType.Target, -25f);

            // Consumer 3 (Point 3 only -> SW (-2.828, 0, -2.828)): PlaySound 3D at sampled point
            var cSound = AddGraphAction(consumersSkill, "PlaySound", conSampler);
            cSound.samplePointFilterMode = SamplePointFilterMode.SpecificIndices;
            cSound.samplePointIndicesSpec = "3";

            // Consumer 4 (LastPoint = Point 4 -> NW (-2.828, 0, +2.828)): Sky-drop Projectile onto EMPTY ground -> triggerOnPointArrival
            // -> SelectTarget(SampledPoint, radius 2.2m) -> -40 HP to nearby enemy standing 1.1m away from ground impact point!
            var cProj = AddGraphAction(consumersSkill, "Projectile", conSampler);
            cProj.samplePointFilterMode = SamplePointFilterMode.LastPoint;
            cProj.projectileSnap = skyDropSnap;
            cProj.sampledPointUsage = SampledPointUsageMode.DropFromAboveSampledPoint;
            cProj.sampledPointSpawnOffset = new Vector3(0f, 6f, 0f);
            cProj.triggerOnPointArrival = true;
            var cImpactSelect = AddGraphAction(consumersSkill, "SelectTarget", cProj);
            cImpactSelect.selectionRules = new SkillTargetSelection
            {
                sceneEnemies = true,
                maxTargets = 4,
                centerReference = SkillTargetSelection.CenterReference.SampledPoint,
                centerMaxDistance = 2.2f,
                filters = new List<TargetFilter> { new TargetAlive() },
                priorities = new List<TargetPriority> { new TargetNearest { descending = false } }
            };
            AddFlatHpChange(consumersSkill, cImpactSelect, EntityType.SelectedTarget, -40f);

            // Secondary Scatter (Point 1 -> Secondary SampleAreaPoints with CenterMode.UpstreamPoint, 3 sub-points -> Hero +2 HP each = +6 HP)
            var subSampler = AddGraphAction(consumersSkill, "SampleAreaPoints", conSampler);
            subSampler.samplePointFilterMode = SamplePointFilterMode.SpecificIndices;
            subSampler.samplePointIndicesSpec = "1";
            BoundValue(consumersSkill, subSampler, 3).Constant = 3f;
            subSampler.areaPointSample.centerMode = AreaPointSampleSettings.CenterMode.UpstreamPoint;
            subSampler.areaPointSample.outerRadius = 1.2f;
            subSampler.areaPointSample.projectToGround = false;
            AddFlatHpChange(consumersSkill, subSampler, EntityType.Dealer, +2f);

            // Fixture 4: Timed sequential pointInterval (5 points, 0.06s apart, cancelRemainingOnInterrupt = true)
            var timedSkill = SaveAsset(NewGraph<OriginalSkillGraph>("RuntimeTimedInterruptSkill"), "RuntimeTimedInterruptSkill");
            timedSkill.castWithoutTarget = true;
            var tSampler = AddGraphAction(timedSkill, "SampleAreaPoints");
            SkillWorkbench.BindEntityRole(timedSkill.RootSet, tSampler, 1, EntityType.Dealer);
            BoundValue(timedSkill, tSampler, 3).Constant = 5f;
            tSampler.areaPointSample.pointInterval = 0.06f;
            tSampler.areaPointSample.cancelRemainingOnInterrupt = true;
            tSampler.areaPointSample.projectToGround = false;
            AddFlatHpChange(timedSkill, tSampler, EntityType.Dealer, +10f);

            // Fixture 5: PassiveSkillGraph with SampleAreaPoints (count = 3, zero-jitter ring r = 3m around Hero -> SelectTarget(SampledPoint, 1.5m) -> -15 HP)
            var passiveSample = SaveAsset(NewGraph<PassiveSkillGraph>("RuntimePassiveAreaSample"), "RuntimePassiveAreaSample");
            passiveSample.entry.eventType = PassiveTriggerEvent.OnCustomEvent;
            passiveSample.entry.customEventUid = "area-sample-passive";
            var pSampler = AddGraphAction(passiveSample, "SampleAreaPoints");
            BoundValue(passiveSample, pSampler, 3).Constant = 4f;
            pSampler.areaPointSample.innerRadius = 4f;
            pSampler.areaPointSample.outerRadius = 4f;
            pSampler.areaPointSample.distribution = AreaPointSampleSettings.DistributionMode.EvenStratifiedJitter;
            pSampler.areaPointSample.jitterRatio = 0f;
            pSampler.areaPointSample.facingMode = AreaPointSampleSettings.FacingMode.WorldForward;
            pSampler.areaPointSample.projectToGround = false;
            var pSel = AddGraphAction(passiveSample, "SelectTarget", pSampler);
            pSel.selectionRules = new SkillTargetSelection
            {
                sceneEnemies = true,
                maxTargets = 2,
                centerReference = SkillTargetSelection.CenterReference.SampledPoint,
                centerMaxDistance = 1.6f,
                filters = new List<TargetFilter> { new TargetAlive() },
                priorities = new List<TargetPriority> { new TargetNearest { descending = false } }
            };
            AddFlatHpChange(passiveSample, pSel, EntityType.SelectedTarget, -15f);

            // Fixture 6: Buff Periodic DesignGraph with SampleAreaPoints (count = 3, LastPoint adds +10*sample.count = +30, EveryPoint adds +5 = +15 => +45 HP)
            var buffSample = SaveAsset(NewGraph<GraphObject>("RuntimeBuffAreaSample"), "RuntimeBuffAreaSample");
            GameManager.OverTimeEffectData.overTimeEffects.Single(e => e.uid == TestPeriodicBuffUid).DesignGraph = buffSample;
            var bSampler = AddGraphAction(buffSample, "SampleAreaPoints");
            SkillWorkbench.BindEntityRole(buffSample.RootSet, bSampler, 1, EntityType.Target);
            BoundValue(buffSample, bSampler, 3).Constant = 3f;
            bSampler.areaPointSample.outerRadius = 2.5f;
            bSampler.areaPointSample.projectToGround = false;
            AddFlatHpChange(buffSample, bSampler, EntityType.Target, +5f, SamplePointFilterMode.EveryPoint);
            AddDynamicVarHpAdd(buffSample, bSampler, EntityType.Target, SkillDynamicVariables.SamplePointCountKey, 10f, SamplePointFilterMode.LastPoint);

            // Fixture 7: HitReactionGraph with SampleAreaPoints (count = 3, pointInterval = 0.03s -> EveryPoint adds +7 HP to victim Dealer => +21 HP)
            var reactionSample = SaveAsset(NewGraph<HitReactionGraph>("RuntimeReactionAreaSample"), "RuntimeReactionAreaSample");
            reactionSample.entry.minTriggerInterval = 0f;
            reactionSample.entry.overrideDuration = true;
            reactionSample.entry.manualDuration = 0.25f;
            var rSampler = AddGraphAction(reactionSample, "SampleAreaPoints");
            BoundValue(reactionSample, rSampler, 3).Constant = 3f;
            rSampler.areaPointSample.pointInterval = 0.03f;
            rSampler.areaPointSample.outerRadius = 2.5f;
            rSampler.areaPointSample.projectToGround = false;
            AddFlatHpChange(reactionSample, rSampler, EntityType.Dealer, +7f, SamplePointFilterMode.EveryPoint);

            foreach (var dirty in new Object[]
            {
                skyDropSnap, countFormula, formulaMultiSkill, formulaFirstOnlySkill, filterSkill,
                consumersSkill, timedSkill, passiveSample, buffSample, reactionSample, GameManager.OverTimeEffectData
            })
            {
                if (dirty) EditorUtility.SetDirty(dirty);
            }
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
            actor.mData.SetAttributeValue("hp", 20000f);
            actor.mData.SetAttributeValue("chp", 1000f);
            if (actor.mData.GetAttributeData("def") != null) actor.mData.SetAttributeValue("def", 0f);
            Physics.SyncTransforms();
            return actor;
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

        private static IEnumerator WaitUntilReady(Func<bool> predicate, string label, float seconds = 4f)
            => WaitUntilReady(predicate, () => label, seconds);

        private static IEnumerator WaitUntilReady(Func<bool> predicate, Func<string> buildLabel, float seconds = 4f)
        {
            float until = Time.realtimeSinceStartup + seconds;
            while (!predicate())
            {
                if (Time.realtimeSinceStartup >= until) throw new TimeoutException(buildLabel());
                yield return null;
            }
        }

        private static IEnumerator RunPlayModeChecks()
        {
            var playWb = ScriptableObject.CreateInstance<SkillWorkbench>();
            try
            {
                Check(SkillWorkbench.IsPlayModeLocked && !playWb.CanShowNodeMoveButtons,
                    "进入 Play 运行态后必须隐藏节点上下移动按钮");
                var activeGraph = AssetDatabase.LoadAssetAtPath<OriginalSkillGraph>(Folder + "/RuntimeAllConsumersSkill.asset");
                typeof(SkillWorkbench).GetField("graph", AllFlags)?.SetValue(playWb, activeGraph);
                var buildRows = typeof(SkillWorkbench).GetMethod("BuildTimelineDisplay", AllFlags);
                var drawMove = typeof(SkillWorkbench).GetMethod("DrawTimelineMoveButtons", AllFlags);
                var selField = typeof(SkillWorkbench).GetField("selection", AllFlags);
                var rows = (IList)buildRows.Invoke(playWb, new object[] { activeGraph.RootSet });
                Check(rows.Count >= 3, "运行态测试时间轴应有多个节点行");
                foreach (var rowObj in rows)
                {
                    var actUid = (( (Action action, NodeBase start, string branch, int depth) )rowObj.GetType().GetField("data", AllFlags).GetValue(rowObj)).action.Uid;
                    selField.SetValue(playWb, actUid);
                    Check(!playWb.CanShowNodeMoveButtons, "Play 运行态中切换选中任意节点时仍不得出现上下移动按钮");
                    Rect labelRect = new Rect(10f, 10f, 220f, 24f);
                    object[] args = { rowObj, labelRect };
                    drawMove.Invoke(playWb, args);
                    Check(((Rect)args[1]).xMax == labelRect.xMax, "Play 运行态下 DrawTimelineMoveButtons 不得绘制按钮或缩减标签宽度");
                }
            }
            finally
            {
                Object.DestroyImmediate(playWb);
            }
            battle = SceneManager.GetActiveScene();
            GameSkillPaths.SetScheduleModeOverride(SkillScheduleMode.CoroutineFreeScheduler);
            SkillPlayback.ResetDiagnosticCounters();
            float originalBuffInterval = GameManager.OverTimeEffectData.OverTimeEffectInterval;
            GameManager.OverTimeEffectData.OverTimeEffectInterval = 100f;

            try
            {
                SkillPreviewResources.EnsureInitialized();
                yield return WaitUntilReady(() => !SkillPreviewResources.IsLoading, "等待预览资源初始化");

                var seed = GameManager.EntityManagerData.EntityData.EntityList.Select(e => GameManager.GetEntity(e.uid))
                    .First(e => e != null && !GameManager.GetEntityInstance(e.uid) && e.GetAttributeData("chp") != null);
                templateUid = seed.uid;
                seed.MultipleInstances = true;

                // Place Hero at (0,0,0), Enemy SE near Point 2 (2.828, 0, -2.828), Enemy NW offset 1.1m from Point 4 (-2.828, 0, +2.828)
                float c = 4f * Mathf.Sin(Mathf.PI * 0.25f); // 2.828427f
                var hero = SpawnActor("friendly", Vector3.zero, "Hero");
                var enemySE = SpawnActor("hostile", new Vector3(c, 0f, -c), "EnemySE");
                var enemyNWOffset = SpawnActor("hostile", new Vector3(-c - 1.1f, 0f, c), "EnemyNWOffset"); // 1.1m away from empty ground (-c, 0, c)!
                yield return null;

                T Load<T>(string name) where T : Object => AssetDatabase.LoadAssetAtPath<T>(Folder + "/" + name + ".asset");

                // =====================================================================
                // Test A: SkillFormula Point Count (skill.level + Target Buff stacks + dynamic parameter)
                //         & Rule Multi-Target Inheritance (all targets vs onlyFirstRuleTarget)
                // =====================================================================
                var formulaMultiEmitter = CreateEmitter(Load<OriginalSkillGraph>("RuntimeFormulaMultiTargetSkill"));
                var formulaFirstEmitter = CreateEmitter(Load<OriginalSkillGraph>("RuntimeFormulaFirstTargetOnlySkill"));

                // EnemySE is at distance 4.0m (1st nearest); EnemyNWOffset is at distance ~4.78m (2nd nearest).
                // Give EnemyNWOffset 3 stacks of TestStackBuffUid, EnemySE 0 stacks!
                enemyNWOffset.mData.AddOverTimeEffect(TestStackBuffUid, hero.mData);
                enemyNWOffset.mData.AddOverTimeEffect(TestStackBuffUid, hero.mData);
                enemyNWOffset.mData.AddOverTimeEffect(TestStackBuffUid, hero.mData);
                Check(enemyNWOffset.mData.GetOverTimeEffectLayer(TestStackBuffUid) == 3, "EnemyNWOffset 应叠加 3 层测试 Buff");

                // Case A1: skill.level = 1, extraPoints = 2 => EnemySE gets 2+0+0 = 2 pts (-10 HP); EnemyNWOffset gets 2+0+3 = 5 pts (-25 HP)
                enemySE.mData.SetAttributeValue("chp", 500f);
                enemyNWOffset.mData.SetAttributeValue("chp", 500f);
                formulaMultiEmitter.SetDynamicValue("skill.level", 1f);
                formulaMultiEmitter.SetDynamicValue("extraPoints", 2f);
                Check(formulaMultiEmitter.TryCastSkill(hero.mData, null), "释放公式动态点数多目标采样技能 (Lv1)");
                yield return WaitUntilReady(() =>
                    Mathf.Abs(enemySE.GetAttributeFloat("chp") - 490f) < 0.05f &&
                    Mathf.Abs(enemyNWOffset.GetAttributeFloat("chp") - 475f) < 0.05f,
                    $"Lv1 多目标 Buff 动态点数结算不符: SE={enemySE.GetAttributeFloat("chp")} (期望490), NW={enemyNWOffset.GetAttributeFloat("chp")} (期望475)");

                // Case A2: skill.level = 3, extraPoints = 3 => EnemySE gets 3+2+0 = 5 pts (-25 HP); EnemyNWOffset gets 3+2+3 = 8 pts (-40 HP)
                enemySE.mData.SetAttributeValue("chp", 500f);
                enemyNWOffset.mData.SetAttributeValue("chp", 500f);
                formulaMultiEmitter.SetDynamicValue("skill.level", 3f);
                formulaMultiEmitter.SetDynamicValue("extraPoints", 3f);
                Check(formulaMultiEmitter.TryCastSkill(hero.mData, null), "释放公式动态点数多目标采样技能 (Lv3)");
                yield return WaitUntilReady(() =>
                    Mathf.Abs(enemySE.GetAttributeFloat("chp") - 475f) < 0.05f &&
                    Mathf.Abs(enemyNWOffset.GetAttributeFloat("chp") - 460f) < 0.05f,
                    $"Lv3 多目标动态参数+Buff 点数结算不符: SE={enemySE.GetAttributeFloat("chp")} (期望475), NW={enemyNWOffset.GetAttributeFloat("chp")} (期望460)");

                // Case A3: onlyFirstRuleTarget = true => ONLY 1st target (EnemySE) sampled (5 pts => -25 HP), EnemyNWOffset untouched (500 HP)!
                enemySE.mData.SetAttributeValue("chp", 500f);
                enemyNWOffset.mData.SetAttributeValue("chp", 500f);
                formulaFirstEmitter.SetDynamicValue("skill.level", 3f);
                formulaFirstEmitter.SetDynamicValue("extraPoints", 3f);
                Check(formulaFirstEmitter.TryCastSkill(hero.mData, null), "释放仅第 1 个规则目标采样技能");
                yield return WaitUntilReady(() =>
                    Mathf.Abs(enemySE.GetAttributeFloat("chp") - 475f) < 0.05f,
                    "onlyFirstRuleTarget 应围绕排序第 1 的目标采样");
                Check(Mathf.Abs(enemyNWOffset.GetAttributeFloat("chp") - 500f) < 0.05f,
                    "onlyFirstRuleTarget 开启时第 2 个目标不应触发采样");
                enemyNWOffset.mData.RemoveOverTimeEffect(TestStackBuffUid);

                // =====================================================================
                // Test B: Downstream Position Filters (EveryPoint, SpecificIndices "1,3", LastPoint) & sample.* Variables
                // =====================================================================
                var filterEmitter = CreateEmitter(Load<OriginalSkillGraph>("RuntimeFilterAndSampleVarsSkill"));

                // Lv1 => N = 4: EveryPoint(+4) + Specific("1,3" => +20) + LastPoint(100*4 + 1000*4 = +4400) => +4424
                hero.mData.SetAttributeValue("chp", 100f);
                filterEmitter.SetDynamicValue("skill.level", 1f);
                filterEmitter.SetDynamicValue("extraPoints", 4f);
                Check(filterEmitter.TryCastSkill(hero.mData, null), "释放位置筛选技能 (N=4)");
                yield return WaitUntilReady(() => Mathf.Abs(hero.GetAttributeFloat("chp") - 4524f) < 0.05f,
                    $"N=4 筛选与 sample.* 变量结果不符: actual={hero.GetAttributeFloat("chp")} (期望4524)");

                // Lv3 => N = 6: EveryPoint(+6) + Specific("1,3" => +20) + LastPoint(100*6 + 1000*6 = +6600) => +6626
                hero.mData.SetAttributeValue("chp", 100f);
                filterEmitter.SetDynamicValue("skill.level", 3f);
                filterEmitter.SetDynamicValue("extraPoints", 4f);
                Check(filterEmitter.TryCastSkill(hero.mData, null), "释放位置筛选技能 (N=6, 验证 LastPoint 自动跟随 N)");
                yield return WaitUntilReady(() => Mathf.Abs(hero.GetAttributeFloat("chp") - 6726f) < 0.05f,
                    $"N=6 LastPoint 自动适配结果不符: actual={hero.GetAttributeFloat("chp")} (期望6726)");

                // =====================================================================
                // Test C: All 5 Consumers + Sky-Drop Empty-Ground Arrival + Secondary Scatter
                // =====================================================================
                var consumersSkillAsset = Load<OriginalSkillGraph>("RuntimeAllConsumersSkill");
                var consumersEmitter = CreateEmitter(consumersSkillAsset);
                hero.mData.SetAttributeValue("chp", 100f);
                enemySE.mData.SetAttributeValue("chp", 500f);
                enemyNWOffset.mData.SetAttributeValue("chp", 500f);
                Check(consumersEmitter.TryCastSkill(hero.mData, null), "释放五类消费节点与天降空地落点综合技能");
                // Secondary scatter on Point 1 gives Hero +6 HP (106); Point 2 delayed hitbox hits EnemySE for -25 (475);
                // Point 4 sky-drop lands on empty ground (-c, 0, c) and triggers arrival SelectTarget(SampledPoint, 2.2m) hitting EnemyNWOffset (1.1m away) for -40 (460)!
                yield return WaitUntilReady(() =>
                    Mathf.Abs(hero.GetAttributeFloat("chp") - 106f) < 0.05f &&
                    Mathf.Abs(enemySE.GetAttributeFloat("chp") - 475f) < 0.05f &&
                    Mathf.Abs(enemyNWOffset.GetAttributeFloat("chp") - 460f) < 0.05f,
                    () =>
                    {
                        var allActs = consumersSkillAsset.RootSet.Actions;
                        string diag = string.Join(" | ", allActs.Select(sa =>
                            $"{sa.Uid}:{sa.ClassName}(filter={sa.samplePointFilterMode}:{sa.samplePointIndicesSpec},out={sa.outputPort.FirstOrDefault()?.uid.Count ?? -1},in={string.Join(",", sa.inputPort.Select(p => p.uid.FirstOrDefault() ?? "-"))},str0={sa.StringValues.FirstOrDefault()},int0={sa.IntValues.FirstOrDefault()})"));
                        return $"五类消费者与空地天降落点结算不符: Hero={hero.GetAttributeFloat("chp")}(106), SE={enemySE.GetAttributeFloat("chp")}(475), NW={enemyNWOffset.GetAttributeFloat("chp")}(460) [{diag}]";
                    });

                // =====================================================================
                // Test D: Sequential pointInterval via SkillScheduler + Mid-Sequence InterruptCast()
                // =====================================================================
                var timedEmitter = CreateEmitter(Load<OriginalSkillGraph>("RuntimeTimedInterruptSkill"));

                // D1: Interrupt after 2 points emitted -> remaining 3 points cancelled!
                hero.mData.SetAttributeValue("chp", 100f);
                Check(timedEmitter.TryCastSkill(hero.mData, null), "释放逐点间隔采样技能 (测打断)");
                yield return WaitUntilReady(() => hero.GetAttributeFloat("chp") >= 109.9f && hero.GetAttributeFloat("chp") < 115f,
                    () => $"第 1 个采样位置应首先单独触发 (+10): actual={hero.GetAttributeFloat("chp")}");
                yield return WaitUntilReady(() => hero.GetAttributeFloat("chp") >= 119.9f,
                    () => $"等待第 2 个采样位置触发: actual={hero.GetAttributeFloat("chp")}");
                float hpAtInterrupt = hero.GetAttributeFloat("chp");
                hero.mData.InterruptCast();
                float waitEnd = Time.realtimeSinceStartup + 0.22f;
                while (Time.realtimeSinceStartup < waitEnd) yield return null;
                Check(Mathf.Abs(hero.GetAttributeFloat("chp") - hpAtInterrupt) < 0.05f && hpAtInterrupt < 145f,
                    $"施法打断后剩余采样位置应停止触发: interruptedAt={hpAtInterrupt}, final={hero.GetAttributeFloat("chp")}");

                // D2: Full uninterrupted sequence -> all 5 points emit (+50 HP => 150)
                hero.mData.SetAttributeValue("chp", 100f);
                Check(timedEmitter.TryCastSkill(hero.mData, null), "释放逐点间隔采样技能 (完整 5 点)");
                yield return WaitUntilReady(() => Mathf.Abs(hero.GetAttributeFloat("chp") - 150f) < 0.05f,
                    () => $"完整逐点间隔采样应触发全部 5 个点 (+50): actual={hero.GetAttributeFloat("chp")}");

                // =====================================================================
                // Test E: Remaining 3 Timelines in PlayMode (Passive, Buff Periodic, HitReaction)
                // =====================================================================
                // E1: PassiveSkillGraph
                var passiveGraph = Load<PassiveSkillGraph>("RuntimePassiveAreaSample");
                ulong pSlot = PassiveSkillRunner.Equip(hero.mData.RuntimeId, passiveGraph, 1);
                Check(pSlot != 0, "装备区域采样被动技能");
                enemySE.mData.SetAttributeValue("chp", 500f);
                enemyNWOffset.mData.SetAttributeValue("chp", 500f);
                CombatPassiveEventBus.NotifyCustomEvent(hero.mData, "area-sample-passive", 0f, null, false);
                // Point 2 at (c, 0, -c) hits EnemySE (0m <= 1.6m) for -15; Point 4 at (-c, 0, c) hits EnemyNWOffset (1.1m <= 1.6m) for -15!
                yield return WaitUntilReady(() =>
                    Mathf.Abs(enemySE.GetAttributeFloat("chp") - 485f) < 0.05f &&
                    Mathf.Abs(enemyNWOffset.GetAttributeFloat("chp") - 485f) < 0.05f,
                    () => $"被动图区域采样结算不符: SE={enemySE.GetAttributeFloat("chp")}(485), NW={enemyNWOffset.GetAttributeFloat("chp")}(485)");
                PassiveSkillRunner.ClearEquipped(hero.mData.RuntimeId);

                // E2: Buff Periodic DesignGraph
                var buffDef = GameManager.OverTimeEffectData.overTimeEffects.Single(e => e.uid == TestPeriodicBuffUid);
                var buffInst = new OverTimeEffectInstance(buffDef);
                hero.mData.SetAttributeValue("chp", 100f);
                hero.mData.AddOverTimeEffect(TestPeriodicBuffUid, hero.mData);
                buffInst.Execute(TestPeriodicBuffUid, 1, hero.mData, hero.mData);
                yield return WaitUntilReady(() => Mathf.Abs(hero.GetAttributeFloat("chp") - 145f) < 0.05f,
                    () => $"Buff 周期图区域采样结算不符: Hero={hero.GetAttributeFloat("chp")} (期望145)");
                hero.mData.RemoveOverTimeEffect(TestPeriodicBuffUid);

                // E3: HitReactionGraph (with pointInterval = 0.03s across 3 points => +21 HP)
                var reactionGraph = Load<HitReactionGraph>("RuntimeReactionAreaSample");
                hero.mData.SetAttributeValue("chp", 100f);
                var hitCtx = new HitReactionContext
                {
                    VictimRuntimeId = hero.mData.RuntimeId,
                    AttackerRuntimeId = enemySE.mData.RuntimeId,
                    HitDirection = -hero.transform.forward,
                    HitPoint = hero.transform.position,
                    DamageAmount = 5f,
                    CombatEventSeed = 777,
                    HitSegment = 1,
                    SourceCastVersion = 88
                };
                Check(HitReactionRunner.TryStart(reactionGraph, hitCtx, out ulong rRun) && rRun != 0, "启动受击区域采样图");
                yield return WaitUntilReady(() => Mathf.Abs(hero.GetAttributeFloat("chp") - 121f) < 0.05f,
                    () => $"受击图逐点区域采样结算不符: Hero={hero.GetAttributeFloat("chp")} (期望121)");
                HitReactionRunner.Cancel(hero.mData.RuntimeId, rRun);

                // =====================================================================
                // Final Zero-Coroutine Mandate Verification
                // =====================================================================
                Check(SkillPlayback.LegacyCoroutineLaunchCount == 0,
                    $"违反零协程规范! LegacyCoroutineLaunchCount={SkillPlayback.LegacyCoroutineLaunchCount}");
            }
            finally
            {
                GameManager.OverTimeEffectData.OverTimeEffectInterval = originalBuffInterval;
                GameSkillPaths.SetScheduleModeOverride(null);
            }
        }
    }
}
