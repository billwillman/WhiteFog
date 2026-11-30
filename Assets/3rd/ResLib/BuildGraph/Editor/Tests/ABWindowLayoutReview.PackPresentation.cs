using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace ResourceBuildGraph.Tests
{
    public static partial class ABWindowLayoutReview
    {
        static double countUiAfter;
        public static void RunCountPackingUI()
        {
            if (Application.isBatchMode || !Path.GetFileName(Path.GetFullPath(Path.Combine(Application.dataPath, ".."))).StartsWith("ABGraphValidation-", StringComparison.Ordinal))
                throw new InvalidOperationException("Use a graphical isolated validation project.");
            countUiAfter = EditorApplication.timeSinceStartup + 2;
            EditorApplication.update += WaitForCountUI;
        }
        static void WaitForCountUI()
        {
            if (EditorApplication.isCompiling || EditorApplication.isUpdating || EditorApplication.timeSinceStartup < countUiAfter) return;
            EditorApplication.update -= WaitForCountUI;
            ABBuildGraphWindow window = null; ABDirectoryImportWindow importer = null; ABBuildGraph graph = null;
            checks.Clear(); guiErrors.Clear(); Application.logMessageReceived += Capture;
            try
            {
                window = ABBuildGraphWindow.Open(); window.minSize = new Vector2(400, 300);
                CheckPackPresentation(window);
                graph = ScriptableObject.CreateInstance<ABBuildGraph>(); graph.CreateDefault();
                importer = ScriptableObject.CreateInstance<ABDirectoryImportWindow>(); importer.ShowUtility();
                var type = typeof(ABDirectoryImportWindow);
                type.GetField("graph", Fields).SetValue(importer, graph);
                type.GetField("directDirectoryBundles", Fields).SetValue(importer, false);
                type.GetField("mode", Fields).SetValue(importer, PackMode.ByCount);
                foreach (var size in new[] { new Vector2(600, 460), new Vector2(1000, 700) })
                    foreach (bool recursive in new[] { false, true })
                        foreach (int count in new[] { 10, 0 })
                        {
                            type.GetField("recursive", Fields).SetValue(importer, recursive);
                            type.GetField("assetsPerBundle", Fields).SetValue(importer, count);
                            importer.position = new Rect(50, 50, size.x, size.y); Paint(importer);
                            Check(guiErrors.Count == 0 && (int)type.GetField("assetsPerBundle", Fields).GetValue(importer) == count,
                                "count import renders valid/error count and recursion scope at " + size + "/" + recursive + "/" + count);
                        }
                type.GetField("assetsPerBundle", Fields).SetValue(importer, 10);
                type.GetField("scroll", Fields).SetValue(importer, Vector2.zero); Paint(importer);
                CaptureWindow(importer, "Logs/CountPackImport.png");
                File.WriteAllLines("Logs/ABCountPackingUI.tsv", checks); Debug.Log("ABCountPackingUI PASS: " + checks.Count); EditorApplication.Exit(0);
            }
            catch (Exception ex)
            { File.WriteAllLines("Logs/ABCountPackingUI.tsv", checks.Concat(new[] { "FAIL\t" + ex })); Debug.LogException(ex); EditorApplication.Exit(1); }
            finally
            {
                Application.logMessageReceived -= Capture;
                if (importer != null) importer.Close(); if (window != null) window.Close();
                if (graph != null) UnityEngine.Object.DestroyImmediate(graph);
            }
        }
        static void CheckPackPresentation(ABBuildGraphWindow window)
        {
            var graph = ScriptableObject.CreateInstance<ABBuildGraph>(); graph.CreateDefault();
            var replacement = ScriptableObject.CreateInstance<ABBuildGraph>(); replacement.CreateDefault();
            try
            {
                const string root = "Assets/PackPresentationFixture";
                AssetDatabase.CreateFolder("Assets", "PackPresentationFixture");
                AssetDatabase.CreateFolder(root, "A"); AssetDatabase.CreateFolder(root + "/A", "B"); AssetDatabase.CreateFolder(root, "C");
                foreach (string path in new[] { root + "/A/a.prefab", root + "/A/B/b.prefab" })
                {
                    var go = new GameObject("test");
                    try { PrefabUtility.SaveAsPrefabAsset(go, path); }
                    finally { UnityEngine.Object.DestroyImmediate(go); }
                }
                var shader = Shader.Find("Unlit/Color");
                Check(shader != null, "directory presentation fixture shader available");
                AssetDatabase.CreateAsset(new Material(shader), root + "/C/c.mat"); AssetDatabase.SaveAssets();
                var source = graph.nodes[0]; source.title = "Root 输入"; source.sourceGuids.Add(AssetDatabase.AssetPathToGUID(root));
                var pack = graph.nodes[1]; pack.packMode = PackMode.PerDirectory;
                var model = new ABUpstreamScanSummary(); string unchanged = JsonUtility.ToJson(graph);
                Check(ABPackRulePresentation.Labels[(int)PackMode.PerDirectory] == "每目录一个 AB（仅直属资源，子目录独立）", "directory rule has explicit label without changing enum values");
                Check(model.Refresh(graph, pack.id) && model.SourceCount == 1 && model.EnabledCount == 1 && model.Heading.Contains("全部开启"), "single recursive upstream input shown as enabled");
                Check(model.Details.Contains(source.title) && model.Details.Contains(source.id.Substring(0, 8)), "upstream details identify source by title and short ID");
                Check(!model.Refresh(graph, pack.id) && model.RebuildCount == 1 && JsonUtility.ToJson(graph) == unchanged, "unchanged status reuses cached text without mutating configuration");
                graph.pan += Vector2.one; source.position += Vector2.one; graph.zoom = .8f;
                Check(!model.Refresh(graph, pack.id), "pan zoom and node movement do not rebuild upstream summary");
                var plan = ABGraphPlanner.Evaluate(graph);
                var assets = new[] { root + "/A/a.prefab", root + "/A/B/b.prefab", root + "/C/c.mat" };
                Check(plan.Valid && plan.explicitAssets.SetEquals(assets), "recursive Root example collects A/a prefab B/b prefab and C/c material");
                Check(assets.Select(p => plan.assetOwners[p]).Distinct().Count() == 3 && assets.All(p => plan.bundles.Single(b => b.name == plan.assetOwners[p]).assets.SequenceEqual(new[] { p })), "A B and C remain separate bundles containing only their direct resources");
                source.recursive = false; source.sourceGuids[0] = AssetDatabase.AssetPathToGUID(root + "/A");
                Check(model.Refresh(graph, pack.id) && model.EnabledCount == 0 && model.Heading.Contains("全部关闭"), "disabled source updates immediately without preview or saving");
                var direct = ABGraphPlanner.Evaluate(graph);
                Check(direct.Valid && direct.explicitAssets.SetEquals(new[] { root + "/A/a.prefab" }), "disabled recursion collects only selected A directory direct resource");
                var filter = graph.Add(BuildNodeKind.Filter, new Vector2(260, 200));
                var other = graph.Add(BuildNodeKind.Source, new Vector2(0, 220)); other.title = source.title;
                var unrelated = graph.Add(BuildNodeKind.Source, Vector2.zero); unrelated.title = "未连接输入";
                graph.edges.Add(new BuildEdge(other.id, filter.id)); graph.edges.Add(new BuildEdge(filter.id, pack.id)); graph.edges.Add(new BuildEdge(source.id, filter.id));
                Check(model.Refresh(graph, pack.id) && model.SourceCount == 2 && model.EnabledCount == 1 && model.Heading.Contains("混合"), "mixed summary walks through filters deduplicates shared input and excludes disconnected input");
                Check(model.Details.Contains(other.id.Substring(0, 8)) && model.Details.Contains("尚未指定输入") && !model.Details.Contains(unrelated.title), "same-name and empty upstream inputs remain distinguishable");
                graph.edges.Add(new BuildEdge(filter.id, filter.id));
                Check(model.Refresh(graph, pack.id) && model.SourceCount == 2, "invalid cyclic connections cannot hang upstream status traversal"); graph.edges.RemoveAt(graph.edges.Count - 1);
                Undo.IncrementCurrentGroup(); Undo.RecordObject(graph, "test recursion status"); source.recursive = true; Undo.FlushUndoRecordObjects();
                Check(model.Refresh(graph, pack.id) && model.EnabledCount == 2, "toggle to all enabled refreshes status");
                Undo.PerformUndo(); source = graph.nodes.Single(n => n.id == source.id);
                Check(model.Refresh(graph, pack.id) && model.EnabledCount == 1, "Undo refreshes recursion summary");
                source.title = "Root 直属输入";
                Check(model.Refresh(graph, pack.id) && model.Details.Contains(source.title), "source rename refreshes detail labels");
                graph.edges.RemoveAll(e => e.from == other.id);
                Check(model.Refresh(graph, pack.id) && model.SourceCount == 1 && model.EnabledCount == 0, "disconnect removes stale upstream source status");
                graph.edges.Add(new BuildEdge(other.id, filter.id));
                unchanged = JsonUtility.ToJson(graph);
                window.SetGraph(graph); Set(window, "tab", 0); Set(window, "selectedNode", pack.id); Set(window, "stale", false); Set(window, "plan", plan);
                foreach (var size in new[] { new Vector2(950, 620), new Vector2(560, 680), new Vector2(1280, 960) })
                {
                    window.position = new Rect(50, 50, size.x, size.y); Set(window, "inspectorScroll", Vector2.zero); Paint(window);
                    var displayed = (ABUpstreamScanSummary)typeof(ABBuildGraphWindow).GetField("upstreamScan", Fields).GetValue(window);
                    Check(displayed.Heading.Contains("混合") && displayed.SourceCount == 2 && guiErrors.Count == 0, "native inspector displays upstream summary without layout errors at " + size);
                }
                Check(JsonUtility.ToJson(graph) == unchanged && ReferenceEquals(typeof(ABBuildGraphWindow).GetField("plan", Fields).GetValue(window), plan), "inspector presentation leaves configuration and preview unchanged");
                CaptureWindow(window, "Logs/PackRecursionStatus.png");
                pack = graph.nodes.Single(n => n.id == pack.id); pack.packMode = PackMode.ByCount; pack.assetsPerBundle = 10;
                unchanged = JsonUtility.ToJson(graph);
                foreach (var size in new[] { new Vector2(950, 620), new Vector2(560, 680) })
                {
                    window.position = new Rect(50, 50, size.x, size.y); Set(window, "inspectorScroll", Vector2.zero); Paint(window);
                    Check(guiErrors.Count == 0 && JsonUtility.ToJson(graph) == unchanged, "count rule inspector renders count and scope without mutating config at " + size);
                }
                window.position = new Rect(50, 50, 950, 900); Set(window, "inspectorScroll", Vector2.zero); Paint(window);
                CaptureWindow(window, "Logs/CountPackInspector.png");
                window.SetGraph(replacement); Set(window, "selectedNode", replacement.nodes[1].id); Paint(window);
                var changed = (ABUpstreamScanSummary)typeof(ABBuildGraphWindow).GetField("upstreamScan", Fields).GetValue(window);
                Check(changed.SourceCount == 1 && !changed.Details.Contains("Root 直属输入"), "switch configuration releases old summary");
                replacement.edges.Clear(); changed.Refresh(replacement, replacement.nodes[1].id);
                Check(changed.SourceCount == 0 && changed.Heading.Contains("未连接输入"), "no upstream input is explicit rather than shown as recursion off");
            }
            finally { window.SetGraph(null); UnityEngine.Object.DestroyImmediate(graph); UnityEngine.Object.DestroyImmediate(replacement); }
        }
    }
}
