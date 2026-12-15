using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using AutoUpdate;
using UnityEditor;
using UnityEngine;

namespace ResourceBuildGraph.Tests
{
    public static class ABMultiStageDeliveryReview
    {
        static readonly List<string> checks = new List<string>();

        static void Check(bool condition, string description)
        {
            if (!condition)
                throw new InvalidOperationException("ABMultiStageDeliveryReview FAILED: " + description);
            checks.Add("PASS\t" + description);
        }

        static string Md5String(string text)
        {
            using (var md5 = MD5.Create())
                return BitConverter.ToString(md5.ComputeHash(Encoding.ASCII.GetBytes(text))).Replace("-", "").ToLowerInvariant();
        }

        static string Md5Bytes(byte[] bytes)
        {
            using (var md5 = MD5.Create())
                return BitConverter.ToString(md5.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
        }

        sealed class LocalCdnServer : IDisposable
        {
            readonly HttpListener listener = new HttpListener();
            readonly Thread worker;
            readonly string rootDir;
            volatile bool running = true;
            public readonly string BaseUrl;
            public int RequestCount;

            public LocalCdnServer(string directory)
            {
                rootDir = Path.GetFullPath(directory);
                int port = FindFreePort();
                BaseUrl = "http://127.0.0.1:" + port;
                listener.Prefixes.Add(BaseUrl + "/");
                listener.Start();
                worker = new Thread(Loop) { IsBackground = true };
                worker.Start();
            }

            static int FindFreePort()
            {
                var tcp = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
                tcp.Start();
                int port = ((IPEndPoint)tcp.LocalEndpoint).Port;
                tcp.Stop();
                return port;
            }

            void Loop()
            {
                while (running && listener.IsListening)
                {
                    HttpListenerContext ctx;
                    try { ctx = listener.GetContext(); }
                    catch { break; }
                    try
                    {
                        string rawPath = ctx.Request.Url.AbsolutePath.TrimStart('/');
                        string full = Path.GetFullPath(Path.Combine(rootDir, rawPath.Replace('/', Path.DirectorySeparatorChar)));
                        if (!full.StartsWith(rootDir, StringComparison.OrdinalIgnoreCase) || !File.Exists(full))
                        {
                            ctx.Response.StatusCode = 404;
                            ctx.Response.Close();
                            continue;
                        }
                        Interlocked.Increment(ref RequestCount);
                        byte[] bytes = File.ReadAllBytes(full);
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

        static readonly Stack<System.Collections.IEnumerator> stepStack = new Stack<System.Collections.IEnumerator>();
        static string activeFixtureRoot;
        static string activeTempWorkRoot;

        public static void RunFromCommandLine()
        {
            stepStack.Clear();
            stepStack.Push(RunCoreAsync());
            EditorApplication.update -= StepCoroutineStack;
            EditorApplication.update += StepCoroutineStack;
        }

        static void StepCoroutineStack()
        {
            if (EditorApplication.isCompiling || EditorApplication.isUpdating)
                return;
            try
            {
                if (stepStack.Count == 0)
                {
                    EditorApplication.update -= StepCoroutineStack;
                    CleanupRunFixtures();
                    Debug.Log("ABMultiStageDeliveryReview PASS assertions=" + checks.Count);
                    EditorApplication.Exit(0);
                    return;
                }

                var top = stepStack.Peek();
                if (!top.MoveNext())
                {
                    stepStack.Pop();
                    return;
                }

                if (top.Current is System.Collections.IEnumerator nested)
                    stepStack.Push(nested);

                EditorApplication.QueuePlayerLoopUpdate();
            }
            catch (Exception ex)
            {
                EditorApplication.update -= StepCoroutineStack;
                CleanupRunFixtures();
                Debug.LogError("ABMultiStageDeliveryReview FAIL: " + ex);
                EditorApplication.Exit(1);
            }
        }

        static void CleanupRunFixtures()
        {
            try
            {
                if (!string.IsNullOrEmpty(activeFixtureRoot) && AssetDatabase.IsValidFolder(activeFixtureRoot))
                    AssetDatabase.DeleteAsset(activeFixtureRoot);
            }
            catch { }
            try
            {
                if (!string.IsNullOrEmpty(activeTempWorkRoot) && Directory.Exists(activeTempWorkRoot))
                    Directory.Delete(activeTempWorkRoot, true);
            }
            catch { }
            activeFixtureRoot = null;
            activeTempWorkRoot = null;
        }

        static System.Collections.IEnumerator RunCoreAsync()
        {
            string project = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            if (!Path.GetFileName(project).StartsWith("ABGraphValidation-", StringComparison.Ordinal))
                throw new InvalidOperationException("Must run inside isolated ABGraphValidation-* mirror.");

            checks.Clear();
            activeFixtureRoot = "Assets/ABMultiStageFixture_" + Guid.NewGuid().ToString("N").Substring(0, 8);
            activeTempWorkRoot = Path.Combine(Path.GetTempPath(), "ABMultiStageWork_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(activeTempWorkRoot);

            yield return ReviewTwoStageBuildAndHttpAutoUpdate(activeFixtureRoot + "/TwoStage", Path.Combine(activeTempWorkRoot, "TwoStageWrite"));
            ReviewThreeStagePlannerThresholdsAndMiniGameLayout(activeFixtureRoot + "/ThreeStage", Path.Combine(activeTempWorkRoot, "FakeMiniGameCdn"));
            yield return ReviewThreeStageCrossVersionMovementChaptersEvictionAndRepair(Path.Combine(activeTempWorkRoot, "ThreeStageCdn"), Path.Combine(activeTempWorkRoot, "ThreeStageClient"));
            yield return ReviewMiniGameProxyBridgeViaAutoUpdateMgr(Path.Combine(activeTempWorkRoot, "MiniGameBridgeCdn"));
            ReviewLoginCollectionLocksAndDeduplication(activeFixtureRoot + "/Collection");
            ReviewWeixinOneClickSetupTool();
            ReviewCommentBoxesAndPerSubdirectoryPacking(activeFixtureRoot + "/SubdirAndComments");

            Directory.CreateDirectory("Logs");
            File.WriteAllLines("Logs/ABMultiStageDeliveryReview.tsv", checks, new UTF8Encoding(false));
        }

        static System.Collections.IEnumerator ReviewTwoStageBuildAndHttpAutoUpdate(string assetRoot, string clientWritePath)
        {
            Directory.CreateDirectory(assetRoot + "/First");
            Directory.CreateDirectory(assetRoot + "/Secondary");
            Directory.CreateDirectory(assetRoot + "/Shared");

            // Shared texture -> material referenced by FirstPackage prefab, initially placed in Secondary to verify auto-promotion!
            var tex = new Texture2D(4, 4);
            File.WriteAllBytes(assetRoot + "/Shared/shared.png", tex.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(tex);
            File.WriteAllText(assetRoot + "/Secondary/chapter_data.txt", "secondary payload v1");
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

            var mat = new Material(Shader.Find("Sprites/Default"));
            mat.mainTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(assetRoot + "/Shared/shared.png");
            AssetDatabase.CreateAsset(mat, assetRoot + "/Shared/SharedMat.mat");

            var go = new GameObject("FirstHero");
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = mat;
            PrefabUtility.SaveAsPrefabAsset(go, assetRoot + "/First/FirstHero.prefab");
            UnityEngine.Object.DestroyImmediate(go);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

            var graph = ScriptableObject.CreateInstance<ABBuildGraph>();
            try
            {
                graph.CreateDefault();
                graph.target = EditorUserBuildSettings.activeBuildTarget;
                graph.useProjectVersion = false;
                graph.releaseVersion = "2.100";
                graph.outputRoot = "outPath/TwoStageReview_" + Guid.NewGuid().ToString("N").Substring(0, 6);
                graph.ApplyDeliveryMode(ABDeliveryMode.AppSplit);

                var outFirst = graph.FindOutputByTier(ABDeliveryTier.FirstPackage);
                var outSec = graph.FindOutputByTier(ABDeliveryTier.Secondary);
                Check(outFirst != null && outSec != null && graph.nodes.Count(n => n.kind == BuildNodeKind.Output) == 2,
                    "AppSplit creates exactly 2 role Output nodes (FirstPackage + Secondary)");

                // Connect FirstHero -> outFirst, Secondary + Shared -> outSec
                var srcFirst = graph.nodes.First(n => n.kind == BuildNodeKind.Source);
                var packFirst = graph.nodes.First(n => n.kind == BuildNodeKind.Pack);
                srcFirst.sourceGuids.Add(AssetDatabase.AssetPathToGUID(assetRoot + "/First"));
                graph.edges.RemoveAll(e => e.from == packFirst.id);
                graph.edges.Add(new BuildEdge(packFirst.id, outFirst.id));

                var srcSec = graph.Add(BuildNodeKind.Source, new Vector2(0, 220));
                srcSec.sourceGuids.Add(AssetDatabase.AssetPathToGUID(assetRoot + "/Secondary"));
                srcSec.sourceGuids.Add(AssetDatabase.AssetPathToGUID(assetRoot + "/Shared"));
                var packSec = graph.Add(BuildNodeKind.Pack, new Vector2(280, 220));
                packSec.packMode = PackMode.PerAsset;
                graph.edges.Add(new BuildEdge(srcSec.id, packSec.id));
                graph.edges.Add(new BuildEdge(packSec.id, outSec.id));

                var builtPlan = ABGraphBuilder.Build(graph, true);
                Check(builtPlan.Valid && builtPlan.actualDependencies, "AppSplit real AB build succeeds");

                string playerScriptOut = Path.Combine(Path.GetTempPath(), "PlayerScriptCheck_" + Guid.NewGuid().ToString("N").Substring(0, 8));
                try
                {
                    var scriptSettings = new UnityEditor.Build.Player.ScriptCompilationSettings
                    {
                        target = graph.target,
                        group = BuildPipeline.GetBuildTargetGroup(graph.target),
                        options = UnityEditor.Build.Player.ScriptCompilationOptions.None
                    };
                    var compResult = UnityEditor.Build.Player.PlayerBuildInterface.CompilePlayerScripts(scriptSettings, playerScriptOut);
                    var shipped = new HashSet<string>(compResult.assemblies?.Select(Path.GetFileName) ?? Array.Empty<string>(),
                        StringComparer.OrdinalIgnoreCase);
                    var gameAssemblies = UnityEditor.Compilation.CompilationPipeline.GetAssemblies()
                        .Where(a => a.name == "CombatFramework.Runtime" || a.name == "AudioGame.Runtime")
                        .Select(a => a.name + ".dll").ToArray();
                    Check(gameAssemblies.Length > 0 && gameAssemblies.All(shipped.Contains) &&
                          shipped.Contains("ResLib.Runtime.dll") && !shipped.Contains("CombatFramework.Tests.Runtime.dll") &&
                          !File.Exists(Path.Combine(playerScriptOut, "CombatFramework.Tests.Runtime.dll")),
                        "Formal Player compilation ships the project runtime and ResLib without combat test assemblies");
                }
                finally
                {
                    try { if (Directory.Exists(playerScriptOut)) Directory.Delete(playerScriptOut, true); } catch { }
                }

                string matBundleName = ABGraphPlanner.LegacyBundleName(assetRoot + "/Shared/SharedMat.mat");
                string secBundleName = ABGraphPlanner.LegacyBundleName(assetRoot + "/Secondary/chapter_data.txt");
                var matBundle = builtPlan.bundles.First(b => b.name == matBundleName);
                var secBundle = builtPlan.bundles.First(b => b.name == secBundleName);
                Check(matBundle.explicitTier == ABDeliveryTier.Secondary && matBundle.effectiveTier == ABDeliveryTier.FirstPackage,
                    "Shared dependency connected to Secondary is automatically promoted to FirstPackage");
                Check(secBundle.effectiveTier == ABDeliveryTier.Secondary,
                    "Unreferenced Secondary bundle stays in Secondary");

                // Check StreamingAssets (builtDirectory): fixed fileList.txt + version.txt + FirstPackage ABs only!
                string localFileList = Path.Combine(builtPlan.builtDirectory, "fileList.txt");
                string localVersion = Path.Combine(builtPlan.builtDirectory, "version.txt");
                Check(File.Exists(localFileList), "AppSplit restores fixed filename fileList.txt in StreamingAssets directory");
                Check(!Directory.GetFiles(builtPlan.builtDirectory, "*.txt").Any(f =>
                {
                    string n = Path.GetFileName(f);
                    return !n.Equals("fileList.txt", StringComparison.Ordinal) && !n.Equals("version.txt", StringComparison.Ordinal);
                }), "StreamingAssets does not contain hashed <md5>.txt fileList");
                Check(File.Exists(Path.Combine(builtPlan.builtDirectory, "AssetBundles.xml")), "StreamingAssets contains full AssetBundles.xml");
                Check(File.Exists(Path.Combine(builtPlan.builtDirectory, ABGraphPlanner.RuntimeBundleName(matBundleName))),
                    "StreamingAssets contains auto-promoted shared dependency AB");
                Check(!File.Exists(Path.Combine(builtPlan.builtDirectory, ABGraphPlanner.RuntimeBundleName(secBundleName))),
                    "StreamingAssets excludes Secondary-only AB");

                AutoUpdateMgr.GetResVerByFileName(localVersion, out string localVerStr, out string localListMd5, out _);
                Check(localVerStr == "2.100" && localListMd5 == ABGraphBuilder.ContentMd5(localFileList),
                    "StreamingAssets version.txt fileList MD5 matches fixed fileList.txt");

                // Check CDN directory: contains ALL ABs + master <hash>.txt + version.txt
                AutoUpdateMgr.GetResVerByFileName(Path.Combine(builtPlan.outputRoot, "version.txt"), out string cdnVerStr, out string masterListMd5, out _);
                Check(cdnVerStr == "2.100" && masterListMd5 != localListMd5,
                    "Root CDN version.txt points to authoritative Master fileList MD5 (distinct from FirstPackage subset)");
                Check(File.Exists(Path.Combine(builtPlan.cdnDirectory, masterListMd5 + ".txt")),
                    "CDN version folder contains Master <fileListMd5>.txt");

                // Run REAL HTTP AutoUpdate from StreamingAssets FirstPackage baseline (empty WritePath!) -> verify AutoUpdatePrepareState copies StreamingAssets/fileList.txt & version.txt and downloads ONLY Secondary AB!
                Directory.CreateDirectory(clientWritePath);
                string streamDir = WWWFileLoadTask.GetStreamingAssetsPath(true);
                bool createdStreamDir = !Directory.Exists(streamDir);
                Directory.CreateDirectory(streamDir);
                string streamListPath = Path.Combine(streamDir, "fileList.txt");
                string streamVerPath = Path.Combine(streamDir, "version.txt");
                byte[] prevStreamList = File.Exists(streamListPath) ? File.ReadAllBytes(streamListPath) : null;
                byte[] prevStreamVer = File.Exists(streamVerPath) ? File.ReadAllBytes(streamVerPath) : null;
                File.Copy(localFileList, streamListPath, true);
                File.Copy(localVersion, streamVerPath, true);

                try
                {
                    using (var server = new LocalCdnServer(builtPlan.outputRoot))
                    {
                        var mgr = AutoUpdateMgr.Instance;
                        mgr.SetWritePath(clientWritePath);
                        var twoStageStates = new List<AutoUpdateState>();
                        var twoStageClean = new List<float>();
                        var twoStageVerify = new List<float>();
                        mgr.StartAutoUpdate(server.BaseUrl);
                        yield return PumpAutoUpdateToEnd(mgr, twoStageStates, twoStageClean, twoStageVerify);
                        Check(twoStageStates.Contains(AutoUpdateState.auEnd),
                            "AppSplit post-entry AutoUpdate completes over real HTTP without error");

                        string secRuntimeName = ABGraphPlanner.RuntimeBundleName(secBundleName);
                        string firstHeroRuntimeName = ABGraphPlanner.RuntimeBundleName(ABGraphPlanner.LegacyBundleName(assetRoot + "/First/FirstHero.prefab"));
                        Check(File.Exists(Path.Combine(clientWritePath, secRuntimeName)),
                            "AutoUpdate downloads missing Secondary AB into WritePath and renames to filename MD5");
                        Check(!File.Exists(Path.Combine(clientWritePath, firstHeroRuntimeName)),
                            "AutoUpdate skips already-bundled FirstPackage AB (zero duplicate download)");
                    }
                }
                finally
                {
                    if (prevStreamList != null) File.WriteAllBytes(streamListPath, prevStreamList);
                    else if (File.Exists(streamListPath)) File.Delete(streamListPath);
                    if (prevStreamVer != null) File.WriteAllBytes(streamVerPath, prevStreamVer);
                    else if (File.Exists(streamVerPath)) File.Delete(streamVerPath);
                    if (createdStreamDir && Directory.Exists(streamDir) && Directory.GetFileSystemEntries(streamDir).Length == 0)
                        Directory.Delete(streamDir);
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(graph);
            }
        }

        static void ReviewBrowserPlayerManifest(string root)
        {
            Directory.CreateDirectory(root);
            string source = Path.Combine(root, "Bundles.manifest");
            const string original = "      Name: \"stage$\\u6D4B\\xB7\\u8BD5\r\n        1.assets\"\r\n      Dependencies: {}\r\n";
            File.WriteAllText(source, original);
            File.WriteAllText(Path.Combine(root, "stage$测·试 1.assets.manifest"), "CRC: 1\n");
            var resolve = typeof(ABPlayerBuildEntry).GetMethod("WebGLPlayerManifest", BindingFlags.Static | BindingFlags.NonPublic);
            string player = (string)resolve.Invoke(null, new object[] { source });
            Check(File.ReadAllText(source) == original &&
                File.ReadAllText(player) == "      Name: stage$测·试 1.assets\n      Dependencies: {}\n",
                "WebGL reads literal AB filenames with LF and preserves the original build manifest");
            File.WriteAllText(source, "      Name: absent.assets\n");
            bool rejected = false;
            try { resolve.Invoke(null, new object[] { source }); }
            catch (TargetInvocationException e) when (e.InnerException is InvalidDataException) { rejected = true; }
            Check(rejected, "WebGL rejects missing AB manifest files");
        }

        static void ReviewThreeStagePlannerThresholdsAndMiniGameLayout(string assetRoot, string fakeMiniGameOut)
        {
            Directory.CreateDirectory(assetRoot + "/Boot");
            Directory.CreateDirectory(assetRoot + "/LoginBase");
            Directory.CreateDirectory(assetRoot + "/Chapter2");
            Directory.CreateDirectory(assetRoot + "/OnDemandBig");
            File.WriteAllText(assetRoot + "/Boot/boot.txt", "boot");
            File.WriteAllText(assetRoot + "/LoginBase/lobby.txt", "lobby");
            File.WriteAllText(assetRoot + "/Chapter2/chap2.txt", "chapter 2 boss");
            // 320 KB file to trigger custom 0.20 MiB warn threshold & 0.25 MiB error threshold
            File.WriteAllBytes(assetRoot + "/OnDemandBig/huge_sfx.bytes", new byte[320 * 1024]);
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

            var graph = ScriptableObject.CreateInstance<ABBuildGraph>();
            try
            {
                graph.CreateDefault();
                graph.ApplyDeliveryMode(ABDeliveryMode.WeixinMiniGameThreeStage);
                Check(graph.nodes.Count(n => n.kind == BuildNodeKind.Output) == 3,
                    "WeixinMiniGameThreeStage creates 3 dedicated Output nodes");
                if (ABBuildGraph.TryResolveWeixinBuildTarget(out var wxTarget))
                    Check(graph.target == wxTarget, "WeixinMiniGameThreeStage strongly binds target to WeixinMiniGame");

                var out1 = graph.FindOutputByTier(ABDeliveryTier.FirstPackage);
                var out2 = graph.FindOutputByTier(ABDeliveryTier.Secondary);
                var out3 = graph.FindOutputByTier(ABDeliveryTier.OnDemand);

                var s1 = graph.nodes.First(n => n.kind == BuildNodeKind.Source);
                var p1 = graph.nodes.First(n => n.kind == BuildNodeKind.Pack);
                s1.sourceGuids.Add(AssetDatabase.AssetPathToGUID(assetRoot + "/Boot"));
                graph.edges.RemoveAll(e => e.from == p1.id);
                graph.edges.Add(new BuildEdge(p1.id, out1.id));

                var s2Base = graph.Add(BuildNodeKind.Source, new Vector2(0, 180));
                s2Base.sourceGuids.Add(AssetDatabase.AssetPathToGUID(assetRoot + "/LoginBase"));
                var p2Base = graph.Add(BuildNodeKind.Pack, new Vector2(280, 180));
                p2Base.downloadGroup = "base";
                graph.edges.Add(new BuildEdge(s2Base.id, p2Base.id));
                graph.edges.Add(new BuildEdge(p2Base.id, out2.id));

                var s2Chap = graph.Add(BuildNodeKind.Source, new Vector2(0, 320));
                s2Chap.sourceGuids.Add(AssetDatabase.AssetPathToGUID(assetRoot + "/Chapter2"));
                var p2Chap = graph.Add(BuildNodeKind.Pack, new Vector2(280, 320));
                p2Chap.downloadGroup = "Chapter2";
                graph.edges.Add(new BuildEdge(s2Chap.id, p2Chap.id));
                graph.edges.Add(new BuildEdge(p2Chap.id, out2.id));

                var s3Big = graph.Add(BuildNodeKind.Source, new Vector2(0, 460));
                s3Big.sourceGuids.Add(AssetDatabase.AssetPathToGUID(assetRoot + "/OnDemandBig"));
                var p3Big = graph.Add(BuildNodeKind.Pack, new Vector2(280, 460));
                p3Big.packMode = PackMode.Together;
                graph.edges.Add(new BuildEdge(s3Big.id, p3Big.id));
                graph.edges.Add(new BuildEdge(p3Big.id, out3.id));

                graph.onDemandWarnMB = 0.20f;
                graph.onDemandErrorMB = 0.50f;
                graph.blockBuildOnOversizeOnDemand = false;

                var plan = ABGraphPlanner.Evaluate(graph);
                Check(plan.Valid, "Three-stage graph evaluates cleanly under WeixinMiniGame target" + (plan.Valid ? "" : ": " + string.Join(" | ", plan.errors)));
                Check(plan.oversizeOnDemandBundles.Count == 1 && plan.packOversizeCounts.ContainsKey(p3Big.id),
                    "Editor preview detects oversized OnDemand bundle and badges its Pack node");
                Check(plan.warnings.Any(w => w.StartsWith("【边玩边下包体告警】", StringComparison.Ordinal)),
                    "Editor preview emits OnDemand size threshold warning");

                // Escalate to severe + blockBuildOnOversizeOnDemand
                graph.onDemandErrorMB = 0.25f;
                graph.blockBuildOnOversizeOnDemand = true;
                var blockedPlan = ABGraphPlanner.Evaluate(graph);
                Check(!blockedPlan.Valid && blockedPlan.errors.Any(e => e.StartsWith("【边玩边下包体阻断】", StringComparison.Ordinal)),
                    "blockBuildOnOversizeOnDemand blocks build when OnDemand AB exceeds severe threshold");

                // Platform mismatch rejection test
                graph.blockBuildOnOversizeOnDemand = false;
                graph.target = BuildTarget.StandaloneWindows64;
                var badTargetPlan = ABGraphPlanner.Evaluate(graph);
                Check(!badTargetPlan.Valid && badTargetPlan.errors.Any(e => e.Contains("强绑定微信小游戏")),
                    "Three-stage mode rejects non-WeixinMiniGame build target");
                if (ABBuildGraph.TryResolveWeixinBuildTarget(out wxTarget)) graph.target = wxTarget;

                var links = graph.edges.Select(e => e.from + "/" + e.to).ToArray();
                graph.ApplyDeliveryMode(ABDeliveryMode.WebGLThreeStage);
                var browserPlan = ABGraphPlanner.Evaluate(graph);
                Check((int)ABDeliveryMode.WeixinMiniGameThreeStage == 2 && graph.target == BuildTarget.WebGL &&
                    links.SequenceEqual(graph.edges.Select(e => e.from + "/" + e.to)) && browserPlan.Valid,
                    "WebGL three-stage binds WebGL and preserves all existing tier links");
                Check(browserPlan.bundles.Single(b => b.packNodeId == p2Chap.id).FormatTierColumn() ==
                    plan.bundles.Single(b => b.packNodeId == p2Chap.id).FormatTierColumn() &&
                    browserPlan.packOversizeCounts.ContainsKey(p3Big.id) && ABOutputLayout.Resolve(graph).sharedAbCdn != null,
                    "WebGL shares chapter labels, on-demand limits and versionless CDN layout");
                graph.target = BuildTarget.StandaloneWindows64;
                Check(!ABGraphPlanner.Evaluate(graph).Valid, "WebGL three-stage rejects mismatched platform");
                Check(ABProjectPublisher.TryWebGLCdnRoot(" https://example.org/content/ ", out var cleanRoot) &&
                    cleanRoot == "https://example.org/content" &&
                    !ABProjectPublisher.TryWebGLCdnRoot("https://example.org/content?q=x", out _) &&
                    !ABProjectPublisher.TryWebGLCdnRoot("", out _), "WebGL requires a distinct, valid resource root");
                ReviewBrowserPlayerManifest(Path.Combine(fakeMiniGameOut, "BrowserManifests"));
                graph.ApplyDeliveryMode(ABDeliveryMode.WeixinMiniGameThreeStage);
                Check(links.SequenceEqual(graph.edges.Select(e => e.from + "/" + e.to)), "Returning to Weixin keeps all links");

                // Verify ABOutputLayout shared outPath/ab + StageOutputsByMode (StreamingAssets empty + outPath/ab/<md5> + <ver>/<master>.txt)
                graph.outputRoot = "outPath/MiniGameLayoutReview_" + Guid.NewGuid().ToString("N").Substring(0, 6);
                graph.useProjectVersion = false;
                graph.releaseVersion = "1.000";
                var layout = ABOutputLayout.Resolve(graph);
                Check(!string.IsNullOrEmpty(layout.sharedAbCdn) && layout.sharedAbCdn.EndsWith(Path.DirectorySeparatorChar + "ab", StringComparison.OrdinalIgnoreCase),
                    "WeixinMiniGameThreeStage resolves shared versionless outPath/ab directory");

                // Invoke StageOutputsByMode directly with synthetic runtime files so we verify MiniGame layout even when activeBuildTarget is Win64!
                string simAllRuntime = Path.Combine(fakeMiniGameOut, "AllRuntime", "MiniGame");
                string simDelivery = Path.Combine(fakeMiniGameOut, "Runtime", "MiniGame");
                string simReport = Path.Combine(fakeMiniGameOut, "Report");
                Directory.CreateDirectory(simAllRuntime);
                Directory.CreateDirectory(simDelivery);
                Directory.CreateDirectory(simReport);

                var cleanPlan = ABGraphPlanner.Evaluate(graph);
                var hashes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var b in cleanPlan.bundles)
                {
                    string rn = ABGraphPlanner.RuntimeBundleName(b.name);
                    byte[] payload = Encoding.ASCII.GetBytes("BUNDLE:" + b.name);
                    File.WriteAllBytes(Path.Combine(simAllRuntime, rn), payload);
                    hashes[rn] = Md5Bytes(payload);
                }
                byte[] xmlPayload = Encoding.ASCII.GetBytes("INDEX_BINARY");
                File.WriteAllBytes(Path.Combine(simAllRuntime, "AssetBundles.xml"), xmlPayload);
                hashes["AssetBundles.xml"] = Md5Bytes(xmlPayload);

                var stageMethod = typeof(ABGraphBuilder).GetMethod("StageOutputsByMode", BindingFlags.Static | BindingFlags.NonPublic);
                stageMethod.Invoke(null, new object[] { graph, layout, simReport, simAllRuntime, simDelivery, cleanPlan, hashes });

                Check(Directory.GetFiles(simDelivery).Length == 0,
                    "WeixinMiniGameThreeStage leaves local StreamingAssets delivery directory completely empty (置空)");
                Check(!Directory.Exists(layout.cdn),
                    "WeixinMiniGameThreeStage omits outPath/<version>/ directory so CDN only needs top-level version.txt + ab/");
                Check(Directory.Exists(layout.sharedAbCdn) && hashes.Values.All(h => File.Exists(Path.Combine(layout.sharedAbCdn, h))),
                    "WeixinMiniGameThreeStage places all content-MD5 AB blobs into shared outPath/ab/ folder");

                cleanPlan.outputRoot = layout.root;
                cleanPlan.cdnDirectory = layout.cdn;
                cleanPlan.buildDirectory = simReport;
                cleanPlan.builtDirectory = simDelivery;
                var pubMethod = typeof(ABGraphBuilder).GetMethod("PublishVersion", BindingFlags.Static | BindingFlags.NonPublic);
                pubMethod.Invoke(null, new object[] { cleanPlan });

                string topVersionPath = Path.Combine(layout.root, "version.txt");
                Check(File.Exists(topVersionPath),
                    "WeixinMiniGameThreeStage publishes top-level outPath/version.txt");
                AutoUpdateMgr.GetResVerByFileName(topVersionPath, out string mgVer, out string mgMasterHash, out _);
                string masterManifestPath = Path.Combine(layout.sharedAbCdn, mgMasterHash + ".txt");
                Check(File.Exists(masterManifestPath),
                    "WeixinMiniGameThreeStage places content-MD5 FileList (<masterHash>.txt) directly inside outPath/ab/");
                Check(ABWeixinMiniGameSetup.ReadBuiltFirstPackagePreloadUrls(graph).Count == 2,
                    "ABWeixinMiniGameSetup.ReadBuiltFirstPackagePreloadUrls reads top-level version.txt + ab/<masterHash>.txt");
                string masterManifestText = File.ReadAllText(masterManifestPath, Encoding.ASCII);
                var loader = new FileListDataLoader(masterManifestText);
                Check(loader.GetEntriesForStage(1, 1).Count == 2, // AssetBundles.xml + Boot
                    "FileListDataLoader parses Tier 1 (FirstPackage) entries accurately");
                Check(loader.GetEntriesForStage(2, 2, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "base" }).Count == 1,
                    "FileListDataLoader filters Tier 2 base entries while skipping unactivated chapter2");
                Check(loader.GetEntriesForChapterGroup("chapter2").Count == 1,
                    "FileListDataLoader extracts chapter2 entries on chapter trigger");
                Check(loader.GetEntriesForStage(3, 3).Count == 1,
                    "FileListDataLoader isolates Tier 3 (OnDemand) entries");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(graph);
            }
        }

        static void WriteSimulatedCdnVersion(string cdnRoot, string version, params (string key, byte[] data, byte tier, string groups)[] items)
        {
            string verDir = Path.Combine(cdnRoot, version);
            Directory.CreateDirectory(verDir);
            var list = new ResListFile();
            foreach (var item in items)
            {
                string md5 = Md5Bytes(item.data);
                File.WriteAllBytes(Path.Combine(verDir, md5), item.data);
                list.AddFile(item.key, md5, item.tier == 1, item.data.Length, item.tier, item.groups);
            }
            string tmp = Path.Combine(verDir, "tmp_list.txt");
            list.SaveToFile(tmp);
            string listMd5 = Md5Bytes(File.ReadAllBytes(tmp));
            string finalList = Path.Combine(verDir, listMd5 + ".txt");
            if (File.Exists(finalList)) File.Delete(tmp); else File.Move(tmp, finalList);
            string verText = "res=" + version + "\r\nfileList=" + listMd5;
            File.WriteAllText(Path.Combine(verDir, "version.txt"), verText, Encoding.ASCII);
            File.WriteAllText(Path.Combine(cdnRoot, "version.txt"), verText, Encoding.ASCII);
        }

        static System.Collections.IEnumerator PumpAutoUpdateToEnd(AutoUpdateMgr mgr, List<AutoUpdateState> statesSeen, List<float> cleanProgressSamples, List<float> verifyProgressSamples)
        {
            bool done = false;
            string error = null;
            mgr.OnStateChanged = s =>
            {
                statesSeen.Add(s);
                if (s == AutoUpdateState.auEnd) done = true;
            };
            mgr.OnError = (t, c) => error = t + ":" + c;

            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (!done && error == null && sw.ElapsedMilliseconds < 20000)
            {
                TimerMgr.Instance.ScaleTick(0.016f);
                TimerMgr.Instance.UnScaleTick(0.016f);
                mgr.Update();
                if (mgr.CleanProcess > 0f && (cleanProgressSamples.Count == 0 || Math.Abs(cleanProgressSamples[cleanProgressSamples.Count - 1] - mgr.CleanProcess) > 0.001f))
                    cleanProgressSamples.Add(mgr.CleanProcess);
                if (mgr.VerifyProcess > 0f && (verifyProgressSamples.Count == 0 || Math.Abs(verifyProgressSamples[verifyProgressSamples.Count - 1] - mgr.VerifyProcess) > 0.001f))
                    verifyProgressSamples.Add(mgr.VerifyProcess);
                yield return null;
            }
            if (error != null || !done)
                throw new InvalidOperationException("AutoUpdate failed or timed out: " + (error ?? ("timeout at state count=" + statesSeen.Count + (statesSeen.Count > 0 ? " last=" + statesSeen[statesSeen.Count - 1] : ""))));
        }

        static System.Collections.IEnumerator ReviewThreeStageCrossVersionMovementChaptersEvictionAndRepair(string cdnRoot, string clientWrite)
        {
            Directory.CreateDirectory(cdnRoot);
            Directory.CreateDirectory(clientWrite);

            byte[] indexV1 = Encoding.ASCII.GetBytes("INDEX_V1");
            byte[] abKeepSameV1 = Encoding.ASCII.GetBytes("HERO_SAME_BYTES_ACROSS_V1_AND_V2");
            byte[] abMoveAndChangeV1 = Encoding.ASCII.GetBytes("MOUNT_OLD_V1_BYTES");
            byte[] abDeletedInV2 = Encoding.ASCII.GetBytes("OBSOLETE_EVENT_V1_BYTES");

            // v1.000: All 3 ABs are in FirstPackage (1:base) and already present in player's local cache!
            WriteSimulatedCdnVersion(cdnRoot, "1.000",
                ("AssetBundles.xml", indexV1, 1, "base"),
                ("ab_keep_same", abKeepSameV1, 1, "base"),
                ("ab_move_changed", abMoveAndChangeV1, 1, "base"),
                ("ab_deleted", abDeletedInV2, 1, "base"));

            using (var server = new LocalCdnServer(cdnRoot))
            {
                var mgr = AutoUpdateMgr.Instance;
                mgr.SetWritePath(clientWrite);
                mgr.CleanFilesPerFrame = 1; // Force multi-frame 0.5 -> 1.0 progress steps!
                mgr.VerifyBytesPerFrame = 65536;

                var states = new List<AutoUpdateState>();
                var cleanSamples = new List<float>();
                var verifySamples = new List<float>();

                mgr.StartAutoUpdate(server.BaseUrl);
                yield return PumpAutoUpdateToEnd(mgr, states, cleanSamples, verifySamples);
                Check(File.Exists(Path.Combine(clientWrite, "ab_keep_same")) &&
                      File.Exists(Path.Combine(clientWrite, "ab_move_changed")) &&
                      File.Exists(Path.Combine(clientWrite, "ab_deleted")),
                    "v1.000 initial cache populated with FirstPackage ABs");

                // v1.100:
                // 1) ab_keep_same moved from FirstPackage (1) -> OnDemand (3), bytes UNCHANGED -> MUST KEEP local file, 0 download!
                // 2) ab_move_changed moved from FirstPackage (1) -> OnDemand (3), bytes CHANGED to V2 -> MUST EVICT stale V1 local file with progress bar, and MUST NOT pre-download V2!
                // 3) ab_deleted completely removed -> MUST EVICT with progress bar!
                // 4) ab_sec_base added in Secondary (2:base) -> MUST download!
                // 5) ab_chap2 (2:chapter2) & ab_chap3 (2:chapter3) added -> MUST NOT download until externally triggered!
                byte[] indexV2 = Encoding.ASCII.GetBytes("INDEX_V2");
                byte[] abMoveAndChangeV2 = Encoding.ASCII.GetBytes("MOUNT_NEW_V2_BYTES_CHANGED");
                byte[] abSecBaseV1 = Encoding.ASCII.GetBytes("LOBBY_SECONDARY_BASE_V1");
                byte[] abChap2V1 = Encoding.ASCII.GetBytes("CHAPTER_2_CONTENT_V1");
                byte[] abChap3V1 = Encoding.ASCII.GetBytes("CHAPTER_3_CONTENT_V1");

                WriteSimulatedCdnVersion(cdnRoot, "1.100",
                    ("AssetBundles.xml", indexV2, 1, "base"),
                    ("ab_keep_same", abKeepSameV1, 3, "ondemand"),
                    ("ab_move_changed", abMoveAndChangeV2, 3, "ondemand"),
                    ("ab_sec_base", abSecBaseV1, 2, "base"),
                    ("ab_chap2", abChap2V1, 2, "chapter2"),
                    ("ab_chap3", abChap3V1, 2, "chapter3"));

                states.Clear(); cleanSamples.Clear();
                mgr.StartAutoUpdate(server.BaseUrl);
                yield return PumpAutoUpdateToEnd(mgr, states, cleanSamples, verifySamples);

                Check(states.Contains(AutoUpdateState.auCleanObsolete) && cleanSamples.Count >= 2 && Math.Abs(mgr.CleanProcess - 1f) < 0.001f,
                    "Obsolete & demoted-changed eviction runs through multi-step progress bar state auCleanObsolete (0 -> 0.5 -> 1.0)");
                Check(File.Exists(Path.Combine(clientWrite, "ab_keep_same")) &&
                      Md5Bytes(File.ReadAllBytes(Path.Combine(clientWrite, "ab_keep_same"))) == Md5Bytes(abKeepSameV1),
                    "v1.0 FirstPackage -> v1.1 OnDemand (unchanged MD5) is preserved locally for zero-traffic reuse");
                Check(!File.Exists(Path.Combine(clientWrite, "ab_move_changed")),
                    "v1.0 FirstPackage -> v1.1 OnDemand (changed MD5) evicts stale V1 cache and does NOT pre-download V2");
                Check(!File.Exists(Path.Combine(clientWrite, "ab_deleted")),
                    "Deleted bundle is evicted from local WritePath");
                Check(File.Exists(Path.Combine(clientWrite, "ab_sec_base")),
                    "Secondary base bundle is downloaded during post-login AutoUpdate");
                Check(!File.Exists(Path.Combine(clientWrite, "ab_chap2")) && !File.Exists(Path.Combine(clientWrite, "ab_chap3")),
                    "Unactivated chapter2 and chapter3 secondary bundles are NOT downloaded during initial login");

                var clientManifestAfterV11 = new ResListFile();
                clientManifestAfterV11.LoadFromFile(Path.Combine(clientWrite, "fileList.txt"));
                Check(string.IsNullOrEmpty(clientManifestAfterV11.GetFileContentMd5("ab_move_changed")) &&
                      string.IsNullOrEmpty(clientManifestAfterV11.GetFileContentMd5("ab_chap2")) &&
                      !string.IsNullOrEmpty(clientManifestAfterV11.GetFileContentMd5("ab_keep_same")),
                    "Local fileList.txt records ONLY actually valid local files (never falsely claims undownloaded Tier 3 or chapter files)");

                // External trigger activates Chapter 2!
                states.Clear();
                mgr.StartGroupAutoUpdate("chapter2", server.BaseUrl);
                yield return PumpAutoUpdateToEnd(mgr, states, cleanSamples, verifySamples);
                Check(File.Exists(Path.Combine(clientWrite, "ab_chap2")) && !File.Exists(Path.Combine(clientWrite, "ab_chap3")),
                    "StartGroupAutoUpdate('chapter2') downloads chapter2 bundle while keeping chapter3 untouched");

                // v1.200 updates BOTH chapter2 and chapter3 -> normal login StartAutoUpdate MUST automatically diff-update activated chapter2 while still skipping chapter3!
                byte[] abChap2V2 = Encoding.ASCII.GetBytes("CHAPTER_2_CONTENT_V2_HOTFIXED");
                byte[] abChap3V2 = Encoding.ASCII.GetBytes("CHAPTER_3_CONTENT_V2_HOTFIXED");
                WriteSimulatedCdnVersion(cdnRoot, "1.200",
                    ("AssetBundles.xml", indexV2, 1, "base"),
                    ("ab_keep_same", abKeepSameV1, 3, "ondemand"),
                    ("ab_move_changed", abMoveAndChangeV2, 3, "ondemand"),
                    ("ab_sec_base", abSecBaseV1, 2, "base"),
                    ("ab_chap2", abChap2V2, 2, "chapter2"),
                    ("ab_chap3", abChap3V2, 2, "chapter3"));

                states.Clear();
                mgr.StartAutoUpdate(server.BaseUrl);
                yield return PumpAutoUpdateToEnd(mgr, states, cleanSamples, verifySamples);
                Check(Md5Bytes(File.ReadAllBytes(Path.Combine(clientWrite, "ab_chap2"))) == Md5Bytes(abChap2V2),
                    "Previously triggered chapter2 automatically joins post-login differential AutoUpdate in v1.200");
                Check(!File.Exists(Path.Combine(clientWrite, "ab_chap3")),
                    "Never-triggered chapter3 remains skipped in v1.200");

                // Resource Repair Test: corrupt ab_chap2 bytes, delete ab_sec_base, plant orphan junk file, leave ab_keep_same intact!
                File.WriteAllBytes(Path.Combine(clientWrite, "ab_chap2"), Encoding.ASCII.GetBytes("CORRUPTED_TRUNCATED_GARBAGE"));
                File.Delete(Path.Combine(clientWrite, "ab_sec_base"));
                string orphanPath = Path.Combine(clientWrite, "orphan_stale_temp.ab");
                File.WriteAllBytes(orphanPath, Encoding.ASCII.GetBytes("JUNK"));

                states.Clear(); cleanSamples.Clear(); verifySamples.Clear();
                int reqBeforeRepair = server.RequestCount;
                mgr.StartRepairAutoUpdate(server.BaseUrl, fullReset: false);
                yield return PumpAutoUpdateToEnd(mgr, states, cleanSamples, verifySamples);

                Check(states.Contains(AutoUpdateState.auVerifyLocal) && Math.Abs(mgr.VerifyProcess - 1f) < 0.001f,
                    "Resource Repair runs auVerifyLocal state and advances VerifyProcess to 1.0");
                Check(states.Contains(AutoUpdateState.auCleanObsolete) && !File.Exists(orphanPath),
                    "Resource Repair cleans corrupted and orphan files through auCleanObsolete");
                Check(Md5Bytes(File.ReadAllBytes(Path.Combine(clientWrite, "ab_chap2"))) == Md5Bytes(abChap2V2) &&
                      Md5Bytes(File.ReadAllBytes(Path.Combine(clientWrite, "ab_sec_base"))) == Md5Bytes(abSecBaseV1),
                    "Resource Repair accurately re-downloads corrupted ab_chap2 and missing ab_sec_base");
                // Requests during repair: 1 (version.txt) + 1 (<fileList>.txt) + 2 (ab_chap2 + ab_sec_base) = 4 requests (intact AssetBundles.xml & ab_keep_same NOT re-downloaded!)
                Check(server.RequestCount - reqBeforeRepair == 4,
                    "Incremental Resource Repair re-downloads ONLY the 2 broken/missing files (intact files cost 0 traffic)");
            }
        }

        static void WriteSimulatedMiniGameSharedAbCdnVersion(string cdnRoot, string version, params (string key, byte[] data, byte tier, string groups)[] items)
        {
            string abDir = Path.Combine(cdnRoot, "ab");
            Directory.CreateDirectory(abDir);
            var list = new ResListFile();
            foreach (var item in items)
            {
                string md5 = Md5Bytes(item.data);
                File.WriteAllBytes(Path.Combine(abDir, md5), item.data);
                list.AddFile(item.key, md5, item.tier == 1, item.data.Length, item.tier, item.groups);
            }
            string tmp = Path.Combine(abDir, "tmp_list.txt");
            list.SaveToFile(tmp);
            string listMd5 = Md5Bytes(File.ReadAllBytes(tmp));
            string finalList = Path.Combine(abDir, listMd5 + ".txt");
            if (File.Exists(finalList)) File.Delete(tmp); else File.Move(tmp, finalList);
            string verText = "res=" + version + "\r\nfileList=" + listMd5;
            File.WriteAllText(Path.Combine(cdnRoot, "version.txt"), verText, Encoding.ASCII);
        }

        static System.Collections.IEnumerator ReviewMiniGameProxyBridgeViaAutoUpdateMgr(string cdnRoot)
        {
            Directory.CreateDirectory(cdnRoot);
            byte[] bootAb = Encoding.ASCII.GetBytes("WX_BOOT_TIER1_V1");
            byte[] lobbyAb = Encoding.ASCII.GetBytes("WX_LOBBY_TIER2_BASE_V1");
            byte[] chap2Ab = Encoding.ASCII.GetBytes("WX_CHAP2_TIER2_V1");
            byte[] onDemandAb = Encoding.ASCII.GetBytes("WX_BOSS_TIER3_ONDEMAND_V1");

            WriteSimulatedMiniGameSharedAbCdnVersion(cdnRoot, "1.000",
                ("ab_wx_boot", bootAb, 1, "base"),
                ("ab_wx_lobby", lobbyAb, 2, "base"),
                ("ab_wx_chap2", chap2Ab, 2, "chapter2"),
                ("ab_wx_boss", onDemandAb, 3, "ondemand"));

            var mgr = AutoUpdateMgr.Instance;
            bool prevBridge = mgr.UseMiniGameProxyBridge;
            var proxy = MiniGame_ResProxyMgr.EnsureHost();
            proxy.ClearCacheTrackingForTest();
            mgr.SetWritePath(Path.Combine(cdnRoot, "_unusedWrite")); // Reset ActivatedGroups to {"base"} without creating WritePath!
            mgr.UseMiniGameProxyBridge = true;
            mgr.CleanFilesPerFrame = 1;

            try
            {
                using (var server = new LocalCdnServer(cdnRoot))
                {
                    var states = new List<AutoUpdateState>();
                    var cleanSamples = new List<float>();
                    var verifySamples = new List<float>();

                    // 1) Stage 1 startup loading: StartFirstPackageAutoUpdate -> fetches ONLY Tier 1 from /ab/<contentMd5> via UnityWebRequest
                    mgr.StartFirstPackageAutoUpdate(server.BaseUrl);
                    yield return PumpAutoUpdateToEnd(mgr, states, cleanSamples, verifySamples);
                    var cachedAfterFirst = proxy.GetKnownCachedMd5s();
                    Check(proxy.CurrentMapper != null &&
                          cachedAfterFirst.Contains(Md5Bytes(bootAb)) &&
                          !cachedAfterFirst.Contains(Md5Bytes(lobbyAb)) &&
                          !cachedAfterFirst.Contains(Md5Bytes(onDemandAb)),
                        "WeChat MiniGame bridge StartFirstPackageAutoUpdate preloads ONLY Tier 1 from shared /ab/ via UnityWebRequest");

                    // 2) Stage 2 post-login secondary download: unified StartAutoUpdate(url) -> skips Tier 1, downloads Tier 2 base, skips chapter2 & Tier 3!
                    states.Clear();
                    int reqBeforeSec = server.RequestCount;
                    mgr.StartAutoUpdate(server.BaseUrl);
                    yield return PumpAutoUpdateToEnd(mgr, states, cleanSamples, verifySamples);
                    var cachedAfterSec = proxy.GetKnownCachedMd5s();
                    // Requests: 1 (version.txt) + 1 (<fileList>.txt) + 1 (lobbyAb) = 3 requests (bootAb skipped via cache hit!)
                    Check(server.RequestCount - reqBeforeSec == 3 &&
                          cachedAfterSec.Contains(Md5Bytes(lobbyAb)) &&
                          !cachedAfterSec.Contains(Md5Bytes(chap2Ab)) &&
                          !cachedAfterSec.Contains(Md5Bytes(onDemandAb)),
                        "Unified StartAutoUpdate on WeChat MiniGame bridge downloads ONLY Tier 2 base without HttpWebRequest or duplicate Tier 1 traffic");

                    // 3) Chapter 2 external trigger via unified StartGroupAutoUpdate
                    states.Clear();
                    mgr.StartGroupAutoUpdate("chapter2", server.BaseUrl);
                    yield return PumpAutoUpdateToEnd(mgr, states, cleanSamples, verifySamples);
                    Check(proxy.GetKnownCachedMd5s().Contains(Md5Bytes(chap2Ab)),
                        "Unified StartGroupAutoUpdate('chapter2') works through WeChat MiniGame proxy bridge");

                    // 4) Hot-update v1.100: bootAb moved to Tier 3 unchanged, lobbyAb updated to V2 -> obsolete V1 evicted via auCleanObsolete!
                    byte[] lobbyAbV2 = Encoding.ASCII.GetBytes("WX_LOBBY_TIER2_BASE_V2_HOTFIXED");
                    WriteSimulatedMiniGameSharedAbCdnVersion(cdnRoot, "1.100",
                        ("ab_wx_boot", bootAb, 3, "ondemand"),
                        ("ab_wx_lobby", lobbyAbV2, 2, "base"),
                        ("ab_wx_chap2", chap2Ab, 2, "chapter2"),
                        ("ab_wx_boss", onDemandAb, 3, "ondemand"));

                    states.Clear(); cleanSamples.Clear();
                    mgr.StartAutoUpdate(server.BaseUrl);
                    yield return PumpAutoUpdateToEnd(mgr, states, cleanSamples, verifySamples);
                    var cachedAfterV11 = proxy.GetKnownCachedMd5s();
                    Check(states.Contains(AutoUpdateState.auCleanObsolete) &&
                          !cachedAfterV11.Contains(Md5Bytes(lobbyAb)) &&
                          cachedAfterV11.Contains(Md5Bytes(lobbyAbV2)) &&
                          cachedAfterV11.Contains(Md5Bytes(bootAb)),
                        "WeChat MiniGame bridge evicts obsolete MD5s with progress bar while preserving unchanged Tier 1->Tier 3 cache");
                }
            }
            finally
            {
                mgr.UseMiniGameProxyBridge = prevBridge;
                proxy.ClearCacheTrackingForTest();
                if (proxy != null && proxy.gameObject != null)
                    UnityEngine.Object.DestroyImmediate(proxy.gameObject);
            }
        }

        static void ReviewLoginCollectionLocksAndDeduplication(string assetRoot)
        {
            Directory.CreateDirectory(assetRoot + "/UI");
            File.WriteAllText(assetRoot + "/UI/LoginPanel.txt", "login panel");
            File.WriteAllText(assetRoot + "/UI/BagPanel.txt", "bag panel");
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

            string loginGuid = AssetDatabase.AssetPathToGUID(assetRoot + "/UI/LoginPanel.txt");
            string folderGuid = AssetDatabase.AssetPathToGUID(assetRoot + "/UI");

            // 1) 2-Stage AppSplit: Login Collection locks to FirstPackage (首包输出)
            var twoStage = ScriptableObject.CreateInstance<ABBuildGraph>();
            // 2) 3-Stage MiniGame: Login Collection locks to Secondary (二次下载输出)
            var threeStage = ScriptableObject.CreateInstance<ABBuildGraph>();
            ABBuildGraphWindow window = null;
            try
            {
                twoStage.CreateDefault();
                twoStage.ApplyDeliveryMode(ABDeliveryMode.AppSplit);
                int locked2 = ABLoginCollectionTracker.ApplyCollectedAssets(twoStage, new[] { assetRoot + "/UI/LoginPanel.txt" }, "TestLogin2Stage");
                Check(locked2 == 1, "2-stage Login Collection locks collected asset GUID");
                var pack2 = twoStage.nodes.First(n => n.kind == BuildNodeKind.Pack && n.collectedLocked);
                var firstOut2 = twoStage.FindOutputByTier(ABDeliveryTier.FirstPackage);
                Check(pack2.collectedTier == ABDeliveryTier.FirstPackage && twoStage.edges.Any(e => e.from == pack2.id && e.to == firstOut2.id),
                    "2-stage Login Collection connects locked branch to FirstPackage (首包输出)");

                threeStage.CreateDefault();
                threeStage.ApplyDeliveryMode(ABDeliveryMode.WeixinMiniGameThreeStage);
                // Put entire UI folder (containing both LoginPanel & BagPanel) into OnDemand custom node, then run Login Collection for LoginPanel!
                var sAll = threeStage.nodes.First(n => n.kind == BuildNodeKind.Source);
                var pAll = threeStage.nodes.First(n => n.kind == BuildNodeKind.Pack);
                sAll.sourceGuids.Add(folderGuid);
                var outOnDemand = threeStage.FindOutputByTier(ABDeliveryTier.OnDemand);
                threeStage.edges.RemoveAll(e => e.from == pAll.id);
                threeStage.edges.Add(new BuildEdge(pAll.id, outOnDemand.id));

                int locked3 = ABLoginCollectionTracker.ApplyCollectedAssets(threeStage, new[] { loginGuid }, "TestLogin3Stage");
                var srcLocked = threeStage.nodes.First(n => n.kind == BuildNodeKind.Source && n.collectedLocked);
                var packLocked = threeStage.nodes.First(n => n.kind == BuildNodeKind.Pack && n.collectedLocked);
                var outFirst3 = threeStage.FindOutputByTier(ABDeliveryTier.FirstPackage);
                var outSecondary = threeStage.FindOutputByTier(ABDeliveryTier.Secondary);
                Check(locked3 == 1 && packLocked.collectedTier == ABDeliveryTier.FirstPackage &&
                      threeStage.edges.Any(e => e.from == packLocked.id && e.to == outFirst3.id),
                    "3-stage Login Collection connects locked branch to FirstPackage (首包输出)");

                var plan3 = ABGraphPlanner.Evaluate(threeStage);
                Check(plan3.Valid, "Locked Login Collection node coexists with broad folder rule via priority deduplication without duplicate-hit error");
                var loginBundle = plan3.bundles.First(b => b.assets.Contains(assetRoot + "/UI/LoginPanel.txt"));
                var bagBundle = plan3.bundles.First(b => b.assets.Contains(assetRoot + "/UI/BagPanel.txt"));
                Check(loginBundle.effectiveTier == ABDeliveryTier.FirstPackage && bagBundle.effectiveTier == ABDeliveryTier.OnDemand,
                    "LoginPanel is locked into FirstPackage while sibling BagPanel remains in OnDemand");

                // Test ALL deletion / disconnection / demotion guards!
                window = ABBuildGraphWindow.Open();
                window.SetGraph(threeStage);
                var winType = typeof(ABBuildGraphWindow);
                var flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

                // Attempt 1: Delete locked Source node
                winType.GetField("selectedNode", flags).SetValue(window, srcLocked.id);
                winType.GetMethod("DeleteSelected", flags).Invoke(window, null);
                Check(threeStage.nodes.Contains(srcLocked) && window.LastLockWarning.Contains("首包"),
                    "Deleting locked Login Collection Source node is blocked with explicit reason");

                // Attempt 2: Disconnect locked edge
                var lockedEdge = threeStage.edges.First(e => e.from == packLocked.id && e.to == outFirst3.id);
                winType.GetMethod("Disconnect", flags).Invoke(window, new object[] { lockedEdge });
                Check(threeStage.edges.Contains(lockedEdge),
                    "Disconnecting locked Login Collection edge is blocked");

                // Attempt 3: Demote locked Pack to Secondary, OnDemand, or null via SetPackOutput
                window.SetPackOutput(threeStage, packLocked.id, null);
                window.SetPackOutput(threeStage, packLocked.id, outSecondary.id);
                window.SetPackOutput(threeStage, packLocked.id, outOnDemand.id);
                Check(threeStage.edges.Any(e => e.from == packLocked.id && e.to == outFirst3.id) &&
                      !threeStage.edges.Any(e => e.from == packLocked.id && e.to == outSecondary.id) &&
                      !threeStage.edges.Any(e => e.from == packLocked.id && e.to == outOnDemand.id),
                    "Demoting or disconnecting locked Pack via output selector is blocked");

                // Attempt 4: Batch branch disconnect/delete via ABOutputBranchEditor
                bool batchRejected = false;
                try { ABOutputBranchEditor.Preview(threeStage, outFirst3.id, new[] { packLocked.id }, false); }
                catch (InvalidOperationException ex) { batchRejected = ex.Message.Contains("不允许删除"); }
                Check(batchRejected, "ABOutputBranchEditor blocks batch disconnect/delete of locked Login Collection branch");

                // Attempt 5: Delete protected fixed role Output node
                winType.GetField("selectedNode", flags).SetValue(window, outOnDemand.id);
                winType.GetMethod("DeleteSelected", flags).Invoke(window, null);
                Check(threeStage.nodes.Contains(outOnDemand),
                    "Deleting fixed role Output node in 3-stage mode is blocked");
            }
            finally
            {
                if (window != null) window.Close();
                UnityEngine.Object.DestroyImmediate(twoStage);
                UnityEngine.Object.DestroyImmediate(threeStage);
            }
        }

        static void ReviewWeixinOneClickSetupTool()
        {
            var graph = ScriptableObject.CreateInstance<ABBuildGraph>();
            try
            {
                graph.CreateDefault();
                graph.compression = BundleCompression.Lzma;
                var report = ABWeixinMiniGameSetup.ApplyOneClickSetup(new ABWeixinMiniGameSetup.Options
                {
                    targetGraph = graph,
                    createOrLoadDefaultGraph = false,
                    onDemandWarnMB = 1.5f,
                    onDemandErrorMB = 4.0f,
                    blockBuildOnOversizeOnDemand = true
                });

                Check(graph.deliveryMode == ABDeliveryMode.WeixinMiniGameThreeStage &&
                      graph.compression == BundleCompression.Lz4 &&
                      graph.nodes.Count(n => n.kind == BuildNodeKind.Output) == 3 &&
                      Math.Abs(graph.onDemandWarnMB - 1.5f) < 0.001f &&
                      graph.blockBuildOnOversizeOnDemand,
                    "One-click WeChat setup upgrades ABBuildGraph to 3-stage WeixinMiniGame + LZ4 + thresholds");
                Check(PlayerSettings.WebGL.dataCaching == false,
                    "One-click WeChat setup disables PlayerSettings.WebGL.dataCaching");

                string mergedIds = ABWeixinMiniGameSetup.EnsureSemicolonTokens("StreamingAssets;", "ab", "StreamingAssets");
                string mergedEx = ABWeixinMiniGameSetup.EnsureSemicolonTokens("json;", "json", "txt");
                Check(mergedIds == "StreamingAssets;ab;" && mergedEx == "json;txt;",
                    "One-click WeChat token merger preserves existing tokens while adding ab; and txt;");

                if (report.wxConfigAsset != null)
                {
                    var so = new SerializedObject(report.wxConfigAsset);
                    var proj = so.FindProperty("ProjectConf");
                    var comp = so.FindProperty("CompileOptions");
                    Check(proj.FindPropertyRelative("bundlePathIdentifier").stringValue.Contains("ab;") &&
                          proj.FindPropertyRelative("bundleExcludeExtensions").stringValue.Contains("txt;") &&
                          proj.FindPropertyRelative("bundleHashLength").intValue == 32 &&
                          comp.FindPropertyRelative("DeleteStreamingAssets").boolValue,
                        "One-click WeChat setup synchronizes MiniGameConfig.asset cache & hot-update safety fields");
                }

                // Verify WeChat DevTools & WXConvertCore directory merge + project.config.json urlCheck + built-in local debug CDN server!
                string wxTestRoot = Path.Combine(Path.GetTempPath(), "WXDevToolsReview_" + Guid.NewGuid().ToString("N").Substring(0, 8));
                try
                {
                    string wxDst = Path.Combine(wxTestRoot, "wxbuild");
                    string wxWebgl = Path.Combine(wxDst, "webgl");
                    string wxMiniGame = Path.Combine(wxDst, "minigame");
                    string cdnOut = Path.Combine(wxTestRoot, "cdnOut");
                    Directory.CreateDirectory(wxWebgl);
                    Directory.CreateDirectory(wxMiniGame);
                    Directory.CreateDirectory(cdnOut);

                    File.WriteAllText(Path.Combine(wxWebgl, "123456.webgl.data.unityweb.bin.br"), "BR_DATA");
                    File.WriteAllText(Path.Combine(wxWebgl, "ignore_me.html"), "HTML");
                    File.WriteAllText(Path.Combine(wxMiniGame, "project.config.json"), "{\n  \"setting\": {\n    \"urlCheck\": true\n  }\n}", Encoding.UTF8);

                    int mergedCount = ABWeixinMiniGameSetup.MergeWxWebGlDataIntoCdnRoot(wxDst, cdnOut);
                    Check(mergedCount == 1 && File.Exists(Path.Combine(cdnOut, "123456.webgl.data.unityweb.bin.br")) &&
                          !File.Exists(Path.Combine(cdnOut, "ignore_me.html")),
                        "MergeWxWebGlDataIntoCdnRoot merges WX webgl data package into unified CDN folder");

                    bool changedUrlCheck = ABWeixinMiniGameSetup.SetMiniGameProjectUrlCheck(wxMiniGame, false);
                    Check(changedUrlCheck && File.ReadAllText(Path.Combine(wxMiniGame, "project.config.json")).Contains("\"urlCheck\": false"),
                        "SetMiniGameProjectUrlCheck toggles urlCheck in WeChat DevTools project.config.json");

                    // Verify built-in local debug CDN HTTP server with CORS header
                    var tcp = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
                    tcp.Start(); int freePort = ((IPEndPoint)tcp.LocalEndpoint).Port; tcp.Stop();
                    string localUrl = ABWeixinMiniGameSetup.StartLocalDebugCdn(cdnOut, freePort, savePreference: false);
                    try
                    {
                        var req = (HttpWebRequest)WebRequest.Create(localUrl + "/123456.webgl.data.unityweb.bin.br");
                        using (var resp = (HttpWebResponse)req.GetResponse())
                        using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.ASCII))
                        {
                            Check(resp.Headers["Access-Control-Allow-Origin"] == "*" && sr.ReadToEnd() == "BR_DATA",
                                "Built-in WeChat DevTools local debug CDN serves merged package with CORS enabled");
                        }
                    }
                    finally
                    {
                        ABWeixinMiniGameSetup.StopLocalDebugCdn();
                    }

                    // Verify Guided 4-Step Wizard auto-graph discovery + WASM profile collection & split size summary
                    var autoGraph = ABWeixinMiniGameSetup.FindExistingThreeStageGraph();
                    Check(autoGraph != null,
                        "FindExistingThreeStageGraph auto-discovers existing project three-stage ABBuildGraph");

                    var wizWin = ABWeixinMiniGameSetupWindow.Open(null);
                    try
                    {
                        Check(wizWin != null && wizWin.IsGuidedMode && wizWin.CurrentWizardStep == 1 && wizWin.BoundGraph != null,
                            "ABWeixinMiniGameSetupWindow opens in 4-step Guided Mode at Step 1 with auto-bound ABBuildGraph");
                        ABFieldHelpWindow.Open("微信小游戏 AppID", ABWeixinMiniGameSetupWindow.WeixinAppIdHelpText);
                        Check(ABFieldHelpWindow.LastOpenedText.Contains("https://mp.weixin.qq.com/") &&
                              ABFieldHelpWindow.LastOpenedText.Contains("服务类目"),
                            "WeixinAppIdHelpText provides copyable official WeChat MP registration URL and 3-step AppID guide");
                    }
                    finally
                    {
                        if (wizWin != null) wizWin.Close();
                    }

                    string modernNode = ABWeixinWasmSplitter.DetectModernNodeExecutable(out int nodeMajor);
                    Check(!string.IsNullOrEmpty(modernNode) && nodeMajor >= 14,
                        "ABWeixinWasmSplitter.DetectModernNodeExecutable detects modern Node.js >= v14 (" + nodeMajor + ")");

                    string testAppId = "wxreview_" + Guid.NewGuid().ToString("N").Substring(0, 8);
                    try
                    {
                        File.WriteAllText(
                            Path.Combine(wxMiniGame, "game.js"),
                            "GameGlobal.managerConfig = { CODE_FILE_MD5: \"a1b2c3d4e5f60123456789abcdef0123\" };",
                            Encoding.UTF8);
                        File.WriteAllText(Path.Combine(wxMiniGame, "webgl.wasm.symbols.unityweb"), "{\"0\":\"_main\"}", Encoding.UTF8);

                        string codeSplitDir = Path.Combine(wxMiniGame, ".plugincache", "codesplit", testAppId + "_a1b2c3d4_1");
                        Directory.CreateDirectory(codeSplitDir);
                        File.WriteAllText(
                            Path.Combine(codeSplitDir, testAppId + "_a1b2c3d4_1_primary.txt"),
                            "当前首包函数:\n_main\n_il2cpp_init\n",
                            Encoding.UTF8);
                        File.WriteAllText(
                            Path.Combine(codeSplitDir, testAppId + "_a1b2c3d4_1_increment.txt"),
                            "新增收集函数:\n_il2cpp_init\n_MiniGameBootEntry_Start\n",
                            Encoding.UTF8);

                        int extractedCount = ABWeixinWasmSplitter.ExtractAndSaveCollectedFunctions(wxMiniGame, testAppId);
                        bool hasSaved = ABWeixinWasmSplitter.HasSavedFunctionProfile(testAppId, out string savedFuncPath, out int savedCount, out string savedReferMd5);
                        Check(extractedCount == 3 && hasSaved && savedCount == 3 &&
                              savedReferMd5 == "a1b2c3d4e5f60123456789abcdef0123" &&
                              ABWeixinWasmSplitter.HasExportedSymbolFile(wxMiniGame),
                            "ABWeixinWasmSplitter extracts, deduplicates, and persists first-package WASM function profile & refer CODE_FILE_MD5");

                        string primaryWasmDir = Path.Combine(wxMiniGame, "wasmcode");
                        string secondaryWasmDir = Path.Combine(wxMiniGame, "wasmcode1");
                        Directory.CreateDirectory(primaryWasmDir);
                        Directory.CreateDirectory(secondaryWasmDir);
                        File.WriteAllBytes(Path.Combine(primaryWasmDir, "a1b2c3d4.webgl.wasm.code.unityweb.wasm.br"), new byte[2 * 1024 * 1024]);
                        File.WriteAllBytes(Path.Combine(secondaryWasmDir, "a1b2c3d4.webgl.wasm.code.unityweb.wasm.br"), new byte[6 * 1024 * 1024]);

                        var sizeSummary = ABWeixinWasmSplitter.InspectSplitSizes(wxMiniGame);
                        Check(sizeSummary.hasCodeSplit &&
                              sizeSummary.secondarySubpackageCount == 1 &&
                              sizeSummary.primaryWasmBytes == 2 * 1024 * 1024 &&
                              sizeSummary.secondaryWasmBytes == 6 * 1024 * 1024 &&
                              sizeSummary.FormatSummary().Contains("首屏减负 75%"),
                            "ABWeixinWasmSplitter.InspectSplitSizes reports primary wasmcode vs deferred secondary wasmcode1 byte sizes");
                    }
                    finally
                    {
                        try
                        {
                            string fnFile = ABWeixinWasmSplitter.GetSavedFunctionListFilePath(testAppId);
                            string md5File = ABWeixinWasmSplitter.GetSavedReferMd5FilePath(testAppId);
                            if (File.Exists(fnFile)) File.Delete(fnFile);
                            if (File.Exists(md5File)) File.Delete(md5File);
                        }
                        catch { }
                    }
                }
                finally
                {
                    try { if (Directory.Exists(wxTestRoot)) Directory.Delete(wxTestRoot, true); } catch { }
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(graph);
            }
        }

        static void ReviewCommentBoxesAndPerSubdirectoryPacking(string assetRoot)
        {
            string parentRoot = assetRoot + "/ParentRoot";
            Directory.CreateDirectory(parentRoot + "/SubA/Deep");
            Directory.CreateDirectory(parentRoot + "/SubB");
            Directory.CreateDirectory(assetRoot + "/ImportRoot/Alpha");
            Directory.CreateDirectory(assetRoot + "/ImportRoot/Beta");

            File.WriteAllText(parentRoot + "/root_direct.txt", "ROOT_DIRECT");
            File.WriteAllText(parentRoot + "/SubA/a1.txt", "SUB_A_DIRECT");
            File.WriteAllText(parentRoot + "/SubA/Deep/a2.txt", "SUB_A_DEEP");
            File.WriteAllText(parentRoot + "/SubB/b1.txt", "SUB_B_DIRECT");
            File.WriteAllText(assetRoot + "/ImportRoot/Alpha/alpha.txt", "ALPHA");
            File.WriteAllText(assetRoot + "/ImportRoot/Beta/beta.txt", "BETA");
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

            var graph = ScriptableObject.CreateInstance<ABBuildGraph>();
            ABBuildGraphWindow window = null;
            try
            {
                // 1) Test PackMode.PerSubdirectory with subdirectoryRecursive = true vs false on a SINGLE Source -> Pack branch
                graph.CreateDefault();
                var src = graph.nodes.First(n => n.kind == BuildNodeKind.Source);
                var pack = graph.nodes.First(n => n.kind == BuildNodeKind.Pack);
                src.sourceGuids.Add(AssetDatabase.AssetPathToGUID(parentRoot));
                src.recursive = true;
                pack.packMode = PackMode.PerSubdirectory;
                pack.subdirectoryRecursive = true;

                var planRec = ABGraphPlanner.Evaluate(graph);
                Check(planRec.Valid && planRec.bundles.Count == 3,
                    "PackMode.PerSubdirectory (recursive=true) produces 3 bundles (root direct + SubA + SubB) from 1 Source->Pack branch");
                var rootBundle = planRec.bundles.First(b => b.assets.Contains(parentRoot + "/root_direct.txt"));
                var subABundle = planRec.bundles.First(b => b.assets.Contains(parentRoot + "/SubA/a1.txt"));
                var subBBundle = planRec.bundles.First(b => b.assets.Contains(parentRoot + "/SubB/b1.txt"));
                Check(rootBundle.assets.Count == 1 &&
                      subABundle.assets.Count == 2 && subABundle.assets.Contains(parentRoot + "/SubA/Deep/a2.txt") &&
                      subBBundle.assets.Count == 1,
                    "PackMode.PerSubdirectory (recursive=true) merges 2nd/3rd-level descendants into 1st-level subfolder AB while keeping root direct files separate");
                Check(ABBundleDisplay.Kind(subABundle, planRec) == "子目录包" && ABBundleDisplay.Title(subABundle).Contains("SubA"),
                    "ABBundleDisplay labels PerSubdirectory bundle as 子目录包 with subfolder title");

                using (var job = new ABPreviewJob(graph, null, 2))
                {
                    // Comment Box edits are view-only and must NOT invalidate ABPreviewJob snapshot!
                    var wrapped = graph.WrapNodesInComment(new[] { src, pack }, "子目录省节点组");
                    Check(wrapped != null && wrapped.moveContainedNodes && graph.GetNodesInsideComment(wrapped).Count == 2,
                        "WrapNodesInComment wraps selected nodes with moveContainedNodes=true by default");
                    wrapped.position += new Vector2(8f, 4f);
                    Check(job.Matches(graph),
                        "Comment Box creation and movement preserve preview snapshot without triggering redundant scan");

                    // Toggling subdirectoryRecursive IS semantic and MUST invalidate ABPreviewJob snapshot!
                    pack.subdirectoryRecursive = false;
                    Check(!job.Matches(graph),
                        "Toggling subdirectoryRecursive invalidates preview snapshot");
                    job.Cancel();
                }

                var planDirectOnly = ABGraphPlanner.Evaluate(graph);
                Check(planDirectOnly.Valid && planDirectOnly.bundles.Count == 3 &&
                      !planDirectOnly.explicitAssets.Contains(parentRoot + "/SubA/Deep/a2.txt") &&
                      planDirectOnly.bundles.First(b => b.assets.Contains(parentRoot + "/SubA/a1.txt")).assets.Count == 1,
                    "PackMode.PerSubdirectory (recursive=false) packs only 1st-level subfolder direct assets and skips deeper nested folders");

                // 2) Test Directory Importer wrapInComment + ArrangeRecipe refit + Safe Comment Delete (preserving child nodes)
                string importParent = assetRoot + "/ImportRoot";
                var previewEntries = ABDirectoryRuleImporter.Preview(graph, importParent, PackMode.Together, true);
                var importRes = ABDirectoryRuleImporter.Apply(
                    graph,
                    importParent,
                    PackMode.Together,
                    true,
                    previewEntries.Where(e => e.available).Select(e => e.guid),
                    wrapInComment: true);
                Check(importRes.count == 2 && importRes.comment != null &&
                      graph.GetNodesInsideComment(importRes.comment).Count == importRes.createdNodes.Count,
                    "ABDirectoryRuleImporter(wrapInComment=true) wraps newly imported branches in a Comment Box");

                window = ABBuildGraphWindow.Open();
                window.SetGraph(graph);
                var winType = typeof(ABBuildGraphWindow);
                var flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

                // ArrangeRecipe keeps comment members grouped and auto-refits comment bounds
                Check(window.ArrangeRecipe(graph), "ArrangeRecipe succeeds on graph with Comment Boxes");
                Check(importRes.createdNodes.All(n => ABBuildGraph.IsNodeInsideComment(n, importRes.comment)),
                    "ArrangeRecipe preserves Comment Box grouping and auto-refits bounds around rearranged child nodes");

                // Deleting selected Comment Box removes ONLY the Comment Box and preserves all enclosed BuildNodes!
                int nodeCountBeforeDelete = graph.nodes.Count;
                int commentCountBeforeDelete = graph.comments.Count;
                winType.GetField("selectedNode", flags).SetValue(window, null);
                winType.GetField("selectedComment", flags).SetValue(window, importRes.comment.id);
                winType.GetMethod("DeleteSelected", flags).Invoke(window, null);
                Check(graph.comments.Count == commentCountBeforeDelete - 1 &&
                      !graph.comments.Any(c => c.id == importRes.comment.id) &&
                      graph.nodes.Count == nodeCountBeforeDelete,
                    "Deleting a Comment Box deletes only the Comment Box and keeps all enclosed nodes intact");

                // 3) Real Chinese directory names + custom group name with spaces (e.g. 宗师之上 逻辑资源 / 公式,动作,受击,技能,角色)
                // Verifies UTF-8 RuntimeBundleName avoids equal-length Chinese '?' MD5 collision AND builds real ABs cleanly!
                string cnParent = assetRoot + "/宗师之上/逻辑资源";
                string[] cnSubDirs = { "公式", "动作", "受击", "技能", "角色" };
                foreach (string sub in cnSubDirs)
                {
                    Directory.CreateDirectory(cnParent + "/" + sub);
                    File.WriteAllText(cnParent + "/" + sub + "/sample_" + sub + ".txt", "CN_PAYLOAD_" + sub, Encoding.UTF8);
                }
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

                var cnGraph = ScriptableObject.CreateInstance<ABBuildGraph>();
                try
                {
                    cnGraph.CreateDefault();
                    cnGraph.target = EditorUserBuildSettings.activeBuildTarget;
                    cnGraph.useProjectVersion = false;
                    cnGraph.releaseVersion = "1.000";
                    cnGraph.outputRoot = "outPath/CnSubdirReview_" + Guid.NewGuid().ToString("N").Substring(0, 6);
                    var cnSrc = cnGraph.nodes.First(n => n.kind == BuildNodeKind.Source);
                    var cnPack = cnGraph.nodes.First(n => n.kind == BuildNodeKind.Pack);
                    cnSrc.sourceGuids.Add(AssetDatabase.AssetPathToGUID(cnParent));
                    cnPack.packMode = PackMode.PerSubdirectory;
                    cnPack.subdirectoryRecursive = true;
                    cnPack.customBundleName = true;
                    cnPack.bundleName = "宗师之上 逻辑资源";

                    var cnBuilt = ABGraphBuilder.Build(cnGraph, false);
                    Check(cnBuilt.Valid && cnBuilt.bundles.Count == cnSubDirs.Length,
                        "Chinese equal-length subdirectories (公式/动作/受击/技能/角色) under PerSubdirectory build 5 distinct ABs without MD5 collision");
                    Check(cnBuilt.bundles.Select(b => ABGraphPlanner.RuntimeBundleName(b.name)).Distinct(StringComparer.Ordinal).Count() == cnSubDirs.Length,
                        "All 5 Chinese subdirectory bundles produce unique UTF-8 filename MD5s");
                    var skillBundle = cnBuilt.bundles.First(b => b.assets.Any(a => a.Contains("/技能/")));
                    var loadedCnAb = AssetBundle.LoadFromFile(Path.Combine(cnBuilt.builtDirectory, ABGraphPlanner.RuntimeBundleName(skillBundle.name)));
                    try
                    {
                        Check(loadedCnAb != null && loadedCnAb.GetAllAssetNames().Length == 1,
                            "Built Chinese subdirectory AssetBundle loads cleanly from runtime MD5 filename");
                    }
                    finally
                    {
                        if (loadedCnAb != null) loadedCnAb.Unload(true);
                    }
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(cnGraph);
                }
            }
            finally
            {
                if (window != null) window.Close();
                UnityEngine.Object.DestroyImmediate(graph);
            }
        }
    }
}
