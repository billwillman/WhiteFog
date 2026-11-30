using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;

namespace ResourceBuildGraph
{
    // Read-only observer. Works with already-generated projects as well as new
    // ones; never rewrites a running project's inputs or guesses a time percent.
    internal sealed class ABPlayerBuildProgress
    {
        internal const int MaximumReadBytes = 256 * 1024;
        internal static readonly string[] Steps = { "启动", "导入", "编译", "构建", "完成" };
        readonly byte[] buffer = new byte[MaximumReadBytes];
        string root, identity, partial = "", error = "";
        long offset;
        DateTime started, finished, activity;
        internal string Title { get; private set; } = "Player 尚未开始出包";
        internal string Detail { get; private set; } = "";
        internal bool Active { get; private set; }
        internal bool ProcessAlive { get; private set; }
        internal bool Failed { get; private set; }
        internal bool Succeeded { get; private set; }
        internal int Step { get; private set; }
        internal int ProcessId { get; private set; }
        internal double ElapsedSeconds { get; private set; }
        internal double QuietSeconds { get; private set; }
        internal int BytesRead { get; private set; }

        void Reset(string directory, string token)
        {
            root = directory; identity = token; partial = error = Detail = ""; offset = 0;
            started = finished = activity = default; Step = ProcessId = 0;
            Active = ProcessAlive = Failed = Succeeded = false; ElapsedSeconds = QuietSeconds = 0;
            Title = "Player 尚未开始出包";
        }

        internal static bool ProcessMatches(int pid, long expectedStart)
        {
            try
            {
                using (var process = Process.GetProcessById(pid))
                    return !process.HasExited && Math.Abs(process.StartTime.ToUniversalTime().Ticks - expectedStart) <= TimeSpan.FromSeconds(15).Ticks;
            }
            catch (ArgumentException) { return false; }
            catch (InvalidOperationException) { return false; }
            catch (System.ComponentModel.Win32Exception) { return false; }
        }

        internal void Refresh(string project, DateTime now, Func<int, long, bool> running = null)
        {
            BytesRead = 0;
            if (string.IsNullOrEmpty(project)) { Reset(null, null); return; }
            try
            {
                string directory = Path.GetDirectoryName(Path.GetFullPath(project));
                string marker = Path.Combine(directory, "PLAYER_STARTED.txt");
                if (!File.Exists(marker)) { Reset(directory, null); return; }
                string launch = ReadSmall(marker), token = File.GetLastWriteTimeUtc(marker).Ticks + ":" + launch;
                if (root != directory || identity != token) Reset(directory, token);
                long ticks;
                started = long.TryParse(Value(launch, "START_UTC_TICKS"), out ticks) && ticks > 0 && ticks <= DateTime.MaxValue.Ticks
                    ? new DateTime(ticks, DateTimeKind.Utc) : File.GetLastWriteTimeUtc(marker);
                int pid; ProcessId = int.TryParse(Value(launch, "PID"), out pid) ? pid : 0;
                long processStart = long.TryParse(Value(launch, "PROCESS_START_UTC_TICKS"), out ticks) ? ticks : started.Ticks;
                Active = ProcessAlive = ProcessId > 0 && (running ?? ProcessMatches)(ProcessId, processStart);
                ReadLog(Path.Combine(directory, "PlayerBuild.log"));
                string success = Path.Combine(directory, "PLAYER_SUCCESS.txt"), failure = Path.Combine(directory, "PLAYER_FAILED.txt");
                bool hasSuccess = Fresh(success), hasFailure = Fresh(failure);
                Failed = Succeeded = false;
                if (hasFailure && (!hasSuccess || File.GetLastWriteTimeUtc(failure) >= File.GetLastWriteTimeUtc(success)))
                    Complete(false, "Player 出包失败", ReadSmall(failure), File.GetLastWriteTimeUtc(failure));
                else if (hasSuccess)
                {
                    string report = ReadSmall(success);
                    string recordedTarget = Value(report, "target");
                    // Older Windows jobs have no target field.
                    var target = UnityEditor.BuildTarget.StandaloneWindows64;
                    bool artifacts = (recordedTarget.Length == 0 || Enum.TryParse(recordedTarget, out target)) &&
                        ABPlayerBuildEntry.Supports(target) && ABPlayerBuildEntry.HasPlayerArtifacts(directory, target);
                    bool valid = report.StartsWith("Succeeded", StringComparison.Ordinal) && Value(report, "errors") == "0" && Value(report, "validation") == "PASS" && artifacts;
                    Complete(valid, valid ? "Player 出包成功" : "Player 出包结果校验未通过", valid ? report : "成功记录或 Player 产物不完整，请查看 PlayerBuild.log。\n" + report, File.GetLastWriteTimeUtc(success));
                }
                else if (Active)
                {
                    finished = default;
                    Title = "Player 出包进行中 · " + Steps[Step] + "（尚未完成）";
                    if (!string.IsNullOrEmpty(error)) Title += " · 已记录错误，等待构建结果";
                }
                else Complete(false, "Player 出包已停止，未确认成功", string.IsNullOrEmpty(error) ? "进程已退出或身份不匹配；请检查 PlayerBuild.log，不能视为出包成功。" : error, finished == default ? now : finished);
                ElapsedSeconds = Math.Max(0, ((finished == default ? now : finished) - started).TotalSeconds);
                QuietSeconds = activity == default ? ElapsedSeconds : Math.Max(0, (now - activity).TotalSeconds);
            }
            catch (IOException) { Detail = "暂时无法读取出包状态，将在下一次刷新重试。"; }
            catch (UnauthorizedAccessException) { Detail = "暂时无法访问出包日志，将在下一次刷新重试。"; }
        }

        bool Fresh(string file) => File.Exists(file) && File.GetLastWriteTimeUtc(file) >= started;
        void Complete(bool success, string title, string detail, DateTime ended)
        {
            Active = false; Succeeded = success; Failed = !success;
            Title = title; Detail = Clip(detail, 1200); finished = ended;
            if (success) Step = Steps.Length - 1;
        }
        static string Value(string text, string key)
        {
            using (var reader = new StringReader(text))
                for (string line; (line = reader.ReadLine()) != null;)
                    if (line.StartsWith(key + "=", StringComparison.Ordinal)) return line.Substring(key.Length + 1).Trim();
            return "";
        }
        static string ReadSmall(string path)
        {
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var reader = new StreamReader(stream))
            { var chars = new char[8192]; return new string(chars, 0, reader.Read(chars, 0, chars.Length)); }
        }
        static string Clip(string value, int limit) => value.Length > limit ? value.Substring(0, limit) + "…" : value;

        void ReadLog(string path)
        {
            if (!File.Exists(path) || File.GetLastWriteTimeUtc(path) < started) return;
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                if (stream.Length < offset) { offset = 0; partial = error = ""; }
                bool skipped = stream.Length - offset > MaximumReadBytes;
                if (skipped) { offset = stream.Length - MaximumReadBytes; partial = ""; }
                stream.Position = offset;
                while (BytesRead < buffer.Length)
                { int count = stream.Read(buffer, BytesRead, buffer.Length - BytesRead); if (count == 0) break; BytesRead += count; }
                offset = stream.Position;
                if (BytesRead == 0) return;
                activity = File.GetLastWriteTimeUtc(path);
                string text = partial + Encoding.UTF8.GetString(buffer, 0, BytesRead);
                int cursor = 0, end;
                if (skipped) { end = text.IndexOf('\n'); cursor = end < 0 ? text.Length : end + 1; }
                while ((end = text.IndexOf('\n', cursor)) >= 0)
                { Observe(text.Substring(cursor, Math.Min(end - cursor, 2048)).TrimEnd('\r')); cursor = end + 1; }
                partial = Clip(text.Substring(cursor), 2048);
            }
        }

        internal void Observe(string line)
        {
            // Only recognized progress lines are displayed: never dump licensing
            // messages, command lines or unrelated output into the panel.
            if (line.StartsWith("Start importing ", StringComparison.Ordinal))
            {
                int end = line.IndexOf(" using Guid", StringComparison.Ordinal);
                Detail = "导入：" + Clip(end > 16 ? line.Substring(16, end - 16) : line.Substring(16), 500);
                if (Step < 3) Step = 1;
            }
            else if (line.Contains("[ABPublish] Preparing")) { Step = 3; Detail = "校验出包输入与程序集"; }
            else if (line.Contains("[ABPublish] Building") || line.Contains("Building Player") || line.Contains("BuildPlayer: start"))
            { Step = 3; Detail = "正在构建 Player"; }
            else if (line.Contains("[ABPublish] Validating")) { Step = 3; Detail = "校验最终产物与构建结果"; }
            else if (line.Contains("Compiling shader") || line.Contains("Compiling compute shader"))
            { Step = 3; Detail = Clip(line, 500); }
            else if (line.Contains("ScriptCompilation") || line.Contains("CompilerOutput") || line.Contains("Begin MonoManager ReloadAssembly") || line.Contains("Starting script compilation"))
            { if (Step < 3) Step = 2; Detail = "脚本编译 / 程序集加载"; }
            if (line.Contains("error CS") || line.Contains("Aborting batchmode") || line.Contains("Scripts have compiler errors") || line.Contains("BuildFailedException"))
                error = Clip(line, 1000);
        }
    }
}
