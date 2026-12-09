using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ResourceBuildGraph
{
    // Editor-only PlayMode / Scene login AB collector. Zero runtime .cs hooks required:
    // directly inspects AssetCacheManager, ResourceAssetCache, AssetBundleCache, BaseResLoader and loaded scenes.
    [InitializeOnLoad]
    public static class ABLoginCollectionTracker
    {
        const string KeyActive = "ABGraph.LoginCollect.Active";
        const string KeyGraphGuid = "ABGraph.LoginCollect.GraphGuid";
        const string KeyCollectedGuids = "ABGraph.LoginCollect.Guids";
        const string KeyAutoEnterPlay = "ABGraph.LoginCollect.AutoEntered";

        static double nextSampleTime;
        static FieldInfo tempAssetListField;

        public static bool IsCollecting => SessionState.GetBool(KeyActive, false);
        public static string TargetGraphGuid => SessionState.GetString(KeyGraphGuid, "");

        static ABLoginCollectionTracker()
        {
            EditorApplication.update += OnEditorUpdate;
            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
        }

        public static int PendingCollectedCount
        {
            get
            {
                string raw = SessionState.GetString(KeyCollectedGuids, "");
                if (string.IsNullOrEmpty(raw)) return 0;
                return raw.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries).Length;
            }
        }

        public static void StartCollection(ABBuildGraph graph, bool enterPlayModeIfStopped)
        {
            if (graph == null) throw new ArgumentNullException(nameof(graph));
            if (graph.deliveryMode == ABDeliveryMode.FullLocal)
                throw new InvalidOperationException("单包全量模式无需分包收集；请先切换到【App 二段式】或【微信小游戏三段式】后再运行登录收集。");
            string graphPath = AssetDatabase.GetAssetPath(graph);
            string graphGuid = string.IsNullOrEmpty(graphPath) ? "" : AssetDatabase.AssetPathToGUID(graphPath);
            if (string.IsNullOrEmpty(graphGuid))
                throw new InvalidOperationException("请先保存当前 AB 节点打包配置资产，再启动 PlayMode 登录收集。");

            SessionState.SetString(KeyGraphGuid, graphGuid);
            SessionState.SetString(KeyCollectedGuids, "");
            SessionState.SetBool(KeyActive, true);
            SessionState.SetBool(KeyAutoEnterPlay, false);

            if (EditorApplication.isPlaying)
            {
                SampleCurrentRuntime();
            }
            else if (enterPlayModeIfStopped && !Application.isBatchMode)
            {
                SessionState.SetBool(KeyAutoEnterPlay, true);
                EditorApplication.isPlaying = true;
            }
        }

        public static void CancelCollection()
        {
            SessionState.SetBool(KeyActive, false);
            SessionState.SetString(KeyCollectedGuids, "");
            SessionState.SetBool(KeyAutoEnterPlay, false);
        }

        public static int StopAndCommitCollection(ABBuildGraph explicitGraph = null)
        {
            if (EditorApplication.isPlaying)
                SampleCurrentRuntime();

            var graph = explicitGraph ?? LoadTargetGraph();
            var guids = ReadPendingGuids();
            SessionState.SetBool(KeyActive, false);
            SessionState.SetString(KeyCollectedGuids, "");
            SessionState.SetBool(KeyAutoEnterPlay, false);

            if (graph == null || guids.Count == 0) return 0;
            return ApplyCollectedAssets(graph, guids, "PlayMode 登录运行采集 (" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + ")");
        }

        static ABBuildGraph LoadTargetGraph()
        {
            string guid = TargetGraphGuid;
            if (string.IsNullOrEmpty(guid)) return null;
            string path = AssetDatabase.GUIDToAssetPath(guid);
            return string.IsNullOrEmpty(path) ? null : AssetDatabase.LoadAssetAtPath<ABBuildGraph>(path);
        }

        static HashSet<string> ReadPendingGuids()
        {
            string raw = SessionState.GetString(KeyCollectedGuids, "");
            var set = new HashSet<string>(StringComparer.Ordinal);
            if (string.IsNullOrEmpty(raw)) return set;
            foreach (string g in raw.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
                set.Add(g);
            return set;
        }

        static void WritePendingGuids(HashSet<string> guids)
        {
            SessionState.SetString(KeyCollectedGuids, string.Join(";", guids.OrderBy(g => g, StringComparer.Ordinal)));
        }

        static void OnEditorUpdate()
        {
            if (!IsCollecting || !EditorApplication.isPlaying) return;
            if (EditorApplication.timeSinceStartup < nextSampleTime) return;
            nextSampleTime = EditorApplication.timeSinceStartup + 0.15;
            SampleCurrentRuntime();
        }

        static void OnPlayModeStateChanged(PlayModeStateChange state)
        {
            if (!IsCollecting) return;
            if (state == PlayModeStateChange.ExitingPlayMode)
            {
                SampleCurrentRuntime();
            }
            else if (state == PlayModeStateChange.EnteredEditMode)
            {
                int committed = StopAndCommitCollection();
                if (committed > 0)
                {
                    Debug.Log("[AB 登录运行收集] 已自动写入并锁定 " + committed + " 个登录必需资源节点。");
                    foreach (var w in Resources.FindObjectsOfTypeAll<ABBuildGraphWindow>())
                        w.Repaint();
                }
            }
        }

        public static int SampleCurrentRuntime()
        {
            var foundPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // 1. AssetCacheManager public caches (UsedCacheList & NotUsedCacheList) + internal temp rctNone list
            try
            {
                var cacheMgr = AssetCacheManager.Instance;
                if (cacheMgr != null)
                {
                    CollectFromCacheList(cacheMgr.UsedCacheList, foundPaths);
                    CollectFromCacheList(cacheMgr.NotUsedCacheList, foundPaths);
                    if (tempAssetListField == null)
                        tempAssetListField = typeof(AssetCacheManager).GetField("mTempAssetList", BindingFlags.Instance | BindingFlags.NonPublic);
                    if (tempAssetListField != null)
                    {
                        var tempEnumerable = tempAssetListField.GetValue(cacheMgr) as IEnumerable;
                        if (tempEnumerable != null)
                        {
                            foreach (var item in tempEnumerable)
                                CollectFromSingleCache(item as AssetCache, foundPaths);
                        }
                    }
                }
            }
            catch (Exception) { }

            // 2. Active BaseResLoader component references
            try
            {
                var loaders = UnityEngine.Object.FindObjectsOfType<BaseResLoader>(true);
                if (loaders != null)
                {
                    for (int i = 0; i < loaders.Length; i++)
                    {
                        var list = loaders[i] != null ? loaders[i].GetResList() : null;
                        if (list == null) continue;
                        for (int j = 0; j < list.Count; j++)
                        {
                            if (list[j] == null) continue;
                            string p = AssetDatabase.GetAssetOrScenePath(list[j]);
                            TryAddEligiblePath(p, foundPaths);
                        }
                    }
                }
            }
            catch (Exception) { }

            // 3. Loaded scenes and their root dependencies
            try
            {
                for (int i = 0; i < SceneManager.sceneCount; i++)
                {
                    var scene = SceneManager.GetSceneAt(i);
                    if (!scene.IsValid() || !scene.isLoaded) continue;
                    if (!string.IsNullOrEmpty(scene.path))
                        TryAddEligiblePath(scene.path, foundPaths);
                }
            }
            catch (Exception) { }

            var guids = ReadPendingGuids();
            int before = guids.Count;
            foreach (string path in foundPaths)
            {
                string guid = AssetDatabase.AssetPathToGUID(path);
                if (!string.IsNullOrEmpty(guid)) guids.Add(guid);
            }
            if (guids.Count != before)
                WritePendingGuids(guids);
            return guids.Count;
        }

        static void CollectFromCacheList(LinkedList<AssetCache> list, HashSet<string> foundPaths)
        {
            if (list == null) return;
            var node = list.First;
            while (node != null)
            {
                CollectFromSingleCache(node.Value, foundPaths);
                node = node.Next;
            }
        }

        static void CollectFromSingleCache(AssetCache cache, HashSet<string> foundPaths)
        {
            if (cache == null) return;
            if (cache is ResourceAssetCache resCache)
            {
                if (resCache.Target != null)
                    TryAddEligiblePath(AssetDatabase.GetAssetOrScenePath(resCache.Target), foundPaths);
                if (!string.IsNullOrEmpty(resCache.FileName))
                    ResolveResourceMgrAddress(resCache.FileName, foundPaths);
            }
        }

        static void ResolveResourceMgrAddress(string address, HashSet<string> foundPaths)
        {
            string clean = (address ?? "").Replace('\\', '/').TrimStart('/');
            if (string.IsNullOrEmpty(clean)) return;
            string candidate = clean.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase)
                ? "Assets/" + clean.Substring(7)
                : "Assets/" + clean;
            if (!string.IsNullOrEmpty(AssetDatabase.AssetPathToGUID(candidate)))
                TryAddEligiblePath(candidate, foundPaths);
        }

        static void TryAddEligiblePath(string path, HashSet<string> foundPaths)
        {
            if (string.IsNullOrEmpty(path)) return;
            string normalized = path.Replace('\\', '/');
            if (!normalized.StartsWith("Assets/", StringComparison.Ordinal)) return;
            if (!ABGraphPlanner.IsAsset(normalized)) return;
            foundPaths.Add(normalized);
        }

        // Deterministic commit: creates or updates the dedicated locked collection Source -> Pack -> RequiredOutput branch.
        // For 2-stage (AppSplit): locks into FirstPackage (首包输出).
        // For 3-stage (WeixinMiniGameThreeStage): locks into Secondary (二次下载输出).
        public static int ApplyCollectedAssets(ABBuildGraph graph, IEnumerable<string> assetPathsOrGuids, string stampNote = null, bool replaceExistingLocked = true)
        {
            if (graph == null) throw new ArgumentNullException(nameof(graph));
            if (graph.deliveryMode == ABDeliveryMode.FullLocal)
                throw new InvalidOperationException("请先将交付模式设为【App 二段式】或【微信小游戏三段式】后再写入登录收集节点。");

            graph.EnsureModeOutputs();
            var playerBuiltInScenes = new HashSet<string>(graph.playerSceneGuids ?? new List<string>(), StringComparer.Ordinal);
            var validGuids = new SortedSet<string>(StringComparer.Ordinal);

            foreach (string raw in assetPathsOrGuids ?? Enumerable.Empty<string>())
            {
                if (string.IsNullOrWhiteSpace(raw)) continue;
                string trimmed = raw.Trim();
                string path = trimmed.StartsWith("Assets/", StringComparison.Ordinal)
                    ? trimmed.Replace('\\', '/')
                    : AssetDatabase.GUIDToAssetPath(trimmed);
                if (string.IsNullOrEmpty(path) || !ABGraphPlanner.IsAsset(path)) continue;
                string guid = AssetDatabase.AssetPathToGUID(path);
                if (string.IsNullOrEmpty(guid)) continue;
                if (ABGraphPlanner.IsScene(path) && playerBuiltInScenes.Contains(guid)) continue;
                validGuids.Add(guid);
            }

            if (validGuids.Count == 0) return 0;

            ABDeliveryTier requiredTier = graph.RequiredCollectionTier();
            var targetOutput = graph.FindOutputByTier(requiredTier);
            if (targetOutput == null)
                throw new InvalidOperationException("缺少目标阶段输出节点：" + ABBuildGraph.TierShortLabel(requiredTier));

            Undo.IncrementCurrentGroup();
            int undoGroup = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("更新登录收集锁定 AB 节点");
            Undo.RecordObject(graph, "更新登录收集锁定 AB 节点");

            var lockedSource = graph.nodes.FirstOrDefault(n => n != null && n.kind == BuildNodeKind.Source && n.collectedLocked);
            var lockedPack = graph.nodes.FirstOrDefault(n => n != null && n.kind == BuildNodeKind.Pack && n.collectedLocked);

            float topY = graph.nodes.Count > 0 ? graph.nodes.Min(n => n.position.y) - 140f : 60f;
            if (lockedSource == null)
                lockedSource = graph.Add(BuildNodeKind.Source, new Vector2(0, topY));
            if (lockedPack == null)
                lockedPack = graph.Add(BuildNodeKind.Pack, new Vector2(280, lockedSource.position.y));

            string roleTag = requiredTier == ABDeliveryTier.Secondary ? "登录收集·二次下载必需" : "登录收集·首包必需";
            lockedSource.title = roleTag + " (输入)";
            lockedSource.recursive = false;
            lockedSource.collectedLocked = true;
            lockedSource.collectedTier = requiredTier;
            lockedSource.collectedStamp = string.IsNullOrEmpty(stampNote) ? DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") : stampNote;

            // Refresh or merge locked GUIDs while preserving any extra user-added non-locked GUIDs on this node.
            var previousLocked = new HashSet<string>(lockedSource.lockedSourceGuids ?? new List<string>(), StringComparer.Ordinal);
            var customExtraGuids = lockedSource.sourceGuids.Where(g => !previousLocked.Contains(g)).ToList();
            var mergedLocked = replaceExistingLocked
                ? new SortedSet<string>(validGuids, StringComparer.Ordinal)
                : new SortedSet<string>(previousLocked, StringComparer.Ordinal);
            mergedLocked.RemoveWhere(g => string.IsNullOrEmpty(AssetDatabase.GUIDToAssetPath(g)));
            if (!replaceExistingLocked)
                foreach (string g in validGuids) mergedLocked.Add(g);

            lockedSource.lockedSourceGuids = mergedLocked.ToList();
            lockedSource.sourceGuids = lockedSource.lockedSourceGuids.Concat(customExtraGuids.Where(g => !mergedLocked.Contains(g))).ToList();

            lockedPack.title = roleTag + " (分包)";
            lockedPack.packMode = PackMode.PerAsset; // PerAsset preserves stable LegacyBundleName(assetPath) even if moved across tiers later!
            lockedPack.collectedLocked = true;
            lockedPack.collectedTier = requiredTier;
            lockedPack.downloadGroup = "base";
            lockedPack.collectedStamp = lockedSource.collectedStamp;

            if (!graph.edges.Any(e => e.from == lockedSource.id && e.to == lockedPack.id))
                graph.edges.Add(new BuildEdge(lockedSource.id, lockedPack.id));

            var outputIds = new HashSet<string>(graph.nodes.Where(n => n != null && n.kind == BuildNodeKind.Output).Select(n => n.id));
            graph.edges.RemoveAll(e => e.from == lockedPack.id && outputIds.Contains(e.to) && e.to != targetOutput.id);
            if (!graph.edges.Any(e => e.from == lockedPack.id && e.to == targetOutput.id))
                graph.edges.Add(new BuildEdge(lockedPack.id, targetOutput.id));

            EditorUtility.SetDirty(graph);
            Undo.FlushUndoRecordObjects();
            Undo.CollapseUndoOperations(undoGroup);
            return lockedSource.lockedSourceGuids.Count;
        }
    }
}
