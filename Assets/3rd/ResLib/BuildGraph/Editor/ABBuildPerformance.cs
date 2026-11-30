using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;

namespace ResourceBuildGraph
{
    // Only pure file operations belong here. Unity APIs and progress stay on the caller.
    internal static class ABFileWork
    {
        internal static int Workers(int value) { return value <= 0 ? 2 : Math.Min(value, 8); }

        internal static void Run<T>(IReadOnlyList<T> files, int workers, Action<T, CancellationToken> action,
            Action<int, int> progress = null)
        {
            if (files.Count == 0) return;
            int completed = 0;
            Exception failure = null;
            using (var cancel = new CancellationTokenSource())
            {
                var task = Task.Run(() =>
                {
                    try
                    {
                        Parallel.For(0, files.Count, new ParallelOptions {
                            MaxDegreeOfParallelism = Workers(workers), CancellationToken = cancel.Token }, i =>
                        {
                            try { action(files[i], cancel.Token); Interlocked.Increment(ref completed); }
                            catch (Exception ex)
                            {
                                Interlocked.CompareExchange(ref failure, ex, null);
                                cancel.Cancel(); throw;
                            }
                        });
                    }
                    catch (Exception ex) { Interlocked.CompareExchange(ref failure, ex, null); }
                });
                try
                {
                    progress?.Invoke(0, files.Count);
                    while (!task.Wait(100)) progress?.Invoke(Volatile.Read(ref completed), files.Count);
                    if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
                    progress?.Invoke(completed, files.Count);
                }
                finally
                {
                    // A cancelled/failed publication must not leave background writers
                    // touching a directory while recovery moves it into the archive.
                    cancel.Cancel(); task.GetAwaiter().GetResult();
                }
            }
        }

        internal static void Run<T>(IReadOnlyList<T> files, int workers, string label, Action<T, CancellationToken> action)
        { Run(files, workers, action, (done, total) => ABGraphBuilder.ReportProgress(label + "：" + done + " / " + total)); }
    }

    internal sealed class ABBuildTiming : IDisposable
    {
        readonly string directory, phase;
        readonly Stopwatch watch = Stopwatch.StartNew();
        internal ABBuildTiming(string directory, string phase) { this.directory = directory; this.phase = phase; }
        public void Dispose() { Record(directory, phase, watch.Elapsed.TotalSeconds); }
        internal static void Record(string directory, string phase, double seconds)
        {
            string path = Path.Combine(directory, "BuildTimings.tsv");
            if (!File.Exists(path)) File.WriteAllText(path, "phase\tseconds\n");
            File.AppendAllText(path, phase + "\t" + seconds.ToString("F3", CultureInfo.InvariantCulture) + "\n");
        }
    }
}
