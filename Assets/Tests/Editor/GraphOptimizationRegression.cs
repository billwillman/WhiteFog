using System;
using System.Collections.Generic;
using System.Linq;
using SoftKitty;
using UnityEditor;
using UnityEngine;
using Action = SoftKitty.Action;

namespace WhiteFog.Tests
{
    /// <summary>
    /// Batch CLI regression gate for Timeline-to-Graph node optimization:
    /// 1) Non-serialized NodeBase.mRoot + automatic BindNodeRoots() restoration;
    /// 2) Stateless Entity / Variable node pooling + Copy-on-Write isolation + safe reference-counted deletion;
    /// 3) Homomorphic event-driven hit subgraph Fan-in merging + same-parent multiplicity preservation + stateful exclusion + Split-Copy.
    /// Run via: -batchmode -nographics -quit -executeMethod WhiteFog.Tests.GraphOptimizationRegression.Run
    /// </summary>
    public static class GraphOptimizationRegression
    {
        private static int assertions;

        private static void Check(bool condition, string message)
        {
            assertions++;
            if (!condition)
                throw new InvalidOperationException("GRAPH_OPT_REGRESSION_FAIL: " + message);
        }

        public static void Run()
        {
            assertions = 0;
            VerifyNonSerializedRootRebinding();
            VerifyInputPoolingCopyOnWriteAndDeletion();
            VerifyRandomAndStatefulExclusions();
            VerifyIsomorphicHitSubgraphMergeMultiplicitySplitAndDelete();
            VerifyAutoMergeOnAssetSaveHook();
            Debug.Log($"GRAPH_OPTIMIZATION_REGRESSION PASS assertions={assertions}");
        }

        private static void VerifyAutoMergeOnAssetSaveHook()
        {
            const string tempPath = "Assets/Resources/逻辑资源/Common/_TempTimelineSaveAutoMergeCheck.asset";
            try
            {
                var graph = ScriptableObject.CreateInstance<GraphObject>();
                var root = new Root();
                root.Reset();
                graph.RootSet = root;
                AssetDatabase.CreateAsset(graph, tempPath);

                // Simulate Timeline authoring WITHOUT manually calling OptimizeGraph, then Ctrl+S (SaveAssets):
                var p1 = SkillWorkbench.AddConfiguredAction(root, "Projectile", 0, 0.1f);
                var p2 = SkillWorkbench.AddConfiguredAction(root, "Projectile", 0, 0.4f);
                var h1 = SkillWorkbench.AddConfiguredAction(root, "AttributeChange", 0, 0f, p1);
                var h2 = SkillWorkbench.AddConfiguredAction(root, "AttributeChange", 0, 0f, p2);
                h1.StringValues[0] = "chp";
                h2.StringValues[0] = "chp";
                EditorUtility.SetDirty(graph);
                AssetDatabase.SaveAssets();

                Check(root.Actions.Count == 3, $"OnWillSaveAssets hook must auto-merge duplicate hit action on save, expected 3 actions, got {root.Actions.Count}");
                Check(p1.outputPort[0].uid.SequenceEqual(p2.outputPort[0].uid), "p1 and p2 must Fan-in to shared hit action after SaveAssets()");
            }
            finally
            {
                AssetDatabase.DeleteAsset(tempPath);
            }
        }

        private static void VerifyNonSerializedRootRebinding()
        {
            var graph = ScriptableObject.CreateInstance<GraphObject>();
            try
            {
                graph.RootSet = SkillWorkbench.CreateSkillRoot(2, healing: false);
                Check(graph.RootSet.Actions.Count > 0, "CreateSkillRoot should create action");

                // Simulate fresh deserialization where [NonSerialized] mRoot starts null on every node.
                foreach (var n in graph.RootSet.Actions) n.SetRoot(null);
                foreach (var n in graph.RootSet.Entities) n.SetRoot(null);
                foreach (var n in graph.RootSet.Variables) n.SetRoot(null);
                foreach (var n in graph.RootSet.Triggers) n.SetRoot(null);
                foreach (var n in graph.RootSet.Handlers) n.SetRoot(null);

                // Runtime Root clone constructor must safely rebind and copy without NullReferenceException.
                var runtimeCopy = new Root(graph.RootSet);
                Check(runtimeCopy.Actions.All(a => a.RuntimeRoot == runtimeCopy), "Runtime copy actions must bind RuntimeRoot");
                Check(runtimeCopy.Entities.All(e => e.RuntimeRoot == runtimeCopy), "Runtime copy entities must bind RuntimeRoot");
                Check(runtimeCopy.Variables.All(v => v.RuntimeRoot == runtimeCopy), "Runtime copy variables must bind RuntimeRoot");
                Check(graph.RootSet.Actions.All(a => a.RuntimeRoot == graph.RootSet), "Source graph actions must rebind to source RootSet");

                // Verify temp asset serialized YAML has zero `mRoot:` lines.
                const string tempPath = "Assets/Resources/逻辑资源/Common/_TempGraphOptRootCheck.asset";
                try
                {
                    AssetDatabase.CreateAsset(UnityEngine.Object.Instantiate(graph), tempPath);
                    AssetDatabase.SaveAssets();
                    string yaml = System.IO.File.ReadAllText(System.IO.Path.GetFullPath(tempPath));
                    Check(!yaml.Contains("mRoot:", StringComparison.Ordinal), "Serialized GraphObject YAML must not contain mRoot:");
                }
                finally
                {
                    AssetDatabase.DeleteAsset(tempPath);
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(graph);
            }
        }

        private static void VerifyInputPoolingCopyOnWriteAndDeletion()
        {
            var graph = ScriptableObject.CreateInstance<GraphObject>();
            try
            {
                var root = new Root();
                root.Reset();
                graph.RootSet = root;

                // Create 3 PlaySound actions + 2 AttributeChange actions + 1 VariableCompare handler.
                // Fresh pins before OptimizeGraph must stay distinct so programmatic builders (e.g. lhs vs rhs) never collide!
                var s1 = SkillWorkbench.AddAction(root, "PlaySound", 0.1f);
                var s2 = SkillWorkbench.AddAction(root, "PlaySound", 0.3f);
                var s3 = SkillWorkbench.AddAction(root, "PlaySound", 0.5f);

                var a1 = SkillWorkbench.AddAction(root, "AttributeChange", 0.2f);
                var a2 = SkillWorkbench.AddAction(root, "AttributeChange", 0.4f);

                var cmp = SkillWorkbench.AddActionCondition(root, a1, "VariableCompare");
                var cmpLhs = SkillWorkbench.BoundVariableOnPort(root, cmp, 0);
                var cmpRhs = SkillWorkbench.BoundVariableOnPort(root, cmp, 1);
                Check(cmpLhs != null && cmpRhs != null && cmpLhs != cmpRhs,
                    "Freshly created VariableCompare pins must be distinct before configuration so direct C# setup never collides");
                cmpLhs.Type = VariableType.DynamicVariable;
                cmpLhs.VariableUid = "gateFlag";
                cmpLhs.Constant = 1f;
                cmpRhs.Constant = 1f;

                // Simulate Timeline save / generator consolidation -> identical settled inputs automatically pool!
                SkillWorkbench.OptimizeGraph(graph);

                var v1 = SkillWorkbench.BoundVariableOnPort(root, s1, 2);
                var v2 = SkillWorkbench.BoundVariableOnPort(root, s2, 2);
                var v3 = SkillWorkbench.BoundVariableOnPort(root, s3, 2);
                Check(v1 != null && v1 == v2 && v2 == v3, "Three PlaySound actions with volume=1 must share 1 VariableClass after OptimizeGraph");
                Check(SkillWorkbench.BoundVariableOnPort(root, cmp, 1) == v1, "cmpRhs Constant(1f) must also share the pooled Variable(1f)");
                Check(SkillWorkbench.BoundVariableOnPort(root, cmp, 0).Type == VariableType.DynamicVariable, "cmpLhs DynamicVariable must remain distinct from Constant(1f)");

                var e1 = SkillWorkbench.BoundEntityOnPort(root, a1, 1);
                var e2 = SkillWorkbench.BoundEntityOnPort(root, a2, 1);
                Check(e1 != null && e1 == e2 && e1.Type == EntityType.Target, "Two AttributeChange actions must share 1 Entity(Target) after OptimizeGraph");

                // Copy-on-Write on Variable: edit s2's volume to 0.45f -> s1, s3 & cmpRhs MUST remain 1f!
                SkillWorkbench.MutateBoundVariable(root, s2, 2, v => v.Constant = 0.45f);
                Check(Mathf.Approximately(SkillWorkbench.BoundVariableOnPort(root, s1, 2).Constant, 1f), "s1 volume must stay 1f after Copy-on-Write on s2");
                Check(Mathf.Approximately(SkillWorkbench.BoundVariableOnPort(root, s3, 2).Constant, 1f), "s3 volume must stay 1f after Copy-on-Write on s2");
                Check(Mathf.Approximately(SkillWorkbench.BoundVariableOnPort(root, s2, 2).Constant, 0.45f), "s2 volume must become 0.45f");

                // Copy-on-Write on Entity: change a2's target to Dealer -> a1 MUST remain Target!
                SkillWorkbench.BindEntityRole(root, a2, 1, EntityType.Dealer);
                Check(SkillWorkbench.BoundEntityOnPort(root, a1, 1).Type == EntityType.Target, "a1 entity must stay Target after rebinding a2");
                Check(SkillWorkbench.BoundEntityOnPort(root, a2, 1).Type == EntityType.Dealer, "a2 entity must become Dealer");

                // Safe Deletion: delete s1 -> shared Variable(1f) MUST survive for s3 & cmpRhs!
                SkillWorkbench.RemoveAction(root, s1);
                Check(root.Variables.Contains(v1), "Shared Variable(1f) must survive when s1 is deleted because s3 still uses it");
                Check(SkillWorkbench.BoundVariableOnPort(root, s3, 2) == v1, "s3 must still bind to shared Variable(1f)");

                // Delete s2 -> exclusive Variable(0.45f) MUST be cleaned up!
                var s2ExclusiveVar = SkillWorkbench.BoundVariableOnPort(root, s2, 2);
                SkillWorkbench.RemoveAction(root, s2);
                Check(!root.Variables.Contains(s2ExclusiveVar), "Exclusive Variable(0.45f) must be swept when its sole owner s2 is deleted");
                Check(root.Variables.Contains(v1), "Shared Variable(1f) must still survive for s3 & cmpRhs");

                // Delete s3 AND a1 (which owns cmp -> cmpRhs) -> now Variable(1f) has 0 consumers and MUST be swept!
                SkillWorkbench.RemoveAction(root, s3);
                Check(root.Variables.Contains(v1), "Shared Variable(1f) must survive while a1's condition cmpRhs still uses it");
                SkillWorkbench.RemoveAction(root, a1);
                Check(!root.Variables.Contains(v1), "Shared Variable(1f) must be swept after last owner (cmpRhs via a1) is deleted");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(graph);
            }
        }

        private static void VerifyRandomAndStatefulExclusions()
        {
            var graph = ScriptableObject.CreateInstance<GraphObject>();
            try
            {
                var root = new Root();
                root.Reset();
                graph.RootSet = root;

                // Two identical Random variable nodes must NEVER be merged into one!
                var a1 = SkillWorkbench.AddAction(root, "AttributeChange", 0.1f);
                var a2 = SkillWorkbench.AddAction(root, "AttributeChange", 0.2f);

                var r1 = new VariableClass(root) { Type = VariableType.Random, Constant = 1f, Max = 10f };
                root.Variables.Add(r1);
                var r2 = new VariableClass(root) { Type = VariableType.Random, Constant = 1f, Max = 10f };
                root.Variables.Add(r2);

                foreach (var v in root.Variables) v.outputPort[0].uid.RemoveAll(u => u == a1.Uid + "#2" || u == a2.Uid + "#2");
                a1.inputPort[2].uid.Clear();
                a2.inputPort[2].uid.Clear();
                r1.outputPort[0].uid.Add(a1.Uid + "#2");
                a1.inputPort[2].uid.Add(r1.Uid + "#0");
                r2.outputPort[0].uid.Add(a2.Uid + "#2");
                a2.inputPort[2].uid.Add(r2.Uid + "#0");

                SkillWorkbench.OptimizeGraph(graph);
                Check(root.Variables.Contains(r1) && root.Variables.Contains(r2) && r1 != r2,
                    "VariableType.Random nodes must never be pooled together");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(graph);
            }
        }

        private static void VerifyIsomorphicHitSubgraphMergeMultiplicitySplitAndDelete()
        {
            var graph = ScriptableObject.CreateInstance<GraphObject>();
            try
            {
                var root = new Root();
                root.Reset();
                graph.RootSet = root;

                // Create 3 cast-clock Projectile launches (p1, p2, p3).
                var p1 = SkillWorkbench.AddConfiguredAction(root, "Projectile", 0, 0.2f);
                var p2 = SkillWorkbench.AddConfiguredAction(root, "Projectile", 0, 0.5f);
                var p3 = SkillWorkbench.AddConfiguredAction(root, "Projectile", 0, 0.8f);

                // Attach two identical parallel AttributeChange(-5) + 1 PlaySound under p1 AND under p2 (testing multiplicity = 2!).
                Action AddHitSubItem(Action parent, float delta, bool statefulGuard = false)
                {
                    var hit = SkillWorkbench.AddConfiguredAction(root, "AttributeChange", 0, 0f, parent);
                    hit.StringValues[0] = "chp";
                    hit.IntValues[0] = (int)AttributeChangeAction.operations.Substract;
                    SkillWorkbench.BindConstantVariable(root, hit, 2, delta);
                    if (statefulGuard)
                    {
                        var h = SkillWorkbench.AddActionCondition(root, hit, "EntityExist");
                        h.StateType = HandlerStateType.Every_X_Time;
                        h.xTimeCount = 1;
                    }
                    return hit;
                }

                var p1HitA = AddHitSubItem(p1, 5f);
                var p1HitB = AddHitSubItem(p1, 5f);
                var p1Snd = SkillWorkbench.AddConfiguredAction(root, "PlaySound", 0, 0f, p1);

                var p2HitA = AddHitSubItem(p2, 5f);
                var p2HitB = AddHitSubItem(p2, 5f);
                var p2Snd = SkillWorkbench.AddConfiguredAction(root, "PlaySound", 0, 0f, p2);

                // Under p3: one different value (9f) + one stateful handler (must NOT merge with p1/p2!)
                var p3HitDiff = AddHitSubItem(p3, 9f);
                var p3HitStateful = AddHitSubItem(p3, 5f, statefulGuard: true);

                string p2HitAUid = p2HitA.Uid;
                var stats = SkillWorkbench.OptimizeGraph(graph, out var uidRemap);
                Check(stats.mergedActions == 3, $"Expected 3 merged duplicate hit actions between p1 and p2, got {stats.mergedActions}");
                Check(SkillWorkbench.ResolveRemappedUid(p2HitAUid, uidRemap) == p1HitA.Uid,
                    "Selection UID remapping must resolve merged action UID to its canonical surviving action UID");

                // Multiplicity preservation: p1.outputPort[0] and p2.outputPort[0] must STILL each have 3 outgoing links (2x -5 chp + 1x sound)!
                Check(p1.outputPort[0].uid.Count == 3, $"p1 hit port multiplicity must stay 3, got {p1.outputPort[0].uid.Count}");
                Check(p2.outputPort[0].uid.Count == 3, $"p2 hit port multiplicity must stay 3, got {p2.outputPort[0].uid.Count}");
                Check(p1.outputPort[0].uid.SequenceEqual(p2.outputPort[0].uid), "p1 and p2 must Fan-in to the exact same canonical hit actions");
                Check(p1HitA != p1HitB && root.Actions.Contains(p1HitA) && root.Actions.Contains(p1HitB),
                    "Two parallel identical actions on the SAME parent port must remain 2 distinct actions");
                Check(root.Actions.Contains(p3HitDiff) && root.Actions.Contains(p3HitStateful),
                    "Different-parameter and stateful-handler hit actions on p3 must never merge into p1/p2");

                // Split Independent Copy test: split p1HitA for p2 so p2 can customize its first hit to 12f without touching p1!
                var splitCopy = SkillWorkbench.SplitSharedEventSubtreeForLink(root, p1HitA, (p2, 0, 0));
                Check(splitCopy != null && splitCopy != p1HitA, "SplitSharedEventSubtreeForLink must create a distinct Action clone");
                SkillWorkbench.BindConstantVariable(root, splitCopy, 2, 12f);
                Check(Mathf.Approximately(SkillWorkbench.BoundVariableOnPort(root, p1HitA, 2).Constant, 5f),
                    "Original shared p1HitA must remain 5f after modifying p2's split copy to 12f");

                // Safe Deletion test on shared Fan-in chain: delete p1 -> p1HitB & p1Snd (still shared by p2!) MUST survive,
                // while p1HitA (no longer shared by p2 after split!) MUST be swept!
                SkillWorkbench.RemoveAction(root, p1);
                Check(!root.Actions.Contains(p1HitA), "p1HitA had no other parent after p2 split, so deleting p1 must sweep p1HitA");
                Check(root.Actions.Contains(p1HitB) && root.Actions.Contains(p1Snd),
                    "p1HitB and p1Snd are still referenced by p2 and must survive deleting p1");

                // Delete p2 -> now p1HitB, p1Snd, and splitCopy all become unreachable and MUST be swept!
                SkillWorkbench.RemoveAction(root, p2);
                Check(!root.Actions.Contains(p1HitB) && !root.Actions.Contains(p1Snd) && !root.Actions.Contains(splitCopy),
                    "Deleting last upstream parent p2 must sweep all its downstream hit actions");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(graph);
            }
        }
    }
}
