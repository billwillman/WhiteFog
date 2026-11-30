using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace ResourceBuildGraph
{
    // Unity lookups are pumped exclusively by EditorApplication.update. Workers see only
    // the managed snapshot; no UnityEngine.Object/AssetDatabase calls in Task.Run.
    internal sealed class ABPreviewJob : IDisposable
    {
        internal enum Phase { Inputs, Rules, Dependencies, Finish, Done }
        readonly ABGraphAnalysis analysis;
        readonly ABPreviewCatalog catalog;
        readonly CancellationTokenSource cancellation = new CancellationTokenSource();
        readonly Stopwatch elapsed = Stopwatch.StartNew();
        readonly string projectRoot;
        readonly int workers, generation, threadId;
        readonly ABBuildGraph inputGraph; // Only read on the editor thread for error-result validation.
        readonly int inputDirtyCount;
        IEnumerator<int> capture;
        Task worker;
        bool disposed;
        internal readonly ABPreviewMetrics metrics = new ABPreviewMetrics();
        internal Phase CurrentPhase { get; private set; }
        internal bool Done { get { return CurrentPhase == Phase.Done; } }
        internal bool Cancelled { get; private set; }
        internal BuildPlan Result { get; private set; }
        internal string Message { get; private set; } = "准备预览";
        internal float Progress
        {
            get
            {
                float ratio = analysis == null ? 0 : analysis.Captured / (float)Math.Max(1, analysis.Scheduled);
                return CurrentPhase == Phase.Inputs ? .4f * ratio : CurrentPhase == Phase.Rules ? .42f :
                    CurrentPhase == Phase.Dependencies ? .45f + .4f * ratio : CurrentPhase == Phase.Finish ? .9f : 1;
            }
        }

        internal ABPreviewJob(ABBuildGraph graph, ABPreviewCache cache, int workers)
        {
            threadId = Thread.CurrentThread.ManagedThreadId;
            generation = ABPreviewChanges.Generation;
            inputGraph = graph;
            inputDirtyCount = graph == null ? -1 : UnityEditor.EditorUtility.GetDirtyCount(graph);
            this.workers = Math.Max(1, Math.Min(8, workers));
            projectRoot = Path.GetDirectoryName(Application.dataPath);
            try
            {
                analysis = new ABGraphAnalysis(new ABGraphSnapshot(graph));
                catalog = new ABPreviewCatalog(cache, metrics);
                capture = analysis.CaptureInputs(catalog, cancellation.Token);
            }
            catch (Exception ex) { Fail(ex); }
        }

        internal bool Matches(ABBuildGraph graph)
        {
            return generation == ABPreviewChanges.Generation && (analysis != null ? analysis.snapshot.Matches(graph) :
                graph == inputGraph && (graph == null ? -1 : UnityEditor.EditorUtility.GetDirtyCount(graph)) == inputDirtyCount);
        }

        internal void Cancel() { if (!disposed && !Done) cancellation.Cancel(); }

        internal void Tick(int budgetMilliseconds)
        {
            if (Thread.CurrentThread.ManagedThreadId != threadId) throw new InvalidOperationException("预览采集只能在创建任务的主线程执行。");
            if (Done || disposed) return;
            if (generation != ABPreviewChanges.Generation) Cancel();
            // Never synchronously wait for a worker from the editor UI (including cancel).
            if (worker != null && !worker.IsCompleted) { if (cancellation.IsCancellationRequested) Message = "正在取消…"; return; }
            try
            {
                if (worker != null) { worker.GetAwaiter().GetResult(); worker = null; }
                cancellation.Token.ThrowIfCancellationRequested();
                if (CurrentPhase == Phase.Rules)
                {
                    CurrentPhase = Phase.Dependencies;
                    capture = analysis.CaptureDependencies(catalog, cancellation.Token);
                }
                else if (CurrentPhase == Phase.Finish)
                {
                    Result = analysis.plan; Result.previewMetrics = metrics; Finish(); Message = metrics.Summary; return;
                }
                var slice = Stopwatch.StartNew(); bool complete;
                do { complete = !capture.MoveNext(); }
                while (!complete && slice.Elapsed.TotalMilliseconds < Math.Max(1, Math.Min(20, budgetMilliseconds)));
                if (CurrentPhase == Phase.Inputs) metrics.inputMilliseconds += slice.Elapsed.TotalMilliseconds;
                else metrics.dependencyMilliseconds += slice.Elapsed.TotalMilliseconds;
                Message = analysis.Status + " (" + analysis.Captured + " / " + analysis.Scheduled + ")";
                if (!complete) return;
                capture.Dispose(); capture = null;
                if (CurrentPhase == Phase.Inputs)
                {
                    CurrentPhase = Phase.Rules; Message = "后台计算筛选与分包规则…";
                    StartWorker(() => analysis.EvaluateRules(cancellation.Token));
                }
                else
                {
                    CurrentPhase = Phase.Finish; Message = "后台校验依赖 / 并行统计文件…";
                    StartWorker(() => analysis.Complete(projectRoot, workers, metrics, cancellation.Token));
                }
            }
            catch (OperationCanceledException) { Cancelled = true; Message = "已取消，保留上次结果"; Finish(); }
            catch (Exception ex) { Fail(ex); }
        }
        void StartWorker(Action action)
        {
            worker = Task.Run(() =>
            {
                var watch = Stopwatch.StartNew();
                try { action(); }
                finally { metrics.workerMilliseconds += watch.Elapsed.TotalMilliseconds; }
            });
        }
        void Fail(Exception ex)
        {
            Result = new BuildPlan { previewMetrics = metrics }; Result.errors.Add(ex.Message);
            Message = "预览失败：" + ex.Message; Finish();
        }
        void Finish()
        {
            capture?.Dispose(); capture = null;
            elapsed.Stop(); metrics.elapsedMilliseconds = elapsed.Elapsed.TotalMilliseconds;
            CurrentPhase = Phase.Done;
        }
        public void Dispose()
        {
            if (disposed) return;
            cancellation.Cancel(); disposed = true; capture?.Dispose(); capture = null;
            if (worker == null || worker.IsCompleted)
            { if (worker != null && worker.IsFaulted) { var observed = worker.Exception; } cancellation.Dispose(); }
            else
            {
                // Window closure/domain reload must not block, leak CTS, or leave faults unobserved.
                worker.ContinueWith(t => { if (t.IsFaulted) { var observed = t.Exception; } cancellation.Dispose(); }, TaskScheduler.Default);
            }
        }

        internal static BuildPlan EvaluateBlocking(ABBuildGraph graph, Action<string> progress)
        {
            // Build/export always use a fresh metadata catalog, never a previous preview.
            var metrics = new ABPreviewMetrics(); var elapsed = Stopwatch.StartNew();
            BuildPlan result;
            try
            {
                var analysis = new ABGraphAnalysis(new ABGraphSnapshot(graph));
                var catalog = new ABPreviewCatalog(null, metrics); var token = CancellationToken.None;
                var report = Stopwatch.StartNew();
                progress?.Invoke("重新采集资源与依赖…");
                PumpBlocking(analysis.CaptureInputs(catalog, token), analysis, progress, report);
                metrics.inputMilliseconds = elapsed.Elapsed.TotalMilliseconds;
                analysis.EvaluateRules(token);
                var dependencyWatch = Stopwatch.StartNew();
                PumpBlocking(analysis.CaptureDependencies(catalog, token), analysis, progress, report);
                metrics.dependencyMilliseconds = dependencyWatch.Elapsed.TotalMilliseconds;
                progress?.Invoke("校验分包与统计文件…");
                analysis.Complete(Path.GetDirectoryName(Application.dataPath), 4, metrics, token);
                result = analysis.plan;
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { result = new BuildPlan(); result.errors.Add(ex.Message); }
            metrics.elapsedMilliseconds = elapsed.Elapsed.TotalMilliseconds; result.previewMetrics = metrics; return result;
        }
        static void PumpBlocking(IEnumerator<int> iterator, ABGraphAnalysis analysis, Action<string> progress, Stopwatch report)
        {
            using (iterator)
                while (iterator.MoveNext())
                    if (report.ElapsedMilliseconds >= 100) { progress?.Invoke(analysis.Status); report.Restart(); }
        }
    }
}
