using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace ResourceBuildGraph
{
    public enum BuildNodeKind { Source, Filter, Pack, Output }
    public enum PackMode { PerAsset, PerDirectory, Together, ByCount }
    public enum BundleCompression { Uncompressed = 0, Lzma = 1, Lz4 = 2 }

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
        public int assetsPerBundle = 10;
        public string bundleName = "";
        public bool customBundleName;
    }

    [Serializable]
    public sealed class BuildEdge
    {
        public string from, to;
        public BuildEdge(string from, string to) { this.from = from; this.to = to; }
    }

    // Editor-only configuration; never referenced by a runtime scene or Resources.
    [CreateAssetMenu(menuName = "ResourceManager/AB 节点打包配置", fileName = "ABBuildGraph")]
    public sealed class ABBuildGraph : ScriptableObject
    {
        public int version = 1;
        public List<BuildNode> nodes = new List<BuildNode>();
        public List<BuildEdge> edges = new List<BuildEdge>();
        public BuildTarget target = BuildTarget.StandaloneWindows64;
        public BundleCompression compression = BundleCompression.Lz4;
        public bool incrementalBundles = true;
        [Range(1, 8)] public int fileIoConcurrency = 2;
        public string outputRoot = "outPath";
        public bool useProjectVersion = true;
        public string releaseVersion = "1.000";
        public List<string> playerSceneGuids = new List<string>();
        public List<string> playerCopyGuids = new List<string>();
        public List<ABRawCopyRule> rawCopyRules = new List<ABRawCopyRule>();
        public List<string> excludedCopyPaths = new List<string> { "Assets/3rd/ResLib/Editor", "Assets/3rd/ResLib/BuildGraph" };
        public List<string> allowedCopyFiles = new List<string>(); // Exact files only; never opens an ignored subtree.
        public string playerName = "Game";
        public bool developmentPlayer;
        public List<string> excludedPackageNames = new List<string>();
        public Vector2 pan = new Vector2(25, 45);
        public float zoom = 1;

        void OnEnable() { UpgradeOutputDefault(); }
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
    }
}
