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
        public static void RunSpecialFolders()
        {
            if (!Path.GetFileName(Path.GetFullPath(".")).StartsWith("ABGraphValidation-", StringComparison.Ordinal)) throw new InvalidOperationException("Use isolated review.");
            try
            {
                ReviewSpecialFolders();
                File.WriteAllLines("Logs/ABSpecialFoldersReview.tsv", checks);
                Debug.Log("ABSpecialFoldersReview PASS: " + checks.Count); EditorApplication.Exit(0);
            }
            catch (Exception ex) { File.WriteAllLines("Logs/ABSpecialFoldersReview.tsv", checks.Concat(new[] { "FAIL\t" + ex })); Debug.LogException(ex); EditorApplication.Exit(1); }
        }

        static void ReviewSpecialFolders()
        {
            foreach (string path in new[] { "Assets/StreamingAssets", "Assets/StreamingAssets/Any/Data.bin", "Assets\\streamingassets\\Any" })
                Check(ABPublishPaths.IsStreaming(path) && ABPublishPaths.OrdinaryInputError(path).Length > 0, "streaming directory/subdirectory/file has single owner: " + path);
            foreach (string path in new[] { "Assets/StreamingAssetsBackup", "Assets/Module/StreamingAssets", "Assets/Resources/StreamingAssets" })
                Check(!ABPublishPaths.IsStreaming(path), "only the actual root special directory is recognized: " + path);
            Check(ABPublishPaths.IsPlatformBundle("Assets/StreamingAssets/Windows/file") && !ABPublishPaths.IsPlatformBundle("Assets/StreamingAssets/WindowsData"), "platform AB boundary is exact");
            Check(ABPublishPaths.FolderHint("Assets/Gizmos").Contains("编辑器") && ABPublishPaths.FolderHint("Assets/Editor Default Resources").Contains("非运行时"), "editor resource special directories are labeled");
            Check(ABPublishPaths.FolderHint("Assets/Module/Resources").Contains("选入 Proj"), "nested Resources label describes selection scope");
            Check(!ABPublishPaths.IsRuntimeResources("Assets/Module/Editor/Resources/Icon.png"), "Editor Resources is not counted as runtime Resources");
            Check(ABPublishPaths.FolderHint("Assets/Editor").Contains("程序集") && ABPublishPaths.FolderHint("Assets/Plugins").Contains("平台"), "Editor and Plugins labels do not overrule assembly/importer settings");
            Check(ABPublishPaths.FolderHint("Packages/Test").Contains("包依赖") && ABPublishPaths.FolderHint("ProjectSettings").Contains("工程配置"), "project-level management labels");
            Check(ABPublishPaths.FolderHint("Logs").Contains("不参与") && ABPublishPaths.FolderHint("Assets/Logs") == "", "cache policy does not accidentally exclude business directories");

            var graph = ScriptableObject.CreateInstance<ABBuildGraph>();
            string sandbox = Path.GetFullPath("Logs/FolderPolicyFixture");
            foreach (string folder in new[] { "Assets/StreamingAssets/Data", "Assets/StreamingAssets/Windows", "Assets/Module/StreamingAssets", "Assets/Resources" }) Directory.CreateDirectory(Path.Combine(sandbox, folder));
            foreach (string file in new[] { "Assets/StreamingAssets/Data/a.bin", "Assets/StreamingAssets/Windows/old", "Assets/Module/StreamingAssets/ordinary.txt", "Assets/Resources/data.txt" }) File.WriteAllText(Path.Combine(sandbox, file), "payload");
            try
            {
                var files = ABProjectPublisher.OrdinaryInputFiles(graph, sandbox, "Assets").ToArray();
                Check(files.Length == 2 && files.Any(f => f.Contains("Resources")) && files.Any(f => f.Contains("Module")), "actual parent directory enumeration skips StreamingAssets without skipping ordinary names or Resources");
                graph.excludedCopyPaths.Add("Assets/StreamingAssets"); graph.excludedCopyPaths.Add("Assets/StreamingAssets/Data"); graph.excludedCopyPaths.Add("Assets/Resources");
                Check(!ABProjectPublisher.IsExcluded(graph, "Assets/StreamingAssets/Data/a.bin") && ABProjectPublisher.IgnoredBy(graph, "Assets/StreamingAssets/Data/a.bin") == "", "legacy StreamingAssets exclusion no longer controls ordinary classification");
                Check(ABProjectPublisher.IsExcluded(graph, "Assets/Resources/data.txt"), "ordinary resource exclusions still apply");
                RawRejected(() => ABProjectPublisher.OrdinaryInputFiles(graph, sandbox, "Assets/StreamingAssets").ToArray(), "explicit old input fails even when also excluded");
                graph.rawCopyRules.Add(new ABRawCopyRule { sourcePath = "Assets/StreamingAssets/Data", targetDirectory = "CustomData", includePattern = "*.bin" });
                string rules = JsonUtility.ToJson(graph.rawCopyRules[0]);
                Check(ABPublishPaths.ClearLegacyStreamingExclusions(graph) == 2 && graph.excludedCopyPaths.SequenceEqual(new[] { "Assets/3rd/ResLib/Editor", "Assets/3rd/ResLib/BuildGraph", "Assets/Resources" }), "legacy cleanup affects only StreamingAssets exclusions");
                Check(JsonUtility.ToJson(graph.rawCopyRules[0]) == rules && ABRawFileCopy.Capture(sandbox, graph.rawCopyRules).entries.Count == 1, "cleanup preserves raw configuration and payload selection");
            }
            finally { UnityEngine.Object.DestroyImmediate(graph); }

            const string root = "Assets/SpecialFoldersFixture", stream = "Assets/StreamingAssets/CustomRuntime", resources = root + "/Module/Resources";
            Directory.CreateDirectory(stream); Directory.CreateDirectory(resources); Directory.CreateDirectory(root + "/ExternalData");
            File.WriteAllText(stream + "/Keep.bytes", "stream payload"); File.WriteAllText(stream + "/Skip.old", "not selected");
            File.WriteAllText(root + "/ExternalData/Extra.bin", "external payload");
            File.WriteAllText(resources + "/Runtime.txt", "resources payload"); File.WriteAllText(resources + "/NotSelected.txt", "not selected");
            File.WriteAllText(root + "/Bundle.txt", "AB payload");
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            EditorSceneManager.SaveScene(scene, root + "/Entry.unity"); AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            graph = Graph(root + "/Bundle.txt"); graph.outputRoot = "outPath/SpecialFolders";
            graph.playerSceneGuids.Add(AssetDatabase.AssetPathToGUID(root + "/Entry.unity"));
            graph.excludedPackageNames.AddRange(UnityEditor.PackageManager.PackageInfo.GetAllRegisteredPackages().Select(p => p.name));
            graph.rawCopyRules.Add(new ABRawCopyRule { sourcePath = stream, targetDirectory = "CustomRuntime", includePattern = "*.bytes" });
            graph.rawCopyRules.Add(new ABRawCopyRule { sourcePath = root + "/ExternalData", targetDirectory = "CustomRuntime/External", includePattern = "*.bin" });
            try
            {
                graph.playerCopyGuids.Add(AssetDatabase.AssetPathToGUID(stream)); graph.excludedCopyPaths.Add(stream);
                var preview = ABProjectPublisher.Preview(graph);
                Check(!preview.Valid && preview.errors.Any(e => e.Contains("原始文件独立管理")), "real preview rejects legacy StreamingAssets ordinary input rather than silently skipping it");
                graph.playerCopyGuids.Clear(); graph.allowedCopyFiles.Add(stream + "/Keep.bytes");
                preview = ABProjectPublisher.Preview(graph);
                Check(!preview.Valid && preview.errors.Any(e => e.Contains("单文件例外")), "single-file exceptions cannot bypass ownership"); graph.allowedCopyFiles.Clear();
                graph.playerCopyGuids.Add(AssetDatabase.AssetPathToGUID(resources + "/Runtime.txt"));
                preview = ABProjectPublisher.Preview(graph);
                Check(preview.Valid && preview.rawFileCount == 2, "real preview accepts independent raw rules and selected Resources: " + string.Join(" | ", preview.errors));
                Check(preview.files.Any(f => f.relative == resources + "/Runtime.txt") && !preview.files.Any(f => f.relative.EndsWith("NotSelected.txt", StringComparison.Ordinal)), "Resources hint does not expand collection scope");
                Check(preview.notes.Any(n => n.Contains("Resources 文件 1 个")), "preview explains selected Resources will enter Player");
                Check(preview.files.Where(f => f.relative.StartsWith("Assets/StreamingAssets/", StringComparison.Ordinal)).All(f => f.rawFile), "every source StreamingAssets file comes only through the raw channel");
                var before = preview.files.Where(f => f.rawFile).Select(f => f.relative).ToArray();
                ABPublishPaths.ClearLegacyStreamingExclusions(graph); preview = ABProjectPublisher.Preview(graph);
                Check(preview.Valid && before.SequenceEqual(preview.files.Where(f => f.rawFile).Select(f => f.relative)), "removing legacy exclusion does not change selected raw payload");
                graph.rawCopyRules.ForEach(r => r.enabled = false); preview = ABProjectPublisher.Preview(graph);
                Check(preview.Valid && preview.rawFileCount == 0 && !preview.files.Any(f => f.relative.StartsWith("Assets/StreamingAssets/", StringComparison.Ordinal)), "no enabled rule means no source StreamingAssets collection"); graph.rawCopyRules.ForEach(r => r.enabled = true);
                graph.nodes[0].sourceGuids.Add(AssetDatabase.AssetPathToGUID(stream + "/Keep.bytes")); preview = ABProjectPublisher.Preview(graph);
                Check(!preview.Valid && preview.errors.Any(e => e.Contains("不能作为运行时 AB 资源") && e.Contains(stream)) && !preview.dependencies.BundlePaths.Any(ABPublishPaths.IsStreaming), "existing AB planner rejects direct StreamingAssets input before dependency collection: " + string.Join(" | ", preview.errors)); graph.nodes[0].sourceGuids.RemoveAt(1);
                // A serialized Unity asset reference into StreamingAssets is not repaired by copying raw bytes.
                var holder = ScriptableObject.CreateInstance<ABSpecialFoldersReference>(); holder.data = AssetDatabase.LoadMainAssetAtPath(stream + "/Keep.bytes");
                Check(holder.data != null, "reference fixture holds the actual imported raw-file object");
                AssetDatabase.CreateAsset(holder, root + "/Reference.asset"); AssetDatabase.SaveAssets();
                graph.playerCopyGuids.Add(AssetDatabase.AssetPathToGUID(root + "/Reference.asset")); preview = ABProjectPublisher.Preview(graph);
                Check(!preview.Valid && preview.errors.Any(e => e.Contains("Unity 资产依赖指向 StreamingAssets")), "Unity reference fails with actionable dependency message even when raw rule covers bytes"); graph.playerCopyGuids.RemoveAt(1);
                string output = ABProjectPublisher.BuildAndStage(graph, false);
                ABPlayerBuildEntry.ValidateRawFiles(Path.Combine(output, ABPlayerBuildEntry.RawManifestName), Path.Combine(output, "Assets/StreamingAssets"), 2);
                Check(File.Exists(Path.Combine(output, "Assets/StreamingAssets/CustomRuntime/Keep.bytes")) && !File.Exists(Path.Combine(output, stream + "/Skip.old")), "real AB + Proj preserves selected payload and excludes unmatched files");
                Check(File.Exists(Path.Combine(output, resources + "/Runtime.txt")) && !File.Exists(Path.Combine(output, resources + "/NotSelected.txt")), "real Proj keeps only explicitly selected Resources");
                Check(Directory.Exists(Path.Combine(output, "Assets/StreamingAssets/Windows")), "generated platform AB coexists with independent raw data");
                File.WriteAllText("Logs/StagedProject.txt", output);
            }
            finally { UnityEngine.Object.DestroyImmediate(graph); }
        }
    }
}
