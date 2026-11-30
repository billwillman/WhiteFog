using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace ResourceBuildGraph.Tests
{
    public static partial class ABGraphReview
    {
        public static void RunPublishDependencies()
        {
            if (!Path.GetFileName(Path.GetFullPath(".")).StartsWith("ABGraphValidation-", StringComparison.Ordinal)) throw new InvalidOperationException("Use the isolated validation project.");
            try
            {
                ReviewDependencyGraphModel(); ReviewSettingsReferences(); ReviewAutomaticReferences(); ReviewPublishClassification();
                File.WriteAllLines("Logs/ABPublishDependenciesReview.tsv", checks);
                Debug.Log("ABPublishDependenciesReview PASS: " + checks.Count); EditorApplication.Exit(0);
            }
            catch (Exception ex) { File.WriteAllLines("Logs/ABPublishDependenciesReview.tsv", checks.Concat(new[] { "FAIL\t" + ex })); Debug.LogException(ex); EditorApplication.Exit(1); }
        }

        static void ReviewDependencyGraphModel()
        {
            var edges = new Dictionary<string, string[]> {
                ["Assets/Entry.unity"] = new[] { "Assets/A.prefab", "Assets/B.prefab" },
                ["Assets/A.prefab"] = new[] { "Assets/C.mat" }, ["Assets/B.prefab"] = new[] { "Assets/C.mat" },
                ["Assets/C.mat"] = new[] { "Assets/T.png", "Assets/A.prefab" },
                ["ProjectSettings/GraphicsSettings.asset"] = new[] { "Assets/B.prefab" },
                ["Assets/Dynamic.prefab"] = new[] { "Assets/C.mat", "Assets/Only.txt", "Assets/Code.cs" }
            };
            var calls = new Dictionary<string, int>();
            var graph = new ABPublishDependencies(new Dictionary<string, string> { ["Assets/Entry.unity"] = "入口场景", ["ProjectSettings/GraphicsSettings.asset"] = "工程设置" },
                new Dictionary<string, string> { ["Assets/Dynamic.prefab"] = "AB 入口" }, p => {
                    calls[p] = calls.TryGetValue(p, out int count) ? count + 1 : 1;
                    return edges.TryGetValue(p, out var refs) ? refs : Array.Empty<string>();
                });
            graph.Classify(new Dictionary<string, string>(), p => p.EndsWith(".cs"), p => p == "Assets/Only.txt" || p == "Assets/T.png" ? "Assets" : "");
            Check(calls.Values.All(c => c == 1), "direct dependencies queried once across Player and AB traversals, including cycles");
            Check(graph.assets.Single(a => a.path == "Assets/Only.txt").usage == ABPublishUsage.BundleOnly && !graph.assets.Single(a => a.path == "Assets/Only.txt").Conflict, "ignored AB-only art is not a Player conflict");
            Check(graph.assets.Single(a => a.path == "Assets/T.png").usage == ABPublishUsage.BundleAndPlayer && graph.assets.Single(a => a.path == "Assets/T.png").Conflict, "shared hard dependency cannot bypass exclusions merely because it is bundled");
            Check(!graph.assets.Any(a => a.path.EndsWith(".cs")), "AB script sources are never classified as AB-only artwork");
            var routes = graph.Routes("Assets/T.png");
            Check(routes.Count == 2 && routes.All(r => r.paths.Last() == "Assets/T.png" && r.paths.Length == 4), "every reachable Player root has a full chain, including ProjectSettings");
            Check(routes.All(r => r.paths.Zip(r.paths.Skip(1), (a, b) => edges[a].Contains(b)).All(v => v)), "every displayed chain hop is a recorded direct reference");
            Check(graph.DirectReferrers("Assets/C.mat").Count() == 3, "diamond branches and AB referrer retained, not reduced to one parent");
            Check(graph.Routes("Assets/Only.txt").Count == 0 && graph.Routes("Assets/Only.txt", true).Count == 1, "AB-only resource has AB provenance but no fabricated Player chain");
            Check(graph.Routes("Assets/Missing").Count == 0 && graph.PrimaryRoute("Assets/Missing") == null, "unreachable resource never receives a fake chain");
            string report = string.Join("\n", graph.ReportLines());
            Check(report.Contains("Assets/B.prefab\tAssets/C.mat") && report.Contains("Assets/C.mat\tAssets/A.prefab"), "full report preserves alternative branches and cycle edges");
            Check(calls.Values.All(c => c == 1), "chain inspection and report export do not query the AssetDatabase again");
        }

        static void ReviewSettingsReferences()
        {
            const string editor = "Assets/CodeCopyFixtures/Tooling/ReviewCodeToolProfile.cs";
            string guid = AssetDatabase.AssetPathToGUID(editor);
            string ownScript = "  m_Script: {fileID: 11500000, guid: " + guid + ", type: 3}\n";
            Func<string, bool> isEditor = p => !string.IsNullOrEmpty(ABPlayerCodePolicy.EditorOnlyReason(p));
            Check(!ABProjectPublisher.SettingsReferences(ownScript, AssetDatabase.GUIDToAssetPath, isEditor).Contains(editor), "ProjectSettings own Editor m_Script is metadata, not a Player dependency");
            Check(ABProjectPublisher.SettingsReferences(ownScript + ownScript.Replace("m_Script:", "payload:"), AssetDatabase.GUIDToAssetPath, isEditor).Contains(editor), "same Editor script in another settings field is still validated");
            string runtime = "Assets/CodeCopyFixtures/Consumer/ReviewCodeConsumer.cs";
            Check(ABProjectPublisher.SettingsReferences(ownScript.Replace(guid, AssetDatabase.AssetPathToGUID(runtime)), AssetDatabase.GUIDToAssetPath, isEditor).Contains(runtime), "runtime settings scripts are not stripped");
        }

        static void ReviewAutomaticReferences()
        {
            const string optional = "Assets/CodeCopyFixtures/Optional/", definition = optional + "ABReview.Optional.asmdef", source = optional + "ReviewOptional.cs";
            const string predefined = "Assets/ReviewPlayerProbe.cs", consumer = "Assets/CodeCopyFixtures/Consumer/ReviewCodeConsumer.cs";
            var files = new List<string>(); var errors = new List<string>();
            Func<string, bool> ignored = p => p.StartsWith(optional, StringComparison.Ordinal);
            var collector = new ABPlayerCodeCollector((p, r) => files.Add(p), errors, ignored);
            collector.Collect(new[] { predefined });
            Check(errors.Count == 0 && collector.ExcludedAutomaticAssemblies.Contains("ABReview.Optional") && !files.Contains(definition), "fully ignored autoReferenced assembly omitted from predefined assembly closure");
            files.Clear(); collector = new ABPlayerCodeCollector((p, r) => files.Add(p), errors, ignored);
            collector.Collect(new[] { predefined, source });
            Check(files.Contains(source) && files.Contains(definition) && !collector.ExcludedAutomaticAssemblies.Contains("ABReview.Optional"), "direct script seed remains required even when assembly is automatically referenced");
            files.Clear(); collector = new ABPlayerCodeCollector((p, r) => files.Add(p), errors, p => p == definition);
            collector.Collect(new[] { predefined });
            Check(files.Contains(source) && files.Contains(definition), "partially retained assembly still requires its definition");
            files.Clear(); collector = new ABPlayerCodeCollector((p, r) => files.Add(p), errors, p => p.StartsWith("Assets/CodeCopyFixtures/Dependency/", StringComparison.Ordinal));
            collector.Collect(new[] { consumer });
            Check(files.Any(p => p.EndsWith("ABReview.CodeDependency.asmdef", StringComparison.Ordinal)), "explicit asmdef reference cannot be pruned by ignore rules");
        }

        static void ReviewPublishClassification()
        {
            const string root = "Assets/PublishUsageFixture", tex = root + "/Texture.asset", mat = root + "/Shared.mat", leaf = root + "/Leaf.prefab", parent = root + "/Parent.prefab", only = root + "/OnlyAB.txt";
            Directory.CreateDirectory(root); File.WriteAllText(only, "dynamic AB only");
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            var texture = new Texture2D(2, 2); AssetDatabase.CreateAsset(texture, tex);
            var material = new Material(Shader.Find("Sprites/Default")); material.mainTexture = texture; AssetDatabase.CreateAsset(material, mat);
            var go = new GameObject("leaf"); go.AddComponent<MeshRenderer>().sharedMaterial = material;
            var leafAsset = PrefabUtility.SaveAsPrefabAsset(go, leaf); UnityEngine.Object.DestroyImmediate(go);
            var type = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("ReviewCodeConsumer")).First(t => t != null);
            go = new GameObject("parent"); type.GetField("payload").SetValue(go.AddComponent(type), leafAsset);
            var parentAsset = PrefabUtility.SaveAsPrefabAsset(go, parent); UnityEngine.Object.DestroyImmediate(go);
            go = new GameObject("entry"); type.GetField("payload").SetValue(go.AddComponent(type), parentAsset);
            EditorSceneManager.SaveScene(scene, root + "/Entry.unity");
            EditorSceneManager.SaveScene(scene, root + "/Second.unity", true);
            AssetDatabase.SaveAssets(); AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            var config = ScriptableObject.CreateInstance<ABBuildGraph>(); config.CreateDefault(); config.useProjectVersion = false; config.releaseVersion = "1.250";
            config.nodes[0].sourceGuids.Add(AssetDatabase.AssetPathToGUID(parent)); config.nodes[0].sourceGuids.Add(AssetDatabase.AssetPathToGUID(only));
            config.playerSceneGuids.Add(AssetDatabase.AssetPathToGUID(root + "/Entry.unity")); config.playerSceneGuids.Add(AssetDatabase.AssetPathToGUID(root + "/Second.unity"));
            config.excludedCopyPaths.Add(only);
            string settings = "ProjectSettings/PublishDependencyFixture.asset";
            File.WriteAllText(settings, "m_Script: {fileID: 11500000, guid: " + AssetDatabase.AssetPathToGUID("Assets/CodeCopyFixtures/Tooling/ReviewCodeToolProfile.cs") + ", type: 3}\nreference: {fileID: 2100000, guid: " + AssetDatabase.AssetPathToGUID(mat) + ", type: 2}\n");
            try
            {
                string before = JsonUtility.ToJson(config);
                var plan = ABProjectPublisher.Preview(config);
                Check(plan.Valid, "real scene/prefab/material/texture fixture has valid Player plan: " + string.Join(";", plan.errors));
                var dynamic = plan.dependencies.assets.Single(a => a.path == only);
                Check(dynamic.usage == ABPublishUsage.BundleOnly && !dynamic.Conflict && !plan.files.Any(f => f.relative == only), "ignored AB-only input stays bundled and is not copied to Proj");
                Check(plan.dependencies.assets.Single(a => a.path == tex).usage == ABPublishUsage.BundleAndPlayer && plan.files.Any(f => f.relative == tex), "shared texture is retained for actual Player references");
                var sceneRoute = plan.dependencies.Routes(tex).Single(r => r.paths[0] == root + "/Entry.unity");
                Check(sceneRoute.paths.SequenceEqual(new[] { root + "/Entry.unity", parent, leaf, mat, tex }), "real full chain includes scene, parent prefab, leaf prefab, material and texture");
                Check(plan.dependencies.Routes(tex).Any(r => r.paths.SequenceEqual(new[] { settings, mat, tex })), "ProjectSettings provenance retains actual settings filename and intermediate material");
                Check(plan.dependencies.Routes(tex).Count == 3, "both scene entries and settings root remain inspectable");
                var oldClosure = AssetDatabase.GetDependencies(new[] { root + "/Entry.unity", root + "/Second.unity", mat }, true)
                    .Where(p => p.StartsWith("Assets/", StringComparison.Ordinal) || p.StartsWith("Packages/", StringComparison.Ordinal)).ToArray();
                Check(oldClosure.All(plan.dependencies.PlayerPaths.Contains), "direct-edge trace preserves the previous recursive Player dependency closure");
                Check(plan.files.Any(f => f.relative == "Assets/CodeCopyFixtures/Consumer/ReviewCodeConsumer.cs"), "AB code continues compiling into Player without changing runtime interfaces");
                Check(JsonUtility.ToJson(config) == before, "classification never rewrites user graph or ignore rules");
                config.excludedCopyPaths.Add(tex);
                var blocked = ABProjectPublisher.Preview(config);
                Check(!blocked.Valid && blocked.dependencies.assets.Single(a => a.path == tex).Conflict && !blocked.files.Any(f => f.relative == tex), "shared asset exclusion blocks publishing without silently restoring asset");
                Check(blocked.errors.Any(e => e.Contains("忽略规则冲突") && e.Contains(mat) && e.Contains(tex)), "conflict message contains real complete source chain instead of a path-only error");
                bool caught = false;
                try { ABProjectPublisher.BuildAndStage(config, false); }
                catch (ABPublishValidationException ex) { caught = ex.plan.dependencies != null && !ex.plan.Valid; }
                Check(caught && !Directory.Exists("outPath/Proj"), "publish failure returns inspectable plan to the UI before creating a partial Proj");
                File.WriteAllLines("Logs/PublishDependencies.tsv", blocked.dependencies.ReportLines());
                config.allowedCopyFiles.Add(tex);
                var allowed = ABProjectPublisher.Preview(config);
                Check(allowed.Valid && allowed.files.Any(f => f.relative == tex) && allowed.files.Any(f => f.relative == tex + ".meta") && !allowed.dependencies.assets.Single(a => a.path == tex).Conflict, "single-file exception copies resource and meta and clears its conflict");
                config.excludedCopyPaths.Add(root);
                var parentBlocked = ABProjectPublisher.Preview(config);
                Check(!parentBlocked.Valid && !ABProjectPublisher.IsExcluded(config, tex) && ABProjectPublisher.IsExcluded(config, mat) && ABProjectPublisher.IsExcluded(config, root), "exception does not open ignored parent, sibling files or dependencies");
                config.allowedCopyFiles.Add(root);
                Check(ABProjectPublisher.Preview(config).errors.Any(e => e.Contains("单文件复制例外")), "directory in file exceptions is rejected");
                config.allowedCopyFiles.Remove(root); config.allowedCopyFiles.Add(root + "/Missing.asset");
                Check(ABProjectPublisher.Preview(config).errors.Any(e => e.Contains("Missing.asset")), "missing exception is rejected rather than silently skipped");
                config.allowedCopyFiles.Clear(); config.excludedCopyPaths.Remove(root);
                config.excludedCopyPaths.Remove(tex);
                config.playerCopyGuids.Add(AssetDatabase.AssetPathToGUID(only)); config.excludedCopyPaths.Remove(only);
                var explicitPlan = ABProjectPublisher.Preview(config);
                Check(explicitPlan.Valid && explicitPlan.dependencies.assets.Single(a => a.path == only).usage == ABPublishUsage.BundleAndPlayer && explicitPlan.files.Any(f => f.relative == only), "explicit Player input promotes an AB-only asset to shared and copies it");
                const string dependency = "Assets/CodeCopyFixtures/Dependency/";
                config.excludedCopyPaths.Add(dependency.TrimEnd('/'));
                Check(!ABProjectPublisher.Preview(config).Valid, "explicit assembly dependency still blocks while its code is ignored");
                config.allowedCopyFiles.Add(dependency + "ABReview.CodeDependency.asmdef");
                config.allowedCopyFiles.Add(dependency + "ReviewCodeDependency.cs");
                var codeAllowed = ABProjectPublisher.Preview(config);
                Check(codeAllowed.Valid && codeAllowed.files.Any(f => f.relative == dependency + "ReviewCodeDependency.cs") && codeAllowed.files.Any(f => f.relative == dependency + "ABReview.CodeDependency.asmdef"), "explicit single-file consent resolves real code and asmdef conflicts without opening directory");
            }
            finally { UnityEngine.Object.DestroyImmediate(config); }
        }
    }
}
