using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;

namespace ResourceBuildGraph
{
    // Window-local metadata only, bounded by the graph's 512-node limit. Resolves
    // explicit input GUIDs, never enumerates folders, loads assets or runs a plan.
    internal sealed class ABRecipeNodeSearch
    {
        internal sealed class Entry
        {
            internal string id, title, group, detail, tooltip;
            internal BuildNodeKind kind;
            internal string[] paths;
            internal bool Matches(string term) => Contains(title, term) || Contains(id, term) || Contains(group, term) ||
                Contains(ABBuildGraph.KindName(kind), term) || paths.Any(p => Contains(p, term));
        }
        readonly List<Entry> entries = new List<Entry>();
        ABBuildGraph owner;
        ABGraphSnapshot snapshot;
        int generation;
        internal IReadOnlyList<Entry> Entries => entries;
        internal int RebuildCount { get; private set; }
        internal int GuidQueries { get; private set; }
        internal static bool Contains(string value, string term) => (value ?? "").IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0;

        internal bool Refresh(ABBuildGraph graph)
        {
            if (graph == owner && snapshot != null && generation == ABPreviewChanges.Generation && snapshot.Matches(graph)) return false;
            entries.Clear(); snapshot = null; owner = graph;
            if (graph == null) return true;
            var nextSnapshot = new ABGraphSnapshot(graph);
            var nodes = graph.nodes.Where(n => n != null && !string.IsNullOrEmpty(n.id)).GroupBy(n => n.id).ToDictionary(g => g.Key, g => g.First());
            var parents = nodes.Keys.ToDictionary(id => id, _ => new List<string>());
            foreach (var edge in graph.edges)
                if (edge != null && edge.from != null && edge.to != null && nodes.ContainsKey(edge.from) && parents.TryGetValue(edge.to, out var list)) list.Add(edge.from);
            var paths = new Dictionary<string, string>(StringComparer.Ordinal);
            var folderNames = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var source in nodes.Values.Where(n => n.kind == BuildNodeKind.Source))
                foreach (string guid in source.sourceGuids)
                {
                    if (string.IsNullOrEmpty(guid) || paths.ContainsKey(guid)) continue;
                    string path = AssetDatabase.GUIDToAssetPath(guid); GuidQueries++;
                    paths.Add(guid, path);
                    if (!string.IsNullOrEmpty(path))
                    {
                        string directory = AssetDatabase.IsValidFolder(path) ? path : Path.GetDirectoryName(path)?.Replace('\\', '/');
                        folderNames.Add(guid, Path.GetFileName(directory ?? ""));
                    }
                }
            foreach (var node in nodes.Values)
            {
                var upstream = new HashSet<string>(); var pending = new Stack<string>(); pending.Push(node.id);
                while (pending.Count > 0)
                {
                    string id = pending.Pop(); if (!upstream.Add(id)) continue;
                    foreach (string parent in parents[id]) pending.Push(parent);
                }
                var sources = upstream.Select(id => nodes[id]).Where(n => n.kind == BuildNodeKind.Source).OrderBy(n => n.id, StringComparer.Ordinal);
                var guids = sources.SelectMany(n => n.sourceGuids).Where(g => !string.IsNullOrEmpty(g)).ToArray();
                string group = "";
                if (node.kind == BuildNodeKind.Pack)
                    group = ABBuildGraph.UsesDirectoryGroupName(node)
                        ? guids.Where(folderNames.ContainsKey).Select(g => folderNames[g]).FirstOrDefault() ?? ""
                        : node.bundleName ?? "";
                var inputPaths = guids.Select(g => paths.TryGetValue(g, out string path) && !string.IsNullOrEmpty(path) ? path : "丢失输入 GUID: " + g).Distinct().OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToArray();
                string detail = inputPaths.Length == 0 ? "无上游资源路径" : inputPaths[0] + (inputPaths.Length > 1 ? "（另 " + (inputPaths.Length - 1) + " 个）" : "");
                if (!string.IsNullOrEmpty(group)) detail = "分组：" + group + " · " + detail;
                entries.Add(new Entry
                {
                    id = node.id, title = node.title ?? "", kind = node.kind, group = group, paths = inputPaths, detail = detail,
                    tooltip = ABBuildGraph.KindName(node.kind) + " · " + node.title + "\nID: " + node.id + (group.Length > 0 ? "\n分组：" + group : "") + "\n" + string.Join("\n", inputPaths)
                });
            }
            snapshot = nextSnapshot; generation = ABPreviewChanges.Generation; RebuildCount++; return true;
        }

        internal List<Entry> Find(string query)
        {
            string text = (query ?? "").Trim().Replace('\\', '/');
            var terms = text.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            return entries.Where(e => terms.All(e.Matches)).OrderBy(e => string.Equals(e.title, text, StringComparison.OrdinalIgnoreCase) ? 0 :
                e.title.StartsWith(text, StringComparison.OrdinalIgnoreCase) ? 1 : Contains(e.title, text) ? 2 : 3)
                .ThenBy(e => e.title, StringComparer.OrdinalIgnoreCase).ThenBy(e => e.kind).ThenBy(e => e.detail, StringComparer.OrdinalIgnoreCase).ThenBy(e => e.id, StringComparer.Ordinal).ToList();
        }
    }
}
