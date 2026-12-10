using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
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
                        byte[] bytes = File.ReadAllBytes(full);
                        if (full.EndsWith(".br", StringComparison.OrdinalIgnoreCase))
                            ctx.Response.ContentType = "application/octet-stream";
                        else if (full.EndsWith(".txt", StringComparison.OrdinalIgnoreCase))
                            ctx.Response.ContentType = "text/plain; charset=utf-8";
                        else if (full.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                            ctx.Response.ContentType = "application/json; charset=utf-8";
                        else
                            ctx.Response.ContentType = "application/octet-stream";

                        ctx.Response.StatusCode = 200;
                        ctx.Response.ContentLength64 = bytes.Length;
                        ctx.Response.OutputStream.Write(bytes, 0, bytes.Length);
                        ctx.Response.OutputStream.Close();
                    }
                    catch
                    {
                        try { ctx.Response.StatusCode = 500; ctx.Response.Close(); } catch { }
                    }
                }
            }

            public void Dispose()
            {
                running = false;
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
            return "";
        }

        public static void SetWeChatDevToolsCliPath(string cliPath)
        {
            EditorPrefs.SetString(PrefDevToolsCliPath, cliPath ?? "");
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

        // 从最近一次构建的权威主清单提取 Tier 1（首包输出）的 ab/<contentMd5> 列表，用于联动微信启动封面并行预加载 preloadFiles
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
                string listFile = Path.Combine(sharedAbDir, listHash + ".txt");
                if (!File.Exists(listFile) && !string.IsNullOrEmpty(ver))
                    listFile = Path.Combine(layout.root, ver, listHash + ".txt");
                if (!File.Exists(listFile)) return urls;
                var loader = new FileListDataLoader(File.ReadAllText(listFile, Encoding.ASCII));
                foreach (var entry in loader.GetEntriesForStage(ResListFile.TierFirstPackage, ResListFile.TierFirstPackage))
                {
                    if (!string.IsNullOrEmpty(entry.contentMd5))
                        urls.Add("/ab/" + entry.contentMd5);
                }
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
            if (graph == null && options.createOrLoadDefaultGraph)
            {
                graph = AssetDatabase.LoadAssetAtPath<ABBuildGraph>(DefaultGraphAssetPath);
                if (graph == null)
                {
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
                    report.appliedActions.Add("加载已有微信小游戏打包配置：" + DefaultGraphAssetPath);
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

                    // 将最近一次构建的首包输出 (Tier 1) 同步到微信启动封面 preloadFiles 并行预加载列表
                    if (options.syncFirstPackageToWxPreload && graph != null)
                    {
                        var preloadUrls = ReadBuiltFirstPackagePreloadUrls(graph);
                        var preloadProp = projectConf.FindPropertyRelative("preloadFiles");
                        if (preloadProp != null && preloadUrls.Count > 0)
                        {
                            preloadProp.stringValue = string.Join(";", preloadUrls);
                            report.syncedPreloadCount = preloadUrls.Count;
                            report.appliedActions.Add("已将【首包输出】" + preloadUrls.Count + " 个 AB 自动写入微信启动封面并行预载列表 (preloadFiles)。");
                        }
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

            // 3. 关闭 Unity WebGL 内置 DataCaching
            if (PlayerSettings.WebGL.dataCaching)
            {
                PlayerSettings.WebGL.dataCaching = false;
                report.appliedActions.Add("已关闭 PlayerSettings.WebGL.dataCaching（交由微信 __GAME_FILE_CACHE 统一托管缓存）。");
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
            var psi = new ProcessStartInfo(cli, "open --project \"" + Path.GetFullPath(minigameProjectDir) + "\"")
            {
                UseShellExecute = false,
                CreateNoWindow = true
            };
            Process.Start(psi);
            message = "已调用微信开发者工具打开项目：" + minigameProjectDir + "\n（提示：请在微信开发者工具【设置 -> 安全设置】开启服务端口，以便 CLI 自动控制）";
            return true;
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
        [SerializeField] string appId = "";
        [SerializeField] string exportDestination = "";
        [SerializeField] float onDemandWarnMB = 2f;
        [SerializeField] float onDemandErrorMB = 5f;
        [SerializeField] bool blockBuildOnOversizeOnDemand;
        [SerializeField] int maxStorageMB = 200;
        [SerializeField] bool syncFirstPackagePreload = true;
        [SerializeField] bool switchPlatformIfNeeded;
        [SerializeField] int localDebugPort = 8188;
        [SerializeField] string devToolsCliPath = "";

        ABWeixinSetupReport lastReport;
        string workflowStatus = "";
        Vector2 scroll;

        void OnEnable()
        {
            if (localDebugPort < 1024 || localDebugPort >= 49152)
                localDebugPort = ABWeixinMiniGameSetup.GetSavedLocalCdnPort();
            if (string.IsNullOrEmpty(cdnRootUrl))
                PullExistingWxValues();
        }

        [MenuItem("Tools/ResourceManager/微信小游戏三段式一键配置与联调")]
        public static ABWeixinMiniGameSetupWindow OpenMenu() => Open(null);

        public static ABWeixinMiniGameSetupWindow Open(ABBuildGraph currentGraph)
        {
            var win = GetWindow<ABWeixinMiniGameSetupWindow>(true, "微信小游戏三段式配置与开发者工具联调", true);
            win.minSize = new Vector2(620, 610);
            win.localDebugPort = ABWeixinMiniGameSetup.GetSavedLocalCdnPort();
            win.devToolsCliPath = ABWeixinMiniGameSetup.DetectWeChatDevToolsCli();
            if (currentGraph != null)
            {
                win.targetGraph = currentGraph;
                win.onDemandWarnMB = currentGraph.onDemandWarnMB;
                win.onDemandErrorMB = currentGraph.onDemandErrorMB;
                win.blockBuildOnOversizeOnDemand = currentGraph.blockBuildOnOversizeOnDemand;
            }
            else if (win.targetGraph == null)
            {
                win.targetGraph = AssetDatabase.LoadAssetAtPath<ABBuildGraph>(ABWeixinMiniGameSetup.DefaultGraphAssetPath);
            }
            win.PullExistingWxValues();
            win.Show();
            return win;
        }

        void PullExistingWxValues()
        {
            var wxObj = ABWeixinMiniGameSetup.FindWeixinEditorConfig(out _);
            if (wxObj != null)
            {
                var so = new SerializedObject(wxObj);
                var proj = so.FindProperty("ProjectConf");
                if (proj != null)
                {
                    if (string.IsNullOrEmpty(cdnRootUrl)) cdnRootUrl = proj.FindPropertyRelative("CDN")?.stringValue ?? "";
                    if (string.IsNullOrEmpty(appId)) appId = proj.FindPropertyRelative("Appid")?.stringValue ?? "";
                    if (string.IsNullOrEmpty(exportDestination)) exportDestination = proj.FindPropertyRelative("DST")?.stringValue ?? "";
                    var storageProp = proj.FindPropertyRelative("maxStorage");
                    if (storageProp != null && storageProp.intValue > 0) maxStorageMB = storageProp.intValue;
                }
            }
            if (string.IsNullOrEmpty(cdnRootUrl))
                cdnRootUrl = "http://127.0.0.1:" + localDebugPort;
        }

        string CurrentOutputRoot()
        {
            if (targetGraph == null) return Path.GetFullPath(Path.Combine(Application.dataPath, "../outPath"));
            try { return ABGraphBuilder.ValidateOutputRoot(targetGraph.outputRoot); }
            catch { return Path.GetFullPath(Path.Combine(Application.dataPath, "../outPath")); }
        }

        string CurrentMinigameDir()
        {
            string dst = !string.IsNullOrWhiteSpace(exportDestination)
                ? (Path.IsPathRooted(exportDestination) ? exportDestination : Path.GetFullPath(Path.Combine(Application.dataPath, "..", exportDestination)))
                : ABWeixinMiniGameSetup.ResolveWxExportDestination();
            return string.IsNullOrEmpty(dst) ? "" : Path.Combine(dst, "minigame");
        }

        void OnGUI()
        {
            scroll = EditorGUILayout.BeginScrollView(scroll);
            EditorGUILayout.LabelField("微信小游戏 · 三段式 AB 打包 + 转换插件 + 微信开发者工具联调", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(
                "本向导打通【AB 节点打包工具】→【团结/Unity 微信转换插件】→【微信开发者工具】完整链路：\n" +
                "• 自动配置三段式 Output（首包 / 二次下载 / 边玩边下）与边玩边下单包阈值监控；\n" +
                "• 自动同步微信 MiniGameConfig（bundlePathIdentifier=\"ab;StreamingAssets;\"、bundleExcludeExtensions=\"json;txt;\" 防清单强缓存、bundleHashLength=32、DeleteStreamingAssets=true、首包并行 preloadFiles）；\n" +
                "• 【CDN 上传极简约定】：小游戏 AB 资源部署/热更只需要上传顶层 version.txt + ab/ 目录（所有 AB 包、AssetBundles.xml 索引与 <清单内容MD5>.txt 资源总表均统一存放在 ab/ 内，不需要 <版本号>/ 子目录；重导代码包时同级一并带上合并后的 *.webgl.data.unityweb.bin.* 即可，.manifest_* 仅本地留存无需上传）；\n" +
                "• 支持合并微信 webgl 首包 data 与 AB CDN 目录、内置一键本地 HTTP CDN 测试服，以及 CLI 直接拉起【微信开发者工具】联调。",
                MessageType.Info);

            EditorGUILayout.Space(4);
            EditorGUILayout.LabelField("1. 三段式 AB 节点打包配置", EditorStyles.boldLabel);
            targetGraph = (ABBuildGraph)ABFieldHelp.ObjectField("目标打包配置", targetGraph, typeof(ABBuildGraph), false, "留空并点击下方一键生成时，会自动创建或加载默认配置资产：" + ABWeixinMiniGameSetup.DefaultGraphAssetPath + "，并自动切换为微信小游戏三段式（首包 / 二次下载 / 边玩边下）。");
            onDemandWarnMB = Mathf.Max(0.05f, ABFieldHelp.FloatField("边玩边下告警阈值 (MiB)", onDemandWarnMB, ABHelpTexts.OnDemandWarnMB));
            onDemandErrorMB = Mathf.Max(onDemandWarnMB, ABFieldHelp.FloatField("边玩边下严重阈值 (MiB)", onDemandErrorMB, ABHelpTexts.OnDemandErrorMB));
            blockBuildOnOversizeOnDemand = ABFieldHelp.Toggle("超严重阈值时阻断打包", blockBuildOnOversizeOnDemand, ABHelpTexts.BlockOversizeOnDemand);

            EditorGUILayout.Space(4);
            EditorGUILayout.LabelField("2. 微信转换插件参数同步（MiniGameConfig）", EditorStyles.boldLabel);
            var wxAsset = ABWeixinMiniGameSetup.FindWeixinEditorConfig(out string wxAssetPath);
            EditorGUILayout.LabelField("微信转换插件状态", wxAsset != null ? "✓ 已就绪 (" + wxAssetPath + ")" : "未检测到 MiniGameConfig.asset");
            cdnRootUrl = ABFieldHelp.TextField("DATA_CDN 根地址", cdnRootUrl, "微信小游戏远端资源根 URL（不带末尾斜杠与版本号）：\n• 线上发布：填写已加入微信小程序后台 request/downloadFile 合法域名的 HTTPS CDN 地址。\n• 【需要上传哪些文件到 CDN？】日常 AB 资源热更只需要上传 outPath/ 下的顶层 version.txt + ab/ 目录（AB 包、AssetBundles.xml 索引以及 <清单内容MD5>.txt 资源总表全部都在 ab/ 目录里，不需要任何 <版本号>/ 子目录，也不要上传 .manifest_* 隐藏目录）；若重导了微信小游戏代码包，再把合并到顶层的 *.webgl.data.unityweb.bin.* 首包数据文件一并上传即可。\n• 本地联调：可点击下方【▶ 启动本地 CDN 测试服并填入 DATA_CDN】，并在微信开发者工具勾选不校验合法域名（或点击下方关闭 urlCheck 按钮）直接测试完整三段式加载与热更。");
            appId = ABFieldHelp.TextField("微信小游戏 AppID", appId, "微信公众平台注册的小游戏 AppID（如 wx1234567890abcdef），将自动同步写入 MiniGameConfig.asset 与导出的 project.config.json。");
            using (new EditorGUILayout.HorizontalScope())
            {
                exportDestination = EditorGUILayout.TextField("小游戏导出目录 (DST)", exportDestination);
                if (GUILayout.Button("选择…", GUILayout.Width(58)))
                {
                    string picked = EditorUtility.OpenFolderPanel("选择微信小游戏导出目录", Application.dataPath, "wxbuild");
                    if (!string.IsNullOrEmpty(picked)) exportDestination = picked;
                }
                ABFieldHelp.Button("小游戏导出目录 (DST)", "微信转换插件导出目标目录：\n• <DST>/minigame：供【微信开发者工具】直接打开的小游戏代码包目录。\n• <DST>/webgl：包含 *.webgl.data.unityweb.bin.br/.txt 首包资源文件；点击下方合并按钮会自动将其拷入 AB 输出根目录 outPath/，实现同一 CDN 根地址托管全部资源。");
            }
            maxStorageMB = Mathf.Clamp(ABFieldHelp.IntField("本地缓存上限 (MB)", maxStorageMB, "微信小游戏本地 __GAME_FILE_CACHE 最大缓存空间配额（建议 200 MB，微信基础库单小游戏用户目录上限通常为 200 MB）。"), 50, 1024);
            syncFirstPackagePreload = ABFieldHelp.Toggle("首包联动微信封面预加载", syncFirstPackagePreload, "开启后，如果当前已构建过三段式 AB，向导会自动提取【首包输出】所有 AB 的相对地址（ab/<contentMd5>）同步写入 MiniGameConfig.asset 的 preloadFiles 列表，让微信启动胶水层在下载/编译 WASM 代码包的同时并行预拉首包 AB，大幅缩短首次进登录界面的等待时长。");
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

            // 本地 CDN 测试服（免 Nginx 直接在微信开发者工具联调）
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
                                workflowStatus = "本地 CDN 测试服运行中：" + url + "（托管目录：" + ABWeixinMiniGameSetup.LocalCdnRootDir + "，已同步入口场景 CDNRoot）。点上方【一键同步配置】后导出即可在微信开发者工具直接联调！";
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
                    string dst = !string.IsNullOrWhiteSpace(exportDestination)
                        ? exportDestination
                        : ABWeixinMiniGameSetup.ResolveWxExportDestination();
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
            EditorGUILayout.EndScrollView();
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
                // 二次同步首包输出 MD5 到微信 preloadFiles，再调用 WXConvertCore.DoExport() 让导出的 game.js 直接带上最新首包预载列表！
                RunOneClickConfig();
                bool exported = ABWeixinMiniGameSetup.InvokeWxConvertExport(out string exportMsg);
                string dst = !string.IsNullOrWhiteSpace(exportDestination)
                    ? exportDestination
                    : ABWeixinMiniGameSetup.ResolveWxExportDestination();
                int merged = exported ? ABWeixinMiniGameSetup.MergeWxWebGlDataIntoCdnRoot(dst, built.outputRoot) : 0;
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
