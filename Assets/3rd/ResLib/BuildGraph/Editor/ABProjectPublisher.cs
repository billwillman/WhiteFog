using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.PackageManager;
using UnityEngine;

namespace ResourceBuildGraph
{
    public sealed class ProjectCopyFile
    {
        public string source, relative, reason;
        public long bytes, modifiedUtc;
        public string contentSha256;
        public long snapshotModifiedUtc;
        public int metadataRefreshes;
        public bool rawFile;
    }

    public sealed class ProjectCopyPlan
    {
        public readonly List<ProjectCopyFile> files = new List<ProjectCopyFile>();
        public readonly List<string> errors = new List<string>();
        public readonly List<string> notes = new List<string>();
        public string manifest;
        public string[] scenes;
        internal string webGLCdnRoot;
        internal readonly HashSet<string> excludedWxReferences = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        internal string deliverySummary;
        public int automaticCodeFiles;
        public long automaticCodeBytes;
        public int editorCodeFiles;
        public long editorCodeBytes;
        public int shaderIncludeFiles;
        public long shaderIncludeBytes;
        public int rawFileCount;
        public long rawFileBytes;
        public double previewSeconds;
        internal ABRawFileCopy rawFiles;
        public readonly List<string> shaderCompilationReport = new List<string>();
        public readonly List<string> editorOnlyAssemblies = new List<string>();
        public readonly List<string> editorCompilationReport = new List<string>();
        public readonly List<string> codeAssemblies = new List<string>();
        public readonly List<string> excludedAssemblySources = new List<string>();
        public readonly List<string> excludedAutomaticAssemblies = new List<string>();
        public ABPublishDependencies dependencies;
        public long Bytes { get { return files.Sum(f => f.bytes); } }
        public bool Valid { get { return errors.Count == 0; } }
    }

    // Explicit Player assets, Player sources and their Editor compilation closure
    // go into a NEW project. No runtime sources or original project files change.
    public static class ABProjectPublisher
    {
        static string Project { get { return Path.GetFullPath(Path.Combine(Application.dataPath, "..")); } }
        static string Slash(string path) { return path.Replace('\\', '/').TrimEnd('/'); }
        static bool Under(string path, string parent)
        { return path.Equals(parent, StringComparison.OrdinalIgnoreCase) || path.StartsWith(parent + "/", StringComparison.OrdinalIgnoreCase); }

        public static bool IsExcluded(ABBuildGraph graph, string path)
        { return !ABPublishPaths.IsStreaming(path) && !IsAllowedFile(graph, path) && graph.excludedCopyPaths.Any(p => !string.IsNullOrWhiteSpace(p) && Under(Slash(path), Slash(p))); }
        static bool IsAllowedFile(ABBuildGraph graph, string path)
        { return graph.allowedCopyFiles != null && graph.allowedCopyFiles.Any(p => !string.IsNullOrWhiteSpace(p) && Slash(p).Equals(Slash(path), StringComparison.OrdinalIgnoreCase)); }
        internal static string IgnoredBy(ABBuildGraph graph, string path)
        { return ABPublishPaths.IsStreaming(path) || IsAllowedFile(graph, path) ? "" : graph.excludedCopyPaths.Where(p => !string.IsNullOrWhiteSpace(p) && Under(Slash(path), Slash(p))).OrderBy(p => p.Length).ThenBy(p => p, StringComparer.Ordinal).FirstOrDefault() ?? ""; }

        // The Editor-only m_Script describes this settings object, not a Player
        // component. Filter only that occurrence, never other references to it.
        internal static string[] SettingsReferences(string yaml, Func<string, string> resolve, Func<string, bool> editorOnly)
        {
            var refs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string line in yaml.Split('\n'))
                foreach (Match match in Regex.Matches(line, @"\bguid:\s*([0-9a-fA-F]{32})"))
                {
                    string asset = resolve(match.Groups[1].Value) ?? "";
                    if (!asset.StartsWith("Assets/", StringComparison.Ordinal) && !asset.StartsWith("Packages/", StringComparison.Ordinal)) continue;
                    if (line.TrimStart().StartsWith("m_Script:", StringComparison.Ordinal) && asset.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) && editorOnly(asset)) continue;
                    refs.Add(asset);
                }
            return refs.ToArray();
        }
        internal static void NoLinks(string path)
        {
            if (File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) throw new InvalidOperationException("不复制链接：" + path);
            for (var dir = new DirectoryInfo(Directory.Exists(path) ? path : Path.GetDirectoryName(path)); dir != null; dir = dir.Parent)
                if (dir.Exists && (dir.Attributes & FileAttributes.ReparsePoint) != 0) throw new InvalidOperationException("不复制目录联接：" + dir.FullName);
        }

        static IEnumerable<string> Walk(string directory, Func<string, bool> skip = null)
        {
            if (skip != null && skip(directory)) yield break;
            NoLinks(directory);
            foreach (var file in Directory.EnumerateFiles(directory)) { if (skip != null && skip(file)) continue; NoLinks(file); yield return file; }
            foreach (var sub in Directory.EnumerateDirectories(directory))
            {
                string name = Path.GetFileName(sub);
                // Dot directories can be required payload (Burst's .Runtime).
                // Only known VCS/IDE metadata may be omitted unconditionally.
                if (new[] { ".git", ".svn", ".hg", ".vs", ".idea" }.Contains(name)) continue;
                foreach (var file in Walk(sub, skip)) yield return file;
            }
        }

        static HashSet<string> CollectActiveDirectAudioPaths(ABBuildGraph graph, string project)
        {
            if (graph == null || graph.audioDirectCopyRules == null || !graph.audioDirectCopyRules.Any(graph.AppliesToCurrentTarget))
                return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var map = new Dictionary<string, PlannedDirectAudio>(StringComparer.OrdinalIgnoreCase);
            ABDirectAudioScanner.Collect(project, graph.target, graph.deliveryMode, graph.audioDirectCopyRules, map,
                null, null, System.Threading.CancellationToken.None);
            return new HashSet<string>(map.Keys, StringComparer.OrdinalIgnoreCase);
        }

        internal static IEnumerable<string> OrdinaryInputFiles(ABBuildGraph graph, string project, string path)
            => OrdinaryInputFiles(graph, project, path, CollectActiveDirectAudioPaths(graph, project));

        static IEnumerable<string> OrdinaryInputFiles(ABBuildGraph graph, string project, string path, HashSet<string> directAudios)
        {
            string error = ABPublishPaths.OrdinaryInputError(path);
            if (error.Length > 0) throw new InvalidOperationException(error);
            if (directAudios.Contains(Slash(path)) || IsExcluded(graph, path)) yield break;
            string full = Path.Combine(project, path);
            var files = Directory.Exists(full) ? Walk(full, f =>
            {
                string rel = Slash(f).Substring(Slash(project).Length + 1);
                return ABPublishPaths.IsStreaming(rel) || IsExcluded(graph, rel);
            }) : new[] { full };
            foreach (string file in files)
            {
                string rel = Slash(file).Substring(Slash(project).Length + 1);
                if (directAudios.Contains(rel)) continue;
                if (rel.EndsWith(".meta", StringComparison.OrdinalIgnoreCase) || ABPublishPaths.IsStreaming(rel) || IsExcluded(graph, rel)) continue;
                if (rel.Split('/').Any(p => p.StartsWith(".", StringComparison.Ordinal))) continue;
                yield return file;
            }
        }

        internal static bool TryWebGLCdnRoot(string value, out string root)
        {
            root = (value ?? "").Trim().TrimEnd('/');
            return Uri.TryCreate(root, UriKind.Absolute, out var uri) &&
                (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp) &&
                !string.IsNullOrEmpty(uri.Host) && uri.UserInfo.Length == 0 &&
                uri.Query.Length == 0 && uri.Fragment.Length == 0 && uri.IsWellFormedOriginalString();
        }

        public static ProjectCopyPlan Preview(ABBuildGraph graph)
        {
            var previewWatch = Stopwatch.StartNew();
            var plan = new ProjectCopyPlan();
            if (graph == null) { plan.errors.Add("未选择配置。"); return plan; }
            if (!ABPlayerBuildEntry.Supports(graph.target)) plan.errors.Add("Player 出包支持 Windows x64、WebGL 和 WeixinMiniGame。");
            if (graph.target != EditorUserBuildSettings.activeBuildTarget || EditorApplication.isCompiling)
            { plan.errors.Add("请先切换到配置目标平台并等待编译完成，再按当前 Player 程序集预检。工具不会自动切换平台。"); return plan; }
            if (EditorUtility.scriptCompilationFailed)
            { plan.errors.Add("源工程编译失败，不能使用旧程序集推断 Proj Editor 依赖；请先修复源码编译错误后再发布。"); return plan; }
            if (!Regex.IsMatch(graph.playerName ?? "", @"^[A-Za-z0-9_-]+$")) plan.errors.Add("程序名仅允许字母、数字、下划线和短横线。");
            try { ABOutputLayout.Resolve(graph); } catch (Exception ex) { plan.errors.Add(ex.Message); }
            if (graph.deliveryMode == ABDeliveryMode.WebGLThreeStage &&
                !TryWebGLCdnRoot(graph.webGLCdnRoot, out plan.webGLCdnRoot))
            {
                plan.errors.Add("请在 WebGL 出包向导填写独立的 HTTP(S) 资源根地址，指向 version.txt 所在目录。");
                return plan;
            }
            var scenes = new List<string>();
            foreach (string guid in graph.playerSceneGuids)
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (!path.StartsWith("Assets/", StringComparison.Ordinal) || !ABGraphPlanner.IsScene(path)) plan.errors.Add("入口场景丢失或不在 Assets：" + guid);
                else if (!scenes.Contains(path)) scenes.Add(path);
            }
            plan.scenes = scenes.ToArray();
            if (scenes.Count == 0) plan.errors.Add("必须显式选择至少一个 Player 入口场景。");
            var selected = new HashSet<string>(scenes, StringComparer.OrdinalIgnoreCase);
            var destinations = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                plan.notes.Add("StreamingAssets 独立管理：普通输入递归经过其上级目录时跳过该目录；原始数据仅按启用规则复制，平台 AB 由构建生成。普通输入直接选择它会报错，不会静默漏文件。");
                int legacyStreaming = ABPublishPaths.LegacyStreamingExclusions(graph);
                if (legacyStreaming > 0) plan.notes.Add("旧配置有 " + legacyStreaming + " 条 StreamingAssets 普通排除项，已不再控制此目录；可在原始文件独立管理区清理，不改变原始复制规则。");
                var directAudios = CollectActiveDirectAudioPaths(graph, Project);
                if (directAudios.Count > 0)
                    plan.notes.Add("音频目录直拷：当前目标平台（" + graph.target + "）启用直拷音频 " + directAudios.Count + " 个，已自动从 Proj 资源复制与 AB 打包中剥离，不打入 webgl.data，改由 <contentMD5><ext> 写入 CDN 清单。");
                int skippedDirectAudioExceptions = 0;
                foreach (string allowed in graph.allowedCopyFiles ?? new List<string>())
                {
                    string path = Slash(allowed ?? "");
                    string inputError = ABPublishPaths.OrdinaryInputError(path);
                    if (inputError.Length > 0) { plan.errors.Add(inputError); continue; }
                    if (!path.StartsWith("Assets/", StringComparison.Ordinal) || path.Split('/').Any(p => p == ".." || p == ".") ||
                        path.EndsWith(".meta", StringComparison.OrdinalIgnoreCase) || !File.Exists(Path.Combine(Project, path)) || AssetDatabase.IsValidFolder(path))
                    { plan.errors.Add("单文件复制例外必须是存在的 Assets 文件，不能是目录 / meta：" + path); continue; }
                    if (directAudios.Contains(path)) { skippedDirectAudioExceptions++; continue; }
                    selected.Add(path);
                }
                if (skippedDirectAudioExceptions > 0)
                    plan.notes.Add("单文件复制例外中有 " + skippedDirectAudioExceptions + " 项已按音频直拷规则剥离。");
                foreach (var guid in graph.playerCopyGuids)
                {
                    string path = AssetDatabase.GUIDToAssetPath(guid);
                    if (path != "Assets" && !path.StartsWith("Assets/", StringComparison.Ordinal)) { plan.errors.Add("复制输入丢失或不在 Assets：" + guid); continue; }
                    string inputError = ABPublishPaths.OrdinaryInputError(path);
                    if (inputError.Length > 0) { plan.errors.Add(inputError); continue; }
                    foreach (var file in OrdinaryInputFiles(graph, Project, path, directAudios))
                    {
                        string asset = Slash(file).Substring(Slash(Project).Length + 1);
                        selected.Add(asset);
                    }
                }
                var abPlan = ABGraphPlanner.Evaluate(graph, ABGraphBuilder.ReportProgress);
                if (!abPlan.Valid) plan.errors.AddRange(abPlan.errors);
                if (graph.deliveryMode == ABDeliveryMode.WebGLThreeStage)
                    plan.deliverySummary = string.Join("   ·   ", ABBuildGraph.ExpectedOutputTiers(graph.deliveryMode).Select(tier =>
                        ABBuildGraph.TierShortLabel(tier) + " " + abPlan.bundles.Count(b => b.effectiveTier == tier) +
                        " AB / " + abPlan.directAudios.Count(a => a.effectiveTier == tier) + " 直拷"));
                plan.notes.AddRange(abPlan.warnings.Where(w => w.StartsWith("已过滤制作资产：", StringComparison.Ordinal)));
                var playerRoots = selected.ToDictionary(p => p, p => scenes.Contains(p) ? "入口场景" : "显式复制输入", StringComparer.OrdinalIgnoreCase);
                var settingsEdges = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
                // PlayerSettings can reference preloaded assets, render pipelines, etc.
                foreach (string settings in Directory.GetFiles(Path.Combine(Project, "ProjectSettings"), "*.asset"))
                {
                    if (Path.GetFileName(settings) == "EditorBuildSettings.asset") continue;
                    var refs = SettingsReferences(File.ReadAllText(settings), AssetDatabase.GUIDToAssetPath, p => !string.IsNullOrEmpty(ABPlayerCodePolicy.EditorOnlyReason(p)));
                    if (refs.Length == 0) continue;
                    string relative = "ProjectSettings/" + Path.GetFileName(settings);
                    playerRoots.Add(relative, "工程设置"); settingsEdges.Add(relative, refs.ToArray());
                }
                var abRoots = abPlan.explicitAssets.ToDictionary(p => p, p => "AB 打包入口" + (abPlan.assetOwners.TryGetValue(p, out var owner) ? " [" + owner + "]" : ""), StringComparer.OrdinalIgnoreCase);
                var shaderDependencies = ABShaderDependencies.Create();
                var editorOnlyFieldCache = new Dictionary<Type, HashSet<string>>();
                plan.dependencies = new ABPublishDependencies(playerRoots, abRoots, path =>
                    settingsEdges.TryGetValue(path, out var refs) ? refs : DirectPlayerDependencies(path, shaderDependencies, editorOnlyFieldCache), ABGraphBuilder.ReportProgress);
                foreach (var issue in shaderDependencies.issues)
                    (issue.conditional ? plan.notes : plan.errors).Add(issue.message + "\n" + plan.dependencies.Explain(issue.source));
                plan.shaderCompilationReport.AddRange(shaderDependencies.report);
                plan.dependencies.Classify(abPlan.assetOwners, ABPlayerCodePolicy.IsCode, p => IgnoredBy(graph, p));
                foreach (string path in plan.dependencies.BundlePaths.Where(ABPublishPaths.IsStreaming))
                    plan.errors.Add("AB 输入 / 依赖不能使用 StreamingAssets 源文件：" + path + "。Unity 资产请移到目录外；原始数据请使用独立规则。\n" + plan.dependencies.Explain(path));
                var closure = new HashSet<string>(plan.dependencies.PlayerPaths, StringComparer.OrdinalIgnoreCase);
                int both = plan.dependencies.assets.Count(a => a.usage == ABPublishUsage.BundleAndPlayer);
                plan.notes.Add("只进 AB 的素材不复制源文件；Player 必要依赖按引用复制，共用资源 " + both + " 个。共用不等于去重，可能同时进入 Player 与 AB。忽略冲突仍阻止发布，不自动改引用 / 忽略配置。");
                int count = 0;
                foreach (var asset in closure.OrderBy(p => p, StringComparer.Ordinal))
                {
                    if ((count++ & 127) == 0) ABGraphBuilder.ReportProgress("发布工程依赖：" + asset);
                    if (directAudios.Contains(asset))
                    {
                        plan.errors.Add("直拷音频资产被 AB 内资产或 Player 场景/资源直接序列化硬引用（请改为按路径通过 BaseResLoaderAsyncMono 加载，或将该目录移出音频直拷规则）：" + asset + "\n" + plan.dependencies.Explain(asset));
                        continue;
                    }
                    if (!asset.StartsWith("Assets/", StringComparison.Ordinal) || AssetDatabase.IsValidFolder(asset)) continue;
                    if (ABPublishPaths.IsStreaming(asset)) { plan.errors.Add(ABPublishPaths.DependencyError(asset) + "\n" + plan.dependencies.Explain(asset)); continue; }
                    if (ABPlayerCodePolicy.IsCode(asset)) continue; // Collect complete Player assemblies below.
                    string editorOnly = ABPlayerCodePolicy.EditorOnlyReason(asset);
                    if (!string.IsNullOrEmpty(editorOnly)) { plan.errors.Add("发布输入引用 Editor-only 制作资产：（" + editorOnly + "）\n" + plan.dependencies.Explain(asset)); continue; }
                    if (IsExcluded(graph, asset)) { plan.errors.Add("Player 必要依赖与忽略规则冲突：" + IgnoredBy(graph, asset) + "\n" + plan.dependencies.Explain(asset)); continue; }
                    int before = plan.files.Count;
                    AddAsset(plan, destinations, asset, shaderDependencies.IsInclude(asset) ? "shader include: " + plan.dependencies.Explain(asset).Replace('\n', ' ').Replace('\r', ' ') : selected.Contains(asset) ? "explicit / scene" : "dependency");
                    if (shaderDependencies.IsInclude(asset))
                        for (int i = before; i < plan.files.Count; i++) { plan.shaderIncludeFiles++; plan.shaderIncludeBytes += plan.files[i].bytes; }
                }
                foreach (var file in Directory.GetFiles(Path.Combine(Project, "ProjectSettings")))
                    Add(plan, destinations, file, "ProjectSettings/" + Path.GetFileName(file), "project settings");
                // AB art stays out of Proj. Code references seed the Player
                // compilation graph, which supplies complete source assemblies.
                var codeSeeds = new HashSet<string>(closure.Where(ABPlayerCodePolicy.IsCode), StringComparer.OrdinalIgnoreCase);
                foreach (string dep in plan.dependencies.BundlePaths)
                {
                    if (ABPlayerCodePolicy.IsCode(dep)) codeSeeds.Add(dep);
                    if (dep.StartsWith("Packages/", StringComparison.Ordinal)) closure.Add(dep);
                }
                foreach (string seed in codeSeeds.ToArray())
                {
                    string editorOnly = ABPlayerCodePolicy.EditorOnlyReason(seed);
                    if (string.IsNullOrEmpty(editorOnly)) continue;
                    codeSeeds.Remove(seed);
                    if (selected.Contains(seed)) plan.notes.Add("Editor-only 代码不作为 Player 入口；仅在 Proj 编译依赖需要时复制：" + seed);
                    else
                    {
                        var referrers = plan.dependencies.DirectReferrers(seed).ToArray();
                        if (referrers.Length > 0 && referrers.All(r => ABPlayerCodePolicy.IsUnityStrippedPipelineEditorDependency(r, seed)))
                            continue;
                        plan.errors.Add("发布资源依赖 Editor-only 脚本：（" + editorOnly + "）\n" + plan.dependencies.Explain(seed));
                    }
                }
                // The authoring compilation includes the SDK even on WebGL. Ignore its automatic
                // code edges only. Serialized assets and retained packages still have to pass PreparePackages.
                var packages = UnityEditor.PackageManager.PackageInfo.GetAllRegisteredPackages().ToDictionary(p => p.name);
                var wx = ExcludedWeixinSdk(graph.target, packages.Values);
                var collector = new ABPlayerCodeCollector((asset, reason) =>
                {
                    if (wx != null && Under(asset, wx.assetPath)) return;
                    if (IsExcluded(graph, asset)) { plan.errors.Add("必要运行时代码与忽略规则冲突，未自动补回：" + asset + "（" + reason + "）\n" + plan.dependencies.Explain(asset)); return; }
                    if (asset.StartsWith("Packages/", StringComparison.Ordinal)) { closure.Add(asset); return; }
                    int start = plan.files.Count;
                    AddAsset(plan, destinations, asset, "auto code: " + reason);
                    for (int i = start; i < plan.files.Count; i++) { plan.automaticCodeFiles++; plan.automaticCodeBytes += plan.files[i].bytes; }
                }, plan.errors, asset => IsExcluded(graph, asset));
                collector.Collect(codeSeeds);
                plan.codeAssemblies.AddRange(collector.RequiredAssemblies);
                plan.excludedAssemblySources.AddRange(collector.ExcludedSources.OrderBy(p => p, StringComparer.Ordinal));
                plan.excludedAutomaticAssemblies.AddRange(collector.ExcludedAutomaticAssemblies.OrderBy(p => p, StringComparer.Ordinal));
                if (plan.excludedAutomaticAssemblies.Count > 0)
                    plan.notes.Add("按忽略规则跳过仅由默认程序集自动引用的完整程序集：" + string.Join(", ", plan.excludedAutomaticAssemblies) + "。没有跳过场景 / AB 脚本或显式 asmdef 引用；实际 C# 类型依赖仍须生成 Proj 编译验证。");
                var editorCollector = new ABPlayerCodeCollector((asset, reason) =>
                {
                    if (wx != null && Under(asset, wx.assetPath)) return;
                    if (IsExcluded(graph, asset)) { plan.errors.Add("Proj Editor 编译依赖与忽略规则冲突，未自动补回：" + asset + "（" + reason + "）"); return; }
                    if (asset.StartsWith("Packages/", StringComparison.Ordinal)) { closure.Add(asset); return; }
                    int start = plan.files.Count;
                    AddAsset(plan, destinations, asset, "auto editor code: " + reason);
                    for (int i = start; i < plan.files.Count; i++) { plan.editorCodeFiles++; plan.editorCodeBytes += plan.files[i].bytes; }
                }, plan.errors, asset => IsExcluded(graph, asset), true);
                editorCollector.CollectEditor(collector.RequiredAssemblies);
                plan.editorOnlyAssemblies.AddRange(editorCollector.EditorOnlyAssemblies.OrderBy(n => n, StringComparer.Ordinal));
                plan.editorCompilationReport.AddRange(editorCollector.AssemblyReport);
                PreparePackages(graph, plan, destinations, closure, packages, wx);
                if (ABPlayerBuildEntry.IsWeixinMiniGame(graph.target))
                {
                    var wxObj = ABWeixinMiniGameSetup.FindWeixinEditorConfig(out string wxConfigPath);
                    if (wxObj != null && !string.IsNullOrEmpty(wxConfigPath) &&
                        wxConfigPath.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase) &&
                        File.Exists(Path.Combine(Project, wxConfigPath)))
                    {
                        AddAsset(plan, destinations, wxConfigPath, "weixin minigame config");
                        var so = new SerializedObject(wxObj);
                        string bg = so.FindProperty("ProjectConf")?.FindPropertyRelative("bgImageSrc")?.stringValue ?? "";
                        if (!string.IsNullOrWhiteSpace(bg) && bg.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase) &&
                            File.Exists(Path.Combine(Project, bg)))
                        {
                            AddAsset(plan, destinations, Slash(bg), "weixin loading background");
                        }
                    }
                }
                var raw = ABRawFileCopy.Capture(Project, graph.rawCopyRules);
                string projectRoot = Project;
                var directAudioFullPaths = new HashSet<string>(directAudios.Select(p => Path.GetFullPath(Path.Combine(projectRoot, p))), StringComparer.OrdinalIgnoreCase);
                var abFiles = new HashSet<string>(plan.dependencies.BundlePaths.Select(p => Path.GetFullPath(Path.Combine(Project, p))), StringComparer.OrdinalIgnoreCase);
                foreach (var entry in raw.entries)
                {
                    if (directAudioFullPaths.Contains(Path.GetFullPath(entry.source))) throw new InvalidOperationException("原始文件同时命中音频直拷规则，请勿重复配置：" + entry.source);
                    if (abFiles.Contains(entry.source)) throw new InvalidOperationException("原始文件同时被 AB 引用，请从 AB 输入中排除：" + entry.source);
                }
                raw.AppendTo(plan, destinations, true);
                ABFileWork.Run(plan.files, graph.fileIoConcurrency, "计算发布输入 SHA-256", ABCopySnapshot.Fingerprint);
                raw.ValidateInventory();
                int resourceFiles = plan.files.Count(f => !f.rawFile && !f.relative.EndsWith(".meta", StringComparison.OrdinalIgnoreCase) && !ABPlayerCodePolicy.IsCode(f.relative) && ABPublishPaths.IsRuntimeResources(f.relative));
                if (resourceFiles > 0) plan.notes.Add("本次普通复制选入 Resources 文件 " + resourceFiles + " 个（不含 meta / 代码），并非自动收集全部 Resources。进入 Proj 后会随 Player 打包；与 AB 同时使用的资源可能重复，请检查分类和引用链。");
                plan.notes.Add("原始文件按独立显式规则复制到 StreamingAssets：" + plan.rawFileCount + " 文件；不进入 AB，不追踪 Unity 依赖，不受 Unity 资产忽略目录影响。缺文件、空规则、目标冲突或快照变化会阻止发布；游戏私有格式的引用完整性仍需业务验收。");
                plan.notes.Add("递归补齐 Shader / ComputeShader 字面 include 依赖 " + plan.shaderIncludeFiles + " 文件（含 meta），" + (plan.shaderIncludeBytes / 1048576d).ToString("F2") + " MiB；Assets 保留路径，Packages 沿用包解析，内置 include 由当前引擎提供。只进 AB 的源码不因此进入 Proj；所有字面条件分支保守保留，不猜测编译宏。完整引用链见发布依赖图，逐行解析见 ShaderCompilation.tsv；最终以出包零错误为准。");
                plan.notes.Add("自动收集 Player 程序集 " + plan.codeAssemblies.Count + " 个；代码 / 编译配置 / GUID 元数据 " + plan.automaticCodeFiles + " 文件，" + (plan.automaticCodeBytes / 1048576d).ToString("F2") + " MiB。完整原因见复制清单。");
                plan.notes.Add("另补 Proj Editor 编译依赖 " + plan.editorCodeFiles + " 文件，" + (plan.editorCodeBytes / 1048576d).ToString("F2") + " MiB；原样保留 asmdef / asmref / 插件平台配置。Editor-only 程序集 " + plan.editorOnlyAssemblies.Count + " 个，仅供构建工程编译，出包时检查不得进入 Player。完整引用链见 EditorCompilation.tsv。");
                if (plan.codeAssemblies.Contains("Assembly-CSharp")) plan.notes.Add("包含 Assembly-CSharp：收集未被忽略的运行时源码；同属该程序集不等于真实依赖，不会强制补回已忽略的 Demo。不会递归复制其目录里的地图素材。");
                if (plan.excludedAssemblySources.Count > 0)
                    plan.notes.Add("按忽略规则排除 " + plan.excludedAssemblySources.Count + " 个附带程序集源码（无场景 / AB / 显式输入的脚本依赖）；不代表已验证 C# 类型引用。必须以新 Proj 编译 / Player 出包为准，缺失类型会阻止出包；不会偷偷补回。完整清单发布时写入 ExcludedCode.txt。\n" + string.Join("\n", plan.excludedAssemblySources.Take(12)) + (plan.excludedAssemblySources.Count > 12 ? "\n…" : ""));
                plan.notes.Add("只复制显式输入、场景/配置依赖、必要 Player 及 Proj Editor 编译代码；不复制 Library、Temp、Logs、UserSettings、旧输出、旧平台 AB。不递归携带 Editor 工具旁的演示 / 美术资产。AB 源素材不会因参与打包而自动复制。");
                plan.notes.Add("代码按程序集及编译引用收集，尊重忽略规则；场景 / AB 直接依赖的脚本与忽略规则冲突仍报错。跨程序集反射、字符串加载数据和原生 P/Invoke 插件不能完整推导，仍须显式配置。自动代码收集不等于正式出包成功。");
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { plan.errors.Add(ex.Message); }
            plan.previewSeconds = previewWatch.Elapsed.TotalSeconds;
            return plan;
        }

        static void AddAsset(ProjectCopyPlan plan, HashSet<string> destinations, string asset, string reason)
        {
            if (ABPublishPaths.IsStreaming(asset)) throw new InvalidOperationException(ABPublishPaths.DependencyError(asset));
            Add(plan, destinations, Path.Combine(Project, asset), asset, reason);
            for (string parent = asset; parent != "Assets" && parent.Contains('/'); parent = parent.Substring(0, parent.LastIndexOf('/')))
                if (File.Exists(Path.Combine(Project, parent + ".meta"))) Add(plan, destinations, Path.Combine(Project, parent + ".meta"), parent + ".meta", reason + " / GUID metadata");
        }

        static void Add(ProjectCopyPlan plan, HashSet<string> destinations, string source, string relative, string reason)
        {
            relative = Slash(relative);
            if (!destinations.Add(relative)) return;
            plan.files.Add(ABCopySnapshot.Describe(source, relative, reason));
        }

        static UnityEditor.PackageManager.PackageInfo ExcludedWeixinSdk(BuildTarget target, IEnumerable<UnityEditor.PackageManager.PackageInfo> packages)
        {
            if (ABPlayerBuildEntry.IsWeixinMiniGame(target)) return null;
            return packages.FirstOrDefault(p => !string.IsNullOrEmpty(p.resolvedPath) &&
                File.Exists(Path.Combine(p.resolvedPath, "Runtime/WxWasmSDKRuntime.asmdef")));
        }

        [Serializable] sealed class AssemblyNameField { public string name = ""; }
        [Serializable] sealed class AssemblyReferences { public string[] references = Array.Empty<string>(); }

        // Write only the references array of a verified, staged asmdef. Preserve all other fields,
        // including those added by newer editors which JsonUtility would otherwise drop.
        static void StripWxReferences(string path, HashSet<string> excluded)
        {
            string json = File.ReadAllText(path);
            var data = JsonUtility.FromJson<AssemblyReferences>(json);
            if (data.references == null || !data.references.Any(excluded.Contains)) return;
            data.references = data.references.Where(r => !excluded.Contains(r)).ToArray();
            string field = JsonUtility.ToJson(data).Trim('{', '}');
            var pattern = new Regex(@"""references""\s*:\s*\[[^\]]*\]");
            string result = pattern.Replace(json, _ => field, 1);
            if (!JsonUtility.FromJson<AssemblyReferences>(result).references.SequenceEqual(data.references))
                throw new InvalidOperationException("隔离微信程序集引用失败：" + path);
            File.WriteAllText(path, result, new UTF8Encoding(false));
        }

        static void PreparePackages(ABBuildGraph graph, ProjectCopyPlan plan, HashSet<string> destinations, HashSet<string> assets,
            Dictionary<string, UnityEditor.PackageManager.PackageInfo> packages, UnityEditor.PackageManager.PackageInfo wx)
        {
            var manifest = new ABPackageManifest(File.ReadAllText(Path.Combine(Project, "Packages/manifest.json")));
            var omitted = new HashSet<string>(graph.excludedPackageNames, StringComparer.Ordinal);
            if (wx != null)
            {
                // The local SDK package ID may be an alias. Its global PlayerPrefs shadows UnityEngine.PlayerPrefs.
                omitted.Add(wx.name);
                foreach (string guid in AssetDatabase.FindAssets("t:AssemblyDefinitionAsset", new[] { wx.assetPath }))
                {
                    string path = AssetDatabase.GUIDToAssetPath(guid);
                    string name = JsonUtility.FromJson<AssemblyNameField>(File.ReadAllText(FileUtil.GetPhysicalPath(path))).name;
                    plan.excludedWxReferences.Add(name);
                    plan.excludedWxReferences.Add("GUID:" + guid);
                }
                plan.notes.Add("非微信 Proj 排除微信 SDK 及其程序集引用：" + wx.name);
            }
            foreach (var name in omitted) manifest.dependencies.Remove(name);
            var pending = new Queue<string>(manifest.dependencies.Keys.Concat(packages.Values.Where(p => p.source == PackageSource.Embedded && !omitted.Contains(p.name)).Select(p => p.name)));
            var required = new HashSet<string>();
            while (pending.Count > 0)
            {
                string name = pending.Dequeue();
                if (!required.Add(name)) continue;
                if (omitted.Contains(name)) throw new InvalidOperationException("被保留的包仍依赖已排除的包：" + name);
                if (!packages.TryGetValue(name, out var p)) throw new InvalidOperationException("包未完成解析：" + name);
                foreach (var dep in p.dependencies) pending.Enqueue(dep.name);
            }
            foreach (string asset in assets)
                if (asset.StartsWith("Packages/", StringComparison.Ordinal) && omitted.Contains(asset.Split('/')[1]))
                    throw new InvalidOperationException("发布输入仍引用被排除的包：" + asset);
            // Local packages must not point back to the authoring project's cache.
            // For a local tarball, resolvedPath is the directory UPM already unpacked.
            string packagesRoot = Slash(Path.Combine(Project, "Packages"));
            var packageFolders = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var package in packages.Values.Where(p => required.Contains(p.name)))
            {
                if (package.source != PackageSource.Local && package.source != PackageSource.LocalTarball &&
                    package.source != PackageSource.Embedded) continue;
                // SDKs may load templates by physical path even when the UPM package ID differs.
                // Use UPM's resolved path directly. DirectoryInfo may redirect Packages/<id> to another package.
                string sourceDir = Slash(package.resolvedPath);
                string folder = package.source != PackageSource.LocalTarball &&
                    string.Equals(Slash(Path.GetDirectoryName(sourceDir)), packagesRoot, StringComparison.OrdinalIgnoreCase)
                    ? Path.GetFileName(sourceDir) : package.name;
                if (packageFolders.TryGetValue(folder, out string other))
                    throw new InvalidOperationException($"发布目录 Packages/{folder} 冲突，包 {other} 和 {package.name} 不能写入同一目录。");
                packageFolders.Add(folder, package.name);
                foreach (string file in Walk(package.resolvedPath))
                {
                    string rel = Slash(file).Substring(sourceDir.Length + 1);
                    if (rel.StartsWith("Tests/", StringComparison.OrdinalIgnoreCase) || rel.StartsWith("Samples~/", StringComparison.OrdinalIgnoreCase) || rel.StartsWith("Documentation~/", StringComparison.OrdinalIgnoreCase)) continue;
                    Add(plan, destinations, file, "Packages/" + folder + "/" + rel, "required local package " + package.name);
                }
                manifest.dependencies[package.name] = "file:" + folder;
            }
            foreach (string value in manifest.dependencies.Values.Where(v => v.StartsWith("file:", StringComparison.Ordinal)))
            {
                string packageDir = value.Substring(5);
                if (!destinations.Contains("Packages/" + packageDir + "/package.json")) throw new InvalidOperationException("未解析的本地包引用，先让 Package Manager 完成解析：" + value);
            }
            plan.manifest = manifest.Render();
            plan.notes.Add("排除 Package：" + (omitted.Count == 0 ? "无（可在面板中选择）" : string.Join(", ", omitted)));
            plan.notes.Add("Packages 保留声明；本地包仅复制包本身并改为发布工程内相对路径。包锁不复制，由新工程重新解析；注册表/Git 包需要缓存或网络。");
        }

        // 切换到 WebGL 时，渲染管线可能仍有平台字段等待序列化。
        // BuildAssetBundles 会写回这些资产，必须在正式构建的最终快照之前按需保存。
        static bool SaveDirtyWebGLRenderInputs(ProjectCopyPlan copy)
        {
            bool saved = false;
            foreach (var file in copy.files)
            {
                string path = file.relative;
                if (file.rawFile || !path.StartsWith("Assets/", StringComparison.Ordinal) ||
                    !path.EndsWith(".asset", StringComparison.OrdinalIgnoreCase) ||
                    !AssetDatabase.IsMainAssetAtPathLoaded(path)) continue;

                var asset = AssetDatabase.LoadMainAssetAtPath(path);
                if (asset == null || !EditorUtility.IsDirty(asset) || !IsRenderConfiguration(asset)) continue;
                ABCopySnapshot.Validate(file, verifyContent: true);
                AssetDatabase.SaveAssetIfDirty(asset);
                if (asset != null && EditorUtility.IsDirty(asset))
                    throw new InvalidOperationException("WebGL 渲染配置仍未保存，请检查文件写入权限：" + path);
                UnityEngine.Debug.Log("[ABPublish] WebGL 构建前保存渲染配置：" + path);
                saved = true;
            }
            return saved;
        }

        static bool IsRenderConfiguration(UnityEngine.Object asset)
        {
            if (asset is UnityEngine.Rendering.RenderPipelineAsset ||
                asset is UnityEngine.Rendering.RenderPipelineGlobalSettings) return true;
            // URP 是可选包，打包程序集不直接依赖它。兼容派生的 Renderer Data。
            for (var type = asset.GetType(); type != null; type = type.BaseType)
                if (type.FullName == "UnityEngine.Rendering.Universal.ScriptableRendererData") return true;
            return false;
        }

        public static string BuildAndStage(ABBuildGraph graph, bool launchPlayerBuild, ABPublishArchivePlan archive = null)
        {
            var layout = ABOutputLayout.Resolve(graph);
            using (ABPublishRecovery.Acquire(layout.root))
            {
                ABPublishRecovery.RequireIdle(layout.root);
                // An invalid new configuration must not move a working old output.
                ProjectCopyPlan copy = Preview(graph);
                if (!copy.Valid) throw new ABPublishValidationException(copy);
                if (graph.target == BuildTarget.WebGL && SaveDirtyWebGLRenderInputs(copy))
                {
                    // 保存可能改变依赖关系。重新扫描全部输入，禁止只更新旧快照的大小或哈希。
                    copy = Preview(graph);
                    if (!copy.Valid) throw new ABPublishValidationException(copy);
                }
                ValidateCopyInputs(copy, graph.fileIoConcurrency);
                if (archive != null)
                {
                    if (archive.root != layout.root || archive.version != layout.version) throw new InvalidOperationException("归档确认与当前输出配置不一致，请重新确认。");
                    ABPublishRecovery.ArchiveLocked(archive);
                }
                RequireNewProject(layout.project); RequireNewProject(Path.Combine(layout.root, ".p")); layout.RequireFreshVersion();
                if (launchPlayerBuild) RequireNewPlayer(layout.root, graph.target);
                bool published = false;
                BuildPlan bundles = null;
                try
                {
                    bundles = ABGraphBuilder.Build(graph, false);
                    string project = StageCore(graph, copy, bundles);
                    ABGraphBuilder.PublishVersion(bundles); published = true;
                    if (launchPlayerBuild) Launch(project);
                    return project;
                }
                catch (Exception error)
                {
                    if (published) throw; // Complete Proj is reusable if starting Player failed.
                    string preserved;
                    try
                    {
                        if (bundles != null) File.WriteAllText(Path.Combine(bundles.buildDirectory, "PUBLISH_FAILED.txt"), error.ToString());
                        preserved = ABPublishRecovery.ArchiveLocked(ABPublishRecovery.Inspect(layout, false, false));
                    }
                    catch (Exception recovery) { throw new InvalidOperationException("发布失败：" + error.Message + "\n自动归档未完成：" + recovery.Message + "\n旧文件均保留，可使用归档入口重试。", error); }
                    string message = error.Message + "\n本次失败输出已保留到：" + (string.IsNullOrEmpty(preserved) ? "未产生输出" : preserved) + "\n修正问题后可直接重新发布，不需要手动删除 Proj / 同版本目录。";
                    if (error is OperationCanceledException) throw new OperationCanceledException(message, error);
                    throw new InvalidOperationException(message, error);
                }
            }
        }

        static void ValidateCopyInputs(ProjectCopyPlan copy, int workers, bool verifyContent = false)
        {
            copy.rawFiles?.ValidateInventory();
            ABFileWork.Run(copy.files, workers, "校验发布输入", (file, token) => ABCopySnapshot.Validate(file, verifyContent, token));
        }

        public static string Stage(ABBuildGraph graph, ProjectCopyPlan copy, BuildPlan bundles)
        {
            using (ABPublishRecovery.Acquire(ABOutputLayout.Resolve(graph).root)) return StageCore(graph, copy, bundles);
        }

        // 基于本轮已构建的 AB 产物直接生成干净隔离的 outPath/Proj（可选自动清理旧 Proj，保留 outPath/ab 与 .manifest 增量缓存）
        public static string StageFromBuiltBundles(ABBuildGraph graph, BuildPlan bundles, bool replaceExistingProj = true, ProjectCopyPlan precomputedCopy = null)
        {
            if (graph == null)
                graph = ABWeixinMiniGameSetup.FindExistingThreeStageGraph();
            var layout = ABOutputLayout.Resolve(graph);
            using (ABPublishRecovery.Acquire(layout.root))
            {
                ABPublishRecovery.RequireIdle(layout.root);
                ProjectCopyPlan copy = precomputedCopy ?? Preview(graph);
                if (!copy.Valid) throw new ABPublishValidationException(copy);
                ValidateCopyInputs(copy, graph.fileIoConcurrency);

                if (replaceExistingProj)
                {
                    string tempStaging = Path.Combine(layout.root, ".p");
                    ABOutputLayout.EnsureNoLinks(tempStaging);
                    if (Directory.Exists(tempStaging)) Directory.Delete(tempStaging, true);
                    ABOutputLayout.EnsureNoLinks(layout.project);
                    if (Directory.Exists(layout.project)) Directory.Delete(layout.project, true);
                }
                return StageCore(graph, copy, bundles);
            }
        }

        static string StageCore(ABBuildGraph graph, ProjectCopyPlan copy, BuildPlan bundles)
        {
            if (!copy.Valid || !bundles.Valid || !bundles.actualDependencies || string.IsNullOrEmpty(bundles.builtDirectory)) throw new InvalidOperationException("需要通过校验的复制计划和本轮真实 AB 构建。");
            var layout = ABOutputLayout.Resolve(graph);
            if (graph.deliveryMode != bundles.deliveryMode ||
                (graph.deliveryMode == ABDeliveryMode.WebGLThreeStage &&
                    (!TryWebGLCdnRoot(graph.webGLCdnRoot, out var currentWebRoot) || currentWebRoot != copy.webGLCdnRoot)))
                throw new InvalidOperationException("分发模式或 WebGL 资源地址与预检不符，请重新预检。");
            if (bundles.releaseVersion != layout.version || !string.Equals(bundles.outputRoot, layout.root, StringComparison.OrdinalIgnoreCase) ||
                !layout.OwnsBuildDirectory(bundles.buildDirectory) || !string.Equals(bundles.manifestDirectory, layout.work, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(bundles.builtDirectory, Path.Combine(bundles.buildDirectory, "Runtime", ABGraphBuilder.PlatformFolder(graph.target)), StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("AB 版本或输出目录与当前配置不符，请重新构建。");
            string run = bundles.buildDirectory, finalProject = layout.project;
            RequireNewProject(finalProject);
            // Build callbacks may reserialize settings without changing their bytes.
            // Check content after AB building; never adopt a genuinely changed input.
            ABCopySnapshot.WriteReport(run, copy);
            ABBuildTiming.Record(run, "Publish.Preview", copy.previewSeconds);
            using (new ABBuildTiming(run, "Publish.PostBuildSourceVerification"))
                ValidateCopyInputs(copy, graph.fileIoConcurrency, true);
            // Keep the temporary root shorter than Proj: deep Package paths must
            // not exceed the engine's Windows path limit just because of staging.
            // The output lease serializes this fixed name; leftovers are archived.
            string destination = Path.Combine(layout.root, ".p");
            ABOutputLayout.EnsureNoLinks(destination);
            RequireNewProject(destination);
            Directory.CreateDirectory(destination);
            try
            {
                using (new ABBuildTiming(run, "Publish.CopyAndVerify"))
                ABFileWork.Run(copy.files, graph.fileIoConcurrency, "复制并校验发布输入", (file, token) =>
                {
                    ABCopySnapshot.Validate(file);
                    string target = Path.GetFullPath(Path.Combine(destination, file.relative));
                    if (!Under(Slash(target), Slash(destination))) throw new InvalidOperationException("越界复制路径。");
                    Directory.CreateDirectory(Path.GetDirectoryName(target));
                    using (var source = new FileStream(file.source, FileMode.Open, FileAccess.Read, FileShare.Read))
                        File.Copy(file.source, target, false); // Native copy preserves timestamps and supports deep package paths in Mono.
                    ABCopySnapshot.Validate(file);
                    ABCopySnapshot.VerifyCopy(file, target, token);
                });
                if (copy.excludedWxReferences.Count != 0)
                    foreach (var file in copy.files.Where(f => !f.rawFile && f.relative.EndsWith(".asmdef", StringComparison.OrdinalIgnoreCase)))
                        StripWxReferences(Path.Combine(destination, file.relative), copy.excludedWxReferences);
                Directory.CreateDirectory(Path.Combine(destination, "Packages"));
                File.WriteAllText(Path.Combine(destination, "Packages/manifest.json"), copy.manifest, new UTF8Encoding(false));
                string platformDir = Path.Combine(destination, "Assets/StreamingAssets", ABGraphBuilder.PlatformFolder(graph.target));
                Directory.CreateDirectory(platformDir);
                using (new ABBuildTiming(run, "Publish.CopyBundles"))
                    ABFileWork.Run(Directory.GetFiles(bundles.builtDirectory), graph.fileIoConcurrency, "复制平台 AB", (file, token) => File.Copy(file, Path.Combine(platformDir, Path.GetFileName(file)), false));
                // Standalone entry has no ResourceManager or graph dependencies.
                string entry = AssetDatabase.FindAssets("ABPlayerBuildEntry t:MonoScript").Select(AssetDatabase.GUIDToAssetPath).FirstOrDefault(p => p.EndsWith("/ABPlayerBuildEntry.cs", StringComparison.Ordinal));
                if (entry == null) throw new InvalidOperationException("缺少独立工程出包入口 ABPlayerBuildEntry.cs。");
                if (!copy.files.Any(f => f.relative == entry))
                {
                    string entryTarget = Path.Combine(destination, "Assets/Editor/ABPlayerBuildEntry.cs");
                    Directory.CreateDirectory(Path.GetDirectoryName(entryTarget)); File.Copy(entry, entryTarget, false);
                }
                // Preserve AB-only component types during Player stripping. Keep the
                // real build manifests outside Assets so they are not runtime payload.
                string manifests = bundles.manifestDirectory;
                if (!File.Exists(Path.Combine(manifests, "Bundles.manifest"))) throw new InvalidOperationException("缺少本次 AB 总 Manifest，无法保证 AB-only 脚本类型不被裁剪。");
                string manifestDestination = Path.Combine(destination, "ABBuildManifests"); Directory.CreateDirectory(manifestDestination);
                foreach (string manifestFile in Directory.GetFiles(manifests, "*.manifest")) File.Copy(manifestFile, Path.Combine(manifestDestination, Path.GetFileName(manifestFile)), false);
                ABRawFileCopy.WriteManifest(destination, copy);
                // Every raw destination has just passed VerifyCopy above. Do not
                // immediately hash those same bytes a second time. The standalone
                // Player entry still verifies Proj AND the final Player in full.
                var job = new ABPlayerBuildJob
                {
                    scenes = copy.scenes,
                    webGLCdnRoot = copy.webGLCdnRoot,
                    playerName = graph.playerName,
                    development = graph.developmentPlayer,
                    target = graph.target,
                    assetBundleManifestPath = "ABBuildManifests/Bundles.manifest",
                    editorOnlyAssemblies = copy.editorOnlyAssemblies.ToArray(),
                    rawFileCount = copy.rawFileCount,
                    wxExportDst = ABPlayerBuildEntry.IsWeixinMiniGame(graph.target) ? ABWeixinMiniGameSetup.ResolveWxExportDestination() : ""
                };
                File.WriteAllText(Path.Combine(destination, "ABPlayerBuildJob.json"), JsonUtility.ToJson(job, true), new UTF8Encoding(false));
                File.WriteAllText(Path.Combine(destination, "buildVersion.cfg"), layout.version + ";" + layout.lastVersion, Encoding.ASCII);
                File.WriteAllText(Path.Combine(destination, "ABBuildReports.txt"), run, new UTF8Encoding(false));
                File.WriteAllLines(Path.Combine(run, "CopyPlan.tsv"), new[] { "path\tbytes\treason" }.Concat(copy.files.Select(f => f.relative + "\t" + f.bytes + "\t" + f.reason)));
                File.WriteAllLines(Path.Combine(run, "EditorCompilation.tsv"), new[] { "platform\tassembly\tchain" }.Concat(copy.editorCompilationReport));
                File.WriteAllLines(Path.Combine(run, "ShaderCompilation.tsv"), new[] { "source:line\tdirective\tinclude\tresolved" }.Concat(copy.shaderCompilationReport));
                File.WriteAllLines(Path.Combine(run, "ExcludedCode.txt"), copy.excludedAssemblySources);
                File.WriteAllLines(Path.Combine(run, "ExcludedAutomaticAssemblies.txt"), copy.excludedAutomaticAssemblies);
                if (copy.dependencies != null) File.WriteAllLines(Path.Combine(run, "PublishDependencies.tsv"), copy.dependencies.ReportLines(), new UTF8Encoding(true));
                ABCopySnapshot.WriteReport(run, copy);
                // Recheck even after a transient file-scanner lock: do not commit
                // stale sources merely because the directory eventually unlocked.
                using (new ABBuildTiming(run, "Publish.FinalGuardAndMove"))
                    ABPublishRecovery.Move(destination, finalProject, () => ValidateCopyInputs(copy, graph.fileIoConcurrency));
                File.WriteAllText(Path.Combine(run, "STAGED.txt"), "Source inputs: " + copy.files.Count + " files / " + copy.Bytes + " bytes\nPlus generated AB, package manifest and build entry.\n" + string.Join("\n", copy.notes));
                return finalProject;
            }
            catch (Exception ex) { ABCopySnapshot.WriteReport(run, copy); File.WriteAllText(Path.Combine(run, "STAGE_FAILED.txt"), ex.ToString()); throw; }
            finally { EditorUtility.ClearProgressBar(); }
        }

        public static Process Launch(string project)
        {
            NoLinks(project);
            if (!File.Exists(Path.Combine(project, "ABPlayerBuildJob.json"))) throw new InvalidOperationException("不是本工具生成的发布工程。");
            string run = Directory.GetParent(project).FullName;
            var job = JsonUtility.FromJson<ABPlayerBuildJob>(File.ReadAllText(Path.Combine(project, "ABPlayerBuildJob.json")));
            if (job == null || !ABPlayerBuildEntry.Supports(job.target)) throw new InvalidOperationException("发布工程的平台无效。");
            if (!ABPlayerBuildEntry.IsWeixinMiniGame(job.target))
                RequireNewPlayer(run, job.target);
            string target = ABPlayerBuildEntry.IsWeixinMiniGame(job.target)
                ? "WeixinMiniGame"
                : (job.target == BuildTarget.WebGL ? "WebGL" : "Win64");
            var start = new ProcessStartInfo(EditorApplication.applicationPath, "-batchmode -nographics -projectPath \"" + project + "\" -buildTarget " + target + " -executeMethod ResourceBuildGraph.ABPlayerBuildEntry.Run -logFile \"" + Path.Combine(run, "PlayerBuild.log") + "\"")
            { UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden };
            long started = DateTime.UtcNow.Ticks;
            var process = Process.Start(start);
            File.WriteAllText(Path.Combine(run, "PLAYER_STARTED.txt"), "PID=" + process.Id + "\nSTART_UTC_TICKS=" + started +
                "\nPROCESS_START_UTC_TICKS=" + process.StartTime.ToUniversalTime().Ticks + "\n" + start.Arguments);
            return process;
        }

        static IEnumerable<string> DirectPlayerDependencies(
            string path,
            ABShaderDependencies shaderDependencies,
            Dictionary<Type, HashSet<string>> editorOnlyFieldCache)
        {
            if (path.EndsWith(".asset", StringComparison.OrdinalIgnoreCase) &&
                TryCollectRuntimeScriptableObjectDependencies(path, editorOnlyFieldCache, out var runtimeDeps))
            {
                return runtimeDeps.Concat(shaderDependencies.Direct(path));
            }

            return AssetDatabase.GetDependencies(path, false)
                .Where(p => (p.StartsWith("Assets/", StringComparison.Ordinal) || p.StartsWith("Packages/", StringComparison.Ordinal)) && !AssetDatabase.IsValidFolder(p))
                .Concat(shaderDependencies.Direct(path));
        }

        // ScriptableObject 资产中若包含 #if UNITY_EDITOR 条件字段（如编辑器预览场景/模型/导出烘焙表），
        // AssetDatabase.GetDependencies 在 Editor 下仍会追踪这些字段引用的美术资源并拷入 outPath/Proj/Assets/Resources，
        // 导致 Player 构建把编辑器专用资源一并打进首包（如 webgl.data）。此处通用过滤 #if UNITY_EDITOR 字段，仅追踪运行时真实字段。
        static bool TryCollectRuntimeScriptableObjectDependencies(
            string path,
            Dictionary<Type, HashSet<string>> editorOnlyFieldCache,
            out List<string> dependencies)
        {
            dependencies = null;
            var soAsset = AssetDatabase.LoadMainAssetAtPath(path) as ScriptableObject;
            if (soAsset == null) return false;

            var type = soAsset.GetType();
            if (!editorOnlyFieldCache.TryGetValue(type, out var editorOnlyFields))
            {
                editorOnlyFields = DetectEditorOnlySerializedFields(soAsset);
                editorOnlyFieldCache[type] = editorOnlyFields;
            }
            if (editorOnlyFields == null || editorOnlyFields.Count == 0)
                return false;

            var result = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { path };

            var script = MonoScript.FromScriptableObject(soAsset);
            if (script != null)
            {
                string scriptPath = AssetDatabase.GetAssetPath(script);
                if (!string.IsNullOrEmpty(scriptPath) &&
                    (scriptPath.StartsWith("Assets/", StringComparison.Ordinal) || scriptPath.StartsWith("Packages/", StringComparison.Ordinal)) &&
                    !AssetDatabase.IsValidFolder(scriptPath) &&
                    seen.Add(scriptPath))
                {
                    result.Add(scriptPath);
                }
            }

            using (var serialized = new SerializedObject(soAsset))
            {
                var prop = serialized.GetIterator();
                bool enterChildren = true;
                while (prop.Next(enterChildren))
                {
                    if (prop.depth == 0 && editorOnlyFields.Contains(prop.name))
                    {
                        enterChildren = false;
                        continue;
                    }
                    enterChildren = true;

                    if (prop.propertyType == SerializedPropertyType.ObjectReference && prop.objectReferenceValue != null)
                    {
                        var obj = prop.objectReferenceValue;
                        if (obj is DefaultAsset || obj is SceneAsset)
                            continue;
                        string depPath = AssetDatabase.GetAssetPath(obj);
                        if (!string.IsNullOrEmpty(depPath) &&
                            (depPath.StartsWith("Assets/", StringComparison.Ordinal) || depPath.StartsWith("Packages/", StringComparison.Ordinal)) &&
                            !AssetDatabase.IsValidFolder(depPath) &&
                            seen.Add(depPath))
                        {
                            result.Add(depPath);
                        }
                    }
                }
            }

            dependencies = result;
            return true;
        }

        static HashSet<string> DetectEditorOnlySerializedFields(ScriptableObject soAsset)
        {
            var result = new HashSet<string>(StringComparer.Ordinal);
            var type = soAsset.GetType();
            var script = MonoScript.FromScriptableObject(soAsset);
            string source = script != null ? script.text : null;

            string editorOnlySource = "";
            string runtimeSource = "";
            bool hasEditorDirective = !string.IsNullOrEmpty(source) && source.IndexOf("UNITY_EDITOR", StringComparison.Ordinal) >= 0;
            if (hasEditorDirective)
                SplitUnityEditorPreprocessorRegions(source, out editorOnlySource, out runtimeSource);

            for (var t = type; t != null && t != typeof(ScriptableObject) && t != typeof(UnityEngine.Object); t = t.BaseType)
            {
                var fields = t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                foreach (var field in fields)
                {
                    if (field.IsNotSerialized) continue;
                    bool isUnitySerialized = field.IsPublic || Attribute.IsDefined(field, typeof(SerializeField));
                    if (!isUnitySerialized) continue;

                    string ns = field.FieldType.Namespace ?? "";
                    if (ns.StartsWith("UnityEditor", StringComparison.Ordinal))
                    {
                        result.Add(field.Name);
                        continue;
                    }

                    if (hasEditorDirective && t == type)
                    {
                        string pattern = @"\b" + Regex.Escape(field.Name) + @"\s*([;=,]|$)";
                        if (Regex.IsMatch(editorOnlySource, pattern, RegexOptions.Multiline) &&
                            !Regex.IsMatch(runtimeSource, pattern, RegexOptions.Multiline))
                        {
                            result.Add(field.Name);
                        }
                    }
                }
            }

            return result;
        }

        static void SplitUnityEditorPreprocessorRegions(string source, out string editorOnlyText, out string runtimeText)
        {
            var editorSb = new StringBuilder();
            var runtimeSb = new StringBuilder();
            // 每个栈帧: 1 = UNITY_EDITOR 仅编辑器分支, -1 = !UNITY_EDITOR 仅运行时分支, 0 = 普通条件
            var stack = new Stack<int>();
            int editorDepth = 0;

            using (var reader = new StringReader(source))
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    string trimmed = line.Trim();
                    if (trimmed.StartsWith("#if", StringComparison.Ordinal))
                    {
                        string expr = trimmed.Substring(3).Trim();
                        int tag = 0;
                        if (Regex.IsMatch(expr, @"^\(?UNITY_EDITOR\)?(\s*//.*)?$"))
                            tag = 1;
                        else if (Regex.IsMatch(expr, @"^!\s*\(?UNITY_EDITOR\)?(\s*//.*)?$"))
                            tag = -1;
                        stack.Push(tag);
                        if (tag == 1) editorDepth++;
                        continue;
                    }
                    if (trimmed.StartsWith("#elif", StringComparison.Ordinal))
                    {
                        if (stack.Count > 0)
                        {
                            int prev = stack.Pop();
                            if (prev == 1) editorDepth--;
                            string expr = trimmed.Substring(5).Trim();
                            int tag = Regex.IsMatch(expr, @"^\(?UNITY_EDITOR\)?(\s*//.*)?$") ? 1 : 0;
                            stack.Push(tag);
                            if (tag == 1) editorDepth++;
                        }
                        continue;
                    }
                    if (trimmed.StartsWith("#else", StringComparison.Ordinal))
                    {
                        if (stack.Count > 0)
                        {
                            int prev = stack.Pop();
                            if (prev == 1) editorDepth--;
                            int flipped = -prev;
                            stack.Push(flipped);
                            if (flipped == 1) editorDepth++;
                        }
                        continue;
                    }
                    if (trimmed.StartsWith("#endif", StringComparison.Ordinal))
                    {
                        if (stack.Count > 0)
                        {
                            int prev = stack.Pop();
                            if (prev == 1) editorDepth--;
                        }
                        continue;
                    }

                    if (editorDepth > 0) editorSb.AppendLine(line);
                    else runtimeSb.AppendLine(line);
                }
            }

            editorOnlyText = editorSb.ToString();
            runtimeText = runtimeSb.ToString();
        }

        static void RequireNewProject(string path)
        {
            ABOutputLayout.EnsureNoLinks(path);
            if (Directory.Exists(path) || File.Exists(path)) throw new InvalidOperationException(Path.GetFileName(path) + " 已存在，不自动覆盖。请使用发布面板的“归档旧输出并重新发布”；旧文件将完整保留。");
        }

        static void RequireNewPlayer(string root, BuildTarget target)
        {
            string path = Path.Combine(root, ABPlayerBuildEntry.OutputFolder(target));
            ABOutputLayout.EnsureNoLinks(path);
            if (Directory.Exists(path) || File.Exists(path)) throw new InvalidOperationException(Path.GetFileName(path) + " 已存在，可在面板归档旧输出并重新发布。");
        }
    }
}
