using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace ResourceBuildGraph
{
    public sealed class ABWasmSplitSizeSummary
    {
        public bool hasCodeSplit;
        public long primaryWasmBytes;
        public long secondaryWasmBytes;
        public int secondarySubpackageCount;
        public string primaryDir = "";
        public readonly List<string> secondaryDirs = new List<string>();

        public string FormatSummary()
        {
            double primaryMb = primaryWasmBytes / 1048576d;
            double secondaryMb = secondaryWasmBytes / 1048576d;
            if (!hasCodeSplit)
                return string.Format("未拆分整包模式（首包 wasmcode: {0:F2} MiB）", primaryMb);
            double total = primaryMb + secondaryMb;
            double savedPct = total > 0.01 ? (secondaryMb / total) * 100d : 0d;
            return string.Format(
                "已拆分为首包 + 二次下载子包：首包 wasmcode {0:F2} MiB  |  二次下载子包 ({1} 个) {2:F2} MiB（首屏减负 {3:F0}%）",
                primaryMb, secondarySubpackageCount, secondaryMb, savedPct);
        }
    }

    /// <summary>
    /// 微信小游戏 WASM 自动函数收集与首包 / 二次下载子包拆分执行器（基于微信官方 wasmsplit-ci，全程 EditorApplication.update 异步驱动不卡界面）。
    /// </summary>
    public static class ABWeixinWasmSplitter
    {
        const string PrefNodePath = "ABGraph.Weixin.ModernNodePath";
        const string PrefPemKeyPath = "ABGraph.Weixin.WasmSplitPemPath";
        const string UploadKeyWarning = "所选文件名符合代码上传密钥 private.<AppID>.key 的格式。请核对是否选用了微信后台「Wasm 分包 CI 鉴权」公钥对应的私钥。";

        // Node 会把出错位置所在的整行 JS 打到 stderr，压缩后的脚本可能有数 MB，并包含所有错误码。
        static string FilterLogLine(string line)
        {
            if (line.Length > 8192 || line.Contains("__webpack_modules__"))
                return $"[已省略脚本或超长日志，共 {line.Length} 字符]";
            return line.TrimEnd();
        }

        public sealed class AsyncCliRunner
        {
            readonly Queue<(string stepLabel, string fileName, string args, string workDir, Action onStepDone)> queue =
                new Queue<(string, string, string, string, Action)>();

            Process currentProcess;
            string currentLabel = "";
            readonly List<string> logLines = new List<string>();
            readonly object logLock = new object();
            Action<bool, string> onAllFinished;
            bool cancelled;

            public bool IsRunning { get; private set; }
            public string CurrentStepLabel => currentLabel;

            public string GetRecentLogText(int maxLines = 18)
            {
                lock (logLock)
                {
                    int skip = Mathf.Max(0, logLines.Count - maxLines);
                    return string.Join("\n", logLines.Skip(skip));
                }
            }

            public void Enqueue(string stepLabel, string fileName, string arguments, string workingDirectory = null, Action onStepDone = null)
            {
                queue.Enqueue((stepLabel, fileName, arguments, workingDirectory, onStepDone));
            }

            public void Start(Action<bool, string> onComplete)
            {
                if (IsRunning) return;
                onAllFinished = onComplete;
                cancelled = false;
                IsRunning = true;
                lock (logLock) logLines.Clear();
                EditorApplication.update -= Tick;
                EditorApplication.update += Tick;
                StartNext();
            }

            public void Cancel()
            {
                if (!IsRunning) return;
                cancelled = true;
                KillCurrent();
                Finish(false, "已手动取消 WASM 拆分任务。");
            }

            void AppendLog(string line)
            {
                if (string.IsNullOrWhiteSpace(line)) return;
                lock (logLock)
                {
                    logLines.Add(FilterLogLine(line));
                    if (logLines.Count > 200)
                        logLines.RemoveAt(0);
                }
            }

            void StartNext()
            {
                if (cancelled) return;
                if (queue.Count == 0)
                {
                    Finish(true, "全部 WASM 拆分步骤执行完成。");
                    return;
                }

                var next = queue.Dequeue();
                currentLabel = next.stepLabel;
                AppendLog("▶ " + next.stepLabel);
                try
                {
                    var psi = new ProcessStartInfo(next.fileName, next.args)
                    {
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        StandardOutputEncoding = Encoding.UTF8,
                        StandardErrorEncoding = Encoding.UTF8
                    };
                    if (!string.IsNullOrEmpty(next.workDir) && Directory.Exists(next.workDir))
                        psi.WorkingDirectory = next.workDir;

                    string nodeDir = Path.GetDirectoryName(next.fileName);
                    string builtinNpmDir = GetEditorBuiltinNodeDir();
                    string pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
                    var extraDirs = new List<string>();
                    if (!string.IsNullOrEmpty(nodeDir) && Directory.Exists(nodeDir)) extraDirs.Add(nodeDir);
                    if (!string.IsNullOrEmpty(builtinNpmDir) && Directory.Exists(builtinNpmDir)) extraDirs.Add(builtinNpmDir);
                    if (extraDirs.Count > 0)
                        psi.EnvironmentVariables["PATH"] = string.Join(";", extraDirs) + ";" + pathEnv;

                    currentProcess = new Process { StartInfo = psi, EnableRaisingEvents = true };
                    currentProcess.OutputDataReceived += (_, e) => { if (e.Data != null) AppendLog(e.Data); };
                    currentProcess.ErrorDataReceived += (_, e) => { if (e.Data != null) AppendLog(e.Data); };
                    if (!currentProcess.Start())
                    {
                        Finish(false, "无法启动子进程：" + next.fileName);
                        return;
                    }
                    currentProcess.BeginOutputReadLine();
                    currentProcess.BeginErrorReadLine();
                    pendingStepCallback = next.onStepDone;
                }
                catch (Exception ex)
                {
                    Finish(false, next.stepLabel + " 启动异常：" + ex.Message);
                }
            }

            Action pendingStepCallback;

            void Tick()
            {
                if (!IsRunning || currentProcess == null) return;
                if (!currentProcess.HasExited) return;

                int exitCode = currentProcess.ExitCode;
                try { currentProcess.WaitForExit(200); } catch { }
                currentProcess.Dispose();
                currentProcess = null;

                if (cancelled) return;
                if (exitCode != 0)
                {
                    Finish(false, string.Format("步骤【{0}】退出码为 {1}，请查看下方日志。", currentLabel, exitCode));
                    return;
                }

                try
                {
                    var cb = pendingStepCallback;
                    pendingStepCallback = null;
                    cb?.Invoke();
                }
                catch (Exception ex)
                {
                    Finish(false, currentLabel + " 后置处理异常：" + ex.Message);
                    return;
                }

                StartNext();
            }

            void KillCurrent()
            {
                if (currentProcess == null) return;
                try { if (!currentProcess.HasExited) currentProcess.Kill(); } catch { }
                try { currentProcess.Dispose(); } catch { }
                currentProcess = null;
            }

            void Finish(bool ok, string msg)
            {
                EditorApplication.update -= Tick;
                IsRunning = false;
                queue.Clear();
                pendingStepCallback = null;
                AppendLog((ok ? "✓ " : "✗ ") + msg);
                var done = onAllFinished;
                onAllFinished = null;
                done?.Invoke(ok, msg);
            }
        }

        public static string GetSavedPemKeyPath() => EditorPrefs.GetString(PrefPemKeyPath, "");
        public static void SetSavedPemKeyPath(string path) => EditorPrefs.SetString(PrefPemKeyPath, path ?? "");

        public static string GetSavedNodePath() => EditorPrefs.GetString(PrefNodePath, "");
        public static void SetSavedNodePath(string path) => EditorPrefs.SetString(PrefNodePath, path ?? "");

        public static string GetEditorBuiltinNodeDir()
        {
            string dir = Path.Combine(EditorApplication.applicationContentsPath, "Tools", "nodejs");
            return Directory.Exists(dir) ? Path.GetFullPath(dir) : "";
        }

        public static string DetectNpmCmdPath()
        {
            string modernNode = DetectModernNodeExecutable(out _);
            if (!string.IsNullOrEmpty(modernNode))
            {
                string beside = Path.Combine(Path.GetDirectoryName(modernNode) ?? "", "npm.cmd");
                if (File.Exists(beside)) return beside;
            }
            string pfNpm = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "nodejs", "npm.cmd");
            if (File.Exists(pfNpm)) return pfNpm;
            string builtin = Path.Combine(GetEditorBuiltinNodeDir(), "npm.cmd");
            if (File.Exists(builtin)) return builtin;
            return "";
        }

        public static string DetectModernNodeExecutable(out int majorVersion)
        {
            majorVersion = 0;
            var candidates = new List<string>();
            string saved = GetSavedNodePath();
            if (!string.IsNullOrEmpty(saved)) candidates.Add(saved);

            string pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
            foreach (string seg in pathEnv.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                try
                {
                    string p = Path.Combine(seg.Trim(), "node.exe");
                    if (File.Exists(p)) candidates.Add(p);
                }
                catch { }
            }

            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string progFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            candidates.Add(Path.Combine(progFiles, "nodejs", "node.exe"));
            candidates.Add(Path.Combine(localAppData, "Programs", "nodejs", "node.exe"));
            candidates.Add(Path.Combine(localAppData, "Programs", "Tuanjie Cowork", "cli", "bin", "win32-x64", "node.exe"));
            string nvm = Environment.GetEnvironmentVariable("NVM_SYMLINK");
            if (!string.IsNullOrEmpty(nvm))
                candidates.Add(Path.Combine(nvm, "node.exe"));

            var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string candidate in candidates)
            {
                if (string.IsNullOrEmpty(candidate) || !File.Exists(candidate)) continue;
                string full = Path.GetFullPath(candidate);
                if (!visited.Add(full)) continue;
                int ver = ProbeNodeMajorVersion(full);
                if (ver >= 14)
                {
                    majorVersion = ver;
                    return full;
                }
            }
            return "";
        }

        static int ProbeNodeMajorVersion(string nodeExe)
        {
            try
            {
                var psi = new ProcessStartInfo(nodeExe, "-v")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                using (var p = Process.Start(psi))
                {
                    if (p == null) return 0;
                    string output = p.StandardOutput.ReadToEnd().Trim();
                    p.WaitForExit(2000);
                    var m = Regex.Match(output, @"^v?(\d+)\.");
                    return m.Success && int.TryParse(m.Groups[1].Value, out int major) ? major : 0;
                }
            }
            catch { return 0; }
        }

        public static string GetLocalToolDir()
        {
            return Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Library", "ABBuild", "WasmSplitTool"));
        }

        public static string GetInstalledWasmSplitCliJs()
        {
            string cli = Path.Combine(GetLocalToolDir(), "node_modules", "wasmsplit-ci", "bin", "cli.js");
            return File.Exists(cli) ? cli : "";
        }

        public static bool IsWasmSplitCiInstalled() => !string.IsNullOrEmpty(GetInstalledWasmSplitCliJs());

        public static string GetProfileDirectory()
        {
            string dir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "BuildOutput", "WasmSplitProfile"));
            // 优先存放在工程根目录旁可复用的 WasmSplitProfile（也可放在 Library/ABBuild/WasmSplitProfile）
            string libDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Library", "ABBuild", "WasmSplitProfile"));
            return Directory.Exists(dir) ? dir : libDir;
        }

        static string SanitizeAppId(string appId)
        {
            string clean = Regex.Replace((appId ?? "default").Trim(), @"[^A-Za-z0-9_-]", "_");
            return string.IsNullOrEmpty(clean) ? "default" : clean;
        }

        public static string GetSavedFunctionListFilePath(string appId)
        {
            return Path.Combine(
                Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Library", "ABBuild", "WasmSplitProfile")),
                SanitizeAppId(appId) + "_first_package_funcs.txt");
        }

        public static string GetSavedReferMd5FilePath(string appId)
        {
            return Path.Combine(
                Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Library", "ABBuild", "WasmSplitProfile")),
                SanitizeAppId(appId) + "_refer_code_md5.txt");
        }

        public static bool HasSavedFunctionProfile(string appId, out string funcFilePath, out int functionCount, out string referCodeMd5)
        {
            funcFilePath = GetSavedFunctionListFilePath(appId);
            referCodeMd5 = "";
            functionCount = 0;
            string md5File = GetSavedReferMd5FilePath(appId);
            if (File.Exists(md5File))
                referCodeMd5 = File.ReadAllText(md5File, Encoding.UTF8).Trim();
            if (!File.Exists(funcFilePath))
                return false;
            functionCount = File.ReadLines(funcFilePath, Encoding.UTF8).Count(l => !string.IsNullOrWhiteSpace(l));
            return functionCount > 0;
        }

        public static string ReadExportedCodeMd5(string minigameDir)
        {
            if (string.IsNullOrEmpty(minigameDir)) return "";
            string gameJs = Path.Combine(minigameDir, "game.js");
            if (File.Exists(gameJs))
            {
                string content = File.ReadAllText(gameJs, Encoding.UTF8);
                var m = Regex.Match(content, @"CODE_FILE_MD5\s*:\s*['""]([0-9a-fA-F]+)['""]");
                if (m.Success) return m.Groups[1].Value;
            }
            string wasmDir = Path.Combine(minigameDir, "wasmcode");
            if (Directory.Exists(wasmDir))
            {
                var file = Directory.GetFiles(wasmDir, "*.wasm.br").FirstOrDefault();
                if (file != null)
                {
                    string name = Path.GetFileName(file);
                    int dot = name.IndexOf('.');
                    if (dot > 0) return name.Substring(0, dot);
                }
            }
            return "";
        }

        public static bool HasExportedSymbolFile(string minigameDir)
        {
            if (string.IsNullOrEmpty(minigameDir)) return false;
            return File.Exists(Path.Combine(minigameDir, "webgl.wasm.symbols.unityweb")) ||
                   File.Exists(Path.Combine(minigameDir, "webgl.wasm.symbols.unityweb.br"));
        }

        // 从 wasmsplit-ci showfuncname 生成的 .plugincache/codesplit/<appid>_<md5>_*/ 提取并归档首包函数清单
        public static int ExtractAndSaveCollectedFunctions(string minigameDir, string appId)
        {
            string cacheRoot = Path.Combine(minigameDir, ".plugincache", "codesplit");
            var collected = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);

            string savedPath = GetSavedFunctionListFilePath(appId);
            if (File.Exists(savedPath))
            {
                foreach (string raw in File.ReadLines(savedPath, Encoding.UTF8))
                {
                    string line = raw.Trim();
                    if (!string.IsNullOrEmpty(line) && seen.Add(line))
                        collected.Add(line);
                }
            }

            if (Directory.Exists(cacheRoot))
            {
                var txtFiles = Directory.GetFiles(cacheRoot, "*.txt", SearchOption.AllDirectories)
                    .Where(f => f.EndsWith("_primary.txt", StringComparison.OrdinalIgnoreCase) ||
                                f.EndsWith("_increment.txt", StringComparison.OrdinalIgnoreCase))
                    .OrderByDescending(File.GetLastWriteTimeUtc)
                    .ToList();

                foreach (string file in txtFiles)
                {
                    foreach (string raw in File.ReadLines(file, Encoding.UTF8))
                    {
                        string line = raw.Trim();
                        if (string.IsNullOrEmpty(line) || line.EndsWith(":", StringComparison.Ordinal) || line.EndsWith("：", StringComparison.Ordinal))
                            continue;
                        if (seen.Add(line))
                            collected.Add(line);
                    }
                }
            }

            string profileDir = Path.GetDirectoryName(GetSavedFunctionListFilePath(appId));
            if (!string.IsNullOrEmpty(profileDir))
                Directory.CreateDirectory(profileDir);

            if (collected.Count > 0)
                File.WriteAllLines(GetSavedFunctionListFilePath(appId), collected, new UTF8Encoding(false));

            string codeMd5 = ReadExportedCodeMd5(minigameDir);
            if (!string.IsNullOrEmpty(codeMd5))
                File.WriteAllText(GetSavedReferMd5FilePath(appId), codeMd5, new UTF8Encoding(false));

            return collected.Count;
        }

        public static ABWasmSplitSizeSummary InspectSplitSizes(string minigameDir)
        {
            var summary = new ABWasmSplitSizeSummary();
            if (string.IsNullOrEmpty(minigameDir) || !Directory.Exists(minigameDir))
                return summary;

            string primaryDir = Path.Combine(minigameDir, "wasmcode");
            if (Directory.Exists(primaryDir))
            {
                summary.primaryDir = primaryDir;
                summary.primaryWasmBytes = Directory.GetFiles(primaryDir, "*", SearchOption.AllDirectories)
                    .Where(f => f.EndsWith(".wasm.br", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".wasm", StringComparison.OrdinalIgnoreCase))
                    .Sum(f => new FileInfo(f).Length);
            }

            foreach (string subDir in Directory.GetDirectories(minigameDir))
            {
                string name = Path.GetFileName(subDir);
                if (string.Equals(name, "wasmcode", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (name.StartsWith("wasmcode", StringComparison.OrdinalIgnoreCase) ||
                    name.IndexOf("wasmsub", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    long bytes = Directory.GetFiles(subDir, "*", SearchOption.AllDirectories)
                        .Where(f => f.EndsWith(".wasm.br", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".wasm", StringComparison.OrdinalIgnoreCase))
                        .Sum(f => new FileInfo(f).Length);
                    if (bytes > 0)
                    {
                        summary.hasCodeSplit = true;
                        summary.secondarySubpackageCount++;
                        summary.secondaryWasmBytes += bytes;
                        summary.secondaryDirs.Add(name);
                    }
                }
            }

            // 兼容检查 game.json 中是否已写入代码分包子包
            string gameJsonPath = Path.Combine(minigameDir, "game.json");
            if (!summary.hasCodeSplit && File.Exists(gameJsonPath))
            {
                string gameJson = File.ReadAllText(gameJsonPath, Encoding.UTF8);
                if (gameJson.Contains("wasmcode1") || gameJson.Contains("wasm_sub"))
                    summary.hasCodeSplit = true;
            }
            return summary;
        }

        public static void SetWxProfilingFuncs(bool enable)
        {
            var wxObj = ABWeixinMiniGameSetup.FindWeixinEditorConfig(out string wxPath);
            if (wxObj == null) return;
            var so = new SerializedObject(wxObj);
            so.Update();
            var comp = so.FindProperty("CompileOptions");
            var prop = comp?.FindPropertyRelative("profilingFuncs");
            if (prop != null && prop.boolValue != enable)
            {
                prop.boolValue = enable;
                so.ApplyModifiedProperties();
                EditorUtility.SetDirty(wxObj);
                if (!wxPath.StartsWith("Packages/", StringComparison.OrdinalIgnoreCase) &&
                    !wxPath.Replace('\\', '/').Contains("/PackageCache/"))
                {
                    AssetDatabase.SaveAssetIfDirty(wxObj);
                }
            }
        }

        static void EnqueueInstallIfMissing(AsyncCliRunner runner)
        {
            if (IsWasmSplitCiInstalled()) return;
            string toolDir = GetLocalToolDir();
            Directory.CreateDirectory(toolDir);
            string pkgJson = Path.Combine(toolDir, "package.json");
            if (!File.Exists(pkgJson))
                File.WriteAllText(pkgJson, "{\n  \"name\": \"wx-wasmsplit-local\",\n  \"private\": true\n}\n", new UTF8Encoding(false));

            string npmCmd = DetectNpmCmdPath();
            if (string.IsNullOrEmpty(npmCmd))
                throw new InvalidOperationException("未检测到可用的 npm.cmd，无法自动安装 wasmsplit-ci。");

            runner.Enqueue(
                "自动安装微信官方 WASM 拆分工具 (wasmsplit-ci)...",
                "cmd.exe",
                string.Format("/c \"\"{0}\" install wasmsplit-ci --no-audit --no-fund\"", npmCmd),
                toolDir);
        }

        static string Quote(string s) => "\"" + (s ?? "").Replace("\"", "\\\"") + "\"";

        // 流程 A-1：首次/重采/补采 —— 初始化版本并生成带采集探针的 Profile 分包
        // 1) 若当前目录尚未分包：执行 2 次幂等 init，完成上传并进入 selectVersion 自动生成并下载 Profile 采集包；
        // 2) 若当前目录已完成过一次分包（Stage=waitStartRecord，例如开发者工具提示“wasm子包在callmain期间加载，请使用分包工具继续收集”）：
        //    直接执行 dosplit --opt-profile（不带 --release），在保留云端已收集函数的基础上重新生成 Profile 采集包以补采遗漏函数。
        public static AsyncCliRunner StartProfileCollectionAsync(
            string minigameDir,
            string pemKeyPath,
            string versionDesc,
            Action<bool, string> onComplete)
        {
            string nodeExe = ValidateSplitPrerequisites(minigameDir, pemKeyPath);
            var runner = new AsyncCliRunner();
            EnqueueInstallIfMissing(runner);

            string cliPathExpr = Path.Combine(GetLocalToolDir(), "node_modules", "wasmsplit-ci", "bin", "cli.js");
            string desc = string.IsNullOrWhiteSpace(versionDesc) ? ("profile-" + DateTime.Now.ToString("yyyyMMdd-HHmm")) : versionDesc.Trim();

            var splitSummary = InspectSplitSizes(minigameDir);
            if (splitSummary.hasCodeSplit)
            {
                runner.Enqueue(
                    "基于当前已分包版本生成增量补采包 (wasmsplit-ci dosplit --opt-profile)...",
                    nodeExe,
                    string.Format("{0} dosplit -p {1} -k {2} --opt-profile", Quote(cliPathExpr), Quote(minigameDir), Quote(pemKeyPath)),
                    minigameDir);
            }
            else
            {
                runner.Enqueue(
                    "1/2 上传 WASM 与符号表并云端预处理 (wasmsplit-ci init)...",
                    nodeExe,
                    string.Format("{0} init -p {1} -k {2} -d {3}", Quote(cliPathExpr), Quote(minigameDir), Quote(pemKeyPath), Quote(desc)),
                    minigameDir);

                runner.Enqueue(
                    "2/2 生成并下载首屏函数采集包 (wasmsplit-ci init)...",
                    nodeExe,
                    string.Format("{0} init -p {1} -k {2} -d {3}", Quote(cliPathExpr), Quote(minigameDir), Quote(pemKeyPath), Quote(desc)),
                    minigameDir);
            }

            runner.Start(onComplete);
            return runner;
        }

        // 流程 A-2：首次/重采跑完首屏后 —— 拉取并保存函数表 + 切出正式首包与二次下载子包
        public static AsyncCliRunner FinishCollectionAndSplitReleaseAsync(
            string minigameDir,
            string appId,
            string pemKeyPath,
            Action<bool, string> onComplete)
        {
            string nodeExe = ValidateSplitPrerequisites(minigameDir, pemKeyPath);
            var runner = new AsyncCliRunner();
            EnqueueInstallIfMissing(runner);

            string cliPathExpr = Path.Combine(GetLocalToolDir(), "node_modules", "wasmsplit-ci", "bin", "cli.js");

            runner.Enqueue(
                "查询云端已收集首屏函数状态 (wasmsplit-ci getinfo)...",
                nodeExe,
                string.Format("{0} getinfo -p {1} -k {2}", Quote(cliPathExpr), Quote(minigameDir), Quote(pemKeyPath)),
                minigameDir);

            runner.Enqueue(
                "拉取并备份首包函数列表至本地工程缓存 (wasmsplit-ci showfuncname)...",
                nodeExe,
                string.Format("{0} showfuncname -p {1} -k {2}", Quote(cliPathExpr), Quote(minigameDir), Quote(pemKeyPath)),
                minigameDir,
                () => ExtractAndSaveCollectedFunctions(minigameDir, appId));

            runner.Enqueue(
                "自动拆分正式版 WASM（首包 wasmcode + 二次下载子包 wasmcode1）...",
                nodeExe,
                string.Format("{0} dosplit -p {1} -k {2} --release --opt-func", Quote(cliPathExpr), Quote(minigameDir), Quote(pemKeyPath)),
                minigameDir,
                () => ExtractAndSaveCollectedFunctions(minigameDir, appId));

            runner.Start(onComplete);
            return runner;
        }

        // 流程 B：日常一键免重采 —— 复用本地保存的历史函数表与 referMd5 直接拆出正式首包 + 二次下载子包
        public static AsyncCliRunner RunAutoIncrementalReleaseSplitAsync(
            string minigameDir,
            string appId,
            string pemKeyPath,
            string versionDesc,
            Action<bool, string> onComplete)
        {
            string nodeExe = ValidateSplitPrerequisites(minigameDir, pemKeyPath);
            bool hasProfile = HasSavedFunctionProfile(appId, out string funcFile, out int funcCount, out string referMd5);
            if (!hasProfile && string.IsNullOrEmpty(referMd5))
                throw new InvalidOperationException("本地尚未保存过首屏函数表，请先走一次【首次采集首屏函数】。");

            var runner = new AsyncCliRunner();
            EnqueueInstallIfMissing(runner);

            string cliPathExpr = Path.Combine(GetLocalToolDir(), "node_modules", "wasmsplit-ci", "bin", "cli.js");
            string desc = string.IsNullOrWhiteSpace(versionDesc) ? ("release-" + DateTime.Now.ToString("yyyyMMdd-HHmm")) : versionDesc.Trim();
            string currentMd5 = ReadExportedCodeMd5(minigameDir);
            string referArg = (!string.IsNullOrEmpty(referMd5) && !string.Equals(referMd5, currentMd5, StringComparison.OrdinalIgnoreCase))
                ? (" -r " + Quote(referMd5))
                : "";

            runner.Enqueue(
                "初始化并继承历史版本符号映射 (wasmsplit-ci init)...",
                nodeExe,
                string.Format("{0} init -p {1} -k {2} -d {3}{4}", Quote(cliPathExpr), Quote(minigameDir), Quote(pemKeyPath), Quote(desc), referArg),
                minigameDir);

            runner.Enqueue(
                "推进版本状态至可拆分阶段 (wasmsplit-ci init)...",
                nodeExe,
                string.Format("{0} init -p {1} -k {2} -d {3}{4}", Quote(cliPathExpr), Quote(minigameDir), Quote(pemKeyPath), Quote(desc), referArg),
                minigameDir);

            if (hasProfile && funcCount > 0 && File.Exists(funcFile))
            {
                runner.Enqueue(
                    string.Format("上报复用本地已保存的 {0} 个首屏必需函数 (reportfuncname)...", funcCount),
                    nodeExe,
                    string.Format("{0} reportfuncname -p {1} -k {2} -r {3}", Quote(cliPathExpr), Quote(minigameDir), Quote(pemKeyPath), Quote(funcFile)),
                    minigameDir);
            }

            runner.Enqueue(
                "自动拆分正式版 WASM（首包 wasmcode + 二次下载子包 wasmcode1）...",
                nodeExe,
                string.Format("{0} dosplit -p {1} -k {2} --release --opt-func", Quote(cliPathExpr), Quote(minigameDir), Quote(pemKeyPath)),
                minigameDir,
                () =>
                {
                    if (!string.IsNullOrEmpty(currentMd5))
                    {
                        string dir = Path.GetDirectoryName(GetSavedReferMd5FilePath(appId));
                        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                        File.WriteAllText(GetSavedReferMd5FilePath(appId), currentMd5, new UTF8Encoding(false));
                    }
                });

            runner.Start(onComplete);
            return runner;
        }

        static string ValidateSplitPrerequisites(string minigameDir, string pemKeyPath)
        {
            if (string.IsNullOrWhiteSpace(minigameDir) || !Directory.Exists(minigameDir) || !File.Exists(Path.Combine(minigameDir, "game.js")))
                throw new InvalidOperationException("未找到已导出的微信小游戏工程目录（缺少 game.js）：" + minigameDir);
            if (!HasExportedSymbolFile(minigameDir))
                throw new InvalidOperationException("导出的小游戏目录中缺少符号表 webgl.wasm.symbols.unityweb（请确认已通过第 2 步完整导出微信小游戏工程）。");
            if (string.IsNullOrWhiteSpace(pemKeyPath) || !File.Exists(pemKeyPath))
                throw new InvalidOperationException("请先选择或一键生成 Wasm 分包 CI 专用的 RSA 私钥文件 (.pem)。");
            if (Regex.IsMatch(Path.GetFileName(pemKeyPath), @"^private\.wx[0-9a-f]{16}\.key$", RegexOptions.IgnoreCase))
                UnityEngine.Debug.LogWarning(UploadKeyWarning);
            string nodeExe = DetectModernNodeExecutable(out _);
            if (string.IsNullOrEmpty(nodeExe))
                throw new InvalidOperationException("未检测到 Node.js (>= v14) 运行环境，请在界面指定 node.exe 路径。");
            return nodeExe;
        }

        public static string GetDefaultKeyDirectory()
        {
            return Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Library", "ABBuild", "WasmSplitKeys"));
        }

        // 一键生成符合微信 wasmsplit-ci (RSA-PSS-SHA256) 规范的标准 PEM 格式 RSA-2048 公私钥对（免装 OpenSSL）
        public static void GenerateRsaKeyPairPem(
            string appId,
            string outputDir,
            out string privateKeyPath,
            out string publicKeyPath,
            out string publicKeyPem)
        {
            string nodeExe = DetectModernNodeExecutable(out _);
            if (string.IsNullOrEmpty(nodeExe))
                throw new InvalidOperationException("未检测到 Node.js (>= v14)，无法自动生成 RSA 公私钥对。");

            if (string.IsNullOrWhiteSpace(outputDir))
                outputDir = GetDefaultKeyDirectory();
            Directory.CreateDirectory(outputDir);

            string safeId = SanitizeAppId(appId);
            privateKeyPath = Path.Combine(outputDir, "wasmsplit_" + safeId + "_private.pem");
            publicKeyPath = Path.Combine(outputDir, "wasmsplit_" + safeId + "_public.pem");

            string js =
                "const fs=require('fs'),c=require('crypto');" +
                "const{publicKey,privateKey}=c.generateKeyPairSync('rsa',{modulusLength:2048,publicKeyEncoding:{type:'spki',format:'pem'},privateKeyEncoding:{type:'pkcs8',format:'pem'}});" +
                "fs.writeFileSync(process.argv[1],privateKey,{encoding:'utf8',mode:0o600});" +
                "fs.writeFileSync(process.argv[2],publicKey,'utf8');";

            var psi = new ProcessStartInfo(nodeExe, "-e " + Quote(js) + " " + Quote(privateKeyPath) + " " + Quote(publicKeyPath))
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            using (var proc = Process.Start(psi))
            {
                if (proc == null)
                    throw new InvalidOperationException("无法启动 Node.js 生成密钥。");
                string stderr = proc.StandardError.ReadToEnd();
                proc.WaitForExit(15000);
                if (proc.ExitCode != 0 || !File.Exists(privateKeyPath) || !File.Exists(publicKeyPath))
                    throw new InvalidOperationException("生成 RSA 公私钥失败：" + stderr);
            }

            publicKeyPem = File.ReadAllText(publicKeyPath, Encoding.UTF8).Trim();
        }

        public static string GetLatestPluginLogPath(string minigameDir)
        {
            if (string.IsNullOrWhiteSpace(minigameDir)) return "";
            string p = Path.Combine(minigameDir, ".plugincache", "codesplit", "log", "latest.log");
            return File.Exists(p) ? p : "";
        }

        public static string ReadLatestPluginLogTail(string minigameDir, int maxLines = 24)
        {
            string logPath = GetLatestPluginLogPath(minigameDir);
            if (string.IsNullOrEmpty(logPath)) return "";
            try
            {
                if (maxLines <= 0) return "";
                var tail = new Queue<string>();
                foreach (var line in File.ReadLines(logPath, Encoding.UTF8))
                {
                    string text = FilterLogLine(line);
                    if (text.Contains("[init]projectPath=")) tail.Clear();
                    if (tail.Count >= maxLines) tail.Dequeue();
                    tail.Enqueue(text);
                }
                return string.Join("\n", tail);
            }
            catch { return ""; }
        }

        public static string DiagnoseFailureHint(string combinedLog)
        {
            if (string.IsNullOrEmpty(combinedLog)) return "";
            string log = string.Join("\n", combinedLog.Split('\n').Select(FilterLogLine));
            var hints = new List<string>();
            if (Regex.IsMatch(log, @"(?<!\d)-?10000404(?!\d)"))
                hints.Add("【分包公钥未配置】请在对应 AppID 的微信公众平台「开发支持 → 研发工具箱 → 密钥管理 → Wasm 分包 CI 鉴权」配置公钥。");
            if (Regex.IsMatch(log, @"(?<!\d)-?10000401(?!\d)|verify signature error", RegexOptions.IgnoreCase))
                hints.Add("【WASM 分包验签失败】请核对 AppID 和分包 CI 公私钥是否配对。不要使用代码上传密钥 private.<AppID>.key。");
            if (Regex.IsMatch(log, @"SyntaxError:[^\r\n]*JSON|SyntaxError:[^\r\n]*\r?\n\s*at JSON\.parse", RegexOptions.IgnoreCase))
                hints.Add("【JSON 解析失败】请检查小游戏目录和 .plugincache 中的 JSON 文件，确认没有同时运行多个分包任务。");
            if (log.IndexOf("whitelist", StringComparison.OrdinalIgnoreCase) >= 0 || log.Contains("白名单"))
                hints.Add("【IP 白名单】请核对微信公众平台的 IP 白名单是否包含当前公网出口 IP。");
            return string.Join("\n", hints);
        }
    }
}
