using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using UnityEditor;

namespace ResourceBuildGraph
{
    // Editor-only, main-thread cache. Values are immutable metadata, never loaded Unity assets.
    internal sealed class ABPreviewCache
    {
        sealed class Entry { internal object value; internal long bytes; }
        readonly Dictionary<string, Entry> entries = new Dictionary<string, Entry>(StringComparer.Ordinal);
        readonly Queue<string> oldest = new Queue<string>();
        readonly long byteLimit;
        readonly int entryLimit;
        int generation = ABPreviewChanges.Generation;
        internal long EstimatedBytes { get; private set; }
        internal int Count => entries.Count;
        internal ABPreviewCache(long byteLimit = 16 * 1024 * 1024, int entryLimit = 32768)
        { this.byteLimit = Math.Max(0, byteLimit); this.entryLimit = Math.Max(0, entryLimit); }
        internal void Clear()
        { entries.Clear(); oldest.Clear(); EstimatedBytes = 0; generation = ABPreviewChanges.Generation; }
        void CheckGeneration() { if (generation != ABPreviewChanges.Generation) Clear(); }
        internal bool TryGet(string key, out object value)
        {
            CheckGeneration();
            if (entries.TryGetValue(key, out var found)) { value = found.value; return true; }
            value = null; return false;
        }
        internal void Add(string key, object value)
        {
            CheckGeneration();
            if (entries.ContainsKey(key)) return;
            long bytes = 192 + key.Length * 2L;
            if (value is string text) bytes += 32 + text.Length * 2L;
            else if (value is string[] array)
            {
                bytes += 32 + array.Length * 8L;
                foreach (string item in array) bytes += 32 + (item?.Length ?? 0) * 2L;
            }
            if (entryLimit == 0 || bytes > byteLimit) return;
            while (entries.Count >= entryLimit || EstimatedBytes + bytes > byteLimit)
            {
                string expired = oldest.Dequeue();
                EstimatedBytes -= entries[expired].bytes; entries.Remove(expired);
            }
            entries.Add(key, new Entry { value = value, bytes = bytes }); oldest.Enqueue(key); EstimatedBytes += bytes;
        }
    }

    // Conservatively invalidate ALL cached direct paths on imports/moves/deletes. A moved
    // dependency can change the paths returned for otherwise unmodified referring assets.
    [InitializeOnLoad]
    internal static class ABPreviewChanges
    {
        internal static int Generation { get; private set; }
        internal static event Action changed;
        static ABPreviewChanges()
        {
            EditorApplication.projectChanged += Invalidate;
            Undo.undoRedoPerformed += Invalidate;
            Undo.postprocessModifications += OnModifications;
            ObjectChangeEvents.changesPublished += OnObjectChanges;
        }
        internal static void Invalidate() { unchecked { Generation++; } changed?.Invoke(); }
        static UndoPropertyModification[] OnModifications(UndoPropertyModification[] modifications)
        {
            foreach (var modification in modifications)
            {
                var target = modification.currentValue?.target;
                if (target != null && !(target is ABBuildGraph) && EditorUtility.IsPersistent(target)) { Invalidate(); break; }
            }
            return modifications;
        }
        static void OnObjectChanges(ref ObjectChangeEventStream stream)
        {
            for (int i = 0; i < stream.length; i++)
                if (stream.GetEventType(i) == ObjectChangeKind.ChangeAssetObjectProperties)
                {
                    stream.GetChangeAssetObjectPropertiesEvent(i, out var data);
                    // The graph is snapshotted separately. Panning/editing its rules does
                    // not change AssetDatabase metadata, so keep those cached queries.
                    if (!(EditorUtility.InstanceIDToObject(data.instanceId) is ABBuildGraph)) { Invalidate(); break; }
                }
        }
    }
    internal sealed class ABPreviewAssetPostprocessor : AssetPostprocessor
    {
        static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved, string[] oldPaths)
        { if (imported.Length + deleted.Length + moved.Length + oldPaths.Length > 0) ABPreviewChanges.Invalidate(); }
    }

    public sealed class ABPreviewMetrics
    {
        public int directoryQueries, guidQueries, typeQueries, dependencyQueries, cacheHits, fileStats;
        public double inputMilliseconds, dependencyMilliseconds, workerMilliseconds, elapsedMilliseconds;
        public string Summary => string.Format("{0:F2}s · 目录 {1} / 类型 {2} / 依赖 {3} 次查询 · 缓存命中 {4} · 文件统计 {5}",
            elapsedMilliseconds / 1000, directoryQueries, typeQueries, dependencyQueries, cacheHits, fileStats);
    }

    internal sealed class ABPreviewCatalog
    {
        internal struct Info { internal bool folder, asset; internal string editorOnly; }
        readonly int mainThread = Thread.CurrentThread.ManagedThreadId;
        readonly ABPreviewCache shared;
        readonly ABPreviewMetrics metrics;
        // Request-local memoization survives shared-cache eviction and is released at completion.
        readonly Dictionary<string, object> local = new Dictionary<string, object>(StringComparer.Ordinal);
        internal ABPreviewCatalog(ABPreviewCache shared, ABPreviewMetrics metrics) { this.shared = shared; this.metrics = metrics; }
        T Read<T>(string key, Func<T> query)
        {
            if (Thread.CurrentThread.ManagedThreadId != mainThread) throw new InvalidOperationException("AssetDatabase 查询必须在主线程。");
            if (local.TryGetValue(key, out var value)) return (T)value;
            if (shared != null && shared.TryGet(key, out value)) { metrics.cacheHits++; local.Add(key, value); return (T)value; }
            T result = query(); local.Add(key, result); shared?.Add(key, result); return result;
        }
        internal string PathForGuid(string guid) => Read("G:" + guid, () => { metrics.guidQueries++; return AssetDatabase.GUIDToAssetPath(guid); });
        internal Info Describe(string path) => Read("I:" + path, () =>
        {
            metrics.typeQueries++;
            bool folder = AssetDatabase.IsValidFolder(path);
            return new Info { folder = folder, asset = !folder && ABGraphPlanner.IsAsset(path), editorOnly = folder ? "" : ABPlayerCodePolicy.EditorOnlyReason(path) };
        });
        internal string[] FindGuids(string path) => Read("F:" + path, () => { metrics.directoryQueries++; return AssetDatabase.FindAssets("", new[] { path }); });
        internal string[] Dependencies(string path) => Read("D:" + path, () =>
        {
            metrics.dependencyQueries++;
            return AssetDatabase.GetDependencies(path, false)
                .Where(d => d != path && !ABPlayerCodePolicy.IsUnityStrippedPipelineEditorDependency(path, d))
                .OrderBy(d => d, StringComparer.Ordinal).ToArray();
        });
    }
}
