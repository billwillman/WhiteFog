using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace ResourceBuildGraph.Tests
{
    public static class ABPreviewReview
    {
        static readonly List<string> checks = new List<string>();
        static readonly List<string> timings = new List<string> { "mode\tpath\tms\tdirectoryQueries\ttypeQueries\tdependencyQueries\tcacheHits\tfileStats" };
        static void Check(bool value, string name) { if (!value) throw new InvalidOperationException(name); checks.Add("PASS\t" + name); }
        static string Canonical(BuildPlan p)
        {
            return string.Join("\n", p.bundles.Select(b => b.name + "|" + b.label + "|" + b.rule + "|" + b.scene + "|" + b.sourceBytes + "|" + string.Join(",", b.assets) + "|" + string.Join(",", b.dependencies))) +
                "\nOWNERS\n" + string.Join("\n", p.assetOwners.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => x.Key + "=" + x.Value)) +
                "\nCOUNTS\n" + string.Join("\n", p.nodeCounts.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => x.Key + "=" + x.Value)) +
                "\nEXPLICIT\n" + string.Join("\n", p.explicitAssets.OrderBy(x => x, StringComparer.Ordinal)) +
                "\nREASONS\n" + string.Join("\n", p.dependencyReasons) + "\nERRORS\n" + string.Join("\n", p.errors) + "\nWARNINGS\n" + string.Join("\n", p.warnings);
        }
        static void Pump(ABPreviewJob job)
        {
            var watch = Stopwatch.StartNew();
            while (!job.Done) { if (watch.Elapsed.TotalSeconds > 90) throw new TimeoutException(job.Message); job.Tick(6); Thread.Sleep(1); }
        }
        static BuildPlan RunJob(ABBuildGraph graph, ABPreviewCache cache, int workers)
        {
            using (var job = new ABPreviewJob(graph, cache, workers))
            { Pump(job); Check(!job.Cancelled && job.Result != null, "async job completed"); return job.Result; }
        }
        static void Timing(PackMode mode, string path, BuildPlan plan)
        {
            var m = plan.previewMetrics;
            timings.Add(mode + "\t" + path + "\t" + m.elapsedMilliseconds.ToString("F2", System.Globalization.CultureInfo.InvariantCulture) + "\t" + m.directoryQueries + "\t" + m.typeQueries + "\t" + m.dependencyQueries + "\t" + m.cacheHits + "\t" + m.fileStats);
        }
        public static void Run()
        {
            if (!Path.GetFileName(Path.GetFullPath(Path.Combine(Application.dataPath, ".."))).StartsWith("ABGraphValidation-", StringComparison.Ordinal)) throw new InvalidOperationException("Use the isolated validation project.");
            ABBuildGraph graph = null;
            try
            {
                const string root = "Assets/PreviewFixture", source = root + "/Input", shared = root + "/Shared";
                Directory.CreateDirectory(source + "/Nested"); Directory.CreateDirectory(shared);
                for (int i = 0; i < 1200; i++) File.WriteAllText(source + (i % 2 == 0 ? "/Nested" : "") + "/Text" + i + ".txt", "resource " + i);
                File.WriteAllText(source + "/skip_ignored.txt", "not in build");
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                var texture = new Texture2D(2, 2); AssetDatabase.CreateAsset(texture, shared + "/SharedTexture.asset");
                var material = new Material(Shader.Find("Standard")) { mainTexture = texture }; AssetDatabase.CreateAsset(material, shared + "/SharedMaterial.mat");
                var obj = GameObject.CreatePrimitive(PrimitiveType.Cube); obj.GetComponent<Renderer>().sharedMaterial = material;
                for (int i = 0; i < 128; i++) PrefabUtility.SaveAsPrefabAsset(obj, source + "/Ship" + i + ".prefab");
                UnityEngine.Object.DestroyImmediate(obj); AssetDatabase.SaveAssets(); AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                graph = ScriptableObject.CreateInstance<ABBuildGraph>(); graph.CreateDefault();
                graph.nodes[0].sourceGuids.Add(AssetDatabase.AssetPathToGUID(source));
                graph.nodes[0].sourceGuids.Add(AssetDatabase.AssetPathToGUID(source));
                var pack = graph.nodes[1]; var filter = graph.Add(BuildNodeKind.Filter, Vector2.zero);
                filter.includePattern = "*.txt;*.prefab"; filter.excludePattern = "*/skip_*"; filter.extensions = "txt,prefab";
                graph.edges.RemoveAt(0); graph.edges.Add(new BuildEdge(graph.nodes[0].id, filter.id)); graph.edges.Add(new BuildEdge(filter.id, pack.id));
                var baseline = typeof(ABPreviewReview).Assembly.GetType("ResourceBuildGraph.ABPreviewBaselinePlanner")?.GetMethod("Evaluate");
                foreach (PackMode mode in Enum.GetValues(typeof(PackMode)))
                {
                    pack.packMode = mode; var cache = new ABPreviewCache();
                    var fresh = RunJob(graph, cache, 4); Timing(mode, "async-cold-4", fresh);
                    Check(fresh.Valid && fresh.explicitAssets.Count == 1328 && fresh.assetOwners.Count == 1330, mode + " complete fixture and shared dependencies: " + string.Join(";", fresh.errors));
                    Check(fresh.previewMetrics.directoryQueries == 1, mode + " duplicate input directory queried once");
                    Check(fresh.previewMetrics.dependencyQueries == 1330, mode + " unique dependency queried once");
                    Check(fresh.bundles.Count(b => b.assets.Contains(shared + "/SharedMaterial.mat")) == 1, mode + " shared material has one owner");
                    var warm = RunJob(graph, cache, 4); Timing(mode, "async-warm-4", warm);
                    Check(Canonical(fresh) == Canonical(warm), mode + " cached plan identical including ordering");
                    Check(warm.previewMetrics.directoryQueries + warm.previewMetrics.guidQueries + warm.previewMetrics.typeQueries + warm.previewMetrics.dependencyQueries == 0 && warm.previewMetrics.cacheHits > 0, mode + " unchanged preview zero AssetDatabase queries");
                    Check(warm.previewMetrics.fileStats == 1330, mode + " file sizes refreshed");
                    var one = RunJob(graph, null, 1); Timing(mode, "async-fresh-1", one);
                    Check(Canonical(fresh) == Canonical(one), mode + " one and four workers identical");
                    var full = ABGraphPlanner.Evaluate(graph); Timing(mode, "sync-full-4", full);
                    Check(Canonical(fresh) == Canonical(full) && full.previewMetrics.dependencyQueries == 1330, mode + " build fresh and identical");
                    if (baseline != null)
                    {
                        var watch = Stopwatch.StartNew(); var old = (BuildPlan)baseline.Invoke(null, new object[] { graph, null }); watch.Stop();
                        timings.Add(mode + "\tlegacy\t" + watch.Elapsed.TotalMilliseconds.ToString("F2", System.Globalization.CultureInfo.InvariantCulture));
                        Check(Canonical(old) == Canonical(fresh), mode + " exact legacy equivalence");
                    }
                    Check(cache.EstimatedBytes <= 16 * 1024 * 1024 && cache.Count <= 32768, mode + " retained metadata bounded");
                }
                var bounded = new ABPreviewCache(1024, 3);
                for (int i = 0; i < 100; i++) bounded.Add("key" + i, new string('x', 50));
                Check(bounded.Count <= 3 && bounded.EstimatedBytes <= 1024, "bounded FIFO eviction");
                bounded.Add("oversized", new string('x', 10000)); Check(!bounded.TryGet("oversized", out _), "oversized value not retained");
                bounded.Clear(); Check(bounded.Count == 0 && bounded.EstimatedBytes == 0, "manual cache release");
                var catalog = new ABPreviewCatalog(null, new ABPreviewMetrics());
                bool rejected = Task.Run(() => { try { catalog.Dependencies(source + "/Ship0.prefab"); return false; } catch (InvalidOperationException) { return true; } }).Result;
                Check(rejected, "background AssetDatabase access rejected before native call");
                foreach (var phase in new[] { ABPreviewJob.Phase.Inputs, ABPreviewJob.Phase.Rules, ABPreviewJob.Phase.Dependencies, ABPreviewJob.Phase.Finish })
                    using (var job = new ABPreviewJob(graph, null, 4))
                    {
                        var watch = Stopwatch.StartNew();
                        while (!job.Done && job.CurrentPhase != phase && watch.Elapsed.TotalSeconds < 90) { job.Tick(1); Thread.Sleep(1); }
                        Check(job.CurrentPhase == phase, "reached cancel phase " + phase);
                        job.Cancel(); Pump(job); Check(job.Cancelled && job.Result == null, "cancel no partial result: " + phase);
                    }
                using (var job = new ABPreviewJob(graph, null, 4))
                {
                    graph.pan += Vector2.one; Check(job.Matches(graph), "viewport edit preserves snapshot");
                    string prior = filter.includePattern; filter.includePattern = "*.prefab";
                    Check(!job.Matches(graph), "semantic edit rejects snapshot"); filter.includePattern = prior;
                }
                var invalidationCache = new ABPreviewCache(); RunJob(graph, invalidationCache, 4);
                int generation = ABPreviewChanges.Generation;
                using (var job = new ABPreviewJob(graph, invalidationCache, 4))
                {
                    Check(string.IsNullOrEmpty(AssetDatabase.MoveAsset(shared + "/SharedMaterial.mat", shared + "/MovedMaterial.mat")), "move material");
                    AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                    Check(ABPreviewChanges.Generation != generation, "move invalidates generation");
                    Pump(job); Check(job.Cancelled && job.Result == null, "asset change cancels in-flight snapshot");
                }
                var moved = RunJob(graph, invalidationCache, 4);
                Check(moved.Valid && moved.assetOwners.ContainsKey(shared + "/MovedMaterial.mat") && !moved.assetOwners.ContainsKey(shared + "/SharedMaterial.mat"), "moved dependency no stale path");
                Check(moved.previewMetrics.dependencyQueries > 0, "move forces fresh dependency queries");
                AssetDatabase.DeleteAsset(source + "/Text1.txt"); AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                var deleted = RunJob(graph, invalidationCache, 4);
                Check(deleted.explicitAssets.Count == 1327 && !deleted.assetOwners.ContainsKey(source + "/Text1.txt"), "deleted source removed");
                Undo.FlushUndoRecordObjects(); generation = ABPreviewChanges.Generation;
                Undo.RecordObject(material, "Edit preview dependency"); material.color = Color.red; Undo.FlushUndoRecordObjects();
                Check(ABPreviewChanges.Generation != generation, "unsaved Inspector-style asset edit invalidates metadata");
                generation = ABPreviewChanges.Generation; Undo.PerformUndo();
                Check(ABPreviewChanges.Generation != generation, "asset Undo invalidates metadata");
                generation = ABPreviewChanges.Generation; Undo.RecordObject(graph, "Edit graph title"); graph.nodes[0].title = "renamed source"; Undo.FlushUndoRecordObjects();
                Check(ABPreviewChanges.Generation == generation, "graph-only edit preserves asset metadata cache");
                bool cancelled = false; try { ABGraphPlanner.Evaluate(graph, _ => throw new OperationCanceledException()); } catch (OperationCanceledException) { cancelled = true; }
                Check(cancelled, "blocking build cancellation preserved");
                Check(ABGraphPlanner.Evaluate(null).errors.Count == 1, "invalid input error");
                File.WriteAllLines("Logs/ABPreviewReview.tsv", checks); File.WriteAllLines("Logs/ABPreviewTiming.tsv", timings);
                Debug.Log("ABPreviewReview PASS: " + checks.Count); EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                File.WriteAllLines("Logs/ABPreviewReview.tsv", checks.Concat(new[] { "FAIL\t" + ex })); File.WriteAllLines("Logs/ABPreviewTiming.tsv", timings);
                Debug.LogException(ex); EditorApplication.Exit(1);
            }
            finally { if (graph != null) UnityEngine.Object.DestroyImmediate(graph); }
        }
    }
}
