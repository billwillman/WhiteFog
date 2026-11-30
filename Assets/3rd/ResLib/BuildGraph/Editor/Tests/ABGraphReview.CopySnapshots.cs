using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace ResourceBuildGraph.Tests
{
    // Inert unless explicitly armed by an isolated review. Runs once, after the
    // publisher's precheck and before Stage, just like a build serialization callback.
    sealed class ABCopySnapshotBuildCallback : AssetPostprocessor
    {
        internal static Action onIndexImport;
        static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved, string[] movedFrom)
        {
            if (onIndexImport == null || !imported.Any(p => p.StartsWith("Assets/ABGraphBuildTemp_", StringComparison.Ordinal) && p.EndsWith("/AssetBundles.xml", StringComparison.Ordinal))) return;
            var action = onIndexImport; onIndexImport = null; action();
        }
    }

    public static partial class ABGraphReview
    {
        public static void RunCopySnapshots()
        {
            if (!Path.GetFileName(Path.GetFullPath(".")).StartsWith("ABGraphValidation-", StringComparison.Ordinal)) throw new InvalidOperationException("Use the isolated validation project.");
            try
            {
                ReviewCopySnapshots(); ReviewPublicationRecovery();
                File.WriteAllLines("Logs/ABCopySnapshotsReview.tsv", checks);
                Debug.Log("ABCopySnapshotsReview PASS: " + checks.Count); EditorApplication.Exit(0);
            }
            catch (Exception ex) { File.WriteAllLines("Logs/ABCopySnapshotsReview.tsv", checks.Concat(new[] { "FAIL\t" + ex })); Debug.LogException(ex); EditorApplication.Exit(1); }
            finally { ABCopySnapshotBuildCallback.onIndexImport = null; }
        }

        static void ReviewCopySnapshots()
        {
            string root = Path.GetFullPath("Logs/CopySnapshotFixture"); Directory.CreateDirectory(root);
            string source = Path.Combine(root, "Settings.asset"), target = Path.Combine(root, "Copy.asset");
            File.WriteAllText(source, "AAAA");
            var snapshot = ABCopySnapshot.Capture(source, "Assets/Arbitrary/Settings.asset", "test");
            Check(snapshot.bytes == 4 && snapshot.contentSha256.Length == 64 && snapshot.modifiedUtc == snapshot.snapshotModifiedUtc, "snapshot captures content hash, byte count and original timestamp");
            ABCopySnapshot.Validate(snapshot); Check(snapshot.metadataRefreshes == 0, "unchanged input retains cheap metadata guard");
            File.SetLastWriteTimeUtc(source, new DateTime(snapshot.modifiedUtc, DateTimeKind.Utc).AddSeconds(10));
            ABCopySnapshot.Validate(snapshot);
            Check(snapshot.metadataRefreshes == 1 && snapshot.modifiedUtc != snapshot.snapshotModifiedUtc, "timestamp-only rewrite accepted after identical SHA256, original audit time preserved");
            ABCopySnapshot.Validate(snapshot); Check(snapshot.metadataRefreshes == 1, "accepted timestamp is not repeatedly counted");
            File.Copy(source, target); ABCopySnapshot.VerifyCopy(snapshot, target); Check(true, "copied bytes match immutable snapshot");
            File.WriteAllText(target, "BBBB"); Rejected(() => ABCopySnapshot.VerifyCopy(snapshot, target), "same-sized corrupt copied file rejected");
            File.WriteAllText(source, "BBBB"); File.SetLastWriteTimeUtc(source, new DateTime(snapshot.modifiedUtc, DateTimeKind.Utc).AddSeconds(10));
            Rejected(() => ABCopySnapshot.Validate(snapshot), "real same-size content change rejected even if timestamp also changes");
            Check(snapshot.contentSha256 != ABCopySnapshot.Capture(target, "target", "test").contentSha256, "failed validation does not adopt changed content hash");
            File.SetLastWriteTimeUtc(source, new DateTime(snapshot.modifiedUtc, DateTimeKind.Utc));
            Rejected(() => ABCopySnapshot.Validate(snapshot, true), "post-build content verification rejects changed bytes with restored timestamp");
            File.WriteAllText(source, "LONGER"); Rejected(() => ABCopySnapshot.Validate(snapshot), "changed length rejected");
            File.Delete(source); Rejected(() => ABCopySnapshot.Validate(snapshot), "deleted input rejected");
            File.WriteAllText(source, "AAAA");
            ABCopySnapshot.Validate(snapshot, true); Check(true, "original bytes with rewritten timestamp become valid again");
            var oldPlan = new ProjectCopyFile { source = source, relative = "test", bytes = 4, modifiedUtc = File.GetLastWriteTimeUtc(source).Ticks };
            Rejected(() => ABCopySnapshot.Validate(oldPlan), "unfingerprinted stale plan cannot silently bypass integrity checks");

            const string assets = "Assets/CopySnapshotFixture";
            Directory.CreateDirectory(assets); File.WriteAllText(assets + "/Bundle.txt", "AB fixture"); File.WriteAllText(assets + "/Settings.txt", "AAAA");
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            EditorSceneManager.SaveScene(scene, assets + "/Entry.unity"); AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            var graph = Graph(assets + "/Bundle.txt"); graph.outputRoot = "outPath/Snapshot";
            graph.playerSceneGuids.Add(AssetDatabase.AssetPathToGUID(assets + "/Entry.unity")); graph.playerCopyGuids.Add(AssetDatabase.AssetPathToGUID(assets + "/Settings.txt"));
            graph.excludedPackageNames.AddRange(UnityEditor.PackageManager.PackageInfo.GetAllRegisteredPackages().Select(p => p.name));
            try
            {
                bool touched = false;
                ABCopySnapshotBuildCallback.onIndexImport = () => { touched = true; File.SetLastWriteTimeUtc(assets + "/Settings.txt", File.GetLastWriteTimeUtc(assets + "/Settings.txt").AddSeconds(10)); };
                string staged = ABProjectPublisher.BuildAndStage(graph, false);
                Check(touched && File.ReadAllText(Path.Combine(staged, assets, "Settings.txt")) == "AAAA", "real AB callback timestamp rewrite no longer blocks Proj publishing");
                string reports = File.ReadAllText(Path.Combine(staged, "ABBuildReports.txt"));
                string row = File.ReadAllLines(Path.Combine(reports, "SourceSnapshot.tsv")).Single(s => s.StartsWith(assets + "/Settings.txt\t", StringComparison.Ordinal));
                Check(row.EndsWith("\t1", StringComparison.Ordinal), "metadata-only acceptance recorded in build report");
                Check(Directory.GetFiles(ABOutputLayout.Resolve(graph).work).All(p => p.EndsWith(".manifest", StringComparison.Ordinal)), "fingerprint reports never pollute manifest output");
                var archive = ABPublishRecovery.Inspect(graph); bool changed = false;
                ABCopySnapshotBuildCallback.onIndexImport = () => { changed = true; var time = File.GetLastWriteTimeUtc(assets + "/Settings.txt"); File.WriteAllText(assets + "/Settings.txt", "BBBB"); File.SetLastWriteTimeUtc(assets + "/Settings.txt", time); };
                string failure = ""; try { ABProjectPublisher.BuildAndStage(graph, false, archive); } catch (InvalidOperationException ex) { failure = ex.Message; }
                Check(changed && failure.Contains("内容已变化") && failure.Contains("SHA-256") && failure.Contains("Settings.txt"), "real post-AB same-size same-timestamp content change fails with specific hashes");
                var layout = ABOutputLayout.Resolve(graph);
                Check(!Directory.Exists(layout.project) && !Directory.Exists(layout.work) && !Directory.Exists(layout.cdn), "failed content validation archives current output and unblocks retry");
                Check(Directory.GetFiles(Path.Combine(layout.root, ".archives"), "Settings.txt", SearchOption.AllDirectories).Any(p => File.ReadAllText(p) == "AAAA"), "previous good Proj survives failed publication in archive");
                File.WriteAllText(assets + "/Settings.txt", "AAAA"); AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                staged = ABProjectPublisher.BuildAndStage(graph, false);
                Check(File.ReadAllText(Path.Combine(staged, assets, "Settings.txt")) == "AAAA", "same-version retry succeeds after genuine content issue resolved");
            }
            finally { ABCopySnapshotBuildCallback.onIndexImport = null; UnityEngine.Object.DestroyImmediate(graph); }
        }
    }
}
