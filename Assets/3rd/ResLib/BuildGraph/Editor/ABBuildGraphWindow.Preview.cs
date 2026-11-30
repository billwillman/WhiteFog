using System.Linq;
using UnityEditor;
using UnityEngine;

namespace ResourceBuildGraph
{
    public sealed partial class ABBuildGraphWindow
    {
        [SerializeField] int previewWorkers = 4;
        [SerializeField] int previewBudgetMs = 6;
        [SerializeField] bool reusePreviewCache = true;
        ABPreviewCache previewCache;
        ABPreviewJob previewJob;
        string previewMessage = "";
        int previewDirtyCount;
        double nextPreviewRepaint;

        void EnablePreview()
        {
            previewCache = new ABPreviewCache();
            EditorApplication.update += UpdatePreview;
            AssemblyReloadEvents.beforeAssemblyReload += DisablePreview;
            EditorApplication.quitting += DisablePreview;
            ABPreviewChanges.changed += OnPreviewAssetsChanged;
        }
        void DisablePreview()
        {
            EditorApplication.update -= UpdatePreview;
            AssemblyReloadEvents.beforeAssemblyReload -= DisablePreview;
            EditorApplication.quitting -= DisablePreview;
            ABPreviewChanges.changed -= OnPreviewAssetsChanged;
            previewJob?.Dispose(); previewJob = null;
            previewCache?.Clear(); previewCache = null;
        }
        void OnPreviewAssetsChanged()
        { previewJob?.Cancel(); previewCache?.Clear(); stale = true; Repaint(); }
        void StartPreview(bool forceFresh)
        {
            if (graph == null || previewJob != null) return;
            if (forceFresh) previewCache.Clear();
            previewJob = new ABPreviewJob(graph, reusePreviewCache ? previewCache : null, previewWorkers);
            previewDirtyCount = EditorUtility.GetDirtyCount(graph);
            stale = true; previewMessage = ""; Repaint();
        }
        void UpdatePreview()
        {
            if (previewJob == null) return;
            int dirty = graph == null ? -1 : EditorUtility.GetDirtyCount(graph);
            if (dirty != previewDirtyCount)
            {
                if (!previewJob.Matches(graph)) previewJob.Cancel();
                previewDirtyCount = dirty;
            }
            previewJob.Tick(previewBudgetMs);
            if (previewJob.Done)
            {
                bool current = previewJob.Matches(graph);
                previewMessage = current ? previewJob.Message : "配置或资产已变化，已丢弃过期任务，请重新预览。";
                if (!previewJob.Cancelled && current && previewJob.Result != null)
                {
                    plan = previewJob.Result; stale = false;
                    selectedBundle = plan.bundles.FirstOrDefault()?.name;
                    treeRoot = null; RefreshTree();
                }
                previewJob.Dispose(); previewJob = null; Repaint();
            }
            else if (EditorApplication.timeSinceStartup >= nextPreviewRepaint)
            { nextPreviewRepaint = EditorApplication.timeSinceStartup + .1; Repaint(); }
        }
        void DrawPreviewControls(Rect area)
        {
            // Fixed rects keep Layout/Repaint consistent, including narrow undocked windows.
            float x = area.x, y = area.y;
            bool narrow = area.width < 480;
            float buttonX = narrow ? x : x + 308, buttonY = narrow ? y + 24 : y;
            float statusY = narrow ? y + 48 : y + 24;
            using (new EditorGUI.DisabledScope(previewJob != null))
            {
                GUI.Label(new Rect(x, y, 54, 20), new GUIContent("IO 并行", "后台文件大小统计并行数（1–8）。Unity 资源查询仍在主线程分批执行。"));
                previewWorkers = Mathf.Clamp(EditorGUI.IntField(new Rect(x + 55, y, 32, 20), previewWorkers), 1, 8);
                GUI.Label(new Rect(x + 96, y, 80, 20), new GUIContent("主线程 ms", "每次编辑器更新的软时间预算（1–20ms）。单次 Unity 原生查询无法中途打断。"));
                previewBudgetMs = Mathf.Clamp(EditorGUI.IntField(new Rect(x + 176, y, 32, 20), previewBudgetMs), 1, 20);
                reusePreviewCache = GUI.Toggle(new Rect(x + 218, y, 82, 20), reusePreviewCache, new GUIContent("复用缓存", "只复用未变化的编辑器元数据；资产导入/删除/移动会整体失效。取消勾选后释放缓存。"));
                if (!reusePreviewCache && previewCache != null && previewCache.Count > 0) previewCache.Clear();
                using (new EditorGUI.DisabledScope(graph == null))
                    if (GUI.Button(new Rect(buttonX, buttonY, 82, 20), "全量重扫")) { StartPreview(true); GUIUtility.ExitGUI(); }
                if (GUI.Button(new Rect(buttonX + 90, buttonY, 78, 20), "清理缓存")) { previewCache?.Clear(); previewMessage = "已释放预览元数据缓存"; }
            }
            var status = new Rect(x, statusY, Mathf.Max(0, area.width - (previewJob != null ? 62 : 0)), 20);
            if (previewJob != null)
            {
                EditorGUI.ProgressBar(status, previewJob.Progress, previewJob.Message);
                if (GUI.Button(new Rect(area.xMax - 56, statusY, 56, 20), "取消")) previewJob.Cancel();
            }
            else
            {
                string message = string.IsNullOrEmpty(previewMessage) ? "预览：主线程分批采集 + 后台分析；构建 AB 始终全量校验。" : previewMessage;
                GUI.Label(status, new GUIContent(message, message + "\n元数据缓存估算：" + (previewCache?.EstimatedBytes ?? 0) / 1024 + " KiB / 16 MiB；不缓存 Unity 资产对象。"), EditorStyles.miniLabel);
            }
        }
    }
}
