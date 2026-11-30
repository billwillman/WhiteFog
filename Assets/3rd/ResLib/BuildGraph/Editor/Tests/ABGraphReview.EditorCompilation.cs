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
        public static void RunEditorGraph()
        {
            if (!Path.GetFileName(Path.GetFullPath(".")).StartsWith("ABGraphValidation-", StringComparison.Ordinal)) throw new InvalidOperationException("Use the isolated validation project.");
            try
            {
                ShaderDependencyChecks();
                Check(ABPlayerBuildEntry.IsCleanBuild(UnityEditor.Build.Reporting.BuildResult.Succeeded, 0), "successful error-free build accepted");
                Check(!ABPlayerBuildEntry.IsCleanBuild(UnityEditor.Build.Reporting.BuildResult.Succeeded, 21), "Unity Succeeded with shader/build errors is NOT a successful publication");
                Check(!ABPlayerBuildEntry.IsCleanBuild(UnityEditor.Build.Reporting.BuildResult.Failed, 0), "failed build rejected even with zero recorded errors");
                Check(!ABPlayerBuildEntry.IsCleanBuild(UnityEditor.Build.Reporting.BuildResult.Cancelled, 0), "cancelled build rejected");
                var errors = new List<string>(); var files = new HashSet<string>();
                var collector = new ABPlayerCodeCollector((p, why) => files.Add(p), errors, null, true);
                collector.CollectEditor(new[] { "ABReview.CodeConsumer", "ABReview.PlayerOnly", "Assembly-CSharp" });
                Check(errors.Count == 0, "Editor closure accepts legitimate Player-only platform restriction: " + string.Join(";", errors));
                Check(collector.AssemblyReport.Any(r => r.StartsWith("Player-only\tABReview.PlayerOnly\t", StringComparison.Ordinal)), "Player-only source has no fabricated Editor variant");
                Check(collector.EditorOnlyAssemblies.Contains("ABReview.AuthoringBridge") && collector.EditorOnlyAssemblies.Contains("ABReview.AuthoringCore") && collector.EditorOnlyAssemblies.Contains("ABReview.ImplicitInspector"), "explicit / transitive / used implicit Editor closure remains complete");
                Check(!files.Any(p => p.Contains("CodeCopyFixtures/Tooling/") || p.Contains("code-adjacent-art")), "unused tools and neighboring art stay absent");
                var invalid = new ABPlayerCodeCollector((p, why) => { }, errors, null, true);
                invalid.CollectEditor(new[] { "ABReview.NoSuchAssembly" });
                Check(errors.Count == 1 && errors[0].Contains("重新预检"), "stale unknown assembly fails rather than masquerading as Player-only");
                File.WriteAllLines("Logs/ABEditorGraphReview.tsv", checks); Debug.Log("ABEditorGraphReview PASS: " + checks.Count); EditorApplication.Exit(0);
            }
            catch (Exception ex) { File.WriteAllLines("Logs/ABEditorGraphReview.tsv", checks.Concat(new[] { "FAIL\t" + ex })); Debug.LogException(ex); EditorApplication.Exit(1); }
        }
        public static void RunEditorCompilation()
        {
            if (!Path.GetFileName(Path.GetFullPath(".")).StartsWith("ABGraphValidation-", StringComparison.Ordinal)) throw new InvalidOperationException("Use the isolated validation project.");
            try
            {
                ShaderDependencyChecks();
                // Fast graph checks avoid repeatedly hashing the same large local
                // compiler packages. The end-to-end preview below still fingerprints
                // every file normally, with no production validation bypass.
                var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var errors = new List<string>();
                var collector = new ABPlayerCodeCollector((p, why) => files.Add(p), errors, p => p.Contains("CodeCopyFixtures/Optional/") || p.Contains("CodeCopyFixtures/Unused/"), true);
                collector.CollectEditor(new[] { "ABReview.CodeConsumer", "Assembly-CSharp" });
                Check(errors.Count == 0, "Editor collector has no errors: " + string.Join(";", errors));
                Check(collector.EditorOnlyAssemblies.Contains("ABReview.AuthoringBridge") && collector.EditorOnlyAssemblies.Contains("ABReview.AuthoringCore") && collector.EditorOnlyAssemblies.Contains("ABReview.ImplicitInspector"), "explicit, transitive and actually used implicit Editor dependencies collected");
                Check(files.Contains("Assets/CodeCopyFixtures/AuthoringShared/ABReview.AuthoringBridge.asmref"), "Editor asmref boundary preserved");
                Check(!files.Any(p => p.Contains("code-adjacent-art") || p.Contains("CodeCopyFixtures/Tooling/")), "unrelated Editor tools and artwork are not collected");
                Check(collector.AssemblyReport.Any(r => r.Contains("Assembly-CSharp → ABReview.ImplicitInspector")), "implicit dependency reference chain recorded");
                foreach (string blocked in new[] { "AuthoringCore/", "InspectorSupport/" })
                {
                    errors.Clear();
                    var conflict = new ABPlayerCodeCollector((p, why) => { if (p.Contains(blocked)) errors.Add(why + " → " + p); }, errors, p => p.Contains(blocked), true);
                    conflict.CollectEditor(new[] { "ABReview.CodeConsumer", "Assembly-CSharp" });
                    Check(errors.Any(e => e.Contains(" → ") && e.Contains(blocked)), "required Editor dependency is emitted as a hard conflict, not silently omitted: " + blocked);
                }
                const string root = "Assets/EditorCompileFixture";
                Directory.CreateDirectory(root);
                File.WriteAllText(root + "/Text.txt", "ship text");
                Directory.CreateDirectory(root + "/Library/Nested");
                File.WriteAllText(root + "/Library/Math.hlsl", "#ifndef REVIEW_MATH\n#define REVIEW_MATH\n#include \"Nested/Color.hlsl\"\nfloat4 ReviewColor() { return ReviewConstant(); }\n#endif\n");
                File.WriteAllText(root + "/Library/Nested/Color.hlsl", "#ifndef REVIEW_COLOR\n#define REVIEW_COLOR\nfloat4 ReviewConstant() { return float4(0.25, 0.5, 0.75, 1); }\n#endif\n");
                File.WriteAllText(root + "/Library/Target.hlsl", "#pragma target 3.0\n");
                File.WriteAllText(root + "/Library/Unused.txt", "Do not copy neighboring files.");
                File.WriteAllText(root + "/Test.shader", "Shader \"ABGraph/EditorReview\" { Properties { _MainTex (\"Texture\", 2D) = \"white\" {} } SubShader { Pass { CGPROGRAM\n#pragma vertex vert\n#pragma fragment frag\n#include \"UnityCG.cginc\"\n#include_with_pragmas \"Library/Target.hlsl\"\n#include \"Library/Math.hlsl\"\nfloat4 vert(float4 p : POSITION) : SV_POSITION { return UnityObjectToClipPos(p); }\nfloat4 frag() : SV_Target { return ReviewColor(); }\nENDCG\n} } }");
                File.WriteAllText(root + "/Test.compute", "#pragma kernel CSMain\n#include \"Library/Math.hlsl\"\nRWStructuredBuffer<float4> Output;\n[numthreads(1,1,1)] void CSMain(uint3 id : SV_DispatchThreadID) { Output[id.x] = ReviewColor(); }\n");
                var texture = new Texture2D(2, 2); texture.Apply(); File.WriteAllBytes(root + "/Shared.png", texture.EncodeToPNG()); UnityEngine.Object.DestroyImmediate(texture);
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                var material = new Material(AssetDatabase.LoadAssetAtPath<Shader>(root + "/Test.shader")); material.mainTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(root + "/Shared.png"); AssetDatabase.CreateAsset(material, root + "/Shared.mat");
                foreach (string name in new[] { "BoatA", "BoatB" })
                {
                    var go = GameObject.CreatePrimitive(PrimitiveType.Quad); go.GetComponent<Renderer>().sharedMaterial = material;
                    if (name == "BoatA") go.AddComponent(AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("ReviewCodeConsumer")).First(t => t != null));
                    PrefabUtility.SaveAsPrefabAsset(go, root + "/" + name + ".prefab"); UnityEngine.Object.DestroyImmediate(go);
                }
                var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                var shaderObject = GameObject.CreatePrimitive(PrimitiveType.Quad); shaderObject.GetComponent<Renderer>().sharedMaterial = material;
                var probeType = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("ReviewPlayerProbe")).First(t => t != null);
                var probe = new GameObject("Runtime loading probe").AddComponent(probeType);
                probeType.GetField("textAddress").SetValue(probe, ABGraphPlanner.Address(root + "/Text.txt"));
                probeType.GetField("boatA").SetValue(probe, ABGraphPlanner.Address(root + "/BoatA.prefab"));
                probeType.GetField("boatB").SetValue(probe, ABGraphPlanner.Address(root + "/BoatB.prefab"));
                probeType.GetField("includeShader").SetValue(probe, AssetDatabase.LoadAssetAtPath<ComputeShader>(root + "/Test.compute"));
                EditorSceneManager.SaveScene(scene, root + "/Entry.unity"); AssetDatabase.SaveAssets(); AssetDatabase.Refresh();
                var graph = Graph(root + "/Text.txt", root + "/BoatA.prefab", root + "/BoatB.prefab");
                graph.playerSceneGuids.Add(AssetDatabase.AssetPathToGUID(root + "/Entry.unity"));
                graph.playerCopyGuids.Add(AssetDatabase.AssetPathToGUID(root + "/Test.compute"));
                graph.excludedCopyPaths.AddRange(new[] { "Assets/CodeCopyFixtures/Unused", "Assets/CodeCopyFixtures/Optional" });
                var copy = ABProjectPublisher.Preview(graph);
                Check(copy.Valid, "full publishing preview: " + string.Join(";", copy.errors));
                Check(copy.shaderIncludeFiles > 0 && copy.shaderCompilationReport.Any(r => r.Contains("Test.compute")), "actual Shader and Compute include sources are in copy plan");
                Check(copy.files.Any(f => f.relative == root + "/Library/Nested/Color.hlsl.meta") && !copy.files.Any(f => f.relative == root + "/Library/Unused.txt"), "include meta preserved without directory-wide copy");
                Check(copy.editorOnlyAssemblies.Contains("ABReview.ImplicitInspector") && !copy.codeAssemblies.Contains("ABReview.ImplicitInspector"), "Editor supplement is separate from Player source closure");
                Check(!copy.files.Any(f => f.relative.Contains("/Tooling/") || f.relative.Contains("code-adjacent-art")), "copy plan excludes unrelated authoring files");
                string staged = ABProjectPublisher.Stage(graph, copy, ABGraphBuilder.Build(graph));
                foreach (string name in new[] { "Authoring/ABReview.AuthoringBridge.asmdef", "AuthoringCore/ABReview.AuthoringCore.asmdef", "InspectorSupport/ABReview.ImplicitInspector.asmdef", "AuthoringShared/ABReview.AuthoringBridge.asmref" })
                    Check(File.ReadAllText("Assets/CodeCopyFixtures/" + name) == File.ReadAllText(Path.Combine(staged, "Assets/CodeCopyFixtures", name)), "copied assembly restrictions unchanged: " + name);
                var job = JsonUtility.FromJson<ABPlayerBuildJob>(File.ReadAllText(Path.Combine(staged, "ABPlayerBuildJob.json")));
                Check(job.editorOnlyAssemblies.Contains("ABReview.AuthoringBridge") && job.editorOnlyAssemblies.Contains("ABReview.ImplicitInspector"), "build job carries Editor exclusion audit requirements");
                File.WriteAllText("Logs/StagedProject.txt", staged);
                File.WriteAllLines("Logs/ABEditorCompilationReview.tsv", checks); Debug.Log("ABEditorCompilationReview PASS: " + checks.Count); EditorApplication.Exit(0);
            }
            catch (Exception ex) { File.WriteAllLines("Logs/ABEditorCompilationReview.tsv", checks.Concat(new[] { "FAIL\t" + ex })); Debug.LogException(ex); EditorApplication.Exit(1); }
        }
    }
}
