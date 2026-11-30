using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace ResourceBuildGraph.Tests
{
    public static partial class ABGraphReview
    {
        public static void RunRecovery()
        {
            if (!Path.GetFileName(Path.GetFullPath(".")).StartsWith("ABGraphValidation-", StringComparison.Ordinal)) throw new InvalidOperationException("Use the isolated validation project.");
            try
            {
                RunDirectoryArchiveLocks();
                ReviewPublicationRecovery();
                File.WriteAllLines("Logs/ABPublishRecoveryReview.tsv", checks);
                Debug.Log("ABPublishRecoveryReview PASS: " + checks.Count); EditorApplication.Exit(0);
            }
            catch (Exception ex) { File.WriteAllLines("Logs/ABPublishRecoveryReview.tsv", checks.Concat(new[] { "FAIL\t" + ex })); Debug.LogException(ex); EditorApplication.Exit(1); }
        }
        static void Rejected(Action action, string label)
        {
            bool refused = false; try { action(); } catch (InvalidOperationException) { refused = true; }
            Check(refused, label);
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        static extern SafeFileHandle CreateFileW(string path, uint access, FileShare share, IntPtr security,
            FileMode disposition, uint flags, IntPtr template);

        static SafeFileHandle OpenDirectory(string path, FileShare share)
        {
            // FILE_LIST_DIRECTORY and FILE_FLAG_BACKUP_SEMANTICS, as used by a directory viewer.
            var handle = CreateFileW(path, 1, share, IntPtr.Zero, FileMode.Open, 0x02000000, IntPtr.Zero);
            if (handle.IsInvalid) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
            return handle;
        }

        public static void RunDirectoryArchiveLocks()
        {
            if (Environment.OSVersion.Platform != PlatformID.Win32NT) return;
            var graph = ScriptableObject.CreateInstance<ABBuildGraph>();
            try
            {
                graph.useProjectVersion = false;
                graph.releaseVersion = "1.001";
                graph.outputRoot = "outPath/DirectoryLocks-" + Guid.NewGuid().ToString("N");
                var layout = ABOutputLayout.Resolve(graph);
                const string viewed = "Assets/StreamingAssets";
                const string sibling = "Packages";
                Directory.CreateDirectory(Path.Combine(layout.project, viewed));
                Directory.CreateDirectory(Path.Combine(layout.project, sibling));
                File.WriteAllText(Path.Combine(layout.project, viewed, "bundle"), "original bundle");
                File.WriteAllText(Path.Combine(layout.project, sibling, "manifest.json"), "{}");
                string status = Path.Combine(layout.root, "PLAYER_FAILED.txt");
                File.WriteAllText(status, "old status");
                bool ProjectIntact(string project) =>
                    File.ReadAllText(Path.Combine(project, viewed, "bundle")) == "original bundle" &&
                    File.ReadAllText(Path.Combine(project, sibling, "manifest.json")) == "{}";
                void CheckRolledBack()
                {
                    string archives = Path.Combine(layout.root, ".archives");
                    Check(ProjectIntact(layout.project) && File.ReadAllText(status) == "old status", "locked archive restored original bytes");
                    Check(Directory.GetDirectories(archives).All(a => Directory.GetFileSystemEntries(a).Length == 1 &&
                        File.ReadAllText(Path.Combine(a, "Archive.txt")).Contains("FAILED:")), "rollback left only the failure journal");
                }
                using (OpenDirectory(Path.Combine(layout.project, viewed), FileShare.ReadWrite | FileShare.Delete))
                {
                    using (OpenDirectory(Path.Combine(layout.project, sibling), FileShare.ReadWrite))
                        Rejected(() => ABPublishRecovery.Archive(ABPublishRecovery.Inspect(graph)), "exclusive child directory blocks archiving");
                    CheckRolledBack();
                    using (File.Open(status, FileMode.Open, FileAccess.Read, FileShare.None))
                        Rejected(() => ABPublishRecovery.Archive(ABPublishRecovery.Inspect(graph)), "later locked file rolls back the split Proj");
                    CheckRolledBack();
                    string saved = ABPublishRecovery.Archive(ABPublishRecovery.Inspect(graph));
                    Check(ProjectIntact(Path.Combine(saved, "Proj")) && File.ReadAllText(Path.Combine(saved, "PLAYER_FAILED.txt")) == "old status",
                        "retry archived old project and status while its directory viewer remained open");
                    Check(!Directory.Exists(layout.project) && !File.Exists(status) && Directory.GetFileSystemEntries(saved, ".pending-*").Length == 0 &&
                        File.ReadAllText(Path.Combine(saved, "Archive.txt")).Contains("COMPLETE"), "successful archive freed original names and cleared temporary entries");
                    Directory.CreateDirectory(Path.Combine(layout.project, viewed));
                    File.WriteAllText(Path.Combine(layout.project, viewed, "bundle"), "new bundle");
                    Check(ProjectIntact(Path.Combine(saved, "Proj")), "republishing into Proj preserves the archived bundle");
                }
                Debug.Log("ABDirectoryArchiveLocks PASS " + layout.root);
            }
            finally { UnityEngine.Object.DestroyImmediate(graph); }
        }

        static void ReviewPublicationRecovery()
        {
            const string assets = "Assets/PublicationRecoveryFixture";
            Directory.CreateDirectory(assets); File.WriteAllText(assets + "/Bundle.txt", "AB data"); File.WriteAllText(assets + "/ZLocked.txt", "copied only");
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            EditorSceneManager.SaveScene(scene, assets + "/Entry.unity"); AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            var graph = ScriptableObject.CreateInstance<ABBuildGraph>(); graph.hideFlags = HideFlags.DontUnloadUnusedAsset; graph.CreateDefault();
            AssetDatabase.CreateAsset(graph, assets + "/ReviewConfig.asset");
            graph.useProjectVersion = false; graph.releaseVersion = "1.100"; graph.outputRoot = "outPath/RecoveryCases";
            try
            {
                Rejected(() => ABOutputLayout.ValidateVersion("PLAYER_FAILED.txt"), "version cannot collide with a recovery/status filename");
                var layout = ABOutputLayout.Resolve(graph); Directory.CreateDirectory(layout.root);
                string old = Path.Combine(layout.root, "1.099"), unknown = Path.Combine(layout.root, "user-notes.txt");
                Directory.CreateDirectory(old); File.WriteAllText(Path.Combine(old, "keep.txt"), "other version"); File.WriteAllText(unknown, "not owned");
                Directory.CreateDirectory(layout.project); File.WriteAllText(Path.Combine(layout.project, "user-change.txt"), "never delete me");
                Directory.CreateDirectory(layout.work); File.WriteAllText(Path.Combine(layout.work, "STAGE_FAILED.txt"), "previous failure");
                Directory.CreateDirectory(layout.cdn); File.WriteAllText(Path.Combine(layout.cdn, "bundle"), "old AB");
                string pointer = Path.Combine(layout.root, "version.txt"); File.WriteAllText(pointer, "res=1.100\nfileList=abc");
                var before = ABPublishRecovery.Inspect(graph);
                Check(before.names.SequenceEqual(new[] { "Proj", "1.100", ".manifest_1.100", "version.txt" }), "archive whitelist covers partial Proj, current AB/work and matching pointer only");
                using (ABPublishRecovery.Acquire(layout.root)) Rejected(() => ABPublishRecovery.Archive(before), "concurrent output lease blocks archive");
                string started = Path.Combine(layout.root, "PLAYER_STARTED.txt"); File.WriteAllText(started, "PID=" + System.Diagnostics.Process.GetCurrentProcess().Id);
                Rejected(() => ABPublishRecovery.Archive(before), "stale archive confirmation cannot move newly added output");
                Rejected(() => ABPublishRecovery.Archive(ABPublishRecovery.Inspect(graph)), "active Player process blocks archive"); File.Delete(started);
                string failed = Path.Combine(layout.root, "PLAYER_FAILED.txt"); File.WriteAllText(failed, "locked status");
                var lockedPlan = ABPublishRecovery.Inspect(graph);
                using (File.Open(failed, FileMode.Open, FileAccess.Read, FileShare.None))
                    Rejected(() => ABPublishRecovery.Archive(lockedPlan), "archive move failure is reported, not treated as success");
                Check(File.Exists(Path.Combine(layout.project, "user-change.txt")) && File.Exists(Path.Combine(layout.cdn, "bundle")) && File.Exists(pointer), "partial archive failure rolls back already moved directories");
                string saved = ABPublishRecovery.Archive(ABPublishRecovery.Inspect(graph));
                Check(File.ReadAllText(Path.Combine(saved, "Proj/user-change.txt")) == "never delete me" && File.ReadAllText(Path.Combine(saved, "1.100/bundle")) == "old AB", "archive preserves user-edited Proj and old AB bytes");
                Check(File.ReadAllText(Path.Combine(saved, "Archive.txt")).Contains("COMPLETE") && !Directory.Exists(layout.project) && !Directory.Exists(layout.cdn) && !Directory.Exists(layout.work), "successful archive frees fixed names and records journal");
                Check(File.Exists(unknown) && File.ReadAllText(Path.Combine(old, "keep.txt")) == "other version", "archive preserves unknown root files and other versions");
                File.WriteAllText(pointer, "res=1.099\nfileList=prior");
                Check(!ABPublishRecovery.Inspect(graph).HasOutput, "another version's root pointer is not archived");

                // Acquire the writer only AFTER the hashed precheck, inside the AB
                // build callback, so this still tests post-build failure recovery.
                graph.nodes[0].sourceGuids.Add(AssetDatabase.AssetPathToGUID(assets + "/Bundle.txt"));
                graph.playerSceneGuids.Add(AssetDatabase.AssetPathToGUID(assets + "/Entry.unity")); graph.playerCopyGuids.Add(AssetDatabase.AssetPathToGUID(assets + "/ZLocked.txt"));
                graph.excludedPackageNames.AddRange(UnityEditor.PackageManager.PackageInfo.GetAllRegisteredPackages().Select(p => p.name));
                EditorUtility.SetDirty(graph); AssetDatabase.SaveAssets();
                string config = JsonUtility.ToJson(graph); var copy = ABProjectPublisher.Preview(graph);
                Check(copy.Valid, "generic recovery fixture has valid selective plan: " + string.Join(";", copy.errors));
                int archivesBefore = Directory.GetDirectories(Path.Combine(layout.root, ".archives")).Length;
                FileStream writer = null;
                try
                {
                    ABCopySnapshotBuildCallback.onIndexImport = () => writer = File.Open(assets + "/ZLocked.txt", FileMode.Open, FileAccess.Write, FileShare.ReadWrite);
                    Rejected(() => ABProjectPublisher.BuildAndStage(graph, false), "real post-AB copy failure is surfaced");
                    Check(writer != null, "writer acquired after precheck during actual AB construction");
                }
                finally { ABCopySnapshotBuildCallback.onIndexImport = null; writer?.Dispose(); }
                Check(!Directory.Exists(layout.project) && !Directory.Exists(Path.Combine(layout.root, ".p")) && !Directory.Exists(layout.work) && !Directory.Exists(layout.cdn), "failed publication leaves no fixed Proj, temporary project or same-version blockers");
                Check(Directory.GetDirectories(Path.Combine(layout.root, ".archives")).Length == archivesBefore + 1, "failed attempt is automatically preserved in a distinct archive");
                Check(File.ReadAllText(pointer).StartsWith("res=1.099", StringComparison.Ordinal), "failed publication never advances previous version pointer");
                string staged = ABProjectPublisher.BuildAndStage(graph, false);
                Check(staged == layout.project && File.Exists(Path.Combine(staged, "ABPlayerBuildJob.json")) && File.Exists(Path.Combine(staged, "Packages/manifest.json")), "same-version retry publishes a complete Proj without manual cleanup");
                Check(File.ReadAllText(pointer).StartsWith("res=1.100", StringComparison.Ordinal), "version pointer advances only after complete Proj publication");
                Check(config == JsonUtility.ToJson(graph), "recovery never edits graph configuration");
                var archivePlan = ABPublishRecovery.Inspect(graph);
                string oldStaged = File.ReadAllText(Path.Combine(staged, "ABPlayerBuildJob.json"));
                string rebuilt = ABProjectPublisher.BuildAndStage(graph, false, archivePlan);
                Check(rebuilt == layout.project && Directory.GetFiles(Path.Combine(layout.root, ".archives"), "ABPlayerBuildJob.json", SearchOption.AllDirectories).Any(f => File.ReadAllText(f) == oldStaged), "confirmed archive-and-republish preserves complete old Proj and rebuilds successfully");
                Check(File.Exists(unknown) && Directory.Exists(old), "repeat publication still leaves unrelated data untouched");
            }
            finally { /* Test configuration remains in this owned fixture as evidence. */ }
        }
    }
}
