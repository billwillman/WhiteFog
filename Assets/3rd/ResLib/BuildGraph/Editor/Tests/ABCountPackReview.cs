using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using UnityEditor;
using UnityEngine;

namespace ResourceBuildGraph.Tests
{
    public static class ABCountPackReview
    {
        static readonly List<string> checks = new List<string>();
        static readonly List<ABBuildGraph> graphs = new List<ABBuildGraph>();
        static double startAfter;
        const string Root = "Assets/CountFixture", Icons = Root + "/Icons";
        static void Check(bool value, string text)
        { if (!value) throw new InvalidOperationException(text); checks.Add("PASS\t" + text); }
        static ABBuildGraph Graph(bool recursive = false)
        {
            var graph = ScriptableObject.CreateInstance<ABBuildGraph>(); graphs.Add(graph); graph.CreateDefault();
            graph.nodes[0].sourceGuids.Add(AssetDatabase.AssetPathToGUID(Icons)); graph.nodes[0].recursive = recursive;
            graph.nodes[1].packMode = PackMode.ByCount; graph.nodes[1].assetsPerBundle = 10;
            return graph;
        }
        static BuildPlan Plan(ABBuildGraph graph)
        { var p = ABGraphPlanner.Evaluate(graph); Check(p.Valid, "valid plan: " + string.Join(";", p.errors)); return p; }
        static string Canonical(BuildPlan plan) => string.Join("\n", plan.bundles.Select(b => b.name + "|" + b.label + "|" + string.Join(",", b.assets)));
        static void Reject(Action action, string message)
        { bool rejected = false; try { action(); } catch (InvalidOperationException) { rejected = true; } Check(rejected, message); }
        static void VerifyBuilt(ABBuildGraph graph, BuildPlan preview, string version)
        {
            graph.target = EditorUserBuildSettings.activeBuildTarget; graph.useProjectVersion = false;
            graph.outputRoot = "BuildOutput/CountReview"; graph.releaseVersion = version; graph.incrementalBundles = false;
            var built = ABGraphBuilder.Build(graph, false);
            Check(built.actualDependencies && Canonical(preview) == Canonical(built), "real build matches preview " + version);
            foreach (var bundle in built.bundles)
            {
                var loaded = AssetBundle.LoadFromFile(Path.Combine(built.builtDirectory, ABGraphPlanner.RuntimeBundleName(bundle.name)));
                Check(loaded != null, "load generated AB " + bundle.label);
                try
                {
                    Check(loaded.GetAllAssetNames().OrderBy(p => p, StringComparer.Ordinal).SequenceEqual(bundle.assets.Select(p => p.ToLowerInvariant()).OrderBy(p => p, StringComparer.Ordinal)), "actual AB contents match exact planned resource paths " + bundle.label);
                }
                finally { if (loaded != null) loaded.Unload(true); }
            }
        }
        public static void Run()
        {
            if (!Path.GetFileName(Path.GetFullPath(Path.Combine(Application.dataPath, ".."))).StartsWith("ABGraphValidation-", StringComparison.Ordinal))
                throw new InvalidOperationException("Use the isolated validation project.");
            // executeMethod can run before the initial compilation flag is cleared.
            startAfter = EditorApplication.timeSinceStartup + 1;
            EditorApplication.update += WaitForReady;
        }
        static void WaitForReady()
        {
            if (EditorApplication.isCompiling || EditorApplication.isUpdating || EditorApplication.timeSinceStartup < startAfter) return;
            EditorApplication.update -= WaitForReady;
            RunChecks();
        }
        static void RunChecks()
        {
            Directory.CreateDirectory("Logs"); checks.Clear();
            try
            {
                Directory.CreateDirectory(Icons + "/Nested/Deep");
                var texture = new Texture2D(2, 2); texture.SetPixels(new[] { Color.red, Color.green, Color.blue, Color.white }); texture.Apply();
                byte[] png = texture.EncodeToPNG(); UnityEngine.Object.DestroyImmediate(texture);
                // Reverse creation order verifies that filesystem/import ordering cannot affect grouping.
                for (int i = 99; i >= 0; i--) File.WriteAllBytes(Icons + "/Icon" + i.ToString("D3") + ".png", png);
                for (int i = 0; i < 5; i++) File.WriteAllBytes(Icons + "/Nested" + (i < 3 ? "" : "/Deep") + "/Child" + i + ".png", png);
                File.WriteAllText(Icons + "/Ignored.hlsl", "// not a runtime resource");
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                Check((int)PackMode.PerAsset == 0 && (int)PackMode.PerDirectory == 1 && (int)PackMode.Together == 2, "existing serialized modes keep their enum values");
                Check(JsonUtility.FromJson<BuildNode>("{\"packMode\":2}").assetsPerBundle == 10, "legacy nodes missing count retain a usable default");
                var graph = Graph(); var source = graph.nodes[0]; var pack = graph.nodes[1];
                var direct = Plan(graph);
                Check(direct.bundles.Count == 10 && direct.explicitAssets.Count == 100 && direct.bundles.All(b => b.assets.Count == 10), "100 root ICONs at 10 per AB produce exactly 10 ABs");
                var expected = direct.explicitAssets.OrderBy(p => p, StringComparer.Ordinal).ToArray();
                Check(direct.bundles.OrderBy(b => b.label, StringComparer.Ordinal).SelectMany(b => b.assets).SequenceEqual(expected), "chunks follow full path Ordinal order");
                Check(direct.bundles.Select(b => b.name).Distinct().Count() == 10 && direct.bundles.All(b => ABBundleDisplay.Kind(b, direct) == "数量分包" && ABBundleDisplay.Title(b).Contains("第 ")), "unique bundle names and readable count labels");
                source.sourceGuids.Add(source.sourceGuids[0]); Check(Canonical(Plan(graph)) == Canonical(direct), "duplicate input selections do not consume count slots");
                graph.nodes.Reverse(); graph.edges.Reverse(); Check(Canonical(Plan(graph)) == Canonical(direct), "node and edge list order do not alter chunks");
                using (var job = new ABPreviewJob(graph, new ABPreviewCache(), 2))
                {
                    var watch = System.Diagnostics.Stopwatch.StartNew();
                    while (!job.Done) { if (watch.Elapsed.TotalSeconds > 90) throw new TimeoutException(job.Message); job.Tick(6); Thread.Sleep(1); }
                    Check(!job.Cancelled && job.Result.Valid && Canonical(job.Result) == Canonical(direct), "async preview and synchronous build planner agree");
                    pack.assetsPerBundle = 11; Check(!job.Matches(graph), "changing count invalidates preview snapshot"); pack.assetsPerBundle = 10;
                    source.recursive = true; Check(!job.Matches(graph), "changing recursive scope invalidates preview snapshot"); source.recursive = false;
                }
                VerifyBuilt(graph, direct, "root100");
                source.recursive = true; var recursive = Plan(graph);
                Check(recursive.explicitAssets.Count == 105 && recursive.bundles.Count == 11 && recursive.bundles.Count(b => b.assets.Count == 5) == 1, "recursive scope includes every depth and makes a five-resource tail AB");
                VerifyBuilt(graph, recursive, "recursive105");
                pack.assetsPerBundle = 1; Check(Plan(graph).bundles.Count == 105, "count one builds one AB per resource");
                pack.assetsPerBundle = int.MaxValue; Check(Plan(graph).bundles.Single().assets.Count == 105, "count larger than collection produces one AB without overflow");
                foreach (int count in new[] { 0, -1 })
                { pack.assetsPerBundle = count; var invalid = ABGraphPlanner.Evaluate(graph); Check(!invalid.Valid && invalid.errors.Any(e => e.Contains("必须大于 0")), "nonpositive count rejected: " + count); }
                pack.assetsPerBundle = 10;
                var filter = graph.Add(BuildNodeKind.Filter, Vector2.zero); filter.extensions = "png"; filter.excludePattern = "*/Nested/*;*Icon000.png";
                graph.edges.RemoveAll(e => e.from == source.id && e.to == pack.id); graph.edges.Add(new BuildEdge(source.id, filter.id)); graph.edges.Add(new BuildEdge(filter.id, pack.id));
                var filtered = Plan(graph); Check(filtered.explicitAssets.Count == 99 && filtered.bundles.Count == 10 && filtered.bundles.Count(b => b.assets.Count == 9) == 1, "filtering and deduplication precede count grouping");
                filter.includePattern = "*does-not-exist*"; var empty = ABGraphPlanner.Evaluate(graph);
                Check(!empty.Valid && empty.bundles.Count == 0, "empty filtered input never creates an empty AB");
                var named = Graph(); named.nodes[1].customBundleName = true; named.nodes[1].bundleName = "UI_Icons";
                Check(Plan(named).bundles.All(b => b.label.StartsWith("count:UI_Icons:", StringComparison.Ordinal)), "custom group name prefixes every batch");
                AssetDatabase.CreateAsset(named, Root + "/CountConfig.asset"); AssetDatabase.SaveAssets();
                string saved = File.ReadAllText(Root + "/CountConfig.asset"); Check(saved.Contains("assetsPerBundle: 10") && saved.Contains("packMode: 3"), "mode and count persist in Unity configuration");
                var import = ScriptableObject.CreateInstance<ABBuildGraph>(); graphs.Add(import); import.CreateDefault();
                var rows = ABDirectoryRuleImporter.Preview(import, Root, PackMode.ByCount, false);
                var selected = rows.Where(r => r.available && r.path == Icons).Select(r => r.guid).ToArray();
                string before = JsonUtility.ToJson(import);
                Reject(() => ABDirectoryRuleImporter.Apply(import, Root, PackMode.ByCount, false, selected, assetsPerBundle: 0), "invalid import count rejected before mutations");
                Check(JsonUtility.ToJson(import) == before, "invalid count import is atomic");
                ABDirectoryRuleImporter.Apply(import, Root, PackMode.ByCount, false, selected, assetsPerBundle: 12);
                Check(import.nodes.Single(n => n.kind == BuildNodeKind.Pack).assetsPerBundle == 12 && Plan(import).bundles.Count == 9, "batch import uses configured count and root-only scope");
                Undo.PerformUndo(); Check(JsonUtility.ToJson(import) == before, "count import has one atomic Undo");
                Undo.PerformRedo(); Check(import.nodes.Single(n => n.kind == BuildNodeKind.Pack).assetsPerBundle == 12, "Redo restores count");
                var old = Graph(); foreach (var mode in new[] { PackMode.PerAsset, PackMode.PerDirectory, PackMode.Together })
                { old.nodes[1].packMode = mode; old.nodes[1].assetsPerBundle = 0; Check(Plan(old).bundles.Count == (mode == PackMode.PerAsset ? 100 : 1), "old mode unaffected by count: " + mode); }
                File.WriteAllLines("Logs/ABCountPackReview.tsv", checks); Debug.Log("ABCountPackReview PASS: " + checks.Count); EditorApplication.Exit(0);
            }
            catch (Exception ex)
            { File.WriteAllLines("Logs/ABCountPackReview.tsv", checks.Concat(new[] { "FAIL\t" + ex })); Debug.LogException(ex); EditorApplication.Exit(1); }
        }
    }
}
