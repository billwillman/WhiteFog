using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace ResourceBuildGraph
{
    public sealed class ABPublishArchivePlan
    {
        internal string root, version;
        internal bool player, pointer;
        internal string signature;
        internal readonly List<string> names = new List<string>();
        public bool HasOutput => names.Count != 0;
        public string Description => "输出根目录：" + root + "\n归档后原位置将腾空，旧文件完整保留。\n\n" + string.Join("\n", names);
    }

    // Recovery is layout-driven, never project/asset-name driven. All moves stay
    // inside the configured output root; other versions and unknown files stay put.
    public static class ABPublishRecovery
    {
        static readonly string[] PlayerNames = { "Win_Build", "WebGL_Build", "PLAYER_STARTED.txt", "PLAYER_SUCCESS.txt", "PLAYER_FAILED.txt", "PlayerBuild.log", "PlayerProbe.txt", "PlayerProbe.log" };
        static bool Exists(string path) => File.Exists(path) || Directory.Exists(path);
        static string Child(string root, string name)
        {
            string path = Path.GetFullPath(Path.Combine(root, name));
            if (!string.Equals(Path.GetDirectoryName(path), root, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("归档目标必须是输出根目录的直属项。");
            ABOutputLayout.EnsureNoLinks(path); return path;
        }
        public static ABPublishArchivePlan Inspect(ABBuildGraph graph) => Inspect(ABOutputLayout.Resolve(graph), true, true);
        internal static ABPublishArchivePlan Inspect(ABOutputLayout layout, bool player, bool pointer)
        {
            string root = ABGraphBuilder.ValidateOutputRoot(layout.root);
            ABOutputLayout.ValidateVersion(layout.version);
            var plan = new ABPublishArchivePlan { root = root, version = layout.version, player = player, pointer = pointer };
            var names = new List<string> { "Proj", ".p", layout.version, ".manifest_" + layout.version };
            if (player) names.AddRange(PlayerNames);
            string latest = Child(root, "version.txt");
            if (pointer && File.Exists(latest) && File.ReadLines(latest).Any(l => l.Trim() == "res=" + layout.version)) names.Add("version.txt");
            foreach (string name in names) if (Exists(Child(root, name))) plan.names.Add(name);
            plan.signature = Signature(plan); return plan;
        }
        static string Signature(ABPublishArchivePlan plan) => string.Join("\n", plan.names.Select(name =>
        {
            string path = Child(plan.root, name);
            return name + "|" + (Directory.Exists(path) ? "dir" : new FileInfo(path).Length.ToString()) + "|" + File.GetLastWriteTimeUtc(path).Ticks;
        }));
        internal static IDisposable Acquire(string root)
        {
            root = ABGraphBuilder.ValidateOutputRoot(root); Directory.CreateDirectory(root);
            string path = Child(root, ".publish.lock");
            try { return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException ex) { throw new InvalidOperationException("该输出目录正在发布 / 归档，请等待当前任务结束。", ex); }
        }
        static void CheckTree(string path)
        {
            ABOutputLayout.EnsureNoLinks(path);
            if (!Directory.Exists(path)) return;
            foreach (string file in Directory.GetFiles(path)) ABOutputLayout.EnsureNoLinks(file);
            foreach (string directory in Directory.GetDirectories(path)) CheckTree(directory);
        }
        internal static void RequireIdle(string root)
        {
            string project = Child(root, "Proj"), lockFile = Path.Combine(project, "Temp/UnityLockfile");
            ABOutputLayout.EnsureNoLinks(lockFile);
            if (File.Exists(lockFile))
            {
                try { using (File.Open(lockFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { } }
                catch (IOException ex) { throw new InvalidOperationException("生成的 Proj 仍被编辑器占用，不能归档或重新发布。请先关闭该 Proj。", ex); }
            }
            string started = Child(root, "PLAYER_STARTED.txt");
            if (!File.Exists(started)) return;
            string pidLine = File.ReadLines(started).FirstOrDefault(l => l.StartsWith("PID=", StringComparison.Ordinal));
            if (pidLine == null || !int.TryParse(pidLine.Substring(4), out int pid)) return;
            try
            {
                using (var process = Process.GetProcessById(pid))
                    if (!process.HasExited && process.StartTime.ToUniversalTime() <= File.GetLastWriteTimeUtc(started).AddSeconds(2))
                        throw new InvalidOperationException("Player 出包进程仍在运行（PID " + pid + "），不能归档输出。请先等待或正常关闭该任务。");
            }
            catch (ArgumentException) { } // Old PID no longer exists.
        }
        public static string Archive(ABPublishArchivePlan plan)
        {
            if (plan == null) throw new ArgumentNullException(nameof(plan));
            using (Acquire(plan.root)) return ArchiveLocked(plan);
        }
        internal static string ArchiveLocked(ABPublishArchivePlan plan)
        {
            var layout = new ABOutputLayout { root = plan.root, version = plan.version };
            var fresh = Inspect(layout, plan.player, plan.pointer);
            if (fresh.signature != plan.signature || !fresh.names.SequenceEqual(plan.names)) throw new InvalidOperationException("确认后输出目录已变化，请重新检查归档清单。");
            RequireIdle(plan.root);
            if (!plan.HasOutput) return "";
            foreach (string name in plan.names) CheckTree(Child(plan.root, name));
            string archives = Child(plan.root, ".archives"); Directory.CreateDirectory(archives);
            string archive = Path.Combine(archives, DateTime.UtcNow.ToString("yyyyMMdd-HHmmssfff") + "-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(archive);
            string journal = Path.Combine(archive, "Archive.txt");
            File.WriteAllText(journal, "UTC=" + DateTime.UtcNow.ToString("O") + "\nRoot=" + plan.root + "\nVersion=" + plan.version + "\nPlanned:\n" + string.Join("\n", plan.names) + "\n", new UTF8Encoding(false));
            var moves = new ArchiveMoves(archive, journal);
            try
            {
                foreach (string name in plan.names)
                {
                    moves.Archive(Child(plan.root, name), Path.Combine(archive, name));
                    File.AppendAllText(journal, "Moved: " + name + "\n");
                }
                File.AppendAllText(journal, "COMPLETE\n"); return archive;
            }
            catch (Exception error)
            {
                var rollbackErrors = moves.Rollback();
                try { File.AppendAllText(journal, "FAILED: " + error + "\nRollback: " + string.Join("\n", rollbackErrors)); } catch (IOException) { }
                throw new InvalidOperationException("归档未完成：" + error.Message + "\n已尝试恢复原位置。若文件被独占，请释放占用后重试。详情：" + journal + (rollbackErrors.Count == 0 ? "" : "\n部分文件仍保留在归档内：\n" + string.Join("\n", rollbackErrors)), error);
            }
        }

        // Windows can deny renaming an ancestor of an open directory even when
        // the viewer shares DELETE and the open directory itself can be renamed.
        sealed class ArchiveMoves
        {
            readonly string archive, journal;
            readonly Stack<KeyValuePair<string, string>> undo = new Stack<KeyValuePair<string, string>>();
            int slot;
            internal ArchiveMoves(string archive, string journal) { this.archive = archive; this.journal = journal; }

            [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
            static extern SafeFileHandle CreateFileW(string path, uint access, FileShare share, IntPtr security,
                FileMode disposition, uint flags, IntPtr template);

            static bool CanDetachChildren(string directory, IOException error)
            {
                if (Environment.OSVersion.Platform != PlatformID.Win32NT || (error.HResult & 0xffff) != 5 || !Directory.Exists(directory)) return false;
                // Check DELETE access to the directory without changing it. An ACL
                // denial or an exclusive handle on the directory itself must fail.
                const uint deleteAccess = 0x10000, backupSemantics = 0x02000000;
                using (var handle = CreateFileW(directory, deleteAccess, FileShare.ReadWrite | FileShare.Delete,
                    IntPtr.Zero, FileMode.Open, backupSemantics, IntPtr.Zero)) return !handle.IsInvalid;
            }

            void Rename(string source, string destination)
            {
                ABOutputLayout.EnsureNoLinks(source);
                ABOutputLayout.EnsureNoLinks(destination);
                Move(source, destination);
                undo.Push(new KeyValuePair<string, string>(destination, source));
            }

            internal void Archive(string source, string destination)
            {
                var parked = new Stack<KeyValuePair<string, string>>();
                Transfer(source, destination, destination, parked);
                foreach (var entry in parked) Rename(entry.Key, entry.Value);
            }

            void Transfer(string source, string next, string final, Stack<KeyValuePair<string, string>> parked)
            {
                try { Rename(source, next); }
                catch (IOException error) when (CanDetachChildren(source, error))
                {
                    var children = Directory.GetFileSystemEntries(source);
                    if (children.Length == 0) throw;
                    foreach (string child in children)
                    {
                        string temporary = Path.Combine(archive, ".pending-" + (++slot));
                        string target = Path.Combine(final, Path.GetFileName(child));
                        File.AppendAllText(journal, "Park: " + child + " -> " + temporary + " -> " + target + "\n");
                        Transfer(child, temporary, target, parked);
                    }
                    Rename(source, next);
                }
                // Restore parent directories before the children parked beneath them.
                if (next != final) parked.Push(new KeyValuePair<string, string>(next, final));
            }

            internal List<string> Rollback()
            {
                var errors = new List<string>();
                foreach (var entry in undo)
                {
                    try { Move(entry.Key, entry.Value); }
                    catch (Exception ex) { errors.Add(entry.Key + " -> " + entry.Value + ": " + ex.Message); }
                }
                return errors;
            }
        }
        internal static void Move(string source, string destination, Action beforeAttempt = null)
        {
            // File scanners can briefly hold freshly copied packages. Retry only
            // sharing/access locks, never overwrite, never wait without a bound.
            for (int attempt = 0; ; attempt++)
            {
                beforeAttempt?.Invoke();
                if (Exists(destination)) throw new IOException("拒绝覆盖归档 / 恢复目标：" + destination);
                try
                {
                    if (Directory.Exists(source)) Directory.Move(source, destination); else File.Move(source, destination);
                    return;
                }
                catch (IOException error) when (attempt < 7 && ((error.HResult & 0xffff) == 5 || (error.HResult & 0xffff) == 32 || (error.HResult & 0xffff) == 33))
                { System.Threading.Thread.Sleep(Math.Min(250, 100 + attempt * 50)); }
            }
        }
    }
}
