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
    public static class VariableRangeRegression
    {
        private const string Key = "SoftKitty.Tests.VariableRange.";
        private const string TestPeriodicBuffUid = "test.variable-range.periodic";

        private static string Folder => SessionState.GetString(Key + "folder", "");
        private static readonly Stack<IEnumerator> routines = new();
        private static int assertions;
        private static int lastFrame;
        private static double deadline;
        private static string failure;
        private static Scene battle;
        private static string templateUid;

        static VariableRangeRegression() => EditorApplication.playModeStateChanged += OnPlayModeChanged;

        public static void RunFromCommandLine()
        {
            if (!Application.isBatchMode)
                throw new InvalidOperationException("Batch mode required.");

            string project = Path.GetDirectoryName(Path.GetFullPath(Application.dataPath));
            string tempRoot = Path.GetFullPath(Path.GetTempPath());
            if (project == null || !project.StartsWith(tempRoot, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("必须在 $env:TEMP 隔离镜像工程中运行 VariableRangeRegression。");

            assertions = 0;
            failure = null;
            try
            {
                string folder = "__VariableRangeTest" + Guid.NewGuid().ToString("N");
                AssetDatabase.CreateFolder("Assets/Resources", folder);
                SessionState.SetString(Key + "folder", "Assets/Resources/" + folder);

                RunPureEvaluationTruthTableChecks();
                RunWorkbenchAndExportChecks();
                PrepareRuntimeFixtures();

                var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                Check(EditorSceneManager.SaveScene(scene, Folder + "/VariableRangeBattle.unity"), "保存区间判断测试场景");
                EditorSceneManager.playModeStartScene = AssetDatabase.LoadAssetAtPath<SceneAsset>(Folder + "/VariableRangeBattle.unity");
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
                deadline = EditorApplication.timeSinceStartup + 60;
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
                if (EditorApplication.timeSinceStartup > deadline) throw new TimeoutException("VariableRangeRegression 超时");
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
                    db.overTimeEffects.RemoveAll(e => e != null && e.uid == TestPeriodicBuffUid);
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
                Debug.Log($"VariableRangeRegression PASS assertions={count} legacyCoroutines=0");
            else
                Debug.LogError("VariableRangeRegression FAIL " + error);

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

        private static T SaveAsset<T>(T obj, string name) where T : Object
        {
            string path = Folder + "/" + name + ".asset";
            AssetDatabase.CreateAsset(obj, path);
            return obj;
        }

        private static VariableClass PortVar(Root root, CustomNode node, int port)
        {
            string link = node.inputPort[port].uid.Single();
            return root.Variables.Single(v => v.Uid + "#0" == link);
        }

        private static void RunPureEvaluationTruthTableChecks()
        {
            float[] points = { 1f, 2f, 3.5f, 5f, 6f };
            bool[][] expectedInside =
            {
                new[] { false, true, true, true, false },   // Closed [2, 5]
                new[] { false, false, true, false, false }, // Open (2, 5)
                new[] { false, true, true, false, false },  // LeftClosedRightOpen [2, 5)
                new[] { false, false, true, true, false }   // LeftOpenRightClosed (2, 5]
            };

            for (int m = 0; m < 4; m++)
            {
                var mode = (VariableRangeHandler.BoundaryModes)m;
                for (int pi = 0; pi < points.Length; pi++)
                {
                    bool exp = expectedInside[m][pi];
                    Check(VariableRangeHandler.Evaluate(points[pi], 2f, 5f, mode, VariableRangeHandler.RangeScopes.Inside) == exp,
                        $"Evaluate Inside mode={mode} x={points[pi]}");
                    Check(VariableRangeHandler.Evaluate(points[pi], 2f, 5f, mode, VariableRangeHandler.RangeScopes.Outside) == !exp,
                        $"Evaluate Outside mode={mode} x={points[pi]}");
                }
            }

            // Degenerate A == B == 4
            Check(VariableRangeHandler.Evaluate(4f, 4f, 4f, VariableRangeHandler.BoundaryModes.Closed, VariableRangeHandler.RangeScopes.Inside), "[4,4] Inside at 4");
            Check(!VariableRangeHandler.Evaluate(4f, 4f, 4f, VariableRangeHandler.BoundaryModes.Closed, VariableRangeHandler.RangeScopes.Outside), "[4,4] Outside at 4");
            foreach (var mode in new[] { VariableRangeHandler.BoundaryModes.Open, VariableRangeHandler.BoundaryModes.LeftClosedRightOpen, VariableRangeHandler.BoundaryModes.LeftOpenRightClosed })
            {
                Check(!VariableRangeHandler.Evaluate(4f, 4f, 4f, mode, VariableRangeHandler.RangeScopes.Inside), $"degenerate {mode} Inside");
                Check(VariableRangeHandler.Evaluate(4f, 4f, 4f, mode, VariableRangeHandler.RangeScopes.Outside), $"degenerate {mode} Outside");
            }

            // Inverted A > B ([8, 3]) & NaN
            foreach (VariableRangeHandler.BoundaryModes mode in Enum.GetValues(typeof(VariableRangeHandler.BoundaryModes)))
            {
                Check(!VariableRangeHandler.Evaluate(5f, 8f, 3f, mode, VariableRangeHandler.RangeScopes.Inside), $"inverted {mode} Inside");
                Check(VariableRangeHandler.Evaluate(5f, 8f, 3f, mode, VariableRangeHandler.RangeScopes.Outside), $"inverted {mode} Outside");
                Check(!VariableRangeHandler.Evaluate(float.NaN, 2f, 5f, mode, VariableRangeHandler.RangeScopes.Inside), $"NaN X Inside {mode}");
                Check(!VariableRangeHandler.Evaluate(float.NaN, 2f, 5f, mode, VariableRangeHandler.RangeScopes.Outside), $"NaN X Outside {mode}");
                Check(!VariableRangeHandler.Evaluate(3f, float.NaN, 5f, mode, VariableRangeHandler.RangeScopes.Outside), $"NaN A Outside {mode}");
                Check(!VariableRangeHandler.Evaluate(3f, 2f, float.NaN, mode, VariableRangeHandler.RangeScopes.Outside), $"NaN B Outside {mode}");
            }
        }

        private static void RunWorkbenchAndExportChecks()
        {
            // 1. Localization & rule formatting
            Check(GraphEditorText.Localize("VariableRange") == "区间判断", "VariableRange localization");
            Check(GraphEditorText.Localize("Tested Value") == "待判断值", "Tested Value localization");
            Check(GraphEditorText.Localize("Lower Bound") == "下界（左边界）", "Lower Bound localization");
            Check(GraphEditorText.Localize("Upper Bound") == "上界（右边界）", "Upper Bound localization");
            Check(GraphEditorText.Localize("Closed [A, B]").Contains("[下界, 上界]"), "Closed option localization");
            Check(GraphEditorText.Localize("LeftClosedRightOpen [A, B)").Contains("[下界, 上界)"), "LeftClosedRightOpen option localization");

            foreach (VariableRangeHandler.BoundaryModes bm in Enum.GetValues(typeof(VariableRangeHandler.BoundaryModes)))
                foreach (VariableRangeHandler.RangeScopes rs in Enum.GetValues(typeof(VariableRangeHandler.RangeScopes)))
                    Check(!string.IsNullOrWhiteSpace(SkillWorkbench.FormatVariableRangeRule(bm, rs)), $"FormatVariableRangeRule {bm} {rs}");

            // 2. Workbench creation across all 4 graph types + orphan cleanup + save/reopen + H5 CompileToJson
            var active = SaveAsset(NewGraph<OriginalSkillGraph>("EditorActiveRange"), "EditorActiveRange");
            active.sourceId = 99801;
            active.castWithoutTarget = true;

            var entryCond = SkillWorkbench.AddCondition(active.RootSet, "VariableRange");
            Check(entryCond.ClassName == "VariableRange" && entryCond.inputPort.Count == 3, "VariableRange 3 input ports");
            Check(Mathf.Approximately(PortVar(active.RootSet, entryCond, 0).Constant, 0f) &&
                  Mathf.Approximately(PortVar(active.RootSet, entryCond, 1).Constant, 0f) &&
                  Mathf.Approximately(PortVar(active.RootSet, entryCond, 2).Constant, 1f), "VariableRange default [0, 1] bounds");

            var act1 = SkillWorkbench.AddConfiguredAction(active.RootSet, "AttributeChange", 0, 0f);
            act1.StringValues[0] = "chp";
            var actCond1 = SkillWorkbench.AddActionCondition(active.RootSet, act1, "VariableRange");
            actCond1.IntValues[0] = (int)VariableRangeHandler.BoundaryModes.LeftClosedRightOpen;
            actCond1.IntValues[1] = (int)VariableRangeHandler.RangeScopes.Inside;
            PortVar(active.RootSet, actCond1, 1).Constant = 2f;
            PortVar(active.RootSet, actCond1, 2).Constant = 6f;

            // Remove entry condition and confirm zero orphan Variable nodes remain
            var trigger = active.RootSet.Triggers.Single();
            SkillWorkbench.RemoveConditionLink(active.RootSet, trigger, 0, entryCond.Uid + "#0", true);
            Check(SkillWorkbench.FindOrphanNodes(active.RootSet).Count == 0, "RemoveConditionLink cleaned VariableRange orphan variables");

            // Save & reopen round-trip
            EditorUtility.SetDirty(active);
            AssetDatabase.SaveAssets();
            string savedPath = AssetDatabase.GetAssetPath(active);
            Resources.UnloadAsset(active);
            var reopened = AssetDatabase.LoadAssetAtPath<OriginalSkillGraph>(savedPath);
            var reopenedHandler = reopened.RootSet.Handlers.Single();
            Check(reopenedHandler.ClassName == "VariableRange" &&
                  reopenedHandler.IntValues[0] == (int)VariableRangeHandler.BoundaryModes.LeftClosedRightOpen &&
                  Mathf.Approximately(PortVar(reopened.RootSet, reopenedHandler, 1).Constant, 2f) &&
                  Mathf.Approximately(PortVar(reopened.RootSet, reopenedHandler, 2).Constant, 6f), "VariableRange save/reopen round-trip");

            // H5 CompileToJson verification
            string h5Json = LocalBattleSkillExport.CompileToJson(reopened);
            Check(h5Json.Contains("\"op\":\"VariableRange\"") && h5Json.Contains("\"ints\":[2,0]"),
                "LocalBattleSkillExport.CompileToJson exports VariableRange op and ints=[2,0]");

            // Verify creation on PassiveSkillGraph, HitReactionGraph, and Buff DesignGraph
            var passive = NewGraph<PassiveSkillGraph>("EditorPassiveRange");
            var pCond = SkillWorkbench.AddCondition(passive.RootSet, "VariableRange");
            SkillWorkbench.ConfigurePassiveHandler(passive, pCond);
            Check(pCond.inputPort.Count == 3 && SkillWorkbench.FindOrphanNodes(passive.RootSet).Count == 0, "Passive VariableRange creation");

            var reaction = NewGraph<HitReactionGraph>("EditorReactionRange");
            var rCond = SkillWorkbench.AddCondition(reaction.RootSet, "VariableRange", isHitReaction: true);
            Check(rCond.inputPort.Count == 3 && SkillWorkbench.FindOrphanNodes(reaction.RootSet).Count == 0, "HitReaction VariableRange creation");

            var buffGraph = NewGraph<GraphObject>("EditorBuffRange");
            var bCond = SkillWorkbench.AddCondition(buffGraph.RootSet, "VariableRange");
            Check(bCond.inputPort.Count == 3 && SkillWorkbench.FindOrphanNodes(buffGraph.RootSet).Count == 0, "Buff DesignGraph VariableRange creation");

            Object.DestroyImmediate(passive);
            Object.DestroyImmediate(reaction);
            Object.DestroyImmediate(buffGraph);
        }

        private static Action AddConditionalHpAdd(GraphObject graph, NodeBase parent, float delta,
            string dynKeyX, float minA, float maxB,
            VariableRangeHandler.BoundaryModes boundary, VariableRangeHandler.RangeScopes scope)
        {
            var act = SkillWorkbench.AddConfiguredAction(graph.RootSet, "AttributeChange", 0, 0f, parent,
                isHitReaction: graph is HitReactionGraph);
            act.StringValues[0] = "chp";
            act.IntValues[0] = (int)AttributeChangeAction.operations.Add;
            SkillWorkbench.BindEntityRole(graph.RootSet, act, 1, EntityType.Dealer);
            PortVar(graph.RootSet, act, 2).Constant = delta;

            var cond = SkillWorkbench.AddActionCondition(graph.RootSet, act, "VariableRange", graph is HitReactionGraph);
            cond.IntValues[0] = (int)boundary;
            cond.IntValues[1] = (int)scope;
            var vx = PortVar(graph.RootSet, cond, 0);
            vx.Type = VariableType.DynamicVariable;
            vx.VariableUid = dynKeyX;
            vx.Constant = 0f;
            PortVar(graph.RootSet, cond, 1).Constant = minA;
            PortVar(graph.RootSet, cond, 2).Constant = maxB;
            return act;
        }

        private static void PrepareRuntimeFixtures()
        {
            // 1. Active skill testing all 4 boundary modes + Inside/Outside against dynamic variable "probeX" on [2, 5]
            var activeSkill = SaveAsset(NewGraph<OriginalSkillGraph>("RuntimeActiveRangeSkill"), "RuntimeActiveRangeSkill");
            activeSkill.castWithoutTarget = true;
            activeSkill.dynamicVariables.Add(new SkillDynamicVariableDef { uid = "probeX", defaultValue = 0f });
            AddConditionalHpAdd(activeSkill, null, +1f, "probeX", 2f, 5f, VariableRangeHandler.BoundaryModes.Closed, VariableRangeHandler.RangeScopes.Inside);
            AddConditionalHpAdd(activeSkill, null, +10f, "probeX", 2f, 5f, VariableRangeHandler.BoundaryModes.Open, VariableRangeHandler.RangeScopes.Inside);
            AddConditionalHpAdd(activeSkill, null, +100f, "probeX", 2f, 5f, VariableRangeHandler.BoundaryModes.LeftClosedRightOpen, VariableRangeHandler.RangeScopes.Inside);
            AddConditionalHpAdd(activeSkill, null, +1000f, "probeX", 2f, 5f, VariableRangeHandler.BoundaryModes.LeftOpenRightClosed, VariableRangeHandler.RangeScopes.Inside);
            AddConditionalHpAdd(activeSkill, null, +10000f, "probeX", 2f, 5f, VariableRangeHandler.BoundaryModes.Closed, VariableRangeHandler.RangeScopes.Outside);

            // 2. SampleAreaPoints (5 points, sample.index = 1..5) + VariableRange [2, 4) (LeftClosedRightOpen => indices 2, 3 -> 2 * +15 = +30 HP!)
            var sampleRangeSkill = SaveAsset(NewGraph<OriginalSkillGraph>("RuntimeSampleIndexRangeSkill"), "RuntimeSampleIndexRangeSkill");
            sampleRangeSkill.castWithoutTarget = true;
            var sampler = SkillWorkbench.AddConfiguredAction(sampleRangeSkill.RootSet, "SampleAreaPoints", 0, 0f);
            SkillWorkbench.BindEntityRole(sampleRangeSkill.RootSet, sampler, 1, EntityType.Dealer);
            PortVar(sampleRangeSkill.RootSet, sampler, 3).Constant = 5f;
            sampler.areaPointSample.projectToGround = false;
            AddConditionalHpAdd(sampleRangeSkill, sampler, +15f, SkillDynamicVariables.SamplePointIndexKey, 2f, 4f,
                VariableRangeHandler.BoundaryModes.LeftClosedRightOpen, VariableRangeHandler.RangeScopes.Inside);

            // 3. PassiveSkillGraph (OnCustomEvent, chp attribute in Open (200, 600) => +25 HP)
            var passiveRange = SaveAsset(NewGraph<PassiveSkillGraph>("RuntimePassiveRange"), "RuntimePassiveRange");
            passiveRange.entry.eventType = PassiveTriggerEvent.OnCustomEvent;
            passiveRange.entry.customEventUid = "range-passive-check";
            var pEntryCond = SkillWorkbench.AddCondition(passiveRange.RootSet, "VariableRange");
            pEntryCond.IntValues[0] = (int)VariableRangeHandler.BoundaryModes.Open;
            pEntryCond.IntValues[1] = (int)VariableRangeHandler.RangeScopes.Inside;
            var pAttr = PortVar(passiveRange.RootSet, pEntryCond, 0);
            pAttr.Type = VariableType.Attribute;
            pAttr.AttributeKey = "chp";
            var pOwner = new EntityClass(passiveRange.RootSet) { Type = EntityType.Dealer };
            passiveRange.RootSet.Entities.Add(pOwner);
            pOwner.outputPort[0].uid.Add(pAttr.Uid + "#0");
            pAttr.inputPort[0].uid.Add(pOwner.Uid + "#0");
            PortVar(passiveRange.RootSet, pEntryCond, 1).Constant = 200f;
            PortVar(passiveRange.RootSet, pEntryCond, 2).Constant = 600f;
            var pAct = SkillWorkbench.AddConfiguredAction(passiveRange.RootSet, "AttributeChange", 0, 0f);
            pAct.StringValues[0] = "chp";
            pAct.IntValues[0] = (int)AttributeChangeAction.operations.Add;
            SkillWorkbench.BindEntityRole(passiveRange.RootSet, pAct, 1, EntityType.Dealer);
            PortVar(passiveRange.RootSet, pAct, 2).Constant = 25f;

            // 4. Buff Periodic DesignGraph (Layer in Closed [2, 3] => +40 HP)
            var buffGraph = SaveAsset(NewGraph<GraphObject>("RuntimeBuffRangeGraph"), "RuntimeBuffRangeGraph");
            AddConditionalHpAdd(buffGraph, null, +40f, "Layer", 2f, 3f,
                VariableRangeHandler.BoundaryModes.Closed, VariableRangeHandler.RangeScopes.Inside);
            var db = GameManager.OverTimeEffectData;
            db.overTimeEffects.RemoveAll(e => e != null && e.uid == TestPeriodicBuffUid);
            db.overTimeEffects.Add(new OverTimeEffect
            {
                uid = TestPeriodicBuffUid,
                name = "区间测试状态",
                duration = 10f,
                layered = true,
                maxLayer = 5,
                canBeRefreshed = true,
                DesignGraph = buffGraph
            });
            db.GetId(TestPeriodicBuffUid);
            db.GenerateUniqueHash();

            // 5. HitReactionGraph (hit.damage in LeftOpenRightClosed (10, 50] => +33 HP)
            var reactionRange = SaveAsset(NewGraph<HitReactionGraph>("RuntimeReactionRange"), "RuntimeReactionRange");
            reactionRange.entry.minTriggerInterval = 0f;
            reactionRange.entry.overrideDuration = true;
            reactionRange.entry.manualDuration = 0.1f;
            AddConditionalHpAdd(reactionRange, null, +33f, "hit.damage", 10f, 50f,
                VariableRangeHandler.BoundaryModes.LeftOpenRightClosed, VariableRangeHandler.RangeScopes.Inside);

            foreach (var dirty in new Object[] { activeSkill, sampleRangeSkill, passiveRange, buffGraph, reactionRange, db })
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
            actor.mData.SetAttributeValue("hp", 100000f);
            actor.mData.SetAttributeValue("chp", 1000f);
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

                var hero = SpawnActor("friendly", Vector3.zero, "Hero");
                var foe = SpawnActor("hostile", new Vector3(0f, 0f, 4f), "Foe");
                yield return null;

                T Load<T>(string name) where T : Object => AssetDatabase.LoadAssetAtPath<T>(Folder + "/" + name + ".asset");

                // 1. Active Skill: verify bit-encoded HP deltas across probeX = 1, 2, 3.5, 5, 6
                // +1: [2,5], +10: (2,5), +100: [2,5), +1000: (2,5], +10000: Outside [2,5]
                var activeEmitter = CreateEmitter(Load<OriginalSkillGraph>("RuntimeActiveRangeSkill"));
                foreach (var (probeX, expectedGain) in new[]
                {
                    (1f, 10000f),
                    (2f, 101f),     // [2,5] (+1) and [2,5) (+100)
                    (3.5f, 1111f),  // all 4 Inside modes
                    (5f, 1001f),    // [2,5] (+1) and (2,5] (+1000)
                    (6f, 10000f)
                })
                {
                    hero.mData.SetAttributeValue("chp", 100f);
                    activeEmitter.SetDynamicValue("probeX", probeX);
                    Check(activeEmitter.TryCastSkill(hero.mData, null), $"cast RuntimeActiveRangeSkill probeX={probeX}");
                    yield return WaitUntilReady(() => Mathf.Abs(hero.GetAttributeFloat("chp") - (100f + expectedGain)) < 0.05f,
                        $"probeX={probeX} expected {100f + expectedGain}, got {hero.GetAttributeFloat("chp")}");
                }

                // 2. SampleAreaPoints + VariableRange [2, 4) -> matches sample.index 2 & 3 (+30 HP)
                var sampleEmitter = CreateEmitter(Load<OriginalSkillGraph>("RuntimeSampleIndexRangeSkill"));
                hero.mData.SetAttributeValue("chp", 100f);
                Check(sampleEmitter.TryCastSkill(hero.mData, null), "cast RuntimeSampleIndexRangeSkill");
                yield return WaitUntilReady(() => Mathf.Abs(hero.GetAttributeFloat("chp") - 130f) < 0.05f,
                    $"sample.index in [2, 4) expected 130, got {hero.GetAttributeFloat("chp")}");

                // 3. PassiveSkillGraph: Open (200, 600) on live chp
                var passiveGraph = Load<PassiveSkillGraph>("RuntimePassiveRange");
                ulong pSlot = PassiveSkillRunner.Equip(hero.mData.RuntimeId, passiveGraph, 1);
                Check(pSlot != 0, "equip RuntimePassiveRange");
                // At boundary chp=200 (Open excludes 200!) -> stays 200
                hero.mData.SetAttributeValue("chp", 200f);
                CombatPassiveEventBus.NotifyCustomEvent(hero.mData, "range-passive-check", 0f, null, false);
                yield return null;
                Check(Mathf.Abs(hero.GetAttributeFloat("chp") - 200f) < 0.05f, "Passive Open (200, 600) excludes left boundary 200");
                // At boundary chp=600 (Open excludes 600!) -> stays 600
                hero.mData.SetAttributeValue("chp", 600f);
                CombatPassiveEventBus.NotifyCustomEvent(hero.mData, "range-passive-check", 0f, null, false);
                yield return null;
                Check(Mathf.Abs(hero.GetAttributeFloat("chp") - 600f) < 0.05f, "Passive Open (200, 600) excludes right boundary 600");
                // Inside chp=400 -> +25 => 425
                hero.mData.SetAttributeValue("chp", 400f);
                CombatPassiveEventBus.NotifyCustomEvent(hero.mData, "range-passive-check", 0f, null, false);
                yield return WaitUntilReady(() => Mathf.Abs(hero.GetAttributeFloat("chp") - 425f) < 0.05f, "Passive Open (200, 600) matches 400");
                PassiveSkillRunner.ClearEquipped(hero.mData.RuntimeId);

                // 4. Buff Periodic DesignGraph: Closed [2, 3] on Layer
                var buffDef = GameManager.OverTimeEffectData.overTimeEffects.Single(e => e.uid == TestPeriodicBuffUid);
                var buffInst = new OverTimeEffectInstance(buffDef);
                hero.mData.SetAttributeValue("chp", 100f);
                hero.mData.AddOverTimeEffect(TestPeriodicBuffUid, hero.mData); // Layer = 1 -> excluded
                buffInst.Execute(TestPeriodicBuffUid, 1, hero.mData, hero.mData);
                yield return null;
                Check(Mathf.Abs(hero.GetAttributeFloat("chp") - 100f) < 0.05f, "Buff Closed [2,3] excludes Layer=1");
                hero.mData.AddOverTimeEffect(TestPeriodicBuffUid, hero.mData); // Layer = 2 -> included (+40)
                buffInst.Execute(TestPeriodicBuffUid, 2, hero.mData, hero.mData);
                yield return WaitUntilReady(() => Mathf.Abs(hero.GetAttributeFloat("chp") - 140f) < 0.05f, "Buff Closed [2,3] includes Layer=2");
                hero.mData.RemoveOverTimeEffect(TestPeriodicBuffUid);

                // 5. HitReactionGraph: LeftOpenRightClosed (10, 50] on hit.damage
                var reactionGraph = Load<HitReactionGraph>("RuntimeReactionRange");
                HitReactionContext MakeHit(float dmg, uint seedId) => new HitReactionContext
                {
                    VictimRuntimeId = hero.mData.RuntimeId,
                    AttackerRuntimeId = foe.mData.RuntimeId,
                    HitDirection = -hero.transform.forward,
                    HitPoint = hero.transform.position,
                    DamageAmount = dmg,
                    CombatEventSeed = seedId,
                    HitSegment = 1,
                    SourceCastVersion = seedId
                };
                // Damage = 10 -> excluded by (10, 50]
                hero.mData.SetAttributeValue("chp", 100f);
                Check(HitReactionRunner.TryStart(reactionGraph, MakeHit(10f, 901), out ulong r1), "HitReaction dmg=10");
                yield return null;
                HitReactionRunner.Cancel(hero.mData.RuntimeId, r1);
                Check(Mathf.Abs(hero.GetAttributeFloat("chp") - 100f) < 0.05f, "HitReaction (10, 50] excludes left boundary 10");

                // Damage = 50 -> included by (10, 50] (+33 => 133)
                Check(HitReactionRunner.TryStart(reactionGraph, MakeHit(50f, 902), out ulong r2), "HitReaction dmg=50");
                yield return WaitUntilReady(() => Mathf.Abs(hero.GetAttributeFloat("chp") - 133f) < 0.05f, "HitReaction (10, 50] includes right boundary 50");
                HitReactionRunner.Cancel(hero.mData.RuntimeId, r2);

                // Zero-coroutine check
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
