using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;

namespace ResourceBuildGraph.Tests
{
    public static class ABOutputBranchesReview
    {
        static readonly List<string> checks = new List<string>();
        static readonly List<string> guiErrors = new List<string>();
        const BindingFlags Fields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        static void Check(bool pass, string text) { if (!pass) throw new InvalidOperationException(text); checks.Add("PASS\t" + text); }
        static void Reject(Action action, string text) { bool rejected = false; try { action(); } catch (InvalidOperationException) { rejected = true; } Check(rejected, text); }
        static void Guard()
        {
            if (!Path.GetFileName(Path.GetFullPath(Path.Combine(Application.dataPath, ".."))).StartsWith("ABGraphValidation-", StringComparison.Ordinal))
                throw new InvalidOperationException("Use the isolated validation project.");
        }
        static ABBuildGraph Graph() => ScriptableObject.CreateInstance<ABBuildGraph>();
        static BuildNode Node(ABBuildGraph graph, BuildNodeKind kind, string name)
        { var node = graph.Add(kind, new Vector2(graph.nodes.Count * 50, 60)); node.title = name; return node; }
        static void Edge(ABBuildGraph graph, BuildNode from, BuildNode to) => graph.edges.Add(new BuildEdge(from.id, to.id));
        static bool SafeEdges(ABBuildGraph graph) => graph.edges.All(e => graph.nodes.Any(n => n.id == e.from) && graph.nodes.Any(n => n.id == e.to));
        static void Apply(ABBuildGraph graph, string output, bool branches, params string[] selected)
        { ABOutputBranchEditor.Apply(graph, ABOutputBranchEditor.Preview(graph, output, selected, branches)); }

        public static void Run()
        {
            Guard(); checks.Clear();
            try
            {
                var graph = Graph();
                var output = Node(graph, BuildNodeKind.Output, "Output");
                var sourceA = Node(graph, BuildNodeKind.Source, "A"); sourceA.sourceGuids.Add("a-guid");
                var filterA = Node(graph, BuildNodeKind.Filter, "A filter"); var packA = Node(graph, BuildNodeKind.Pack, "A pack");
                var sourceB = Node(graph, BuildNodeKind.Source, "B"); var packB = Node(graph, BuildNodeKind.Pack, "B pack");
                var unused = Node(graph, BuildNodeKind.Source, "Unconnected source");
                Edge(graph, sourceA, filterA); Edge(graph, filterA, packA); Edge(graph, packA, output); Edge(graph, sourceB, packB); Edge(graph, packB, output);
                var rows = ABOutputBranchEditor.ListInputs(graph, output.id);
                Check(rows.Count == 2 && rows.Select(r => r.id).SequenceEqual(new[] { packA.id, packB.id }), "list contains only direct incoming branches in deterministic order");
                Check(rows[0].sourceGuids.SequenceEqual(new[] { "a-guid" }), "branch description includes upstream source paths through filters");
                string before = JsonUtility.ToJson(graph);
                var disconnect = ABOutputBranchEditor.Preview(graph, output.id, new[] { packA.id, packA.id }, false);
                Check(disconnect.edgeCount == 1 && disconnect.removed.Count == 0 && disconnect.inputs.Count == 1 && JsonUtility.ToJson(graph) == before, "disconnect preview deduplicates selection and is read only");
                ABOutputBranchEditor.Apply(graph, disconnect);
                Check(graph.nodes.Count == 7 && graph.edges.Count == 4 && graph.edges.Any(e => e.from == filterA.id && e.to == packA.id), "disconnect removes output edge only, keeping upstream chain");
                Undo.PerformUndo(); Check(JsonUtility.ToJson(graph) == before, "disconnect batch Undo restores exact graph");
                Undo.PerformRedo(); Check(graph.nodes.Count == 7 && graph.edges.Count == 4, "disconnect batch Redo works");
                Undo.PerformUndo();
                var deletion = ABOutputBranchEditor.Preview(graph, output.id, new[] { packA.id }, true);
                Check(deletion.removed.SetEquals(new[] { sourceA.id, filterA.id, packA.id }) && deletion.edgeCount == 3 && deletion.sharedCount == 0, "branch deletion includes its source, filter and pack only");
                ABOutputBranchEditor.Apply(graph, deletion);
                Check(graph.nodes.Count == 4 && graph.nodes.Any(n => n.id == output.id) && graph.nodes.Any(n => n.id == unused.id) && SafeEdges(graph), "deletion retains output/unrelated disconnected node and leaves no dangling edges");
                Check(graph.edges.Count == 2 && graph.edges.Any(e => e.from == packB.id && e.to == output.id), "unselected branch is unchanged");
                Undo.PerformUndo(); Check(JsonUtility.ToJson(graph) == before, "delete batch Undo restores every field and edge");
                Undo.PerformRedo(); Check(graph.nodes.Count == 4 && SafeEdges(graph), "delete batch Redo restores deletion");
                Undo.PerformUndo();
                Apply(graph, output.id, true, packA.id, packB.id);
                Check(graph.nodes.Count == 2 && graph.edges.Count == 0 && graph.nodes.Any(n => n.id == output.id) && graph.nodes.Any(n => n.id == unused.id), "delete all inputs retains output and unrelated nodes");
                string empty = JsonUtility.ToJson(graph); Apply(graph, output.id, true);
                Check(JsonUtility.ToJson(graph) == empty, "empty selection is a no-op");

                var shared = Graph(); var out1 = Node(shared, BuildNodeKind.Output, "Output");
                var sharedSource = Node(shared, BuildNodeKind.Source, "Shared source"); var sharedFilter = Node(shared, BuildNodeKind.Filter, "Shared filter");
                var pa = Node(shared, BuildNodeKind.Pack, "Pack A"); var pb = Node(shared, BuildNodeKind.Pack, "Pack B");
                Edge(shared, sharedSource, sharedFilter); Edge(shared, sharedFilter, pa); Edge(shared, sharedFilter, pb); Edge(shared, pa, out1); Edge(shared, pb, out1);
                var sharedPlan = ABOutputBranchEditor.Preview(shared, out1.id, new[] { pa.id }, true);
                Check(sharedPlan.removed.SetEquals(new[] { pa.id }) && sharedPlan.sharedCount == 2 && sharedPlan.edgeCount == 2, "shared filter and all its ancestors protected by unselected branch");
                Apply(shared, out1.id, true, pa.id);
                Check(shared.nodes.Count == 4 && shared.edges.Count == 3 && SafeEdges(shared), "shared branch protection applies without dangling edges");
                Undo.PerformUndo();
                var union = ABOutputBranchEditor.Preview(shared, out1.id, new[] { pa.id, pb.id }, true);
                Check(union.removed.Count == 4 && union.sharedCount == 0 && union.edgeCount == 5, "selected branches considered together so their exclusive common ancestors are deleted once");
                var orphan = Node(shared, BuildNodeKind.Filter, "Disconnected hand-authored branch");
                Edge(shared, sharedFilter, orphan);
                var keepOrphan = ABOutputBranchEditor.Preview(shared, out1.id, new[] { pa.id, pb.id }, true);
                Check(keepOrphan.removed.SetEquals(new[] { pa.id, pb.id }) && keepOrphan.sharedCount == 2, "unused-but-existing branch also protects shared ancestors");

                var multi = Graph(); var first = Node(multi, BuildNodeKind.Output, "First"); var second = Node(multi, BuildNodeKind.Output, "Second");
                var multiSource = Node(multi, BuildNodeKind.Source, "Source"); var multiPack = Node(multi, BuildNodeKind.Pack, "Pack");
                Edge(multi, multiSource, multiPack); Edge(multi, multiPack, first); Edge(multi, multiPack, second);
                var multiPlan = ABOutputBranchEditor.Preview(multi, first.id, new[] { multiPack.id }, true);
                Check(multiPlan.removed.Count == 0 && multiPlan.edgeCount == 1 && multiPlan.sharedCount == 2, "other output protects entire selected chain");
                ABOutputBranchEditor.Apply(multi, multiPlan);
                Check(multi.nodes.Count == 4 && multi.edges.Count == 2 && multi.edges.Any(e => e.to == second.id), "only selected output link removed for multi-output shared pack");

                var direct = Graph(); var exit = Node(direct, BuildNodeKind.Output, "Output"); var directSource = Node(direct, BuildNodeKind.Source, "Direct input");
                Edge(direct, directSource, exit); Edge(direct, directSource, exit);
                Check(ABOutputBranchEditor.ListInputs(direct, exit.id).Count == 1, "duplicate output edges displayed as one branch");
                var directPlan = ABOutputBranchEditor.Preview(direct, exit.id, new[] { directSource.id }, true);
                Check(directPlan.removed.Count == 1 && directPlan.edgeCount == 2, "direct source and duplicate links can be cleaned together");
                ABOutputBranchEditor.Apply(direct, directPlan);
                Check(direct.nodes.Count == 1 && direct.nodes[0].id == exit.id && direct.edges.Count == 0, "direct source cleanup never removes output");

                var cycle = Graph(); var end = Node(cycle, BuildNodeKind.Output, "Output");
                var ca = Node(cycle, BuildNodeKind.Filter, "Cycle A"); var cb = Node(cycle, BuildNodeKind.Filter, "Cycle B");
                Edge(cycle, ca, cb); Edge(cycle, cb, ca); Edge(cycle, cb, end);
                Check(ABOutputBranchEditor.Preview(cycle, end.id, new[] { cb.id }, true).removed.Count == 2, "cycle traversal terminates and can remove an exclusive cyclic branch");
                var external = Node(cycle, BuildNodeKind.Filter, "Other path"); Edge(cycle, ca, external);
                Check(ABOutputBranchEditor.Preview(cycle, end.id, new[] { cb.id }, true).removed.Count == 0, "cycle shared with another path is retained");
                var special = Graph(); var permanent = Node(special, BuildNodeKind.Output, "Permanent"); var boundary = Node(special, BuildNodeKind.Filter, "Boundary");
                Edge(special, permanent, boundary); Edge(special, boundary, permanent);
                Check(!ABOutputBranchEditor.Preview(special, permanent.id, new[] { boundary.id }, true).removed.Contains(permanent.id), "output protected even in invalid output-source cycle");

                var stale = Graph(); stale.CreateDefault(); string outputId = stale.nodes[2].id, entryId = stale.nodes[1].id;
                var old = ABOutputBranchEditor.Preview(stale, outputId, new[] { entryId }, true);
                stale.nodes[0].title = "User edit after preview"; string modified = JsonUtility.ToJson(stale);
                Reject(() => ABOutputBranchEditor.Apply(stale, old), "stale preview rejects instead of deleting changed graph");
                Check(modified == JsonUtility.ToJson(stale), "stale rejection preserves concurrent edit");
                Reject(() => ABOutputBranchEditor.Apply(Graph(), old), "plan cannot be applied to another graph");
                Reject(() => ABOutputBranchEditor.Preview(stale, outputId, new[] { "missing" }, true), "missing selected branch rejected");
                Reject(() => ABOutputBranchEditor.ListInputs(stale, "missing"), "deleted output rejected");
                Reject(() => ABOutputBranchEditor.ListInputs(stale, entryId), "non-output target rejected");
                var beforeDisconnect = ABOutputBranchEditor.Preview(stale, outputId, new[] { entryId }, true);
                stale.edges.RemoveAll(e => e.to == outputId); modified = JsonUtility.ToJson(stale);
                Reject(() => ABOutputBranchEditor.Apply(stale, beforeDisconnect), "changed connections invalidate deletion plan");
                Check(modified == JsonUtility.ToJson(stale), "connection change is not overwritten");

                const string root = "Assets/OutputBranchesFixture";
                AssetDatabase.CreateFolder("Assets", "OutputBranchesFixture");
                AssetDatabase.CreateAsset(new TextAsset("A"), root + "/A.asset"); AssetDatabase.CreateAsset(new TextAsset("B"), root + "/B.asset");
                string guidA = AssetDatabase.AssetPathToGUID(root + "/A.asset"), guidB = AssetDatabase.AssetPathToGUID(root + "/B.asset");
                var real = Graph(); var realOut = Node(real, BuildNodeKind.Output, "Output");
                var realA = Node(real, BuildNodeKind.Source, "A"); realA.sourceGuids.Add(guidA); var realB = Node(real, BuildNodeKind.Source, "B"); realB.sourceGuids.Add(guidB);
                Edge(real, realA, realOut); Edge(real, realB, realOut);
                Check(ABGraphPlanner.Evaluate(real).Valid && ABGraphPlanner.Evaluate(real).explicitAssets.Count == 2, "real planner accepts fixture before removal");
                Apply(real, realOut.id, true, realA.id);
                var after = ABGraphPlanner.Evaluate(real);
                Check(after.Valid && after.explicitAssets.SetEquals(new[] { root + "/B.asset" }), "real planner removes deleted input but keeps remaining valid branch");
                Check(File.Exists(root + "/A.asset") && File.Exists(root + "/B.asset") && AssetDatabase.AssetPathToGUID(root + "/A.asset") == guidA && AssetDatabase.AssetPathToGUID(root + "/B.asset") == guidB, "source files and GUIDs survive branch deletion");
                File.WriteAllLines("Logs/ABOutputBranchesReview.tsv", checks); Debug.Log("ABOutputBranchesReview PASS: " + checks.Count); EditorApplication.Exit(0);
            }
            catch (Exception ex) { File.WriteAllLines("Logs/ABOutputBranchesReview.tsv", checks.Concat(new[] { "FAIL\t" + ex })); Debug.LogException(ex); EditorApplication.Exit(1); }
        }

        static double guiReady;
        public static void RunUI()
        {
            Guard(); if (Application.isBatchMode) throw new InvalidOperationException("Use graphical editor for UI review.");
            checks.Clear(); guiErrors.Clear(); guiReady = EditorApplication.timeSinceStartup + 2;
            EditorApplication.update += WaitForUI;
        }
        static void WaitForUI()
        {
            if (EditorApplication.timeSinceStartup < guiReady) return;
            EditorApplication.update -= WaitForUI; ReviewUI();
        }
        static void CaptureError(string message, string stack, LogType type)
        { if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert) guiErrors.Add(message + "\n" + stack); }
        static void Paint(EditorWindow window) => typeof(ABWindowLayoutReview).GetMethod("Paint", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new object[] { window });
        static void ReviewUI()
        {
            ABBuildGraphWindow owner = null; ABOutputBranchesWindow dialog = null; ABBuildGraph graph = null;
            try
            {
                graph = Graph(); graph.CreateDefault(); graph.nodes[0].title = "欧洲资源输入"; graph.nodes[1].title = "欧洲 · 分包";
                string output = graph.nodes[2].id;
                var input = Node(graph, BuildNodeKind.Source, "亚洲资源输入"); var pack = Node(graph, BuildNodeKind.Pack, "亚洲 · 分包"); Edge(graph, input, pack); Edge(graph, pack, graph.nodes[2]);
                owner = ABBuildGraphWindow.Open(); owner.SetGraph(graph);
                owner.position = new Rect(20, 20, 1100, 750);
                Application.logMessageReceived += CaptureError;
                Paint(owner);
                var target = graph.nodes[2];
                foreach (float zoom in new[] { .55f, 1f, 1.5f })
                {
                    graph.zoom = zoom;
                    Check(owner.OutputAtBranchMenu(graph.pan + (target.position + new Vector2(105, 46)) * zoom)?.id == output, "output body context hit at zoom " + zoom);
                    Check(owner.OutputAtBranchMenu(graph.pan + (target.position + new Vector2(0, 46)) * zoom)?.id == output, "output input port context hit at zoom " + zoom);
                }
                Check(owner.OutputBranchesMenu(target).GetItemCount() == 1, "output menu exposes batch path management");
                typeof(ABBuildGraphWindow).GetField("selectedNode", Fields).SetValue(owner, output); graph.zoom = 1; Paint(owner);
                dialog = owner.OpenOutputBranches(graph, output);
                Check(dialog != null, "output node opens management window");
                var selected = (HashSet<string>)typeof(ABOutputBranchesWindow).GetField("selected", Fields).GetValue(dialog);
                selected.Add(graph.nodes[1].id);
                typeof(ABOutputBranchesWindow).GetMethod("RefreshPlans", Fields).Invoke(dialog, null);
                typeof(ABOutputBranchesWindow).GetField("showRemoved", Fields).SetValue(dialog, true);
                foreach (var size in new[] { new Vector2(680, 520), new Vector2(900, 720) })
                {
                    dialog.position = new Rect(50, 50, size.x, size.y); Paint(dialog);
                    Check(guiErrors.Count == 0, "management Layout/Repaint without errors at " + size + ": " + string.Join(";", guiErrors));
                }
                typeof(ABWindowLayoutReview).GetMethod("CaptureWindow", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new object[] { dialog, "Logs/OutputBranchesWindow.png" });
                var activePlan = (ABOutputBranchEditor.Plan)typeof(ABOutputBranchesWindow).GetField("deletePlan", Fields).GetValue(dialog);
                Check(activePlan.removed.Count == 2 && activePlan.edgeCount == 2, "GUI selected branch preview matches deletion model");
                typeof(ABBuildGraphWindow).GetField("connecting", Fields).SetValue(owner, graph.nodes[0].id);
                ABOutputBranchEditor.Apply(graph, activePlan); owner.OutputBranchesChanged(graph, output);
                Check((bool)typeof(ABBuildGraphWindow).GetField("stale", Fields).GetValue(owner) && typeof(ABBuildGraphWindow).GetField("connecting", Fields).GetValue(owner) == null, "bulk edit marks preview stale and clears pending connection");
                Undo.PerformUndo(); Paint(dialog);
                Check(typeof(ABOutputBranchesWindow).GetField("deletePlan", Fields).GetValue(dialog) == null, "Undo invalidates dialog selection preview");
                var other = Graph(); other.CreateDefault(); owner.SetGraph(other); Paint(dialog);
                Check(!owner.IsCurrentGraph(graph) && owner.OpenOutputBranches(graph, output) == null, "stale menu cannot act after main graph switches");
                owner.SetGraph(graph); graph.nodes.RemoveAll(n => n.id == output);
                Check(owner.OpenOutputBranches(graph, output) == null, "deleted output cannot reopen stale menu");
                Check(guiErrors.Count == 0, "all GUI states complete without exceptions");
                Application.logMessageReceived -= CaptureError; dialog.Close(); owner.Close();
                File.WriteAllLines("Logs/ABOutputBranchesUIReview.tsv", checks); Debug.Log("ABOutputBranchesUIReview PASS: " + checks.Count); EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Application.logMessageReceived -= CaptureError; if (dialog != null) dialog.Close(); if (owner != null) owner.Close();
                File.WriteAllLines("Logs/ABOutputBranchesUIReview.tsv", checks.Concat(new[] { "FAIL\t" + ex })); Debug.LogException(ex); EditorApplication.Exit(1);
            }
        }
    }
}
