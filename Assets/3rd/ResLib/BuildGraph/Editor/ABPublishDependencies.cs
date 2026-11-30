using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ResourceBuildGraph
{
    public enum ABPublishUsage { BundleOnly, PlayerOnly, BundleAndPlayer }

    public sealed class ABPublishAsset
    {
        public string path, bundle, ignoredBy;
        public ABPublishUsage usage;
        public bool Conflict => usage != ABPublishUsage.BundleOnly && !string.IsNullOrEmpty(ignoredBy);
        public string UsageLabel => usage == ABPublishUsage.BundleOnly ? "只进 AB" : usage == ABPublishUsage.PlayerOnly ? "Player 必要依赖" : "AB + Player 共用";
    }

    public sealed class ABPublishRoute
    {
        public string label;
        public string[] paths;
        public override string ToString() => label + "\n" + string.Join("\n  → ", paths);
    }

    // One preview owns one graph. Each asset's DIRECT dependencies are read once;
    // no global cache, no recursive queries while drawing, no exponential path lists.
    public sealed class ABPublishDependencies
    {
        readonly Dictionary<string, string[]> edges = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, List<string>> incoming = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, string> playerRoots, bundleRoots;
        readonly Dictionary<string, string> playerParents, bundleParents;
        public readonly List<ABPublishAsset> assets = new List<ABPublishAsset>();
        public IEnumerable<string> PlayerPaths => playerParents.Keys;
        public IEnumerable<string> BundlePaths => bundleParents.Keys;

        internal ABPublishDependencies(IDictionary<string, string> player, IDictionary<string, string> bundles,
            Func<string, IEnumerable<string>> directDependencies, Action<string> progress = null)
        {
            playerRoots = new Dictionary<string, string>(player, StringComparer.OrdinalIgnoreCase);
            bundleRoots = new Dictionary<string, string>(bundles, StringComparer.OrdinalIgnoreCase);
            playerParents = Walk(playerRoots.Keys, directDependencies, progress);
            bundleParents = Walk(bundleRoots.Keys, directDependencies, progress);
        }

        Dictionary<string, string> Walk(IEnumerable<string> roots, Func<string, IEnumerable<string>> query, Action<string> progress)
        {
            var parents = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var pending = new Queue<string>();
            foreach (string root in roots.OrderBy(p => p, StringComparer.Ordinal)) { parents.Add(root, null); pending.Enqueue(root); }
            while (pending.Count > 0)
            {
                string path = pending.Dequeue();
                if (!edges.TryGetValue(path, out var children))
                {
                    progress?.Invoke("追踪发布引用：" + path);
                    children = query(path).Where(p => !string.IsNullOrEmpty(p) && !p.Equals(path, StringComparison.OrdinalIgnoreCase))
                        .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(p => p, StringComparer.Ordinal).ToArray();
                    edges.Add(path, children);
                    foreach (string child in children)
                    {
                        if (!incoming.TryGetValue(child, out var sources)) incoming.Add(child, sources = new List<string>());
                        sources.Add(path);
                    }
                }
                foreach (string child in children)
                    if (!parents.ContainsKey(child)) { parents.Add(child, path); pending.Enqueue(child); }
            }
            return parents;
        }

        internal void Classify(IDictionary<string, string> owners, Func<string, bool> isCode, Func<string, string> ignoredBy)
        {
            assets.Clear();
            foreach (string path in PlayerPaths.Concat(BundlePaths).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(p => p, StringComparer.Ordinal))
            {
                if (!path.StartsWith("Assets/", StringComparison.Ordinal) || isCode(path)) continue;
                bool player = playerParents.ContainsKey(path), bundle = bundleParents.ContainsKey(path);
                owners.TryGetValue(path, out string owner);
                assets.Add(new ABPublishAsset { path = path, bundle = owner ?? "", ignoredBy = ignoredBy(path),
                    usage = player ? (bundle ? ABPublishUsage.BundleAndPlayer : ABPublishUsage.PlayerOnly) : ABPublishUsage.BundleOnly });
            }
        }

        public ABPublishRoute PrimaryRoute(string target, bool bundle = false)
        {
            var parents = bundle ? bundleParents : playerParents;
            var roots = bundle ? bundleRoots : playerRoots;
            if (!parents.ContainsKey(target)) return null;
            var chain = new List<string>();
            for (string at = target; at != null; at = parents[at]) chain.Add(at);
            chain.Reverse();
            return new ABPublishRoute { label = roots[chain[0]], paths = chain.ToArray() };
        }

        // One shortest COMPLETE chain per reachable root, not every permutation
        // through diamonds/cycles. All direct edges remain available in the report.
        public List<ABPublishRoute> Routes(string target, bool bundle = false)
        {
            var next = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [target] = null };
            var pending = new Queue<string>(); pending.Enqueue(target);
            while (pending.Count > 0)
            {
                string at = pending.Dequeue();
                foreach (string parent in DirectReferrers(at))
                    if (!next.ContainsKey(parent)) { next.Add(parent, at); pending.Enqueue(parent); }
            }
            var result = new List<ABPublishRoute>();
            foreach (var root in (bundle ? bundleRoots : playerRoots).OrderBy(p => p.Key, StringComparer.Ordinal))
            {
                if (!next.ContainsKey(root.Key)) continue;
                var chain = new List<string>();
                for (string at = root.Key; at != null; at = next[at]) chain.Add(at);
                result.Add(new ABPublishRoute { label = root.Value, paths = chain.ToArray() });
            }
            return result;
        }

        public IEnumerable<string> DirectReferrers(string target) => incoming.TryGetValue(target, out var sources) ? (IEnumerable<string>)sources : Array.Empty<string>();
        public string Explain(string asset) => PrimaryRoute(asset)?.ToString() ?? PrimaryRoute(asset, true)?.ToString() ?? asset;
        static string Cell(string text) => (text ?? "").Replace("\t", " ").Replace("\r", " ").Replace("\n", " | ");

        public IEnumerable<string> ReportLines()
        {
            yield return "分类依据：当前静态依赖与显式输入；不推断字符串/反射加载。代码由 Player 编译收集，不属于只进 AB 的素材。";
            yield return "分类\t资源\t所属AB\t命中忽略规则\t阻止发布\tPlayer完整代表链\tAB完整代表链";
            foreach (var asset in assets)
                yield return string.Join("\t", new[] { asset.UsageLabel, asset.path, asset.bundle, asset.ignoredBy, asset.Conflict ? "是" : "否", PrimaryRoute(asset.path)?.ToString(), PrimaryRoute(asset.path, true)?.ToString() }.Select(Cell));
            yield return "\n完整直接引用图（保留多入口、多分支及环；代表链不穷举路径组合）\n来源\t引用目标";
            foreach (var edge in edges.OrderBy(p => p.Key, StringComparer.Ordinal))
                foreach (string target in edge.Value) yield return Cell(edge.Key) + "\t" + Cell(target);
            yield return "\n根类型\t入口\t说明";
            foreach (var root in playerRoots.OrderBy(p => p.Key, StringComparer.Ordinal)) yield return "Player\t" + Cell(root.Key) + "\t" + Cell(root.Value);
            foreach (var root in bundleRoots.OrderBy(p => p.Key, StringComparer.Ordinal)) yield return "AB\t" + Cell(root.Key) + "\t" + Cell(root.Value);
        }
    }

    public sealed class ABPublishValidationException : InvalidOperationException
    {
        public readonly ProjectCopyPlan plan;
        public ABPublishValidationException(ProjectCopyPlan plan) : base("发布预检未通过，共 " + plan.errors.Count + " 项。完整分类与引用链见发布面板。\n" + string.Join("\n", plan.errors.Take(8)))
        { this.plan = plan; }
    }
}
