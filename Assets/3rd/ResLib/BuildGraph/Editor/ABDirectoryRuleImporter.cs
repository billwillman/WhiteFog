using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace ResourceBuildGraph
{
    internal static class ABDirectoryRuleImporter
    {
        internal sealed class Entry
        {
            public string path, guid, name, status;
            public bool available;
            public int directAssetCount;
        }
        internal sealed class Result
        {
            public int count, skipped;
            public BuildNode first;
            public BuildCommentBox comment;
            public readonly List<BuildNode> createdNodes = new List<BuildNode>();
        }
        internal sealed class FilterSettings
        {
            public string extensions = "", includePattern = "*", excludePattern = "";
        }

        internal static bool CanTarget(BuildNode node)
        { return node != null && (node.kind == BuildNodeKind.Filter || node.kind == BuildNodeKind.Pack); }

        internal static BuildNode ResolveTarget(ABBuildGraph graph, string targetNodeId)
        {
            if (string.IsNullOrEmpty(targetNodeId)) return null;
            var matches = graph.nodes.Where(n => n != null && n.id == targetNodeId).ToList();
            if (matches.Count != 1 || !CanTarget(matches[0]))
                throw new InvalidOperationException("接入目标已删除、无效或类型已改变；只能选择当前配置中的过滤或打包节点，请重新选择。");
            return matches[0];
        }

        internal static List<Entry> Preview(ABBuildGraph graph, string parent, PackMode mode, bool recursive, string nameSuffix = "", string targetNodeId = "")
        { return PreviewCore(graph, parent, mode, recursive, nameSuffix, targetNodeId, false, false, null); }

        internal static List<Entry> PreviewDirectDirectories(ABBuildGraph graph, string parent, bool scanSubdirectories, string nameSuffix = "", FilterSettings filter = null)
        { return PreviewCore(graph, parent, PackMode.PerDirectory, false, nameSuffix, "", true, scanSubdirectories, filter); }

        static List<Entry> PreviewCore(ABBuildGraph graph, string parent, PackMode mode, bool recursive, string nameSuffix, string targetNodeId, bool directDirectories, bool scanSubdirectories, FilterSettings filter)
        {
            if (graph == null) throw new InvalidOperationException("请先选择 AB 节点配置。");
            if (parent == null || (parent != "Assets" && !parent.StartsWith("Assets/", StringComparison.Ordinal)) || !AssetDatabase.IsValidFolder(parent))
                throw new InvalidOperationException("请选择 Assets 内的父目录。");
            if (!Enum.IsDefined(typeof(PackMode), mode)) throw new InvalidOperationException("不支持的分包方式。");
            var target = ResolveTarget(graph, targetNodeId);
            nameSuffix = (nameSuffix ?? "").Trim();
            var inputs = graph.nodes.Where(n => n.kind == BuildNodeKind.Source).SelectMany(n => n.sourceGuids.Select(g => new { path = AssetDatabase.GUIDToAssetPath(g), n.recursive })).Where(p => !string.IsNullOrEmpty(p.path)).ToList();
            var names = new HashSet<string>(graph.nodes.Where(n => n.kind == BuildNodeKind.Pack && n.packMode == mode && (mode == PackMode.Together || mode == PackMode.ByCount)).Select(n => graph.ResolveGroupName(n).Trim()), StringComparer.OrdinalIgnoreCase);
            var directories = new List<string>();
            var pending = new Stack<string>(AssetDatabase.GetSubFolders(parent));
            while (pending.Count > 0)
            {
                var path = pending.Pop(); directories.Add(path);
                if (directDirectories && scanSubdirectories)
                    foreach (var child in AssetDatabase.GetSubFolders(path)) pending.Push(child);
            }
            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            if (directDirectories)
            {
                foreach (var directory in directories) counts.Add(directory, 0);
                var excluded = filter == null ? null : ABGraphAnalysis.CreateExclusionFilter(filter.extensions, filter.includePattern, filter.excludePattern);
                // Scan once and bucket by actual parent, not FindAssets once for every
                // ancestor. Empty folders still participate in recursive discovery.
                foreach (var guid in AssetDatabase.FindAssets("", new[] { parent }))
                {
                    string path = AssetDatabase.GUIDToAssetPath(guid);
                    string directory = Path.GetDirectoryName(path)?.Replace('\\', '/');
                    if (directory != null && counts.ContainsKey(directory) && ABGraphPlanner.IsAsset(path) && (excluded == null || !excluded(path))) counts[directory]++;
                }
            }
            var result = new List<Entry>();
            foreach (var path in directories.OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
            {
                var row = new Entry { path = path, guid = AssetDatabase.AssetPathToGUID(path), name = Path.GetFileName(path) + nameSuffix, available = true, status = "可导入" };
                if (directDirectories)
                {
                    row.directAssetCount = counts[path];
                    row.available = row.directAssetCount > 0;
                    row.status = row.available ? "可导入：直属有效资源 " + row.directAssetCount : "跳过：无直属有效资源（含过滤）";
                }
                foreach (var input in inputs)
                {
                    bool folder = AssetDatabase.IsValidFolder(input.path);
                    if (input.path == path || (folder && input.recursive && path.StartsWith(input.path + "/", StringComparison.Ordinal)))
                    { row.available = false; row.status = "跳过：已由现有资源输入覆盖"; break; }
                    if (input.path.StartsWith(path + "/", StringComparison.Ordinal) && (recursive || (!folder && Path.GetDirectoryName(input.path).Replace('\\', '/') == path)))
                    { row.available = false; row.status = "冲突：已有下级输入，保留手工规则"; break; }
                }
                if (row.available && target == null && (mode == PackMode.Together || mode == PackMode.ByCount) && names.Contains(row.name.Trim()))
                { row.available = false; row.status = "冲突：已存在同名集合包"; }
                result.Add(row);
            }
            return result;
        }

        // Only reuse the exact untouched three-node starter. Never remove or rewrite
        // a user-configured branch just because it has no current input assets.
        internal static bool Starter(ABBuildGraph graph, out BuildNode source, out BuildNode pack)
        {
            source = graph.nodes.FirstOrDefault(n => n.kind == BuildNodeKind.Source);
            pack = graph.nodes.FirstOrDefault(n => n.kind == BuildNodeKind.Pack);
            var output = graph.nodes.FirstOrDefault(n => n.kind == BuildNodeKind.Output);
            string sourceId = source?.id, packId = pack?.id;
            return graph.nodes.Count == 3 && graph.edges.Count == 2 && source != null && pack != null && output != null &&
                source.title == ABBuildGraph.KindName(BuildNodeKind.Source) && source.sourceGuids.Count == 0 && source.recursive &&
                pack.title == ABBuildGraph.KindName(BuildNodeKind.Pack) && pack.packMode == PackMode.PerAsset && string.IsNullOrEmpty(pack.bundleName) && !pack.customBundleName &&
                graph.edges.Any(e => e.from == sourceId && e.to == packId) && graph.edges.Any(e => e.from == packId && e.to == output.id);
        }

        internal static Result Apply(ABBuildGraph graph, string parent, PackMode mode, bool recursive, IEnumerable<string> selected, string nameSuffix = "", string targetNodeId = "", FilterSettings filter = null, int assetsPerBundle = 10, string outputNodeId = "", bool wrapInComment = false)
        { return ApplyCore(graph, parent, mode, recursive, selected, nameSuffix, targetNodeId, filter, false, false, assetsPerBundle, outputNodeId, wrapInComment); }

        internal static Result ApplyDirectDirectories(ABBuildGraph graph, string parent, bool scanSubdirectories, IEnumerable<string> selected, string nameSuffix = "", FilterSettings filter = null, string outputNodeId = "", bool wrapInComment = false)
        { return ApplyCore(graph, parent, PackMode.PerDirectory, false, selected, nameSuffix, "", filter, true, scanSubdirectories, 10, outputNodeId, wrapInComment); }

        static Result ApplyCore(ABBuildGraph graph, string parent, PackMode mode, bool recursive, IEnumerable<string> selected, string nameSuffix, string targetNodeId, FilterSettings filter, bool directDirectories, bool scanSubdirectories, int assetsPerBundle = 10, string outputNodeId = "", bool wrapInComment = false)
        {
            // Recheck against current graph/folders, not a stale dialog snapshot.
            var rows = PreviewCore(graph, parent, mode, recursive, nameSuffix, targetNodeId, directDirectories, scanSubdirectories, filter);
            var target = ResolveTarget(graph, targetNodeId);
            if (target == null && mode == PackMode.ByCount && assetsPerBundle <= 0)
                throw new InvalidOperationException("每包资源数必须大于 0。");
            var requested = new HashSet<string>(selected ?? Enumerable.Empty<string>());
            var chosen = rows.Where(r => r.available && requested.Contains(r.guid)).ToList();
            var result = new Result { skipped = requested.Count - chosen.Count };
            if (chosen.Count == 0) return result;
            var outputs = graph.nodes.Where(n => n.kind == BuildNodeKind.Output).ToList();
            if (graph.deliveryMode == ABDeliveryMode.FullLocal && outputs.Count > 1)
                throw new InvalidOperationException("配置中存在多个输出节点，请先保留唯一输出，再批量导入。");
            BuildNode explicitOutput = null;
            if (target == null && graph.deliveryMode != ABDeliveryMode.FullLocal)
            {
                explicitOutput = !string.IsNullOrEmpty(outputNodeId)
                    ? outputs.FirstOrDefault(o => o.id == outputNodeId)
                    : (graph.FindOutputByTier(graph.deliveryMode == ABDeliveryMode.WeixinMiniGameThreeStage ? ABDeliveryTier.OnDemand : ABDeliveryTier.Secondary) ?? outputs.FirstOrDefault());
                if (explicitOutput == null)
                    throw new InvalidOperationException("请先初始化当前交付模式的输出节点后再批量导入。");
            }
            BuildNode starterSource = null, starterPack = null;
            bool starter = graph.deliveryMode == ABDeliveryMode.FullLocal && Starter(graph, out starterSource, out starterPack) && (target == null || target == starterPack);
            if (!starter) { starterSource = null; starterPack = null; }
            int baseNodes = target == null ? 2 : 1;
            int added = chosen.Count * (baseNodes + (filter == null ? 0 : 1)) - (starter ? baseNodes : 0);
            if (graph.nodes.Count + added + (target == null && outputs.Count == 0 ? 1 : 0) > 512 || graph.edges.Count + added > 4096)
                throw new InvalidOperationException("导入后超过配置上限（512 节点 / 4096 连线），请缩小选择范围。");
            Undo.IncrementCurrentGroup(); int undoGroup = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("批量导入子目录 AB 规则"); Undo.RecordObject(graph, "批量导入子目录 AB 规则");
            float packOffset = filter == null ? 330 : 660;
            float x = target != null ? target.position.x - packOffset : graph.nodes.Count == 0 ? 0 : graph.nodes.Min(n => n.position.x);
            float y = graph.nodes.Count == 0 ? 60 : graph.nodes.Max(n => n.position.y) + 140;
            var output = target != null ? null : explicitOutput != null ? explicitOutput : outputs.Count == 1 ? outputs[0] : graph.Add(BuildNodeKind.Output, new Vector2(x + packOffset + 330, y + (chosen.Count - 1) * 70));
            for (int i = 0; i < chosen.Count; i++)
            {
                var row = chosen[i]; bool reuse = starter && i == 0;
                var source = reuse ? starterSource : graph.Add(BuildNodeKind.Source, new Vector2(x, y));
                result.createdNodes.Add(source);
                source.title = row.name; source.sourceGuids.Add(row.guid); source.recursive = recursive;
                var tail = source;
                if (filter != null)
                {
                    if (reuse)
                    {
                        graph.edges.RemoveAll(e => e.from == source.id && e.to == starterPack.id);
                        source.position = new Vector2(starterPack.position.x - 660, source.position.y);
                    }
                    tail = graph.Add(BuildNodeKind.Filter, source.position + new Vector2(330, 0));
                    result.createdNodes.Add(tail);
                    tail.title = row.name + " · 过滤";
                    tail.extensions = filter.extensions ?? "";
                    tail.includePattern = filter.includePattern ?? "";
                    tail.excludePattern = filter.excludePattern ?? "";
                    graph.edges.Add(new BuildEdge(source.id, tail.id));
                }
                if (target != null)
                {
                    // Reuse only the untouched starter input already connected to this pack.
                    // Add only inputs/optional filters; preserve target and downstream edges.
                    if (!reuse || filter != null) graph.edges.Add(new BuildEdge(tail.id, target.id));
                    if (!reuse) y += 140;
                    if (result.first == null) result.first = source;
                    result.count++;
                    continue;
                }
                var pack = reuse ? starterPack : graph.Add(BuildNodeKind.Pack, new Vector2(x + packOffset, y));
                result.createdNodes.Add(pack);
                pack.title = row.name + " · 分包"; pack.packMode = mode;
                pack.assetsPerBundle = assetsPerBundle;
                // Explicit suffixed names must reach the planner, not only the node title.
                pack.customBundleName = !string.IsNullOrWhiteSpace(nameSuffix);
                pack.bundleName = pack.customBundleName ? row.name : "";
                if (!reuse || filter != null) graph.edges.Add(new BuildEdge(tail.id, pack.id));
                if (!reuse) { graph.edges.Add(new BuildEdge(pack.id, output.id)); y += 140; }
                if (result.first == null) result.first = source;
                result.count++;
            }
            if (wrapInComment && result.createdNodes.Count > 0)
            {
                string folderLabel = Path.GetFileName((parent ?? "").Replace('\\', '/').TrimEnd('/'));
                string suffixTrim = (nameSuffix ?? "").Trim();
                string boxTitle = string.IsNullOrEmpty(suffixTrim)
                    ? folderLabel + " (" + result.count + " 目录)"
                    : folderLabel + " · " + suffixTrim.TrimStart('_', '-') + " (" + result.count + " 目录)";
                result.comment = graph.WrapNodesInComment(result.createdNodes, boxTitle);
            }
            EditorUtility.SetDirty(graph); Undo.FlushUndoRecordObjects(); Undo.CollapseUndoOperations(undoGroup);
            return result;
        }
    }
}
