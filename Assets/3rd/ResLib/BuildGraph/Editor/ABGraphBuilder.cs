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
                    if (target.ToString() == "WeixinMiniGame") return "MiniGame";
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
            if (graph.target == BuildTarget.WebGL && graph.compression == BundleCompression.Lzma)
                throw new InvalidOperationException("WebGL 资源包请选择 LZ4 或不压缩。");
            var layout = ABOutputLayout.Resolve(graph);
            layout.RequireFreshVersion();
            var planning = System.Diagnostics.Stopwatch.StartNew();
            var plan = ABGraphPlanner.Evaluate(graph, ReportProgress); // Never build a stale preview.
            if (!plan.Valid) throw new InvalidOperationException(string.Join("\n", plan.errors));
            string run = layout.CreateBuildDirectory();
            ABBuildTiming.Record(run, "AB.Plan", planning.Elapsed.TotalSeconds);
            string work = Path.Combine(run, "Bundles"), indexWork = Path.Combine(run, "Index"), delivery = Path.Combine(run, "Runtime", PlatformFolder(graph.target));
            Directory.CreateDirectory(indexWork);
            ABIncrementalCache cache = null;
            string tempAssetDir = "Assets/ABGraphBuildTemp_" + Guid.NewGuid().ToString("N");
            try
            {
                if (graph.incrementalBundles) { cache = new ABIncrementalCache(layout, graph); work = cache.bundles; }
                Directory.CreateDirectory(work);
                File.WriteAllText(Path.Combine(run, "IncrementalCache.txt"), cache == null ? "disabled" :
                    "directory=" + cache.directory + "\ninterruptedRebuild=" + cache.interrupted);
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
                }
                ABGraphPlanner.ValidateDependencyCycles(plan);
                if (!plan.Valid) throw new InvalidOperationException(string.Join("\n", plan.errors));
                plan.actualDependencies = true;
                cache?.Complete(plan.bundles.Select(b => b.name));

                // Existing runtime expects an AB named AssetBundles.xml containing a
                // TextAsset of the same basename, whose bytes use DependBinaryFile.
                AssetDatabase.CreateFolder("Assets", Path.GetFileName(tempAssetDir));
                string indexAsset = tempAssetDir + "/AssetBundles.xml";
                WriteIndex(indexAsset, plan, (int)graph.compression);
                AssetDatabase.ImportAsset(indexAsset, ImportAssetOptions.ForceSynchronousImport);
                var indexBuild = new[] { new UnityEditor.AssetBundleBuild { assetBundleName = "assetbundles.xml", assetNames = new[] { indexAsset } } };
                using (new ABBuildTiming(run, "AB.BuildIndex"))
                    if (BuildPipeline.BuildAssetBundles(indexWork, indexBuild, options, graph.target) == null)
                        throw new InvalidOperationException("ResourceManager 索引 AB 构建失败。");
                // Legacy .manifest_<version> is ONLY textual manifests. No AB,
                // Runtime copy, status or report belongs in this output directory.
                Directory.CreateDirectory(layout.work);
                foreach (string directory in new[] { work, indexWork })
                    foreach (string file in Directory.GetFiles(directory, "*.manifest"))
                        File.Copy(file, Path.Combine(layout.work, Path.GetFileName(file)), false);
                Directory.CreateDirectory(delivery);
                using (new ABBuildTiming(run, "AB.CopyDelivery"))
                    ABFileWork.Run(plan.bundles, graph.fileIoConcurrency, "复制 AB 交付文件", (b, token) =>
                        File.Copy(Path.Combine(work, b.name), Path.Combine(delivery, ABGraphPlanner.RuntimeBundleName(b.name)), false));
                File.Move(Path.Combine(indexWork, "assetbundles.xml"), Path.Combine(delivery, "AssetBundles.xml"));
                using (new ABBuildTiming(run, "AB.HashAndCdn"))
                {
                    string[] files = Directory.GetFiles(delivery);
                    string[] hashes = new string[files.Length];
                    ABFileWork.Run(Enumerable.Range(0, files.Length).ToArray(), graph.fileIoConcurrency, "校验 AB 交付文件", (i, token) => hashes[i] = ContentMd5(files[i]));
                    var contentHashes = files.Select((f, i) => new { f, hash = hashes[i] }).ToDictionary(x => x.f, x => x.hash, StringComparer.OrdinalIgnoreCase);
                    WriteVersion(delivery, layout.version, contentHashes);
                    WriteCdn(delivery, layout.cdn, run, plan, contentHashes);
                }
                plan.builtDirectory = delivery;
                plan.outputRoot = layout.root; plan.buildDirectory = run; plan.manifestDirectory = layout.work; plan.cdnDirectory = layout.cdn; plan.releaseVersion = layout.version;
                WriteReports(run, plan);
                File.WriteAllText(Path.Combine(run, "SUCCESS.txt"), "ResourceManager AB build completed.\nRuntime directory: " + delivery, new UTF8Encoding(false));
                if (publishVersionPointer) PublishVersion(plan);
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
            File.Copy(Path.Combine(plan.builtDirectory, "version.txt"), stagedLatest, false);
            if (File.Exists(latest)) File.Replace(stagedLatest, latest, null); else File.Move(stagedLatest, latest);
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
                    // One dependency retain/release per direct AB edge; do not count
                    // occurrences in YAML as separate runtime ownership relationships.
                    foreach (var dep in b.dependencies) DependBinaryFile.ExportToDependFile(stream, ABGraphPlanner.RuntimeBundleName(dep), 1);
                }
            }
        }

        public static string ContentMd5(string path)
        { using (var md5 = MD5.Create()) using (var stream = File.OpenRead(path)) return BitConverter.ToString(md5.ComputeHash(stream)).Replace("-", "").ToLowerInvariant(); }

        static void WriteVersion(string directory, string version, Dictionary<string, string> hashes)
        {
            var lines = new StringBuilder();
            foreach (var file in Directory.GetFiles(directory).OrderBy(p => p, StringComparer.Ordinal))
                lines.Append(Path.GetFileName(file)).Append('=').Append(hashes[file]).Append(';').Append(new FileInfo(file).Length.ToString(CultureInfo.InvariantCulture)).Append(";True\r\n");
            string list = Path.Combine(directory, "fileList.txt");
            File.WriteAllText(list, lines.ToString(), Encoding.ASCII);
            string hash = ContentMd5(list);
            File.Move(list, Path.Combine(directory, hash + ".txt"));
            File.WriteAllText(Path.Combine(directory, "version.txt"), "res=" + version + "\r\nfileList=" + hash, Encoding.ASCII);
        }

        static void WriteCdn(string delivery, string cdn, string reportDirectory, BuildPlan plan, Dictionary<string, string> hashes)
        {
            Directory.CreateDirectory(cdn);
            var mapping = new StringBuilder("logicalName\tfilenameMD5_or_index\tcontentMD5\tbytes\n");
            foreach (string name in plan.bundles.Select(b => b.name).Concat(new[] { "AssetBundles.xml" }))
            {
                string runtimeName = ABGraphPlanner.RuntimeBundleName(name);
                string source = Path.Combine(delivery, runtimeName), hash = hashes[source], dest = Path.Combine(cdn, hash);
                if (!File.Exists(dest)) File.Copy(source, dest, false);
                mapping.Append(name).Append('\t').Append(runtimeName).Append('\t').Append(hash).Append('\t').Append(new FileInfo(source).Length).Append('\n');
            }
            foreach (var file in Directory.GetFiles(delivery, "*.txt")) File.Copy(file, Path.Combine(cdn, Path.GetFileName(file)), false);
            File.WriteAllText(Path.Combine(reportDirectory, "CdnMapping.tsv"), mapping.ToString(), new UTF8Encoding(false));
        }

        static string Cell(string text) { return (text ?? "").Replace('\t', ' ').Replace('\n', ' ').Replace('\r', ' '); }
        static void WriteReports(string run, BuildPlan plan)
        {
            var assets = new StringBuilder("bundle\tlabel\tasset\taddress\torigin\n");
            var dependencies = new StringBuilder("bundle\tdependency\n");
            foreach (var b in plan.bundles)
            {
                foreach (var asset in b.assets) assets.Append(b.name).Append('\t').Append(Cell(b.label)).Append('\t').Append(Cell(asset)).Append('\t').Append(Cell(ABGraphPlanner.Address(asset))).Append('\t').Append(plan.explicitAssets.Contains(asset) ? "explicit" : "dependency").Append('\n');
                foreach (var dep in b.dependencies) dependencies.Append(b.name).Append('\t').Append(dep).Append('\n');
            }
            File.WriteAllText(Path.Combine(run, "Assets.tsv"), assets.ToString(), new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(run, "Dependencies.tsv"), dependencies.ToString(), new UTF8Encoding(false));
            File.WriteAllLines(Path.Combine(run, "Warnings.txt"), plan.warnings, new UTF8Encoding(false));
        }
    }
}
