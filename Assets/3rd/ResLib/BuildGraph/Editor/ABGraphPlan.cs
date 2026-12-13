using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace ResourceBuildGraph
{
    public sealed class PlannedBundle
    {
        public string name, label, rule;
        public string packNodeId = "";
        public bool scene;
        public long sourceBytes;
        public long builtBytes;
        public readonly Dictionary<string, long> assetSourceBytes = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        public ABDeliveryTier explicitTier = ABDeliveryTier.FirstPackage;
        public ABDeliveryTier effectiveTier = ABDeliveryTier.FirstPackage;
        public string explicitGroup = "base";
        public readonly SortedSet<string> effectiveGroups = new SortedSet<string>(StringComparer.Ordinal);
        public string promotedBy = "";
        public bool oversizeWarn, oversizeError;
        public readonly List<string> assets = new List<string>();
        public readonly SortedSet<string> dependencies = new SortedSet<string>(StringComparer.Ordinal);

        public long EffectiveSizeBytes => builtBytes > 0 ? builtBytes : sourceBytes;

        public string FormatTierColumn()
        {
            if (effectiveTier == ABDeliveryTier.FirstPackage) return "1:base";
            if (effectiveTier == ABDeliveryTier.OnDemand) return "3:ondemand";
            if (effectiveGroups.Count == 0 || effectiveGroups.Contains("base")) return "2:base";
            return "2:" + string.Join("|", effectiveGroups);
        }
    }

    public sealed class PlannedDirectAudio
    {
        public string assetPath;
        public string logicalAddress;
        public string manifestKey => "raw:" + logicalAddress;
        public string extension;
        public long sourceBytes;
        public ABDeliveryTier effectiveTier = ABDeliveryTier.OnDemand;
        public string explicitGroup = "base";

        public string FormatTierColumn()
        {
            if (effectiveTier == ABDeliveryTier.FirstPackage) return "1:base";
            if (effectiveTier == ABDeliveryTier.OnDemand) return "3:ondemand";
            string group = ABBuildGraph.NormalizeDownloadGroup(explicitGroup);
            return "2:" + (string.IsNullOrEmpty(group) ? "base" : group);
        }
    }

    public sealed class BuildPlan
    {
        public ABDeliveryMode deliveryMode;
        public readonly List<PlannedBundle> bundles = new List<PlannedBundle>();
        public readonly List<PlannedDirectAudio> directAudios = new List<PlannedDirectAudio>();
        public readonly List<string> errors = new List<string>();
        public readonly List<string> warnings = new List<string>();
        public readonly Dictionary<string, int> nodeCounts = new Dictionary<string, int>();
        public readonly Dictionary<string, string> assetOwners = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public readonly HashSet<string> explicitAssets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public readonly List<string> dependencyReasons = new List<string>();
        public readonly List<PlannedBundle> oversizeOnDemandBundles = new List<PlannedBundle>();
        public readonly Dictionary<string, int> packOversizeCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        public readonly Dictionary<string, long> packMaxOnDemandBytes = new Dictionary<string, long>(StringComparer.Ordinal);
        public readonly Dictionary<string, bool> packHasOversizeError = new Dictionary<string, bool>(StringComparer.Ordinal);
        public ABPreviewMetrics previewMetrics;
        public bool actualDependencies;
        public string builtDirectory;
        public string sharedAbDirectory;
        public string outputRoot, buildDirectory, manifestDirectory, cdnDirectory, releaseVersion;
        public bool Valid { get { return errors.Count == 0 && bundles.Count > 0; } }
    }

    public static class ABGraphPlanner
    {
        public static string Address(string assetPath)
        {
            // Match the scene short names written by AssetBundleBuild.GetXmlFileName.
            string address = IsScene(assetPath) ? Path.GetFileName(assetPath) : assetPath.Substring("Assets/".Length);
            return address.ToLowerInvariant();
        }

        public static string Hash(string value)
        {
            using (var md5 = MD5.Create())
                return BitConverter.ToString(md5.ComputeHash(Encoding.UTF8.GetBytes(value))).Replace("-", "").ToLowerInvariant();
        }

        // ABBuild.cs: AssetBunbleInfo.GetBundleFileName(path, false, true).
        public static string LegacyBundleName(string path)
        {
            string normalized = (path ?? "").Replace('\\', '/').Trim().ToLowerInvariant();
            if (normalized.Length == 0 || normalized.Split('/').Any(p => p.Length == 0 || p == "." || p == "..") ||
                normalized.Any(c => c < 32 || "<>:\"|?*".IndexOf(c) >= 0))
                throw new InvalidOperationException("不能转换为旧式 AB 名称：" + path);
            string name = normalized.Replace('/', '$') + ".assets";
            if (name.Length + ".manifest".Length > 255 || System.Text.RegularExpressions.Regex.IsMatch(name, @"^(con|prn|aux|nul|com[0-9]|lpt[0-9])(?:\.|$)", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                throw new InvalidOperationException("旧式 AB 名称过长或为系统保留名称：" + path);
            return name;
        }

        // MD5 publishing hashes the filename WITHOUT its last extension using UTF-8:
        // pure-ASCII names produce the exact same bytes/MD5 as legacy ASCII, while
        // Chinese directory/group/asset names (e.g. 公式/动作/受击/技能/角色) never collapse to '?' and collide.
        public static string RuntimeBundleName(string bundleName)
        {
            if (bundleName.Equals("AssetBundles.xml", StringComparison.OrdinalIgnoreCase)) return "AssetBundles.xml";
            using (var md5 = MD5.Create())
                return BitConverter.ToString(md5.ComputeHash(Encoding.UTF8.GetBytes(Path.GetFileNameWithoutExtension(bundleName)))).Replace("-", "").ToLowerInvariant();
        }

        // No filename convention checks: '@' and '_' are ordinary characters.
        public static bool IsAsset(string path)
        {
            if (!path.StartsWith("Assets/", StringComparison.Ordinal) || AssetDatabase.IsValidFolder(path)) return false;
            if (path.Split('/').Any(p => p.Equals("Editor", StringComparison.OrdinalIgnoreCase))) return false;
            if (path.StartsWith("Assets/StreamingAssets/", StringComparison.OrdinalIgnoreCase)) return false;
            var ext = Path.GetExtension(path).ToLowerInvariant();
            if (new[] { ".cs", ".dll", ".asmdef", ".asmref", ".meta", ".cginc", ".hlsl", ".computeinc" }.Contains(ext)) return false;
            var type = AssetDatabase.GetMainAssetTypeAtPath(path);
            return type != null && type != typeof(DefaultAsset) && type != typeof(MonoScript) && string.IsNullOrEmpty(ABPlayerCodePolicy.EditorOnlyReason(path));
        }

        public static BuildPlan Evaluate(ABBuildGraph graph, Action<string> progress = null)
        { return ABPreviewJob.EvaluateBlocking(graph, progress); }

        public static bool IsScene(string path)
        {
            var ext = Path.GetExtension(path);
            return string.Equals(ext, ".unity", StringComparison.OrdinalIgnoreCase) || string.Equals(ext, ".scene", StringComparison.OrdinalIgnoreCase);
        }

        public static void ValidateDependencyCycles(BuildPlan plan)
        {
            var marks = new Dictionary<string, int>(); var byName = plan.bundles.ToDictionary(b => b.name);
            foreach (var bundle in plan.bundles) CheckCycle(bundle.name, byName, marks, plan.errors);
        }
        static void CheckCycle(string name, Dictionary<string, PlannedBundle> bundles, Dictionary<string, int> marks, List<string> errors)
        {
            if (marks.TryGetValue(name, out int mark)) { if (mark == 1) errors.Add("AB 循环依赖，需调整分组：" + bundles[name].label); return; }
            marks[name] = 1;
            foreach (var dep in bundles[name].dependencies)
                if (bundles.ContainsKey(dep)) CheckCycle(dep, bundles, marks, errors); else errors.Add("AB 依赖未纳入构建：" + dep);
            marks[name] = 2;
        }

        public static void ComputeEffectiveTiers(BuildPlan plan, bool recordPromotionWarnings = true)
        {
            if (plan == null) return;
            if (plan.deliveryMode == ABDeliveryMode.FullLocal)
                foreach (var item in plan.directAudios) item.effectiveTier = ABDeliveryTier.FirstPackage;
            if (plan.bundles.Count == 0) return;
            plan.warnings.RemoveAll(w => w.StartsWith("共享依赖自动提权：", StringComparison.Ordinal));
            var byName = plan.bundles.ToDictionary(b => b.name, StringComparer.Ordinal);
            foreach (var b in plan.bundles)
            {
                b.promotedBy = "";
                b.effectiveGroups.Clear();
                if (plan.deliveryMode == ABDeliveryMode.FullLocal)
                {
                    b.effectiveTier = ABDeliveryTier.FirstPackage;
                    b.effectiveGroups.Add("base");
                }
                else
                {
                    b.effectiveTier = b.explicitTier;
                    if (b.effectiveTier == ABDeliveryTier.FirstPackage)
                        b.effectiveGroups.Add("base");
                    else if (b.effectiveTier == ABDeliveryTier.Secondary)
                        b.effectiveGroups.Add(ABBuildGraph.NormalizeDownloadGroup(b.explicitGroup));
                }
            }
            if (plan.deliveryMode == ABDeliveryMode.FullLocal) return;

            bool changed = true;
            int guard = 0, maxIterations = plan.bundles.Count + 2;
            while (changed && guard++ < maxIterations)
            {
                changed = false;
                foreach (var parent in plan.bundles)
                {
                    foreach (var depName in parent.dependencies)
                    {
                        if (!byName.TryGetValue(depName, out var dep)) continue;
                        if (parent.effectiveTier < dep.effectiveTier)
                        {
                            dep.effectiveTier = parent.effectiveTier;
                            dep.promotedBy = parent.name;
                            dep.effectiveGroups.Clear();
                            if (parent.effectiveTier == ABDeliveryTier.FirstPackage)
                                dep.effectiveGroups.Add("base");
                            else if (parent.effectiveTier == ABDeliveryTier.Secondary)
                                dep.effectiveGroups.UnionWith(parent.effectiveGroups);
                            changed = true;
                        }
                        else if (parent.effectiveTier == dep.effectiveTier && dep.effectiveTier == ABDeliveryTier.Secondary)
                        {
                            int before = dep.effectiveGroups.Count;
                            bool hadBase = dep.effectiveGroups.Contains("base");
                            dep.effectiveGroups.UnionWith(parent.effectiveGroups);
                            if (dep.effectiveGroups.Count != before || (!hadBase && dep.effectiveGroups.Contains("base")))
                            {
                                if (string.IsNullOrEmpty(dep.promotedBy)) dep.promotedBy = parent.name;
                                changed = true;
                            }
                        }
                    }
                }
            }

            if (recordPromotionWarnings)
            {
                foreach (var b in plan.bundles)
                {
                    if (b.effectiveTier < b.explicitTier && b.assets.Any(plan.explicitAssets.Contains))
                    {
                        string byLabel = byName.TryGetValue(b.promotedBy, out var referrer) ? ABBundleDisplay.Title(referrer) : b.promotedBy;
                        plan.warnings.Add("共享依赖自动提权：分包【" + ABBundleDisplay.Title(b) + "】原连接在【" +
                            ABBuildGraph.TierShortLabel(b.explicitTier) + "】，因被【" + byLabel + "】依赖，已自动提权至【" +
                            ABBuildGraph.TierShortLabel(b.effectiveTier) + "】。");
                    }
                }
            }
        }

        public static void EvaluateOnDemandThresholds(BuildPlan plan, ABDeliveryMode mode, float warnMB, float errorMB, bool blockOnError, bool actualBuiltBytes)
        {
            if (plan == null) return;
            plan.oversizeOnDemandBundles.Clear();
            plan.packOversizeCounts.Clear();
            plan.packMaxOnDemandBytes.Clear();
            plan.packHasOversizeError.Clear();
            plan.warnings.RemoveAll(w => w.StartsWith("【边玩边下包体告警】", StringComparison.Ordinal) || w.StartsWith("【边玩边下包体严重超限】", StringComparison.Ordinal));
            plan.errors.RemoveAll(e => e.StartsWith("【边玩边下包体阻断】", StringComparison.Ordinal));
            foreach (var b in plan.bundles) { b.oversizeWarn = false; b.oversizeError = false; }
            if (mode != ABDeliveryMode.WeixinMiniGameThreeStage) return;

            float safeWarnMB = Mathf.Max(0.05f, warnMB);
            float safeErrorMB = Mathf.Max(safeWarnMB, errorMB);
            long warnBytes = (long)Math.Round(safeWarnMB * 1048576.0);
            long errorBytes = (long)Math.Round(safeErrorMB * 1048576.0);
            string kindNote = actualBuiltBytes ? "实际 AB 大小" : "预估大小";

            foreach (var b in plan.bundles)
            {
                if (b.effectiveTier != ABDeliveryTier.OnDemand) continue;
                long size = actualBuiltBytes ? b.builtBytes : b.EffectiveSizeBytes;
                if (size < warnBytes) continue;

                b.oversizeWarn = true;
                b.oversizeError = size >= errorBytes;
                plan.oversizeOnDemandBundles.Add(b);
                if (!string.IsNullOrEmpty(b.packNodeId))
                {
                    plan.packOversizeCounts[b.packNodeId] = (plan.packOversizeCounts.TryGetValue(b.packNodeId, out int c) ? c : 0) + 1;
                    plan.packMaxOnDemandBytes[b.packNodeId] = Math.Max(plan.packMaxOnDemandBytes.TryGetValue(b.packNodeId, out long m) ? m : 0L, size);
                    if (b.oversizeError) plan.packHasOversizeError[b.packNodeId] = true;
                }

                string topAssets = string.Join(", ", b.assets
                    .OrderByDescending(a => b.assetSourceBytes.TryGetValue(a, out long len) ? len : 0L)
                    .Take(3)
                    .Select(a => Path.GetFileName(a) + (b.assetSourceBytes.TryGetValue(a, out long len) ? string.Format("({0:F2}MB)", len / 1048576.0) : "")));

                double mb = size / 1048576.0;
                if (b.oversizeError && blockOnError)
                {
                    plan.errors.Add(string.Format(
                        "【边玩边下包体阻断】{0}（{1} {2:F2} MiB >= 严重阈值 {3:F2} MiB）。最大资源：{4}。请调整拆包粒度或移入二次下载。",
                        ABBundleDisplay.Title(b), kindNote, mb, safeErrorMB, topAssets));
                }
                else if (b.oversizeError)
                {
                    plan.warnings.Add(string.Format(
                        "【边玩边下包体严重超限】{0}（{1} {2:F2} MiB >= 严重阈值 {3:F2} MiB）。最大资源：{4}。小游戏弱网按需拉取易卡顿，建议拆分。",
                        ABBundleDisplay.Title(b), kindNote, mb, safeErrorMB, topAssets));
                }
                else
                {
                    plan.warnings.Add(string.Format(
                        "【边玩边下包体告警】{0}（{1} {2:F2} MiB >= 告警阈值 {3:F2} MiB）。最大资源：{4}。",
                        ABBundleDisplay.Title(b), kindNote, mb, safeWarnMB, topAssets));
                }
            }
            plan.oversizeOnDemandBundles.Sort((a, b) => b.EffectiveSizeBytes.CompareTo(a.EffectiveSizeBytes));
        }
    }
}
