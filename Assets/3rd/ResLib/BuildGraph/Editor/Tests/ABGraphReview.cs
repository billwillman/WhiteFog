using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.IMGUI.Controls;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace ResourceBuildGraph.Tests
{
    // Explicit batch entry, never auto-run in the user's project.
    public static partial class ABGraphReview
    {
        static readonly List<string> checks = new List<string>();
        static void Check(bool passed, string name) { if (!passed) throw new InvalidOperationException("FAILED: " + name); checks.Add("PASS\t" + name); }
        static string fixture;
        static int versionNumber;
        static void ReviewGroupNames()
        {
            string root = "Assets/ABNameFixture_" + Guid.NewGuid().ToString("N");
            Directory.CreateDirectory(root + "/Antarctica"); Directory.CreateDirectory(root + "/Other");
            File.WriteAllText(root + "/Antarctica/first.txt", "first"); File.WriteAllText(root + "/Other/second.txt", "second");
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            var naming = Graph(root + "/Antarctica");
            try
            {
                var source = naming.nodes[0]; var pack = naming.nodes[1];
                Check(ABBuildGraph.UsesDirectoryGroupName(pack) && naming.ResolveGroupName(pack) == "Antarctica", "default group name is selected folder name");
                pack.packMode = PackMode.Together;
                var plan = ABGraphPlanner.Evaluate(naming);
                Check(plan.Valid && plan.bundles.Single().label == "group:Antarctica", "together build plan uses automatic directory name");
                Check(plan.bundles.Single().name == ABGraphPlanner.LegacyBundleName(root + "/Antarctica"), "default together name uses full input directory, not abg hash");
                pack.packMode = PackMode.PerDirectory; plan = ABGraphPlanner.Evaluate(naming);
                Check(plan.Valid && plan.bundles.Single().label.StartsWith("dir:Antarctica:", StringComparison.Ordinal), "per-directory build plan uses automatic directory name");
                Check(plan.bundles.Single().name == ABGraphPlanner.LegacyBundleName(root + "/Antarctica"), "per-directory name uses direct parent path");
                pack.packMode = PackMode.PerAsset; plan = ABGraphPlanner.Evaluate(naming);
                Check(plan.bundles.Single().name == ABGraphPlanner.LegacyBundleName(root + "/Antarctica/first.txt"), "per-asset name uses source path");
                pack.packMode = PackMode.Together;
                source.sourceGuids.Add(AssetDatabase.AssetPathToGUID(root + "/Other"));
                Check(naming.ResolveGroupName(pack) == "Antarctica", "multiple inputs use first selected directory");
                source.sourceGuids.RemoveAt(0);
                Check(naming.ResolveGroupName(pack) == "Other", "automatic name follows input directory change");
                pack.bundleName = "MyCustomGroup";
                Check(!ABBuildGraph.UsesDirectoryGroupName(pack) && naming.ResolveGroupName(pack) == "MyCustomGroup", "legacy manually named group is preserved");
                Check(ABGraphPlanner.Evaluate(naming).bundles.Single().name == "mycustomgroup.assets", "custom group name uses old extension without prefix");
                source.sourceGuids[0] = AssetDatabase.AssetPathToGUID(root + "/Antarctica");
                Check(naming.ResolveGroupName(pack) == "MyCustomGroup", "input change does not overwrite custom name");
                pack.bundleName = "group";
                Check(naming.ResolveGroupName(pack) == "Antarctica", "legacy group placeholder resolves to directory");
                pack.customBundleName = true;
                Check(naming.ResolveGroupName(pack) == "group", "explicit manual name group remains valid");
                pack.bundleName = "";
                Check(!ABGraphPlanner.Evaluate(naming).Valid, "explicit empty custom name is rejected");
                pack.customBundleName = false;
                Check(naming.ResolveGroupName(pack) == "Antarctica", "reset restores automatic directory name");
                source.sourceGuids[0] = AssetDatabase.AssetPathToGUID(root + "/Antarctica/first.txt");
                Check(naming.ResolveGroupName(pack) == "Antarctica", "selected single file uses parent directory");
                var filter = naming.Add(BuildNodeKind.Filter, Vector2.zero);
                naming.edges.RemoveAt(0); naming.edges.Add(new BuildEdge(source.id, filter.id)); naming.edges.Add(new BuildEdge(filter.id, pack.id));
                Check(naming.ResolveGroupName(pack) == "Antarctica", "directory name resolves through filter nodes");
                naming.nodes.Reverse(); naming.edges.Reverse();
                Check(naming.ResolveGroupName(pack) == "Antarctica", "node/edge ordering does not change automatic name");
                naming.edges.RemoveAll(e => e.to == pack.id);
                Check(naming.ResolveGroupName(pack) == "", "disconnected pack has no stale automatic directory name");
            }
            finally { UnityEngine.Object.DestroyImmediate(naming); }
        }
        static void ReviewLegacyNaming()
        {
            Check(ABGraphPlanner.LegacyBundleName("Assets/Resources/Ships/Boat.prefab") == "assets$resources$ships$boat.prefab.assets", "legacy path encoding golden value");
            Check(ABGraphPlanner.RuntimeBundleName("assets$resources$ships$boat.prefab.assets") == "da59f8ba49aaab40de896e5af08aa5b4", "legacy ASCII filename-without-extension MD5 golden value");
            Check(ABGraphPlanner.RuntimeBundleName("AssetBundles.xml") == "AssetBundles.xml", "legacy index filename stays literal");
            Check(ABGraphPlanner.LegacyBundleName("Assets/@A/_B.txt") == "assets$@a$_b.txt.assets", "at and underscore remain ordinary filename characters");
            foreach (var invalid in new[] { "", "../escape", "A//B", "CON", "C:/outside", "a*b", new string('x', 260) })
            {
                bool rejected = false; try { ABGraphPlanner.LegacyBundleName(invalid); } catch (InvalidOperationException) { rejected = true; }
                Check(rejected, "unsafe legacy filename rejected: " + invalid);
            }
            string root = "Assets/ABCollisionFixture"; Directory.CreateDirectory(root);
            File.WriteAllText(root + "/a.txt", "a"); File.WriteAllText(root + "/b.txt", "b");
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            foreach (var pair in new[] { new[] { "A/B", "A$B" } })
            {
                var graph = Graph(root + "/a.txt");
                try
                {
                    graph.nodes[1].packMode = PackMode.Together; graph.nodes[1].customBundleName = true; graph.nodes[1].bundleName = pair[0];
                    var source = graph.Add(BuildNodeKind.Source, Vector2.zero); source.sourceGuids.Add(AssetDatabase.AssetPathToGUID(root + "/b.txt"));
                    var pack = graph.Add(BuildNodeKind.Pack, Vector2.zero); pack.packMode = PackMode.Together; pack.customBundleName = true; pack.bundleName = pair[1];
                    graph.edges.Add(new BuildEdge(source.id, pack.id)); graph.edges.Add(new BuildEdge(pack.id, graph.nodes[2].id));
                    var plan = ABGraphPlanner.Evaluate(graph);
                    Check(!plan.Valid && plan.errors.Any(e => e.Contains("MD5 冲突")), "legacy path separator collision fails explicitly: " + pair[0]);
                }
                finally { UnityEngine.Object.DestroyImmediate(graph); }
            }
            var cnGraph = Graph(root + "/a.txt");
            try
            {
                cnGraph.nodes[1].packMode = PackMode.Together; cnGraph.nodes[1].customBundleName = true; cnGraph.nodes[1].bundleName = "甲";
                var source = cnGraph.Add(BuildNodeKind.Source, Vector2.zero); source.sourceGuids.Add(AssetDatabase.AssetPathToGUID(root + "/b.txt"));
                var pack = cnGraph.Add(BuildNodeKind.Pack, Vector2.zero); pack.packMode = PackMode.Together; pack.customBundleName = true; pack.bundleName = "乙";
                cnGraph.edges.Add(new BuildEdge(source.id, pack.id)); cnGraph.edges.Add(new BuildEdge(pack.id, cnGraph.nodes[2].id));
                var cnPlan = ABGraphPlanner.Evaluate(cnGraph);
                Check(cnPlan.Valid && ABGraphPlanner.RuntimeBundleName(cnPlan.bundles[0].name) != ABGraphPlanner.RuntimeBundleName(cnPlan.bundles[1].name),
                    "non-ASCII Chinese bundle names produce distinct UTF-8 filename MD5s without colliding");
            }
            finally { UnityEngine.Object.DestroyImmediate(cnGraph); }
        }
        public static void RunConnections()
        {
            string project = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            if (!Path.GetFileName(project).StartsWith("ABGraphValidation-", StringComparison.Ordinal)) throw new InvalidOperationException("Use the isolated validation project.");
            ABBuildGraphWindow window = null;
            ABBuildGraph graph = null;
            try
            {
                checks.Clear();
                graph = Graph(); window = ABBuildGraphWindow.Open(); window.SetGraph(graph);
                var type = typeof(ABBuildGraphWindow);
                var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                var disconnect = type.GetMethod("Disconnect", flags);
                var connect = type.GetMethod("Connect", flags);
                var pending = type.GetField("connecting", flags);
                Check(graph.edges.Count == 2, "default graph has two persistent connections");
                Check(window.wantsMouseMove, "pending line receives mouse motion updates");
                Undo.IncrementCurrentGroup();
                pending.SetValue(window, graph.nodes[0].id);
                disconnect.Invoke(window, new object[] { graph.edges[0] }); Undo.FlushUndoRecordObjects();
                Check(graph.edges.Count == 1 && graph.edges[0].from == graph.nodes[1].id, "disconnect removes only selected edge");
                Check(pending.GetValue(window) == null, "disconnect clears temporary line");
                Undo.PerformUndo(); Check(graph.edges.Count == 2, "undo restores connection");
                Undo.PerformRedo(); Check(graph.edges.Count == 1, "redo removes connection");
                Undo.IncrementCurrentGroup();
                connect.Invoke(window, new object[] { graph.nodes[0].id, graph.nodes[1] }); Undo.FlushUndoRecordObjects();
                Check(graph.edges.Count == 2, "reconnect restores persistent edge");
                connect.Invoke(window, new object[] { graph.nodes[0].id, graph.nodes[1] });
                Check(graph.edges.Count == 2, "repeated connect does not duplicate line");
                foreach (float zoom in new[] { .55f, 1f, 1.5f })
                {
                    graph.pan = new Vector2(83, 37); graph.zoom = zoom;
                    var output = (Vector2)type.GetMethod("OutPort", flags).Invoke(window, new object[] { graph.nodes[0] });
                    var input = (Vector2)type.GetMethod("InPort", flags).Invoke(window, new object[] { graph.nodes[1] });
                    Check(Vector2.Distance(output, graph.pan + (graph.nodes[0].position + new Vector2(210, 46)) * zoom) < .01f &&
                        Vector2.Distance(input, graph.pan + (graph.nodes[1].position + new Vector2(0, 46)) * zoom) < .01f, "line endpoints follow pan/zoom " + zoom);
                }
                pending.SetValue(window, graph.nodes[0].id); window.SetGraph(graph);
                Check(pending.GetValue(window) == null, "switching graph clears pending line");
                CheckPackOutputs(window, graph);
                pending.SetValue(window, graph.nodes[0].id);
                type.GetField("selectedNode", flags).SetValue(window, graph.nodes[1].id);
                type.GetMethod("DeleteSelected", flags).Invoke(window, null);
                Check(graph.edges.Count == 0 && pending.GetValue(window) == null, "deleting middle node removes its connections and preview");
                File.WriteAllLines("Logs/ABGraphConnectionsReview.tsv", checks);
                Debug.Log("ABGraphConnectionsReview PASS: " + checks.Count);
                window.Close(); UnityEngine.Object.DestroyImmediate(graph); EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                File.WriteAllLines("Logs/ABGraphConnectionsReview.tsv", checks.Concat(new[] { "FAIL\t" + ex }));
                Debug.LogException(ex); if (window != null) window.Close(); if (graph != null) UnityEngine.Object.DestroyImmediate(graph); EditorApplication.Exit(1);
            }
        }
        static void CheckPackOutputs(ABBuildGraphWindow window, ABBuildGraph original)
        {
            var config = ScriptableObject.CreateInstance<ABBuildGraph>(); config.CreateDefault();
            try
            {
                window.SetGraph(config);
                string sourceId = config.nodes[0].id, packId = config.nodes[1].id, outputId = config.nodes[2].id;
                Check(window.PackOutputMenu(config.nodes[1]).GetItemCount() >= 2, "pack menu lists output and disconnect actions");
                Undo.IncrementCurrentGroup(); window.SetPackOutput(config, packId, null); Undo.FlushUndoRecordObjects();
                Check(config.edges.Count == 1 && config.edges[0].from == sourceId, "output selector disconnect preserves upstream rule");
                Undo.PerformUndo(); Check(config.edges.Count == 2, "output selection supports Undo");
                Undo.PerformRedo(); Check(config.edges.Count == 1, "output selection supports Redo");
                window.SetPackOutput(config, packId, null); Check(config.edges.Count == 1, "repeated disconnect is a no-op");
                window.SetPackOutput(config, packId, outputId); window.SetPackOutput(config, packId, outputId);
                Check(config.edges.Count == 2 && config.edges.Count(e => e.from == packId && e.to == outputId) == 1, "selecting output connects exactly once");
                var otherPack = config.Add(BuildNodeKind.Pack, new Vector2(900, 300));
                config.edges.Add(new BuildEdge(otherPack.id, outputId));
                var secondOutput = config.Add(BuildNodeKind.Output, new Vector2(1200, 0));
                window.SetPackOutput(config, packId, secondOutput.id);
                Check(config.edges.Count == 3 && config.edges.Any(e => e.from == packId && e.to == secondOutput.id) &&
                    config.edges.Any(e => e.from == otherPack.id && e.to == outputId) && config.edges.Any(e => e.from == sourceId && e.to == packId), "switch target changes only selected pack output");
                config.edges.Add(new BuildEdge(packId, outputId));
                window.SetPackOutput(config, packId, secondOutput.id);
                Check(config.edges.Count(e => e.from == packId) == 1, "selection replaces multiple old output links with chosen target");
                foreach (float zoom in new[] { .55f, 1f, 1.5f })
                {
                    config.zoom = zoom; config.pan = new Vector2(81, 40);
                    var port = config.pan + (config.nodes[1].position + new Vector2(210, 46)) * zoom;
                    Check(window.PackAtOutputMenu(port + Vector2.right * 6)?.id == packId, "right output port hit-test follows zoom " + zoom);
                }
                Check(window.PackAtOutputMenu(new Vector2(-100, -100)) == null, "blank space retains add-node context menu");
                int count = config.edges.Count;
                window.SetPackOutput(config, packId, sourceId); window.SetPackOutput(config, sourceId, outputId);
                Check(config.edges.Count == count, "selector rejects non-output targets and non-pack sources");
                config.nodes.Remove(secondOutput);
                window.SetPackOutput(config, packId, secondOutput.id);
                Check(config.edges.Count == count, "stale menu for deleted output cannot change connections");
                window.SetGraph(original); int originalCount = original.edges.Count;
                window.SetPackOutput(config, packId, null);
                Check(config.edges.Count == count && original.edges.Count == originalCount, "menu from previous graph cannot edit either configuration");
                window.SetGraph(config); config.nodes.RemoveAll(n => n.id == packId);
                window.SetPackOutput(config, packId, null);
                Check(config.edges.Count == count, "stale menu for deleted pack ignored");
                config.nodes.RemoveAll(n => n.kind == BuildNodeKind.Output);
                Check(window.PackOutputMenu(otherPack).GetItemCount() >= 2, "missing output menu gives disabled hint without creating nodes");
            }
            finally { window.SetGraph(original); UnityEngine.Object.DestroyImmediate(config); }
        }
        static ABBuildGraph Graph(params string[] paths)
        {
            var graph = ScriptableObject.CreateInstance<ABBuildGraph>(); graph.hideFlags = HideFlags.DontUnloadUnusedAsset; graph.CreateDefault(); graph.target = EditorUserBuildSettings.activeBuildTarget;
            graph.useProjectVersion = false; graph.releaseVersion = "1." + (++versionNumber).ToString("000");
            foreach (var path in paths) graph.nodes[0].sourceGuids.Add(AssetDatabase.AssetPathToGUID(path));
            return graph;
        }
        public static void Run()
        {
            string project = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            if (!Path.GetFileName(project).StartsWith("ABGraphValidation-", StringComparison.Ordinal)) throw new InvalidOperationException("Run only in the dedicated isolated validation project.");
            try
            {
                ReviewGroupNames();
                ReviewLegacyNaming();
                var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                fixture = "Assets/ABGraphFixture_" + Guid.NewGuid().ToString("N");
                Directory.CreateDirectory(fixture + "/@Ships/_Nested"); Directory.CreateDirectory(fixture + "/Other");
                File.WriteAllText(fixture + "/@Ships/ship@idle.txt", "ship text");
                File.WriteAllText(fixture + "/@Ships/_Nested/_weather.txt", "weather text");
                File.WriteAllText(fixture + "/Other/ship@idle.txt", "duplicate basename");
                File.WriteAllText(fixture + "/Test.shader", "Shader \"ABGraph/Test\" { Properties { _MainTex (\"Texture\", 2D) = \"white\" {} } SubShader { Pass {} } }");
                var texture = new Texture2D(2, 2); texture.SetPixels(new[] { Color.red, Color.green, Color.blue, Color.white }); texture.Apply();
                File.WriteAllBytes(fixture + "/Shared.png", texture.EncodeToPNG()); UnityEngine.Object.DestroyImmediate(texture);
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                var material = new Material(AssetDatabase.LoadAssetAtPath<Shader>(fixture + "/Test.shader"));
                material.mainTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(fixture + "/Shared.png"); AssetDatabase.CreateAsset(material, fixture + "/Shared.mat");
                foreach (var name in new[] { "BoatA", "BoatB" })
                {
                    var go = GameObject.CreatePrimitive(PrimitiveType.Quad); go.name = name;
                    go.GetComponent<Renderer>().sharedMaterial = material;
                    if (name == "BoatA") go.AddComponent(AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("ReviewCodeConsumer")).First(t => t != null));
                    PrefabUtility.SaveAsPrefabAsset(go, fixture + "/" + name + ".prefab"); UnityEngine.Object.DestroyImmediate(go);
                }
                AssetDatabase.SaveAssets();

                var graph = Graph(fixture + "/@Ships");
                var plan = ABGraphPlanner.Evaluate(graph);
                Check(plan.Valid && plan.bundles.Count == 2, "@ and _ names do not change single-file packing");
                graph.nodes[0].recursive = false;
                Check(ABGraphPlanner.Evaluate(graph).bundles.Count == 1, "non-recursive source");
                graph.nodes[0].recursive = true; graph.nodes[1].packMode = PackMode.Together;
                plan = ABGraphPlanner.Evaluate(graph); Check(plan.Valid && plan.bundles.Count == 1, "explicit together group");
                graph.nodes[1].packMode = PackMode.PerDirectory;
                Check(ABGraphPlanner.Evaluate(graph).bundles.Count == 2, "explicit per-directory groups");
                var directGraph = Graph(fixture + "/@Ships");
                directGraph.nodes.RemoveAt(1); directGraph.edges.Clear(); directGraph.edges.Add(new BuildEdge(directGraph.nodes[0].id, directGraph.nodes[1].id));
                Check(ABGraphPlanner.Evaluate(directGraph).bundles.Count == 2, "source directly to output defaults to per-asset");
                directGraph.nodes[0].sourceGuids.Add("missing-guid"); Check(!ABGraphPlanner.Evaluate(directGraph).Valid, "missing GUID rejected"); UnityEngine.Object.DestroyImmediate(directGraph);
                var filter = graph.Add(BuildNodeKind.Filter, Vector2.zero); filter.includePattern = "*Nested/*"; filter.extensions = "txt";
                graph.edges.RemoveAt(0); graph.edges.Add(new BuildEdge(graph.nodes[0].id, filter.id)); graph.edges.Add(new BuildEdge(filter.id, graph.nodes[1].id));
                Check(ABGraphPlanner.Evaluate(graph).explicitAssets.Count == 1, "filter full path and extension");
                filter.excludePattern = "*weather*"; Check(!ABGraphPlanner.Evaluate(graph).Valid, "empty selection rejected"); filter.excludePattern = "";
                graph.edges.Add(new BuildEdge(filter.id, filter.id)); Check(!ABGraphPlanner.Evaluate(graph).Valid, "graph cycle rejected"); graph.edges.RemoveAt(graph.edges.Count - 1);
                UnityEngine.Object.DestroyImmediate(graph);

                graph = Graph(fixture + "/@Ships/ship@idle.txt", fixture + "/Other/ship@idle.txt"); graph.nodes[1].packMode = PackMode.Together;
                Check(ABGraphPlanner.Evaluate(graph).errors.Any(s => s.Contains("同名")), "same basename in a bundle rejected for existing loader");
                graph.nodes[1].packMode = PackMode.PerAsset; Check(ABGraphPlanner.Evaluate(graph).Valid, "same basename in different bundles permitted");
                var otherPack = graph.Add(BuildNodeKind.Pack, Vector2.zero);
                graph.edges.Add(new BuildEdge(graph.nodes[0].id, otherPack.id)); graph.edges.Add(new BuildEdge(otherPack.id, graph.nodes[2].id));
                Check(ABGraphPlanner.Evaluate(graph).errors.Any(s => s.Contains("重复命中")), "overlapping rule ownership rejected");
                graph.edges.RemoveAll(e => e.from == otherPack.id || e.to == otherPack.id); graph.nodes.Remove(otherPack);
                var duplicateEdge = graph.edges[0]; graph.edges.Add(new BuildEdge(duplicateEdge.from, duplicateEdge.to));
                Check(!ABGraphPlanner.Evaluate(graph).Valid, "duplicate graph edge rejected"); UnityEngine.Object.DestroyImmediate(graph);

                graph = Graph(fixture + "/BoatA.prefab", fixture + "/BoatB.prefab", fixture + "/@Ships/ship@idle.txt");
                plan = ABGraphPlanner.Evaluate(graph);
                Check(plan.Valid && plan.assetOwners.Count == 6, "closure: two prefabs + text + shared material/texture/shader");
                string materialOwner = plan.assetOwners[fixture + "/Shared.mat"];
                Check(plan.bundles.Count(b => b.dependencies.Contains(materialOwner)) == 2, "shared material has one owner and two reverse references");
                Check(!plan.explicitAssets.Contains(fixture + "/Shared.png"), "implicit dependency is distinguished from input");
                var cyclePlan = new BuildPlan();
                var cycleA = new PlannedBundle { name = "a", label = "A" }; var cycleB = new PlannedBundle { name = "b", label = "B" };
                cycleA.dependencies.Add("b"); cycleB.dependencies.Add("a"); cyclePlan.bundles.Add(cycleA); cyclePlan.bundles.Add(cycleB);
                ABGraphPlanner.ValidateDependencyCycles(cyclePlan); Check(cyclePlan.errors.Count > 0, "cyclic AB dependencies rejected");
                bool cancelled = false;
                try { ABGraphPlanner.Evaluate(graph, _ => throw new OperationCanceledException()); } catch (OperationCanceledException) { cancelled = true; }
                Check(cancelled, "scan can be cancelled without constructing bundles");
                string layout = string.Join(";", plan.bundles.Select(b => b.name)); graph.nodes.Reverse(); graph.edges.Reverse();
                Check(layout == string.Join(";", ABGraphPlanner.Evaluate(graph).bundles.Select(b => b.name)), "deterministic ownership independent of node list order");
                graph.nodes.Reverse(); graph.edges.Reverse();
                var tree = new ABDependencyTree(new TreeViewState()); tree.SetPlan(plan, false, null);
                Check(tree.VisibleRowCount > 0 && tree.VisibleRowCount < 10, "dependency tree initially lazy"); tree.ExpandAll();
                Check(tree.VisibleRowCount > 3 && tree.VisibleRowCount < 30, "dependency tree expanded"); tree.SetPlan(plan, true, materialOwner); tree.ExpandAll();
                Check(tree.VisibleRowCount == 3, "reverse dependency tree material -> two boats");
                bool refused = false; try { ABGraphBuilder.ValidateOutputRoot("Assets/StreamingAssets"); } catch (InvalidOperationException) { refused = true; }
                Check(refused, "output guard protects formal StreamingAssets");
                refused = false; try { ABGraphBuilder.ValidateOutputRoot("BuildOutput/../Assets"); } catch (InvalidOperationException) { refused = true; }
                Check(refused, "output traversal guard");
                Check(ABGraphBuilder.ValidateOutputRoot("outPath") == Path.Combine(project, "outPath"), "legacy output root accepted without extra directory");
                Check(ABGraphBuilder.ValidateOutputRoot("outPath/ResourceManagerAB") == Path.Combine(project, "outPath"), "previous tool default upgrades to legacy root");
                Check(ABOutputLayout.UpgradeOldDefault("outPath/MyRelease") == "outPath/MyRelease", "custom output path preserved");
                ABOutputLayout.ParseProjectVersion("", out var currentVersion, out var previousVersion);
                Check(currentVersion == "1.000" && previousVersion == "1.000", "legacy missing/empty version fallback");
                ABOutputLayout.ParseProjectVersion("2.015", out currentVersion, out previousVersion);
                Check(currentVersion == "2.015" && previousVersion == "2.015", "legacy single version applies to current and previous");
                File.WriteAllText(Path.Combine(project, "buildVersion.cfg"), "3.021;3.020");
                graph.useProjectVersion = true;
                var configLayout = ABOutputLayout.Resolve(graph);
                Check(configLayout.version == "3.021" && configLayout.lastVersion == "3.020", "project buildVersion.cfg overrides manual version by default");
                graph.useProjectVersion = false;
                foreach (var invalid in new[] { "../Assets", "1/2", "CON", "nul.txt", "Proj", "Win_Build", "version.txt", "1;2", "1." })
                {
                    refused = false; try { ABOutputLayout.ValidateVersion(invalid); } catch (InvalidOperationException) { refused = true; }
                    Check(refused, "unsafe/reserved version rejected: " + invalid);
                }

                EditorSceneManager.SaveScene(scene, fixture + "/OnlyScene.unity");
                var sceneGraph = Graph(fixture + "/OnlyScene.unity", fixture + "/@Ships/ship@idle.txt"); sceneGraph.nodes[1].packMode = PackMode.Together;
                Check(ABGraphPlanner.Evaluate(sceneGraph).errors.Any(s => s.Contains("场景不能")), "scene and ordinary asset mixed bundle rejected");
                sceneGraph.nodes[0].sourceGuids.RemoveAt(1);
                Check(ABGraphPlanner.Evaluate(sceneGraph).Valid, "explicit scene does not depend on old build-settings selection");

                Directory.CreateDirectory(fixture + "/Editor"); AssetDatabase.Refresh();
                AssetDatabase.CreateAsset(graph, fixture + "/Editor/TestGraph.asset"); AssetDatabase.SaveAssets();
                string graphPath = AssetDatabase.GetAssetPath(graph); graph = AssetDatabase.LoadAssetAtPath<ABBuildGraph>(graphPath);
                Check(ABGraphPlanner.Evaluate(graph).Valid, "configuration asset persisted");
                Undo.RecordObject(graph, "Review pack mode"); graph.nodes[1].packMode = PackMode.Together; Undo.FlushUndoRecordObjects();
                Undo.PerformUndo(); Check(graph.nodes[1].packMode == PackMode.PerAsset, "serialized graph supports Undo");
                Undo.PerformRedo(); Check(graph.nodes[1].packMode == PackMode.Together, "serialized graph supports Redo");
                graph.nodes[1].packMode = PackMode.PerAsset;
                var tags = plan.assetOwners.Keys.ToDictionary(p => p, p => AssetImporter.GetAtPath(p).assetBundleName);
                plan = ABGraphBuilder.Build(graph);
                Check(plan.Valid && plan.actualDependencies, "real LZ4 bundle build and Manifest dependencies");
                Check(plan.cdnDirectory == Path.Combine(project, "outPath", graph.releaseVersion), "CDN exactly outPath/version without platform or timestamp");
                Check(plan.manifestDirectory == Path.Combine(project, "outPath", ".manifest_" + graph.releaseVersion), "legacy manifest directory location");
                Check(ABOutputLayout.Resolve(graph).OwnsBuildDirectory(plan.buildDirectory) && plan.buildDirectory.StartsWith(Path.Combine(project, "Library") + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase), "intermediates and diagnostics are in isolated Library cache");
                Check(Directory.GetDirectories(plan.manifestDirectory).Length == 0 && Directory.GetFiles(plan.manifestDirectory).Length > 0 && Directory.GetFiles(plan.manifestDirectory).All(p => p.EndsWith(".manifest", StringComparison.Ordinal)), "manifest directory contains only flat .manifest text files, no AB or reports");
                Check(plan.bundles.All(b0 => File.Exists(Path.Combine(plan.manifestDirectory, b0.name + ".manifest"))) && File.Exists(Path.Combine(plan.manifestDirectory, "Bundles.manifest")), "legacy logical bundle manifests and stripping root manifest retained");
                string publishedVersion = File.ReadAllText(Path.Combine(plan.outputRoot, "version.txt"));
                Check(publishedVersion == File.ReadAllText(Path.Combine(plan.cdnDirectory, "version.txt")), "root version pointer matches fully published version directory");
                graph.incrementalBundles = false;
                refused = false; try { ABGraphBuilder.Build(graph); } catch (InvalidOperationException) { refused = true; }
                Check(refused && File.ReadAllText(Path.Combine(plan.outputRoot, "version.txt")) == publishedVersion, "non-incremental same-version rebuild refused without modifying output");
                graph.incrementalBundles = true;
                plan = ABGraphBuilder.Build(graph);
                Check(File.ReadAllText(Path.Combine(plan.outputRoot, "version.txt")) == publishedVersion, "incremental same-version rebuild succeeds and updates manifest cleanly");
                Check(tags.All(t => AssetImporter.GetAtPath(t.Key).assetBundleName == t.Value), "Importer bundle tags unchanged");
                Check(Directory.GetDirectories("Assets", "ABGraphBuildTemp_*").Length == 0, "temporary index assets cleaned up");
                Check(File.Exists(Path.Combine(plan.builtDirectory, "AssetBundles.xml")), "legacy index AB emitted");
                Check(File.Exists(Path.Combine(plan.builtDirectory, "version.txt")), "version and file-list emitted");
                AutoUpdate.AutoUpdateMgr.GetResVer(File.ReadAllText(Path.Combine(plan.builtDirectory, "version.txt")), out var resourceVersion, out var listHash, out var zipHash);
                Check(resourceVersion == graph.releaseVersion && listHash.Length == 32, "unchanged version parser accepts output");
                var fileList = new ResListFile(); Check(fileList.LoadFromFile(Path.Combine(plan.builtDirectory, listHash + ".txt")), "unchanged file-list parser accepts output");
                Check(!string.IsNullOrEmpty(fileList.GetFileContentMd5("AssetBundles.xml")), "file list contains index content hash");
                string cdn = plan.cdnDirectory;
                foreach (string name in plan.bundles.Select(p => p.name).Concat(new[] { "AssetBundles.xml" }))
                {
                    string runtimeName = ABGraphPlanner.RuntimeBundleName(name);
                    string hash = fileList.GetFileContentMd5(runtimeName);
                    Check(File.Exists(Path.Combine(plan.builtDirectory, runtimeName)) && ABGraphBuilder.ContentMd5(Path.Combine(plan.builtDirectory, runtimeName)) == hash, "runtime file uses legacy filename MD5: " + name);
                    Check(File.Exists(Path.Combine(cdn, hash)) && ABGraphBuilder.ContentMd5(Path.Combine(cdn, hash)) == hash, "CDN content hash file " + name);
                }
                var index = AssetBundle.LoadFromFile(Path.Combine(plan.builtDirectory, "AssetBundles.xml"));
                Check(index != null, "index bundle loads"); var text = index.LoadAsset<TextAsset>("AssetBundles.xml"); Check(text != null, "legacy index asset basename");
                using (var stream = new MemoryStream(text.bytes))
                {
                    var head = DependBinaryFile.LoadFileHeader(stream); Check(DependBinaryFile.CheckFileHeader(head) && head.abFileCount == plan.bundles.Count, "unmodified runtime index parser");
                    for (int i = 0; i < head.abFileCount; i++)
                    {
                        var b = DependBinaryFile.LoadABFileHeader(stream); Check(b.compressType == 2 && b.subFileCount > 0, "LZ4 entry " + i);
                        Check(b.abFileName == ABGraphPlanner.RuntimeBundleName(plan.bundles[i].name), "index uses legacy runtime filename MD5 " + i);
                        for (int j = 0; j < b.subFileCount; j++) Check(!DependBinaryFile.LoadSubInfo(stream).fileName.StartsWith("Assets/"), "existing Assets-relative address");
                        for (int j = 0; j < b.dependFileCount; j++)
                        {
                            var dependency = DependBinaryFile.LoadDependInfo(stream);
                            Check(dependency.refCount == 1 && File.Exists(Path.Combine(plan.builtDirectory, dependency.abFileName)), "direct dependency MD5 and reference count");
                        }
                    }
                    Check(stream.Position == stream.Length, "index fully consumed");
                }
                index.Unload(true);
                string runtimeDir = "Assets/StreamingAssets/Windows";
                Check(!Directory.Exists(runtimeDir), "isolated runtime deployment has no existing assets"); Directory.CreateDirectory(runtimeDir);
                foreach (var file in Directory.GetFiles(plan.builtDirectory)) File.Copy(file, Path.Combine(runtimeDir, Path.GetFileName(file)), false);
                bool loaded = false; var manager = ResourceMgr.Instance;
                manager.LoadConfigs(ok => loaded = ok);
                Check(loaded, "UNCHANGED ResourceMgr.LoadConfigs succeeds");
                var loadedText = manager.LoadTextAsset(ABGraphPlanner.Address(fixture + "/@Ships/ship@idle.txt"), ResourceCacheType.rctRefAdd);
                Check(loadedText != null && loadedText.text == "ship text", "UNCHANGED ResourceMgr text loading @ filename");
                var a = manager.Load<GameObject>(ABGraphPlanner.Address(fixture + "/BoatA.prefab"), ResourceCacheType.rctRefAdd);
                var bPrefab = manager.Load<GameObject>(ABGraphPlanner.Address(fixture + "/BoatB.prefab"), ResourceCacheType.rctRefAdd);
                Check(a != null && bPrefab != null, "UNCHANGED ResourceMgr prefab loading");
                Check(a.GetComponent<Renderer>().sharedMaterial == bPrefab.GetComponent<Renderer>().sharedMaterial, "shared material identity across bundles");
                Check(a.GetComponent<Renderer>().sharedMaterial.mainTexture != null, "transitive texture dependency loaded");
                var cacheA = AssetCacheManager.Instance.FindOrgObjCache(a); var cacheB = AssetCacheManager.Instance.FindOrgObjCache(bPrefab);
                int countA = cacheA.RefCount, countB = cacheB.RefCount;
                manager.DestroyObject(a); manager.DestroyObject(bPrefab); manager.DestroyObject(loadedText);
                Check(cacheA.RefCount == countA - 1 && cacheB.RefCount == countB - 1, "UNCHANGED ResourceMgr release decrements retain count");
                AssetCacheManager.Instance.AutoUpdateClear(true);
                Check(AssetCacheManager.Instance.AllBunldeCnt == 0, "existing runtime cache cleanup releases all test bundles");
                // The existing cleanup may unload unreferenced editor assets too.
                graph = AssetDatabase.LoadAssetAtPath<ABBuildGraph>(graphPath);
                graph.hideFlags |= HideFlags.DontUnloadUnusedAsset;
                if (sceneGraph == null) sceneGraph = Graph(fixture + "/OnlyScene.unity");

                foreach (var compression in new[] { BundleCompression.Uncompressed, BundleCompression.Lzma })
                {
                    graph.compression = compression; graph.nodes[1].packMode = PackMode.Together;
                    graph.releaseVersion = "2." + ((int)compression).ToString("000");
                    var grouped = ABGraphBuilder.Build(graph);
                    Check(File.ReadAllText(Path.Combine(plan.cdnDirectory, "version.txt")) == publishedVersion, "publishing another version preserves old version " + compression);
                    Check(File.ReadAllText(Path.Combine(grouped.outputRoot, "version.txt")) == File.ReadAllText(Path.Combine(grouped.cdnDirectory, "version.txt")), "new version atomically replaces root pointer " + compression);
                    Check(grouped.Valid && grouped.bundles.Count == 4, "actual grouped build " + compression);
                    var opened = new Dictionary<string, AssetBundle>();
                    foreach (var bundle in grouped.bundles) LoadBundle(bundle.name, grouped, opened);
                    string owning = grouped.assetOwners[fixture + "/BoatA.prefab"];
                    Check(opened[owning].LoadAsset<GameObject>("BoatA.prefab") != null && opened[owning].LoadAsset<GameObject>("BoatB.prefab") != null, "same bundle basename loads two prefabs " + compression);
                    Check(opened[owning].LoadAsset<TextAsset>("ship@idle.txt").text == "ship text", "same bundle text loading " + compression);
                    foreach (var bundle in opened.Values) bundle.Unload(true);
                }
                var sceneBuild = ABGraphBuilder.Build(sceneGraph);
                string scenePath = fixture + "/OnlyScene.unity";
                string sceneBundleName = scenePath.ToLowerInvariant().Replace('/', '$') + ".assets";
                Check(sceneBuild.bundles.Single().name == sceneBundleName, "scene bundle name retains its full path");
                var sceneIndex = AssetBundle.LoadFromFile(Path.Combine(sceneBuild.builtDirectory, "AssetBundles.xml"));
                try
                {
                    using (var stream = new MemoryStream(sceneIndex.LoadAsset<TextAsset>("AssetBundles.xml").bytes))
                    {
                        Check(DependBinaryFile.LoadFileHeader(stream).abFileCount == 1, "one scene bundle in runtime index");
                        var header = DependBinaryFile.LoadABFileHeader(stream);
                        Check(header.isScene && header.isMainAsset && header.subFileCount == 1, "one main scene asset in runtime index");
                        Check(header.abFileName == ABGraphPlanner.RuntimeBundleName(sceneBundleName), "published scene header uses the full-path bundle identity");
                        Check(DependBinaryFile.LoadSubInfo(stream).fileName == "onlyscene.unity", "scene is indexed by its runtime short name");
                    }
                    Check(ABGraphPlanner.Address("Assets/Levels/OnlyScene.scene") == "onlyscene.scene", "Tuanjie scene short name");
                }
                finally { sceneIndex.Unload(true); }
                var sceneBundle = AssetBundle.LoadFromFile(Path.Combine(sceneBuild.builtDirectory, ABGraphPlanner.RuntimeBundleName(sceneBuild.bundles[0].name)));
                Check(sceneBundle != null && sceneBundle.GetAllScenePaths().SequenceEqual(new[] { scenePath }, StringComparer.OrdinalIgnoreCase), "scene bundle retains the full Unity asset path"); sceneBundle.Unload(true);
                UnityEngine.Object.DestroyImmediate(sceneGraph);
                graph.releaseVersion = plan.releaseVersion;
                var window = ABBuildGraphWindow.Open(); window.SetGraph(graph); window.Repaint(); window.Close();
                Check(true, "EditorWindow open/set graph/close");
                // Configure a real Player entry which validates the unchanged loader.
                var probeObject = new GameObject("Review Player Probe");
                var probeType = AppDomain.CurrentDomain.GetAssemblies().Select(a0 => a0.GetType("ReviewPlayerProbe")).First(t => t != null);
                var probe = probeObject.AddComponent(probeType);
                probeType.GetField("textAddress").SetValue(probe, ABGraphPlanner.Address(fixture + "/@Ships/ship@idle.txt"));
                probeType.GetField("boatA").SetValue(probe, ABGraphPlanner.Address(fixture + "/BoatA.prefab"));
                probeType.GetField("boatB").SetValue(probe, ABGraphPlanner.Address(fixture + "/BoatB.prefab"));
                EditorSceneManager.SaveScene(scene, fixture + "/OnlyScene.unity");
                graph.playerSceneGuids.Add(AssetDatabase.AssetPathToGUID(fixture + "/OnlyScene.unity"));
                Check(graph.playerCopyGuids.Count == 0, "Player code test starts with no manually selected code directories");
                graph.excludedCopyPaths.Add("Assets/CodeCopyFixtures/Unused");
                graph.excludedCopyPaths.Add("Assets/CodeCopyFixtures/Optional");
                if (Directory.Exists("Assets/HD2DMapDemo")) graph.excludedCopyPaths.Add("Assets/HD2DMapDemo");
                var packageJson = new ABPackageManifest("{\"name\":\"test\",\"dependencies\":{\"one\":\"file:../a\\\\b\",\"two\":\"1.0\"},\"scopedRegistries\":[{\"url\":\"https://example.invalid\"}]}");
                packageJson.dependencies.Remove("two");
                var packageAgain = new ABPackageManifest(packageJson.Render());
                Check(packageAgain.dependencies.Count == 1 && packageAgain.dependencies["one"] == "file:../a\\b" && packageJson.Render().Contains("scopedRegistries"), "package editing preserves paths and unrelated manifest fields");
                var copy = ABProjectPublisher.Preview(graph);
                Check(copy.Valid, "selective Player copy plan: " + string.Join(";", copy.errors));
                Check(!copy.files.Any(f => f.relative.Contains("/BuildGraph/") || f.relative.Contains("/Res/Editor/")), "ignored tool and legacy editor directories not copied");
                Check(!copy.files.Any(f => f.relative.EndsWith("BoatA.prefab") || f.relative.EndsWith("Shared.png")), "AB source assets not copied into Proj");
                Check(copy.files.Any(f => f.relative == "Assets/ReviewPlayerProbe.cs"), "scene script dependency included");
                Check(copy.files.Any(f => f.relative.StartsWith("Packages/com.unity.burst/.Runtime/", StringComparison.Ordinal)), "required hidden package payload preserved (Burst .Runtime)");
                graph.excludedCopyPaths.Add("Assets/ReviewPlayerProbe.cs");
                Check(!ABProjectPublisher.Preview(graph).Valid, "excluded required dependency rejected instead of silently copied");
                graph.excludedCopyPaths.RemoveAt(graph.excludedCopyPaths.Count - 1);
                graph.excludedPackageNames.Add("com.unity.mathematics");
                Check(!ABProjectPublisher.Preview(graph).Valid, "excluding a required transitive package is rejected");
                graph.excludedPackageNames.Clear();
                var markerObject = new GameObject("AB-only code");
                markerObject.AddComponent(AppDomain.CurrentDomain.GetAssemblies().Select(a0 => a0.GetType("ReviewABMarker")).First(t => t != null));
                PrefabUtility.SaveAsPrefabAsset(markerObject, fixture + "/ABOnlyCode.prefab"); UnityEngine.Object.DestroyImmediate(markerObject);
                string markerPrefab = AssetDatabase.AssetPathToGUID(fixture + "/ABOnlyCode.prefab"), markerScript = AssetDatabase.AssetPathToGUID("Assets/ReviewABMarker.cs");
                graph.nodes[0].sourceGuids.Add(markerPrefab);
                var automaticMarker = ABProjectPublisher.Preview(graph);
                Check(automaticMarker.Valid && automaticMarker.files.Any(f => f.relative == "Assets/ReviewABMarker.cs"), "AB-only runtime code automatically collected without selecting source directory");
                graph.playerCopyGuids.Add(markerScript);
                Check(ABProjectPublisher.Preview(graph).Valid, "explicit AB-only script copy resolves error");
                graph.nodes[0].sourceGuids.Remove(markerPrefab); graph.playerCopyGuids.Remove(markerScript);
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                graph.playerCopyGuids.Add(AssetDatabase.AssetPathToGUID("Assets/StreamingAssets"));
                Check(!ABProjectPublisher.Preview(graph).files.Any(f => f.relative.StartsWith("Assets/StreamingAssets/Windows/", StringComparison.Ordinal)), "old platform AB is not copied even when StreamingAssets selected");
                graph.playerCopyGuids.RemoveAt(graph.playerCopyGuids.Count - 1);
                ReviewAutomaticCode(graph, copy);
                string staged = ABProjectPublisher.Stage(graph, copy, plan);
                Check(staged == Path.Combine(plan.outputRoot, "Proj"), "generated project is fixed outPath/Proj, not inside version or batch");
                Check(File.ReadAllText(Path.Combine(staged, "buildVersion.cfg")) == plan.releaseVersion + ";" + plan.releaseVersion, "generated project preserves selected build version");
                Check(!Directory.Exists(Path.Combine(staged, "Library")) && !Directory.Exists(Path.Combine(staged, "Assets/3rd/ResLib/BuildGraph")), "no cache/tool directories in staged Proj");
                Check(File.Exists(Path.Combine(staged, "Assets/StreamingAssets/Windows/AssetBundles.xml")), "generated Proj contains runtime AB");
                Check(File.ReadAllText(Path.Combine(staged, "ABBuildReports.txt")) == plan.buildDirectory, "generated Proj points to current build reports in Library");
                refused = false; try { ABProjectPublisher.Stage(graph, copy, plan); } catch (InvalidOperationException) { refused = true; }
                Check(refused, "existing Proj cannot be overwritten");
                File.WriteAllText("Logs/StagedProject.txt", staged);
                StageExcludedCodeFailure(graph);
                File.WriteAllLines("Logs/ABGraphReview.tsv", checks);
                Debug.Log("ABGraphReview PASS: " + checks.Count); EditorApplication.Exit(0);
            }
            catch (Exception ex)
            { File.WriteAllLines("Logs/ABGraphReview.tsv", checks.Concat(new[] { "FAIL\t" + ex })); Debug.LogException(ex); EditorApplication.Exit(1); }
        }
        static void LoadBundle(string name, BuildPlan plan, Dictionary<string, AssetBundle> opened)
        {
            if (opened.ContainsKey(name)) return;
            foreach (var dep in plan.bundles.Find(b => b.name == name).dependencies) LoadBundle(dep, plan, opened);
            var bundle = AssetBundle.LoadFromFile(Path.Combine(plan.builtDirectory, ABGraphPlanner.RuntimeBundleName(name)));
            Check(bundle != null, "actual built bundle loads " + name); opened.Add(name, bundle);
        }
    }
}
