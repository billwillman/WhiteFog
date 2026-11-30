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
        public bool scene;
        public long sourceBytes;
        public readonly List<string> assets = new List<string>();
        public readonly SortedSet<string> dependencies = new SortedSet<string>(StringComparer.Ordinal);
    }

    public sealed class BuildPlan
    {
        public readonly List<PlannedBundle> bundles = new List<PlannedBundle>();
        public readonly List<string> errors = new List<string>();
        public readonly List<string> warnings = new List<string>();
        public readonly Dictionary<string, int> nodeCounts = new Dictionary<string, int>();
        public readonly Dictionary<string, string> assetOwners = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public readonly HashSet<string> explicitAssets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public readonly List<string> dependencyReasons = new List<string>();
        public ABPreviewMetrics previewMetrics;
        public bool actualDependencies;
        public string builtDirectory;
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

        // Legacy MD5 publishing hashes the filename WITHOUT its last extension,
        // using ASCII (not UTF8 and not the grouping key). The index is special.
        public static string RuntimeBundleName(string bundleName)
        {
            if (bundleName.Equals("AssetBundles.xml", StringComparison.OrdinalIgnoreCase)) return "AssetBundles.xml";
            using (var md5 = MD5.Create())
                return BitConverter.ToString(md5.ComputeHash(Encoding.ASCII.GetBytes(Path.GetFileNameWithoutExtension(bundleName)))).Replace("-", "").ToLowerInvariant();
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
    }
}
