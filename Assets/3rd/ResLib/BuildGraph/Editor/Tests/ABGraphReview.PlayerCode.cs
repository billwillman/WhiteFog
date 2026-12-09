using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace ResourceBuildGraph.Tests
{
    public static partial class ABGraphReview
    {
        static void ReviewAutomaticCode(ABBuildGraph original, ProjectCopyPlan copy)
        {
            ReviewEditorCompilation(original, copy);
            Check(copy.codeAssemblies.Contains("ABReview.CodeConsumer") && copy.codeAssemblies.Contains("ABReview.CodeDependency"), "automatic code includes AB-only asmdef and transitive source assembly");
            foreach (string path in new[] { "Consumer/ReviewCodeConsumer.cs", "Consumer/ABReview.CodeConsumer.asmdef", "Dependency/ReviewCodeDependency.cs", "Dependency/ABReview.CodeDependency.asmdef", "Shared/ReviewCodeSharedPart.cs", "Shared/ABReview.CodeConsumer.asmref" })
                Check(copy.files.Any(f => f.relative == "Assets/CodeCopyFixtures/" + path) && copy.files.Any(f => f.relative == "Assets/CodeCopyFixtures/" + path + ".meta"), "automatic code preserves source/definition/reference GUIDs: " + path);
            Check(!copy.files.Any(f => f.relative.Contains("code-adjacent-art") || f.relative.Contains("CodeCopyFixtures/Tooling/")), "automatic code excludes adjacent art and Editor-only assembly outside Editor folder");
            const string unused = "Assets/CodeCopyFixtures/Unused/ReviewUnusedDemo.cs";
            Check(copy.excludedAutomaticAssemblies.Contains("ABReview.Optional") && !copy.files.Any(f => f.relative.StartsWith("Assets/CodeCopyFixtures/Optional/", StringComparison.Ordinal)), "ignored autoReferenced assembly and its definition are absent from generated Player input");
            Check(copy.excludedAssemblySources.Contains(unused) && !copy.files.Any(f => f.relative.StartsWith("Assets/CodeCopyFixtures/Unused", StringComparison.Ordinal)), "ignored incidental Assembly-CSharp source and metadata stay out of Proj");
            if (Directory.Exists("Assets/HD2DMapDemo"))
            {
                var demoSources = Directory.GetFiles("Assets/HD2DMapDemo", "*.cs", SearchOption.AllDirectories).Select(p => p.Replace('\\', '/')).ToArray();
                Check(demoSources.Length == 7 && demoSources.All(copy.excludedAssemblySources.Contains) && !copy.files.Any(f => f.relative.StartsWith("Assets/HD2DMapDemo", StringComparison.Ordinal)), "all seven reported HD2D Demo source files are excluded without copying their metadata");
            }
            var autoFiles = copy.files.Where(f => f.reason.StartsWith("auto code:", StringComparison.Ordinal)).ToArray();
            Check(copy.automaticCodeFiles == autoFiles.Length && copy.automaticCodeBytes == autoFiles.Sum(f => f.bytes) && copy.automaticCodeBytes > 0, "automatic code file and byte totals match copy list including metadata");
            var graph = UnityEngine.Object.Instantiate(original);
            try
            {
                string before = JsonUtility.ToJson(graph);
                var repeated = ABProjectPublisher.Preview(graph);
                Check(repeated.Valid && before == JsonUtility.ToJson(graph), "automatic staging plan does not rewrite user's configuration");
                graph.excludedCopyPaths.Remove("Assets/CodeCopyFixtures/Unused");
                var retained = ABProjectPublisher.Preview(graph);
                Check(retained.Valid && retained.files.Any(f => f.relative == unused), "non-excluded incidental Assembly-CSharp code remains collected");
                graph.excludedCopyPaths.Add("Assets/CodeCopyFixtures/Unused");
                foreach (string direct in new[] { "Assets/ReviewPlayerProbe.cs", "Assets/CodeCopyFixtures/Consumer/ReviewCodeConsumer.cs" })
                {
                    graph.excludedCopyPaths.Add(direct);
                    var conflict = ABProjectPublisher.Preview(graph);
                    Check(!conflict.Valid && conflict.errors.Any(e => e.Contains("忽略规则冲突") && e.Contains(direct)) && !conflict.excludedAssemblySources.Contains(direct) && !conflict.files.Any(f => f.relative == direct), "real scene or AB script dependency still conflicts with exclusion: " + direct);
                    graph.excludedCopyPaths.Remove(direct);
                }
                graph.excludedCopyPaths.Add("Assets/CodeCopyFixtures/Dependency");
                var excluded = ABProjectPublisher.Preview(graph);
                Check(!excluded.Valid && excluded.errors.Any(e => e.Contains("忽略规则冲突") && e.Contains("ABReview.CodeDependency.asmdef")) && !excluded.files.Any(f => f.relative.Contains("CodeCopyFixtures/Dependency/")), "ignored required assembly definition errors without copying it back");
                graph.excludedCopyPaths.RemoveAt(graph.excludedCopyPaths.Count - 1);
                const string root = "Assets/CodePolicyAssetFixture"; Directory.CreateDirectory(root); AssetDatabase.Refresh();
                var type = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("ReviewCodeToolProfile")).First(t => t != null);
                var profile = ScriptableObject.CreateInstance(type); AssetDatabase.CreateAsset(profile, root + "/Conversion.asset");
                var data = new TextAsset("ordinary data"); AssetDatabase.CreateAsset(data, root + "/Data.asset");
                graph.nodes.Clear(); graph.edges.Clear(); graph.CreateDefault(); graph.nodes[0].sourceGuids.Add(AssetDatabase.AssetPathToGUID(root));
                var filtered = ABGraphPlanner.Evaluate(graph);
                Check(filtered.Valid && filtered.explicitAssets.SetEquals(new[] { root + "/Data.asset" }) && filtered.warnings.Any(w => w.Contains("已过滤制作资产") && w.Contains("Conversion.asset")), "directory scan filters Editor-only ScriptableObject even when asset and script are outside Editor directories");
                Check(!ABGraphPlanner.IsAsset("Assets/CodeCopyFixtures/Consumer/ReviewCodeConsumer.cs") && !ABGraphPlanner.IsAsset("Assets/CodeCopyFixtures/Consumer/ABReview.CodeConsumer.asmdef"), "runtime scripts and assembly definitions never become AB assets");
                var go = new GameObject("Invalid reference");
                var componentType = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("ReviewCodeConsumer")).First(t => t != null);
                var component = go.AddComponent(componentType); componentType.GetField("payload").SetValue(component, profile);
                PrefabUtility.SaveAsPrefabAsset(go, root + "/Invalid.prefab"); UnityEngine.Object.DestroyImmediate(go);
                var invalid = ABGraphPlanner.Evaluate(graph);
                Check(!invalid.Valid && invalid.errors.Any(e => e.Contains("Invalid.prefab -> " + root + "/Conversion.asset") && e.Contains("Editor-only")), "real runtime-to-Editor asset reference reports referring prefab and target rather than silently stripping it");
                Check(!ABProjectPublisher.Preview(graph).Valid, "invalid Editor-only dependency blocks project publishing");
                VerifyUrpPipelineMetadataPolicy();
            }
            finally { UnityEngine.Object.DestroyImmediate(graph); }
        }

        public static void RunUrpPipelineMetadataPolicy()
        {
            string project = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            if (!Path.GetFileName(project).StartsWith("ABGraphValidation-", StringComparison.Ordinal))
                throw new InvalidOperationException("Run only in the dedicated isolated validation project.");

            VerifyUrpPipelineMetadataPolicy();

            var webGlGraph = AssetDatabase.LoadAssetAtPath<ABBuildGraph>("Assets/3rd/ResLib/BuildGraph/Editor/ABBuildGraph_WebGL.asset");
            if (webGlGraph != null)
            {
                var webGlPlan = ABGraphPlanner.Evaluate(webGlGraph);
                Check(!webGlPlan.errors.Any(e => e.Contains("AssetVersion.cs") || e.Contains("ShaderGraph")),
                    "ABBuildGraph_WebGL evaluation has zero URP AssetVersion / ShaderGraph metadata false-positive errors: " + string.Join(" | ", webGlPlan.errors));
                Debug.Log($"[ABGraphReview] ABBuildGraph_WebGL evaluated: valid={webGlPlan.Valid}, bundles={webGlPlan.bundles.Count}, errors={webGlPlan.errors.Count}, warnings={webGlPlan.warnings.Count}");
                if (!webGlPlan.Valid)
                    Debug.LogWarning("[ABGraphReview] Remaining ABBuildGraph_WebGL errors: " + string.Join("\n", webGlPlan.errors));
            }
            Debug.Log("URP_PIPELINE_METADATA_POLICY_PASS");
        }

        static void VerifyUrpPipelineMetadataPolicy()
        {
            Check(ABPlayerCodePolicy.IsUnityStrippedPipelineEditorDependency(
                "Assets/Resources/Test.mat",
                "Packages/com.unity.render-pipelines.universal/Editor/AssetVersion.cs"),
                "URP AssetVersion sub-asset on .mat is recognized as engine-stripped metadata");
            Check(ABPlayerCodePolicy.IsUnityStrippedPipelineEditorDependency(
                "Assets/Resources/Frost.shadergraph",
                "Packages/com.unity.shadergraph/Editor/Data/Graphs/ShaderGraphMetadata.cs"),
                "ShaderGraph metadata sub-asset on .shadergraph is recognized as engine-stripped metadata");
            Check(!ABPlayerCodePolicy.IsUnityStrippedPipelineEditorDependency(
                "Assets/Resources/Test.prefab",
                "Packages/com.unity.render-pipelines.universal/Editor/AssetVersion.cs"),
                "non-material asset referencing AssetVersion.cs is never exempted");
            Check(!ABPlayerCodePolicy.IsUnityStrippedPipelineEditorDependency(
                "Assets/Resources/Test.mat",
                "Assets/CombatFramework/SkillWorkbench/Editor/SkillWorkbench.cs"),
                "project or custom Editor script attached to .mat is never exempted");

            const string sampleUrpMat = "Assets/Resources/宗师之上/表现资源/技能/一剑隔世/特效/vfx_yijiangeshi_bullet/material_0.mat";
            if (File.Exists(sampleUrpMat))
            {
                var rawDeps = AssetDatabase.GetDependencies(sampleUrpMat, false);
                Check(rawDeps.Any(d => d.EndsWith("/AssetVersion.cs", StringComparison.Ordinal)),
                    "sample URP material carries AssetVersion.cs in raw AssetDatabase.GetDependencies");

                var g = ScriptableObject.CreateInstance<ABBuildGraph>();
                try
                {
                    g.CreateDefault();
                    g.useProjectVersion = false;
                    g.releaseVersion = "1.999";
                    g.nodes[0].sourceGuids.Add(AssetDatabase.AssetPathToGUID(sampleUrpMat));
                    string frostSg = "Assets/Resources/表现资源/Demo/Shader/Frost.shadergraph";
                    if (File.Exists(frostSg))
                        g.nodes[0].sourceGuids.Add(AssetDatabase.AssetPathToGUID(frostSg));

                    var evaluated = ABGraphPlanner.Evaluate(g);
                    Check(evaluated.Valid, "URP material + ShaderGraph pass ABGraphPlanner.Evaluate: " + string.Join("; ", evaluated.errors));
                    Check(!evaluated.warnings.Any(w => w.Contains("AssetVersion.cs")),
                        "URP AssetVersion.cs does not emit misleading embedded package warning");
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(g);
                }
            }
        }

        static void ReviewEditorCompilation(ABBuildGraph original, ProjectCopyPlan copy)
        {
            Check(copy.editorOnlyAssemblies.Contains("ABReview.AuthoringBridge") && copy.editorOnlyAssemblies.Contains("ABReview.AuthoringCore"), "Editor closure follows conditional Editor reference and transitive Editor-only assembly");
            Check(copy.editorOnlyAssemblies.Contains("ABReview.ImplicitInspector") && copy.editorCompilationReport.Any(r => r.Contains("Assembly-CSharp → ABReview.ImplicitInspector")), "predefined assembly's actually used implicit Editor reference is retained");
            foreach (string path in new[] { "Authoring/ABReview.AuthoringBridge.asmdef", "Authoring/ReviewAuthoringBridge.cs", "AuthoringCore/ABReview.AuthoringCore.asmdef", "AuthoringCore/ReviewAuthoringCore.cs", "AuthoringShared/ABReview.AuthoringBridge.asmref", "AuthoringShared/ReviewAuthoringShared.cs" })
            {
                string asset = "Assets/CodeCopyFixtures/" + path;
                Check(copy.files.Any(f => f.relative == asset) && copy.files.Any(f => f.relative == asset + ".meta"), "Editor closure preserves source / boundaries / GUID: " + path);
            }
            Check(!copy.codeAssemblies.Contains("ABReview.AuthoringBridge") && !copy.codeAssemblies.Contains("ABReview.AuthoringCore"), "Editor-only dependencies remain absent from Player compilation graph");
            Check(!copy.files.Any(f => f.relative.Contains("code-adjacent-art") || f.relative.Contains("CodeCopyFixtures/Tooling/")), "does not import unrelated implicit editor tools or code-adjacent artwork");
            Check(copy.editorCompilationReport.Any(r => r.Contains(" → ABReview.AuthoringBridge → ABReview.AuthoringCore")), "Editor dependency report records complete transitive assembly chain");
            var files = copy.files.Where(f => f.reason.StartsWith("auto editor code:", StringComparison.Ordinal)).ToArray();
            Check(copy.editorCodeFiles == files.Length && copy.editorCodeBytes == files.Sum(f => f.bytes) && files.Length > 0, "Editor supplement counted separately with byte-accurate metadata totals");
            var graph = UnityEngine.Object.Instantiate(original);
            try
            {
                graph.excludedCopyPaths.Add("Assets/CodeCopyFixtures/AuthoringCore");
                var excluded = ABProjectPublisher.Preview(graph);
                Check(!excluded.Valid && excluded.errors.Any(e => e.Contains("Proj Editor 编译依赖与忽略规则冲突") && e.Contains(" → ABReview.AuthoringBridge → ABReview.AuthoringCore")), "explicit Editor dependency exclusion blocks publishing with full reference chain");
                Check(!excluded.files.Any(f => f.relative.StartsWith("Assets/CodeCopyFixtures/AuthoringCore/", StringComparison.Ordinal)), "explicitly excluded Editor dependency is never silently copied");
                graph.excludedCopyPaths.Remove("Assets/CodeCopyFixtures/AuthoringCore");
                graph.excludedCopyPaths.Add("Assets/CodeCopyFixtures/InspectorSupport");
                excluded = ABProjectPublisher.Preview(graph);
                Check(!excluded.Valid && excluded.errors.Any(e => e.Contains("Assembly-CSharp → ABReview.ImplicitInspector")), "excluding an actually used implicit Editor assembly remains a hard conflict");
            }
            finally { UnityEngine.Object.DestroyImmediate(graph); }
        }

        static void StageExcludedCodeFailure(ABBuildGraph original)
        {
            var graph = UnityEngine.Object.Instantiate(original);
            try
            {
                // A C#-only type dependency is intentionally not an AssetDatabase
                // script root. Preview must not claim it has compiled successfully.
                // This fixture already lives beneath Library/ABGraphValidation-*;
                // leave room for long package filenames on Windows.
                graph.outputRoot = "outPath/Negative";
                graph.excludedCopyPaths.Add("Assets/CodeCopyFixtures/Dependency/ReviewCodeDependency.cs");
                var copy = ABProjectPublisher.Preview(graph);
                Check(copy.Valid && copy.excludedAssemblySources.Contains("Assets/CodeCopyFixtures/Dependency/ReviewCodeDependency.cs") && copy.notes.Any(n => n.Contains("必须以新 Proj 编译")), "C#-only excluded dependency is reported as requiring Proj compilation, not silently restored or claimed compiled");
                var built = ABGraphBuilder.Build(graph);
                string staged = ABProjectPublisher.Stage(graph, copy, built);
                Check(File.Exists(Path.Combine(built.buildDirectory, "ExcludedCode.txt")), "excluded code audit is written beside copy plan in Library, not manifest output");
                File.WriteAllText("Logs/ExcludedCodeProject.txt", staged);
            }
            finally { UnityEngine.Object.DestroyImmediate(graph); }
        }
    }
}
