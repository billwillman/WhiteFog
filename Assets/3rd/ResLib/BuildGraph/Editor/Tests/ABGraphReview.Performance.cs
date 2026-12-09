using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using UnityEditor;
using UnityEngine;

namespace ResourceBuildGraph.Tests
{
    public static partial class ABGraphReview
    {
        public static void RunPerformance()
        {
            string project = Path.GetFullPath(".");
            if (!Path.GetFileName(project).StartsWith("ABGraphValidation-", StringComparison.Ordinal)) throw new InvalidOperationException("Use isolated review.");
            try
            {
                ReviewParallelFiles(); ReviewIncrementalBundles();
                ReviewCopySnapshots(); ReviewPublicationRecovery(); ReviewRawFiles(project);
                File.WriteAllLines("Logs/ABPerformanceReview.tsv", checks);
                UnityEngine.Debug.Log("ABPerformanceReview PASS: " + checks.Count); EditorApplication.Exit(0);
            }
            catch (Exception ex) { File.WriteAllLines("Logs/ABPerformanceReview.tsv", checks.Concat(new[] { "FAIL\t" + ex })); UnityEngine.Debug.LogException(ex); EditorApplication.Exit(1); }
            finally { ABCopySnapshotBuildCallback.onIndexImport = null; }
        }

        static void ReviewParallelFiles()
        {
            int main = Thread.CurrentThread.ManagedThreadId, active = 0, peak = 0, progressThread = main;
            object gate = new object();
            ABFileWork.Run(Enumerable.Range(0, 24).ToArray(), 3, (i, token) =>
            {
                if (Thread.CurrentThread.ManagedThreadId == main) throw new InvalidOperationException("File operation ran on caller");
                lock (gate) { active++; peak = Math.Max(peak, active); }
                try { Thread.Sleep(15); } finally { lock (gate) active--; }
            }, (done, total) => { if (Thread.CurrentThread.ManagedThreadId != main) progressThread = -1; });
            Check(active == 0 && peak > 1 && peak <= 3, "file work is parallel and bounded by requested workers");
            Check(progressThread == main, "progress runs only on caller thread");
            Check(ABFileWork.Workers(0) == 2 && ABFileWork.Workers(99) == 8 && ABFileWork.Workers(1) == 1, "old configs default to two workers with hard maximum eight");

            bool cancelled = false;
            try
            {
                ABFileWork.Run(Enumerable.Range(0, 64).ToArray(), 2, (i, token) =>
                {
                    Interlocked.Increment(ref active);
                    try { while (true) { token.ThrowIfCancellationRequested(); Thread.Sleep(5); } }
                    finally { Interlocked.Decrement(ref active); }
                }, (done, total) => { throw new OperationCanceledException("test cancellation"); });
            }
            catch (OperationCanceledException) { cancelled = true; }
            Check(cancelled && active == 0, "cancel joins all workers before returning to recovery");
            bool failed = false;
            try { ABFileWork.Run(new[] { 0, 1, 2 }, 2, (i, token) => { throw new IOException("original file error"); }); }
            catch (IOException ex) { failed = ex.Message == "original file error"; }
            Check(failed, "worker errors preserve original type and message");

            string root = Path.GetFullPath("Logs/ParallelFiles"); Directory.CreateDirectory(root);
            var data = new byte[2 * 1024 * 1024]; new System.Random(1234).NextBytes(data);
            var files = new List<ProjectCopyFile>();
            for (int i = 0; i < 32; i++)
            {
                string path = Path.Combine(root, i + ".bin"); File.WriteAllBytes(path, data);
                files.Add(ABCopySnapshot.Describe(path, i + ".bin", "parallel fixture"));
            }
            var watch = Stopwatch.StartNew();
            ABFileWork.Run(files, 1, "serial fixture", ABCopySnapshot.Fingerprint);
            double serial = watch.Elapsed.TotalSeconds;
            string[] hashes = files.Select(f => f.contentSha256).ToArray();
            watch.Restart(); ABFileWork.Run(files, 2, "parallel fixture", ABCopySnapshot.Fingerprint);
            double parallel = watch.Elapsed.TotalSeconds;
            Check(files.Select(f => f.contentSha256).SequenceEqual(hashes), "serial and parallel SHA256 outputs identical");
            using (var sha = System.Security.Cryptography.SHA256.Create())
                Check(hashes[0] == BitConverter.ToString(sha.ComputeHash(data)).Replace("-", "").ToLowerInvariant(), "chunked cancellable hashing matches standard SHA256");
            ABFileWork.Run(files, 2, "copy fixture", (file, token) =>
            { string dest = file.source + ".copy"; File.Copy(file.source, dest); ABCopySnapshot.VerifyCopy(file, dest, token); });
            Check(files.All(f => File.Exists(f.source + ".copy")), "bounded parallel copies verify every destination");
            File.WriteAllText(files[0].source, "changed");
            Rejected(() => ABFileWork.Run(files, 2, "changed fixture", ABCopySnapshot.Fingerprint), "deferred fingerprint rejects changes after collection");
            var cancelledToken = new CancellationToken(true);
            bool stopped = false;
            try { ABCopySnapshot.Capture(files[1].source, "cancelled", "test", cancelledToken); }
            catch (OperationCanceledException) { stopped = true; }
            Check(stopped, "large-file hashing honors cancellation");
            File.WriteAllText("Logs/ABPerformanceMeasurements.tsv", "fixture\tseconds\nSHA256_64MiB_serial\t" + serial + "\nSHA256_64MiB_workers2_warm\t" + parallel + "\n");
        }

        static void ReviewIncrementalBundles()
        {
            const string root = "Assets/IncrementalFixture";
            Directory.CreateDirectory(root);
            File.WriteAllText(root + "/A.txt", "AAAA"); File.WriteAllText(root + "/B.txt", "BBBB");
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            var graph = Graph(root + "/A.txt", root + "/B.txt");
            graph.outputRoot = "outPath/IncrementalFixture"; graph.useProjectVersion = false; graph.releaseVersion = "v1";
            try
            {
                string key = ABIncrementalCache.Key(graph);
                graph.compression = BundleCompression.Uncompressed;
                Check(key != ABIncrementalCache.Key(graph), "compression configurations have separate caches");
                graph.compression = BundleCompression.Lz4;
                var first = ABGraphBuilder.Build(graph);
                string cacheRoot = Path.Combine(ABOutputLayout.Resolve(graph).cacheRoot, "Incremental", key), cache = Path.Combine(cacheRoot, "Bundles");
                Check(first.bundles.All(b => File.Exists(Path.Combine(cache, b.name)) && File.Exists(Path.Combine(cache, b.name + ".manifest"))), "AB binaries and manifests stay in stable cache after delivery");
                Check(!File.Exists(Path.Combine(cacheRoot, "pending.txt")), "successful cache is marked complete");
                var before = first.bundles.ToDictionary(b => b.name, b => File.GetLastWriteTimeUtc(Path.Combine(cache, b.name)));
                var sameVerWarm = ABGraphBuilder.Build(graph);
                Check(sameVerWarm.bundles.All(b => File.GetLastWriteTimeUtc(Path.Combine(cache, b.name)) == before[b.name]), "same-version incremental build succeeds when outPath already has version and reuses unchanged AB bytes");
                Directory.Delete(cacheRoot, true);
                var seededSameVer = ABGraphBuilder.Build(graph);
                Check(File.ReadAllText(Path.Combine(seededSameVer.buildDirectory, "IncrementalCache.txt")).Contains("seededFromOutputManifest=" + seededSameVer.bundles.Count), "cold Library incremental cache seeds bundles and .manifest baseline from outPath/.manifest_<version>");

                before = seededSameVer.bundles.ToDictionary(b => b.name, b => File.GetLastWriteTimeUtc(Path.Combine(cache, b.name)));
                graph.releaseVersion = "v2"; var second = ABGraphBuilder.Build(graph);
                Check(key == ABIncrementalCache.Key(graph), "release version does not invalidate compatible cache");
                Check(second.bundles.All(b => File.GetLastWriteTimeUtc(Path.Combine(cache, b.name)) == before[b.name]), "unchanged warm build reuses existing AB bytes without rewriting them");
                Check(second.bundles.All(b => ABGraphBuilder.ContentMd5(Path.Combine(first.builtDirectory, ABGraphPlanner.RuntimeBundleName(b.name))) == ABGraphBuilder.ContentMd5(Path.Combine(second.builtDirectory, ABGraphPlanner.RuntimeBundleName(b.name)))), "warm delivery bundle hashes match cold delivery");
                Check(Directory.GetFiles(second.manifestDirectory).All(f => f.EndsWith(".manifest", StringComparison.Ordinal)), "cache and timing reports never enter manifest publication");
                File.AppendAllText("Logs/ABPerformanceMeasurements.tsv", "\nCold build\n" + File.ReadAllText(Path.Combine(first.buildDirectory, "BuildTimings.tsv")) + "\nWarm build\n" + File.ReadAllText(Path.Combine(second.buildDirectory, "BuildTimings.tsv")));

                File.WriteAllText(root + "/A.txt", "CCCC"); AssetDatabase.ImportAsset(root + "/A.txt", ImportAssetOptions.ForceSynchronousImport);
                graph.releaseVersion = "v3"; var changed = ABGraphBuilder.Build(graph);
                var owner = changed.bundles.Single(b => b.assets.Contains(root + "/A.txt"));
                var bundle = AssetBundle.LoadFromFile(Path.Combine(changed.builtDirectory, ABGraphPlanner.RuntimeBundleName(owner.name)));
                try { Check(bundle != null && bundle.LoadAllAssets<TextAsset>().Any(a => a.text == "CCCC"), "changed source is actually rebuilt and loadable with updated content"); }
                finally { if (bundle != null) bundle.Unload(true); }
                Check(File.ReadAllText(root + "/B.txt") == "BBBB", "incremental build leaves original unrelated source intact");
                graph.nodes[0].sourceGuids.Remove(AssetDatabase.AssetPathToGUID(root + "/B.txt"));
                var removed = ABGraphBuilder.Build(graph); // Same version v3 incremental removal!
                Check(removed.bundles.Count == 1 && Directory.GetFiles(cache).Length == 4 &&
                      Directory.GetFiles(removed.manifestDirectory, "*.manifest").Length == 4,
                    "same-version incremental build removes deleted bundle from both cache and outPath/.manifest_<version>");
                using (var held = new ABIncrementalCache(ABOutputLayout.Resolve(graph), graph))
                    RawRejected(() => { using (new ABIncrementalCache(ABOutputLayout.Resolve(graph), graph)) { } }, "cache lease excludes simultaneous writers");
                graph.releaseVersion = "v5"; var recovered = ABGraphBuilder.Build(graph);
                Check(File.ReadAllText(Path.Combine(recovered.buildDirectory, "IncrementalCache.txt")).Contains("interruptedRebuild=True") && !File.Exists(Path.Combine(cacheRoot, "pending.txt")), "interrupted cache forces rebuild and becomes reusable again");
                graph.incrementalBundles = false; graph.releaseVersion = "v6"; var clean = ABGraphBuilder.Build(graph);
                Check(Directory.Exists(Path.Combine(clean.buildDirectory, "Bundles")) && File.ReadAllText(Path.Combine(clean.buildDirectory, "IncrementalCache.txt")) == "disabled", "user can disable incremental reuse for isolated full build");
            }
            finally { UnityEngine.Object.DestroyImmediate(graph); }
        }
    }
}
