using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace ResourceBuildGraph.Tests
{
    public static class ABDirectoryImportReview
    {
        static readonly List<string> checks = new List<string>();
        static readonly List<ABBuildGraph> graphs = new List<ABBuildGraph>();
        static void Check(bool pass, string text) { if (!pass) throw new InvalidOperationException(text); checks.Add("PASS\t" + text); }
        static ABBuildGraph Graph() { var g = ScriptableObject.CreateInstance<ABBuildGraph>(); g.CreateDefault(); graphs.Add(g); return g; }
        static void Reject(Action action, string message) { bool rejected = false; try { action(); } catch (InvalidOperationException) { rejected = true; } Check(rejected, message); }
        static void TargetAndFilterChecks(string parent, string[] guids)
        {
            var shared = Graph();
            var target = shared.nodes.Single(n => n.kind == BuildNodeKind.Pack);
            string targetId = target.id, targetBefore = JsonUtility.ToJson(target);
            string starterId = shared.nodes.Single(n => n.kind == BuildNodeKind.Source).id;
            ABDirectoryRuleImporter.Apply(shared, parent, PackMode.Together, true, guids, "_Input", targetId);
            Check(shared.nodes.Count == 4 && shared.edges.Count == 3 && shared.nodes.Count(n => n.kind == BuildNodeKind.Pack) == 1, "shared target creates sources only and reuses untouched starter");
            Check(shared.nodes.Single(n => n.id == starterId).sourceGuids.Count == 1 && shared.nodes.Where(n => n.kind == BuildNodeKind.Source).All(n => shared.edges.Any(e => e.from == n.id && e.to == targetId)), "all imported sources connect directly to selected pack");
            Check(JsonUtility.ToJson(target) == targetBefore, "shared target settings/title/group name remain untouched");
            Check(ABGraphPlanner.Evaluate(shared).Valid && ABGraphPlanner.Evaluate(shared).bundles.Count == 3, "shared pack uses its existing PerAsset mode, ignoring import Together mode");
            Undo.PerformUndo(); Check(shared.nodes.Count == 3 && shared.edges.Count == 2 && shared.nodes.Single(n => n.id == starterId).sourceGuids.Count == 0, "shared target batch has one atomic Undo");
            Undo.PerformRedo(); Check(shared.nodes.Count == 4 && shared.edges.Count == 3, "shared target batch Redo restores sources and edges");
            var repeated = ABDirectoryRuleImporter.Apply(shared, parent, PackMode.Together, true, guids, "_Different", targetId);
            Check(repeated.count == 0 && repeated.skipped == 2 && shared.edges.Count == 3, "shared-target reimport does not duplicate edges or overwrite sources");

            var filtered = Graph(); filtered.nodes.Clear(); filtered.edges.Clear();
            var filter = filtered.Add(BuildNodeKind.Filter, Vector2.zero);
            filter.extensions = "asset"; filter.excludePattern = "*/Detail.asset";
            var pack = filtered.Add(BuildNodeKind.Pack, new Vector2(330, 0)); pack.packMode = PackMode.Together; pack.customBundleName = true; pack.bundleName = "Arctic";
            var output = filtered.Add(BuildNodeKind.Output, new Vector2(660, 0));
            filtered.edges.Add(new BuildEdge(filter.id, pack.id)); filtered.edges.Add(new BuildEdge(pack.id, output.id));
            string filterId = filter.id, filterBefore = JsonUtility.ToJson(filter), packBefore = JsonUtility.ToJson(pack);
            Check(ABDirectoryRuleImporter.Preview(filtered, parent, PackMode.Together, true, "", filterId).All(r => r.available), "existing target group name is not treated as a newly created group collision");
            filtered.nodes.Reverse(); filter.title = "Renamed target"; filterBefore = JsonUtility.ToJson(filter);
            ABDirectoryRuleImporter.Apply(filtered, parent, PackMode.PerAsset, true, guids, "_Input", filterId);
            Check(filtered.nodes.Count == 5 && filtered.edges.Count == 4 && filtered.nodes.Count(n => n.kind == BuildNodeKind.Filter) == 1, "shared filter is resolved by ID after reorder and rename");
            Check(JsonUtility.ToJson(filter) == filterBefore && JsonUtility.ToJson(pack) == packBefore, "existing filter and downstream pack are not reconfigured");
            var plan = ABGraphPlanner.Evaluate(filtered);
            Check(plan.Valid && plan.bundles.Count == 1 && plan.explicitAssets.Count == 2 && !plan.explicitAssets.Any(p => p.EndsWith("Detail.asset", StringComparison.Ordinal)), "shared filter applies to every imported directory before the existing pack");
            Check(filtered.edges.Any(e => e.from == filterId && e.to == pack.id) && filtered.edges.Any(e => e.from == pack.id && e.to == output.id), "existing downstream edges remain unchanged");

            var uniform = Graph();
            var settings = new ABDirectoryRuleImporter.FilterSettings { extensions = ".asset", includePattern = parent + "/*", excludePattern = "*/Detail.asset" };
            ABDirectoryRuleImporter.Apply(uniform, parent, PackMode.Together, true, guids, "_Region", "", settings);
            Check(uniform.nodes.Count == 7 && uniform.edges.Count == 6 && uniform.nodes.Count(n => n.kind == BuildNodeKind.Filter) == 2, "uniform filtering creates one filter per directory, including starter branch");
            Check(uniform.nodes.Where(n => n.kind == BuildNodeKind.Filter).All(n => n.extensions == settings.extensions && n.includePattern == settings.includePattern && n.excludePattern == settings.excludePattern && n.title.EndsWith("_Region · 过滤", StringComparison.Ordinal)), "uniform filter values and suffixed titles copied into each filter");
            plan = ABGraphPlanner.Evaluate(uniform);
            Check(plan.Valid && plan.bundles.Count == 2 && plan.bundles.All(b => b.assets.Count == 1) && plan.explicitAssets.Count == 2, "uniform filtering keeps two separate region bundles in real planner");
            Check(uniform.edges.All(e => ABBuildGraph.CanConnect(uniform.nodes.Single(n => n.id == e.from).kind, uniform.nodes.Single(n => n.id == e.to).kind)), "every generated filter edge follows node kind restrictions");
            Undo.PerformUndo(); Check(uniform.nodes.Count == 3 && uniform.edges.Count == 2 && uniform.nodes.Single(n => n.kind == BuildNodeKind.Source).sourceGuids.Count == 0, "uniform filter batch Undo restores exact empty starter");
            Undo.PerformRedo(); Check(uniform.nodes.Count == 7 && ABGraphPlanner.Evaluate(uniform).Valid, "uniform filter batch Redo restores valid chains");
            settings.excludePattern = "*";
            Check(uniform.nodes.Where(n => n.kind == BuildNodeKind.Filter).All(n => n.excludePattern == "*/Detail.asset"), "later dialog changes do not mutate existing filters");
            var individual = uniform.nodes.Where(n => n.kind == BuildNodeKind.Filter).ToArray(); individual[0].excludePattern = "*";
            Check(individual[1].excludePattern == "*/Detail.asset", "imported filters can be edited independently");

            foreach (var kind in new[] { BuildNodeKind.Filter, BuildNodeKind.Pack })
            {
                var both = Graph(); both.nodes.Clear(); both.edges.Clear();
                var destination = both.Add(kind, Vector2.zero); var exit = both.Add(BuildNodeKind.Output, new Vector2(330, 0));
                both.edges.Add(new BuildEdge(destination.id, exit.id));
                ABDirectoryRuleImporter.Apply(both, parent, PackMode.Together, true, guids, "", destination.id,
                    new ABDirectoryRuleImporter.FilterSettings { extensions = "asset", includePattern = "*/South.asset;*/North.asset", excludePattern = "*/North.asset" });
                plan = ABGraphPlanner.Evaluate(both);
                Check(plan.Valid && plan.explicitAssets.Count == 1 && plan.explicitAssets.Single().EndsWith("South.asset", StringComparison.Ordinal), "uniform include/exclude rules compose with shared " + kind + " target");
                Check(both.edges.Count(e => e.to == destination.id) == 2 && both.nodes.Count(n => n.kind == BuildNodeKind.Source) == 2, "each per-directory filter connects to selected " + kind);
            }
            var filteredStarter = Graph(); string selectedPack = filteredStarter.nodes.Single(n => n.kind == BuildNodeKind.Pack).id;
            ABDirectoryRuleImporter.Apply(filteredStarter, parent, PackMode.Together, true, guids, "", selectedPack, new ABDirectoryRuleImporter.FilterSettings());
            Check(filteredStarter.nodes.Count == 6 && filteredStarter.edges.Count == 5 && ABGraphPlanner.Evaluate(filteredStarter).Valid, "uniform filtering plus starter pack reuses source without an unfiltered bypass");

            var invalid = Graph();
            foreach (var node in invalid.nodes.Where(n => n.kind != BuildNodeKind.Pack))
            {
                string before = JsonUtility.ToJson(invalid);
                Reject(() => ABDirectoryRuleImporter.Apply(invalid, parent, PackMode.Together, true, guids, "", node.id), "reject " + node.kind + " as shared target");
                Check(before == JsonUtility.ToJson(invalid), "invalid target rejection leaves graph unchanged");
            }
            Reject(() => ABDirectoryRuleImporter.Preview(invalid, parent, PackMode.Together, true, "", "missing"), "deleted target rejected instead of silently switching to default");
            var staleTarget = invalid.nodes.Single(n => n.kind == BuildNodeKind.Pack);
            ABDirectoryRuleImporter.Preview(invalid, parent, PackMode.Together, true, "", staleTarget.id);
            staleTarget.kind = BuildNodeKind.Source; string staleState = JsonUtility.ToJson(invalid);
            Reject(() => ABDirectoryRuleImporter.Apply(invalid, parent, PackMode.Together, true, guids, "", staleTarget.id), "apply revalidates target type after preview");
            Check(staleState == JsonUtility.ToJson(invalid), "stale target rejects atomically");
            Check(ABDirectoryRuleImporter.CanTarget(new BuildNode { kind = BuildNodeKind.Filter }) && ABDirectoryRuleImporter.CanTarget(new BuildNode { kind = BuildNodeKind.Pack }) && !ABDirectoryRuleImporter.CanTarget(new BuildNode { kind = BuildNodeKind.Source }) && !ABDirectoryRuleImporter.CanTarget(new BuildNode { kind = BuildNodeKind.Output }), "picker predicate exposes only filter and pack nodes");
            var disconnected = Graph(); disconnected.nodes.Clear(); disconnected.edges.Clear();
            var loose = disconnected.Add(BuildNodeKind.Filter, Vector2.zero);
            ABDirectoryRuleImporter.Apply(disconnected, parent, PackMode.Together, true, guids, "", loose.id);
            Check(disconnected.nodes.Count == 3 && disconnected.edges.Count == 2 && disconnected.nodes.All(n => n.kind != BuildNodeKind.Output), "shared target import never invents downstream output or pack");
            var limited = Graph(); var limitedTarget = limited.nodes.Single(n => n.kind == BuildNodeKind.Pack);
            for (int i = 0; i < 506; i++) limited.Add(BuildNodeKind.Filter, Vector2.zero);
            string limitedBefore = JsonUtility.ToJson(limited);
            Reject(() => ABDirectoryRuleImporter.Apply(limited, parent, PackMode.Together, true, guids, "", limitedTarget.id, new ABDirectoryRuleImporter.FilterSettings()), "capacity accounting includes all per-directory filters");
            Check(limitedBefore == JsonUtility.ToJson(limited), "oversized filtered target import rejects before mutation");
        }
        static void DirectDirectoryChecks()
        {
            const string root = "Assets/ImportFixture/DirectDirectories";
            AssetDatabase.CreateFolder("Assets/ImportFixture", "DirectDirectories");
            foreach (var child in new[] { "GroupA", "GroupB", "Empty", "Editor", "OnlyCode" }) AssetDatabase.CreateFolder(root, child);
            AssetDatabase.CreateFolder(root + "/GroupA", "Shared"); AssetDatabase.CreateFolder(root + "/GroupB", "Shared");
            AssetDatabase.CreateFolder(root + "/Empty", "Bridge"); AssetDatabase.CreateFolder(root + "/Empty/Bridge", "Leaf");
            var assets = new[] { "Root.asset", "GroupA/One.asset", "GroupA/Two.asset", "GroupA/Shared/Same.asset", "GroupB/Shared/Same.asset", "Empty/Bridge/Leaf/Leaf.asset", "Editor/NotRuntime.asset" };
            foreach (var path in assets) AssetDatabase.CreateAsset(new TextAsset(path), root + "/" + path);
            File.WriteAllText(root + "/OnlyCode/NotAnAsset.hlsl", "// Test include, not an AB asset.");
            AssetDatabase.ImportAsset(root + "/OnlyCode/NotAnAsset.hlsl", ImportAssetOptions.ForceSynchronousImport);
            var graph = Graph();
            var first = ABDirectoryRuleImporter.PreviewDirectDirectories(graph, root, false);
            Check(first.Count == 5 && first.Count(r => r.available) == 1 && first.Single(r => r.available).name == "GroupA", "direct scan off lists first-level folders and skips empty/code/editor-only folders");
            Check(first.Single(r => r.available).directAssetCount == 2, "direct asset count never includes nested assets");
            var recursive = ABDirectoryRuleImporter.PreviewDirectDirectories(graph, root, true);
            Check(recursive.Count == 9 && recursive.Count(r => r.available) == 4, "recursive discovery traverses empty intermediate folders and finds all valid directories");
            Check(recursive.Where(r => r.available).Sum(r => r.directAssetCount) == 5 && recursive.All(r => r.path != root), "root files and invalid assets excluded, every eligible file counted once");
            Check(recursive.Select(r => r.path).SequenceEqual(recursive.Select(r => r.path).OrderBy(p => p, StringComparer.OrdinalIgnoreCase)), "recursive directory preview order is deterministic");
            var guids = recursive.Where(r => r.available).Select(r => r.guid).ToArray();
            var result = ABDirectoryRuleImporter.ApplyDirectDirectories(graph, root, true, guids);
            Check(result.count == 4 && graph.nodes.Count == 9 && graph.edges.Count == 8, "one independent input/pack per effective directory with starter reused and unique output");
            Check(graph.nodes.Where(n => n.kind == BuildNodeKind.Source).All(n => !n.recursive && n.sourceGuids.Count == 1), "recursive discovery never enables recursive collection on generated sources");
            Check(graph.nodes.Where(n => n.kind == BuildNodeKind.Pack).All(n => n.packMode == PackMode.PerDirectory), "directory bundle identity includes actual directory path");
            var plan = ABGraphPlanner.Evaluate(graph);
            Check(plan.Valid && plan.bundles.Count == 4 && plan.explicitAssets.Count == 5, "real planner produces four direct-only directory bundles");
            Check(plan.bundles.All(b => b.assets.Select(p => Path.GetDirectoryName(p)).Distinct().Count() == 1), "no bundle contains files from multiple directory levels");
            Check(plan.assetOwners[root + "/GroupA/Shared/Same.asset"] != plan.assetOwners[root + "/GroupB/Shared/Same.asset"], "same-name nested directories and files cannot collapse into a single AB");
            Check(!plan.assetOwners.ContainsKey(root + "/Root.asset") && !plan.assetOwners.ContainsKey(root + "/Editor/NotRuntime.asset"), "runtime plan excludes scan root files and Editor resources");
            Undo.PerformUndo(); Check(graph.nodes.Count == 3 && graph.nodes.Single(n => n.kind == BuildNodeKind.Source).sourceGuids.Count == 0, "direct directory import supports one atomic Undo");
            Undo.PerformRedo(); Check(graph.nodes.Count == 9 && ABGraphPlanner.Evaluate(graph).bundles.Count == 4, "direct directory Redo restores all independent bundles");
            string state = JsonUtility.ToJson(graph);
            var repeat = ABDirectoryRuleImporter.ApplyDirectDirectories(graph, root, true, guids, "_Other");
            Check(repeat.count == 0 && repeat.skipped == 4 && state == JsonUtility.ToJson(graph), "reimport is idempotent and never rewrites existing settings");

            // Use the actual publishing pipeline and inspect bundle contents, not only
            // the planner model. All output is inside this isolated fixture project.
            graph.outputRoot = "BuildOutput/DirectDirectories";
            var built = ABGraphBuilder.Build(graph);
            Check(built.Valid && built.actualDependencies && built.bundles.Count == 4, "real Windows AB build succeeds with four directory bundles and existing runtime index");
            foreach (var bundle in built.bundles)
            {
                var loaded = AssetBundle.LoadFromFile(Path.Combine(built.builtDirectory, ABGraphPlanner.RuntimeBundleName(bundle.name)));
                try { Check(loaded != null && new HashSet<string>(loaded.GetAllAssetNames(), StringComparer.OrdinalIgnoreCase).SetEquals(bundle.assets), "actual AB contains only its assigned direct files: " + bundle.label); }
                finally { if (loaded != null) loaded.Unload(true); }
            }
            var incremental = Graph();
            ABDirectoryRuleImporter.ApplyDirectDirectories(incremental, root, false, first.Where(r => r.available).Select(r => r.guid));
            Check(ABGraphPlanner.Evaluate(incremental).bundles.Count == 1 && ABGraphPlanner.Evaluate(incremental).explicitAssets.Count == 2, "nonrecursive discovery builds only the first-level directory's direct files");
            var later = ABDirectoryRuleImporter.PreviewDirectDirectories(incremental, root, true);
            Check(later.Count(r => r.available) == 3, "enabling recursive discovery later imports descendants without duplicating existing parent");
            ABDirectoryRuleImporter.ApplyDirectDirectories(incremental, root, true, later.Where(r => r.available).Select(r => r.guid));
            Check(ABGraphPlanner.Evaluate(incremental).Valid && ABGraphPlanner.Evaluate(incremental).bundles.Count == 4, "incremental recursive import preserves unique ownership");
            AssetDatabase.CreateAsset(new TextAsset("later"), root + "/GroupA/Later.asset");
            Check(ABGraphPlanner.Evaluate(graph).explicitAssets.Contains(root + "/GroupA/Later.asset"), "future direct assets are included dynamically by folder GUID, not an imported file snapshot");

            var filter = new ABDirectoryRuleImporter.FilterSettings { extensions = " .ASSET ", includePattern = root.ToUpperInvariant() + "/*", excludePattern = "*/Two.asset;*/GroupB/*;*/Later.asset" };
            var filtered = Graph();
            var rows = ABDirectoryRuleImporter.PreviewDirectDirectories(filtered, root, true, "_独立", filter);
            Check(rows.Count(r => r.available) == 3 && rows.Where(r => r.available).Sum(r => r.directAssetCount) == 3, "preview uses planner-equivalent extension/include/exclude filtering and skips filtered-empty directories");
            ABDirectoryRuleImporter.ApplyDirectDirectories(filtered, root, true, rows.Where(r => r.available).Select(r => r.guid), "_独立", filter);
            var filteredPlan = ABGraphPlanner.Evaluate(filtered);
            Check(filteredPlan.Valid && filteredPlan.bundles.Count == 3 && filteredPlan.explicitAssets.Count == 3 && filtered.nodes.Count(n => n.kind == BuildNodeKind.Filter) == 3, "uniform filtering retains one bundle per eligible directory with suffixed names");
            Check(filteredPlan.bundles.All(b => b.label.Contains("_独立:")), "suffix reaches actual per-directory bundle identity");
            var stale = Graph(); var staleRows = ABDirectoryRuleImporter.PreviewDirectDirectories(stale, root, true, "", filter);
            filter.excludePattern = "*"; string before = JsonUtility.ToJson(stale);
            var skipped = ABDirectoryRuleImporter.ApplyDirectDirectories(stale, root, true, staleRows.Where(r => r.available).Select(r => r.guid), "", filter);
            Check(skipped.count == 0 && skipped.skipped == 3 && before == JsonUtility.ToJson(stale), "apply rechecks changed filters before mutation and never creates empty branches");
            var removed = Graph(); var oldRows = ABDirectoryRuleImporter.PreviewDirectDirectories(removed, root, true);
            AssetDatabase.DeleteAsset(root + "/Empty/Bridge/Leaf/Leaf.asset");
            var updated = ABDirectoryRuleImporter.ApplyDirectDirectories(removed, root, true, oldRows.Where(r => r.available).Select(r => r.guid));
            Check(updated.count == 3 && updated.skipped == 1, "apply rechecks assets removed after preview instead of creating an empty AB");
            var overlap = Graph(); var input = overlap.nodes.Single(n => n.kind == BuildNodeKind.Source);
            input.sourceGuids.Add(AssetDatabase.AssetPathToGUID(root + "/GroupA"));
            Check(ABDirectoryRuleImporter.PreviewDirectDirectories(overlap, root, true).Where(r => r.path.StartsWith(root + "/GroupA", StringComparison.Ordinal)).All(r => !r.available), "legacy recursive ancestor input blocks new descendant ownership without rewriting legacy rules");
            input.recursive = false;
            Check(ABDirectoryRuleImporter.PreviewDirectDirectories(overlap, root, true).Single(r => r.path == root + "/GroupA/Shared").available, "existing direct-only parent permits independent child ownership");
            input.sourceGuids.Clear(); input.sourceGuids.Add(AssetDatabase.AssetPathToGUID(root + "/GroupA/Shared/Same.asset"));
            var explicitRows = ABDirectoryRuleImporter.PreviewDirectDirectories(overlap, root, true);
            Check(explicitRows.Single(r => r.path == root + "/GroupA").available && !explicitRows.Single(r => r.path == root + "/GroupA/Shared").available, "explicit child-file overlap blocks only its own directory, not the parent");
        }
        public static void Run()
        {
            if (!Path.GetFileName(Path.GetFullPath(Path.Combine(Application.dataPath, ".."))).StartsWith("ABGraphValidation-", StringComparison.Ordinal)) throw new InvalidOperationException("Use the isolated validation project.");
            try
            {
                const string parent = "Assets/ImportFixture/NativeRanges", south = parent + "/Antarctica", north = parent + "/Arctic";
                AssetDatabase.CreateFolder("Assets", "ImportFixture"); AssetDatabase.CreateFolder("Assets/ImportFixture", "NativeRanges");
                AssetDatabase.CreateFolder(parent, "Antarctica"); AssetDatabase.CreateFolder(parent, "Arctic");
                string nested = south + "/0123456789abcdef0123456789abcdef";
                AssetDatabase.CreateFolder(south, "0123456789abcdef0123456789abcdef");
                AssetDatabase.CreateAsset(new TextAsset("south"), south + "/South.asset");
                AssetDatabase.CreateAsset(new TextAsset("nested"), nested + "/Detail.asset");
                AssetDatabase.CreateAsset(new TextAsset("north"), north + "/North.asset");
                AssetDatabase.CreateAsset(new TextAsset("parent"), parent + "/NotAChildDirectory.asset");
                var graph = Graph(); var sourceId = graph.nodes.First(n => n.kind == BuildNodeKind.Source).id;
                var rows = ABDirectoryRuleImporter.Preview(graph, parent, PackMode.Together, true);
                var guids = rows.Select(r => r.guid).ToArray();
                Check(rows.Count == 2 && rows.All(r => r.available), "preview lists only direct directories, not files or nested GUID directories");
                Check(rows[0].name == "Antarctica" && rows[1].name == "Arctic", "preview order is deterministic");
                var result = ABDirectoryRuleImporter.Apply(graph, parent, PackMode.Together, true, guids);
                Check(result.count == 2 && result.skipped == 0, "imports both selected directories");
                Check(graph.nodes.Count == 5 && graph.edges.Count == 4, "starter reused without leaving empty input branch");
                Check(result.first.id == sourceId, "default source identity preserved");
                Check(graph.nodes.Count(n => n.kind == BuildNodeKind.Output) == 1, "all branches share unique output");
                Check(graph.nodes.Where(n => n.kind == BuildNodeKind.Source).All(n => n.sourceGuids.Count == 1 && n.recursive), "one recursive input per direct child");
                Check(graph.nodes.Where(n => n.kind == BuildNodeKind.Pack).All(n => n.packMode == PackMode.Together && !n.customBundleName), "uniform pack mode and automatic directory names");
                Check(graph.nodes.Where(n => n.kind == BuildNodeKind.Pack).Select(graph.ResolveGroupName).OrderBy(n => n).SequenceEqual(new[] { "Antarctica", "Arctic" }), "effective pack names match selected folders");
                var plan = ABGraphPlanner.Evaluate(graph);
                Check(plan.errors.Count == 0, "generated graph passes real planner: " + string.Join(";", plan.errors));
                Check(plan.bundles.Single(b => b.label == "group:Antarctica").assets.Count == 2 && plan.bundles.Single(b => b.label == "group:Arctic").assets.Count == 1, "real plan contains recursive contents in two distinct region bundles");
                Check(plan.assetOwners.Count == 3 && !plan.assetOwners.ContainsKey(parent + "/NotAChildDirectory.asset"), "parent-level files are not silently imported");
                Undo.PerformUndo(); Check(graph.nodes.Count == 3 && graph.edges.Count == 2 && graph.nodes.First(n => n.kind == BuildNodeKind.Source).sourceGuids.Count == 0, "one Undo restores whole batch and starter");
                Undo.PerformRedo(); Check(graph.nodes.Count == 5 && graph.edges.Count == 4, "one Redo restores batch");
                var again = ABDirectoryRuleImporter.Apply(graph, parent, PackMode.PerAsset, false, guids);
                Check(again.count == 0 && again.skipped == 2 && graph.nodes.Count == 5, "reimport is idempotent and does not overwrite old mode");
                Check(graph.nodes.Where(n => n.kind == BuildNodeKind.Pack).All(n => n.packMode == PackMode.Together), "existing rules remain untouched");
                Check(guids.All(g => AssetDatabase.IsValidFolder(AssetDatabase.GUIDToAssetPath(g))), "directories and GUIDs unchanged");
                var subset = Graph();
                ABDirectoryRuleImporter.Apply(subset, parent, PackMode.PerAsset, false, new[] { guids[0] });
                Check(subset.nodes.Count == 3 && ABDirectoryRuleImporter.Preview(subset, parent, PackMode.Together, true).Count(r => r.available) == 1, "selective import leaves unchecked directory available");
                Check(ABGraphPlanner.Evaluate(subset).assetOwners.Count == 1, "nonrecursive mode does not collect nested resources");
                var parentInput = Graph(); var input = parentInput.nodes.First(n => n.kind == BuildNodeKind.Source); input.sourceGuids.Add(AssetDatabase.AssetPathToGUID(parent));
                Check(ABDirectoryRuleImporter.Preview(parentInput, parent, PackMode.Together, true).All(r => !r.available), "recursive parent source prevents duplicate child ownership");
                input.recursive = false;
                Check(ABDirectoryRuleImporter.Preview(parentInput, parent, PackMode.Together, true).All(r => r.available), "nonrecursive parent source does not block child folders");
                var partial = Graph(); partial.nodes.First(n => n.kind == BuildNodeKind.Source).sourceGuids.Add(AssetDatabase.AssetPathToGUID(nested + "/Detail.asset"));
                Check(!ABDirectoryRuleImporter.Preview(partial, parent, PackMode.Together, true).First(r => r.name == "Antarctica").available, "existing nested input is flagged as overlap");
                var duplicateName = Graph(); var pack = duplicateName.nodes.First(n => n.kind == BuildNodeKind.Pack); pack.packMode = PackMode.Together; pack.customBundleName = true; pack.bundleName = "Arctic";
                Check(!ABDirectoryRuleImporter.Preview(duplicateName, parent, PackMode.Together, true).First(r => r.name == "Arctic").available, "same-name group collision is flagged before import");
                Check(ABDirectoryRuleImporter.Preview(duplicateName, parent, PackMode.Together, true, "_Regions").All(r => r.available), "suffix distinguishes new names from existing unsuffixed groups");
                pack.bundleName = " arctic_regions ";
                Check(!ABDirectoryRuleImporter.Preview(duplicateName, parent, PackMode.Together, true, " _Regions ").First(r => r.name == "Arctic_Regions").available, "suffixed collisions ignore case and trim whitespace like planner names");
                var suffixed = Graph();
                var suffixRows = ABDirectoryRuleImporter.Preview(suffixed, parent, PackMode.Together, true, " _Regions ");
                Check(suffixRows.Select(r => r.name).SequenceEqual(new[] { "Antarctica_Regions", "Arctic_Regions" }), "preview shows directory name plus trimmed suffix");
                Check(suffixRows.Select(r => r.guid).SequenceEqual(guids) && suffixRows.Select(r => r.path).SequenceEqual(rows.Select(r => r.path)), "suffix never renames source directories or changes their GUIDs");
                var suffixResult = ABDirectoryRuleImporter.Apply(suffixed, parent, PackMode.Together, true, guids, " _Regions ");
                Check(suffixResult.count == 2 && suffixed.nodes.Count == 5, "suffixed import reuses untouched starter branch");
                Check(suffixed.nodes.Where(n => n.kind == BuildNodeKind.Source).Select(n => n.title).SequenceEqual(suffixRows.Select(r => r.name)), "input node titles use final suffixed names");
                Check(suffixed.nodes.Where(n => n.kind == BuildNodeKind.Pack).All(n => n.customBundleName && n.title == n.bundleName + " · 分包"), "pack titles and explicit logical names share the suffix");
                var suffixPlan = ABGraphPlanner.Evaluate(suffixed);
                Check(suffixPlan.Valid && suffixPlan.bundles.Select(b => b.label).OrderBy(s => s).SequenceEqual(new[] { "group:Antarctica_Regions", "group:Arctic_Regions" }), "real planner uses suffixed group names rather than unsuffixed source folders");
                Check(suffixPlan.assetOwners.Keys.OrderBy(s => s).SequenceEqual(plan.assetOwners.Keys.OrderBy(s => s)), "suffix changes naming, not collected assets");
                Undo.PerformUndo(); Check(suffixed.nodes.Count == 3 && !suffixed.nodes.First(n => n.kind == BuildNodeKind.Pack).customBundleName, "undo restores starter before suffixed import");
                Undo.PerformRedo(); Check(suffixed.nodes.Where(n => n.kind == BuildNodeKind.Pack).Select(suffixed.ResolveGroupName).OrderBy(s => s).SequenceEqual(new[] { "Antarctica_Regions", "Arctic_Regions" }), "redo restores suffixed logical names");
                var changedSuffix = ABDirectoryRuleImporter.Apply(suffixed, parent, PackMode.Together, true, guids, "_Other");
                Check(changedSuffix.count == 0 && changedSuffix.skipped == 2 && suffixed.nodes.Where(n => n.kind == BuildNodeKind.Pack).All(n => n.bundleName.EndsWith("_Regions", StringComparison.Ordinal)), "different suffix cannot bypass covered resources or rename existing nodes");
                foreach (string emptySuffix in new[] { "", null, "  " })
                {
                    var empty = Graph(); ABDirectoryRuleImporter.Apply(empty, parent, PackMode.Together, true, guids, emptySuffix);
                    Check(empty.nodes.Where(n => n.kind == BuildNodeKind.Pack).All(n => !n.customBundleName && n.bundleName == "") &&
                        empty.nodes.Where(n => n.kind == BuildNodeKind.Source).Select(n => n.title).SequenceEqual(new[] { "Antarctica", "Arctic" }), "empty/null/whitespace suffix preserves automatic naming");
                }
                foreach (var namingMode in new[] { PackMode.PerAsset, PackMode.PerDirectory })
                {
                    var alternate = Graph(); ABDirectoryRuleImporter.Apply(alternate, parent, namingMode, true, guids, "_海洋");
                    var alternatePlan = ABGraphPlanner.Evaluate(alternate);
                    Check(alternatePlan.Valid && alternatePlan.assetOwners.Count == 3 && alternate.nodes.Where(n => n.kind == BuildNodeKind.Source).All(n => n.title.EndsWith("_海洋", StringComparison.Ordinal)), "Unicode suffix supports " + namingMode + " without changing collection");
                }
                const string regions = "Assets/ImportFixture/Regions";
                AssetDatabase.CreateFolder("Assets/ImportFixture", "Regions");
                foreach (string region in new[] { "Antarctica", "Arctic" })
                {
                    AssetDatabase.CreateFolder(regions, region);
                    AssetDatabase.CreateAsset(new TextAsset("sea"), regions + "/" + region + "/Ocean.asset");
                }
                Check(ABDirectoryRuleImporter.Preview(graph, regions, PackMode.Together, true).All(r => !r.available), "same directory names under another parent collide without suffix");
                var regionRows = ABDirectoryRuleImporter.Preview(graph, regions, PackMode.Together, true, "_Regions");
                Check(regionRows.All(r => r.available), "suffix permits same-name directories from a different parent");
                ABDirectoryRuleImporter.Apply(graph, regions, PackMode.Together, true, regionRows.Select(r => r.guid), "_Regions");
                var combinedPlan = ABGraphPlanner.Evaluate(graph);
                Check(combinedPlan.Valid && combinedPlan.bundles.Count == 4 && combinedPlan.assetOwners.Count == 5, "existing and suffixed regions remain four separate real groups");
                Check(graph.nodes.Where(n => n.kind == BuildNodeKind.Pack && !n.customBundleName).Select(graph.ResolveGroupName).OrderBy(s => s).SequenceEqual(new[] { "Antarctica", "Arctic" }), "import from another parent preserves existing automatic group names");
                var staleSuffix = Graph(); var staleRows = ABDirectoryRuleImporter.Preview(staleSuffix, regions, PackMode.Together, true, "_Regions");
                var latePack = staleSuffix.nodes.First(n => n.kind == BuildNodeKind.Pack); latePack.packMode = PackMode.Together; latePack.bundleName = "Arctic_Regions"; latePack.customBundleName = true;
                var lateResult = ABDirectoryRuleImporter.Apply(staleSuffix, regions, PackMode.Together, true, staleRows.Select(r => r.guid), "_Regions");
                Check(lateResult.count == 1 && lateResult.skipped == 1 && latePack.bundleName == "Arctic_Regions", "apply rechecks suffixed name conflicts introduced after preview");
                TargetAndFilterChecks(parent, guids);
                DirectDirectoryChecks();
                var multiple = Graph(); multiple.Add(BuildNodeKind.Output, Vector2.zero);
                Reject(() => ABDirectoryRuleImporter.Apply(multiple, parent, PackMode.Together, true, guids), "multiple output nodes reject import");
                Check(multiple.nodes.Count == 4 && multiple.edges.Count == 2, "rejection is atomic");
                var limit = Graph(); for (int i = 0; i < 508; i++) limit.Add(BuildNodeKind.Pack, Vector2.zero);
                Reject(() => ABDirectoryRuleImporter.Apply(limit, parent, PackMode.Together, true, guids), "oversized batch rejects before graph exceeds planner limit");
                Reject(() => ABDirectoryRuleImporter.Preview(graph, "Packages", PackMode.Together, true), "non-Assets inputs rejected");
                var stale = Graph(); AssetDatabase.CreateFolder("Assets/ImportFixture", "Moved");
                Check(AssetDatabase.MoveAsset(north, "Assets/ImportFixture/Moved/Arctic") == "", "fixture folder moved between preview and apply");
                var refreshed = ABDirectoryRuleImporter.Apply(stale, parent, PackMode.Together, true, guids);
                Check(refreshed.count == 1 && refreshed.skipped == 1, "apply rechecks current parent rather than stale preview");
                File.WriteAllLines("Logs/ABDirectoryImportReview.tsv", checks); Debug.Log("ABDirectoryImportReview PASS: " + checks.Count); EditorApplication.Exit(0);
            }
            catch (Exception ex) { File.WriteAllLines("Logs/ABDirectoryImportReview.tsv", checks.Concat(new[] { "FAIL\t" + ex })); Debug.LogException(ex); EditorApplication.Exit(1); }
        }
    }
}
