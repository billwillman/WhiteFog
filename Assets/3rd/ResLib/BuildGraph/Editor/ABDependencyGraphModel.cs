using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace ResourceBuildGraph
{
    // Presentation-only graph. One node per AB key, never one per dependency path.
    internal sealed class ABDependencyGraphModel
    {
        internal const int MaxNodes = 240, MaxEdges = 1200;
        internal static readonly Vector2 NodeSize = new Vector2(242, 106);
        internal sealed class Node
        {
            public PlannedBundle bundle;
            public string title, kind, tooltip;
            public int users, depth;
            public Vector2 position;
        }
        internal struct Edge { public Node from, to; }
        readonly Dictionary<string, Node> index = new Dictionary<string, Node>();
        readonly Dictionary<string, List<string>> outgoing = new Dictionary<string, List<string>>(), incoming = new Dictionary<string, List<string>>();
        readonly HashSet<string> expanded = new HashSet<string>(), visibleKeys = new HashSet<string>();
        readonly List<Node> nodes = new List<Node>();
        readonly List<Edge> edges = new List<Edge>();
        List<string> roots = new List<string>();
        BuildPlan plan;
        string root;
        bool reverse;
        internal IReadOnlyList<Node> Nodes => nodes;
        internal IReadOnlyList<Edge> Edges => edges;
        internal int TotalCount => index.Count;
        internal bool Limited { get; private set; }
        internal bool Expanded(string key) => expanded.Contains(key);
        internal int NextCount(string key) => Links.TryGetValue(key, out var next) ? next.Count : 0;
        Dictionary<string, List<string>> Links => reverse ? incoming : outgoing;

        internal bool SetPlan(BuildPlan value, bool reversed, string focus)
        {
            if (plan == value && reverse == reversed && root == focus) return false;
            if (plan != value)
            {
                index.Clear(); outgoing.Clear(); incoming.Clear();
                if (value != null)
                {
                    foreach (var b in value.bundles)
                    {
                        index.Add(b.name, new Node { bundle = b, title = ABBundleDisplay.Title(b), kind = ABBundleDisplay.Kind(b, value), tooltip = ABBundleDisplay.Tooltip(b) });
                        outgoing.Add(b.name, new List<string>()); incoming.Add(b.name, new List<string>());
                    }
                    foreach (var b in value.bundles)
                        foreach (var dependency in b.dependencies.Distinct())
                            if (index.ContainsKey(dependency)) { outgoing[b.name].Add(dependency); incoming[dependency].Add(b.name); }
                    foreach (var key in index.Keys)
                    { outgoing[key].Sort(Compare); incoming[key].Sort(Compare); index[key].users = incoming[key].Count; }
                }
            }
            plan = value; reverse = reversed; root = focus;
            roots = FindRoots(); expanded.Clear();
            foreach (var key in roots.Take(64)) expanded.Add(key);
            Rebuild(); return true;
        }
        int Compare(string a, string b)
        { int c = StringComparer.OrdinalIgnoreCase.Compare(index[a].title, index[b].title); return c == 0 ? StringComparer.Ordinal.Compare(a, b) : c; }
        List<string> FindRoots()
        {
            if (root != null && index.ContainsKey(root)) return new List<string> { root };
            var ordered = index.Keys.ToList(); ordered.Sort(Compare);
            var result = ordered.Where(k => (reverse ? outgoing : incoming)[k].Count == 0).ToList();
            // Also seed disconnected cycles. A cycle must not silently disappear just
            // because another component has a normal zero-indegree root.
            var seen = new HashSet<string>(); var stack = new Stack<string>(result);
            Visit(stack, seen);
            foreach (var key in ordered)
                if (!seen.Contains(key)) { result.Add(key); stack.Push(key); Visit(stack, seen); }
            return result;
        }
        void Visit(Stack<string> stack, HashSet<string> seen)
        {
            while (stack.Count > 0)
            {
                string key = stack.Pop(); if (!seen.Add(key)) continue;
                foreach (var next in Links[key]) if (!seen.Contains(next)) stack.Push(next);
            }
        }
        internal void Toggle(string key)
        {
            if (!index.ContainsKey(key)) return;
            if (!expanded.Remove(key)) expanded.Add(key);
            Rebuild();
        }
        internal void Collapse()
        { expanded.Clear(); Rebuild(); }
        internal Node FindVisible(string key) => key != null && visibleKeys.Contains(key) ? index[key] : null;
        void Rebuild()
        {
            nodes.Clear(); edges.Clear(); visibleKeys.Clear(); Limited = false;
            var queue = new Queue<Node>();
            foreach (var key in roots)
            {
                if (nodes.Count >= MaxNodes) { Limited = true; break; }
                var node = index[key]; node.depth = 0; nodes.Add(node); visibleKeys.Add(key); queue.Enqueue(node);
            }
            while (queue.Count > 0)
            {
                var node = queue.Dequeue(); if (!expanded.Contains(node.bundle.name)) continue;
                foreach (var key in Links[node.bundle.name])
                {
                    if (visibleKeys.Contains(key)) continue;
                    if (nodes.Count >= MaxNodes) { Limited = true; break; }
                    var child = index[key]; child.depth = node.depth + 1;
                    nodes.Add(child); visibleKeys.Add(key); queue.Enqueue(child);
                }
            }
            // Edges always mean "from depends on to", even in reverse traversal.
            foreach (var node in nodes)
                foreach (var key in outgoing[node.bundle.name])
                    if (visibleKeys.Contains(key))
                    {
                        if (edges.Count >= MaxEdges) { Limited = true; break; }
                        edges.Add(new Edge { from = node, to = index[key] });
                    }
            Arrange();
        }
        internal void Arrange()
        {
            var levels = nodes.GroupBy(n => n.depth).OrderBy(g => g.Key).ToList();
            int tallest = levels.Count == 0 ? 0 : levels.Max(g => g.Count());
            foreach (var level in levels)
            {
                int row = 0;
                foreach (var node in level.OrderBy(n => n.title, StringComparer.OrdinalIgnoreCase).ThenBy(n => n.bundle.name, StringComparer.Ordinal))
                    node.position = new Vector2(level.Key * (NodeSize.x + 90), ((tallest - level.Count()) * .5f + row++) * (NodeSize.y + 24));
            }
        }
        internal Rect Bounds()
        {
            if (nodes.Count == 0) return new Rect(0, 0, NodeSize.x, NodeSize.y);
            return Rect.MinMaxRect(nodes.Min(n => n.position.x), nodes.Min(n => n.position.y), nodes.Max(n => n.position.x) + NodeSize.x, nodes.Max(n => n.position.y) + NodeSize.y);
        }
    }
}
