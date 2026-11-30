using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace ResourceBuildGraph
{
    internal sealed class ABPublishDependencyView
    {
        const int PageSize = 20;
        ABPublishDependencies model;
        ABPublishAsset[] filtered = Array.Empty<ABPublishAsset>();
        List<ABPublishRoute> routes = new List<ABPublishRoute>();
        string query = "", selected = "", exportError = "";
        string[] referrers = Array.Empty<string>();
        int filter, page, routePage, referrerPage, onlyAB, onlyPlayer, shared, conflicts;
        bool bundleRoutes;
        Vector2 chainScroll;

        internal void Bind(ABPublishDependencies next)
        {
            if (ReferenceEquals(model, next)) return;
            model = next; selected = ""; routes.Clear(); referrers = Array.Empty<string>(); query = ""; exportError = "";
            onlyAB = next?.assets.Count(a => a.usage == ABPublishUsage.BundleOnly) ?? 0;
            onlyPlayer = next?.assets.Count(a => a.usage == ABPublishUsage.PlayerOnly) ?? 0;
            shared = next?.assets.Count(a => a.usage == ABPublishUsage.BundleAndPlayer) ?? 0;
            conflicts = next?.assets.Count(a => a.Conflict) ?? 0;
            filter = conflicts > 0 ? 1 : 0; ApplyFilter();
        }
        void ApplyFilter()
        {
            page = 0;
            filtered = model == null ? Array.Empty<ABPublishAsset>() : model.assets.Where(a =>
                (filter == 0 || (filter == 1 && a.Conflict) || (filter == 2 && a.usage == ABPublishUsage.BundleOnly) ||
                 (filter == 3 && a.usage == ABPublishUsage.PlayerOnly) || (filter == 4 && a.usage == ABPublishUsage.BundleAndPlayer)) &&
                (a.path.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0 || a.bundle.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)).ToArray();
        }
        internal void Select(string path)
        {
            selected = path; routePage = referrerPage = 0; chainScroll = Vector2.zero;
            routes = model.Routes(path, bundleRoutes);
            referrers = model.DirectReferrers(path).OrderBy(p => p, StringComparer.Ordinal).ToArray();
        }
        static int Pager(int current, int count, int size)
        {
            int pages = Math.Max(1, (count + size - 1) / size); current = Mathf.Clamp(current, 0, pages - 1);
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(current == 0)) if (GUILayout.Button("上一页", GUILayout.Width(65))) current--;
                GUILayout.Label((current + 1) + " / " + pages + "（" + count + " 项）");
                using (new EditorGUI.DisabledScope(current >= pages - 1)) if (GUILayout.Button("下一页", GUILayout.Width(65))) current++;
            }
            return current;
        }

        internal void Draw(ABPublishDependencies next, IEnumerable<string> errors = null)
        {
            Bind(next); if (model == null) return;
            EditorGUILayout.Space(); EditorGUILayout.LabelField("发布资源分类 / 完整引用链", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("只进 AB：" + onlyAB + "    Player 必要：" + onlyPlayer + "    共用：" + shared + "    忽略冲突：" + conflicts, EditorStyles.wordWrappedLabel);
            EditorGUILayout.HelpBox("只进 AB = 素材不 COPY 到 Proj；AB 所需运行时代码仍要编入 Player。共用资源不能靠打 AB 消除硬引用，可能重复入包。只分析静态引用与显式输入，字符串动态加载需自行配置。", MessageType.None);
            int nextFilter = EditorGUILayout.Popup("分类", filter, new[] { "全部", "忽略冲突", "只进 AB", "Player 必要依赖", "AB + Player 共用" });
            string nextQuery = EditorGUILayout.TextField("路径 / AB 搜索", query);
            if (nextFilter != filter || nextQuery != query) { filter = nextFilter; query = nextQuery; ApplyFilter(); }
            page = Pager(page, filtered.Length, PageSize);
            foreach (var asset in filtered.Skip(page * PageSize).Take(PageSize))
                if (GUILayout.Button(new GUIContent((asset.Conflict ? "⚠ " : "") + "[" + asset.UsageLabel + "] " + asset.path, asset.path), EditorStyles.miniButton)) Select(asset.path);
            if (GUILayout.Button("导出全部分类与完整引用图（TSV）"))
            {
                string path = EditorUtility.SaveFilePanel("导出发布依赖报告", Path.GetFullPath("Logs"), "PublishDependencies", "tsv");
                if (!string.IsNullOrEmpty(path))
                    try { File.WriteAllLines(path, model.ReportLines().Concat(new[] { "\n全部校验错误" }).Concat(errors ?? Array.Empty<string>()), new UTF8Encoding(true)); exportError = ""; }
                    catch (Exception ex) { exportError = "导出失败：" + ex.Message; }
            }
            if (!string.IsNullOrEmpty(exportError)) EditorGUILayout.HelpBox(exportError, MessageType.Error);
            if (string.IsNullOrEmpty(selected)) return;
            EditorGUILayout.LabelField("选中资源", EditorStyles.boldLabel);
            EditorGUILayout.LabelField(selected, EditorStyles.wordWrappedLabel);
            var row = model.assets.FirstOrDefault(a => a.path == selected);
            if (row != null)
            {
                EditorGUILayout.LabelField(row.UsageLabel + (string.IsNullOrEmpty(row.bundle) ? "" : " · AB: " + row.bundle), EditorStyles.wordWrappedLabel);
                if (!string.IsNullOrEmpty(row.ignoredBy)) EditorGUILayout.HelpBox("命中忽略：" + row.ignoredBy + (row.Conflict ? "\n阻止发布：需明确保留此依赖，或先调整入口引用；工具不自动补回 / 断开。" : "\n只进 AB，无需复制素材，不因此阻止发布。"), row.Conflict ? MessageType.Error : MessageType.Info);
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("在 Project 定位")) { var obj = AssetDatabase.LoadMainAssetAtPath(selected); if (obj != null) EditorGUIUtility.PingObject(obj); }
                if (GUILayout.Button("复制当前类别全部入口链")) EditorGUIUtility.systemCopyBuffer = string.Join("\n\n", routes.Select(r => r.ToString()));
            }
            bool nextBundle = EditorGUILayout.Popup("链的来源", bundleRoutes ? 1 : 0, new[] { "Player：场景 / 输入 / 设置", "AB 打包入口" }) == 1;
            if (nextBundle != bundleRoutes) { bundleRoutes = nextBundle; Select(selected); }
            EditorGUILayout.LabelField("每个来源入口展示一条最短完整链，中间引用不省略；其他分支见直接引用者 / 导出引用图。", EditorStyles.wordWrappedMiniLabel);
            routePage = Pager(routePage, routes.Count, 1);
            if (routes.Count > 0)
            {
                var route = routes[routePage];
                chainScroll = EditorGUILayout.BeginScrollView(chainScroll, GUILayout.Height(180));
                EditorGUILayout.LabelField(route.label, EditorStyles.boldLabel);
                foreach (string path in route.paths) EditorGUILayout.LabelField("→ " + path, EditorStyles.wordWrappedLabel);
                EditorGUILayout.EndScrollView();
            }
            else EditorGUILayout.LabelField("没有该类别的静态入口引用链。", EditorStyles.wordWrappedLabel);
            EditorGUILayout.LabelField("直接引用者（点击继续向上追踪）", EditorStyles.boldLabel);
            referrerPage = Pager(referrerPage, referrers.Length, PageSize);
            foreach (string parent in referrers.Skip(referrerPage * PageSize).Take(PageSize).ToArray())
                if (GUILayout.Button(parent, EditorStyles.miniButton)) { Select(parent); break; }
        }
    }
}
