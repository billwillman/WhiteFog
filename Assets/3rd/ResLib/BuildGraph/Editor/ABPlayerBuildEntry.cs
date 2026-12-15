using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.Compilation;
using UnityEngine;

namespace ResourceBuildGraph
{
    [Serializable]
    public sealed class ABPlayerBuildJob
    {
        public string[] scenes;
        public string playerName;
        public bool development;
        public BuildTarget target;
        public string assetBundleManifestPath;
        public string[] editorOnlyAssemblies;
        public int rawFileCount;
        public string wxExportDst;
        public string webGLCdnRoot;
    }

    // Runs on Unity's build-time scene copy. Never save or dirty the source scene.
    // The isolated entry must still compile in projects that do not reference ResLib.
    internal sealed class ABWebGLSceneProcessor : UnityEditor.Build.IProcessSceneWithReport
    {
        internal static ABPlayerBuildJob ActiveJob;
        internal static bool Applied;
        public int callbackOrder => 0;

        public void OnProcessScene(UnityEngine.SceneManagement.Scene scene, BuildReport report)
        {
            var job = ActiveJob;
            if (job == null || report == null || report.summary.platform != BuildTarget.WebGL ||
                job.target != BuildTarget.WebGL || scene.path != job.scenes[0]) return;
            var proxyType = TypeCache.GetTypesDerivedFrom<MonoBehaviour>()
                .FirstOrDefault(type => type.FullName == "MiniGame_ResProxyMgr");
            if (proxyType != null)
                foreach (var root in scene.GetRootGameObjects())
                    foreach (var component in root.GetComponentsInChildren(proxyType, true))
                    {
                        var serialized = new SerializedObject(component);
                        var address = serialized.FindProperty("CDNRoot");
                        var mapper = serialized.FindProperty("UseCDNMapper");
                        if (address == null || mapper == null) continue;
                        address.stringValue = job.webGLCdnRoot;
                        mapper.boolValue = true;
                        serialized.ApplyModifiedPropertiesWithoutUndo();
                        Applied = true;
                    }
            if (!Applied) throw new UnityEditor.Build.BuildFailedException("WebGL 首场景缺少可配置的资源代理：" + scene.path);
            Debug.Log("[ABPublish] WebGL CDN applied to build scene " + scene.path + " -> " + job.webGLCdnRoot);
        }
    }

    // Kept standalone so a generated Proj needs no graph editor/legacy build tool.
    public static class ABPlayerBuildEntry
    {
        internal const string RawManifestName = "ABRawFiles.tsv";

        internal static bool IsWeixinMiniGame(BuildTarget target)
        {
            if (Enum.TryParse("WeixinMiniGame", false, out BuildTarget wxTarget) && target == wxTarget)
                return true;
            string name = target.ToString();
            return string.Equals(name, "WeixinMiniGame", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(name, "MiniGame", StringComparison.OrdinalIgnoreCase);
        }

        internal static bool Supports(BuildTarget target) =>
            target == BuildTarget.StandaloneWindows64 || target == BuildTarget.WebGL || IsWeixinMiniGame(target);

        internal static string OutputFolder(BuildTarget target)
        {
            if (IsWeixinMiniGame(target)) return "WeixinMiniGame_Build";
            switch (target)
            {
                case BuildTarget.WebGL: return "WebGL_Build";
                case BuildTarget.StandaloneWindows64: return "Win_Build";
                default: throw new InvalidOperationException("不支持的 Player 平台：" + target);
            }
        }

        internal static bool HasPlayerArtifacts(string root, BuildTarget target, string wxExportDst = null)
        {
            if (IsWeixinMiniGame(target))
            {
                string dst = !string.IsNullOrWhiteSpace(wxExportDst) ? wxExportDst : Path.Combine(root, OutputFolder(target));
                string mgDir = Path.Combine(dst, "minigame");
                return Directory.Exists(mgDir) &&
                       File.Exists(Path.Combine(mgDir, "game.js")) &&
                       Directory.Exists(Path.Combine(mgDir, "wasmcode"));
            }
            string player = Path.Combine(root, OutputFolder(target));
            if (!Directory.Exists(player)) return false;
            if (target == BuildTarget.StandaloneWindows64)
                return Directory.GetFiles(player, "*.exe").Any(exe =>
                    Directory.Exists(Path.Combine(player, Path.GetFileNameWithoutExtension(exe) + "_Data")));
            string build = Path.Combine(player, "Build");
            if (!File.Exists(Path.Combine(player, "index.html")) || !Directory.Exists(build)) return false;
            var names = Directory.GetFiles(build).Where(path => new FileInfo(path).Length > 0).Select(Path.GetFileName).ToArray();
            // Unity can append .br, .gz or .unityweb to the data, framework and wasm files.
            return new[] { ".loader.js", ".framework.js", ".data", ".wasm" }.All(ext =>
                names.Any(name => new[] { "", ".br", ".gz", ".unityweb" }.Any(compression =>
                    name.EndsWith(ext + compression, StringComparison.OrdinalIgnoreCase))));
        }
        // Standalone: the generated Proj need not contain graph/editor helpers.
        internal static void ValidateRawFiles(string manifest, string root, int expectedCount)
        {
            if (expectedCount < 0) throw new InvalidOperationException("无效原始文件数量。");
            if (expectedCount == 0) return; // Old jobs without raw rules remain compatible.
            if (!File.Exists(manifest)) throw new InvalidOperationException("缺少原始文件发布清单：" + manifest);
            string prefix = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            var rows = File.ReadAllLines(manifest);
            if (rows.Length != expectedCount + 1 || rows[0] != "ABRAW1") throw new InvalidOperationException("原始文件清单版本 / 数量不符。");
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string row in rows.Skip(1))
            {
                var fields = row.Split('\t');
                if (fields.Length != 3 || fields[0].Contains('\\') || Path.IsPathRooted(fields[0]) || fields[0].Contains(':') ||
                    fields[0].Split('/').Any(p => p.Length == 0 || p == "." || p == ".." || p.Trim() != p || p.EndsWith(".", StringComparison.Ordinal)) ||
                    !seen.Add(fields[0]) || !long.TryParse(fields[1], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out long bytes) ||
                    !System.Text.RegularExpressions.Regex.IsMatch(fields[2], "^[0-9a-f]{64}$"))
                    throw new InvalidOperationException("无效原始文件清单行：" + row);
                string path = Path.GetFullPath(Path.Combine(prefix, fields[0]));
                if (!path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("原始文件清单越界。");
                var info = new FileInfo(path);
                if (!info.Exists || info.Length != bytes) throw new InvalidOperationException("原始文件缺失 / 长度不符：" + path);
                if ((info.Attributes & FileAttributes.ReparsePoint) != 0) throw new InvalidOperationException("原始文件不能为链接：" + path);
                for (var dir = info.Directory; dir != null; dir = dir.Parent)
                    if ((dir.Attributes & FileAttributes.ReparsePoint) != 0) throw new InvalidOperationException("原始文件目录不能为链接：" + path);
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, FileOptions.SequentialScan))
                using (var sha = System.Security.Cryptography.SHA256.Create())
                    if (BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant() != fields[2])
                        throw new InvalidOperationException("原始文件 SHA-256 不符：" + path);
            }
        }
        internal static bool IsCleanBuild(BuildResult result, long errorCount) => result == BuildResult.Succeeded && errorCount == 0;

        static string PhysicalPath(string path) => Path.GetFullPath(path.StartsWith("Packages/", StringComparison.Ordinal)
            ? FileUtil.GetPhysicalPath(path) : path);

        // A package can supply different Editor and Player plugins with the same DLL name.
        // The build report may identify the importer source, or a copy inside the Player.
        internal static bool MatchesPlayerPlugin(string reported, IEnumerable<string> variants, string player)
        {
            string path = PhysicalPath(reported);
            var comparison = Application.platform == RuntimePlatform.WindowsEditor ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            bool outputCopy = path.StartsWith(Path.GetFullPath(player) + Path.DirectorySeparatorChar, comparison);
            foreach (string variant in variants)
            {
                if (string.Equals(path, variant, comparison)) return true;
                if (!outputCopy || !File.Exists(path) || !File.Exists(variant) || new FileInfo(path).Length != new FileInfo(variant).Length) continue;
                using (var sha = System.Security.Cryptography.SHA256.Create())
                using (var copy = File.OpenRead(path))
                using (var original = File.OpenRead(variant))
                    if (sha.ComputeHash(copy).SequenceEqual(sha.ComputeHash(original))) return true;
            }
            return false;
        }

        // The WebGL linker reads the text after "Name:" literally, including YAML quotes
        // and escape sequences. Give only the Player a single-line name verified against
        // the actual sidecar. Never rewrite the original or the incremental manifests.
        static string WebGLPlayerManifest(string path)
        {
            if (string.IsNullOrEmpty(path)) return path;
            string directory = Path.GetDirectoryName(path);
            string[] lines = File.ReadAllLines(path);
            var output = new List<string>(lines.Length);
            int converted = 0;
            for (int i = 0; i < lines.Length; ++i)
            {
                string line = lines[i];
                string field = line.TrimStart();
                if (!field.StartsWith("Name: ", StringComparison.Ordinal)) { output.Add(line); continue; }
                int indent = line.Length - field.Length;
                string token = field.Substring(6).Trim();
                while (i + 1 < lines.Length && lines[i+1].Length - lines[i+1].TrimStart().Length > indent)
                    token += " " + lines[++i].Trim();
                string name = token;
                if (token.Length >= 2 && token[0] == '"' && token[token.Length - 1] == '"')
                    name = System.Text.RegularExpressions.Regex.Unescape(token.Substring(1, token.Length - 2));
                else if (token.Length >= 2 && token[0] == '\'' && token[token.Length - 1] == '\'')
                    name = token.Substring(1, token.Length - 2).Replace("''", "'");
                if (string.IsNullOrEmpty(name) || name != Path.GetFileName(name) || name.Any(char.IsControl) ||
                    !File.Exists(Path.Combine(directory, name + ".manifest")))
                    throw new InvalidDataException("WebGL 缺少对应的 AB 构建清单：" + token);
                string resolved = line.Substring(0, indent + 6) + name;
                if (resolved != line) converted++;
                output.Add(resolved);
            }
            if (converted == 0) return path;
            string normalized = Path.Combine(directory, "WebGLPlayer.manifest");
            // The linker includes a Windows CR in the filename if this list uses CRLF.
            File.WriteAllText(normalized, string.Join("\n", output) + "\n", new System.Text.UTF8Encoding(false));
            Debug.Log("[ABPublish] Resolved " + converted + " encoded AB names for WebGL Player.");
            return normalized;
        }

        public static void Run()
        {
            string project = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            string jobFile = Path.Combine(project, "ABPlayerBuildJob.json");
            if (Path.GetFileName(project) != "Proj" || !File.Exists(jobFile)) throw new InvalidOperationException("仅允许在本工具生成的 Proj 中执行。");
            string run = Directory.GetParent(project).FullName;
            try
            {
                Debug.Log("[ABPublish] Preparing: validating build inputs");
                var job = JsonUtility.FromJson<ABPlayerBuildJob>(File.ReadAllText(jobFile));
                if (job == null || !Supports(job.target) || job.scenes == null || job.scenes.Length == 0) throw new InvalidOperationException("无效平台或入口场景。");
                if (job.target != EditorUserBuildSettings.activeBuildTarget) throw new InvalidOperationException("发布工程当前平台与构建任务不一致。");
                if (string.IsNullOrEmpty(job.playerName) || !System.Text.RegularExpressions.Regex.IsMatch(job.playerName, @"^[A-Za-z0-9_-]+$")) throw new InvalidOperationException("无效程序名。");
                foreach (var scene in job.scenes)
                    if (!scene.StartsWith("Assets/", StringComparison.Ordinal) || scene.Contains("..") || !File.Exists(scene)) throw new InvalidOperationException("入口场景缺失：" + scene);
                if (!string.IsNullOrEmpty(job.assetBundleManifestPath) && (job.assetBundleManifestPath != "ABBuildManifests/Bundles.manifest" || !File.Exists(job.assetBundleManifestPath)))
                    throw new InvalidOperationException("AB 类型保留 Manifest 缺失或路径无效。");
                string rawManifest = Path.Combine(project, RawManifestName);
                ValidateRawFiles(rawManifest, Path.Combine(project, "Assets/StreamingAssets"), job.rawFileCount);
                var editorOnly = new HashSet<string>(job.editorOnlyAssemblies ?? new string[0], StringComparer.OrdinalIgnoreCase);
                // Include package / build-entry Editor assemblies as well, not just
                // those recorded by the source project's dependency collector.
                var editorScripts = new HashSet<string>(CompilationPipeline.GetAssemblies(AssembliesType.Editor)
                    .Where(a => (a.flags & AssemblyFlags.EditorAssembly) != 0).Select(a => a.name), StringComparer.OrdinalIgnoreCase);
                editorOnly.UnionWith(editorScripts);
                var playerAssemblies = CompilationPipeline.GetAssemblies(AssembliesType.PlayerWithoutTestAssemblies).Select(a => a.name).ToArray();
                var leaked = playerAssemblies.Where(editorOnly.Contains).ToArray();
                if (leaked.Length > 0) throw new InvalidOperationException("Editor-only 程序集错误进入 Player 编译集合：" + string.Join(", ", leaked));
                if (IsWeixinMiniGame(job.target))
                {
                    RunWeixinMiniGameExport(run, job);
                    return;
                }
                bool web = job.target == BuildTarget.WebGL;
                string player = Path.Combine(run, OutputFolder(job.target));
                if (Directory.Exists(player) || File.Exists(player)) throw new InvalidOperationException("拒绝覆盖已有输出：" + player);
                Directory.CreateDirectory(player);
                Debug.Log("[ABPublish] Building: " + job.target + " Player");
                // Static hosts can serve compressed files without Content-Encoding. Only change this isolated browser Player.
                if (web && PlayerSettings.WebGL.compressionFormat != WebGLCompressionFormat.Disabled)
                    PlayerSettings.WebGL.decompressionFallback = true;
                bool configureCdn = web && !string.IsNullOrEmpty(job.webGLCdnRoot);
                ABWebGLSceneProcessor.ActiveJob = configureCdn ? job : null;
                ABWebGLSceneProcessor.Applied = false;
                BuildReport report;
                try
                {
                    report = BuildPipeline.BuildPlayer(new BuildPlayerOptions { scenes = job.scenes, target = job.target, subtarget = web ? 0 : (int)StandaloneBuildSubtarget.Player,
                        locationPathName = web ? player : Path.Combine(player, job.playerName + ".exe"), options = job.development ? BuildOptions.Development : BuildOptions.None,
                        assetBundleManifestPath = configureCdn ? WebGLPlayerManifest(job.assetBundleManifestPath) : job.assetBundleManifestPath });
                }
                finally { ABWebGLSceneProcessor.ActiveJob = null; }
                if (configureCdn && report.summary.result == BuildResult.Succeeded && !ABWebGLSceneProcessor.Applied)
                    throw new InvalidOperationException("WebGL 构建未应用独立 CDN 地址，请检查首场景与构建日志。");
                Debug.Log("[ABPublish] Validating: checking artifacts and build report");
                string summary = report.summary.result + "\nbytes=" + report.summary.totalSize + "\nseconds=" + report.summary.totalTime.TotalSeconds + "\nerrors=" + report.summary.totalErrors + "\nwarnings=" + report.summary.totalWarnings;
                // A partial report can list DLL inputs even when linking failed.
                // Surface the build errors before checking a successful Player's files.
                if (!IsCleanBuild(report.summary.result, report.summary.totalErrors))
                {
                    var errors = report.steps.SelectMany(step => step.messages)
                        .Where(m => m.type == LogType.Error || m.type == LogType.Exception || m.type == LogType.Assert)
                        .Select(m => m.content).Distinct().Take(5);
                    throw new InvalidOperationException("Player 构建未通过，请查看 PlayerBuild.log。\n" + summary + "\n" + string.Join("\n", errors));
                }
                var shipped = report.GetFiles().Select(f => f.path).Where(p => p.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)).ToArray();
                var variants = PluginImporter.GetImporters(job.target)
                    .Where(p => !p.isNativePlugin && editorOnly.Contains(Path.GetFileNameWithoutExtension(p.assetPath)))
                    .ToLookup(p => Path.GetFileNameWithoutExtension(p.assetPath), p => PhysicalPath(p.assetPath), StringComparer.OrdinalIgnoreCase);
                leaked = shipped.Where(p =>
                {
                    string name = Path.GetFileNameWithoutExtension(p);
                    return editorOnly.Contains(name) && (editorScripts.Contains(name) || !MatchesPlayerPlugin(p, variants[name], player));
                }).ToArray();
                if (leaked.Length > 0) throw new InvalidOperationException("最终 Player 包中发现 Editor-only 程序集：" + string.Join(", ", leaked));
                File.WriteAllLines(Path.Combine(run, "PlayerAssemblyAudit.tsv"), new[] { "kind\tassembly_or_file" }
                    .Concat(editorOnly.OrderBy(n => n, StringComparer.Ordinal).Select(n =>
                        (variants.Contains(n) && !editorScripts.Contains(n) ? "Editor and Player variants\t" : "Editor-only (excluded)\t") + n))
                    .Concat(playerAssemblies.Select(n => "Player compile\t" + n)).Concat(shipped.Select(p => "Build report DLL\t" + p)));
                bool clean = HasPlayerArtifacts(run, job.target);
                if (clean)
                {
                    string dataRoot = web ? player : Path.Combine(player, job.playerName + "_Data");
                    ValidateRawFiles(rawManifest, Path.Combine(dataRoot, "StreamingAssets"), job.rawFileCount);
                    File.WriteAllText(Path.Combine(run, "RawFilesAudit.txt"), "PASS\nfiles=" + job.rawFileCount + "\nchecks=Proj + Player length/SHA-256");
                }
                summary += "\ntarget=" + job.target + "\nvalidation=" + (clean ? "PASS" : "FAILED (build report or missing artifacts)");
                File.WriteAllText(Path.Combine(run, clean ? "PLAYER_SUCCESS.txt" : "PLAYER_FAILED.txt"), summary);
                EditorApplication.Exit(clean ? 0 : 1);
            }
            catch (Exception ex) { File.WriteAllText(Path.Combine(run, "PLAYER_FAILED.txt"), ex.ToString()); Debug.LogException(ex); EditorApplication.Exit(1); }
        }

        static void RunWeixinMiniGameExport(string run, ABPlayerBuildJob job)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            EditorBuildSettings.scenes = job.scenes.Select(s => new EditorBuildSettingsScene(s, true)).ToArray();

            string wxDst = !string.IsNullOrWhiteSpace(job.wxExportDst)
                ? Path.GetFullPath(job.wxExportDst)
                : Path.Combine(run, OutputFolder(job.target));
            Directory.CreateDirectory(wxDst);

            var assemblies = AppDomain.CurrentDomain.GetAssemblies();
            var utilType = assemblies.Select(a => a.GetType("WeChatWASM.UnityUtil", false)).FirstOrDefault(t => t != null);
            var convertCoreType = assemblies.Select(a => a.GetType("WeChatWASM.WXConvertCore", false)).FirstOrDefault(t => t != null);
            if (convertCoreType == null)
                throw new InvalidOperationException("隔离发布工程 Proj 中未找到 WeChatWASM.WXConvertCore，请确认微信小游戏 SDK 包未被排除。");

            UnityEngine.Object wxConf = null;
            if (utilType != null)
            {
                var getConf = utilType.GetMethod("GetEditorConf", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
                if (getConf != null)
                    wxConf = getConf.Invoke(null, null) as UnityEngine.Object;
            }
            if (wxConf == null)
            {
                string confPath = AssetDatabase.FindAssets("MiniGameConfig")
                    .Select(AssetDatabase.GUIDToAssetPath)
                    .FirstOrDefault(p => p.EndsWith("MiniGameConfig.asset", StringComparison.OrdinalIgnoreCase));
                if (!string.IsNullOrEmpty(confPath))
                    wxConf = AssetDatabase.LoadMainAssetAtPath(confPath);
            }
            if (wxConf != null)
            {
                var so = new SerializedObject(wxConf);
                so.Update();
                var projConf = so.FindProperty("ProjectConf");
                if (projConf != null)
                {
                    var dstProp = projConf.FindPropertyRelative("DST");
                    var relDstProp = projConf.FindPropertyRelative("relativeDST");
                    if (dstProp != null) dstProp.stringValue = wxDst;
                    if (relDstProp != null) relDstProp.stringValue = wxDst;
                }
                var compOpts = so.FindProperty("CompileOptions");
                if (compOpts != null)
                {
#if TUANJIE_1_9_OR_NEWER
                    // 隔离工程启动后，编辑器即使已切到 MiniGame，Player 的子平台仍可能是 Unknown。
                    // 在 SDK 构建 Metal 前明确指定微信，避免构建工具收到无效的子平台。
                    if (compOpts.FindPropertyRelative("enableiOSMetal")?.boolValue == true &&
                        PlayerSettings.MiniGame.GetActiveSubplatform() != MiniGameBuildSubtarget.WeChat)
                    {
                        PlayerSettings.MiniGame.SetActiveSubplatform(MiniGameBuildSubtarget.WeChat, true);
                        if (PlayerSettings.MiniGame.GetActiveSubplatform() != MiniGameBuildSubtarget.WeChat)
                            throw new InvalidOperationException("iOS Metal 出包无法激活微信小游戏子平台，请检查团结小游戏模块和微信 SDK。");
                        Debug.Log("[ABPublish] 已为 iOS Metal 构建激活微信小游戏子平台。");
                    }
#endif
                    if (PlayerSettings.colorSpace == ColorSpace.Linear)
                    {
                        var webgl2Prop = compOpts.FindPropertyRelative("Webgl2");
                        if (webgl2Prop != null) webgl2Prop.boolValue = true;
                    }
                    var delStreamProp = compOpts.FindPropertyRelative("DeleteStreamingAssets");
                    if (delStreamProp != null) delStreamProp.boolValue = true;
                }
                so.ApplyModifiedProperties();
                EditorUtility.SetDirty(wxConf);
                AssetDatabase.SaveAssets();
            }

            var doExport = convertCoreType.GetMethod("DoExport", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
            if (doExport == null)
                throw new InvalidOperationException("WXConvertCore.DoExport 接口不可用。");

            Debug.Log("[ABPublish] Building: WeixinMiniGame (WXConvertCore.DoExport -> " + wxDst + ")");
            object result = doExport.Invoke(null, new object[] { true });
            string resText = result != null ? result.ToString() : "NULL";
            if (!string.Equals(resText, "SUCCEED", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Proj 隔离导出微信小游戏失败，WXConvertCore.DoExport 返回：" + resText);

            Debug.Log("[ABPublish] Validating: checking WeixinMiniGame artifacts");
            bool clean = HasPlayerArtifacts(run, job.target, wxDst);
            long dataBytes = 0;
            string webglDir = Path.Combine(wxDst, "webgl");
            if (Directory.Exists(webglDir))
            {
                foreach (string f in Directory.GetFiles(webglDir, "*.webgl.data.unityweb.bin.*", SearchOption.TopDirectoryOnly))
                    dataBytes += new FileInfo(f).Length;
            }

            sw.Stop();
            string summary =
                (clean ? "Succeeded" : "Failed") +
                "\nbytes=" + dataBytes +
                "\nseconds=" + sw.Elapsed.TotalSeconds.ToString("F2", System.Globalization.CultureInfo.InvariantCulture) +
                "\nerrors=0" +
                "\ntarget=" + job.target +
                "\nwxExportDst=" + wxDst +
                "\nvalidation=" + (clean ? "PASS" : "FAILED (missing minigame/game.js or wasmcode)");
            File.WriteAllText(Path.Combine(run, clean ? "PLAYER_SUCCESS.txt" : "PLAYER_FAILED.txt"), summary);
            EditorApplication.Exit(clean ? 0 : 1);
        }
    }
}
