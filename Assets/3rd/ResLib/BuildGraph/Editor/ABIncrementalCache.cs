using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace ResourceBuildGraph
{
    // Mutable, disposable build cache, never a delivery directory. Unity still
    // evaluates every definition/dependency; this does not cache a BuildPlan.
    internal sealed class ABIncrementalCache : IDisposable
    {
        internal readonly string directory, bundles;
        internal readonly bool interrupted;
        readonly FileStream lease;
        readonly string pending;

        internal static string Key(ABBuildGraph graph)
        {
            string guid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(graph));
            return ABGraphPlanner.Hash("ABCache-v1\n" + Application.unityVersion + "\n" + EditorApplication.applicationPath +
                "\n" + graph.target + "\n" + graph.compression + "\n" + guid +
                "\n" + EditorUserBuildSettings.standaloneBuildSubtarget + "\n" + PlayerSettings.colorSpace +
                "\n" + string.Join(",", PlayerSettings.GetGraphicsAPIs(graph.target)) + "\n" +
                PlayerSettings.GetScriptingDefineSymbols(UnityEditor.Build.NamedBuildTarget.FromBuildTargetGroup(BuildPipeline.GetBuildTargetGroup(graph.target)))).Substring(0, 24);
        }

        internal ABIncrementalCache(ABOutputLayout layout, ABBuildGraph graph)
        {
            directory = Path.Combine(layout.cacheRoot, "Incremental", Key(graph));
            bundles = Path.Combine(directory, "Bundles");
            ABOutputLayout.EnsureNoLinks(bundles);
            Directory.CreateDirectory(bundles);
            string lockPath = Path.Combine(directory, "cache.lock");
            pending = Path.Combine(directory, "pending.txt");
            ABOutputLayout.EnsureNoLinks(lockPath); ABOutputLayout.EnsureNoLinks(pending);
            lease = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            try
            {
                foreach (string file in Directory.GetFiles(bundles)) ABOutputLayout.EnsureNoLinks(file);
                if (Directory.GetDirectories(bundles).Length != 0) throw new InvalidOperationException("增量 AB 缓存包含未知子目录，停止构建：" + bundles);
                interrupted = File.Exists(pending);
                File.WriteAllText(pending, "Incomplete builds force a clean rebuild on the next attempt.");
            }
            catch { lease.Dispose(); throw; }
        }

        internal void Complete(IEnumerable<string> names)
        {
            var keep = new HashSet<string>(names.Concat(new[] { "Bundles" }).SelectMany(n => new[] { n, n + ".manifest" }), StringComparer.OrdinalIgnoreCase);
            // Only files directly inside this owned cache; never follow links or
            // recursively delete. Removed bundles must not grow the cache forever.
            foreach (string file in Directory.GetFiles(bundles))
            {
                ABOutputLayout.EnsureNoLinks(file);
                if (!keep.Contains(Path.GetFileName(file))) File.Delete(file);
            }
            ABOutputLayout.EnsureNoLinks(pending); File.Delete(pending);
        }

        public void Dispose() { lease.Dispose(); }
    }
}
