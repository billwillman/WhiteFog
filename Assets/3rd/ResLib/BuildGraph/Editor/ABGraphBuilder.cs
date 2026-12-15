using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace ResourceBuildGraph
{
    public static class ABGraphBuilder
    {
        sealed class DirectAudioBuildItem
        {
            public PlannedDirectAudio planItem;
            public string fullSourcePath;
            public string contentMd5;
            public string cdnBlobName;
            public long bytes;
        }

        sealed class BinaryEntry : IDependBinary
        {
            public PlannedBundle bundle;
            public int compression;
            public string BundleFileName { get { return bundle.name; } }
            public int CompressType { get { return compression; } }
            public bool IsMainAsset { get { return bundle.assets.Count == 1; } }
            public bool IsScene { get { return bundle.scene; } }
            public int SubFileCount { get { return bundle.assets.Count; } }
            public int DependFileCount { get { return bundle.dependencies.Count; } }
            public string GetSubFiles(int index) { return ABGraphPlanner.Address(bundle.assets[index]); }
            public string GetDependFiles(int index) { return bundle.dependencies.ElementAt(index); }
        }

        public static string PlatformFolder(BuildTarget target)
        {
            switch (target)
            {
                case BuildTarget.StandaloneWindows: case BuildTarget.StandaloneWindows64: return "Windows";
                case BuildTarget.StandaloneOSX: return "Mac";
                case BuildTarget.StandaloneLinux64: return "Linux";
                case BuildTarget.Android: return "Android";
                case BuildTarget.iOS: return "IOS";
                case BuildTarget.WebGL: return "WebGL";
                default:
                    if (ABBuildGraph.IsWeixinMiniGameTarget(target)) return "MiniGame";
                    throw new InvalidOperationException("未定义此平台的 ResourceManager 发布目录：" + target);
            }
        }

        public static string ValidateOutputRoot(string configuredPath)
        {
            // Own a dedicated output subtree, never delete or replace existing Assets.
            string project = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            string full = Path.GetFullPath(Path.Combine(project, ABOutputLayout.UpgradeOldDefault(configuredPath) ?? "")).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (!new[] { "BuildOutput", "outPath" }.Any(p => full.Equals(Path.Combine(project, p), StringComparison.OrdinalIgnoreCase) || full.StartsWith(Path.Combine(project, p) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException("输出目录必须为本工程 outPath、BuildOutput 或它们的子目录。");
            for (var dir = new DirectoryInfo(full); dir != null; dir = dir.Parent)
                if (dir.Exists && (dir.Attributes & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidOperationException("输出路径不允许经过符号链接或目录联接：" + dir.FullName);
            return full;
        }

        public static BuildPlan Build(ABBuildGraph graph, bool publishVersionPointer = true)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling)
                throw new InvalidOperationException("请在非播放且编译完成后构建。");
            if (graph == null) throw new ArgumentNullException(nameof(graph));
            if (graph.target != EditorUserBuildSettings.activeBuildTarget)
                throw new InvalidOperationException("请先在 Unity Build Settings 切换到配置目标平台；工具不自动改变项目平台。");
            if (!Enum.IsDefined(typeof(BundleCompression), graph.compression)) throw new InvalidOperationException("无效压缩类型。");
            if ((graph.target == BuildTarget.WebGL || ABBuildGraph.IsWeixinMiniGameTarget(graph.target)) && graph.compression == BundleCompression.Lzma)
                throw new InvalidOperationException("WebGL / 微信小游戏资源包请选择 LZ4 或不压缩。");
            // Unity can unload the graph asset during BuildAssetBundles.
            string graphLabel = Cell(graph.name) + "    " + graph.target;
            var layout = ABOutputLayout.Resolve(graph);
            if (!graph.incrementalBundles)
                layout.RequireFreshVersion();
            var planning = System.Diagnostics.Stopwatch.StartNew();
            var plan = ABGraphPlanner.Evaluate(graph, ReportProgress); // Never build a stale preview.
            if (!plan.Valid) throw new InvalidOperationException(string.Join("\n", plan.errors));
            string run = layout.CreateBuildDirectory();
            ABBuildTiming.Record(run, "AB.Plan", planning.Elapsed.TotalSeconds);
            string work = Path.Combine(run, "Bundles"), indexWork = Path.Combine(run, "Index"), delivery = Path.Combine(run, "Runtime", PlatformFolder(graph.target));
            Directory.CreateDirectory(indexWork);
            ABIncrementalCache cache = null;
            const string tempAssetDir = "Assets/ABGraphBuildIndexTemp";
            const string tempAssetDirGuid = "8c4e7b1a9f2d4c05b6e3a1d8f4c29011";
            const string tempIndexAssetGuid = "8c4e7b1a9f2d4c05b6e3a1d8f4c29012";
            try
            {
                int seededFromManifest = 0;
                if (graph.incrementalBundles)
                {
                    cache = new ABIncrementalCache(layout, graph);
                    work = cache.bundles;
                    if (!cache.interrupted)
                        seededFromManifest = TrySeedIncrementalFromOutputManifests(layout, plan, work);
                }
                Directory.CreateDirectory(work);
                File.WriteAllText(Path.Combine(run, "IncrementalCache.txt"), cache == null ? "disabled" :
                    "directory=" + cache.directory + "\ninterruptedRebuild=" + cache.interrupted + "\nseededFromOutputManifest=" + seededFromManifest);
                var definitions = plan.bundles.Select(b => new UnityEditor.AssetBundleBuild { assetBundleName = b.name, assetNames = b.assets.ToArray() }).ToArray();
                var options = BuildAssetBundleOptions.StrictMode;
                if (graph.compression == BundleCompression.Uncompressed) options |= BuildAssetBundleOptions.UncompressedAssetBundle;
                if (graph.compression == BundleCompression.Lz4) options |= BuildAssetBundleOptions.ChunkBasedCompression;
                AssetBundleManifest manifest;
                using (new ABBuildTiming(run, "AB.BuildAssetBundles"))
                    manifest = BuildPipeline.BuildAssetBundles(work, definitions,
                        cache != null && cache.interrupted ? options | BuildAssetBundleOptions.ForceRebuildAssetBundle : options, graph.target);
                if (manifest == null) throw new InvalidOperationException("Unity AB 构建失败，未发布运行目录。");
                var expected = new HashSet<string>(plan.bundles.Select(b => b.name));
                if (!expected.SetEquals(manifest.GetAllAssetBundles())) throw new InvalidOperationException("Unity 构建结果与分包清单不一致。");
                foreach (var b in plan.bundles)
                {
                    var actual = manifest.GetDirectDependencies(b.name);
                    if (!b.dependencies.SetEquals(actual)) plan.warnings.Add("实际依赖与预览不同（已以 Manifest 为准）：" + b.label);
                    b.dependencies.Clear(); b.dependencies.UnionWith(actual);
                    string builtFile = Path.Combine(work, b.name);
                    b.builtBytes = File.Exists(builtFile) ? new FileInfo(builtFile).Length : 0;
                }
                ABGraphPlanner.ValidateDependencyCycles(plan);
                ABGraphPlanner.ComputeEffectiveTiers(plan, true);
                ABGraphPlanner.EvaluateOnDemandThresholds(plan, graph.deliveryMode, graph.onDemandWarnMB, graph.onDemandErrorMB, graph.blockBuildOnOversizeOnDemand, true);
                foreach (string warning in plan.warnings)
                    if (warning.StartsWith("【边玩边下包体", StringComparison.Ordinal))
                        Debug.LogWarning("[AB 节点打包] " + warning);
                if (!plan.Valid) throw new InvalidOperationException(string.Join("\n", plan.errors));
                plan.actualDependencies = true;
                cache?.Complete(plan.bundles.Select(b => b.name));

                // Existing runtime expects an AB named AssetBundles.xml containing a
                // TextAsset of the same basename, whose bytes use DependBinaryFile.
                // 使用固定临时目录与固定 .meta GUID，确保内容未变时打出的 assetbundles.xml 与总清单 MD5 保持一致，避免每次出包都多生成一份重复总清单。
                if (AssetDatabase.IsValidFolder(tempAssetDir)) AssetDatabase.DeleteAsset(tempAssetDir);
                string tempAssetDirFull = Path.GetFullPath(tempAssetDir);
                Directory.CreateDirectory(tempAssetDirFull);
                File.WriteAllText(tempAssetDirFull + ".meta",
                    "fileFormatVersion: 2\nguid: " + tempAssetDirGuid + "\nfolderAsset: yes\nDefaultImporter:\n  userData: \n  assetBundleName: \n  assetBundleVariant: \n",
                    new UTF8Encoding(false));
                string indexAsset = tempAssetDir + "/AssetBundles.xml";
                WriteIndex(indexAsset, plan, (int)graph.compression);
                File.WriteAllText(Path.GetFullPath(indexAsset) + ".meta",
                    "fileFormatVersion: 2\nguid: " + tempIndexAssetGuid + "\nTextScriptImporter:\n  userData: \n  assetBundleName: \n  assetBundleVariant: \n",
                    new UTF8Encoding(false));
                AssetDatabase.ImportAsset(tempAssetDir, ImportAssetOptions.ForceSynchronousImport);
                AssetDatabase.ImportAsset(indexAsset, ImportAssetOptions.ForceSynchronousImport);
                var indexBuild = new[] { new UnityEditor.AssetBundleBuild { assetBundleName = "assetbundles.xml", assetNames = new[] { indexAsset } } };
                using (new ABBuildTiming(run, "AB.BuildIndex"))
                    if (BuildPipeline.BuildAssetBundles(indexWork, indexBuild, options, graph.target) == null)
                        throw new InvalidOperationException("ResourceManager 索引 AB 构建失败。");
                // Legacy .manifest_<version> is ONLY textual manifests. No AB,
                // Runtime copy, status or report belongs in this output directory.
                Directory.CreateDirectory(layout.work);
                var activeManifestNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (string directory in new[] { work, indexWork })
                    foreach (string file in Directory.GetFiles(directory, "*.manifest"))
                    {
                        string manifestName = Path.GetFileName(file);
                        activeManifestNames.Add(manifestName);
                        string destManifest = Path.Combine(layout.work, manifestName);
                        ABOutputLayout.EnsureNoLinks(destManifest);
                        File.Copy(file, destManifest, true);
                    }
                foreach (string existingManifest in Directory.GetFiles(layout.work, "*.manifest"))
                {
                    if (!activeManifestNames.Contains(Path.GetFileName(existingManifest)))
                    {
                        ABOutputLayout.EnsureNoLinks(existingManifest);
                        File.Delete(existingManifest);
                    }
                }
                string allRuntime = Path.Combine(run, "AllRuntime", PlatformFolder(graph.target));
                Directory.CreateDirectory(allRuntime);
                Directory.CreateDirectory(delivery);
                using (new ABBuildTiming(run, "AB.CopyDelivery"))
                    ABFileWork.Run(plan.bundles, graph.fileIoConcurrency, "复制 AB 交付文件", (b, token) =>
                        File.Copy(Path.Combine(work, b.name), Path.Combine(allRuntime, ABGraphPlanner.RuntimeBundleName(b.name)), false));
                File.Move(Path.Combine(indexWork, "assetbundles.xml"), Path.Combine(allRuntime, "AssetBundles.xml"));
                Dictionary<string, string> contentHashes;
                using (new ABBuildTiming(run, "AB.HashAndCdn"))
                {
                    string[] files = Directory.GetFiles(allRuntime);
                    string[] hashes = new string[files.Length];
                    ABFileWork.Run(Enumerable.Range(0, files.Length).ToArray(), graph.fileIoConcurrency, "校验 AB 交付文件", (i, token) => hashes[i] = ContentMd5(files[i]));
                    contentHashes = files.Select((f, i) => new { name = Path.GetFileName(f), hash = hashes[i] })
                        .ToDictionary(x => x.name, x => x.hash, StringComparer.OrdinalIgnoreCase);
                    StageOutputsByMode(graph, layout, run, allRuntime, delivery, plan, contentHashes);
                }
                plan.builtDirectory = delivery;
                plan.sharedAbDirectory = layout.sharedAbCdn;
                plan.outputRoot = layout.root; plan.buildDirectory = run; plan.manifestDirectory = layout.work; plan.cdnDirectory = layout.cdn; plan.releaseVersion = layout.version;
                WriteReports(run, plan);
                File.WriteAllText(Path.Combine(run, "SUCCESS.txt"), "ResourceManager AB build completed.\nRuntime directory: " + delivery, new UTF8Encoding(false));
                if (publishVersionPointer) PublishVersion(plan);
                WriteLatestSizeLog(graphLabel, plan, contentHashes);
                return plan;
            }
            catch (Exception ex)
            {
                File.WriteAllText(Path.Combine(run, "FAILED.txt"), ex.ToString(), new UTF8Encoding(false));
                if (ex is OperationCanceledException) throw new OperationCanceledException("已取消构建。诊断保留：" + run, ex);
                throw new InvalidOperationException("构建失败。诊断保留：" + run + "\n" + ex.Message, ex);
            }
            finally
            {
                cache?.Dispose();
                // Only remove the unique temporary directory created by this invocation.
                if (AssetDatabase.IsValidFolder(tempAssetDir)) AssetDatabase.DeleteAsset(tempAssetDir);
                EditorUtility.ClearProgressBar();
            }
        }

        internal static void PublishVersion(BuildPlan plan)
        {
            // Full publication calls this only after the standalone Proj is ready.
            string latest = Path.Combine(plan.outputRoot, "version.txt");
            ABOutputLayout.EnsureNoLinks(latest);
            string stagedLatest = Path.Combine(plan.outputRoot, ".version_" + Guid.NewGuid().ToString("N") + ".tmp");
            // A previous two-stage export may have left a version directory in this root.
            string sourceVersionFile = !ABBuildGraph.IsThreeStage(plan.deliveryMode) &&
                !string.IsNullOrEmpty(plan.cdnDirectory) && File.Exists(Path.Combine(plan.cdnDirectory, "version.txt"))
                ? Path.Combine(plan.cdnDirectory, "version.txt")
                : (!string.IsNullOrEmpty(plan.buildDirectory) && File.Exists(Path.Combine(plan.buildDirectory, "version.txt"))
                    ? Path.Combine(plan.buildDirectory, "version.txt")
                    : Path.Combine(plan.builtDirectory, "version.txt"));
            File.Copy(sourceVersionFile, stagedLatest, false);
            if (File.Exists(latest)) File.Replace(stagedLatest, latest, null); else File.Move(stagedLatest, latest);
        }

        // Keep the last successful build visible even if the next build fails or the log is locked.
        static void WriteLatestSizeLog(string graphLabel, BuildPlan plan, Dictionary<string, string> contentHashes)
        {
            string path = Path.Combine(plan.outputRoot, "ABSize.log");
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                ABOutputLayout.EnsureNoLinks(path);
                var culture = CultureInfo.InvariantCulture;
                var log = new StringBuilder();
                log.AppendFormat(culture, "AB 包体统计    {0:yyyy-MM-dd HH:mm:ss}    {1}    v{2}\n",
                    DateTime.Now, graphLabel, Cell(plan.releaseVersion));
                log.AppendFormat(culture, "共 {0} 个 AB    合计 {1:F3} MiB    告警 {2}    严重 {3}    （不含索引和直拷文件）\n",
                    plan.bundles.Count, plan.bundles.Sum(b => b.builtBytes) / 1048576d,
                    plan.bundles.Count(b => b.oversizeWarn && !b.oversizeError), plan.bundles.Count(b => b.oversizeError));
                foreach (var group in plan.bundles.GroupBy(b => b.effectiveTier).OrderBy(g => g.Key))
                    log.AppendFormat(culture, "{0}    {1} 个    {2:F3} MiB\n", ABBuildGraph.TierShortLabel(group.Key),
                        group.Count(), group.Sum(b => b.builtBytes) / 1048576d);
                log.AppendLine("\n实际 MiB\t字节\t状态\t实际阶段\t资源数\t逻辑包名\tCDN 内容 MD5\t运行时文件名\t分包规则\t来源");
                foreach (var b in plan.bundles.OrderByDescending(b => b.builtBytes).ThenBy(b => b.name, StringComparer.Ordinal))
                {
                    string runtime = ABGraphPlanner.RuntimeBundleName(b.name);
                    log.AppendFormat(culture, "{0:F3}\t{1}\t{2}\t{3}\t{4}\t{5}\t{6}\t{7}\t{8}\t{9}\n",
                        b.builtBytes / 1048576d, b.builtBytes, b.oversizeError ? "ERROR" : b.oversizeWarn ? "WARN" : "OK",
                        ABBuildGraph.TierShortLabel(b.effectiveTier), b.assets.Count, Cell(b.name), contentHashes[runtime],
                        runtime, Cell(b.rule), Cell(b.label));
                }
                File.WriteAllText(temp, log.ToString(), new UTF8Encoding(false));
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
            }
            catch (Exception ex)
            {
                Debug.LogWarning("AB 构建已完成，包体日志未更新：" + path + "\n" + ex.Message);
            }
            finally
            {
                try { if (File.Exists(temp)) File.Delete(temp); }
                catch (Exception ex) { Debug.LogWarning("无法清理包体日志临时文件：" + ex.Message); }
            }
        }


        static long lastProgressTicks;
        public static void ReportProgress(string message)
        {
            long now = System.Diagnostics.Stopwatch.GetTimestamp();
            if (now - lastProgressTicks < System.Diagnostics.Stopwatch.Frequency / 10) return;
            lastProgressTicks = now;
            if (!Application.isBatchMode && EditorUtility.DisplayCancelableProgressBar("AB 构建 / 发布", message, .3f))
                throw new OperationCanceledException("已取消扫描；未修改原始资源。");
        }

        public static void WriteIndex(string path, BuildPlan plan, int compression)
        {
            var bundleByGuid = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var bundle in plan.bundles)
            {
                foreach (string asset in bundle.assets)
                {
                    string guid = AssetDatabase.AssetPathToGUID(asset);
                    if (!string.IsNullOrEmpty(guid)) bundleByGuid.Add(guid, bundle.name);
                }
            }
            using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write))
            {
                DependBinaryFile.ExportFileHeader(stream, plan.bundles.Count, DependBinaryFile.FLAG_UNCOMPRESS);
                foreach (var b in plan.bundles)
                {
                    var entry = new BinaryEntry { bundle = b, compression = compression };
                    DependBinaryFile.ExportToABFileHeader(stream, entry, ABGraphPlanner.RuntimeBundleName(b.name));
                    for (int i = 0; i < entry.SubFileCount; i++)
                    {
                        string asset = b.assets[i];
                        string shader = "";
                        if (!entry.IsScene && AssetDatabase.GetMainAssetTypeAtPath(asset) == typeof(Shader))
                            shader = AssetDatabase.LoadAssetAtPath<Shader>(asset).name;
                        DependBinaryFile.ExportToSubFile(stream, entry.GetSubFiles(i), shader);
                    }
                    if (b.dependencies.Count == 0) continue;
                    var counts = AssetBundleRefHelper.CountReferences(b.assets, bundleByGuid);
                    foreach (var dep in b.dependencies)
                    {
                        // A direct manifest dependency still needs a retain for binary or implicit references.
                        int count = counts.TryGetValue(dep, out int refs) ? refs : 1;
                        DependBinaryFile.ExportToDependFile(stream, ABGraphPlanner.RuntimeBundleName(dep), count);
                    }
                }
            }
        }

        public static string ContentMd5(string path)
        { using (var md5 = MD5.Create()) using (var stream = File.OpenRead(path)) return BitConverter.ToString(md5.ComputeHash(stream)).Replace("-", "").ToLowerInvariant(); }

        static DirectAudioBuildItem[] HashDirectAudios(ABBuildGraph graph, BuildPlan plan)
        {
            var items = new DirectAudioBuildItem[plan.directAudios.Count];
            if (items.Length == 0) return items;
            string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            ABFileWork.Run(Enumerable.Range(0, items.Length).ToArray(), graph.fileIoConcurrency, "校验直拷音频文件", (i, token) =>
            {
                var item = plan.directAudios[i];
                string fullSrc = Path.GetFullPath(Path.Combine(projectRoot, item.assetPath));
                ABOutputLayout.EnsureNoLinks(fullSrc);
                var info = new FileInfo(fullSrc);
                if (!info.Exists) throw new FileNotFoundException("直拷音频源文件不存在：" + item.assetPath, fullSrc);
                string md5 = ContentMd5(fullSrc);
                items[i] = new DirectAudioBuildItem
                {
                    planItem = item, fullSourcePath = fullSrc, contentMd5 = md5,
                    cdnBlobName = md5 + item.extension, bytes = info.Length
                };
            });
            foreach (var item in items) item.planItem.sourceBytes = item.bytes;
            return items;
        }

        static void CopyDirectAudioBlob(string directory, DirectAudioBuildItem audio)
        {
            string destination = Path.Combine(directory, audio.cdnBlobName);
            ABOutputLayout.EnsureNoLinks(destination);
            if (File.Exists(destination)) return;
            // Publish only complete bytes under an immutable name, even if the source changes after hashing.
            string temp = Path.Combine(directory, ".audio_" + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                ABOutputLayout.EnsureNoLinks(audio.fullSourcePath);
                File.Copy(audio.fullSourcePath, temp, false);
                if (new FileInfo(temp).Length != audio.bytes || ContentMd5(temp) != audio.contentMd5)
                    throw new IOException("直拷音频源文件在构建过程中发生变化：" + audio.planItem.assetPath);
                try { File.Move(temp, destination); }
                catch (IOException) when (File.Exists(destination)) { ABOutputLayout.EnsureNoLinks(destination); }
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }

        static void StageOutputsByMode(ABBuildGraph graph, ABOutputLayout layout, string reportDirectory, string allRuntime, string delivery, BuildPlan plan, Dictionary<string, string> hashesByRuntimeName)
        {
            var directAudioItems = HashDirectAudios(graph, plan);
            if (graph.deliveryMode == ABDeliveryMode.FullLocal)
            {
                foreach (string src in Directory.GetFiles(allRuntime))
                    File.Copy(src, Path.Combine(delivery, Path.GetFileName(src)), false);
                foreach (var audio in directAudioItems) CopyDirectAudioBlob(delivery, audio);
                WriteFullLocalVersion(delivery, allRuntime, layout.version, hashesByRuntimeName, directAudioItems);
                WriteBlobCdn(allRuntime, layout.cdn, layout.cdn, reportDirectory, plan, hashesByRuntimeName, directAudioItems, true);
                return;
            }

            if (graph.deliveryMode == ABDeliveryMode.AppSplit)
            {
                // Local StreamingAssets: full AssetBundles.xml + FirstPackage ABs + fixed fileList.txt + version.txt
                var firstPkgRuntimeNames = new HashSet<string>(
                    plan.bundles.Where(b => b.effectiveTier == ABDeliveryTier.FirstPackage).Select(b => ABGraphPlanner.RuntimeBundleName(b.name)),
                    StringComparer.OrdinalIgnoreCase) { "AssetBundles.xml" };
                foreach (string runtimeName in firstPkgRuntimeNames.OrderBy(n => n, StringComparer.Ordinal))
                    File.Copy(Path.Combine(allRuntime, runtimeName), Path.Combine(delivery, runtimeName), false);

                foreach (var audio in directAudioItems)
                    if (audio.planItem.effectiveTier == ABDeliveryTier.FirstPackage) CopyDirectAudioBlob(delivery, audio);
                string localListText = BuildManifestText(allRuntime, plan, hashesByRuntimeName, directAudioItems, onlyFirstPackage: true);
                string localFileListPath = Path.Combine(delivery, "fileList.txt");
                File.WriteAllText(localFileListPath, localListText, new UTF8Encoding(false));
                string localListHash = ContentMd5(localFileListPath);
                File.WriteAllText(Path.Combine(delivery, "version.txt"), "res=" + layout.version + "\r\nfileList=" + localListHash, Encoding.ASCII);

                // Remote CDN (<version>/): full AssetBundles.xml + ALL ABs + <masterHash>.txt + version.txt
                Directory.CreateDirectory(layout.cdn);
                string masterText = BuildManifestText(allRuntime, plan, hashesByRuntimeName, directAudioItems, onlyFirstPackage: false);
                WriteMasterManifestAndVersion(layout.cdn, layout.version, masterText);
                WriteBlobCdn(allRuntime, layout.cdn, layout.cdn, reportDirectory, plan, hashesByRuntimeName, directAudioItems, false);
                return;
            }

            // WeixinMiniGameThreeStage / WebGLThreeStage:
            // 1) Local StreamingAssets (delivery) remains EMPTY (ABs 置空).
            // 2) Shared CDN AB folder (outPath/ab/) stores ALL content-MD5 ABs + AssetBundles.xml + <masterHash>.txt.
            // 3) Top-level outPath/version.txt is staged in reportDirectory (and published via PublishVersion); no outPath/<version>/ folder is needed.
            string blobDir = !string.IsNullOrEmpty(layout.sharedAbCdn) ? layout.sharedAbCdn : Path.Combine(layout.root, "ab");
            Directory.CreateDirectory(blobDir);
            string threeStageMaster = BuildManifestText(allRuntime, plan, hashesByRuntimeName, directAudioItems, onlyFirstPackage: false);
            string masterHash = WriteContentAddressedManifest(blobDir, threeStageMaster);
            File.WriteAllText(Path.Combine(reportDirectory, "version.txt"), "res=" + layout.version + "\r\nfileList=" + masterHash, Encoding.ASCII);
            WriteBlobCdn(allRuntime, blobDir, null, reportDirectory, plan, hashesByRuntimeName, directAudioItems, false);
        }

        static string BuildManifestText(string allRuntime, BuildPlan plan, Dictionary<string, string> hashesByRuntimeName,
            DirectAudioBuildItem[] directAudioItems, bool onlyFirstPackage)
        {
            var rows = new List<KeyValuePair<string, string>>();
            foreach (var b in plan.bundles)
            {
                if (onlyFirstPackage && b.effectiveTier != ABDeliveryTier.FirstPackage) continue;
                string runtimeName = ABGraphPlanner.RuntimeBundleName(b.name);
                long length = new FileInfo(Path.Combine(allRuntime, runtimeName)).Length;
                bool isFirst = b.effectiveTier == ABDeliveryTier.FirstPackage;
                string line = runtimeName + "=" + hashesByRuntimeName[runtimeName] + ";" +
                    length.ToString(CultureInfo.InvariantCulture) + ";" + (isFirst ? "True" : "False") + ";" + b.FormatTierColumn() + "\r\n";
                rows.Add(new KeyValuePair<string, string>(runtimeName, line));
            }
            long indexLen = new FileInfo(Path.Combine(allRuntime, "AssetBundles.xml")).Length;
            string indexLine = "AssetBundles.xml=" + hashesByRuntimeName["AssetBundles.xml"] + ";" +
                indexLen.ToString(CultureInfo.InvariantCulture) + ";True;1:base\r\n";
            rows.Add(new KeyValuePair<string, string>("AssetBundles.xml", indexLine));
            return FormatManifestWithDirectAudios(rows, directAudioItems, onlyFirstPackage);
        }

        static string FormatManifestWithDirectAudios(List<KeyValuePair<string, string>> rows, DirectAudioBuildItem[] directAudioItems, bool onlyFirstPackage)
        {
            foreach (var audio in directAudioItems)
            {
                var item = audio.planItem;
                bool isFirst = item.effectiveTier == ABDeliveryTier.FirstPackage;
                if (onlyFirstPackage && !isFirst) continue;
                string line = item.manifestKey + "=" + audio.cdnBlobName + ";" + audio.bytes.ToString(CultureInfo.InvariantCulture) +
                    ";" + (isFirst ? "True" : "False") + ";" + item.FormatTierColumn() + "\r\n";
                rows.Add(new KeyValuePair<string, string>(item.manifestKey, line));
            }
            var sb = new StringBuilder();
            foreach (var row in rows.OrderBy(r => r.Key, StringComparer.Ordinal))
                sb.Append(row.Value);
            return sb.ToString();
        }

        static string WriteContentAddressedManifest(string targetDir, string manifestText)
        {
            Directory.CreateDirectory(targetDir);
            string tempList = Path.Combine(targetDir, ".fileList_" + Guid.NewGuid().ToString("N") + ".tmp");
            File.WriteAllText(tempList, manifestText, new UTF8Encoding(false));
            string hash = ContentMd5(tempList);
            string finalList = Path.Combine(targetDir, hash + ".txt");
            if (File.Exists(finalList)) File.Delete(tempList);
            else File.Move(tempList, finalList);
            return hash;
        }

        static void WriteMasterManifestAndVersion(string cdnVersionDir, string version, string manifestText)
        {
            string hash = WriteContentAddressedManifest(cdnVersionDir, manifestText);
            File.WriteAllText(Path.Combine(cdnVersionDir, "version.txt"), "res=" + version + "\r\nfileList=" + hash, Encoding.ASCII);
        }

        static void WriteFullLocalVersion(string directory, string allRuntime, string version, Dictionary<string, string> hashesByRuntimeName,
            DirectAudioBuildItem[] directAudioItems)
        {
            var rows = new List<KeyValuePair<string, string>>();
            foreach (var file in Directory.GetFiles(allRuntime))
            {
                string name = Path.GetFileName(file);
                string line = name + "=" + hashesByRuntimeName[name] + ";" + new FileInfo(file).Length.ToString(CultureInfo.InvariantCulture) + ";True\r\n";
                rows.Add(new KeyValuePair<string, string>(name, line));
            }
            string list = Path.Combine(directory, "fileList.txt");
            File.WriteAllText(list, FormatManifestWithDirectAudios(rows, directAudioItems, false), new UTF8Encoding(false));
            string hash = ContentMd5(list);
            File.Move(list, Path.Combine(directory, hash + ".txt"));
            File.WriteAllText(Path.Combine(directory, "version.txt"), "res=" + version + "\r\nfileList=" + hash, Encoding.ASCII);
        }

        static void WriteBlobCdn(string sourceRuntimeDir, string blobDir, string versionCdnDir, string reportDirectory, BuildPlan plan,
            Dictionary<string, string> hashesByRuntimeName, DirectAudioBuildItem[] directAudioItems, bool copyTxtFromDelivery)
        {
            Directory.CreateDirectory(blobDir);
            if (!string.IsNullOrEmpty(versionCdnDir))
                Directory.CreateDirectory(versionCdnDir);
            var mapping = new StringBuilder("logicalName\tfilenameMD5_or_index\tcontentMD5\tbytes\ttier\n");
            var tierMap = plan.bundles.ToDictionary(b => b.name, b => b.FormatTierColumn(), StringComparer.Ordinal);
            foreach (string name in plan.bundles.Select(b => b.name).Concat(new[] { "AssetBundles.xml" }))
            {
                string runtimeName = ABGraphPlanner.RuntimeBundleName(name);
                string source = Path.Combine(sourceRuntimeDir, runtimeName), hash = hashesByRuntimeName[runtimeName], dest = Path.Combine(blobDir, hash);
                if (!File.Exists(dest)) File.Copy(source, dest, false);
                string tierCol = tierMap.TryGetValue(name, out string tc) ? tc : "1:base";
                mapping.Append(name).Append('\t').Append(runtimeName).Append('\t').Append(hash).Append('\t').Append(new FileInfo(source).Length).Append('\t').Append(tierCol).Append('\n');
            }
            foreach (var audio in directAudioItems)
            {
                CopyDirectAudioBlob(blobDir, audio);
                mapping.Append(audio.planItem.assetPath).Append('\t').Append(audio.planItem.manifestKey).Append('\t')
                    .Append(audio.cdnBlobName).Append('\t').Append(audio.bytes.ToString(CultureInfo.InvariantCulture)).Append('\t')
                    .Append(audio.planItem.FormatTierColumn()).Append('\n');
            }
            if (copyTxtFromDelivery && !string.IsNullOrEmpty(versionCdnDir))
            {
                string deliveryDir = Path.Combine(reportDirectory, "Runtime", Path.GetFileName(sourceRuntimeDir));
                var audioTextBlobs = new HashSet<string>(directAudioItems.Where(a => a.planItem.extension == ".txt")
                    .Select(a => a.cdnBlobName), StringComparer.Ordinal);
                foreach (var file in Directory.GetFiles(deliveryDir, "*.txt"))
                {
                    string name = Path.GetFileName(file);
                    if (!audioTextBlobs.Contains(name)) File.Copy(file, Path.Combine(versionCdnDir, name), true);
                }
            }
            File.WriteAllText(Path.Combine(reportDirectory, "CdnMapping.tsv"), mapping.ToString(), new UTF8Encoding(false));
        }

        // When Library/ABBuild incremental cache is cold/empty (e.g. fresh Library or machine switch),
        // reconstruct missing <bundleName> + <bundleName>.manifest pairs from outPath/.manifest_<ver> and outPath/ab/ (or outPath/<ver>/).
        static int TrySeedIncrementalFromOutputManifests(ABOutputLayout layout, BuildPlan plan, string workBundlesDir)
        {
            if (layout == null || plan == null || string.IsNullOrEmpty(workBundlesDir)) return 0;
            string manifestDir = Directory.Exists(layout.work)
                ? layout.work
                : (!string.IsNullOrEmpty(layout.lastVersion) ? Path.Combine(layout.root, ".manifest_" + layout.lastVersion) : null);
            if (string.IsNullOrEmpty(manifestDir) || !Directory.Exists(manifestDir)) return 0;

            string verToLoad = Directory.Exists(layout.work) ? layout.version : layout.lastVersion;
            if (!TryLoadExistingOutputManifestList(layout, verToLoad, out var prevResList, out string blobDir))
                return 0;

            Directory.CreateDirectory(workBundlesDir);
            int seeded = 0;
            foreach (var b in plan.bundles)
            {
                string dstBundle = Path.Combine(workBundlesDir, b.name);
                string dstManifest = dstBundle + ".manifest";
                if (File.Exists(dstBundle) && File.Exists(dstManifest)) continue;

                string srcManifest = Path.Combine(manifestDir, b.name + ".manifest");
                if (!File.Exists(srcManifest)) continue;

                string runtimeName = ABGraphPlanner.RuntimeBundleName(b.name);
                string contentMd5 = prevResList.GetFileContentMd5(runtimeName);
                if (string.IsNullOrEmpty(contentMd5)) continue;

                string srcBlob = Path.Combine(blobDir, contentMd5);
                if (!File.Exists(srcBlob)) continue;

                ABOutputLayout.EnsureNoLinks(srcManifest);
                ABOutputLayout.EnsureNoLinks(srcBlob);
                ABOutputLayout.EnsureNoLinks(dstBundle);
                ABOutputLayout.EnsureNoLinks(dstManifest);
                File.Copy(srcBlob, dstBundle, true);
                File.Copy(srcManifest, dstManifest, true);
                seeded++;
            }

            string rootManifestSrc = Path.Combine(manifestDir, "Bundles.manifest");
            string rootManifestDst = Path.Combine(workBundlesDir, "Bundles.manifest");
            if (seeded > 0 && !File.Exists(rootManifestDst) && File.Exists(rootManifestSrc))
            {
                ABOutputLayout.EnsureNoLinks(rootManifestSrc);
                ABOutputLayout.EnsureNoLinks(rootManifestDst);
                File.Copy(rootManifestSrc, rootManifestDst, true);
            }
            return seeded;
        }

        static bool TryLoadExistingOutputManifestList(ABOutputLayout layout, string targetVer, out ResListFile list, out string blobDir)
        {
            list = null;
            blobDir = null;
            if (!string.IsNullOrEmpty(layout.sharedAbCdn) && Directory.Exists(layout.sharedAbCdn))
            {
                string verFile = Path.Combine(layout.root, "version.txt");
                if (!File.Exists(verFile) && !string.IsNullOrEmpty(targetVer))
                    verFile = Path.Combine(layout.root, targetVer, "version.txt");
                if (!File.Exists(verFile)) return false;
                if (!AutoUpdate.AutoUpdateMgr.GetResVerByFileName(verFile, out string parsedVer, out string listMd5, out _) || string.IsNullOrEmpty(listMd5))
                    return false;
                string listPath = Path.Combine(layout.sharedAbCdn, listMd5 + ".txt");
                if (!File.Exists(listPath) && !string.IsNullOrEmpty(parsedVer))
                    listPath = Path.Combine(layout.root, parsedVer, listMd5 + ".txt");
                if (!File.Exists(listPath)) return false;
                var loaded = new ResListFile();
                if (!loaded.LoadFromFile(listPath)) return false;
                list = loaded;
                blobDir = layout.sharedAbCdn;
                return true;
            }

            if (string.IsNullOrEmpty(targetVer)) return false;
            string verDir = Path.Combine(layout.root, targetVer);
            string stdVerFile = Path.Combine(verDir, "version.txt");
            if (!File.Exists(stdVerFile)) return false;
            if (!AutoUpdate.AutoUpdateMgr.GetResVerByFileName(stdVerFile, out _, out string stdListMd5, out _) || string.IsNullOrEmpty(stdListMd5))
                return false;
            string stdListPath = Path.Combine(verDir, stdListMd5 + ".txt");
            if (!File.Exists(stdListPath)) return false;
            var stdLoaded = new ResListFile();
            if (!stdLoaded.LoadFromFile(stdListPath)) return false;
            list = stdLoaded;
            blobDir = verDir;
            return true;
        }

        static string Cell(string text) { return (text ?? "").Replace('\t', ' ').Replace('\n', ' ').Replace('\r', ' '); }
        static void WriteReports(string run, BuildPlan plan)
        {
            var assets = new StringBuilder("bundle\tlabel\tasset\taddress\torigin\n");
            var dependencies = new StringBuilder("bundle\tdependency\n");
            var tiers = new StringBuilder("bundle\truntimeName\tlabel\texplicitTier\teffectiveTier\ttierColumn\tpromotedBy\tsourceBytes\tbuiltBytes\toversize\n");
            foreach (var b in plan.bundles)
            {
                foreach (var asset in b.assets) assets.Append(b.name).Append('\t').Append(Cell(b.label)).Append('\t').Append(Cell(asset)).Append('\t').Append(Cell(ABGraphPlanner.Address(asset))).Append('\t').Append(plan.explicitAssets.Contains(asset) ? "explicit" : "dependency").Append('\n');
                foreach (var dep in b.dependencies) dependencies.Append(b.name).Append('\t').Append(dep).Append('\n');
                tiers.Append(b.name).Append('\t')
                    .Append(ABGraphPlanner.RuntimeBundleName(b.name)).Append('\t')
                    .Append(Cell(b.label)).Append('\t')
                    .Append(b.explicitTier).Append('\t')
                    .Append(b.effectiveTier).Append('\t')
                    .Append(b.FormatTierColumn()).Append('\t')
                    .Append(Cell(b.promotedBy)).Append('\t')
                    .Append(b.sourceBytes).Append('\t')
                    .Append(b.builtBytes).Append('\t')
                    .Append(b.oversizeError ? "ERROR" : (b.oversizeWarn ? "WARN" : "OK")).Append('\n');
            }
            File.WriteAllText(Path.Combine(run, "Assets.tsv"), assets.ToString(), new UTF8Encoding(false));
            if (plan.directAudios.Count > 0)
            {
                var audioReport = new StringBuilder("assetPath\tlogicalAddress\tmanifestKey\textension\tsourceBytes\teffectiveTier\ttierColumn\n");
                foreach (var audio in plan.directAudios)
                    audioReport.Append(Cell(audio.assetPath)).Append('\t').Append(Cell(audio.logicalAddress)).Append('\t')
                        .Append(Cell(audio.manifestKey)).Append('\t').Append(Cell(audio.extension)).Append('\t')
                        .Append(audio.sourceBytes.ToString(CultureInfo.InvariantCulture)).Append('\t')
                        .Append(audio.effectiveTier).Append('\t').Append(audio.FormatTierColumn()).Append('\n');
                File.WriteAllText(Path.Combine(run, "DirectAudios.tsv"), audioReport.ToString(), new UTF8Encoding(false));
            }
            File.WriteAllText(Path.Combine(run, "Dependencies.tsv"), dependencies.ToString(), new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(run, "DeliveryTiers.tsv"), tiers.ToString(), new UTF8Encoding(false));
            File.WriteAllLines(Path.Combine(run, "Warnings.txt"), plan.warnings, new UTF8Encoding(false));
        }
    }
}
