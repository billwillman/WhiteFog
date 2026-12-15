using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace ResourceBuildGraph
{
    public sealed class ABWeixinSetupReport
    {
        public ABBuildGraph graph;
        public UnityEngine.Object wxConfigAsset;
        public bool wxSdkDetected;
        public string minigameProjectDir = "";
        public string mergedCdnDir = "";
        public int syncedPreloadCount;
        public readonly List<string> appliedActions = new List<string>();
        public readonly List<string> warnings = new List<string>();
    }

    // 微信小游戏三段式打包 + 微信转换插件 (WXConvertCore) + 微信开发者工具 (WeChat DevTools CLI & 本地联调 CDN) 一键化集成工具
    public static class ABWeixinMiniGameSetup
    {
        public const string DefaultGraphAssetPath = "Assets/3rd/ResLib/BuildGraph/Editor/ABBuildGraph_WeixinMiniGame.asset";
        public const int DefaultLocalCdnPort = 8188;
        public const string DefaultLocalCdnUrl = "http://127.0.0.1:8188";
        const string PrefDevToolsCliPath = "ABGraph.Weixin.DevToolsCliPath";
        const string PrefLocalCdnPort = "ABGraph.Weixin.LocalCdnPort";
        const string PrefProdCdnUrl = "ABGraph.Weixin.ProdCdnUrl";
        const string PrefIsProdMode = "ABGraph.Weixin.IsProdMode";

        static LocalDebugCdnServer activeDebugServer;

        public static bool IsLocalCdnRunning => activeDebugServer != null && activeDebugServer.IsRunning;
        public static string LocalCdnUrl => activeDebugServer != null && activeDebugServer.IsRunning ? activeDebugServer.BaseUrl : "";
        public static string LocalCdnRootDir => activeDebugServer != null && activeDebugServer.IsRunning ? activeDebugServer.RootDirectory : "";

        public sealed class Options
        {
            public ABBuildGraph targetGraph;
            public bool createOrLoadDefaultGraph = true;
            public string cdnRootUrl = "";
            public string appId = "";
            public string exportDestination = "";
            public float onDemandWarnMB = 2f;
            public float onDemandErrorMB = 5f;
            public bool blockBuildOnOversizeOnDemand = false;
            public int maxStorageMB = 200;
            public bool syncFirstPackageToWxPreload = true;
            public bool switchActiveBuildTarget = false;
        }

        sealed class LocalDebugCdnServer : IDisposable
        {
            readonly HttpListener listener = new HttpListener();
            readonly Thread thread;
            readonly Dictionary<string, (long ticks, byte[] data)> gzipCache = new Dictionary<string, (long, byte[])>(StringComparer.OrdinalIgnoreCase);
            volatile bool running = true;
            public readonly string RootDirectory;
            public readonly string BaseUrl;

            public bool IsRunning => running && listener != null && listener.IsListening;

            public LocalDebugCdnServer(string directory, int port)
            {
                RootDirectory = Path.GetFullPath(directory);
                Directory.CreateDirectory(RootDirectory);
                BaseUrl = "http://127.0.0.1:" + port;
                listener.Prefixes.Add(BaseUrl + "/");
                listener.Start();
                thread = new Thread(ServeLoop) { IsBackground = true, Name = "ABWeixinLocalDebugCDN" };
                thread.Start();
            }

            void ServeLoop()
            {
                while (running && listener.IsListening)
                {
                    HttpListenerContext ctx;
                    try { ctx = listener.GetContext(); }
                    catch { break; }
                    try
                    {
                        ctx.Response.Headers["Access-Control-Allow-Origin"] = "*";
                        ctx.Response.Headers["Access-Control-Allow-Methods"] = "GET, HEAD, OPTIONS";
                        ctx.Response.Headers["Access-Control-Expose-Headers"] = "Content-Length, Content-Range, Accept-Ranges";
                        ctx.Response.Headers["Accept-Ranges"] = "bytes";
                        ctx.Response.Headers["Cache-Control"] = "no-cache";
                        if (string.Equals(ctx.Request.HttpMethod, "OPTIONS", StringComparison.OrdinalIgnoreCase))
                        {
                            ctx.Response.StatusCode = 200;
                            ctx.Response.Close();
                            continue;
                        }
                        string rel = Uri.UnescapeDataString(ctx.Request.Url.AbsolutePath.TrimStart('/'));
                        string full = Path.GetFullPath(Path.Combine(RootDirectory, rel.Replace('/', Path.DirectorySeparatorChar)));
                        if (!full.StartsWith(RootDirectory, StringComparison.OrdinalIgnoreCase) || !File.Exists(full))
                        {
                            ctx.Response.StatusCode = 404;
                            ctx.Response.Close();
                            continue;
                        }
                        if (full.EndsWith(".br", StringComparison.OrdinalIgnoreCase))
                            ctx.Response.ContentType = "application/octet-stream";
                        else if (full.EndsWith(".txt", StringComparison.OrdinalIgnoreCase))
                            ctx.Response.ContentType = "text/plain; charset=utf-8";
                        else if (full.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                            ctx.Response.ContentType = "application/json; charset=utf-8";
                        else if (full.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
                            ctx.Response.ContentType = "application/xml; charset=utf-8";
                        else
                            ctx.Response.ContentType = "application/octet-stream";

                        string rangeHeader = ctx.Request.Headers["Range"];
                        string acceptEncoding = ctx.Request.Headers["Accept-Encoding"] ?? "";
                        bool canGzip =
                            string.IsNullOrEmpty(rangeHeader) &&
                            acceptEncoding.IndexOf("gzip", StringComparison.OrdinalIgnoreCase) >= 0 &&
                            (full.EndsWith(".txt", StringComparison.OrdinalIgnoreCase) ||
                             full.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ||
                             full.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) ||
                             full.EndsWith(".js", StringComparison.OrdinalIgnoreCase));

                        byte[] payload;
                        if (canGzip)
                        {
                            payload = GetOrBuildGzippedBytes(full);
                            ctx.Response.Headers["Content-Encoding"] = "gzip";
                            ctx.Response.Headers["Vary"] = "Accept-Encoding";
                        }
                        else
                        {
                            payload = File.ReadAllBytes(full);
                        }

                        if (string.Equals(ctx.Request.HttpMethod, "HEAD", StringComparison.OrdinalIgnoreCase))
                        {
                            ctx.Response.StatusCode = 200;
                            ctx.Response.ContentLength64 = payload.Length;
                            ctx.Response.Close();
                            continue;
                        }

                        if (!string.IsNullOrEmpty(rangeHeader) && TryParseByteRange(rangeHeader, payload.Length, out int start, out int end))
                        {
                            int sliceLen = end - start + 1;
                            ctx.Response.StatusCode = 206;
                            ctx.Response.Headers["Content-Range"] = string.Format("bytes {0}-{1}/{2}", start, end, payload.Length);
                            ctx.Response.ContentLength64 = sliceLen;
                            ctx.Response.OutputStream.Write(payload, start, sliceLen);
                            ctx.Response.OutputStream.Close();
                            continue;
                        }

                        ctx.Response.StatusCode = 200;
                        ctx.Response.ContentLength64 = payload.Length;
                        ctx.Response.OutputStream.Write(payload, 0, payload.Length);
                        ctx.Response.OutputStream.Close();
                    }
                    catch
                    {
                        try { ctx.Response.StatusCode = 500; ctx.Response.Close(); } catch { }
                    }
                }
            }

            static bool TryParseByteRange(string header, int totalLength, out int start, out int end)
            {
                start = 0;
                end = totalLength - 1;
                if (totalLength <= 0 || string.IsNullOrEmpty(header)) return false;
                var m = Regex.Match(header, @"bytes\s*=\s*(\d*)-(\d*)", RegexOptions.IgnoreCase);
                if (!m.Success) return false;
                string sStr = m.Groups[1].Value;
                string eStr = m.Groups[2].Value;
                if (string.IsNullOrEmpty(sStr) && string.IsNullOrEmpty(eStr)) return false;
                if (string.IsNullOrEmpty(sStr))
                {
                    if (!int.TryParse(eStr, out int suffix) || suffix <= 0) return false;
                    start = Mathf.Max(0, totalLength - suffix);
                    end = totalLength - 1;
                }
                else
                {
                    if (!int.TryParse(sStr, out start) || start < 0 || start >= totalLength) return false;
                    if (!string.IsNullOrEmpty(eStr))
                    {
                        if (!int.TryParse(eStr, out end)) return false;
                        end = Mathf.Min(totalLength - 1, end);
                    }
                }
                return start <= end;
            }

            byte[] GetOrBuildGzippedBytes(string fullPath)
            {
                long ticks = File.GetLastWriteTimeUtc(fullPath).Ticks;
                if (gzipCache.TryGetValue(fullPath, out var cached) && cached.ticks == ticks)
                    return cached.data;

                byte[] raw = File.ReadAllBytes(fullPath);
                byte[] compressed;
                using (var ms = new MemoryStream())
                {
                    using (var gz = new GZipStream(ms, System.IO.Compression.CompressionLevel.Fastest, true))
                        gz.Write(raw, 0, raw.Length);
                    compressed = ms.ToArray();
                }

                if (gzipCache.Count >= 8)
                    gzipCache.Clear();
                gzipCache[fullPath] = (ticks, compressed);
                return compressed;
            }

            public void Dispose()
            {
                running = false;
                gzipCache.Clear();
                try { listener.Stop(); listener.Close(); } catch { }
            }
        }

        static ABWeixinMiniGameSetup()
        {
            AssemblyReloadEvents.beforeAssemblyReload += StopLocalDebugCdn;
            EditorApplication.quitting += StopLocalDebugCdn;
        }

        public static string StartLocalDebugCdn(string directory, int port = DefaultLocalCdnPort, bool savePreference = true)
        {
            StopLocalDebugCdn();
            if (string.IsNullOrWhiteSpace(directory))
                throw new InvalidOperationException("请先指定有效的 CDN 输出目录。");
            int safePort = Mathf.Clamp(port, 1024, 65535);
            if (savePreference && !Application.isBatchMode)
                EditorPrefs.SetInt(PrefLocalCdnPort, safePort);
            activeDebugServer = new LocalDebugCdnServer(directory, safePort);
            UnityEngine.Debug.Log("[微信小游戏本地联调 CDN] 已启动：" + activeDebugServer.BaseUrl + " -> " + activeDebugServer.RootDirectory);
            return activeDebugServer.BaseUrl;
        }

        public static void StopLocalDebugCdn()
        {
            if (activeDebugServer != null)
            {
                activeDebugServer.Dispose();
                activeDebugServer = null;
            }
        }

        public static int GetSavedLocalCdnPort()
        {
            int saved = EditorPrefs.GetInt(PrefLocalCdnPort, DefaultLocalCdnPort);
            // 自动修复历史单元测试写入的 Windows 随机动态端口（49152~65535），统一回到固定默认端口 8188
            if (saved < 1024 || saved >= 49152)
            {
                EditorPrefs.SetInt(PrefLocalCdnPort, DefaultLocalCdnPort);
                return DefaultLocalCdnPort;
            }
            return saved;
        }

        public static string DetectWeChatDevToolsCli()
        {
            string saved = EditorPrefs.GetString(PrefDevToolsCliPath, "");
            if (!string.IsNullOrEmpty(saved) && File.Exists(saved))
                return saved;

            string[] candidates =
            {
                @"C:\Program Files (x86)\Tencent\微信web开发者工具\cli.bat",
                @"C:\Program Files\Tencent\微信web开发者工具\cli.bat",
                @"D:\Program Files (x86)\Tencent\微信web开发者工具\cli.bat",
                @"D:\Program Files\Tencent\微信web开发者工具\cli.bat",
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Tencent\微信web开发者工具\cli.bat")
            };
            foreach (string path in candidates)
            {
                if (File.Exists(path))
                {
                    EditorPrefs.SetString(PrefDevToolsCliPath, path);
                    return path;
                }
            }

#if UNITY_EDITOR_WIN
            string regDetected = DetectWeChatDevToolsCliFromRegistry();
            if (!string.IsNullOrEmpty(regDetected) && File.Exists(regDetected))
            {
                EditorPrefs.SetString(PrefDevToolsCliPath, regDetected);
                return regDetected;
            }
#endif
            return "";
        }

#if UNITY_EDITOR_WIN
        static string DetectWeChatDevToolsCliFromRegistry()
        {
            var roots = new[]
            {
                (Microsoft.Win32.Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"),
                (Microsoft.Win32.Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"),
                (Microsoft.Win32.Registry.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall")
            };
            foreach (var (hive, subPath) in roots)
            {
                try
                {
                    using (var key = hive.OpenSubKey(subPath))
                    {
                        if (key == null) continue;
                        foreach (string name in key.GetSubKeyNames())
                        {
                            using (var appKey = key.OpenSubKey(name))
                            {
                                if (appKey == null) continue;
                                string displayName = appKey.GetValue("DisplayName") as string ?? "";
                                if (displayName.IndexOf("微信开发者工具", StringComparison.OrdinalIgnoreCase) < 0 &&
                                    displayName.IndexOf("微信web开发者工具", StringComparison.OrdinalIgnoreCase) < 0)
                                    continue;

                                string installLoc = appKey.GetValue("InstallLocation") as string ?? "";
                                if (!string.IsNullOrWhiteSpace(installLoc))
                                {
                                    string cli = Path.Combine(installLoc.Trim().Trim('"'), "cli.bat");
                                    if (File.Exists(cli)) return cli;
                                }

                                string icon = appKey.GetValue("DisplayIcon") as string ?? "";
                                if (!string.IsNullOrWhiteSpace(icon))
                                {
                                    string cleanIcon = icon.Split(',')[0].Trim().Trim('"');
                                    string dir = Path.GetDirectoryName(cleanIcon);
                                    if (!string.IsNullOrEmpty(dir))
                                    {
                                        string cli = Path.Combine(dir, "cli.bat");
                                        if (File.Exists(cli)) return cli;
                                    }
                                }
                            }
                        }
                    }
                }
                catch { }
            }
            return "";
        }
#endif

        public static void SetWeChatDevToolsCliPath(string cliPath)
        {
            EditorPrefs.SetString(PrefDevToolsCliPath, cliPath ?? "");
        }

        public static string GetSavedProdCdnUrl() => EditorPrefs.GetString(PrefProdCdnUrl, "");
        public static void SetSavedProdCdnUrl(string url) => EditorPrefs.SetString(PrefProdCdnUrl, (url ?? "").Trim().TrimEnd('/'));

        public static bool GetSavedIsProdMode() => EditorPrefs.GetBool(PrefIsProdMode, false);
        public static void SetSavedIsProdMode(bool isProd) => EditorPrefs.SetBool(PrefIsProdMode, isProd);

        // 自动探测工程中已有的微信小游戏三段式打包节点图（兼容 ABBuildGraph_WebGL.asset 等自定义命名的已有配置资产）
        public static ABBuildGraph FindExistingThreeStageGraph()
        {
            var defaultGraph = AssetDatabase.LoadAssetAtPath<ABBuildGraph>(DefaultGraphAssetPath);
            if (defaultGraph != null && defaultGraph.deliveryMode != ABDeliveryMode.WebGLThreeStage)
                return defaultGraph;

            ABBuildGraph webglCandidate = null;
            ABBuildGraph anyCandidate = null;
            foreach (string guid in AssetDatabase.FindAssets("t:ABBuildGraph"))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var g = AssetDatabase.LoadAssetAtPath<ABBuildGraph>(path);
                if (g == null || g.deliveryMode == ABDeliveryMode.WebGLThreeStage) continue;
                if (g.deliveryMode == ABDeliveryMode.WeixinMiniGameThreeStage)
                    return g;
                if (webglCandidate == null && (ABBuildGraph.IsWeixinMiniGameTarget(g.target) || g.target == BuildTarget.WebGL))
                    webglCandidate = g;
                if (anyCandidate == null)
                    anyCandidate = g;
            }
            return webglCandidate ?? anyCandidate;
        }

        public static bool IsWeixinSdkInstalled(out Type unityUtilType)
        {
            unityUtilType = AppDomain.CurrentDomain.GetAssemblies()
                .Select(a => a.GetType("WeChatWASM.UnityUtil", false))
                .FirstOrDefault(t => t != null);
            return unityUtilType != null;
        }

        public static bool TryFindWxConvertCore(out Type convertCoreType)
        {
            convertCoreType = AppDomain.CurrentDomain.GetAssemblies()
                .Select(a => a.GetType("WeChatWASM.WXConvertCore", false))
                .FirstOrDefault(t => t != null);
            return convertCoreType != null;
        }

        public static UnityEngine.Object FindWeixinEditorConfig(out string status)
        {
            status = "";
            if (IsWeixinSdkInstalled(out var utilType))
            {
                try
                {
                    var method = utilType.GetMethod("GetEditorConf", BindingFlags.Public | BindingFlags.Static);
                    if (method != null)
                    {
                        var obj = method.Invoke(null, null) as UnityEngine.Object;
                        if (obj != null)
                        {
                            status = AssetDatabase.GetAssetPath(obj);
                            return obj;
                        }
                    }
                }
                catch (Exception ex)
                {
                    status = "读取 WX GetEditorConf 异常：" + ex.Message;
                }
            }

            string[] guids = AssetDatabase.FindAssets("MiniGameConfig");
            foreach (string guid in guids)
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (path.EndsWith("MiniGameConfig.asset", StringComparison.OrdinalIgnoreCase))
                {
                    status = path;
                    return AssetDatabase.LoadMainAssetAtPath(path);
                }
            }
            return null;
        }

        public static string ResolveWxExportDestination(UnityEngine.Object wxConfig = null)
        {
            if (wxConfig == null) wxConfig = FindWeixinEditorConfig(out _);
            if (wxConfig == null) return "";
            var so = new SerializedObject(wxConfig);
            var proj = so.FindProperty("ProjectConf");
            if (proj == null) return "";
            string dst = proj.FindPropertyRelative("DST")?.stringValue ?? "";
            if (string.IsNullOrWhiteSpace(dst))
                dst = proj.FindPropertyRelative("relativeDST")?.stringValue ?? "";
            if (string.IsNullOrWhiteSpace(dst)) return "";
            string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            return Path.IsPathRooted(dst) ? Path.GetFullPath(dst) : Path.GetFullPath(Path.Combine(projectRoot, dst));
        }

        // 首包归属只由打包图生成的清单决定。默认包含全部首包文件，不按体积或数量裁剪。
        static IEnumerable<string> SelectPreloadFiles(string listFile, int maxEntries = int.MaxValue)
        {
            var manifest = new FileInfo(listFile);
            var loader = new FileListDataLoader(File.ReadAllText(listFile, Encoding.UTF8));
            var files = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase)
            {
                [manifest.Name] = manifest.Length
            };
            foreach (var entry in loader.GetEntriesForStage(ResListFile.TierFirstPackage, ResListFile.TierFirstPackage))
            {
                if (!string.IsNullOrWhiteSpace(entry.contentMd5))
                    files[entry.contentMd5.Trim()] = entry.fileSize;
            }

            // 兼容显式传入 maxEntries 的外部调用，向导不传此参数。
            IEnumerable<KeyValuePair<string, long>> selected = files;
            if (files.Count > maxEntries)
            {
                loader.TryGetEntry("AssetBundles.xml", out var index);
                selected = files.OrderByDescending(file => file.Key == manifest.Name)
                    .ThenByDescending(file => file.Key == index.contentMd5)
                    .ThenByDescending(file => file.Value)
                    .ThenBy(file => file.Key, StringComparer.Ordinal)
                    .Take(maxEntries);
            }
            return selected.OrderByDescending(file => file.Value)
                .ThenBy(file => file.Key, StringComparer.Ordinal)
                .Select(file => file.Key);
        }

        // 保持原有相对路径接口，主清单由调用方单独获取。
        public static List<string> ReadBuiltFirstPackagePreloadUrls(ABBuildGraph graph)
        {
            var urls = new List<string>();
            if (graph == null) return urls;
            try
            {
                var layout = ABOutputLayout.Resolve(graph);
                string verFile = Path.Combine(layout.root, "version.txt");
                if (!File.Exists(verFile)) verFile = Path.Combine(layout.cdn, "version.txt");
                if (!File.Exists(verFile)) return urls;
                if (!AutoUpdate.AutoUpdateMgr.GetResVerByFileName(verFile, out string ver, out string listHash, out _))
                    return urls;
                string sharedAbDir = !string.IsNullOrEmpty(layout.sharedAbCdn) ? layout.sharedAbCdn : Path.Combine(layout.root, "ab");
                string listName = listHash.EndsWith(".txt", StringComparison.OrdinalIgnoreCase) ? listHash : listHash + ".txt";
                string listFile = Path.Combine(sharedAbDir, listName);
                if (!File.Exists(listFile) && !string.IsNullOrEmpty(ver))
                    listFile = Path.Combine(layout.root, ver, listName);
                if (!File.Exists(listFile)) return urls;
                foreach (string name in SelectPreloadFiles(listFile))
                    if (!string.Equals(name, listName, StringComparison.OrdinalIgnoreCase))
                        urls.Add("/ab/" + name);
            }
            catch (Exception) { }
            return urls;
        }

        public static ABWeixinSetupReport ApplyOneClickSetup(Options options)
        {
            if (options == null) options = new Options();
            var report = new ABWeixinSetupReport();

            // 1. 准备或升级三段式 ABBuildGraph 配置资产
            ABBuildGraph graph = options.targetGraph;
            if (graph != null && graph.deliveryMode == ABDeliveryMode.WebGLThreeStage)
                throw new InvalidOperationException("该图用于浏览器 WebGL。请在微信向导中选择微信小游戏配置图。");
            if (graph == null && options.createOrLoadDefaultGraph)
            {
                graph = FindExistingThreeStageGraph();
                if (graph == null)
                {
                    if (File.Exists(DefaultGraphAssetPath))
                        throw new InvalidOperationException("微信默认图路径已被占用，请显式选择微信小游戏配置图。");
                    string dir = Path.GetDirectoryName(DefaultGraphAssetPath);
                    if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                        Directory.CreateDirectory(dir);
                    graph = ScriptableObject.CreateInstance<ABBuildGraph>();
                    graph.CreateDefault();
                    AssetDatabase.CreateAsset(graph, DefaultGraphAssetPath);
                    report.appliedActions.Add("新建微信小游戏三段式打包配置：" + DefaultGraphAssetPath);
                }
                else
                {
                    report.appliedActions.Add("加载已有微信小游戏打包配置：" + AssetDatabase.GetAssetPath(graph));
                }
            }

            if (graph != null)
            {
                Undo.RecordObject(graph, "微信小游戏三段式一键配置");
                if (graph.nodes.Count == 0)
                    graph.CreateDefault();
                graph.ApplyDeliveryMode(ABDeliveryMode.WeixinMiniGameThreeStage);
                if (graph.compression == BundleCompression.Lzma)
                {
                    graph.compression = BundleCompression.Lz4;
                    report.appliedActions.Add("将 AB 压缩格式由 LZMA 自动切换为小游戏兼容的 LZ4（ChunkBasedCompression）。");
                }
                graph.onDemandWarnMB = Mathf.Max(0.05f, options.onDemandWarnMB);
                graph.onDemandErrorMB = Mathf.Max(graph.onDemandWarnMB, options.onDemandErrorMB);
                graph.blockBuildOnOversizeOnDemand = options.blockBuildOnOversizeOnDemand;
                EditorUtility.SetDirty(graph);
                if (EditorUtility.IsPersistent(graph))
                    AssetDatabase.SaveAssetIfDirty(graph);
                report.graph = graph;
                report.appliedActions.Add(string.Format(
                    "已锁定三段式节点图（首包输出 / 二次下载输出 / 边玩边下输出），平台绑定 WeixinMiniGame，边玩边下阈值：{0:F2} MiB 告警 / {1:F2} MiB 严重（小游戏 AB 热更上 CDN 只需顶层 version.txt + ab/ 目录）。",
                    graph.onDemandWarnMB, graph.onDemandErrorMB));
            }

            // 2. 自动同步微信小游戏 SDK (MiniGameConfig.asset) 缓存、热更防坑与首包并行预加载配置
            var wxObj = FindWeixinEditorConfig(out string wxPath);
            report.wxSdkDetected = wxObj != null;
            report.wxConfigAsset = wxObj;
            if (wxObj != null)
            {
                var so = new SerializedObject(wxObj);
                so.Update();
                var projectConf = so.FindProperty("ProjectConf");
                var compileOpts = so.FindProperty("CompileOptions");

                if (projectConf != null)
                {
                    var hashLenProp = projectConf.FindPropertyRelative("bundleHashLength");
                    if (hashLenProp != null && hashLenProp.intValue != 32)
                    {
                        hashLenProp.intValue = 32;
                        report.appliedActions.Add("微信 MiniGameConfig.bundleHashLength 已校准为 32（匹配 32 位内容 MD5）。");
                    }

                    var idProp = projectConf.FindPropertyRelative("bundlePathIdentifier");
                    if (idProp != null)
                    {
                        string merged = EnsureSemicolonTokens(idProp.stringValue, "ab", "StreamingAssets");
                        if (merged != idProp.stringValue)
                        {
                            idProp.stringValue = merged;
                            report.appliedActions.Add("微信 MiniGameConfig.bundlePathIdentifier 已补齐 \"ab;\" -> \"" + merged + "\"（确保公共 ab/ 目录命中本地缓存）。");
                        }
                        else
                        {
                            report.appliedActions.Add("微信 MiniGameConfig.bundlePathIdentifier 已包含 \"ab;\"（" + merged + "）。");
                        }
                    }

                    var excludeProp = projectConf.FindPropertyRelative("bundleExcludeExtensions");
                    if (excludeProp != null)
                    {
                        string mergedEx = EnsureSemicolonTokens(excludeProp.stringValue, "json", "txt");
                        if (mergedEx != excludeProp.stringValue)
                        {
                            excludeProp.stringValue = mergedEx;
                            report.appliedActions.Add("微信 MiniGameConfig.bundleExcludeExtensions 已补齐 \"txt;json;\" -> \"" + mergedEx + "\"（防止 version.txt 与清单被强缓存导致热更失效）。");
                        }
                    }

                    var loadTypeProp = projectConf.FindPropertyRelative("assetLoadType");
                    if (loadTypeProp != null && loadTypeProp.intValue != 0)
                    {
                        loadTypeProp.intValue = 0;
                        report.appliedActions.Add("微信 MiniGameConfig.assetLoadType 已设为 CDN 加载模式 (0)。");
                    }

                    var maxStorageProp = projectConf.FindPropertyRelative("maxStorage");
                    if (maxStorageProp != null && options.maxStorageMB > 0 && maxStorageProp.intValue != options.maxStorageMB)
                    {
                        maxStorageProp.intValue = options.maxStorageMB;
                        report.appliedActions.Add("微信本地缓存上限 maxStorage 已设为 " + options.maxStorageMB + " MB。");
                    }

                    if (!string.IsNullOrWhiteSpace(options.cdnRootUrl))
                    {
                        var cdnProp = projectConf.FindPropertyRelative("CDN");
                        if (cdnProp != null)
                        {
                            cdnProp.stringValue = options.cdnRootUrl.Trim().TrimEnd('/');
                            report.appliedActions.Add("微信 DATA_CDN 根地址已更新为：" + cdnProp.stringValue);
                        }
                    }
                    if (!string.IsNullOrWhiteSpace(options.appId))
                    {
                        var appIdProp = projectConf.FindPropertyRelative("Appid");
                        if (appIdProp != null)
                        {
                            appIdProp.stringValue = options.appId.Trim();
                            report.appliedActions.Add("微信小游戏 AppID 已更新为：" + appIdProp.stringValue);
                        }
                    }
                    if (!string.IsNullOrWhiteSpace(options.exportDestination))
                    {
                        var dstProp = projectConf.FindPropertyRelative("DST");
                        var relDstProp = projectConf.FindPropertyRelative("relativeDST");
                        string cleanDst = options.exportDestination.Trim();
                        if (dstProp != null) dstProp.stringValue = cleanDst;
                        if (relDstProp != null) relDstProp.stringValue = cleanDst;
                        report.appliedActions.Add("微信小游戏导出目录已更新为：" + cleanDst);
                    }

                    // 注意：微信 SDK 的 WXConvertCore.GetPreloadList 仅扫描 <DST>/webgl/StreamingAssets 目录；
                    // 三段式小游戏将 AB 统一托管在外部 CDN outPath/ab/ 且开启了 DeleteStreamingAssets=true，
                    // 若把 /ab/<md5> 写入 ProjectConf.preloadFiles 会触发微信插件报「没有找到StreamingAssets目录，无法生成预下载列表」。
                    // 因此此处清空无效的 /ab/ 预加载项，避免导出产生红字报错（首包 AB 由运行时 MiniGame_ResProxyMgr 自动拉取并命中 __GAME_FILE_CACHE）。
                    var preloadProp = projectConf.FindPropertyRelative("preloadFiles");
                    if (preloadProp != null && !string.IsNullOrEmpty(preloadProp.stringValue) &&
                        preloadProp.stringValue.IndexOf("/ab/", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        preloadProp.stringValue = "";
                        report.syncedPreloadCount = 0;
                        report.appliedActions.Add("已清空微信 MiniGameConfig.preloadFiles 中不适用于外部 ab/ 目录的旧条目（避免 DeleteStreamingAssets 模式下导出报红）。");
                    }
                }

                if (compileOpts != null)
                {
                    var delStreamProp = compileOpts.FindPropertyRelative("DeleteStreamingAssets");
                    if (delStreamProp != null && !delStreamProp.boolValue)
                    {
                        delStreamProp.boolValue = true;
                        report.appliedActions.Add("微信 CompileOptions.DeleteStreamingAssets 已开启（本地包 StreamingAssets 置空）。");
                    }

                    // 线性颜色空间 (ColorSpace.Linear，如 URP 工程) 必须开启 WebGL 2.0 (OpenGLES3)，否则微信导出时强制切 OpenGLES2 (8) 会导致 BuildPlayer 报错 Incompatible color space with graphics API: 8
                    if (PlayerSettings.colorSpace == ColorSpace.Linear)
                    {
                        var webgl2Prop = compileOpts.FindPropertyRelative("Webgl2");
                        if (webgl2Prop != null && !webgl2Prop.boolValue)
                        {
                            webgl2Prop.boolValue = true;
                            report.appliedActions.Add("检测到工程使用 Linear 线性颜色空间，已自动开启微信 CompileOptions.Webgl2（WebGL 2.0 / OpenGLES3）。");
                        }
                    }
                }

                so.ApplyModifiedProperties();
                EditorUtility.SetDirty(wxObj);
                if (!wxPath.StartsWith("Packages/", StringComparison.OrdinalIgnoreCase) &&
                    !wxPath.Replace('\\', '/').Contains("/PackageCache/"))
                {
                    AssetDatabase.SaveAssetIfDirty(wxObj);
                }
                string resolvedDst = ResolveWxExportDestination(wxObj);
                if (!string.IsNullOrEmpty(resolvedDst))
                    report.minigameProjectDir = Path.Combine(resolvedDst, "minigame");
                report.appliedActions.Add("微信转换插件配置同步完成（" + wxPath + "）。");
            }
            else
            {
                report.warnings.Add("当前工程未检测到可写的微信小游戏 MiniGameConfig.asset；已先行完成 AB 三段式节点打包配置。");
            }

            // 3. 关闭 Unity WebGL 内置 DataCaching，并在 Linear 颜色空间下同步确保图形 API 为 OpenGLES3 (WebGL 2.0)
            if (PlayerSettings.WebGL.dataCaching)
            {
                PlayerSettings.WebGL.dataCaching = false;
                report.appliedActions.Add("已关闭 PlayerSettings.WebGL.dataCaching（交由微信 __GAME_FILE_CACHE 统一托管缓存）。");
            }
            if (PlayerSettings.colorSpace == ColorSpace.Linear)
            {
                EnsureLinearCompatibleGraphicsApi(BuildTarget.WebGL, report.appliedActions);
                if (ABBuildGraph.TryResolveWeixinBuildTarget(out var wxGfxTarget))
                    EnsureLinearCompatibleGraphicsApi(wxGfxTarget, report.appliedActions);
            }

            // 4. 同步入口场景中 MiniGame_ResProxyMgr（含子类）的 CDNRoot，确保与 DATA_CDN 始终一致
            if (!string.IsNullOrWhiteSpace(options.cdnRootUrl))
            {
                SyncStartupSceneCdnRoot(graph, options.cdnRootUrl.Trim().TrimEnd('/'), report.appliedActions);
            }

            // 5. 按需切换工程目标平台至 WeixinMiniGame
            if (ABBuildGraph.TryResolveWeixinBuildTarget(out var wxBuildTarget))
            {
                if (EditorUserBuildSettings.activeBuildTarget != wxBuildTarget)
                {
                    if (options.switchActiveBuildTarget && !Application.isBatchMode)
                    {
                        EditorApplication.delayCall += () =>
                            EditorUserBuildSettings.SwitchActiveBuildTargetAsync(BuildPipeline.GetBuildTargetGroup(wxBuildTarget), wxBuildTarget);
                        report.appliedActions.Add("已发起工程 ActiveBuildTarget 切换至 WeixinMiniGame。");
                    }
                    else
                    {
                        report.warnings.Add("当前工程活动平台仍为 " + EditorUserBuildSettings.activeBuildTarget + "，正式构建微信小游戏 AB 与导出前请切换到 WeixinMiniGame。");
                    }
                }
            }
            else
            {
                report.warnings.Add("当前编辑器未安装 WeixinMiniGame 构建模块。");
            }

            return report;
        }

        static void EnsureLinearCompatibleGraphicsApi(BuildTarget target, List<string> appliedActions)
        {
            try
            {
                var apis = PlayerSettings.GetGraphicsAPIs(target);
                if (apis == null || apis.Length == 0) return;
                bool hasGles2 = apis.Contains(GraphicsDeviceType.OpenGLES2);
                if (!hasGles2 && apis.Contains(GraphicsDeviceType.OpenGLES3)) return;

                var updated = new List<GraphicsDeviceType>();
                foreach (var api in apis)
                {
                    var mapped = api == GraphicsDeviceType.OpenGLES2 ? GraphicsDeviceType.OpenGLES3 : api;
                    if (!updated.Contains(mapped))
                        updated.Add(mapped);
                }
                if (!updated.Contains(GraphicsDeviceType.OpenGLES3))
                    updated.Add(GraphicsDeviceType.OpenGLES3);

                PlayerSettings.SetUseDefaultGraphicsAPIs(target, false);
                PlayerSettings.SetGraphicsAPIs(target, updated.ToArray());
                appliedActions?.Add("已将 " + target + " 图形 API 由 OpenGLES2 (WebGL 1.0) 升级为 OpenGLES3 (WebGL 2.0)，匹配 Linear 颜色空间。");
            }
            catch { }
        }

        public static int SyncStartupSceneCdnRoot(ABBuildGraph graph, string cleanCdnUrl, List<string> appliedLog = null)
        {
            if (string.IsNullOrWhiteSpace(cleanCdnUrl)) return 0;
            cleanCdnUrl = cleanCdnUrl.Trim().TrimEnd('/');
            var candidateScenes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (graph != null && graph.playerSceneGuids != null)
            {
                foreach (string guid in graph.playerSceneGuids)
                {
                    string path = AssetDatabase.GUIDToAssetPath(guid);
                    if (!string.IsNullOrEmpty(path) && ABGraphPlanner.IsScene(path))
                        candidateScenes.Add(path.Replace('\\', '/'));
                }
            }
            foreach (var s in EditorBuildSettings.scenes)
            {
                if (s != null && s.enabled && !string.IsNullOrEmpty(s.path) && ABGraphPlanner.IsScene(s.path))
                    candidateScenes.Add(s.path.Replace('\\', '/'));
            }

            int updatedCount = 0;
            var loadedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                var loaded = SceneManager.GetSceneAt(i);
                if (!loaded.isLoaded || string.IsNullOrEmpty(loaded.path)) continue;
                string normPath = loaded.path.Replace('\\', '/');
                loadedPaths.Add(normPath);
                if (!candidateScenes.Contains(normPath)) continue;

                bool changedInScene = false;
                foreach (var root in loaded.GetRootGameObjects())
                {
                    foreach (var proxy in root.GetComponentsInChildren<MiniGame_ResProxyMgr>(true))
                    {
                        if (proxy.CDNRoot != cleanCdnUrl)
                        {
                            Undo.RecordObject(proxy, "同步小游戏入口场景 CDNRoot");
                            proxy.CDNRoot = cleanCdnUrl;
                            EditorUtility.SetDirty(proxy);
                            changedInScene = true;
                        }
                    }
                }
                if (changedInScene)
                {
                    EditorSceneManager.MarkSceneDirty(loaded);
                    EditorSceneManager.SaveScene(loaded);
                    updatedCount++;
                    appliedLog?.Add("已同步打开的入口场景 CDNRoot (" + normPath + ") -> " + cleanCdnUrl);
                }
            }

            string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            foreach (string sceneRel in candidateScenes)
            {
                if (loadedPaths.Contains(sceneRel)) continue;
                string fullPath = Path.Combine(projectRoot, sceneRel);
                if (!File.Exists(fullPath)) continue;
                string yaml = File.ReadAllText(fullPath, Encoding.UTF8);
                if (!yaml.Contains("CDNRoot:")) continue;
                string replaced = Regex.Replace(yaml, @"(?m)^(\s*CDNRoot:\s*).*$", "${1}" + cleanCdnUrl);
                if (replaced != yaml)
                {
                    File.WriteAllText(fullPath, replaced, new UTF8Encoding(false));
                    AssetDatabase.ImportAsset(sceneRel, ImportAssetOptions.ForceSynchronousImport);
                    updatedCount++;
                    appliedLog?.Add("已同步入口场景资产 CDNRoot (" + sceneRel + ") -> " + cleanCdnUrl);
                }
            }
            return updatedCount;
        }

        // 将微信转换插件导出的 DST/webgl 首包数据文件（*.webgl.data.unityweb.bin.txt / .br 等）合并进 AB 输出根目录 outPath/，
        // 形成单一可直接上传 CDN 或直接用本地测试服给【微信开发者工具】联调的完整目录！
        public static int MergeWxWebGlDataIntoCdnRoot(string wxExportDst, string abOutputRoot)
        {
            if (string.IsNullOrWhiteSpace(wxExportDst) || string.IsNullOrWhiteSpace(abOutputRoot))
                return 0;
            string webglDir = Path.Combine(wxExportDst, "webgl");
            if (!Directory.Exists(webglDir))
                return 0;
            Directory.CreateDirectory(abOutputRoot);
            int copied = 0;
            foreach (string file in Directory.GetFiles(webglDir, "*", SearchOption.TopDirectoryOnly))
            {
                string name = Path.GetFileName(file);
                if (name.EndsWith(".webgl.data.unityweb.bin.txt", StringComparison.OrdinalIgnoreCase) ||
                    name.EndsWith(".webgl.data.unityweb.bin.br", StringComparison.OrdinalIgnoreCase) ||
                    name.EndsWith(".symbol.unityweb", StringComparison.OrdinalIgnoreCase))
                {
                    File.Copy(file, Path.Combine(abOutputRoot, name), true);
                    copied++;
                }
            }
            return copied;
        }

        // 设置微信开发者工具 minigame/project.config.json 中的 urlCheck（本地联调时设为 false 免配置合法域名，提审上线前设为 true）
        public static bool SetMiniGameProjectUrlCheck(string minigameProjectDir, bool enableUrlCheck)
        {
            if (string.IsNullOrWhiteSpace(minigameProjectDir)) return false;
            string configPath = Path.Combine(minigameProjectDir, "project.config.json");
            if (!File.Exists(configPath)) return false;
            string json = File.ReadAllText(configPath, Encoding.UTF8);
            string updated = Regex.Replace(json, "\"urlCheck\"\\s*:\\s*(true|false)", "\"urlCheck\": " + (enableUrlCheck ? "true" : "false"));
            if (updated == json) return false;
            File.WriteAllText(configPath, updated, new UTF8Encoding(false));
            return true;
        }

        // 导出及 WASM 拆分后，使用同一份首包清单生成微信并行预下载队列。
        public static int InjectPreloadDataListIntoGameJs(string minigameProjectDir, string outRoot, int maxEntries = int.MaxValue)
        {
            if (maxEntries <= 0 || string.IsNullOrWhiteSpace(minigameProjectDir) || string.IsNullOrWhiteSpace(outRoot))
                return 0;

            string gameJsFile = Path.Combine(minigameProjectDir, "game.js");
            string verFile = Path.Combine(outRoot, "version.txt");
            if (!File.Exists(gameJsFile) || !File.Exists(verFile))
                return 0;

            if (!AutoUpdate.AutoUpdateMgr.GetResVerByFileName(verFile, out string ver, out string listHash, out _) ||
                string.IsNullOrWhiteSpace(listHash))
                return 0;

            string listName = listHash.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)
                ? listHash
                : (listHash + ".txt");
            string listFile = Path.Combine(outRoot, "ab", listName);
            if (!File.Exists(listFile))
                return 0;

            string gameJs = File.ReadAllText(gameJsFile, Encoding.UTF8);
            Match cdnMatch = Regex.Match(gameJs, @"DATA_CDN\s*:\s*['""]([^'""]+)['""]");
            if (!cdnMatch.Success)
                return 0;
            string dataCdn = cdnMatch.Groups[1].Value.Trim().TrimEnd('/');
            if (!dataCdn.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                !dataCdn.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                return 0;

            // 微信 PreloadManager 对非 http(s):// 开头的路径会自动拼接 ${DATA_CDN}/StreamingAssets/，
            // 因此必须写入完整 URL（如 http://127.0.0.1:8188/ab/<md5> 或 https://cdn.example.com/ab/<md5>）才能直达共享 ab/ 目录并命中缓存。
            string cdnPrefix = dataCdn + "/ab/";
            var urls = SelectPreloadFiles(listFile, maxEntries).Select(name => cdnPrefix + name).ToList();

            var pattern = new Regex(@"preloadDataList\s*:\s*\[[^\]]*\]", RegexOptions.Singleline);
            Match block = pattern.Match(gameJs);
            if (!block.Success)
                return 0;

            int lineStart = gameJs.LastIndexOf('\n', block.Index) + 1;
            string indent = Regex.Match(gameJs.Substring(lineStart), @"^[ \t]*").Value;
            string newline = gameJs.Contains("\r\n") ? "\r\n" : "\n";
            var replacement = new StringBuilder("preloadDataList: [");
            for (int i = 0; i < urls.Count; i++)
            {
                replacement.Append(newline).Append(indent).Append("    '").Append(urls[i]).Append('\'');
                if (i + 1 < urls.Count)
                    replacement.Append(',');
            }
            replacement.Append(newline).Append(indent).Append(']');

            string updatedGameJs = gameJs.Substring(0, block.Index)
                + replacement.ToString()
                + gameJs.Substring(block.Index + block.Length);
            File.WriteAllText(gameJsFile, updatedGameJs, new UTF8Encoding(false));
            return urls.Count;
        }

        // 仅替换向导自己的区块。分包工具可能重新生成 game.js，重跑时不能重复插入。
        static string SetStartupBlock(string js, string name, string script)
        {
            string begin = "// ABGraph:begin-" + name;
            string end = "// ABGraph:end-" + name;
            int start = js.IndexOf(begin, StringComparison.Ordinal);
            int stop = js.IndexOf(end, StringComparison.Ordinal);
            if (start >= 0 || stop >= 0)
            {
                if (start < 0 || stop < start || js.LastIndexOf(begin, StringComparison.Ordinal) != start ||
                    js.LastIndexOf(end, StringComparison.Ordinal) != stop)
                    throw new InvalidOperationException($"game.js 中的 {name} 标记异常，请重新导出小游戏。");
                stop += end.Length;
                if (stop < js.Length && js[stop] == '\r') stop++;
                if (stop < js.Length && js[stop] == '\n') stop++;
                js = js.Remove(start, stop - start);
            }
            if (string.IsNullOrEmpty(script)) return js;
            var anchors = Regex.Matches(js, @"(?m)^(?:const|let|var)\s+managerConfig\s*=");
            if (anchors.Count != 1)
                throw new InvalidOperationException($"无法唯一定位 game.js 启动配置，未应用 {name}。");
            string nl = js.Contains("\r\n") ? "\r\n" : "\n";
            string block = begin + nl + script.Replace("\r\n", "\n").Replace("\n", nl) + nl + end + nl;
            return js.Insert(anchors[0].Index, block);
        }

        internal static readonly int[] ShortEdges = { 0, 1080, 900, 720 };

        internal static void ApplyStartupSettings(string minigameDir, bool forceOff, int shortEdge, int fps) =>
            ApplyStartupSettings(minigameDir, forceOff, shortEdge, fps, 0);

        internal static void ApplyStartupSettings(string minigameDir, bool forceOff, int shortEdge, int fps, int iosShortEdge)
        {
            if (!ShortEdges.Contains(shortEdge)) throw new ArgumentOutOfRangeException(nameof(shortEdge));
            if (!ShortEdges.Contains(iosShortEdge)) throw new ArgumentOutOfRangeException(nameof(iosShortEdge));
            if (fps != 60 && fps != 30) throw new ArgumentOutOfRangeException(nameof(fps));
            string path = Path.Combine(minigameDir, "game.js");
            ABProjectPublisher.NoLinks(path);
            var utf8 = new UTF8Encoding(false, true);
            byte[] originalBytes = File.ReadAllBytes(path);
            string original = utf8.GetString(originalBytes);
            // 已关闭时不重复设置。微信接口缺失、抛错或拒绝请求均不阻塞启动。
            const string debugScript = @"(function () {
    if (typeof wx === 'undefined' || !wx || typeof wx.setEnableDebug !== 'function') return;
    function warn(err) {
        if (typeof console !== 'undefined' && console.warn) console.warn('[ABGraph] setEnableDebug failed', err);
    }
    try {
        if (wx.getAppBaseInfo && wx.getAppBaseInfo().enableDebug === false) return;
    } catch (_) {}
    try {
        wx.setEnableDebug({ enableDebug: false, fail: warn });
    } catch (err) { warn(err); }
})();";
            string js = SetStartupBlock(original, "vConsole", forceOff ? debugScript : null);
            js = SetStartupBlock(js, "android-display", DisplayScript("android", shortEdge, fps));
            // 沿用微信设置时移除先前的限制，保留 SDK 在 check-version.js 中设置的像素比。
            js = SetStartupBlock(js, "ios-display", iosShortEdge == 0 ? null : DisplayScript("ios", iosShortEdge));
            if (js == original) return;
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temp, js, utf8);
                // 分包后连续写入时，Windows 可能短暂占用 game.js。只重试未被其他工具改写的原文件。
                for (int attempt = 0; ; attempt++)
                {
                    try { File.Replace(temp, path, null); break; }
                    catch (IOException) when (attempt < 3 && File.Exists(temp) && File.Exists(path))
                    {
                        Thread.Sleep(50 << attempt);
                        if (!File.ReadAllBytes(path).SequenceEqual(originalBytes)) throw;
                    }
                }
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }

        // 在 UnityManager 创建画布前按微信逻辑短边限制 DPR。仅 Android 将目标帧率交给平台桥。
        static string DisplayScript(string platform, int shortEdge, int? androidFps = null)
        {
            string setFps = androidFps.HasValue ? "\n        GameGlobal.__abWxAndroidTargetFps = fps;" : "";
            string args = androidFps.HasValue ? $"{shortEdge}, {androidFps.Value}" : shortEdge.ToString();
            return $@"(function (shortEdge, fps) {{
    try {{
        var device = wx.getDeviceInfo ? wx.getDeviceInfo() : wx.getSystemInfoSync();
        if (!device || device.platform !== '{platform}') return;{setFps}
        if (!shortEdge) return;
        var size = Math.min(window.innerWidth, window.innerHeight);
        var ratio = window.devicePixelRatio;
        if (size > 0 && isFinite(size) && ratio > 0 && isFinite(ratio) && size * ratio > shortEdge)
            window.devicePixelRatio = shortEdge / size;
    }} catch (err) {{
        if (typeof console !== 'undefined' && console.warn) console.warn('[ABGraph] {platform} display', err);
    }}
}})({args});";
        }

        // 调用微信转换插件 WXConvertCore.DoExport() 导出小游戏工程
        public static bool InvokeWxConvertExport(out string message)
        {
            if (!TryFindWxConvertCore(out var coreType))
            {
                message = "未找到 WeChatWASM.WXConvertCore，请确认已安装微信小游戏转换插件。";
                return false;
            }
            var doExport = coreType.GetMethod("DoExport", BindingFlags.Public | BindingFlags.Static);
            if (doExport == null)
            {
                message = "WXConvertCore.DoExport 接口签名不匹配，请通过菜单【微信小游戏 / 转换小游戏】执行导出。";
                return false;
            }
            object result = doExport.Invoke(null, new object[] { true });
            bool ok = result != null && string.Equals(result.ToString(), "SUCCEED", StringComparison.OrdinalIgnoreCase);
            message = ok ? "微信小游戏转换导出成功（SUCCEED）。" : "微信小游戏转换导出返回：" + result;
            return ok;
        }

        // 调用【微信开发者工具】CLI 直接打开导出的 <DST>/minigame 项目目录
        public static bool OpenInWeChatDevTools(string minigameProjectDir, out string message)
        {
            if (string.IsNullOrWhiteSpace(minigameProjectDir) || !Directory.Exists(minigameProjectDir) ||
                !File.Exists(Path.Combine(minigameProjectDir, "game.js")))
            {
                message = "未找到已导出的微信小游戏目录（缺少 game.js）：" + minigameProjectDir + "\n请先执行微信小游戏转换导出。";
                return false;
            }
            string cli = DetectWeChatDevToolsCli();
            if (string.IsNullOrEmpty(cli) || !File.Exists(cli))
            {
                EditorUtility.RevealInFinder(minigameProjectDir);
                message = "未自动探测到微信开发者工具 cli.bat，已在资源管理器打开小游戏目录，请在面板指定 cli.bat 路径或直接在微信开发者工具导入该目录。";
                return false;
            }
            string fullDir = Path.GetFullPath(minigameProjectDir);
            try
            {
                if (OpenDevToolsProject(cli, fullDir, () => !Application.isBatchMode && EditorUtility.DisplayDialog(
                    "微信开发者工具服务端口已关闭",
                    "微信 CLI 正在请求开启服务端口。开启后，本机程序可通过命令行或 HTTP 调用开发者工具。是否允许开启并打开当前项目？",
                    "允许开启并重试", "取消"), out message))
                    return true;
            }
            catch (Exception ex)
            {
                message = "调用微信开发者工具失败：" + ex.Message;
            }
            if (!Application.isBatchMode)
            {
                EditorGUIUtility.systemCopyBuffer = fullDir;
                message += "\n项目目录已复制，可在微信开发者工具中点「导入」并粘贴：" + fullDir;
                string dir = Path.GetDirectoryName(cli);
                string exe = new[] { "微信开发者工具.exe", "wechatdevtools.exe" }
                    .Select(name => Path.Combine(dir, name)).FirstOrDefault(File.Exists);
                if (exe != null && message.Contains("服务端口已关闭"))
                {
                    try { Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true }); }
                    catch (Exception ex) { message += "\n启动开发者工具失败：" + ex.Message; }
                }
            }
            return false;
        }

        // The CLI uses both streams, sometimes exits with code 0 on error, and may
        // wait for a reply without a newline. Drain both pipes before checking status.
        static System.Threading.Tasks.Task ReadCliOutput(StreamReader reader, StringBuilder output)
        {
            return System.Threading.Tasks.Task.Run(() =>
            {
                char[] buffer = new char[1024];
                int count;
                while ((count = reader.Read(buffer, 0, buffer.Length)) > 0)
                {
                    lock (output)
                    {
                        output.Append(buffer, 0, count);
                        if (output.Length > 32768) output.Remove(0, output.Length - 32768);
                    }
                }
            });
        }

        static string CliText(StringBuilder output)
        {
            lock (output) return Regex.Replace(output.ToString(), @"\x1b\[[0-9;?]*[a-zA-Z]", "");
        }

        internal static bool OpenDevToolsProject(string cli, string fullDir, Func<bool> confirmEnable,
            out string message, int timeoutMs = 8000)
        {
            const string portHint = "微信开发者工具服务端口已关闭。请在开发者工具「设置 → 安全设置」开启「服务端口」，然后再次点击打开项目。";
            const string prompt = @"(?i)(?:service port disabled|服务端口(?:已)?关闭|开启服务端口|enable (?:the )?(?:IDE )?service port)[^\r\n]{0,160}(?:enter\s+['""]?y\b|输入\s*['""]?y\b|y\s*/\s*n)";
            const string disabled = @"(?i)service port (?:is )?(?:disabled|closed)|服务端口(?:已关闭|未开启|关闭)|未开启服务端口";
            bool answered = false;
            for (;;)
            {
                var psi = new ProcessStartInfo("cmd.exe", "/d /s /c \"\"" + cli + "\" open --project \"" + fullDir + "\"\"")
                {
                    UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true,
                    RedirectStandardOutput = true, RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
                };
                using (var proc = Process.Start(psi))
                {
                    if (proc == null) { message = "未能启动微信 CLI。"; return false; }
                    var stdout = new StringBuilder();
                    var stderr = new StringBuilder();
                    var readers = new[] { ReadCliOutput(proc.StandardOutput, stdout), ReadCliOutput(proc.StandardError, stderr) };
                    var watch = Stopwatch.StartNew();
                    bool retry = false;
                    using (var input = proc.StandardInput)
                    {
                        while (!proc.WaitForExit(50))
                        {
                            string current = CliText(stdout) + "\n" + CliText(stderr);
                            // Some releases print instructions and immediately exit. Only
                            // answer a live port prompt, never a login or trust prompt.
                            if (!answered && Regex.IsMatch(current, prompt) && !proc.WaitForExit(200))
                            {
                                if (!confirmEnable()) { message = "已取消开启服务端口。" + portHint; return false; }
                                if (proc.HasExited) { message = portHint; return false; }
                                input.WriteLine("y");
                                input.Flush();
                                retry = answered = true;
                                watch.Restart();
                            }
                            if (watch.ElapsedMilliseconds >= timeoutMs)
                            {
                                message = Regex.IsMatch(current, disabled) ? portHint :
                                    "微信 CLI 响应超时，尚未确认项目打开。请检查开发者工具的登录状态和服务端口。";
                                return false;
                            }
                        }
                    }
                    if (!System.Threading.Tasks.Task.WaitAll(readers, 1000))
                    { message = "微信 CLI 输出超时，尚未确认项目打开。"; return false; }
                    string text = (CliText(stdout) + "\n" + CliText(stderr)).Trim();
                    bool opened = Regex.IsMatch(text, @"(?im)^\s*(?:√|✔|✓|\[success\])\s*open\b");
                    if (retry && (!opened || proc.ExitCode != 0 || Regex.IsMatch(text, disabled))) continue;
                    if (Regex.IsMatch(text, disabled) || (!opened && Regex.IsMatch(text, prompt)))
                    { message = portHint; return false; }
                    if (proc.ExitCode != 0 || Regex.IsMatch(text, @"(?im)\[error\]|initialize error|ENOENT|Error:|^\s*[×✖]"))
                    {
                        string detail = text.Split('\r', '\n').FirstOrDefault(l => Regex.IsMatch(l, @"(?i)\[error\]|error:|ENOENT|initialize error"));
                        message = "微信 CLI 打开失败（退出码 " + proc.ExitCode + "）：" + (detail ?? text).Trim();
                        return false;
                    }
                    if (!opened)
                    { message = "微信 CLI 未返回打开成功标记，请检查项目是否已打开。"; return false; }
                    message = "微信开发者工具已打开项目：" + fullDir;
                    return true;
                }
            }
        }

        public static string EnsureSemicolonTokens(string existing, params string[] requiredTokens)
        {
            var list = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string part in (existing ?? "").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string trimmed = part.Trim();
                if (trimmed.Length > 0 && seen.Add(trimmed))
                    list.Add(trimmed);
            }
            foreach (string req in requiredTokens ?? Array.Empty<string>())
            {
                string trimmed = (req ?? "").Trim();
                if (trimmed.Length > 0 && seen.Add(trimmed))
                    list.Add(trimmed);
            }
            return list.Count == 0 ? "" : string.Join(";", list) + ";";
        }
    }

    public sealed class ABWeixinMiniGameSetupWindow : EditorWindow
    {
        [SerializeField] ABBuildGraph targetGraph;
        [SerializeField] string cdnRootUrl = "";
        [SerializeField] string prodCdnUrl = "";
        [SerializeField] bool isProductionMode;
        [SerializeField] bool guidedMode = true;
        [SerializeField] int wizardStep = 1;
        [SerializeField] bool showStep1Advanced;

        [SerializeField] string appId = "";
        [SerializeField] string exportDestination = "";
        [SerializeField] float onDemandWarnMB = 2f;
        [SerializeField] float onDemandErrorMB = 5f;
        [SerializeField] bool blockBuildOnOversizeOnDemand;
        [SerializeField] int maxStorageMB = 200;
        const string PreloadHelp = "按打包图的首包分发结果生成预下载列表，包含主清单、索引、首包 AB 和直拷文件。相同文件只下载一次，按文件大小从大到小排列。";
        [SerializeField] bool syncFirstPackagePreload = true;
        [SerializeField] bool switchPlatformIfNeeded;
        [SerializeField] int localDebugPort = 8188;
        [SerializeField] string devToolsCliPath = "";

        [SerializeField] string wasmPemKeyPath = "";
        [SerializeField] string customNodePath = "";
        [SerializeField] bool forceRecollectWasm;
        [SerializeField] bool waitingForFirstScreenRun;
        [SerializeField] bool skippedWasmSplit;

        // 分步向导与自动流水线运行状态（序列化保存，防止脚本重编译后丢失步骤进度）
        string step1ValidationError = "";
        bool autoBuildInProgress;
        [SerializeField] int autoBuildStageIndex;
        int autoBuildStagePhase;
        [SerializeField] int[] autoBuildStageStates = new int[5]; // 0=待执行, 1=执行中, 2=已完成, -1=失败
        [SerializeField] string autoBuildError = "";
        [SerializeField] int builtBundleCount;
        [SerializeField] int mergedWebglCount;
        [SerializeField] string lastBuiltOutputRoot = "";
        [SerializeField] string activeProjPath = "";
        [SerializeField] bool projExportRunning;
        ABPlayerBuildProgress projBuildProgress;
        double nextProjPollTime;

        ABWeixinWasmSplitter.AsyncCliRunner activeWasmRunner;
        string wasmStatusMessage = "";
        bool wasmStatusIsError;
        string lastWasmLogText = "";
        string lastGeneratedPublicKeyPem = "";
        string lastGeneratedPublicKeyPath = "";
        ABWasmSplitSizeSummary wasmSizeSummary;

        ABWeixinSetupReport lastReport;
        string workflowStatus = "";
        Vector2 scroll;

        static readonly string[] AutoBuildStageLabels =
        {
            "1/5  准备 CDN 环境（本地模式自动启动内置 127.0.0.1 测试服；正式模式校验 HTTPS 域名）",
            "2/5  自动同步三段式 AB 节点图、微信转换插件参数与入口场景 Main.scene 的 CDNRoot",
            "3/5  构建三段式 AB 并生成干净隔离的 outPath/Proj（自动剔除已打进 AB 的 Assets/Resources）",
            "4/5  在 outPath/Proj 异步无头导出微信小游戏（实时显示 Proj 导入 / 编译 / 构建 / 转换进度）",
            "5/5  合并超轻 webgl 首资源包至 outPath/、注入并行预下载列表 (preloadDataList) 并设置 urlCheck"
        };

        internal const string WeixinAppIdHelpText =
            "微信公众平台注册的小游戏开发者 ID（形如 wx1234567890abcdef），将自动同步写入 MiniGameConfig.asset 与导出的 project.config.json。\n\n" +
            "【官方后台登录 / 注册入口】（可直接鼠标选中下方网址按 Ctrl+C 复制）\n" +
            "https://mp.weixin.qq.com/\n\n" +
            "【申请微信小游戏 AppID 的 3 步流程（防踩坑）】\n" +
            "1. 注册选「小程序」：\n" +
            "   打开 https://mp.weixin.qq.com/ 点击右上角「立即注册」 -> 账号类型选择「小程序」（微信后台没有单独的“小游戏”注册按钮，统一先从小程序入口注册，需准备一个未注册过公众号/小程序的邮箱）。\n\n" +
            "2. 类目选「游戏」即切换为小游戏：\n" +
            "   注册完成登录后台，在完善账号信息 / 【设置 -> 基本设置 -> 服务类目】里，将主营类目选为「游戏」（如休闲游戏、动作游戏、角色扮演等）。保存后账号就会自动切换成微信小游戏后台。\n\n" +
            "3. 查看 AppID（顺手下载 WASM 分包私钥）：\n" +
            "   • 拿 AppID：左侧菜单【开发 -> 开发管理 -> 开发设置】，页面最顶部的「开发者ID (AppID)」（wx... 开头）直接复制填进本框即可。\n" +
            "   • 配置第 3 步拆 WASM 用的 RSA 公私钥：在第 3 步点【一键生成 RSA 公私钥】生成并自动复制公钥，然后前往左侧菜单【开发支持 -> 研发工具箱 -> 密钥管理 -> Wasm 分包 CI 鉴权配置】粘贴公钥并扫码保存（注意不是代码上传密钥）。\n\n" +
            "【临时联调小贴士】\n" +
            "如果现在只是想先在本地把包跑起来看效果、还没走完注册，也可以直接打开【微信开发者工具】新建项目点「测试号」拿一个临时测试 AppID 填进第 1 步（第 3 步点“暂不拆 WASM”跳过即可直接运行；等正式小游戏 AppID 下来后再开第 3 步自动拆 WASM）。";

        public ABBuildGraph BoundGraph => targetGraph;
        public bool IsGuidedMode => guidedMode;
        public int CurrentWizardStep => wizardStep;

        void OnEnable()
        {
            if (localDebugPort < 1024 || localDebugPort >= 49152)
                localDebugPort = ABWeixinMiniGameSetup.GetSavedLocalCdnPort();
            if (string.IsNullOrEmpty(devToolsCliPath))
                devToolsCliPath = ABWeixinMiniGameSetup.DetectWeChatDevToolsCli();
            if (string.IsNullOrEmpty(wasmPemKeyPath))
                wasmPemKeyPath = ABWeixinWasmSplitter.GetSavedPemKeyPath();
            if (string.IsNullOrEmpty(customNodePath))
                customNodePath = ABWeixinWasmSplitter.GetSavedNodePath();
            if (string.IsNullOrEmpty(prodCdnUrl))
                prodCdnUrl = ABWeixinMiniGameSetup.GetSavedProdCdnUrl();
            isProductionMode = ABWeixinMiniGameSetup.GetSavedIsProdMode();

            if (targetGraph == null)
            {
                targetGraph = ABWeixinMiniGameSetup.FindExistingThreeStageGraph();
                if (targetGraph != null)
                {
                    onDemandWarnMB = targetGraph.onDemandWarnMB;
                    onDemandErrorMB = targetGraph.onDemandErrorMB;
                    blockBuildOnOversizeOnDemand = targetGraph.blockBuildOnOversizeOnDemand;
                }
            }
            PullExistingWxValues();
            RefreshWasmSummary();
            if (projExportRunning && !string.IsNullOrEmpty(activeProjPath) && Directory.Exists(activeProjPath))
            {
                if (projBuildProgress == null) projBuildProgress = new ABPlayerBuildProgress();
                EditorApplication.update -= PollProjExportProgress;
                EditorApplication.update += PollProjExportProgress;
            }
        }

        void OnDisable()
        {
            EditorApplication.delayCall -= StepAutoBuildPipeline;
            EditorApplication.update -= PollProjExportProgress;
            autoBuildInProgress = false;
            if (activeWasmRunner != null && activeWasmRunner.IsRunning)
                activeWasmRunner.Cancel();
        }

        void OnInspectorUpdate()
        {
            if ((activeWasmRunner != null && activeWasmRunner.IsRunning) || projExportRunning)
                Repaint();
        }

        [MenuItem("Tools/ResourceManager/微信小游戏三段式一键配置与联调")]
        public static ABWeixinMiniGameSetupWindow OpenMenu() => Open(null);

        public static ABWeixinMiniGameSetupWindow Open(ABBuildGraph currentGraph)
        {
            var win = GetWindow<ABWeixinMiniGameSetupWindow>(true, "微信小游戏一键出包与 WASM 分包向导", true);
            win.minSize = new Vector2(650, 560);
            win.localDebugPort = ABWeixinMiniGameSetup.GetSavedLocalCdnPort();
            win.devToolsCliPath = ABWeixinMiniGameSetup.DetectWeChatDevToolsCli();
            win.wasmPemKeyPath = ABWeixinWasmSplitter.GetSavedPemKeyPath();
            win.prodCdnUrl = ABWeixinMiniGameSetup.GetSavedProdCdnUrl();
            win.isProductionMode = ABWeixinMiniGameSetup.GetSavedIsProdMode();

            if (currentGraph != null)
            {
                win.targetGraph = currentGraph;
            }
            else if (win.targetGraph == null)
            {
                win.targetGraph = ABWeixinMiniGameSetup.FindExistingThreeStageGraph();
            }

            if (win.targetGraph != null)
            {
                win.onDemandWarnMB = win.targetGraph.onDemandWarnMB;
                win.onDemandErrorMB = win.targetGraph.onDemandErrorMB;
                win.blockBuildOnOversizeOnDemand = win.targetGraph.blockBuildOnOversizeOnDemand;
            }

            win.PullExistingWxValues();
            win.RefreshWasmSummary();
            win.Show();
            return win;
        }

        [NonSerialized] UnityEngine.Object wxConfig;

        void PullExistingWxValues()
        {
            wxConfig = ABWeixinMiniGameSetup.FindWeixinEditorConfig(out _);
            if (wxConfig != null)
            {
                var so = new SerializedObject(wxConfig);
                var proj = so.FindProperty("ProjectConf");
                if (proj != null)
                {
                    string existingCdn = (proj.FindPropertyRelative("CDN")?.stringValue ?? "").Trim();
                    if (string.IsNullOrEmpty(cdnRootUrl))
                        cdnRootUrl = existingCdn;
                    if (string.IsNullOrEmpty(prodCdnUrl) && existingCdn.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                    {
                        prodCdnUrl = existingCdn.TrimEnd('/');
                        ABWeixinMiniGameSetup.SetSavedProdCdnUrl(prodCdnUrl);
                    }
                    if (string.IsNullOrEmpty(appId))
                        appId = proj.FindPropertyRelative("Appid")?.stringValue ?? "";
                    if (string.IsNullOrEmpty(exportDestination))
                    {
                        exportDestination = proj.FindPropertyRelative("DST")?.stringValue ?? "";
                        if (string.IsNullOrWhiteSpace(exportDestination))
                            exportDestination = proj.FindPropertyRelative("relativeDST")?.stringValue ?? "";
                    }
                    var storageProp = proj.FindPropertyRelative("maxStorage");
                    if (storageProp != null && storageProp.intValue > 0)
                        maxStorageMB = storageProp.intValue;
                }
            }
            if (string.IsNullOrEmpty(cdnRootUrl))
                cdnRootUrl = "http://127.0.0.1:" + localDebugPort;
        }

        void RefreshWasmSummary()
        {
            string mgDir = CurrentMinigameDir();
            wasmSizeSummary = ABWeixinWasmSplitter.InspectSplitSizes(mgDir);
        }

        string EffectiveGuidedCdnUrl()
        {
            return isProductionMode
                ? (prodCdnUrl ?? "").Trim().TrimEnd('/')
                : ("http://127.0.0.1:" + localDebugPort);
        }

        string CurrentOutputRoot()
        {
            if (targetGraph == null) return Path.GetFullPath(Path.Combine(Application.dataPath, "../outPath"));
            try { return ABGraphBuilder.ValidateOutputRoot(targetGraph.outputRoot); }
            catch { return Path.GetFullPath(Path.Combine(Application.dataPath, "../outPath")); }
        }

        string CurrentExportDstFullPath()
        {
            return !string.IsNullOrWhiteSpace(exportDestination)
                ? (Path.IsPathRooted(exportDestination)
                    ? Path.GetFullPath(exportDestination)
                    : Path.GetFullPath(Path.Combine(Application.dataPath, "..", exportDestination)))
                : ABWeixinMiniGameSetup.ResolveWxExportDestination();
        }

        string CurrentMinigameDir()
        {
            string dst = CurrentExportDstFullPath();
            return string.IsNullOrEmpty(dst) ? "" : Path.Combine(dst, "minigame");
        }

        bool IsBusyRunningTask => autoBuildInProgress || projExportRunning || (activeWasmRunner != null && activeWasmRunner.IsRunning);

        void OnGUI()
        {
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                GUILayout.Label(
                    guidedMode
                        ? "微信小游戏 · 四步引导式一键出包与 WASM 自动分包"
                        : "微信小游戏 · 三段式 AB + 转换插件 + 开发者工具（高级总览）",
                    EditorStyles.boldLabel);
                GUILayout.FlexibleSpace();
                using (new EditorGUI.DisabledScope(IsBusyRunningTask))
                {
                    if (GUILayout.Button(guidedMode ? "切换到高级总览" : "← 返回分步引导", EditorStyles.toolbarButton, GUILayout.Width(116)))
                    {
                        guidedMode = !guidedMode;
                        GUIUtility.ExitGUI();
                    }
                }
            }

            scroll = EditorGUILayout.BeginScrollView(scroll);
            if (guidedMode)
                DrawGuidedWizardGUI();
            else
                DrawAdvancedOverviewGUI();
            EditorGUILayout.EndScrollView();
        }

        // =====================================================================
        // 分步引导模式（单页一次只聚焦当前步骤，完成一步自动进入下一步）
        // =====================================================================
        void DrawGuidedWizardGUI()
        {
            EditorGUILayout.Space(6);
            DrawWizardStepBar();
            EditorGUILayout.Space(6);

            // 已完成的前置步骤折叠为单行摘要，绝不把整页参数同时堆在屏幕上
            if (wizardStep > 1)
                DrawCollapsedStep1Summary();
            if (wizardStep > 2)
                DrawCollapsedStep2Summary();
            if (wizardStep > 3)
                DrawCollapsedStep3Summary();

            EditorGUILayout.Space(4);
            switch (Mathf.Clamp(wizardStep, 1, 4))
            {
                case 1: DrawWizardStep1(); break;
                case 2: DrawWizardStep2(); break;
                case 3: DrawWizardStep3(); break;
                case 4: DrawWizardStep4(); break;
            }
        }

        void DrawWizardStepBar()
        {
            string[] titles =
            {
                "① 选择模式与信息",
                "② 自动构建与导出",
                "③ WASM 收集与拆分",
                "④ 完成与交付"
            };

            using (new EditorGUILayout.HorizontalScope())
            {
                for (int i = 0; i < titles.Length; i++)
                {
                    int stepNum = i + 1;
                    bool isDone = wizardStep > stepNum || (stepNum == titles.Length && wizardStep == stepNum);
                    bool isCurrent = wizardStep == stepNum;

                    Color oldBg = GUI.backgroundColor;
                    if (isCurrent)
                        GUI.backgroundColor = new Color(0.28f, 0.72f, 0.48f, 1f);
                    else if (isDone)
                        GUI.backgroundColor = new Color(0.55f, 0.85f, 0.65f, 1f);
                    else
                        GUI.backgroundColor = new Color(0.75f, 0.75f, 0.75f, 1f);

                    string text = isDone ? ("✓ " + titles[i]) : titles[i];
                    var style = new GUIStyle(GUI.skin.box)
                    {
                        alignment = TextAnchor.MiddleCenter,
                        fontStyle = isCurrent ? FontStyle.Bold : FontStyle.Normal,
                        fixedHeight = 28
                    };
                    style.normal.textColor = EditorGUIUtility.isProSkin
                        ? (isCurrent || isDone ? Color.white : new Color(0.75f, 0.75f, 0.75f))
                        : Color.black;

                    GUILayout.Box(text, style, GUILayout.ExpandWidth(true));
                    GUI.backgroundColor = oldBg;
                }
            }
        }

        void DrawCollapsedStep1Summary()
        {
            using (new EditorGUILayout.HorizontalScope(EditorStyles.helpBox))
            {
                string modeLabel = isProductionMode
                    ? ("🚀 正式发布  |  CDN: " + EffectiveGuidedCdnUrl())
                    : ("🛠 本地联调测试  |  内置 CDN: " + EffectiveGuidedCdnUrl());
                EditorGUILayout.LabelField("✓ 第 1 步：" + modeLabel + "  |  AppID: " + appId, EditorStyles.miniLabel);
                using (new EditorGUI.DisabledScope(IsBusyRunningTask))
                {
                    if (GUILayout.Button("返回修改", GUILayout.Width(68)))
                    {
                        wizardStep = 1;
                        GUIUtility.ExitGUI();
                    }
                }
            }
        }

        void DrawCollapsedStep2Summary()
        {
            using (new EditorGUILayout.HorizontalScope(EditorStyles.helpBox))
            {
                string summary = builtBundleCount > 0
                    ? string.Format("✓ 第 2 步：已自动构建 {0} 个三段式 AB、导出微信小游戏并合并 {1} 个首包文件至 outPath", builtBundleCount, mergedWebglCount)
                    : "✓ 第 2 步：复用当前已导出的微信小游戏工程 (" + CurrentMinigameDir() + ")";
                EditorGUILayout.LabelField(summary, EditorStyles.miniLabel);
                using (new EditorGUI.DisabledScope(IsBusyRunningTask))
                {
                    if (GUILayout.Button("重新出包", GUILayout.Width(68)))
                    {
                        StartGuidedStep2Pipeline();
                        GUIUtility.ExitGUI();
                    }
                }
            }
        }

        void DrawCollapsedStep3Summary()
        {
            using (new EditorGUILayout.HorizontalScope(EditorStyles.helpBox))
            {
                string summary = skippedWasmSplit
                    ? "✓ 第 3 步：本次已跳过 WASM 拆分（整包模式）"
                    : ("✓ 第 3 步：" + (wasmSizeSummary != null ? wasmSizeSummary.FormatSummary() : "已完成 WASM 拆分"));
                EditorGUILayout.LabelField(summary, EditorStyles.miniLabel);
                using (new EditorGUI.DisabledScope(IsBusyRunningTask))
                {
                    if (GUILayout.Button("返回重拆", GUILayout.Width(68)))
                    {
                        wizardStep = 3;
                        GUIUtility.ExitGUI();
                    }
                }
            }
        }

        // 仅影响本机当前工程的出包流程，两个工程独立保存。
        static bool ForceVConsoleOff
        {
            get => EditorPrefs.GetBool("ABGraph.Weixin.ForceVConsoleOff." + Application.dataPath, false);
            set => EditorPrefs.SetBool("ABGraph.Weixin.ForceVConsoleOff." + Application.dataPath, value);
        }

        static string[] ResolutionLabels(string defaultLabel) =>
            ABWeixinMiniGameSetup.ShortEdges.Select(edge => edge == 0 ? defaultLabel : edge + "P").ToArray();
        static readonly string[] IosResolutions = ResolutionLabels("沿用微信设置");
        static readonly string[] AndroidResolutions = ResolutionLabels("原生");
        static readonly string[] AndroidFrameRates = { "60 FPS（推荐）", "30 FPS" };
        static string IosResolutionKey => "ABGraph.Weixin.IosShortEdge." + Application.dataPath;
        static string AndroidResolutionKey => "ABGraph.Weixin.AndroidShortEdge." + Application.dataPath;
        static string FrameRateKey => "ABGraph.Weixin.AndroidFps." + Application.dataPath;
        static int ResolutionIndex(string key) =>
            Math.Max(0, Array.IndexOf(ABWeixinMiniGameSetup.ShortEdges, EditorPrefs.GetInt(key, 0)));
        static int ShortEdge(string key) => ABWeixinMiniGameSetup.ShortEdges[ResolutionIndex(key)];
        static int AndroidFps => EditorPrefs.GetInt(FrameRateKey, 60) == 30 ? 30 : 60;

        static void ApplyStartupSettings(string dir) =>
            ABWeixinMiniGameSetup.ApplyStartupSettings(dir, ForceVConsoleOff, ShortEdge(AndroidResolutionKey),
                AndroidFps, ShortEdge(IosResolutionKey));

        [SerializeField] bool showCommonSettings = true;
        [SerializeField] bool showIosSettings = true;
        [SerializeField] bool showAndroidSettings = true;

        void DrawWeixinBuildSettings()
        {
            EditorGUILayout.Space(4);
            EditorGUILayout.LabelField("微信小游戏设置（重新导出后生效）", EditorStyles.boldLabel);
            using (var so = wxConfig != null ? new SerializedObject(wxConfig) : null)
            {
                var options = so != null ? new WxBuildOptions(so) : default;
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    showCommonSettings = EditorGUILayout.Foldout(showCommonSettings, "通用", true, EditorStyles.foldoutHeader);
                    if (showCommonSettings)
                        using (new EditorGUI.DisabledScope(IsBusyRunningTask))
                            DrawCommonSettings(so, options);
                }

                EditorGUILayout.Space(4);
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    showIosSettings = EditorGUILayout.Foldout(showIosSettings, "iOS", true, EditorStyles.foldoutHeader);
                    if (showIosSettings)
                        using (new EditorGUI.DisabledScope(IsBusyRunningTask))
                            DrawIosSettings(so, options);
                }

                EditorGUILayout.Space(4);
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    showAndroidSettings = EditorGUILayout.Foldout(showAndroidSettings, "Android", true, EditorStyles.foldoutHeader);
                    if (showAndroidSettings)
                        using (new EditorGUI.DisabledScope(IsBusyRunningTask))
                            DrawAndroidSettings();
                }
            }
        }

        void DrawCommonSettings(SerializedObject so, WxBuildOptions options)
        {
#if TUANJIE_1_9_OR_NEWER
            bool enabled = PlayerSettings.MiniGame.simdSupport;
            bool next = ABFieldHelp.Toggle("WASM SIMD", enabled,
                "默认关闭。Android 与 iOS 共用这一编译选项。修改后请重新导出小游戏，再进行 WASM 分包。");
            if (next != enabled && !IsBusyRunningTask)
            {
                PlayerSettings.MiniGame.simdSupport = next;
                enabled = PlayerSettings.MiniGame.simdSupport;
            }
            EditorGUILayout.HelpBox("开启 SIMD 可能导致 iOS 启动黑屏，已在 iPhone 11 微信普通模式复现。建议保持关闭。",
                enabled ? MessageType.Warning : MessageType.Info);
#endif
            if (options.HasGlx)
            {
                bool glx = ABFieldHelp.Toggle("EmscriptenGLX", options.glx.boolValue,
                    "适用于 Android 和 iOS 高性能+，基础库需 ≥ 3.8.12。不支持的环境回退到 WebGL。与 Metal 同开时，符合条件的 iOS 优先使用 Metal。修改后需重新导出并分包。");
                if (glx != options.glx.boolValue && !IsBusyRunningTask)
                {
                    options.glx.boolValue = glx;
                    so.ApplyModifiedProperties();
                    AssetDatabase.SaveAssetIfDirty(wxConfig);
                }
            }

            EditorGUILayout.Space(4);
            EditorGUILayout.LabelField("调试", EditorStyles.miniBoldLabel);
            if (!options.DebugValid)
            {
                EditorGUILayout.HelpBox("当前微信 SDK 的调试选项不完整，请检查 MiniGameConfig。", MessageType.Warning);
                return;
            }

            bool forceOff = ForceVConsoleOff;
            bool nextForceOff = ABFieldHelp.Toggle("强制关闭微信 vConsole", forceOff,
                "勾选后，小游戏启动时调用 wx.setEnableDebug 关闭客户端调试。取消勾选保留手机当前状态，不主动打开调试。仅本机本工程生效。");
            if (forceOff != nextForceOff) ForceVConsoleOff = nextForceOff;
            EditorGUI.BeginChangeCheck();
            bool dev = ABFieldHelp.Toggle("开发调试包", options.development.boolValue,
                "Development Build 会启用开发构建和调试代码，可能增加包体和运行开销。正式发布建议关闭。");
            bool connect;
            using (new EditorGUI.DisabledScope(!dev))
                connect = ABFieldHelp.Toggle("自动连接 Profiler", dev && options.profiler.boolValue,
                    "开发包启动后尝试连接团结 Profiler。关闭开发调试包会同时关闭此项。");
            bool stats = ABFieldHelp.Toggle("显示性能面板", options.stats.boolValue, "在小游戏中显示微信 SDK 性能面板。");
            bool modal = ABFieldHelp.Toggle("显示优化建议弹窗", options.modal.boolValue, "允许微信 SDK 在启动时弹出优化建议。");
            if (EditorGUI.EndChangeCheck() && !IsBusyRunningTask)
            {
                options.development.boolValue = dev;
                options.profiler.boolValue = dev && connect;
                options.stats.boolValue = stats;
                options.modal.boolValue = modal;
                so.ApplyModifiedProperties();
                AssetDatabase.SaveAssetIfDirty(wxConfig);
            }
            if (isProductionMode && (dev || stats || modal))
                EditorGUILayout.HelpBox("当前启用了微信调试选项，正式发布前请确认。", MessageType.Warning);
        }

        void DrawIosSettings(SerializedObject so, WxBuildOptions options)
        {
            if (options.HasIosRendering)
            {
                EditorGUI.BeginChangeCheck();
                bool plus = ABFieldHelp.Toggle("iOS 高性能 +", options.iosPlus.boolValue,
                    "基础高性能模式由微信 SDK 默认开启。高性能 + 可改善渲染兼容性，降低 WebContent 内存占用。关闭此项会同时关闭 Metal。");
                bool metal;
                // SDK 面板可能单独开启 Metal，此时允许在这里取消勾选。
                using (new EditorGUI.DisabledScope(!plus && !options.iosMetal.boolValue))
                    metal = ABFieldHelp.Toggle("iOS Metal (Preview预览)", options.iosMetal.boolValue,
                        "需要高性能+、微信 ≥ 8.0.63、基础库 ≥ 3.10.0。可与 EmscriptenGLX 同开。重新导出后请在 iOS 真机验证。");
                if (EditorGUI.EndChangeCheck() && !IsBusyRunningTask)
                {
                    options.SetIosRendering(plus, metal);
                    so.ApplyModifiedProperties();
                    AssetDatabase.SaveAssetIfDirty(wxConfig);
                }
                if (!plus && options.iosMetal.boolValue)
                    EditorGUILayout.HelpBox("微信 SDK 单独开启了 Metal。请开启高性能 + 或关闭 Metal 后再导出。", MessageType.Warning);
            }
            else
                EditorGUILayout.HelpBox("当前微信 SDK 缺少 iOS 高性能 + 或 Metal 选项。", MessageType.Info);

            DrawResolution(IosResolutionKey, IosResolutions,
                "仅限微信 iOS。沿用微信设置时保留 SDK 像素比。其他档位按画布短边限制像素，UI 也会受影响。");
        }

        void DrawResolution(string key, string[] labels, string help)
        {
            EditorGUILayout.LabelField("仅本机当前工程，其他平台沿用原有设置", EditorStyles.miniLabel);
            int index = ResolutionIndex(key);
            int selection = ABFieldHelp.Popup("渲染分辨率", index, labels, help);
            if (!IsBusyRunningTask && selection != index)
                EditorPrefs.SetInt(key, ABWeixinMiniGameSetup.ShortEdges[selection]);
        }

        void DrawAndroidSettings()
        {
            DrawResolution(AndroidResolutionKey, AndroidResolutions,
                "仅限微信 Android。按屏幕短边限制渲染像素，保持比例，不放大低分辨率设备。原生保留微信默认像素比。");
            int rateIndex = AndroidFps == 60 ? 0 : 1;
            int rate = ABFieldHelp.Popup("目标帧率", rateIndex, AndroidFrameRates,
                "默认以 60 FPS 为目标。30 FPS 可用于降低发热，实际帧率取决于设备和场景负载。");
            if (!IsBusyRunningTask && rate != rateIndex) EditorPrefs.SetInt(FrameRateKey, rate == 0 ? 60 : 30);
        }

        // 与微信插件面板共用 MiniGameConfig，避免窗口另存一套设置。
        readonly struct WxBuildOptions
        {
            public readonly SerializedProperty development, profiler, stats, modal;
            public readonly SerializedProperty glx, iosPlus, iosMetal;
            public WxBuildOptions(SerializedObject so)
            {
                var compile = so.FindProperty("CompileOptions");
                glx = compile?.FindPropertyRelative("enableEmscriptenGLX");
                iosPlus = compile?.FindPropertyRelative("enableIOSPerformancePlus");
                iosMetal = compile?.FindPropertyRelative("enableiOSMetal");
                development = compile?.FindPropertyRelative("DevelopBuild");
                profiler = compile?.FindPropertyRelative("AutoProfile");
                stats = compile?.FindPropertyRelative("enableProfileStats");
                modal = compile?.FindPropertyRelative("showMonitorSuggestModal");
            }

            public bool HasGlx => glx?.propertyType == SerializedPropertyType.Boolean;

            public bool HasIosRendering => iosPlus?.propertyType == SerializedPropertyType.Boolean
                && iosMetal?.propertyType == SerializedPropertyType.Boolean;

            public void SetIosRendering(bool plus, bool metal)
            {
                iosPlus.boolValue = plus;
                iosMetal.boolValue = plus && metal;
            }

            public bool DebugValid => development?.propertyType == SerializedPropertyType.Boolean
                && profiler?.propertyType == SerializedPropertyType.Boolean && stats?.propertyType == SerializedPropertyType.Boolean
                && modal?.propertyType == SerializedPropertyType.Boolean;
        }

        static void SyncStagedWeixinSettings(string project)
        {
            const string displayBridge = "Assets/Plugins/WebGL/WxDisplaySettings.jslib";
            if (File.Exists(displayBridge) && !File.Exists(Path.Combine(project, displayBridge)))
                throw new InvalidOperationException("旧 Proj 缺少 Android 帧率桥，请从头完整执行第 2 步生成新 Proj。之后即可复用。");
            var config = ABWeixinMiniGameSetup.FindWeixinEditorConfig(out string assetPath);
            if (config == null || !assetPath.StartsWith("Assets/", StringComparison.Ordinal) || assetPath.Contains(".."))
                throw new InvalidOperationException("无法定位微信 MiniGameConfig，请检查微信插件配置。");
            using (var so = new SerializedObject(config))
            {
                var options = new WxBuildOptions(so);
                if (!options.DebugValid)
                    throw new InvalidOperationException("无法确认微信调试选项，请检查 MiniGameConfig。");
                bool dev = options.development.boolValue;
                var flags = new List<(string key, bool enabled)>
                {
                    (options.development.name, dev), (options.profiler.name, dev && options.profiler.boolValue),
                    (options.stats.name, options.stats.boolValue), (options.modal.name, options.modal.boolValue)
                };
                if (options.HasGlx) flags.Add((options.glx.name, options.glx.boolValue));
                if (options.HasIosRendering)
                {
                    if (options.iosMetal.boolValue && !options.iosPlus.boolValue)
                        throw new InvalidOperationException("iOS Metal 需要 iOS 高性能 +。请在向导中开启高性能 + 或关闭 Metal。");
                    flags.Add((options.iosPlus.name, options.iosPlus.boolValue));
                    flags.Add((options.iosMetal.name, options.iosMetal.boolValue));
                }
                SyncStagedFlags(Path.Combine(project, assetPath), "  CompileOptions", flags.ToArray());
            }
#if TUANJIE_1_9_OR_NEWER
            SyncStagedFlags(Path.Combine(project, "ProjectSettings", "ProjectSettings.asset"), "PlayerSettings",
                ("weixinMiniGameSIMDSupport", PlayerSettings.MiniGame.simdSupport));
#endif
        }

        // 复用 Proj 时不会重新复制配置。先校验整组，再只写变化的 0/1，保留 BOM、换行和其余设置。
        static void SyncStagedFlags(string path, string section, params (string key, bool enabled)[] flags)
        {
            ABProjectPublisher.NoLinks(path);
            var utf8 = new UTF8Encoding(false, true);
            using (var file = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            using (var reader = new BinaryReader(file))
            {
                string yaml = utf8.GetString(reader.ReadBytes(checked((int)file.Length)));
                string indent = new string(' ', section.Length - section.TrimStart().Length + 2);
                var sections = Regex.Matches(yaml, @"(?m)^" + Regex.Escape(section) + @":\r?\n((?:" + indent + @".*(?:\n|\z))*)");
                if (sections.Count != 1)
                    throw new InvalidOperationException("无法确认配置段 " + section + "，请重新生成 outPath/Proj。");
                var block = sections[0].Groups[1];
                var changes = new List<(int offset, byte value)>();
                foreach (var flag in flags)
                {
                    var matches = Regex.Matches(block.Value, @"(?m)^" + indent + Regex.Escape(flag.key) + @": ([01])\r?$");
                    if (matches.Count != 1)
                        throw new InvalidOperationException("无法确认配置项 " + flag.key + "，请重新生成 outPath/Proj。");
                    var value = matches[0].Groups[1];
                    char desired = flag.enabled ? '1' : '0';
                    if (value.Value[0] != desired)
                        changes.Add((utf8.GetByteCount(yaml.Substring(0, block.Index + value.Index)), (byte)desired));
                }
                foreach (var change in changes)
                {
                    file.Position = change.offset;
                    file.WriteByte(change.value);
                }
            }
        }

        void DrawWizardStep1()
        {
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField("第一步：选择本次用途并确认 3 项基础信息", EditorStyles.boldLabel);
                EditorGUILayout.Space(4);

                // 1. 选择本地联调 vs 正式发布
                EditorGUILayout.LabelField("1. 本次打包用于：", EditorStyles.miniBoldLabel);
                using (new EditorGUILayout.HorizontalScope())
                {
                    Color oldBg = GUI.backgroundColor;

                    GUI.backgroundColor = !isProductionMode ? new Color(0.28f, 0.72f, 0.48f, 1f) : oldBg;
                    if (GUILayout.Button(!isProductionMode ? "✓ 🛠 本地联调测试（内置本地 CDN）" : "🛠 本地联调测试（内置本地 CDN）", GUILayout.Height(34)))
                    {
                        isProductionMode = false;
                        ABWeixinMiniGameSetup.SetSavedIsProdMode(false);
                        step1ValidationError = "";
                    }

                    GUI.backgroundColor = isProductionMode ? new Color(0.25f, 0.58f, 0.92f, 1f) : oldBg;
                    if (GUILayout.Button(isProductionMode ? "✓ 🚀 正式 / 体验版发布（线上 HTTPS CDN）" : "🚀 正式 / 体验版发布（线上 HTTPS CDN）", GUILayout.Height(34)))
                    {
                        isProductionMode = true;
                        ABWeixinMiniGameSetup.SetSavedIsProdMode(true);
                        step1ValidationError = "";
                    }

                    GUI.backgroundColor = oldBg;
                }

                EditorGUILayout.Space(4);
                if (!isProductionMode)
                {
                    EditorGUILayout.HelpBox(
                        "本地联调模式：无需填写 CDN 地址！点击下一步后会自动启动内置本地 HTTP 测试服（http://127.0.0.1:" + localDebugPort +
                        " -> 托管工程相对目录 outPath），自动同步入口场景 Main.scene，并自动为您关闭微信开发者工具域名校验。",
                        MessageType.None);
                }
                else
                {
                    EditorGUI.BeginChangeCheck();
                    prodCdnUrl = ABFieldHelp.TextField(
                        "正式 HTTPS CDN 根地址",
                        prodCdnUrl,
                        "线上正式 / 体验版使用的 HTTPS 资源根地址（不带末尾斜杠与版本号，需已在微信公众平台配置到 request 与 downloadFile 合法域名）：\n" +
                        "• 例如：https://cdn.example.com/game_wx\n" +
                        "• 出包完成后只需将 outPath/ 下的顶层 version.txt + ab/ 目录（以及重导代码时的 *.webgl.data.unityweb.bin.*）上传到该地址下即可。");
                    if (EditorGUI.EndChangeCheck())
                    {
                        ABWeixinMiniGameSetup.SetSavedProdCdnUrl(prodCdnUrl);
                        step1ValidationError = "";
                    }
                }

                EditorGUILayout.Space(6);
                EditorGUILayout.LabelField("2. 基础工程信息（填一次自动记住）：", EditorStyles.miniBoldLabel);

                EditorGUI.BeginChangeCheck();
                targetGraph = (ABBuildGraph)ABFieldHelp.ObjectField(
                    "目标打包配置",
                    targetGraph,
                    typeof(ABBuildGraph),
                    false,
                    "工程唯一的微信小游戏三段式 AB 节点图（首包输出 / 二次下载输出 / 边玩边下输出）。向导已自动识别并绑定工程现有配置资产；若留空则点击下一步时自动生成。");
                if (EditorGUI.EndChangeCheck() && targetGraph != null)
                {
                    onDemandWarnMB = targetGraph.onDemandWarnMB;
                    onDemandErrorMB = targetGraph.onDemandErrorMB;
                    blockBuildOnOversizeOnDemand = targetGraph.blockBuildOnOversizeOnDemand;
                }

                EditorGUI.BeginChangeCheck();
                appId = ABFieldHelp.TextField(
                    "微信小游戏 AppID",
                    appId,
                    WeixinAppIdHelpText);
                if (EditorGUI.EndChangeCheck())
                    step1ValidationError = "";

                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUI.BeginChangeCheck();
                    exportDestination = EditorGUILayout.TextField("小游戏导出目录 (DST)", exportDestination);
                    if (EditorGUI.EndChangeCheck())
                        step1ValidationError = "";

                    if (string.IsNullOrWhiteSpace(exportDestination))
                    {
                        if (GUILayout.Button("默认 wxbuild", GUILayout.Width(86)))
                        {
                            exportDestination = "wxbuild";
                            step1ValidationError = "";
                        }
                    }
                    if (GUILayout.Button("选择…", GUILayout.Width(58)))
                    {
                        string picked = EditorUtility.OpenFolderPanel("选择微信小游戏导出目录", Application.dataPath, "wxbuild");
                        if (!string.IsNullOrEmpty(picked))
                        {
                            exportDestination = picked;
                            step1ValidationError = "";
                        }
                    }
                    ABFieldHelp.Button(
                        "小游戏导出目录 (DST)",
                        "微信转换插件导出的目标目录（支持填相对工程根目录的文件夹名如 wxbuild，也支持绝对路径）：\n" +
                        "• <DST>/minigame：供微信开发者工具打开的小游戏代码包（WASM 首包与二次下载子包就在这里拆分）；\n" +
                        "• <DST>/webgl：首包数据文件会自动合并进 outPath/。");
                }

                DrawWeixinBuildSettings();

                // 平台未切到 WeixinMiniGame 时醒目提示一键切换
                if (ABBuildGraph.TryResolveWeixinBuildTarget(out var wxTarget) && EditorUserBuildSettings.activeBuildTarget != wxTarget)
                {
                    EditorGUILayout.Space(4);
                    using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                    {
                        EditorGUILayout.HelpBox("当前工程活动平台为 " + EditorUserBuildSettings.activeBuildTarget + "，出小游戏包前需要先切换到 WeixinMiniGame 平台。", MessageType.Warning);
                        if (GUILayout.Button("⚡ 一键切换到 WeixinMiniGame 平台", GUILayout.Height(26)))
                        {
                            EditorApplication.delayCall += () =>
                                EditorUserBuildSettings.SwitchActiveBuildTargetAsync(BuildPipeline.GetBuildTargetGroup(wxTarget), wxTarget);
                        }
                    }
                }

                // 低频高级参数默认收起
                EditorGUILayout.Space(4);
                showStep1Advanced = EditorGUILayout.Foldout(showStep1Advanced, "高级参数（端口 / 缓存上限 / 边玩边下阈值，一般保持默认即可）", true);
                if (showStep1Advanced)
                {
                    using (new EditorGUI.IndentLevelScope())
                    {
                        if (!isProductionMode)
                        {
                            using (new EditorGUILayout.HorizontalScope())
                            {
                                localDebugPort = Mathf.Clamp(EditorGUILayout.IntField("本地联调 CDN 端口", localDebugPort), 1024, 65535);
                                if (localDebugPort != ABWeixinMiniGameSetup.DefaultLocalCdnPort && GUILayout.Button("恢复 8188", GUILayout.Width(74)))
                                    localDebugPort = ABWeixinMiniGameSetup.DefaultLocalCdnPort;
                            }
                        }
                        maxStorageMB = Mathf.Clamp(ABFieldHelp.IntField("本地缓存上限 (MB)", maxStorageMB, "微信小游戏本地 __GAME_FILE_CACHE 最大缓存配额（默认推荐 200 MB）。"), 50, 1024);
                        syncFirstPackagePreload = ABFieldHelp.Toggle("首包联动微信封面预加载", syncFirstPackagePreload, PreloadHelp);
                        onDemandWarnMB = Mathf.Max(0.05f, ABFieldHelp.FloatField("边玩边下告警阈值 (MiB)", onDemandWarnMB, ABHelpTexts.OnDemandWarnMB));
                        onDemandErrorMB = Mathf.Max(onDemandWarnMB, ABFieldHelp.FloatField("边玩边下严重阈值 (MiB)", onDemandErrorMB, ABHelpTexts.OnDemandErrorMB));
                        blockBuildOnOversizeOnDemand = ABFieldHelp.Toggle("超严重阈值时阻断打包", blockBuildOnOversizeOnDemand, ABHelpTexts.BlockOversizeOnDemand);
                    }
                }

                if (!string.IsNullOrEmpty(step1ValidationError))
                {
                    EditorGUILayout.Space(4);
                    EditorGUILayout.HelpBox(step1ValidationError, MessageType.Error);
                }

                EditorGUILayout.Space(8);
                Color prevBg = GUI.backgroundColor;
                GUI.backgroundColor = new Color(0.26f, 0.72f, 0.46f, 1f);
                if (GUILayout.Button("下一步：自动同步配置并开始出包 →", GUILayout.Height(38)))
                {
                    GUI.backgroundColor = prevBg;
                    if (ValidateStep1AndConfirmBuild())
                    {
                        StartGuidedStep2Pipeline();
                        GUIUtility.ExitGUI();
                    }
                }
                GUI.backgroundColor = prevBg;

                // 如果磁盘上已有导出好的 <DST>/minigame/game.js，提供快捷跳到第 3 步拆 WASM 的入口
                string existingMgDir = CurrentMinigameDir();
                if (!string.IsNullOrEmpty(existingMgDir) && File.Exists(Path.Combine(existingMgDir, "game.js")))
                {
                    EditorGUILayout.Space(2);
                    if (GUILayout.Button("检测到已有导出好的小游戏包，跳过重新构建直接去第 3 步拆 WASM →", EditorStyles.miniButton))
                    {
                        if (ValidateBasicFieldsForSkipToStep3())
                        {
                            builtBundleCount = 0;
                            mergedWebglCount = 0;
                            RefreshWasmSummary();
                            wizardStep = 3;
                            GUIUtility.ExitGUI();
                        }
                    }
                }
            }
        }

        bool ValidateBasicFieldsForSkipToStep3()
        {
            if (string.IsNullOrWhiteSpace(appId))
            {
                step1ValidationError = "请先填写微信小游戏 AppID。";
                return false;
            }
            if (isProductionMode)
            {
                string url = (prodCdnUrl ?? "").Trim();
                if (!url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                {
                    step1ValidationError = "正式 / 体验版发布模式请填写 https:// 开头的正式 CDN 根地址。";
                    return false;
                }
                ABWeixinMiniGameSetup.SetSavedProdCdnUrl(url);
            }
            step1ValidationError = "";
            return true;
        }

        bool ValidateStep1AndConfirmBuild()
        {
            if (targetGraph != null && targetGraph.deliveryMode == ABDeliveryMode.WebGLThreeStage)
            {
                step1ValidationError = "当前选中浏览器配置。请选择微信小游戏打包图。";
                return false;
            }
            if (ABBuildGraph.TryResolveWeixinBuildTarget(out var wxTarget) && EditorUserBuildSettings.activeBuildTarget != wxTarget)
            {
                if (EditorUtility.DisplayDialog(
                    "需要先切换到微信小游戏平台",
                    "当前工程平台为 " + EditorUserBuildSettings.activeBuildTarget + "，构建小游戏 AB 与转换导出需要先切换到 WeixinMiniGame。\n\n是否立即切换？（平台切换完成后再次点击下一步即可开始自动出包）",
                    "立即切换平台",
                    "取消"))
                {
                    EditorApplication.delayCall += () =>
                        EditorUserBuildSettings.SwitchActiveBuildTargetAsync(BuildPipeline.GetBuildTargetGroup(wxTarget), wxTarget);
                }
                return false;
            }

            if (!ABWeixinMiniGameSetup.TryFindWxConvertCore(out _))
            {
                step1ValidationError = "未检测到微信小游戏转换插件（WeChatWASM.WXConvertCore），请确认已导入微信小游戏 SDK。";
                return false;
            }

            if (string.IsNullOrWhiteSpace(appId))
            {
                step1ValidationError = "请先填写微信小游戏 AppID（如 wx1234567890abcdef）。";
                return false;
            }

            if (string.IsNullOrWhiteSpace(exportDestination))
            {
                step1ValidationError = "请指定小游戏导出目录 (DST)，可直接点击右侧【默认 wxbuild】一键填入。";
                return false;
            }

            if (isProductionMode)
            {
                string cleanProd = (prodCdnUrl ?? "").Trim().TrimEnd('/');
                if (!cleanProd.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                {
                    step1ValidationError = "正式 / 体验版发布模式必须填写 https:// 开头的线上正式 CDN 根地址（不能使用 127.0.0.1 本地地址）。";
                    return false;
                }
                prodCdnUrl = cleanProd;
                ABWeixinMiniGameSetup.SetSavedProdCdnUrl(prodCdnUrl);
            }

            if (targetGraph == null)
                targetGraph = ABWeixinMiniGameSetup.FindExistingThreeStageGraph();

            if (targetGraph != null && !ABBuildGraphWindow.ConfirmBuild(targetGraph))
            {
                step1ValidationError = "";
                return false;
            }

            step1ValidationError = "";
            return true;
        }

        void StartGuidedStep2Pipeline()
        {
            wizardStep = 2;
            autoBuildInProgress = true;
            projExportRunning = false;
            EditorApplication.update -= PollProjExportProgress;
            projBuildProgress = null;
            autoBuildStageIndex = 0;
            autoBuildStagePhase = 0;
            autoBuildError = "";
            builtBundleCount = 0;
            mergedWebglCount = 0;
            if (autoBuildStageStates == null || autoBuildStageStates.Length != AutoBuildStageLabels.Length)
                autoBuildStageStates = new int[AutoBuildStageLabels.Length];
            for (int i = 0; i < autoBuildStageStates.Length; i++)
                autoBuildStageStates[i] = 0;

            Repaint();
            EditorApplication.delayCall -= StepAutoBuildPipeline;
            EditorApplication.delayCall += StepAutoBuildPipeline;
        }

        // 当 outPath/Proj 已存在时，支持免重打 AB / 免重新复制 Proj，直接从 4/5 复用 Proj 继续导出微信小游戏
        void ResumeGuidedExportFromStage3()
        {
            string existingProj = Path.Combine(CurrentOutputRoot(), "Proj");
            if (!File.Exists(Path.Combine(existingProj, "ABPlayerBuildJob.json")))
            {
                // 若尚未生成过干净的 outPath/Proj，则从头执行以生成剥离 Resources 的 Proj
                StartGuidedStep2Pipeline();
                return;
            }

            wizardStep = 2;
            activeProjPath = existingProj;
            if (!isProductionMode)
            {
                if (!ABWeixinMiniGameSetup.IsLocalCdnRunning)
                    cdnRootUrl = ABWeixinMiniGameSetup.StartLocalDebugCdn(CurrentOutputRoot(), localDebugPort);
                else
                    cdnRootUrl = ABWeixinMiniGameSetup.LocalCdnUrl;
            }
            else
            {
                ABWeixinMiniGameSetup.StopLocalDebugCdn();
                cdnRootUrl = (prodCdnUrl ?? "").Trim().TrimEnd('/');
            }

            if (autoBuildStageStates == null || autoBuildStageStates.Length != AutoBuildStageLabels.Length)
                autoBuildStageStates = new int[AutoBuildStageLabels.Length];
            autoBuildStageStates[0] = 2;
            autoBuildStageStates[1] = 2;
            autoBuildStageStates[2] = 2;
            autoBuildStageStates[3] = 0;
            autoBuildStageStates[4] = 0;

            autoBuildInProgress = true;
            projExportRunning = false;
            EditorApplication.update -= PollProjExportProgress;
            autoBuildStageIndex = 3;
            autoBuildStagePhase = 0;
            autoBuildError = "";

            Repaint();
            EditorApplication.delayCall -= StepAutoBuildPipeline;
            EditorApplication.delayCall += StepAutoBuildPipeline;
        }

        void StepAutoBuildPipeline()
        {
            if (this == null || !autoBuildInProgress || projExportRunning)
                return;

            if (autoBuildStageIndex >= AutoBuildStageLabels.Length)
            {
                autoBuildInProgress = false;
                RefreshWasmSummary();
                skippedWasmSplit = false;
                waitingForFirstScreenRun = false;
                wasmStatusMessage = "";
                wasmStatusIsError = false;
                wizardStep = 3;
                Repaint();
                return;
            }

            // Phase 0：先刷新界面让当前子步骤呈现「⏳ 正在执行...」，下一帧再跑重耗时构建
            if (autoBuildStagePhase == 0)
            {
                autoBuildStageStates[autoBuildStageIndex] = 1;
                autoBuildStagePhase = 1;
                Repaint();
                EditorApplication.delayCall += StepAutoBuildPipeline;
                return;
            }

            try
            {
                bool waitingAsync = ExecuteAutoBuildStage(autoBuildStageIndex);
                if (waitingAsync)
                {
                    Repaint();
                    return;
                }
                autoBuildStageStates[autoBuildStageIndex] = 2;
                autoBuildStageIndex++;
                autoBuildStagePhase = 0;
                Repaint();
                EditorApplication.delayCall += StepAutoBuildPipeline;
            }
            catch (Exception ex)
            {
                autoBuildStageStates[autoBuildStageIndex] = -1;
                autoBuildInProgress = false;
                projExportRunning = false;
                autoBuildError = ex.Message;
                UnityEngine.Debug.LogException(ex);
                Repaint();
            }
        }

        static void SavePlayerSettingsBeforePreview()
        {
            // 团结 1.9.3 的 SaveAssetIfDirty 无法写回 PlayerSettings。避免构建 AB 时才写盘，造成预检快照失效。
            var settings = Resources.FindObjectsOfTypeAll<PlayerSettings>();
            if (!settings.Any(s => EditorUtility.IsDirty(s))) return;

            AssetDatabase.SaveAssets();
            if (settings.Any(s => EditorUtility.IsDirty(s)))
                throw new InvalidOperationException("PlayerSettings 未能保存，已停止预检。请检查项目设置文件是否可写。");
        }

        bool ExecuteAutoBuildStage(int stage)
        {
            switch (stage)
            {
                case 0:
                {
                    if (!isProductionMode)
                    {
                        string url = ABWeixinMiniGameSetup.StartLocalDebugCdn(CurrentOutputRoot(), localDebugPort);
                        cdnRootUrl = url;
                    }
                    else
                    {
                        ABWeixinMiniGameSetup.StopLocalDebugCdn();
                        cdnRootUrl = (prodCdnUrl ?? "").Trim().TrimEnd('/');
                    }
                    return false;
                }
                case 1:
                {
                    lastReport = ABWeixinMiniGameSetup.ApplyOneClickSetup(new ABWeixinMiniGameSetup.Options
                    {
                        targetGraph = targetGraph,
                        createOrLoadDefaultGraph = true,
                        cdnRootUrl = cdnRootUrl,
                        appId = appId,
                        exportDestination = exportDestination,
                        onDemandWarnMB = onDemandWarnMB,
                        onDemandErrorMB = onDemandErrorMB,
                        blockBuildOnOversizeOnDemand = blockBuildOnOversizeOnDemand,
                        maxStorageMB = maxStorageMB,
                        syncFirstPackageToWxPreload = syncFirstPackagePreload,
                        switchActiveBuildTarget = false
                    });
                    if (lastReport.graph != null)
                        targetGraph = lastReport.graph;
                    if (targetGraph == null)
                        throw new InvalidOperationException("未能创建或加载三段式 ABBuildGraph 配置资产。");
                    // 自动确保入口场景列表中包含 BuildSettings 已启用的场景（如 Assets/Main.scene）
                    if (targetGraph.playerSceneGuids == null || targetGraph.playerSceneGuids.Count == 0)
                    {
                        targetGraph.playerSceneGuids = EditorBuildSettings.scenes
                            .Where(s => s != null && s.enabled && !string.IsNullOrEmpty(s.path))
                            .Select(s => AssetDatabase.AssetPathToGUID(s.path))
                            .Where(g => !string.IsNullOrEmpty(g))
                            .Distinct()
                            .ToList();
                        EditorUtility.SetDirty(targetGraph);
                        AssetDatabase.SaveAssetIfDirty(targetGraph);
                    }
                    return false;
                }
                case 2:
                {
                    SavePlayerSettingsBeforePreview();
                    string graphAssetPath = AssetDatabase.GetAssetPath(targetGraph);
                    var copyPlan = ABProjectPublisher.Preview(targetGraph);
                    if (!copyPlan.Valid)
                        throw new ABPublishValidationException(copyPlan);
                    var built = ABGraphBuilder.Build(targetGraph, true);
                    if (targetGraph == null && !string.IsNullOrEmpty(graphAssetPath))
                        targetGraph = AssetDatabase.LoadAssetAtPath<ABBuildGraph>(graphAssetPath);
                    builtBundleCount = built.bundles != null ? built.bundles.Count : 0;
                    lastBuiltOutputRoot = built.outputRoot;
                    // 与非小游戏平台一致：生成剥离 Assets/Resources 的干净隔离发布工程 outPath/Proj
                    activeProjPath = ABProjectPublisher.StageFromBuiltBundles(targetGraph, built, replaceExistingProj: true, precomputedCopy: copyPlan);
                    return false;
                }
                case 3:
                {
                    string projPath = !string.IsNullOrEmpty(activeProjPath) ? activeProjPath : Path.Combine(CurrentOutputRoot(), "Proj");
                    if (!File.Exists(Path.Combine(projPath, "ABPlayerBuildJob.json")))
                        throw new InvalidOperationException("未找到隔离发布工程 outPath/Proj，请重新执行第 2 步。");

                    // 同步最新的绝对导出目录到 Proj/ABPlayerBuildJob.json
                    string jobFile = Path.Combine(projPath, "ABPlayerBuildJob.json");
                    var job = JsonUtility.FromJson<ABPlayerBuildJob>(File.ReadAllText(jobFile, Encoding.UTF8));
                    if (job != null)
                    {
                        if (ABPlayerBuildEntry.IsWeixinMiniGame(job.target))
                            SyncStagedWeixinSettings(projPath);
                        string dstFull = CurrentExportDstFullPath();
                        if (!string.IsNullOrEmpty(dstFull) && job.wxExportDst != dstFull)
                        {
                            job.wxExportDst = dstFull;
                            File.WriteAllText(jobFile, JsonUtility.ToJson(job, true), new UTF8Encoding(false));
                        }
                    }

                    activeProjPath = projPath;
                    projBuildProgress = new ABPlayerBuildProgress();
                    ABProjectPublisher.Launch(projPath);
                    projExportRunning = true;
                    nextProjPollTime = 0;
                    EditorApplication.update -= PollProjExportProgress;
                    EditorApplication.update += PollProjExportProgress;
                    return true;
                }
                case 4:
                {
                    string dst = CurrentExportDstFullPath();
                    string outRoot = !string.IsNullOrEmpty(lastBuiltOutputRoot) ? lastBuiltOutputRoot : CurrentOutputRoot();
                    mergedWebglCount = ABWeixinMiniGameSetup.MergeWxWebGlDataIntoCdnRoot(dst, outRoot);
                    if (syncFirstPackagePreload)
                        ABWeixinMiniGameSetup.InjectPreloadDataListIntoGameJs(CurrentMinigameDir(), outRoot);
                    ApplyStartupSettings(CurrentMinigameDir());
                    ABWeixinMiniGameSetup.SetMiniGameProjectUrlCheck(CurrentMinigameDir(), enableUrlCheck: isProductionMode);
                    return false;
                }
            }
            return false;
        }

        void PollProjExportProgress()
        {
            if (this == null || !projExportRunning)
            {
                EditorApplication.update -= PollProjExportProgress;
                return;
            }
            double now = EditorApplication.timeSinceStartup;
            if (now < nextProjPollTime) return;
            nextProjPollTime = now + 0.4;

            if (projBuildProgress == null)
                projBuildProgress = new ABPlayerBuildProgress();

            projBuildProgress.Refresh(activeProjPath, DateTime.UtcNow);
            Repaint();

            if (projBuildProgress.Succeeded)
            {
                EditorApplication.update -= PollProjExportProgress;
                projExportRunning = false;
                autoBuildStageStates[3] = 2;
                autoBuildStageIndex = 4;
                autoBuildStagePhase = 0;
                Repaint();
                EditorApplication.delayCall += StepAutoBuildPipeline;
            }
            else if (projBuildProgress.Failed)
            {
                EditorApplication.update -= PollProjExportProgress;
                projExportRunning = false;
                autoBuildInProgress = false;
                autoBuildStageStates[3] = -1;
                autoBuildError = projBuildProgress.Title + "\n" + projBuildProgress.Detail;
                Repaint();
            }
        }

        void CancelProjExportProcess()
        {
            EditorApplication.update -= PollProjExportProgress;
            if (projBuildProgress != null && projBuildProgress.ProcessId > 0)
            {
                try
                {
                    using (var p = Process.GetProcessById(projBuildProgress.ProcessId))
                    {
                        if (!p.HasExited) p.Kill();
                    }
                }
                catch { }
            }
            projExportRunning = false;
            autoBuildInProgress = false;
            autoBuildStageStates[3] = -1;
            autoBuildError = "已手动停止 outPath/Proj 隔离出包进程。";
            Repaint();
        }

        void DrawProjLiveProgressCard()
        {
            if (projBuildProgress == null) return;
            if (!projExportRunning && string.IsNullOrEmpty(projBuildProgress.RecentLogText) && string.IsNullOrEmpty(projBuildProgress.Detail))
                return;

            EditorGUILayout.Space(6);
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                // 子阶段进度条：启动 → 导入 → 编译 → 构建与转换 → 完成
                string[] labels = { "启动 Proj", "导入资产", "编译脚本", "构建与微信转换", "完成" };
                using (new EditorGUILayout.HorizontalScope())
                {
                    for (int i = 0; i < labels.Length; i++)
                    {
                        bool done = projBuildProgress.Succeeded || i < projBuildProgress.Step;
                        bool current = !projBuildProgress.Succeeded && i == projBuildProgress.Step && projExportRunning;
                        Color oldBg = GUI.backgroundColor;
                        if (current) GUI.backgroundColor = new Color(0.25f, 0.58f, 0.92f, 1f);
                        else if (done) GUI.backgroundColor = new Color(0.32f, 0.72f, 0.48f, 1f);
                        var st = new GUIStyle(GUI.skin.box)
                        {
                            alignment = TextAnchor.MiddleCenter,
                            fontStyle = current ? FontStyle.Bold : FontStyle.Normal,
                            fixedHeight = 22
                        };
                        GUILayout.Box((done ? "✓ " : "") + labels[i], st, GUILayout.ExpandWidth(true));
                        GUI.backgroundColor = oldBg;
                    }
                }

                string elapsed = TimeSpan.FromSeconds(projBuildProgress.ElapsedSeconds).ToString(@"mm\:ss");
                string pidText = projBuildProgress.ProcessId > 0 ? (" · PID " + projBuildProgress.ProcessId) : "";
                EditorGUILayout.LabelField(projBuildProgress.Title + "（已耗时 " + elapsed + pidText + "）", EditorStyles.boldLabel);

                if (!string.IsNullOrEmpty(projBuildProgress.Detail))
                    EditorGUILayout.LabelField("当前进度：" + projBuildProgress.Detail, EditorStyles.wordWrappedMiniLabel);

                string recent = projBuildProgress.RecentLogText;
                if (!string.IsNullOrEmpty(recent))
                {
                    EditorGUILayout.SelectableLabel(recent, EditorStyles.textArea, GUILayout.Height(130));
                }

                using (new EditorGUILayout.HorizontalScope())
                {
                    string logPath = projBuildProgress.LogFilePath;
                    if (!string.IsNullOrEmpty(logPath) && File.Exists(logPath) && GUILayout.Button("📄 打开完整 PlayerBuild.log", GUILayout.Height(24)))
                        EditorUtility.OpenWithDefaultApp(logPath);
                    if (!string.IsNullOrEmpty(activeProjPath) && Directory.Exists(activeProjPath) && GUILayout.Button("📂 打开 outPath/Proj", GUILayout.Height(24)))
                        EditorUtility.RevealInFinder(activeProjPath);
                    if (projExportRunning && GUILayout.Button("⏹ 停止 Proj 出包", GUILayout.Width(120), GUILayout.Height(24)))
                        CancelProjExportProcess();
                }
            }
        }

        void DrawWizardStep2()
        {
            if (autoBuildStageStates == null || autoBuildStageStates.Length != AutoBuildStageLabels.Length)
                autoBuildStageStates = new int[AutoBuildStageLabels.Length];

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField(
                    (autoBuildInProgress || projExportRunning) ? "第二步：正在自动构建三段式 AB 并通过 outPath/Proj 导出微信小游戏…" : "第二步：自动构建与导出结果",
                    EditorStyles.boldLabel);
                EditorGUILayout.Space(6);

                for (int i = 0; i < AutoBuildStageLabels.Length; i++)
                {
                    int state = autoBuildStageStates[i];
                    string icon = state == 2 ? "✓ " : (state == 1 ? "⏳ " : (state == -1 ? "✗ " : "○ "));
                    var style = new GUIStyle(EditorStyles.label)
                    {
                        fontStyle = state == 1 ? FontStyle.Bold : FontStyle.Normal,
                        wordWrap = true
                    };
                    EditorGUILayout.LabelField(icon + AutoBuildStageLabels[i], style);
                    EditorGUILayout.Space(2);
                }

                // 在主工程向导界面实时展示 outPath/Proj 的导入 / 编译 / 构建 / 微信转换进度与日志！
                DrawProjLiveProgressCard();

                DrawWeixinBuildSettings();
                bool hasExistingProj = File.Exists(Path.Combine(CurrentOutputRoot(), "Proj", "ABPlayerBuildJob.json"));

                if (autoBuildInProgress || projExportRunning)
                {
                    EditorGUILayout.Space(6);
                    EditorGUILayout.HelpBox("正在隔离工程 outPath/Proj 中自动执行，主编辑器保持响应，完成后将自动进入【第三步：WASM 收集与拆分】…", MessageType.Info);
                }
                else if (!string.IsNullOrEmpty(autoBuildError))
                {
                    EditorGUILayout.Space(6);
                    EditorGUILayout.HelpBox("自动出包在当前步骤中止：\n" + autoBuildError, MessageType.Error);
                    if (hasExistingProj)
                    {
                        Color prevBg = GUI.backgroundColor;
                        GUI.backgroundColor = new Color(0.26f, 0.72f, 0.46f, 1f);
                        if (GUILayout.Button("⚡ 复用已生成的 outPath/Proj 直接重试导出微信小游戏 →", GUILayout.Height(34)))
                        {
                            GUI.backgroundColor = prevBg;
                            ResumeGuidedExportFromStage3();
                            GUIUtility.ExitGUI();
                        }
                        GUI.backgroundColor = prevBg;
                        EditorGUILayout.Space(2);
                    }
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        if (GUILayout.Button("← 返回第 1 步修改配置", GUILayout.Height(28)))
                        {
                            wizardStep = 1;
                            GUIUtility.ExitGUI();
                        }
                        if (GUILayout.Button("🔄 从头完整重试第 2 步（含生成干净 outPath/Proj）", GUILayout.Height(28)))
                        {
                            StartGuidedStep2Pipeline();
                            GUIUtility.ExitGUI();
                        }
                    }
                }
                else
                {
                    // 脚本重编译或手动停留在第 2 步时的恢复入口
                    EditorGUILayout.Space(6);
                    if (hasExistingProj)
                    {
                        Color prevBg = GUI.backgroundColor;
                        GUI.backgroundColor = new Color(0.26f, 0.72f, 0.46f, 1f);
                        if (GUILayout.Button("⚡ 复用已生成的 outPath/Proj 直接导出微信小游戏 →", GUILayout.Height(34)))
                        {
                            GUI.backgroundColor = prevBg;
                            ResumeGuidedExportFromStage3();
                            GUIUtility.ExitGUI();
                        }
                        GUI.backgroundColor = prevBg;
                        EditorGUILayout.Space(2);
                    }
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        if (GUILayout.Button("← 返回第 1 步修改配置", GUILayout.Height(28)))
                        {
                            wizardStep = 1;
                            GUIUtility.ExitGUI();
                        }
                        if (GUILayout.Button("🔄 从头执行第 2 步（构建 AB + 生成干净 outPath/Proj + 导出）", GUILayout.Height(28)))
                        {
                            StartGuidedStep2Pipeline();
                            GUIUtility.ExitGUI();
                        }
                    }
                }
            }
        }

        void DrawWizardStep3()
        {
            string mgDir = CurrentMinigameDir();
            if (wasmSizeSummary == null)
                RefreshWasmSummary();

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField("第三步：WASM 首屏函数收集与自动拆分（首包 + 二次下载子包）", EditorStyles.boldLabel);
                EditorGUILayout.Space(4);

                EditorGUILayout.HelpBox(
                    "当前小游戏代码包状态：" + (wasmSizeSummary != null ? wasmSizeSummary.FormatSummary() : "待检测") + "\n" +
                    "• 拆分后：首屏启动必需的 WASM 自动保留在首包 wasmcode/，其余暂未用到的函数自动拆入二次下载子包 wasmcode1/（进游戏后后台静默加载）。",
                    MessageType.None);

                // 运行中：只展示实时进度与终端日志，不堆叠表单
                if (activeWasmRunner != null && activeWasmRunner.IsRunning)
                {
                    EditorGUILayout.Space(6);
                    EditorGUILayout.LabelField("⏳ " + activeWasmRunner.CurrentStepLabel, EditorStyles.boldLabel);
                    string recentLogs = activeWasmRunner.GetRecentLogText(16);
                    EditorGUILayout.SelectableLabel(
                        string.IsNullOrEmpty(recentLogs) ? "正在启动微信官方 wasmsplit-ci..." : recentLogs,
                        EditorStyles.textArea,
                        GUILayout.MinHeight(160));
                    EditorGUILayout.Space(4);
                    if (GUILayout.Button("⏹ 取消当前 WASM 拆分任务", GUILayout.Height(28)))
                    {
                        activeWasmRunner.Cancel();
                    }
                    return;
                }

                // 检查现代 Node.js (>= v14) 环境；仅当未自动探测到时才展示手动选择框
                string detectedNode = ABWeixinWasmSplitter.DetectModernNodeExecutable(out int nodeMajor);
                if (string.IsNullOrEmpty(detectedNode))
                {
                    EditorGUILayout.Space(4);
                    EditorGUILayout.HelpBox("未自动探测到 Node.js (需 >= v14) 运行环境，请指定本机 node.exe 路径：", MessageType.Warning);
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        EditorGUI.BeginChangeCheck();
                        customNodePath = EditorGUILayout.TextField("Node.js (node.exe)", customNodePath);
                        if (EditorGUI.EndChangeCheck())
                            ABWeixinWasmSplitter.SetSavedNodePath(customNodePath);
                        if (GUILayout.Button("浏览…", GUILayout.Width(60)))
                        {
                            string picked = EditorUtility.OpenFilePanel("选择 node.exe (v14+)", @"C:\Program Files\nodejs", "exe");
                            if (!string.IsNullOrEmpty(picked))
                            {
                                customNodePath = picked;
                                ABWeixinWasmSplitter.SetSavedNodePath(picked);
                            }
                        }
                    }
                }

                EditorGUILayout.Space(6);
                // 微信分包私钥 (.pem) 选择 + 一键生成标准 RSA 公私钥对
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUI.BeginChangeCheck();
                    wasmPemKeyPath = EditorGUILayout.TextField("微信分包私钥 (.pem)", wasmPemKeyPath);
                    if (EditorGUI.EndChangeCheck())
                    {
                        ABWeixinWasmSplitter.SetSavedPemKeyPath(wasmPemKeyPath);
                        wasmStatusIsError = false;
                    }
                    if (GUILayout.Button("选择 .pem…", GUILayout.Width(78)))
                    {
                        string picked = EditorUtility.OpenFilePanel("选择微信 Wasm 分包 CI 私钥 (.pem)", ABWeixinWasmSplitter.GetDefaultKeyDirectory(), "pem,key,*");
                        if (!string.IsNullOrEmpty(picked))
                        {
                            wasmPemKeyPath = picked;
                            ABWeixinWasmSplitter.SetSavedPemKeyPath(picked);
                            wasmStatusIsError = false;
                        }
                    }
                    if (GUILayout.Button("一键生成 RSA 公私钥", GUILayout.Width(128)))
                    {
                        GenerateWasmRsaKeyPair();
                    }
                    ABFieldHelp.Button(
                        "微信 Wasm 分包 CI 密钥 (.pem) 配置说明",
                        "注意：微信官方 WASM 代码分包 (wasmsplit-ci) 使用的是独立的 PEM 格式 RSA 公私钥对，【不是】小程序代码上传密钥 (private.<appid>.key)！\n\n" +
                        "【首次配置只需 2 步（配一次永久复用）】：\n" +
                        "1. 点击右侧【一键生成 RSA 公私钥】：工具会在工程外安全目录 Library/ABBuild/WasmSplitKeys/ 自动生成 2048 位 PEM 公私钥，自动把私钥填入本框，并把公钥自动复制到剪贴板。\n" +
                        "2. 打开微信公众平台 https://mp.weixin.qq.com/（管理员扫码登录）-> 左侧菜单【开发支持 -> 研发工具箱 -> 密钥管理 -> Wasm 分包 CI 鉴权配置】，Ctrl+V 粘贴公钥并保存即可。\n\n" +
                        "（微信出于账号安全限制，公私钥绑定需管理员在后台扫码确认，暂不开放 CLI 自动写入后台。）");
                }

                // 刚一键生成公私钥后，展示快捷复制公钥与直达微信后台按钮
                if (!string.IsNullOrEmpty(lastGeneratedPublicKeyPem))
                {
                    using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                    {
                        EditorGUILayout.LabelField("✓ 已生成标准 PEM RSA 公私钥（私钥已自动填入上方，公钥已复制到剪贴板）", EditorStyles.miniBoldLabel);
                        EditorGUILayout.LabelField("请前往微信公众平台【开发支持 → 研发工具箱 → 密钥管理 → Wasm 分包 CI 鉴权配置】粘贴保存公钥：", EditorStyles.wordWrappedMiniLabel);
                        using (new EditorGUILayout.HorizontalScope())
                        {
                            if (GUILayout.Button("📋 重新复制公钥", GUILayout.Height(24)))
                            {
                                EditorGUIUtility.systemCopyBuffer = lastGeneratedPublicKeyPem;
                                ShowNotification(new GUIContent("已复制 RSA 公钥到剪贴板"));
                            }
                            if (GUILayout.Button("👁 查看公钥全文", GUILayout.Height(24)))
                            {
                                ABFieldHelpWindow.Open("Wasm 分包 CI 公钥（复制到微信后台粘贴保存）", lastGeneratedPublicKeyPem);
                            }
                            if (GUILayout.Button("🌐 打开微信公众平台", GUILayout.Height(24)))
                            {
                                Application.OpenURL("https://mp.weixin.qq.com/");
                            }
                        }
                    }
                }

                bool hasSavedProfile = ABWeixinWasmSplitter.HasSavedFunctionProfile(appId, out _, out int savedFnCount, out _);

                EditorGUILayout.Space(6);
                if (hasSavedProfile && !forceRecollectWasm)
                {
                    // 日常一键免重采模式！
                    EditorGUILayout.HelpBox(
                        string.Format("✓ 已检测到本工程保存的首屏函数表（共 {0} 个首屏必需函数），无需重新打开微信开发者工具跑采集，可直接一键自动拆好首包与二次下载 WASM！", savedFnCount),
                        MessageType.Info);

                    Color prevBg = GUI.backgroundColor;
                    GUI.backgroundColor = new Color(0.26f, 0.72f, 0.46f, 1f);
                    if (GUILayout.Button("⚡ 一键自动拆好 WASM（首包 wasmcode + 二次下载子包 wasmcode1）→", GUILayout.Height(38)))
                    {
                        GUI.backgroundColor = prevBg;
                        LaunchAutoIncrementalWasmSplit(mgDir);
                    }
                    GUI.backgroundColor = prevBg;

                    EditorGUILayout.Space(2);
                    if (GUILayout.Button("首屏登录/主界面逻辑大改版？点此重新采集首屏函数", EditorStyles.miniButton))
                    {
                        forceRecollectWasm = true;
                        waitingForFirstScreenRun = false;
                    }
                }
                else
                {
                    // 首次采集（或主动重采）两步闭环引导
                    if (isProductionMode)
                    {
                        EditorGUILayout.HelpBox(
                            "提示：首次采集需要把小游戏跑到首屏。若线上正式 CDN 尚未上传最新 outPath 资源，建议先回第 1 步选【🛠 本地联调测试】跑完一次首屏采集（函数表会按 AppID 自动保存，之后切回正式发布即可直接一键拆分免重跑）。",
                            MessageType.Warning);
                    }

                    using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                    {
                        EditorGUILayout.LabelField("步骤 3.1：生成带采集探针的包并在微信开发者工具跑到首屏", EditorStyles.miniBoldLabel);
                        if (GUILayout.Button(
                            waitingForFirstScreenRun
                                ? "✓ 已生成采集包并拉起开发者工具（点击可重新生成采集包）"
                                : "① 一键打采集包并自动打开微信开发者工具跑首屏",
                            GUILayout.Height(32)))
                        {
                            LaunchProfileCollectionStep(mgDir);
                        }
                    }

                    EditorGUILayout.Space(4);
                    using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                    {
                        EditorGUILayout.LabelField("步骤 3.2：首屏跑完后一键归档函数表并切出正式首包 / 二次子包", EditorStyles.miniBoldLabel);
                        EditorGUILayout.LabelField(
                            "请在刚打开的微信开发者工具（或手机扫码真机预览）进入登录/主界面并停留 3~5 秒完成函数自动上报，然后点击：",
                            EditorStyles.wordWrappedMiniLabel);
                        EditorGUILayout.Space(2);

                        Color prevBg = GUI.backgroundColor;
                        if (waitingForFirstScreenRun)
                            GUI.backgroundColor = new Color(0.26f, 0.72f, 0.46f, 1f);
                        if (GUILayout.Button("② 我已跑完首屏，一键保存函数表并拆出正式首包 / 二次子包 →", GUILayout.Height(36)))
                        {
                            GUI.backgroundColor = prevBg;
                            LaunchFinishCollectionAndReleaseSplit(mgDir);
                        }
                        GUI.backgroundColor = prevBg;
                    }

                    if (hasSavedProfile && forceRecollectWasm)
                    {
                        if (GUILayout.Button("← 取消重新采集，直接复用已有首屏函数表 (" + savedFnCount + " 个函数)", EditorStyles.miniButton))
                        {
                            forceRecollectWasm = false;
                        }
                    }
                }

                if (!string.IsNullOrEmpty(wasmStatusMessage))
                {
                    EditorGUILayout.Space(4);
                    EditorGUILayout.HelpBox(wasmStatusMessage, wasmStatusIsError ? MessageType.Error : MessageType.Info);
                }

                // 失败或执行后保留最近一次 wasmsplit-ci 详细日志（只读可划选复制，不再消失）
                if (!string.IsNullOrEmpty(lastWasmLogText))
                {
                    EditorGUILayout.Space(4);
                    using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                    {
                        using (new EditorGUILayout.HorizontalScope())
                        {
                            EditorGUILayout.LabelField("最近一次 wasmsplit-ci 日志输出（只读可复制）", EditorStyles.miniBoldLabel);
                            if (GUILayout.Button("复制日志", EditorStyles.miniButton, GUILayout.Width(64)))
                            {
                                EditorGUIUtility.systemCopyBuffer = lastWasmLogText;
                                ShowNotification(new GUIContent("已复制日志"));
                            }
                            string latestLogPath = ABWeixinWasmSplitter.GetLatestPluginLogPath(mgDir);
                            if (!string.IsNullOrEmpty(latestLogPath) && GUILayout.Button("打开 latest.log", EditorStyles.miniButton, GUILayout.Width(92)))
                            {
                                EditorUtility.RevealInFinder(latestLogPath);
                            }
                        }
                        EditorGUILayout.SelectableLabel(lastWasmLogText, EditorStyles.textArea, GUILayout.Height(140));
                    }
                }

                EditorGUILayout.Space(8);
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button("← 返回第 1 步", GUILayout.Width(110), GUILayout.Height(26)))
                    {
                        wizardStep = 1;
                        GUIUtility.ExitGUI();
                    }
                    GUILayout.FlexibleSpace();
                    if (GUILayout.Button("暂不拆 WASM，直接去第 4 步运行 / 发布 →", GUILayout.Width(250), GUILayout.Height(26)))
                    {
                        if (!TryApplyStartupSettings(mgDir)) GUIUtility.ExitGUI();
                        skippedWasmSplit = true;
                        RefreshWasmSummary();
                        wizardStep = 4;
                        GUIUtility.ExitGUI();
                    }
                }
            }
        }

        void GenerateWasmRsaKeyPair()
        {
            try
            {
                ABWeixinWasmSplitter.GenerateRsaKeyPairPem(
                    appId,
                    ABWeixinWasmSplitter.GetDefaultKeyDirectory(),
                    out string privPath,
                    out string pubPath,
                    out string pubPem);

                wasmPemKeyPath = privPath;
                ABWeixinWasmSplitter.SetSavedPemKeyPath(privPath);
                lastGeneratedPublicKeyPem = pubPem;
                lastGeneratedPublicKeyPath = pubPath;
                EditorGUIUtility.systemCopyBuffer = pubPem;
                wasmStatusIsError = false;
                wasmStatusMessage =
                    "✓ 已生成标准 PEM 格式 RSA-2048 公私钥！\n" +
                    "• 私钥已自动填入并记住：" + privPath + "\n" +
                    "• 公钥已自动复制到剪贴板（同时保存在 " + pubPath + "），请点上方【🌐 打开微信公众平台】前往【开发支持 → 研发工具箱 → 密钥管理 → Wasm 分包 CI 鉴权配置】直接 Ctrl+V 粘贴并扫码保存。";
                ABFieldHelpWindow.Open("Wasm 分包 CI 公钥（已自动复制，直接去微信后台粘贴保存）", pubPem);
                Repaint();
            }
            catch (Exception ex)
            {
                wasmStatusIsError = true;
                wasmStatusMessage = "生成 RSA 公私钥失败：" + ex.Message;
            }
        }

        bool TryApplyStartupSettings(string mgDir)
        {
            try
            {
                ApplyStartupSettings(mgDir);
                return true;
            }
            catch (Exception ex)
            {
                wasmStatusIsError = true;
                wasmStatusMessage = "应用微信启动设置失败：" + ex.Message;
                Repaint();
                return false;
            }
        }

        void RecordWasmFailure(string mgDir, string msg)
        {
            string runnerLogs = activeWasmRunner != null ? activeWasmRunner.GetRecentLogText(24) : "";
            string pluginLogs = ABWeixinWasmSplitter.ReadLatestPluginLogTail(mgDir, 24);
            var sb = new StringBuilder();
            if (!string.IsNullOrWhiteSpace(runnerLogs))
                sb.AppendLine(runnerLogs.Trim());
            if (!string.IsNullOrWhiteSpace(pluginLogs))
            {
                if (sb.Length > 0) sb.AppendLine("\n--- wasmsplit-ci latest.log ---");
                sb.AppendLine(pluginLogs.Trim());
            }
            lastWasmLogText = sb.ToString().Trim();

            string hint = ABWeixinWasmSplitter.DiagnoseFailureHint(lastWasmLogText + "\n" + msg);
            wasmStatusIsError = true;
            wasmStatusMessage = string.IsNullOrEmpty(hint) ? msg : (hint + "\n\n原始返回：" + msg);
        }

        void LaunchProfileCollectionStep(string mgDir)
        {
            try
            {
                wasmStatusMessage = "";
                wasmStatusIsError = false;
                lastWasmLogText = "";
                activeWasmRunner = ABWeixinWasmSplitter.StartProfileCollectionAsync(
                    mgDir,
                    wasmPemKeyPath,
                    "profile-" + DateTime.Now.ToString("MMdd-HHmm"),
                    (ok, msg) =>
                    {
                        if (ok)
                        {
                            waitingForFirstScreenRun = true;
                            lastWasmLogText = "";
                            // 采集运行期间临时免域名校验便于直接在开发者工具跑首屏
                            ABWeixinMiniGameSetup.SetMiniGameProjectUrlCheck(mgDir, false);
                            bool opened = ABWeixinMiniGameSetup.OpenInWeChatDevTools(mgDir, out string openMsg);
                            wasmStatusIsError = !opened;
                            wasmStatusMessage = "采集包已生成。\n" + openMsg + "\n请在小游戏跑到首屏停留 3~5 秒后，点击上方【② 我已跑完首屏…】按钮。";
                        }
                        else
                        {
                            RecordWasmFailure(mgDir, msg);
                        }
                        Repaint();
                    });
            }
            catch (Exception ex)
            {
                wasmStatusIsError = true;
                wasmStatusMessage = ex.Message;
            }
        }

        void LaunchFinishCollectionAndReleaseSplit(string mgDir)
        {
            try
            {
                wasmStatusMessage = "";
                wasmStatusIsError = false;
                lastWasmLogText = "";
                activeWasmRunner = ABWeixinWasmSplitter.FinishCollectionAndSplitReleaseAsync(
                    mgDir,
                    appId,
                    wasmPemKeyPath,
                    (ok, msg) =>
                    {
                        if (ok)
                        {
                            if (syncFirstPackagePreload)
                            {
                                string outRoot = !string.IsNullOrEmpty(lastBuiltOutputRoot) ? lastBuiltOutputRoot : CurrentOutputRoot();
                                ABWeixinMiniGameSetup.InjectPreloadDataListIntoGameJs(mgDir, outRoot);
                            }
                            if (!TryApplyStartupSettings(mgDir)) return;
                            ABWeixinMiniGameSetup.SetMiniGameProjectUrlCheck(mgDir, enableUrlCheck: isProductionMode);
                            forceRecollectWasm = false;
                            waitingForFirstScreenRun = false;
                            skippedWasmSplit = false;
                            lastWasmLogText = "";
                            RefreshWasmSummary();
                            wasmStatusIsError = false;
                            wasmStatusMessage = "";
                            wizardStep = 4;
                        }
                        else
                        {
                            RecordWasmFailure(mgDir, msg);
                        }
                        Repaint();
                    });
            }
            catch (Exception ex)
            {
                wasmStatusIsError = true;
                wasmStatusMessage = ex.Message;
            }
        }

        void LaunchAutoIncrementalWasmSplit(string mgDir)
        {
            try
            {
                wasmStatusMessage = "";
                wasmStatusIsError = false;
                lastWasmLogText = "";
                activeWasmRunner = ABWeixinWasmSplitter.RunAutoIncrementalReleaseSplitAsync(
                    mgDir,
                    appId,
                    wasmPemKeyPath,
                    "release-" + DateTime.Now.ToString("MMdd-HHmm"),
                    (ok, msg) =>
                    {
                        if (ok)
                        {
                            if (syncFirstPackagePreload)
                            {
                                string outRoot = !string.IsNullOrEmpty(lastBuiltOutputRoot) ? lastBuiltOutputRoot : CurrentOutputRoot();
                                ABWeixinMiniGameSetup.InjectPreloadDataListIntoGameJs(mgDir, outRoot);
                            }
                            if (!TryApplyStartupSettings(mgDir)) return;
                            ABWeixinMiniGameSetup.SetMiniGameProjectUrlCheck(mgDir, enableUrlCheck: isProductionMode);
                            skippedWasmSplit = false;
                            lastWasmLogText = "";
                            RefreshWasmSummary();
                            wasmStatusIsError = false;
                            wasmStatusMessage = "";
                            wizardStep = 4;
                        }
                        else
                        {
                            RecordWasmFailure(mgDir, msg);
                        }
                        Repaint();
                    });
            }
            catch (Exception ex)
            {
                wasmStatusIsError = true;
                wasmStatusMessage = ex.Message;
            }
        }

        void DrawWizardStep4()
        {
            if (wasmSizeSummary == null)
                RefreshWasmSummary();

            string outRoot = CurrentOutputRoot();
            string mgDir = CurrentMinigameDir();

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField(
                    isProductionMode ? "第四步：正式 / 体验版打包与分包已完成，按下面两步上线" : "第四步：本地联调包已全部就绪，直接打开运行",
                    EditorStyles.boldLabel);
                EditorGUILayout.Space(6);

                // 产物总览卡
                EditorGUILayout.HelpBox(
                    "• 三段式 AB 与首包数据目录：" + outRoot + "（顶层 version.txt + ab/ + *.webgl.data.unityweb.bin.*）\n" +
                    "• 微信小游戏代码包目录：" + mgDir + "\n" +
                    "• WASM 分包结果：" + (wasmSizeSummary != null ? wasmSizeSummary.FormatSummary() : "就绪"),
                    MessageType.Info);

                EditorGUILayout.Space(6);
                if (!isProductionMode)
                {
                    // 本地联调专属视图
                    using (new EditorGUILayout.HorizontalScope(EditorStyles.helpBox))
                    {
                        if (ABWeixinMiniGameSetup.IsLocalCdnRunning)
                        {
                            EditorGUILayout.LabelField("✓ 内置本地 CDN 运行中：" + ABWeixinMiniGameSetup.LocalCdnUrl + "  ->  " + ABWeixinMiniGameSetup.LocalCdnRootDir);
                            if (GUILayout.Button("停止服务", GUILayout.Width(74)))
                                ABWeixinMiniGameSetup.StopLocalDebugCdn();
                        }
                        else
                        {
                            EditorGUILayout.LabelField("⚠ 内置本地 CDN 当前未启动（端口 " + localDebugPort + "）");
                            if (GUILayout.Button("立即启动本地 CDN", GUILayout.Width(124)))
                                ABWeixinMiniGameSetup.StartLocalDebugCdn(outRoot, localDebugPort);
                        }
                    }

                    using (new EditorGUILayout.HorizontalScope())
                    {
                        EditorGUI.BeginChangeCheck();
                        devToolsCliPath = EditorGUILayout.TextField("微信开发者工具 cli.bat", devToolsCliPath);
                        if (EditorGUI.EndChangeCheck())
                            ABWeixinMiniGameSetup.SetWeChatDevToolsCliPath(devToolsCliPath);
                        if (GUILayout.Button("浏览…", GUILayout.Width(58)))
                        {
                            string picked = EditorUtility.OpenFilePanel("选择微信开发者工具 cli.bat", @"C:\Program Files (x86)\Tencent", "bat");
                            if (!string.IsNullOrEmpty(picked))
                            {
                                devToolsCliPath = picked;
                                ABWeixinMiniGameSetup.SetWeChatDevToolsCliPath(picked);
                            }
                        }
                    }

                    EditorGUILayout.Space(6);
                    Color prevBg = GUI.backgroundColor;
                    GUI.backgroundColor = new Color(0.26f, 0.72f, 0.46f, 1f);
                    if (GUILayout.Button("📱 用微信开发者工具打开直接运行", GUILayout.Height(40)))
                    {
                        GUI.backgroundColor = prevBg;
                        if (!ABWeixinMiniGameSetup.IsLocalCdnRunning)
                        {
                            try { ABWeixinMiniGameSetup.StartLocalDebugCdn(outRoot, localDebugPort); }
                            catch { }
                        }
                        ABWeixinMiniGameSetup.OpenInWeChatDevTools(mgDir, out workflowStatus);
                    }
                    GUI.backgroundColor = prevBg;
                }
                else
                {
                    // 正式 / 体验版发布专属视图
                    EditorGUILayout.HelpBox(
                        "【正式 / 体验版两步交付清单】\n" +
                        "1. 上传 CDN 资源（目标根地址：" + EffectiveGuidedCdnUrl() + "）：\n" +
                        "   只需将 outPath 目录下的顶层 version.txt + ab/ 文件夹 + *.webgl.data.unityweb.bin.* 上传到 CDN 根目录（不需要任何 <版本号>/ 子目录，也不要上传 .manifest_* 隐藏目录）。\n" +
                        "2. 上传微信小游戏代码包：\n" +
                        "   点击下方按钮打开微信开发者工具（首包 wasmcode 与二次下载子包 wasmcode1 已配置就绪，urlCheck 已恢复开启），在开发者工具右上角点击【上传】提审。",
                        MessageType.None);

                    using (new EditorGUILayout.HorizontalScope())
                    {
                        EditorGUI.BeginChangeCheck();
                        devToolsCliPath = EditorGUILayout.TextField("微信开发者工具 cli.bat", devToolsCliPath);
                        if (EditorGUI.EndChangeCheck())
                            ABWeixinMiniGameSetup.SetWeChatDevToolsCliPath(devToolsCliPath);
                        if (GUILayout.Button("浏览…", GUILayout.Width(58)))
                        {
                            string picked = EditorUtility.OpenFilePanel("选择微信开发者工具 cli.bat", @"C:\Program Files (x86)\Tencent", "bat");
                            if (!string.IsNullOrEmpty(picked))
                            {
                                devToolsCliPath = picked;
                                ABWeixinMiniGameSetup.SetWeChatDevToolsCliPath(picked);
                            }
                        }
                    }

                    EditorGUILayout.Space(6);
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        if (GUILayout.Button("📂 1. 打开待上传 CDN 目录 (outPath)", GUILayout.Height(38)))
                        {
                            if (Directory.Exists(outRoot))
                                EditorUtility.RevealInFinder(outRoot);
                        }

                        Color prevBg = GUI.backgroundColor;
                        GUI.backgroundColor = new Color(0.25f, 0.58f, 0.92f, 1f);
                        if (GUILayout.Button("📱 2. 打开微信开发者工具上传代码包", GUILayout.Height(38)))
                        {
                            GUI.backgroundColor = prevBg;
                            ABWeixinMiniGameSetup.OpenInWeChatDevTools(mgDir, out workflowStatus);
                        }
                        GUI.backgroundColor = prevBg;
                    }
                }

                if (!string.IsNullOrEmpty(workflowStatus))
                {
                    EditorGUILayout.Space(4);
                    EditorGUILayout.HelpBox(workflowStatus, MessageType.Info);
                }

                EditorGUILayout.Space(8);
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (Directory.Exists(mgDir) && GUILayout.Button("打开小游戏导出目录"))
                        EditorUtility.RevealInFinder(mgDir);
                    if (Directory.Exists(outRoot) && GUILayout.Button("打开 outPath 目录"))
                        EditorUtility.RevealInFinder(outRoot);
                    if (GUILayout.Button("← 返回第 3 步拆 WASM"))
                    {
                        wizardStep = 3;
                        GUIUtility.ExitGUI();
                    }
                    if (GUILayout.Button("🔄 回到第 1 步重新出包"))
                    {
                        wizardStep = 1;
                        GUIUtility.ExitGUI();
                    }
                }
            }
        }

        // =====================================================================
        // 高级总览模式（保留完整单页参数总览与独立单步调试按钮，供进阶排查使用）
        // =====================================================================
        void DrawAdvancedOverviewGUI()
        {
            EditorGUILayout.Space(4);
            EditorGUILayout.HelpBox(
                "高级总览模式（可随时点右上角【← 返回分步引导】切回四步向导）：\n" +
                "• 自动配置三段式 Output（首包 / 二次下载 / 边玩边下）与边玩边下单包阈值监控；\n" +
                "• 自动同步微信 MiniGameConfig（bundlePathIdentifier=\"ab;StreamingAssets;\"、bundleExcludeExtensions=\"json;txt;\" 防清单强缓存、bundleHashLength=32、DeleteStreamingAssets=true），导出时生成首包并行预下载列表；\n" +
                "• 【CDN 上传极简约定】：小游戏 AB 资源部署/热更只需要上传顶层 version.txt + ab/ 目录（重导代码包时同级带上合并后的 *.webgl.data.unityweb.bin.* 即可，.manifest_* 仅本地留存无需上传）。",
                MessageType.Info);

            EditorGUILayout.Space(4);
            EditorGUILayout.LabelField("1. 三段式 AB 节点打包配置", EditorStyles.boldLabel);
            targetGraph = (ABBuildGraph)ABFieldHelp.ObjectField("目标打包配置", targetGraph, typeof(ABBuildGraph), false, "留空并点击下方一键生成时，会自动探测工程已有三段式配置或创建默认配置资产。");
            onDemandWarnMB = Mathf.Max(0.05f, ABFieldHelp.FloatField("边玩边下告警阈值 (MiB)", onDemandWarnMB, ABHelpTexts.OnDemandWarnMB));
            onDemandErrorMB = Mathf.Max(onDemandWarnMB, ABFieldHelp.FloatField("边玩边下严重阈值 (MiB)", onDemandErrorMB, ABHelpTexts.OnDemandErrorMB));
            blockBuildOnOversizeOnDemand = ABFieldHelp.Toggle("超严重阈值时阻断打包", blockBuildOnOversizeOnDemand, ABHelpTexts.BlockOversizeOnDemand);

            EditorGUILayout.Space(4);
            EditorGUILayout.LabelField("2. 微信转换插件参数同步（MiniGameConfig）", EditorStyles.boldLabel);
            var wxAsset = ABWeixinMiniGameSetup.FindWeixinEditorConfig(out string wxAssetPath);
            EditorGUILayout.LabelField("微信转换插件状态", wxAsset != null ? "✓ 已就绪 (" + wxAssetPath + ")" : "未检测到 MiniGameConfig.asset");
            cdnRootUrl = ABFieldHelp.TextField("DATA_CDN 根地址", cdnRootUrl, "微信小游戏远端资源根 URL（不带末尾斜杠与版本号）。");
            appId = ABFieldHelp.TextField("微信小游戏 AppID", appId, WeixinAppIdHelpText);
            using (new EditorGUILayout.HorizontalScope())
            {
                exportDestination = EditorGUILayout.TextField("小游戏导出目录 (DST)", exportDestination);
                if (GUILayout.Button("选择…", GUILayout.Width(58)))
                {
                    string picked = EditorUtility.OpenFolderPanel("选择微信小游戏导出目录", Application.dataPath, "wxbuild");
                    if (!string.IsNullOrEmpty(picked)) exportDestination = picked;
                }
                ABFieldHelp.Button("小游戏导出目录 (DST)", "微信转换插件导出目标目录：<DST>/minigame 为小游戏代码包目录，<DST>/webgl 为首包资源目录。");
            }
            maxStorageMB = Mathf.Clamp(ABFieldHelp.IntField("本地缓存上限 (MB)", maxStorageMB, "微信小游戏本地 __GAME_FILE_CACHE 最大缓存空间配额（建议 200 MB）。"), 50, 1024);
            DrawWeixinBuildSettings();
            syncFirstPackagePreload = ABFieldHelp.Toggle("首包联动微信封面预加载", syncFirstPackagePreload, PreloadHelp);
            if (ABBuildGraph.TryResolveWeixinBuildTarget(out var wxTarget) && EditorUserBuildSettings.activeBuildTarget != wxTarget)
                switchPlatformIfNeeded = EditorGUILayout.Toggle("同时切换工程平台到 WeixinMiniGame", switchPlatformIfNeeded);

            if (GUILayout.Button("⚡ 1. 一键生成 / 同步全套微信小游戏配置", GUILayout.Height(30)))
            {
                RunOneClickConfig();
            }

            EditorGUILayout.Space(8);
            EditorGUILayout.LabelField("3. 微信开发者工具（WeChat DevTools）联调与出包流水线", EditorStyles.boldLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUI.BeginChangeCheck();
                devToolsCliPath = EditorGUILayout.TextField(new GUIContent("开发者工具 cli.bat", "微信web开发者工具安装目录下的 cli.bat"), devToolsCliPath);
                if (EditorGUI.EndChangeCheck()) ABWeixinMiniGameSetup.SetWeChatDevToolsCliPath(devToolsCliPath);
                if (GUILayout.Button("浏览…", GUILayout.Width(58)))
                {
                    string picked = EditorUtility.OpenFilePanel("选择微信开发者工具 cli.bat", @"C:\Program Files (x86)\Tencent", "bat");
                    if (!string.IsNullOrEmpty(picked))
                    {
                        devToolsCliPath = picked;
                        ABWeixinMiniGameSetup.SetWeChatDevToolsCliPath(picked);
                    }
                }
            }

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                string relOut = targetGraph != null && !string.IsNullOrWhiteSpace(targetGraph.outputRoot) ? targetGraph.outputRoot : "outPath";
                string fullOut = CurrentOutputRoot();
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.LabelField("本地 CDN 托管目录", relOut + "  (" + fullOut + ")", EditorStyles.miniLabel);
                    using (new EditorGUI.DisabledScope(!Directory.Exists(fullOut)))
                    {
                        if (GUILayout.Button("打开目录", GUILayout.Width(68)))
                            EditorUtility.RevealInFinder(fullOut);
                    }
                }
                using (new EditorGUILayout.HorizontalScope())
                {
                    localDebugPort = EditorGUILayout.IntField("本地联调 CDN 端口", localDebugPort);
                    if (localDebugPort != ABWeixinMiniGameSetup.DefaultLocalCdnPort)
                    {
                        if (GUILayout.Button("默认 8188", GUILayout.Width(72)))
                        {
                            localDebugPort = ABWeixinMiniGameSetup.DefaultLocalCdnPort;
                            EditorPrefs.SetInt("ABGraph.Weixin.LocalCdnPort", localDebugPort);
                        }
                    }
                    if (!ABWeixinMiniGameSetup.IsLocalCdnRunning)
                    {
                        if (GUILayout.Button("▶ 启动本地 CDN 测试服并填入 DATA_CDN", GUILayout.Width(240)))
                        {
                            try
                            {
                                string url = ABWeixinMiniGameSetup.StartLocalDebugCdn(fullOut, localDebugPort);
                                cdnRootUrl = url;
                                ABWeixinMiniGameSetup.SyncStartupSceneCdnRoot(targetGraph, url);
                                workflowStatus = "本地 CDN 测试服运行中：" + url + "（托管目录：" + ABWeixinMiniGameSetup.LocalCdnRootDir + "，已同步入口场景 CDNRoot）。";
                            }
                            catch (Exception ex) { workflowStatus = "启动本地 CDN 失败：" + ex.Message; }
                        }
                    }
                    else
                    {
                        if (GUILayout.Button("⏹ 停止本地 CDN (" + ABWeixinMiniGameSetup.LocalCdnUrl + ")", GUILayout.Width(240)))
                        {
                            ABWeixinMiniGameSetup.StopLocalDebugCdn();
                            workflowStatus = "已停止本地联调 CDN 测试服。";
                        }
                    }
                }
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("🚀 一键构建 AB + 导出小游戏 + 合并 CDN", GUILayout.Height(30)))
                {
                    RunFullBuildExportAndMerge();
                }
                if (GUILayout.Button("✂ 去第 3 步拆分 WASM", GUILayout.Height(30), GUILayout.Width(136)))
                {
                    guidedMode = true;
                    RefreshWasmSummary();
                    wizardStep = 3;
                    GUIUtility.ExitGUI();
                }
                if (GUILayout.Button("打开官方转换面板", GUILayout.Height(30), GUILayout.Width(126)))
                {
                    if (!EditorApplication.ExecuteMenuItem("微信小游戏 / 转换小游戏"))
                        workflowStatus = "未找到菜单【微信小游戏 / 转换小游戏】，请确认微信 SDK 已导入。";
                }
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("合并微信 webgl 首包至 CDN 目录"))
                {
                    string dst = CurrentExportDstFullPath();
                    int copied = ABWeixinMiniGameSetup.MergeWxWebGlDataIntoCdnRoot(dst, CurrentOutputRoot());
                    workflowStatus = copied > 0
                        ? "已将 " + copied + " 个微信 webgl 首包 data/symbol 文件合并至 CDN 根目录：" + CurrentOutputRoot()
                        : "未在 " + dst + "/webgl 下找到待合并的 *.webgl.data.unityweb.bin 文件，请先执行转换导出。";
                }
                if (GUILayout.Button("本地联调免域名校验 (urlCheck=false)"))
                {
                    string mgDir = CurrentMinigameDir();
                    bool ok = ABWeixinMiniGameSetup.SetMiniGameProjectUrlCheck(mgDir, false);
                    workflowStatus = ok
                        ? "已将 " + mgDir + "/project.config.json 的 urlCheck 设为 false（正式提审前请恢复开启）。"
                        : "未修改 project.config.json（目录未导出或已是 false）：" + mgDir;
                }
                if (GUILayout.Button("📱 用微信开发者工具打开工程"))
                {
                    ABWeixinMiniGameSetup.OpenInWeChatDevTools(CurrentMinigameDir(), out workflowStatus);
                }
            }

            if (!string.IsNullOrEmpty(workflowStatus))
            {
                EditorGUILayout.Space(4);
                EditorGUILayout.HelpBox(workflowStatus, MessageType.Info);
            }

            if (lastReport != null)
            {
                EditorGUILayout.Space(6);
                EditorGUILayout.LabelField("配置同步明细", EditorStyles.boldLabel);
                foreach (string item in lastReport.appliedActions)
                    EditorGUILayout.HelpBox("✓ " + item, MessageType.None);
                foreach (string warn in lastReport.warnings)
                    EditorGUILayout.HelpBox("⚠ " + warn, MessageType.Warning);
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (lastReport.graph != null && GUILayout.Button("在 AB 节点编辑器中打开"))
                        ABBuildGraphWindow.Open().SetGraph(lastReport.graph);
                    if (lastReport.wxConfigAsset != null && GUILayout.Button("定位微信 MiniGameConfig"))
                    {
                        Selection.activeObject = lastReport.wxConfigAsset;
                        EditorGUIUtility.PingObject(lastReport.wxConfigAsset);
                    }
                    if (Directory.Exists(CurrentOutputRoot()) && GUILayout.Button("打开 CDN 产物目录"))
                        EditorUtility.RevealInFinder(CurrentOutputRoot());
                }
            }
        }

        void RunOneClickConfig()
        {
            lastReport = ABWeixinMiniGameSetup.ApplyOneClickSetup(new ABWeixinMiniGameSetup.Options
            {
                targetGraph = targetGraph,
                createOrLoadDefaultGraph = true,
                cdnRootUrl = cdnRootUrl,
                appId = appId,
                exportDestination = exportDestination,
                onDemandWarnMB = onDemandWarnMB,
                onDemandErrorMB = onDemandErrorMB,
                blockBuildOnOversizeOnDemand = blockBuildOnOversizeOnDemand,
                maxStorageMB = maxStorageMB,
                syncFirstPackageToWxPreload = syncFirstPackagePreload,
                switchActiveBuildTarget = switchPlatformIfNeeded
            });
            if (lastReport.graph != null)
            {
                targetGraph = lastReport.graph;
                ABBuildGraphWindow.Open().SetGraph(lastReport.graph);
            }
        }

        void RunFullBuildExportAndMerge()
        {
            try
            {
                RunOneClickConfig();
                if (targetGraph == null)
                    throw new InvalidOperationException("未绑定有效的三段式 AB 节点配置。");
                if (!ABBuildGraphWindow.ConfirmBuild(targetGraph))
                {
                    workflowStatus = "已取消同版本构建。";
                    return;
                }
                var built = ABGraphBuilder.Build(targetGraph, true);
                RunOneClickConfig();
                bool exported = ABWeixinMiniGameSetup.InvokeWxConvertExport(out string exportMsg);
                string dst = CurrentExportDstFullPath();
                if (exported) ApplyStartupSettings(CurrentMinigameDir());
                int merged = exported ? ABWeixinMiniGameSetup.MergeWxWebGlDataIntoCdnRoot(dst, built.outputRoot) : 0;
                RefreshWasmSummary();
                workflowStatus = string.Format("三段式 AB 构建完成（共 {0} 包）→ {1} → 已合并 {2} 个 webgl 首包文件到 CDN 目录：{3}\n【CDN 上传提示】AB 热更只需上传顶层 version.txt + ab/ 目录（若本次重导了代码包，连同顶层 *.webgl.data.unityweb.bin.* 一并上传；无需 <版本号>/ 目录与 .manifest_* 目录）。",
                    built.bundles.Count, exportMsg, merged, built.outputRoot);
            }
            catch (Exception ex)
            {
                workflowStatus = "流水线执行中止：" + ex.Message;
                UnityEngine.Debug.LogException(ex);
            }
        }
    }
}
