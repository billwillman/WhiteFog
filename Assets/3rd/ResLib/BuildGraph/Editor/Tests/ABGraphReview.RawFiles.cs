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
        public static void RunRawFiles()
        {
            string project = Path.GetFullPath(".");
            if (!Path.GetFileName(project).StartsWith("ABGraphValidation-", StringComparison.Ordinal)) throw new InvalidOperationException("Use isolated review.");
            try
            {
                ReviewRawFiles(project);
                File.WriteAllLines("Logs/ABRawFilesReview.tsv", checks);
                Debug.Log("ABRawFilesReview PASS: " + checks.Count); EditorApplication.Exit(0);
            }
            catch (Exception ex) { File.WriteAllLines("Logs/ABRawFilesReview.tsv", checks.Concat(new[] { "FAIL\t" + ex })); Debug.LogException(ex); EditorApplication.Exit(1); }
        }

        static void RawRejected(Action action, string label)
        {
            bool failed = false;
            try { action(); } catch (InvalidOperationException) { failed = true; } catch (IOException) { failed = true; }
            Check(failed, label);
        }

        static void ReviewRawFiles(string project)
        {
            const string root = "Assets/RawFilesFixture", data = root + "/Data";
            Directory.CreateDirectory(data + "/Sub"); Directory.CreateDirectory(data + "/.Hidden");
            File.WriteAllBytes(data + "/Index.bin", new byte[] { 0, 1, 2, 255 });
            File.WriteAllText(data + "/Sub/Chunk.dat", "stream data");
            File.WriteAllText(data + "/Sub/Skip.dat", "excluded");
            File.WriteAllText(data + "/Debug.old", "not runtime");
            File.WriteAllText(data + "/.Hidden/No.dat", "hidden");
            var rule = new ABRawCopyRule { sourcePath = data, targetDirectory = "RuntimeData", includePattern = "*.bin;*.dat", excludePattern = "*/Skip.*", requiredFiles = "Index.bin;Sub/Chunk.dat" };
            Func<ABRawFileCopy> scan = () => ABRawFileCopy.Capture(project, new[] { rule });
            var raw = scan();
            Check(raw.entries.Count == 2 && raw.entries.Any(e => e.relative.EndsWith("RuntimeData/Sub/Chunk.dat", StringComparison.Ordinal)), "generic recursive rules preserve paths and honor include/exclude/hidden files");
            var plan = new ProjectCopyPlan(); raw.AppendTo(plan, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
            Check(plan.rawFileCount == 2 && plan.rawFileBytes == 15 && plan.files.All(f => f.rawFile && f.contentSha256.Length == 64), "raw data receives immutable byte/hash snapshots");
            Check(ABRawFileCopy.Capture(project, new[] { rule, rule }).entries.Count == 2, "identical overlapping rules deduplicate");
            rule.enabled = false; Check(scan().entries.Count == 0, "disabled rules are ignored"); rule.enabled = true;
            rule.recursive = false; RawRejected(() => scan(), "required nested file cannot be silently dropped by disabling recursion");
            rule.requiredFiles = "Index.bin"; Check(scan().entries.Count == 1, "nonrecursive source keeps direct files only"); rule.recursive = true;
            rule.includePattern = "*.missing"; RawRejected(() => scan(), "empty match rejected"); rule.includePattern = "*.bin;*.dat";
            rule.requiredFiles = "Missing.bin"; RawRejected(() => scan(), "missing required entry rejected"); rule.requiredFiles = "Index.bin";
            rule.excludePattern = "Index.bin"; RawRejected(() => scan(), "required file filtered out is rejected"); rule.excludePattern = "*/Skip.*";
            rule.sourcePath = data + "/Missing"; RawRejected(() => scan(), "missing source rejected"); rule.sourcePath = data;
            foreach (string path in new[] { "../Escape", "/absolute", "D:/absolute", "Bad/../x", "Bad//x", "Bad/CON", "Bad/x.", "Bad/a\tb" })
            { rule.targetDirectory = path; RawRejected(() => scan(), "unsafe target rejected: " + path); }
            rule.targetDirectory = "Windows"; RawRejected(() => scan(), "cannot overwrite generated AB platform directory"); rule.targetDirectory = "RuntimeData";
            rule.sourcePath = "Assets/StreamingAssets"; RawRejected(() => scan(), "cannot select whole StreamingAssets including old AB");
            rule.sourcePath = "Assets/../Outside"; RawRejected(() => scan(), "source traversal rejected");
            rule.sourcePath = data + "/Index.bin"; Check(scan().entries.Count == 1, "individual raw file supported"); rule.sourcePath = data;
            var alias = new ABRawCopyRule { sourcePath = data, targetDirectory = "runtimedata", includePattern = "*.bin" };
            RawRejected(() => ABRawFileCopy.Capture(project, new[] { rule, alias }), "case-only destination conflict rejected");
            string extra = data + "/New.dat"; File.WriteAllText(extra, "new"); RawRejected(raw.ValidateInventory, "file added after preview rejected"); File.Delete(extra);
            File.Move(data + "/Sub/Chunk.dat", data + "/Sub/Moved.dat"); RawRejected(raw.ValidateInventory, "file removed or renamed after preview rejected"); File.Move(data + "/Sub/Moved.dat", data + "/Sub/Chunk.dat"); raw.ValidateInventory();
            var collision = new ProjectCopyPlan(); collision.files.Add(new ProjectCopyFile { source = "different", relative = plan.files[0].relative });
            RawRejected(() => raw.AppendTo(collision, new HashSet<string>(collision.files.Select(f => f.relative))), "existing different copy target rejected without overwriting");
            var prefix = new ABRawCopyRule { sourcePath = data + "/Index.bin", targetDirectory = "RuntimeData/Index.bin" };
            RawRejected(() => ABRawFileCopy.Capture(project, new[] { rule, prefix }).AppendTo(new ProjectCopyPlan(), new HashSet<string>()), "file-directory collision between rules rejected");
            string staged = Path.GetFullPath("Logs/RawFixtureCopy"); Directory.CreateDirectory(staged);
            foreach (var file in plan.files) { string to = Path.Combine(staged, file.relative); Directory.CreateDirectory(Path.GetDirectoryName(to)); File.Copy(file.source, to); ABCopySnapshot.VerifyCopy(file, to); }
            ABRawFileCopy.WriteManifest(staged, plan);
            string manifest = Path.Combine(staged, ABPlayerBuildEntry.RawManifestName), payload = Path.Combine(staged, "Assets/StreamingAssets");
            ABPlayerBuildEntry.ValidateRawFiles(manifest, payload, 2); Check(true, "standalone Player validator accepts complete matching files");
            RawRejected(() => ABPlayerBuildEntry.ValidateRawFiles(manifest, payload, 3), "manifest file count mismatch rejected");
            string corrupt = Path.Combine(staged, plan.files[0].relative); byte[] saved = File.ReadAllBytes(corrupt); File.WriteAllBytes(corrupt, new byte[saved.Length]);
            RawRejected(() => ABPlayerBuildEntry.ValidateRawFiles(manifest, payload, 2), "Player payload same-size corruption rejected");
            File.Delete(corrupt); RawRejected(() => ABPlayerBuildEntry.ValidateRawFiles(manifest, payload, 2), "Player payload missing file rejected"); File.WriteAllBytes(corrupt, saved);
            string text = File.ReadAllText(manifest); File.WriteAllText(manifest, text.Replace("RuntimeData/Index.bin", "../Index.bin"));
            RawRejected(() => ABPlayerBuildEntry.ValidateRawFiles(manifest, payload, 2), "manifest traversal rejected"); File.WriteAllText(manifest, text);
            File.Move(manifest, manifest + ".saved"); RawRejected(() => ABPlayerBuildEntry.ValidateRawFiles(manifest, payload, 2), "missing manifest rejected"); File.Move(manifest + ".saved", manifest);
            ABPlayerBuildEntry.ValidateRawFiles("absent", "absent", 0); Check(true, "older no-raw-data jobs remain compatible");

            // Inspect the checked-in configuration against real source files, read-only.
            string authoring = Directory.GetParent(project).Parent.FullName;
            var configured = AssetDatabase.LoadAssetAtPath<ABBuildGraph>("Assets/3rd/ResLib/BuildGraph/Editor/ABBuildGraph.asset");
            if (configured != null && configured.rawCopyRules.Count > 0)
            {
                var actual = new ProjectCopyPlan();
                ABRawFileCopy.Capture(authoring, configured.rawCopyRules).AppendTo(actual, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
                ABRawFileCopy.WriteManifest(Path.GetFullPath("Logs"), actual);
                File.WriteAllText("Logs/ConfiguredRawFiles.txt", "files=" + actual.rawFileCount + "\nbytes=" + actual.rawFileBytes);
                Check(actual.rawFileCount > 0 && actual.files.All(f => f.contentSha256.Length == 64), "actual saved configuration selects and hashes existing authoring payload read-only");
            }

            File.WriteAllText(root + "/Bundle.txt", "AB fixture");
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            EditorSceneManager.SaveScene(scene, root + "/Entry.unity"); AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            var graph = Graph(root + "/Bundle.txt"); graph.outputRoot = "outPath/RawFiles";
            graph.playerSceneGuids.Add(AssetDatabase.AssetPathToGUID(root + "/Entry.unity"));
            graph.rawCopyRules.Add(rule); graph.excludedCopyPaths.Add(data);
            graph.excludedPackageNames.AddRange(UnityEditor.PackageManager.PackageInfo.GetAllRegisteredPackages().Select(p => p.name));
            try
            {
                var preview = ABProjectPublisher.Preview(graph);
                Check(preview.Valid && preview.rawFileCount == 2, "real Preview explicitly copies raw data despite Unity directory exclusion: " + string.Join(" | ", preview.errors.Take(2)));
                Check(!preview.dependencies.assets.Any(a => a.path.StartsWith(data + "/", StringComparison.Ordinal)), "raw data does not enter Unity asset dependency classification");
                Check(!preview.files.Any(f => f.rawFile && f.relative.EndsWith(".meta", StringComparison.OrdinalIgnoreCase)), "Unity-generated meta excluded from raw payload");
                string output = ABProjectPublisher.BuildAndStage(graph, false);
                var job = JsonUtility.FromJson<ABPlayerBuildJob>(File.ReadAllText(Path.Combine(output, "ABPlayerBuildJob.json")));
                Check(job.rawFileCount == 2, "real AB + Proj publishes raw count into standalone job");
                ABPlayerBuildEntry.ValidateRawFiles(Path.Combine(output, ABPlayerBuildEntry.RawManifestName), Path.Combine(output, "Assets/StreamingAssets"), 2);
                Check(File.ReadAllText(Path.Combine(output, "Assets/StreamingAssets/RuntimeData/Sub/Chunk.dat")) == "stream data", "real Proj contains exact original binary-relative payload");
                Check(Directory.Exists(Path.Combine(output, "Assets/StreamingAssets/Windows")), "raw files coexist with generated ResourceManager AB directory");
                Check(!File.Exists(Path.Combine(output, data, "Index.bin")), "remapped raw source is not also copied as Unity asset");
                File.WriteAllText("Logs/StagedProject.txt", output);
                // Use an actual AB-supported TextAsset, not an unrecognized .bin importer.
                graph.rawCopyRules.Add(new ABRawCopyRule { sourcePath = root + "/Bundle.txt", targetDirectory = "Duplicate" });
                var conflict = ABProjectPublisher.Preview(graph);
                Check(!conflict.Valid && conflict.errors.Any(e => e.Contains("同时被 AB")), "raw file also included in AB is rejected instead of duplicating payload: " + string.Join(" | ", conflict.errors.Take(2)));
            }
            finally { UnityEngine.Object.DestroyImmediate(graph); }
        }
    }
}
