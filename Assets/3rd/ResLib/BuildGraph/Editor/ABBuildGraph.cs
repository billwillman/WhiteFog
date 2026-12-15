using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace ResourceBuildGraph
{
    public enum BuildNodeKind { Source, Filter, Pack, Output }
    public enum PackMode { PerAsset = 0, PerDirectory = 1, Together = 2, ByCount = 3, PerSubdirectory = 4 }
    public enum BundleCompression { Uncompressed = 0, Lzma = 1, Lz4 = 2 }
    public enum ABDeliveryMode
    {
        FullLocal = 0,
        AppSplit = 1,
        WeixinMiniGameThreeStage = 2,
        WebGLThreeStage = 3
    }
    public enum ABDeliveryTier : byte
    {
        FirstPackage = 1,
        Secondary = 2,
        OnDemand = 3
    }

    [Serializable]
    public sealed class ABRawCopyRule
    {
        public bool enabled = true;
        public string sourcePath = "";
        public string targetDirectory = ""; // Relative to the new Proj's StreamingAssets.
        public bool recursive = true;
        public string includePattern = "*";
        public string excludePattern = "";
        public string requiredFiles = ""; // Exact paths relative to source; separated by semicolon/newline.
    }

    [Serializable]
    public sealed class ABAudioDirectCopyRule
    {
        public bool enabled = true;
        public string sourceDirectory = "";
        public bool recursive = true;
        public string includePattern = "*.ogg;*.wav;*.m4a;*.mp3;*.aac;*.flac;*.opus";
        public string excludePattern = "";
        public ABDeliveryTier deliveryTier = ABDeliveryTier.OnDemand;
        public string downloadGroup = "base";
        public bool onlyMiniGameAndWebGL = true;
    }

    [Serializable]
    public sealed class BuildNode
    {
        public string id = Guid.NewGuid().ToString("N");
        public string title;
        public BuildNodeKind kind;
        public Vector2 position;
        public List<string> sourceGuids = new List<string>();
        public bool recursive = true;
        public string extensions = "";
        public string includePattern = "*";
        public string excludePattern = "";
        public PackMode packMode;
        public bool subdirectoryRecursive = true;
        public int assetsPerBundle = 10;
        public string bundleName = "";
        public bool customBundleName;
        public ABDeliveryTier outputTier = ABDeliveryTier.FirstPackage;
        public string downloadGroup = "";
        public bool collectedLocked;
        public ABDeliveryTier collectedTier = ABDeliveryTier.FirstPackage;
        public List<string> lockedSourceGuids = new List<string>();
        public string collectedStamp = "";
    }

    [Serializable]
    public sealed class BuildEdge
    {
        public string from, to;
        public BuildEdge(string from, string to) { this.from = from; this.to = to; }
    }

    // UE Blueprint-style visual comment & group-drag container (view-only metadata; never alters AB build hashes).
    [Serializable]
    public sealed class BuildCommentBox
    {
        public string id = Guid.NewGuid().ToString("N");
        public string title = "备注分组";
        public string note = "";
        public Vector2 position;
        public Vector2 size = new Vector2(460f, 220f);
        public Color color = new Color(0.24f, 0.48f, 0.68f, 1f);
        public bool moveContainedNodes = true;

        public Rect WorldRect => new Rect(position, size);
    }

    // Editor-only configuration; never referenced by a runtime scene or Resources.
    [CreateAssetMenu(menuName = "ResourceManager/AB 节点打包配置", fileName = "ABBuildGraph")]
    public sealed class ABBuildGraph : ScriptableObject
    {
        public const float CommentHeaderHeight = 32f;
        public static readonly Vector2 DefaultNodeSize = new Vector2(210f, 92f);
        public static readonly Vector2 MinCommentSize = new Vector2(240f, 140f);
        public static readonly Vector4 CommentWrapPadding = new Vector4(24f, 46f, 24f, 24f); // left, top (includes header), right, bottom

        public int version = 1;
        public List<BuildNode> nodes = new List<BuildNode>();
        public List<BuildEdge> edges = new List<BuildEdge>();
        public List<BuildCommentBox> comments = new List<BuildCommentBox>();
        public BuildTarget target = BuildTarget.StandaloneWindows64;
        public ABDeliveryMode deliveryMode = ABDeliveryMode.FullLocal;
        public float onDemandWarnMB = 2f;
        public float onDemandErrorMB = 5f;
        public bool blockBuildOnOversizeOnDemand;
        public BundleCompression compression = BundleCompression.Lz4;
        public bool incrementalBundles = true;
        [Range(1, 8)] public int fileIoConcurrency = 2;
        public string outputRoot = "outPath";
        [HideInInspector] public string webGLCdnRoot = "";
        public bool useProjectVersion = true;
        public string releaseVersion = "1.000";
        public List<string> playerSceneGuids = new List<string>();
        public List<string> playerCopyGuids = new List<string>();
        public List<ABRawCopyRule> rawCopyRules = new List<ABRawCopyRule>();
        public List<ABAudioDirectCopyRule> audioDirectCopyRules = new List<ABAudioDirectCopyRule>();
        public List<string> excludedCopyPaths = new List<string> { "Assets/3rd/ResLib/Editor", "Assets/3rd/ResLib/BuildGraph" };
        public List<string> allowedCopyFiles = new List<string>(); // Exact files only; never opens an ignored subtree.
        public string playerName = "Game";
        public bool developmentPlayer;
        public List<string> excludedPackageNames = new List<string>();
        public Vector2 pan = new Vector2(25, 45);
        public float zoom = 1;

        void OnEnable()
        {
            UpgradeOutputDefault();
            if (deliveryMode != ABDeliveryMode.FullLocal && nodes.Any(n => n != null && n.collectedLocked && n.collectedTier != RequiredCollectionTier()))
            {
                EnsureModeOutputs();
                EditorUtility.SetDirty(this);
            }
        }
        public void UpgradeOutputDefault()
        {
            string upgraded = ABOutputLayout.UpgradeOldDefault(outputRoot);
            if (upgraded == outputRoot) return;
            outputRoot = upgraded;
            EditorUtility.SetDirty(this);
        }

        public BuildNode Add(BuildNodeKind kind, Vector2 position)
        {
            var node = new BuildNode { kind = kind, title = KindName(kind), position = position };
            nodes.Add(node);
            return node;
        }

        public static Rect CalculateCommentBoundsForPositions(IEnumerable<Vector2> nodePositions)
        {
            float minX = float.PositiveInfinity, minY = float.PositiveInfinity;
            float maxX = float.NegativeInfinity, maxY = float.NegativeInfinity;
            int count = 0;
            if (nodePositions != null)
            {
                foreach (var pos in nodePositions)
                {
                    minX = Mathf.Min(minX, pos.x);
                    minY = Mathf.Min(minY, pos.y);
                    maxX = Mathf.Max(maxX, pos.x + DefaultNodeSize.x);
                    maxY = Mathf.Max(maxY, pos.y + DefaultNodeSize.y);
                    count++;
                }
            }
            if (count == 0)
                return new Rect(Vector2.zero, new Vector2(460f, 220f));
            float x = minX - CommentWrapPadding.x;
            float y = minY - CommentWrapPadding.y;
            float w = Mathf.Max(MinCommentSize.x, (maxX - minX) + CommentWrapPadding.x + CommentWrapPadding.z);
            float h = Mathf.Max(MinCommentSize.y, (maxY - minY) + CommentWrapPadding.y + CommentWrapPadding.w);
            return new Rect(x, y, w, h);
        }

        public BuildCommentBox AddComment(Rect worldRect, string title = "备注分组", Color? color = null)
        {
            if (comments == null) comments = new List<BuildCommentBox>();
            var box = new BuildCommentBox
            {
                title = string.IsNullOrWhiteSpace(title) ? "备注分组" : title.Trim(),
                position = worldRect.position,
                size = new Vector2(Mathf.Max(MinCommentSize.x, worldRect.width), Mathf.Max(MinCommentSize.y, worldRect.height)),
                color = color ?? new Color(0.24f, 0.48f, 0.68f, 1f),
                moveContainedNodes = true
            };
            comments.Add(box);
            return box;
        }

        public BuildCommentBox WrapNodesInComment(IEnumerable<BuildNode> targetNodes, string title = "备注分组", Color? color = null)
        {
            var valid = (targetNodes ?? Enumerable.Empty<BuildNode>()).Where(n => n != null).ToList();
            string resolvedTitle = title;
            if (string.IsNullOrWhiteSpace(resolvedTitle))
            {
                resolvedTitle = valid.Count == 1 && !string.IsNullOrWhiteSpace(valid[0].title)
                    ? valid[0].title + " · 备注"
                    : "备注分组";
            }
            var rect = CalculateCommentBoundsForPositions(valid.Select(n => n.position));
            return AddComment(rect, resolvedTitle, color);
        }

        public static bool IsNodeInsideComment(BuildNode node, BuildCommentBox box)
        {
            if (node == null || box == null) return false;
            Vector2 center = node.position + DefaultNodeSize * 0.5f;
            return box.WorldRect.Contains(center);
        }

        public List<BuildNode> GetNodesInsideComment(BuildCommentBox box)
        {
            var result = new List<BuildNode>();
            if (box == null || nodes == null) return result;
            var world = box.WorldRect;
            for (int i = 0; i < nodes.Count; i++)
            {
                var n = nodes[i];
                if (n != null && world.Contains(n.position + DefaultNodeSize * 0.5f))
                    result.Add(n);
            }
            return result;
        }

        public List<BuildCommentBox> GetNestedCommentsInside(BuildCommentBox outer)
        {
            var result = new List<BuildCommentBox>();
            if (outer == null || comments == null) return result;
            var outerRect = outer.WorldRect;
            for (int i = 0; i < comments.Count; i++)
            {
                var inner = comments[i];
                if (inner == null || inner.id == outer.id) continue;
                var r = inner.WorldRect;
                if (outerRect.Contains(r.min) && outerRect.Contains(r.max))
                    result.Add(inner);
            }
            return result;
        }

        public void CreateDefault()
        {
            nodes.Clear(); edges.Clear();
            var source = Add(BuildNodeKind.Source, new Vector2(0, 60));
            var pack = Add(BuildNodeKind.Pack, new Vector2(280, 60));
            var output = Add(BuildNodeKind.Output, new Vector2(560, 60));
            edges.Add(new BuildEdge(source.id, pack.id));
            edges.Add(new BuildEdge(pack.id, output.id));
        }

        public static bool UsesDirectoryGroupName(BuildNode node)
        {
            // Preserve existing custom labels; "group" was the old placeholder.
            return !node.customBundleName && (string.IsNullOrWhiteSpace(node.bundleName) || node.bundleName == "group");
        }

        public string ResolveGroupName(BuildNode pack)
        {
            if (!UsesDirectoryGroupName(pack)) return pack.bundleName ?? "";
            var upstream = new HashSet<string>();
            var pending = new Stack<string>(); pending.Push(pack.id);
            while (pending.Count > 0)
            {
                string id = pending.Pop();
                if (!upstream.Add(id)) continue;
                foreach (var edge in edges) if (edge.to == id) pending.Push(edge.from);
            }
            // Node/edge list reordering must not rename a pack. Within each input
            // node the user's explicit selection order determines the first folder.
            foreach (var source in nodes.Where(n => n.kind == BuildNodeKind.Source && upstream.Contains(n.id)).OrderBy(n => n.id, StringComparer.Ordinal))
                foreach (string guid in source.sourceGuids)
                {
                    string path = AssetDatabase.GUIDToAssetPath(guid);
                    if (path != "Assets" && !path.StartsWith("Assets/", StringComparison.Ordinal)) continue;
                    string directory = AssetDatabase.IsValidFolder(path) ? path : Path.GetDirectoryName(path);
                    if (!string.IsNullOrEmpty(directory)) return Path.GetFileName(directory.Replace('\\', '/').TrimEnd('/'));
                }
            return "";
        }

        public static string KindName(BuildNodeKind kind)
        {
            switch (kind)
            {
                case BuildNodeKind.Source: return "资源输入";
                case BuildNodeKind.Filter: return "筛选 / 排除";
                case BuildNodeKind.Pack: return "分包规则";
                default: return "校验 / 构建输出";
            }
        }

        public static bool CanConnect(BuildNodeKind from, BuildNodeKind to)
        {
            return from != BuildNodeKind.Output && to != BuildNodeKind.Source &&
                (from != BuildNodeKind.Pack || to == BuildNodeKind.Output);
        }

        public static bool AppliesToTarget(ABAudioDirectCopyRule rule, BuildTarget buildTarget)
        {
            if (rule == null || !rule.enabled) return false;
            if (!rule.onlyMiniGameAndWebGL) return true;
            return buildTarget == BuildTarget.WebGL || IsWeixinMiniGameTarget(buildTarget);
        }

        public bool AppliesToCurrentTarget(ABAudioDirectCopyRule rule)
        {
            return AppliesToTarget(rule, target);
        }

        public static bool IsWeixinMiniGameTarget(BuildTarget buildTarget)
        {
            if (TryResolveWeixinBuildTarget(out var wxTarget) && buildTarget == wxTarget)
                return true;
            string name = buildTarget.ToString();
            return string.Equals(name, "WeixinMiniGame", StringComparison.Ordinal) ||
                   string.Equals(name, "MiniGame", StringComparison.Ordinal);
        }

        public static bool TryResolveWeixinBuildTarget(out BuildTarget buildTarget)
        {
            return Enum.TryParse("WeixinMiniGame", false, out buildTarget) ||
                   Enum.TryParse("MiniGame", false, out buildTarget);
        }

        public static bool IsThreeStage(ABDeliveryMode mode) =>
            mode == ABDeliveryMode.WeixinMiniGameThreeStage || mode == ABDeliveryMode.WebGLThreeStage;

        public static bool TryGetFixedTarget(ABDeliveryMode mode, out BuildTarget target)
        {
            if (mode == ABDeliveryMode.WeixinMiniGameThreeStage) return TryResolveWeixinBuildTarget(out target);
            target = BuildTarget.WebGL;
            return mode == ABDeliveryMode.WebGLThreeStage;
        }

        public static ABDeliveryTier[] ExpectedOutputTiers(ABDeliveryMode mode)
        {
            switch (mode)
            {
                case ABDeliveryMode.AppSplit:
                    return new[] { ABDeliveryTier.FirstPackage, ABDeliveryTier.Secondary };
                case ABDeliveryMode.WeixinMiniGameThreeStage:
                case ABDeliveryMode.WebGLThreeStage:
                    return new[] { ABDeliveryTier.FirstPackage, ABDeliveryTier.Secondary, ABDeliveryTier.OnDemand };
                default:
                    return new[] { ABDeliveryTier.FirstPackage };
            }
        }

        public static string OutputRoleTitle(ABDeliveryMode mode, ABDeliveryTier tier)
        {
            if (mode == ABDeliveryMode.FullLocal) return KindName(BuildNodeKind.Output);
            switch (tier)
            {
                case ABDeliveryTier.FirstPackage:
                    return IsThreeStage(mode) ? "首包输出 (首次进入)" : "首包输出 (StreamingAssets)";
                case ABDeliveryTier.Secondary:
                    return IsThreeStage(mode) ? "二次下载输出 (登录/章节)" : "二次下载输出 (CDN热更)";
                default:
                    return "边玩边下输出 (CDN按需)";
            }
        }

        public static string TierShortLabel(ABDeliveryTier tier)
        {
            switch (tier)
            {
                case ABDeliveryTier.FirstPackage: return "首包";
                case ABDeliveryTier.Secondary: return "二次下载";
                default: return "边玩边下";
            }
        }

        public static bool IsValidDownloadGroup(string raw, out string normalized, out string error)
        {
            string trimmed = (raw ?? "").Trim();
            if (string.IsNullOrEmpty(trimmed) || string.Equals(trimmed, "default", StringComparison.OrdinalIgnoreCase))
            {
                normalized = "base";
                error = null;
                return true;
            }
            normalized = trimmed.ToLowerInvariant();
            for (int i = 0; i < normalized.Length; i++)
            {
                char c = normalized[i];
                if (!((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '_' || c == '-'))
                {
                    error = "下载章节分组仅允许字母、数字、下划线和短横线（不能含分号、冒号、竖线或空格）：" + raw;
                    return false;
                }
            }
            error = null;
            return true;
        }

        public static string NormalizeDownloadGroup(string raw)
        {
            return IsValidDownloadGroup(raw, out string normalized, out _) ? normalized : "base";
        }

        public BuildNode FindOutputByTier(ABDeliveryTier tier)
        {
            if (deliveryMode == ABDeliveryMode.FullLocal)
                return nodes.FirstOrDefault(n => n != null && n.kind == BuildNodeKind.Output);
            return nodes.FirstOrDefault(n => n != null && n.kind == BuildNodeKind.Output && n.outputTier == tier);
        }

        public ABDeliveryTier RequiredCollectionTier()
        {
            return ABDeliveryTier.FirstPackage;
        }

        public static string LockBadgeText(BuildNode node)
        {
            if (node == null || !node.collectedLocked) return "";
            return node.collectedTier == ABDeliveryTier.Secondary
                ? "🔒 收集锁定 · 二次下载必需"
                : "🔒 收集锁定 · 首包必需";
        }

        public string GetLockProtectReason(BuildNode node)
        {
            if (IsThreeStage(deliveryMode))
                return "该节点/资源由【运行登录界面收集 AB】自动生成，属于首次启动进入登录界面的【首包输出】核心必需资源，一旦删除、断开或降级将导致首次进入打开登录界面时缺包报错或黑屏，因此不允许删除。\n\n若登录界面资源已调整，请点击右侧检查器中的【重新运行收集更新】刷新列表。";
            return "该节点/资源由【运行登录界面收集 AB】自动生成，属于二段式【首包 (StreamingAssets)】启动至登录/热更界面的核心必需资源，一旦删除、断开或降级将导致装包首次启动缺包黑屏或报错，因此不允许删除。\n\n若登录界面资源已调整，请点击右侧检查器中的【重新运行收集更新】刷新列表。";
        }

        public bool IsProtectedRoleOutput(BuildNode node)
        {
            return node != null && node.kind == BuildNodeKind.Output && deliveryMode != ABDeliveryMode.FullLocal &&
                ExpectedOutputTiers(deliveryMode).Contains(node.outputTier);
        }

        public bool IsLockedCollectionEdge(BuildEdge edge, out string reason)
        {
            reason = null;
            if (edge == null) return false;
            var from = nodes.FirstOrDefault(n => n != null && n.id == edge.from);
            var to = nodes.FirstOrDefault(n => n != null && n.id == edge.to);
            if (from == null || to == null) return false;
            if (from.collectedLocked && to.collectedLocked)
            {
                reason = GetLockProtectReason(from);
                return true;
            }
            if (from.collectedLocked && from.kind == BuildNodeKind.Pack && to.kind == BuildNodeKind.Output)
            {
                if (deliveryMode == ABDeliveryMode.FullLocal || to.outputTier <= from.collectedTier)
                {
                    reason = GetLockProtectReason(from);
                    return true;
                }
            }
            return false;
        }

        public void ApplyDeliveryMode(ABDeliveryMode nextMode)
        {
            deliveryMode = nextMode;
            if (TryGetFixedTarget(nextMode, out var fixedTarget)) target = fixedTarget;
            EnsureModeOutputs();
        }

        public void EnsureModeOutputs()
        {
            var existingOutputs = nodes.Where(n => n != null && n.kind == BuildNodeKind.Output).ToList();
            if (deliveryMode == ABDeliveryMode.FullLocal)
            {
                if (existingOutputs.Count == 0)
                    Add(BuildNodeKind.Output, new Vector2(560, 60));
                else if (existingOutputs.Count > 1)
                {
                    var primary = existingOutputs[0];
                    primary.outputTier = ABDeliveryTier.FirstPackage;
                    if (primary.title.StartsWith("首包输出", StringComparison.Ordinal))
                        primary.title = KindName(BuildNodeKind.Output);
                    for (int i = 1; i < existingOutputs.Count; i++)
                    {
                        var extra = existingOutputs[i];
                        foreach (var edge in edges.Where(e => e.to == extra.id).ToList())
                        {
                            if (!edges.Any(e => e.from == edge.from && e.to == primary.id))
                                edges.Add(new BuildEdge(edge.from, primary.id));
                        }
                        edges.RemoveAll(e => e.to == extra.id || e.from == extra.id);
                        nodes.Remove(extra);
                    }
                }
                return;
            }

            var expected = ExpectedOutputTiers(deliveryMode);
            Vector2 basePos = existingOutputs.Count > 0
                ? new Vector2(existingOutputs[0].position.x, existingOutputs.Min(o => o.position.y))
                : new Vector2(560, 60);
            var assigned = new Dictionary<ABDeliveryTier, BuildNode>();
            foreach (var tier in expected)
            {
                var match = existingOutputs.FirstOrDefault(o => o.outputTier == tier && !assigned.Values.Contains(o));
                if (match != null) assigned[tier] = match;
            }
            foreach (var tier in expected)
            {
                if (assigned.ContainsKey(tier)) continue;
                var spare = existingOutputs.FirstOrDefault(o => !assigned.Values.Contains(o));
                if (spare != null)
                {
                    spare.outputTier = tier;
                    assigned[tier] = spare;
                }
                else
                {
                    int row = Array.IndexOf(expected, tier);
                    var created = Add(BuildNodeKind.Output, basePos + new Vector2(0, row * 140));
                    created.outputTier = tier;
                    assigned[tier] = created;
                }
            }
            for (int i = 0; i < expected.Length; i++)
            {
                var tier = expected[i];
                var outNode = assigned[tier];
                outNode.outputTier = tier;
                outNode.title = OutputRoleTitle(deliveryMode, tier);
            }
            var fallback = assigned.ContainsKey(ABDeliveryTier.Secondary) ? assigned[ABDeliveryTier.Secondary] : assigned[ABDeliveryTier.FirstPackage];
            foreach (var extra in existingOutputs.Where(o => !assigned.Values.Contains(o)).ToList())
            {
                foreach (var edge in edges.Where(e => e.to == extra.id).ToList())
                {
                    if (!edges.Any(e => e.from == edge.from && e.to == fallback.id))
                        edges.Add(new BuildEdge(edge.from, fallback.id));
                }
                edges.RemoveAll(e => e.to == extra.id || e.from == extra.id);
                nodes.Remove(extra);
            }

            // Re-anchor any locked collection pack node if mode switched between 2-stage and 3-stage.
            ABDeliveryTier requiredTier = RequiredCollectionTier();
            if (assigned.TryGetValue(requiredTier, out var requiredOutput))
            {
                foreach (var lockedNode in nodes.Where(n => n != null && n.collectedLocked))
                {
                    lockedNode.collectedTier = requiredTier;
                    if (!string.IsNullOrEmpty(lockedNode.title) && requiredTier == ABDeliveryTier.FirstPackage)
                        lockedNode.title = lockedNode.title.Replace("登录收集·二次下载必需", "登录收集·首包必需");
                    if (lockedNode.kind == BuildNodeKind.Pack)
                    {
                        var outIds = new HashSet<string>(assigned.Values.Select(o => o.id));
                        edges.RemoveAll(e => e.from == lockedNode.id && outIds.Contains(e.to) && e.to != requiredOutput.id);
                        if (!edges.Any(e => e.from == lockedNode.id && e.to == requiredOutput.id))
                            edges.Add(new BuildEdge(lockedNode.id, requiredOutput.id));
                    }
                }
            }
        }
    }
}
