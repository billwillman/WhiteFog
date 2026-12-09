using System;
using System.IO;
using System.Text.RegularExpressions;
using UnityEngine;

namespace ResourceBuildGraph
{
    // Matches ABBuild.cs:GetPackageVersion / ProcessVersionRes / BuildFromBuildPkg.
    // Does not call the legacy methods which delete existing output or edit Assets.
    public sealed class ABOutputLayout
    {
        public string root, version, lastVersion, cdn, sharedAbCdn, work, cacheRoot, project;

        public static string UpgradeOldDefault(string path)
        {
            string normalized = (path ?? "").Replace('\\', '/').TrimEnd('/');
            if (normalized.Equals("outPath/ResourceManagerAB", StringComparison.OrdinalIgnoreCase)) return "outPath";
            if (normalized.Equals("BuildOutput/ResourceManagerAB", StringComparison.OrdinalIgnoreCase)) return "BuildOutput";
            return path;
        }

        public static void ReadProjectVersion(out string current, out string previous)
        {
            string file = Path.Combine(Path.GetFullPath(Path.Combine(Application.dataPath, "..")), "buildVersion.cfg");
            ParseProjectVersion(File.Exists(file) ? File.ReadAllText(file, System.Text.Encoding.ASCII) : "", out current, out previous);
        }

        public static void ParseProjectVersion(string text, out string current, out string previous)
        {
            text = (text ?? "").Trim();
            if (text.Length == 0) { current = previous = "1.000"; return; }
            var parts = text.Split(';');
            current = parts[0].Trim(); previous = parts.Length > 1 ? parts[1].Trim() : current;
        }

        public static ABOutputLayout Resolve(ABBuildGraph graph)
        {
            string current, previous;
            ReadProjectVersion(out current, out previous);
            if (!graph.useProjectVersion) { current = graph.releaseVersion; previous = current; }
            ValidateVersion(current);
            string root = ABGraphBuilder.ValidateOutputRoot(graph.outputRoot);
            var result = new ABOutputLayout { root = root, version = current, lastVersion = previous,
                cdn = Path.Combine(root, current),
                sharedAbCdn = graph.deliveryMode == ABDeliveryMode.WeixinMiniGameThreeStage && ABBuildGraph.IsWeixinMiniGameTarget(graph.target) ? Path.Combine(root, "ab") : null,
                work = Path.Combine(root, ".manifest_" + current), project = Path.Combine(root, "Proj") };
            result.cacheRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "../Library/ABBuild", ABGraphPlanner.Hash(root.ToLowerInvariant()).Substring(0, 12)));
            EnsureNoLinks(result.cdn); if (!string.IsNullOrEmpty(result.sharedAbCdn)) EnsureNoLinks(result.sharedAbCdn);
            EnsureNoLinks(result.work); EnsureNoLinks(result.project); EnsureNoLinks(Path.Combine(root, "version.txt"));
            EnsureNoLinks(result.cacheRoot);
            return result;
        }

        internal string CreateBuildDirectory()
        {
            string path;
            do { path = Path.Combine(cacheRoot, Guid.NewGuid().ToString("N").Substring(0, 8)); } while (Directory.Exists(path) || File.Exists(path));
            EnsureNoLinks(path); Directory.CreateDirectory(path); return path;
        }
        internal bool OwnsBuildDirectory(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            string full = Path.GetFullPath(path);
            EnsureNoLinks(full);
            return string.Equals(Path.GetDirectoryName(full), cacheRoot, StringComparison.OrdinalIgnoreCase) && Regex.IsMatch(Path.GetFileName(full), "^[0-9a-f]{8}$");
        }

        public static void ValidateVersion(string version)
        {
            if (string.IsNullOrEmpty(version) || version.Length > 80 || !Regex.IsMatch(version, @"^[A-Za-z0-9][A-Za-z0-9._-]*$") || version.EndsWith(".", StringComparison.Ordinal))
                throw new InvalidOperationException("资源版本必须是安全的单层目录名，例如 1.000；不能含斜杠、空格、分号或路径跳转。");
            if (Regex.IsMatch(version, @"^(con|prn|aux|nul|com[0-9]|lpt[0-9])(?:\.|$)", RegexOptions.IgnoreCase) ||
                Regex.IsMatch(version, @"^(ab|StreamingAssets|Proj|Win_Build|WebGL_Build|Player|Runtime|CDN|Bundles|Index|version\.txt|PLAYER_STARTED\.txt|PLAYER_SUCCESS\.txt|PLAYER_FAILED\.txt|PlayerBuild\.log|PlayerProbe\.txt|PlayerProbe\.log)$", RegexOptions.IgnoreCase))
                throw new InvalidOperationException("版本目录名称与保留名称冲突：" + version);
        }

        public static void EnsureNoLinks(string path)
        {
            if (File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) throw new InvalidOperationException("输出不允许经过文件链接：" + path);
            for (var dir = new DirectoryInfo(path); dir != null; dir = dir.Parent)
                if (dir.Exists && (dir.Attributes & FileAttributes.ReparsePoint) != 0) throw new InvalidOperationException("输出不允许经过目录链接：" + dir.FullName);
        }

        public bool HasExistingVersion()
        {
            if (Directory.Exists(cdn) || File.Exists(cdn) || Directory.Exists(work) || File.Exists(work))
                return true;
            string latest = Path.Combine(root, "version.txt");
            if (File.Exists(latest))
            {
                try
                {
                    foreach (string line in File.ReadLines(latest))
                        if (line.Trim().Equals("res=" + version, StringComparison.OrdinalIgnoreCase))
                            return true;
                }
                catch (IOException) { }
            }
            return false;
        }

        public void RequireFreshVersion()
        {
            if (Directory.Exists(cdn) || File.Exists(cdn) || Directory.Exists(work) || File.Exists(work))
                throw new InvalidOperationException("该版本输出已存在：" + cdn + "。请开启“复用 AB 增量缓存”执行增量构建，修改版本号，或在发布面板确认“归档旧输出并重新发布”；不会静默删除旧文件。");
        }
    }
}
