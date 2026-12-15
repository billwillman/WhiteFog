using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using UnityEditor;

namespace ResourceBuildGraph
{
    // Plain managed snapshot. Background phases never access the live ScriptableObject.
    internal sealed class ABGraphSnapshot
    {
        internal readonly List<BuildNode> nodes;
        internal readonly List<BuildEdge> edges;
        internal readonly BuildTarget target;
        internal readonly ABDeliveryMode deliveryMode;
        internal readonly string projectRoot;
        internal readonly List<ABAudioDirectCopyRule> audioDirectCopyRules;
        internal readonly float onDemandWarnMB;
        internal readonly float onDemandErrorMB;
        internal readonly bool blockBuildOnOversizeOnDemand;
        internal readonly string outputRoot;
        internal readonly BundleCompression compression;
        internal readonly bool incrementalBundles;
        internal ABGraphSnapshot(ABBuildGraph graph)
        {
            if (graph == null) throw new InvalidOperationException("请选择配置。");
            if (graph.version != 1) throw new InvalidOperationException("不支持的配置版本。");
            if (graph.nodes.Count > 512 || graph.edges.Count > 4096) throw new InvalidOperationException("节点图超过安全上限（512 节点 / 4096 连线），请按资源域拆分配置。");
            target = graph.target;
            deliveryMode = graph.deliveryMode;
            projectRoot = Path.GetFullPath(Path.Combine(UnityEngine.Application.dataPath, ".."));
            audioDirectCopyRules = graph.audioDirectCopyRules?.Select(r => r == null ? null : new ABAudioDirectCopyRule
            {
                enabled = r.enabled, sourceDirectory = r.sourceDirectory, recursive = r.recursive,
                includePattern = r.includePattern, excludePattern = r.excludePattern,
                deliveryTier = r.deliveryTier, downloadGroup = r.downloadGroup, onlyMiniGameAndWebGL = r.onlyMiniGameAndWebGL
            }).ToList() ?? new List<ABAudioDirectCopyRule>();
            onDemandWarnMB = graph.onDemandWarnMB;
            onDemandErrorMB = graph.onDemandErrorMB;
            blockBuildOnOversizeOnDemand = graph.blockBuildOnOversizeOnDemand;
            outputRoot = graph.outputRoot;
            compression = graph.compression;
            incrementalBundles = graph.incrementalBundles;
            nodes = graph.nodes.Select(n => n == null ? null : new BuildNode
            {
                id = n.id, title = n.title, kind = n.kind, sourceGuids = new List<string>(n.sourceGuids), recursive = n.recursive,
                extensions = n.extensions, includePattern = n.includePattern, excludePattern = n.excludePattern,
                packMode = n.packMode, subdirectoryRecursive = n.subdirectoryRecursive, assetsPerBundle = n.assetsPerBundle, bundleName = n.bundleName, customBundleName = n.customBundleName,
                outputTier = n.outputTier, downloadGroup = n.downloadGroup, collectedLocked = n.collectedLocked,
                collectedTier = n.collectedTier, lockedSourceGuids = new List<string>(n.lockedSourceGuids ?? new List<string>()),
                collectedStamp = n.collectedStamp
            }).ToList();
            edges = graph.edges.Select(e => new BuildEdge(e.from, e.to)).ToList();
        }
        internal bool Matches(ABBuildGraph graph)
        {
            if (graph == null || graph.version != 1 || graph.nodes.Count != nodes.Count || graph.edges.Count != edges.Count) return false;
            if (graph.target != target || graph.deliveryMode != deliveryMode ||
                Math.Abs(graph.onDemandWarnMB - onDemandWarnMB) > 0.0001f || Math.Abs(graph.onDemandErrorMB - onDemandErrorMB) > 0.0001f ||
                graph.blockBuildOnOversizeOnDemand != blockBuildOnOversizeOnDemand) return false;
            if ((graph.audioDirectCopyRules?.Count ?? 0) != audioDirectCopyRules.Count) return false;
            for (int i = 0; i < audioDirectCopyRules.Count; i++)
            {
                var a = audioDirectCopyRules[i];
                var b = graph.audioDirectCopyRules[i];
                if (a == null || b == null) { if (a != b) return false; continue; }
                if (a.enabled != b.enabled || a.sourceDirectory != b.sourceDirectory || a.recursive != b.recursive ||
                    a.includePattern != b.includePattern || a.excludePattern != b.excludePattern || a.deliveryTier != b.deliveryTier ||
                    a.downloadGroup != b.downloadGroup || a.onlyMiniGameAndWebGL != b.onlyMiniGameAndWebGL) return false;
            }
            for (int i = 0; i < nodes.Count; i++)
            {
                var a = nodes[i]; var b = graph.nodes[i];
                if (a == null || b == null) { if (a != b) return false; continue; }
                if (a.id != b.id || a.title != b.title || a.kind != b.kind || a.recursive != b.recursive || a.extensions != b.extensions ||
                    a.includePattern != b.includePattern || a.excludePattern != b.excludePattern || a.packMode != b.packMode ||
                    a.subdirectoryRecursive != b.subdirectoryRecursive || a.assetsPerBundle != b.assetsPerBundle ||
                    a.bundleName != b.bundleName || a.customBundleName != b.customBundleName ||
                    a.outputTier != b.outputTier || (a.downloadGroup ?? "") != (b.downloadGroup ?? "") ||
                    a.collectedLocked != b.collectedLocked || a.collectedTier != b.collectedTier ||
                    !a.sourceGuids.SequenceEqual(b.sourceGuids) ||
                    !(a.lockedSourceGuids ?? new List<string>()).SequenceEqual(b.lockedSourceGuids ?? new List<string>())) return false;
            }
            for (int i = 0; i < edges.Count; i++) if (edges[i].from != graph.edges[i].from || edges[i].to != graph.edges[i].to) return false;
            return true;
        }
    }

    internal static class ABDirectAudioScanner
    {
        internal static void Collect(string projectRoot, BuildTarget target, ABDeliveryMode deliveryMode,
            IEnumerable<ABAudioDirectCopyRule> rules, Dictionary<string, PlannedDirectAudio> directAudioSet,
            List<string> errors, List<string> warnings, CancellationToken token)
        {
            if (rules == null) return;
            foreach (var rule in rules)
            {
                token.ThrowIfCancellationRequested();
                if (rule == null) { errors?.Add("音频直拷规则包含空条目，请移除。"); continue; }
                if (!ABBuildGraph.AppliesToTarget(rule, target)) continue;
                string sourceDir = (rule.sourceDirectory ?? "").Trim().Replace('\\', '/').TrimEnd('/');
                try
                {
                    ScanDirectory(projectRoot, sourceDir, rule, deliveryMode, directAudioSet, errors, warnings, token);
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException ||
                    ex is InvalidOperationException || ex is ArgumentException || ex is NotSupportedException || ex is RegexMatchTimeoutException)
                {
                    errors?.Add("扫描音频直拷源目录失败：" + sourceDir + "（" + ex.Message + "）");
                }
            }
        }

        static void ScanDirectory(string projectRoot, string sourceDir, ABAudioDirectCopyRule rule, ABDeliveryMode deliveryMode,
            Dictionary<string, PlannedDirectAudio> directAudioSet, List<string> errors, List<string> warnings, CancellationToken token)
        {
            string invalidDirectory = "音频直拷源目录必须是 Assets 下的具体子目录，且不能位于 Assets/StreamingAssets：" + sourceDir;
            var segments = sourceDir.Split('/');
            if (!sourceDir.StartsWith("Assets/", StringComparison.Ordinal) || ABPublishPaths.IsStreaming(sourceDir) ||
                segments.Any(p => p.Length == 0 || p == "." || p == "..") ||
                sourceDir.Any(c => char.IsControl(c) || "<>:\"|?*".IndexOf(c) >= 0))
            { errors?.Add(invalidDirectory); return; }

            string fullDir = Path.GetFullPath(Path.Combine(projectRoot, sourceDir));
            string assetsRoot = Path.GetFullPath(Path.Combine(projectRoot, "Assets")) + Path.DirectorySeparatorChar;
            if (!fullDir.StartsWith(assetsRoot, StringComparison.OrdinalIgnoreCase)) { errors?.Add(invalidDirectory); return; }
            ABProjectPublisher.NoLinks(fullDir);
            if (File.Exists(fullDir)) { errors?.Add("音频直拷源路径必须是目录（不能是单个文件）：" + sourceDir); return; }
            if (!Directory.Exists(fullDir)) { errors?.Add("音频直拷源目录不存在：" + sourceDir); return; }
            if (!Enum.IsDefined(typeof(ABDeliveryTier), rule.deliveryTier)) { errors?.Add("音频直拷规则包含无效分发阶段：" + sourceDir); return; }
            if (!ABBuildGraph.IsValidDownloadGroup(rule.downloadGroup, out string normalizedGroup, out string groupError))
            { errors?.Add(groupError + "（音频直拷目录：" + sourceDir + "）"); return; }

            var effectiveTier = deliveryMode == ABDeliveryMode.FullLocal ? ABDeliveryTier.FirstPackage : rule.deliveryTier;
            var excluded = ABGraphAnalysis.CreateExclusionFilter("", rule.includePattern, rule.excludePattern);
            int matched = 0;
            if (!segments.Any(SkipSegment))
            {
                foreach (string file in Walk(fullDir, rule.recursive, token))
                {
                    string local = file.Substring(fullDir.Length + 1).Replace('\\', '/');
                    string assetPath = sourceDir + "/" + local;
                    string ext = Path.GetExtension(assetPath).ToLowerInvariant();
                    if (ext == ".meta" || ext == ".cginc" || ext == ".hlsl" || ext == ".computeinc" ||
                        ABPlayerCodePolicy.IsCode(assetPath) || excluded(local)) continue;
                    matched++;
                    if (ext.Length == 0) { errors?.Add("直拷音频文件必须包含扩展名：" + assetPath); continue; }
                    string logicalAddress = ABGraphPlanner.Address(assetPath);
                    if (logicalAddress.IndexOf('=') >= 0 || logicalAddress.IndexOf(';') >= 0)
                    { errors?.Add("直拷音频文件路径不能包含 '=' 或 ';'：" + assetPath); continue; }
                    if (directAudioSet.TryGetValue(assetPath, out var existing))
                    {
                        if (existing.effectiveTier != effectiveTier || !string.Equals(existing.explicitGroup, normalizedGroup, StringComparison.Ordinal))
                            errors?.Add("直拷音频文件被多条不同阶段/分组规则冲突命中：" + assetPath);
                        continue;
                    }
                    directAudioSet.Add(assetPath, new PlannedDirectAudio
                    {
                        assetPath = assetPath, logicalAddress = logicalAddress, extension = ext,
                        sourceBytes = new FileInfo(file).Length, effectiveTier = effectiveTier, explicitGroup = normalizedGroup
                    });
                }
            }
            if (matched == 0) warnings?.Add("音频直拷规则未匹配到任何音频文件：" + sourceDir);
        }

        static bool SkipSegment(string name) => name.StartsWith(".", StringComparison.Ordinal) || name.Equals("Editor", StringComparison.OrdinalIgnoreCase);

        static IEnumerable<string> Walk(string directory, bool recursive, CancellationToken token)
        {
            foreach (string file in Directory.EnumerateFiles(directory).OrderBy(p => p, StringComparer.Ordinal))
            {
                token.ThrowIfCancellationRequested();
                if (SkipSegment(Path.GetFileName(file))) continue;
                ABProjectPublisher.NoLinks(file);
                yield return file;
            }
            if (!recursive) yield break;
            foreach (string sub in Directory.EnumerateDirectories(directory).OrderBy(p => p, StringComparer.Ordinal))
            {
                token.ThrowIfCancellationRequested();
                if (SkipSegment(Path.GetFileName(sub))) continue;
                ABProjectPublisher.NoLinks(sub);
                foreach (string file in Walk(sub, true, token)) yield return file;
            }
        }
    }

    internal sealed class ABGraphAnalysis
    {
        internal readonly ABGraphSnapshot snapshot;
        internal readonly BuildPlan plan = new BuildPlan();
        readonly Dictionary<string, BuildNode> nodes = new Dictionary<string, BuildNode>();
        readonly Dictionary<string, List<string>> inputs = new Dictionary<string, List<string>>();
        readonly List<BuildNode> order = new List<BuildNode>();
        readonly HashSet<string> connected = new HashSet<string>();
        readonly Dictionary<string, string[]> sourceFiles = new Dictionary<string, string[]>();
        readonly Dictionary<string, List<string>> sourceErrors = new Dictionary<string, List<string>>();
        readonly Dictionary<string, string> guidPaths = new Dictionary<string, string>();
        readonly HashSet<string> folders = new HashSet<string>(StringComparer.Ordinal);
        readonly Dictionary<string, PlannedBundle> groups = new Dictionary<string, PlannedBundle>(StringComparer.Ordinal);
        readonly Dictionary<string, string> assignments = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        readonly HashSet<string> lockedClaimedAssets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int skippedByLockedCount;
        readonly Dictionary<string, string[]> direct = new Dictionary<string, string[]>();
        readonly HashSet<string> dependencyAssets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, PlannedDirectAudio> directAudioSet = new Dictionary<string, PlannedDirectAudio>(StringComparer.OrdinalIgnoreCase);
        readonly BuildNode[] outputs;
        internal string Status { get; private set; } = "检查节点配置";
        internal int Captured { get; private set; }
        internal int Scheduled { get; private set; }

        internal ABGraphAnalysis(ABGraphSnapshot snapshot)
        {
            this.snapshot = snapshot;
            plan.deliveryMode = snapshot.deliveryMode;
            foreach (var node in snapshot.nodes)
            {
                if (node == null || string.IsNullOrEmpty(node.id) || nodes.ContainsKey(node.id)) throw new InvalidOperationException("节点 ID 为空或重复。");
                nodes.Add(node.id, node); inputs.Add(node.id, new List<string>());
            }
            outputs = snapshot.nodes.Where(n => n.kind == BuildNodeKind.Output).ToArray();
            if (snapshot.deliveryMode == ABDeliveryMode.FullLocal)
            {
                if (outputs.Length != 1) throw new InvalidOperationException("配置必须有且仅有一个输出节点。");
            }
            else
            {
                var expectedTiers = ABBuildGraph.ExpectedOutputTiers(snapshot.deliveryMode);
                if (outputs.Length != expectedTiers.Length || !expectedTiers.All(t => outputs.Count(o => o.outputTier == t) == 1))
                    throw new InvalidOperationException(snapshot.deliveryMode == ABDeliveryMode.AppSplit
                        ? "App 二段式模式必须有且仅有【首包输出】与【二次下载输出】两个输出节点。"
                        : "三段式模式必须有且仅有【首包输出】【二次下载输出】【边玩边下输出】三个输出节点。");
                if (snapshot.deliveryMode == ABDeliveryMode.WeixinMiniGameThreeStage && !ABBuildGraph.IsWeixinMiniGameTarget(snapshot.target))
                    plan.errors.Add("小游戏三段式模式强绑定微信小游戏平台，请将目标平台设为 WeixinMiniGame。");
                if (snapshot.deliveryMode == ABDeliveryMode.WebGLThreeStage && snapshot.target != BuildTarget.WebGL)
                    plan.errors.Add("WebGL 三段式只允许使用 WebGL 平台。");
            }
            foreach (var edge in snapshot.edges)
            {
                if (!nodes.ContainsKey(edge.from) || !nodes.ContainsKey(edge.to)) throw new InvalidOperationException("连线引用了不存在的节点。");
                if (!ABBuildGraph.CanConnect(nodes[edge.from].kind, nodes[edge.to].kind)) throw new InvalidOperationException("非法连线：分包之后只能连接输出；输入节点没有输入端口。");
                if (inputs[edge.to].Contains(edge.from)) throw new InvalidOperationException("存在重复连线。");
                inputs[edge.to].Add(edge.from);
            }
            var marks = new Dictionary<string, int>();
            foreach (var node in snapshot.nodes) Visit(node.id, marks);
            foreach (var outNode in outputs) Collect(outNode.id, connected);
            foreach (var node in snapshot.nodes.Where(n => !connected.Contains(n.id))) plan.warnings.Add("未接入输出，忽略节点：" + node.title);
        }
        void Visit(string id, Dictionary<string, int> marks)
        {
            if (marks.TryGetValue(id, out int mark)) { if (mark == 1) throw new InvalidOperationException("节点图存在循环连线。"); return; }
            marks[id] = 1; foreach (var parent in inputs[id]) Visit(parent, marks);
            marks[id] = 2; order.Add(nodes[id]);
        }
        void Collect(string id, HashSet<string> found)
        { if (!found.Add(id)) return; foreach (var parent in inputs[id]) Collect(parent, found); }

        // Yield after each individual lookup. A single native FindAssets call cannot be preempted.
        internal IEnumerator<int> CaptureInputs(ABPreviewCatalog catalog, CancellationToken token)
        {
            ABDirectAudioScanner.Collect(snapshot.projectRoot, snapshot.target, snapshot.deliveryMode, snapshot.audioDirectCopyRules,
                directAudioSet, plan.errors, plan.warnings, token);
            plan.directAudios.Clear();
            plan.directAudios.AddRange(directAudioSet.Values.OrderBy(a => a.assetPath, StringComparer.Ordinal));
            Captured = 0; Scheduled = 0;
            var skippedEditor = new HashSet<string>(StringComparer.Ordinal);
            foreach (var node in order.Where(n => connected.Contains(n.id) && n.kind == BuildNodeKind.Source))
            {
                var files = new HashSet<string>(StringComparer.Ordinal); var errors = new List<string>(); sourceErrors.Add(node.id, errors);
                if (node.sourceGuids.Count == 0) errors.Add("输入节点未指定目录或文件：" + node.title);
                foreach (var guid in node.sourceGuids)
                {
                    token.ThrowIfCancellationRequested();
                    string path = catalog.PathForGuid(guid); guidPaths[guid] = path;
                    yield return 0;
                    if (string.IsNullOrEmpty(path)) { errors.Add("输入资源丢失，GUID：" + guid); continue; }
                    var info = catalog.Describe(path);
                    yield return 0;
                    if (info.folder)
                    {
                        folders.Add(path); Status = "扫描目录：" + path;
                        string[] foundGuids = catalog.FindGuids(path); Scheduled += foundGuids.Length;
                        yield return 0;
                        foreach (string foundGuid in foundGuids)
                        {
                            token.ThrowIfCancellationRequested(); string found = catalog.PathForGuid(foundGuid);
                            yield return 0;
                            string foundNorm = found?.Replace('\\', '/');
                            if (!string.IsNullOrEmpty(foundNorm) && !directAudioSet.ContainsKey(foundNorm) &&
                                (node.recursive || Path.GetDirectoryName(foundNorm)?.Replace('\\', '/') == path))
                            {
                                var foundInfo = catalog.Describe(found);
                                if (foundInfo.asset) files.Add(found);
                                else if (!ABPlayerCodePolicy.IsCode(found) && !string.IsNullOrEmpty(foundInfo.editorOnly) && skippedEditor.Add(found))
                                    plan.warnings.Add("已过滤制作资产：" + found + "（" + foundInfo.editorOnly + "）");
                            }
                            Captured++; Status = "采集资源：" + found;
                            yield return 0;
                        }
                    }
                    else if (directAudioSet.ContainsKey(path.Replace('\\', '/'))) continue;
                    else if (info.asset) files.Add(path);
                    else if (!ABPlayerCodePolicy.IsCode(path) && !string.IsNullOrEmpty(info.editorOnly)) plan.warnings.Add("已过滤制作资产：" + path + "（" + info.editorOnly + "）");
                    else errors.Add("不能作为运行时 AB 资源：" + path);
                }
                sourceFiles.Add(node.id, files.ToArray());
            }
        }

        string GroupName(BuildNode pack)
        {
            if (!ABBuildGraph.UsesDirectoryGroupName(pack)) return pack.bundleName ?? "";
            return Path.GetFileName(GroupPath(pack));
        }
        string GroupPath(BuildNode pack)
        {
            var upstream = new HashSet<string>(); Collect(pack.id, upstream);
            foreach (var source in snapshot.nodes.Where(n => n.kind == BuildNodeKind.Source && upstream.Contains(n.id)).OrderBy(n => n.id, StringComparer.Ordinal))
                foreach (string guid in source.sourceGuids)
                {
                    string path = guidPaths[guid];
                    if (path != "Assets" && !path.StartsWith("Assets/", StringComparison.Ordinal)) continue;
                    string directory = folders.Contains(path) ? path : Path.GetDirectoryName(path);
                    if (!string.IsNullOrEmpty(directory)) return directory.Replace('\\', '/').TrimEnd('/');
                }
            return "";
        }
        List<string> UpstreamRootFolders(BuildNode pack)
        {
            var upstream = new HashSet<string>(); Collect(pack.id, upstream);
            var list = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var source in snapshot.nodes.Where(n => n.kind == BuildNodeKind.Source && upstream.Contains(n.id)).OrderBy(n => n.id, StringComparer.Ordinal))
                foreach (string guid in source.sourceGuids)
                {
                    if (!guidPaths.TryGetValue(guid, out string path) || string.IsNullOrEmpty(path)) continue;
                    if (path != "Assets" && !path.StartsWith("Assets/", StringComparison.Ordinal)) continue;
                    if (!folders.Contains(path)) continue;
                    string norm = path.Replace('\\', '/').TrimEnd('/');
                    if (!string.IsNullOrEmpty(norm) && seen.Add(norm)) list.Add(norm);
                }
            // Match deepest selected root folder first if multiple nested folders were added.
            list.Sort((a, b) => b.Length.CompareTo(a.Length));
            return list;
        }
        static Regex[] Patterns(string patterns)
        {
            if (string.IsNullOrWhiteSpace(patterns)) return Array.Empty<Regex>();
            return patterns.Split(new[] { ';', '\n' }, StringSplitOptions.RemoveEmptyEntries).Select(p =>
                new Regex("^" + Regex.Escape(p.Trim()).Replace("\\*", ".*").Replace("\\?", ".") + "$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1))).ToArray();
        }
        // Shared with directory-import eligibility checks: a filtered-empty directory
        // must not create an empty branch using a different definition of the rules.
        internal static Predicate<string> CreateExclusionFilter(string extensions, string includePattern, string excludePattern)
        {
            var types = new HashSet<string>((extensions ?? "").Split(new[] { ',', ';', ' ', '\n' }, StringSplitOptions.RemoveEmptyEntries).Select(e => "." + e.Trim().TrimStart('.').ToLowerInvariant()));
            var include = Patterns(includePattern); var exclude = Patterns(excludePattern);
            bool emptyInclude = string.IsNullOrWhiteSpace(includePattern);
            return p => (types.Count > 0 && !types.Contains(Path.GetExtension(p).ToLowerInvariant())) ||
                (!emptyInclude && !include.Any(r => r.IsMatch(p))) || exclude.Any(r => r.IsMatch(p));
        }
        internal void EvaluateRules(CancellationToken token)
        {
            var sets = new Dictionary<string, SortedSet<string>>();
            var activeOrder = order.Where(n => connected.Contains(n.id)).ToList();
            foreach (var node in activeOrder.Where(n => n.kind != BuildNodeKind.Pack && n.kind != BuildNodeKind.Output))
            {
                token.ThrowIfCancellationRequested();
                var files = new SortedSet<string>(StringComparer.Ordinal);
                foreach (var parent in inputs[node.id]) files.UnionWith(sets[parent]);
                if (node.kind == BuildNodeKind.Source)
                { files.UnionWith(sourceFiles[node.id]); plan.errors.AddRange(sourceErrors[node.id]); }
                else if (node.kind == BuildNodeKind.Filter)
                {
                    var excluded = CreateExclusionFilter(node.extensions, node.includePattern, node.excludePattern);
                    files.RemoveWhere(p => { token.ThrowIfCancellationRequested(); return excluded(p); });
                }
                sets[node.id] = files; plan.nodeCounts[node.id] = files.Count;
            }
            // Evaluate collectedLocked Pack nodes first so mandatory Login-collected ABs take clean precedence over broad folder rules.
            foreach (var node in activeOrder.Where(n => n.kind == BuildNodeKind.Pack).OrderBy(n => n.collectedLocked ? 0 : 1))
            {
                token.ThrowIfCancellationRequested();
                var files = new SortedSet<string>(StringComparer.Ordinal);
                foreach (var parent in inputs[node.id]) files.UnionWith(sets[parent]);
                if (!Enum.IsDefined(typeof(PackMode), node.packMode))
                { plan.errors.Add("不支持的分包方式：" + node.title); sets[node.id] = files; plan.nodeCounts[node.id] = files.Count; continue; }
                if (node.packMode == PackMode.ByCount && node.assetsPerBundle <= 0)
                { plan.errors.Add("每包资源数必须大于 0：" + node.title); sets[node.id] = files; plan.nodeCounts[node.id] = files.Count; continue; }
                var linkedOutputs = outputs.Where(o => inputs[o.id].Contains(node.id)).ToArray();
                if (linkedOutputs.Length > 1)
                    plan.errors.Add("分包节点不能同时连接到多个阶段输出节点：" + node.title);
                ABDeliveryTier packTier = snapshot.deliveryMode == ABDeliveryMode.FullLocal || linkedOutputs.Length == 0
                    ? ABDeliveryTier.FirstPackage
                    : linkedOutputs[0].outputTier;
                if (node.collectedLocked && snapshot.deliveryMode != ABDeliveryMode.FullLocal && packTier > node.collectedTier)
                    plan.errors.Add("收集锁定分包节点【" + node.title + "】必须连接到【" + ABBuildGraph.TierShortLabel(node.collectedTier) + "】或更早阶段输出。");
                string packGroup = "base";
                if (ABBuildGraph.IsThreeStage(snapshot.deliveryMode) && packTier == ABDeliveryTier.Secondary)
                {
                    if (!ABBuildGraph.IsValidDownloadGroup(node.downloadGroup, out packGroup, out string groupError))
                        plan.errors.Add(groupError + "（节点：" + node.title + "）");
                }
                string groupName = node.packMode == PackMode.PerAsset ? "" : GroupName(node).Trim();
                if (node.packMode != PackMode.PerAsset && string.IsNullOrWhiteSpace(groupName)) plan.errors.Add("请先选择上游输入目录，或填写逻辑分组名：" + node.title);
                List<string> rootFolders = node.packMode == PackMode.PerSubdirectory ? UpstreamRootFolders(node) : null;
                var packedFiles = new SortedSet<string>(StringComparer.Ordinal);
                int assetIndex = 0;
                foreach (var path in files)
                {
                    token.ThrowIfCancellationRequested();
                    if (!node.collectedLocked && lockedClaimedAssets.Contains(path))
                    {
                        skippedByLockedCount++;
                        continue;
                    }
                    string key;
                    string namePath;
                    if (node.packMode == PackMode.PerSubdirectory)
                    {
                        string matchedRoot = null;
                        for (int ri = 0; ri < rootFolders.Count; ri++)
                        {
                            string candidate = rootFolders[ri];
                            if (path.StartsWith(candidate + "/", StringComparison.OrdinalIgnoreCase))
                            {
                                matchedRoot = candidate;
                                break;
                            }
                        }
                        string bucketDir;
                        string childFolderName = null;
                        if (matchedRoot != null)
                        {
                            string rel = path.Substring(matchedRoot.Length + 1);
                            int firstSlash = rel.IndexOf('/');
                            if (firstSlash < 0)
                            {
                                // Direct file sitting inside the selected parent root folder itself
                                bucketDir = matchedRoot;
                            }
                            else
                            {
                                childFolderName = rel.Substring(0, firstSlash);
                                string afterChild = rel.Substring(firstSlash + 1);
                                if (!node.subdirectoryRecursive && afterChild.IndexOf('/') >= 0)
                                    continue; // Non-recursive subdirectory option skips 2nd/3rd-level grandchild folders
                                bucketDir = matchedRoot + "/" + childFolderName;
                            }
                        }
                        else
                        {
                            // Explicit single-file input fallback
                            bucketDir = (Path.GetDirectoryName(path) ?? "").Replace('\\', '/');
                        }
                        key = "subdir:" + groupName + ":" + bucketDir.ToLowerInvariant();
                        namePath = ABBuildGraph.UsesDirectoryGroupName(node)
                            ? bucketDir
                            : (string.IsNullOrEmpty(childFolderName) ? groupName : groupName + "/" + childFolderName);
                    }
                    else
                    {
                        key = node.packMode == PackMode.PerAsset ? "asset:" + path.ToLowerInvariant() :
                            node.packMode == PackMode.PerDirectory ? "dir:" + groupName + ":" + Path.GetDirectoryName(path).Replace('\\', '/').ToLowerInvariant() : "group:" + groupName;
                        namePath = node.packMode == PackMode.PerAsset ? path : node.packMode == PackMode.PerDirectory ? Path.GetDirectoryName(path) :
                            ABBuildGraph.UsesDirectoryGroupName(node) ? GroupPath(node) : groupName;
                        if (node.packMode == PackMode.ByCount)
                        {
                            string batch = (assetIndex++ / node.assetsPerBundle + 1).ToString("D4", System.Globalization.CultureInfo.InvariantCulture);
                            key = "count:" + groupName + ":" + batch;
                            namePath += "/__batch_" + batch;
                        }
                    }
                    packedFiles.Add(path);
                    Assign(path, key, node.id, node.title, namePath, packTier, packGroup, node.id, node.collectedLocked);
                }
                sets[node.id] = packedFiles; plan.nodeCounts[node.id] = packedFiles.Count;
            }
            foreach (var node in activeOrder.Where(n => n.kind == BuildNodeKind.Output))
            {
                token.ThrowIfCancellationRequested();
                var files = new SortedSet<string>(StringComparer.Ordinal);
                foreach (var parent in inputs[node.id]) files.UnionWith(sets[parent]);
                ABDeliveryTier outTier = snapshot.deliveryMode == ABDeliveryMode.FullLocal ? ABDeliveryTier.FirstPackage : node.outputTier;
                foreach (var parent in inputs[node.id]) if (nodes[parent].kind != BuildNodeKind.Pack)
                    foreach (var path in sets[parent])
                    {
                        token.ThrowIfCancellationRequested();
                        if (lockedClaimedAssets.Contains(path)) { skippedByLockedCount++; continue; }
                        Assign(path, "asset:" + path.ToLowerInvariant(), "default", "默认单文件", null, outTier, "base", "", false);
                    }
                sets[node.id] = files; plan.nodeCounts[node.id] = files.Count;
            }
            if (skippedByLockedCount > 0)
                plan.warnings.Add("已由【登录收集锁定节点】优先归入必需阶段，自动从其他普通目录分包去重跳过 " + skippedByLockedCount + " 个资源。");
            foreach (var outNode in outputs)
                if (sets.TryGetValue(outNode.id, out var outSet)) plan.explicitAssets.UnionWith(outSet);
            if (plan.explicitAssets.Count == 0) plan.errors.Add("输出没有可打包资源。");
            sourceFiles.Clear(); sourceErrors.Clear(); guidPaths.Clear(); folders.Clear();
        }

        internal IEnumerator<int> CaptureDependencies(ABPreviewCatalog catalog, CancellationToken token)
        {
            var reportedDirectAudioDeps = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var queue = new Queue<string>(plan.assetOwners.Keys.OrderBy(p => p, StringComparer.Ordinal));
            var seen = new HashSet<string>(plan.assetOwners.Keys, StringComparer.OrdinalIgnoreCase);
            Captured = 0; Scheduled = queue.Count;
            while (queue.Count > 0)
            {
                token.ThrowIfCancellationRequested(); var path = queue.Dequeue(); Status = "分析依赖：" + path;
                var deps = catalog.Dependencies(path); direct.Add(path, deps); Captured++;
                yield return 0;
                foreach (var dep in deps)
                {
                    token.ThrowIfCancellationRequested();
                    string depNorm = dep.Replace('\\', '/');
                    if (directAudioSet.ContainsKey(depNorm))
                    {
                        if (reportedDirectAudioDeps.Add(depNorm))
                            plan.errors.Add("直拷音频资产被 AB 内资产直接序列化硬引用（请改为按路径通过 BaseResLoaderAsyncMono 加载，或将该目录移出音频直拷规则）：" + depNorm);
                        continue;
                    }
                    var info = catalog.Describe(dep);
                    if (!string.IsNullOrEmpty(info.editorOnly))
                    { plan.errors.Add("运行时资源引用 Editor-only 制作资产 / 脚本，不能静默剔除引用：" + path + " -> " + dep + "（" + info.editorOnly + "）"); continue; }
                    if (dep.StartsWith("Packages/", StringComparison.Ordinal) || !seen.Add(dep)) continue;
                    if (info.asset) { dependencyAssets.Add(dep); queue.Enqueue(dep); Scheduled++; }
                    yield return 0;
                }
            }
        }

        internal void Complete(string projectRoot, int workers, ABPreviewMetrics metrics, CancellationToken token)
        {
            var queue = new Queue<string>(plan.assetOwners.Keys.OrderBy(p => p, StringComparer.Ordinal));
            var warnings = new HashSet<string>(StringComparer.Ordinal);
            ABDeliveryTier defaultDependencyTier = ABBuildGraph.IsThreeStage(snapshot.deliveryMode)
                ? ABDeliveryTier.OnDemand
                : (snapshot.deliveryMode == ABDeliveryMode.AppSplit ? ABDeliveryTier.Secondary : ABDeliveryTier.FirstPackage);
            while (queue.Count > 0)
            {
                token.ThrowIfCancellationRequested(); var path = queue.Dequeue();
                foreach (var dep in direct[path])
                {
                    token.ThrowIfCancellationRequested();
                    if (dep.StartsWith("Packages/", StringComparison.Ordinal))
                    { if (warnings.Add(dep)) plan.warnings.Add("包依赖由 Unity 内嵌，不生成独立加载键：" + dep); continue; }
                    if (plan.assetOwners.ContainsKey(dep) || !dependencyAssets.Contains(dep)) continue;
                    Assign(dep, "asset:" + dep.ToLowerInvariant(), "dependency", "自动独立依赖", null, defaultDependencyTier, "base", ""); queue.Enqueue(dep);
                }
            }
            plan.bundles.AddRange(groups.Values.OrderBy(b => b.name, StringComparer.Ordinal));
            foreach (var collision in plan.bundles.GroupBy(b => ABGraphPlanner.RuntimeBundleName(b.name), StringComparer.Ordinal).Where(g => g.Count() > 1))
                plan.errors.Add("旧式包名 / 文件名 MD5 冲突，需调整分组名：" + string.Join(" / ", collision.Select(b => b.label + " => " + b.name)));
            if (plan.errors.Count > 0) return; // Never merge two names or silently invent a new hash scheme.
            var byName = plan.bundles.ToDictionary(b => b.name);
            foreach (var pair in direct)
            {
                token.ThrowIfCancellationRequested(); string source = plan.assetOwners[pair.Key];
                foreach (var dep in pair.Value)
                    if (plan.assetOwners.TryGetValue(dep, out var target) && source != target)
                    { byName[source].dependencies.Add(target); plan.dependencyReasons.Add(source + "\t" + target + "\t" + pair.Key + "\t" + dep); }
            }
            // Only ordinary file-system metadata is accessed in parallel; one bounded loop,
            // not one Task per asset. Results are merged serially in stable bundle/asset order.
            var paths = plan.assetOwners.Keys.ToArray(); var sizes = new long[paths.Length];
            // OnSceneLoadAsync receives only the stem and probes both supported extensions.
            foreach (var group in paths.Where(ABGraphPlanner.IsScene).GroupBy(Path.GetFileNameWithoutExtension, StringComparer.OrdinalIgnoreCase))
                if (group.Count() > 1)
                    plan.errors.Add("场景短名重复，无法按名称加载：" + string.Join(" / ", group.OrderBy(p => p, StringComparer.Ordinal)));
            Parallel.For(0, paths.Length, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Math.Min(8, workers)), CancellationToken = token }, i =>
            {
                var info = new FileInfo(Path.Combine(projectRoot, paths[i])); sizes[i] = info.Exists ? info.Length : 0;
                Interlocked.Increment(ref metrics.fileStats);
            });
            var lengths = new Dictionary<string, long>(paths.Length, StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < paths.Length; i++) lengths.Add(paths[i], sizes[i]);
            foreach (var bundle in plan.bundles)
            {
                token.ThrowIfCancellationRequested(); bundle.assets.Sort(StringComparer.Ordinal);
                var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var path in bundle.assets)
                {
                    token.ThrowIfCancellationRequested();
                    if (!names.Add(Path.GetFileName(path))) plan.errors.Add("同一 AB 存在同名文件，现有加载器无法区分：" + bundle.label + " / " + Path.GetFileName(path));
                    long assetLen = lengths[path];
                    bundle.sourceBytes += assetLen;
                    bundle.assetSourceBytes[path] = assetLen;
                }
                int scenes = bundle.assets.Count(ABGraphPlanner.IsScene); bundle.scene = scenes > 0;
                if (scenes > 0 && scenes != bundle.assets.Count) plan.errors.Add("场景不能和普通资源合包：" + bundle.label);
            }
            if (plan.explicitAssets.Any(p => p.Contains("/Resources/"))) plan.warnings.Add("Resources 内资源仍会进入 Player 内置资源；本工具不改名/移动目录。AB 构建本身不会消除这部分重复。");
            ABGraphPlanner.ValidateDependencyCycles(plan);
            ABGraphPlanner.ComputeEffectiveTiers(plan, true);
            ABGraphPlanner.EvaluateOnDemandThresholds(plan, snapshot.deliveryMode, snapshot.onDemandWarnMB, snapshot.onDemandErrorMB, snapshot.blockBuildOnOversizeOnDemand, false);
        }
        void Assign(string path, string key, string ruleId, string rule, string namePath = null, ABDeliveryTier tier = ABDeliveryTier.FirstPackage, string group = "base", string packId = "", bool isLockedCollection = false)
        {
            if (assignments.TryGetValue(path, out var prior))
            { if (prior != ruleId) plan.errors.Add("资源被多条分包规则重复命中：" + path); return; }
            if (isLockedCollection) lockedClaimedAssets.Add(path);
            if (!groups.TryGetValue(key, out var bundle))
            {
                bundle = new PlannedBundle
                {
                    name = ABGraphPlanner.LegacyBundleName(namePath ?? path),
                    label = key,
                    rule = ruleId + " | " + rule,
                    explicitTier = tier,
                    effectiveTier = tier,
                    explicitGroup = ABBuildGraph.NormalizeDownloadGroup(group),
                    packNodeId = packId ?? ""
                };
                groups.Add(key, bundle);
            }
            else if (bundle.rule != ruleId + " | " + rule && !key.StartsWith("asset:", StringComparison.Ordinal)) plan.errors.Add("不同分包节点使用了相同分组名称：" + key);
            else if (tier < bundle.explicitTier)
            {
                bundle.explicitTier = tier;
                bundle.effectiveTier = tier;
                bundle.explicitGroup = ABBuildGraph.NormalizeDownloadGroup(group);
            }
            assignments.Add(path, ruleId); plan.assetOwners.Add(path, bundle.name); bundle.assets.Add(path);
        }
    }
}
