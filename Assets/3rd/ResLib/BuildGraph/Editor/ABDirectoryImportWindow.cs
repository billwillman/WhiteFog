using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace ResourceBuildGraph
{
    internal sealed class ABDirectoryImportWindow : EditorWindow
    {
        [SerializeField] ABBuildGraph graph;
        [SerializeField] DefaultAsset parent;
        [SerializeField] PackMode mode = PackMode.Together;
        [SerializeField] int assetsPerBundle = 10;
        [SerializeField] bool recursive = true;
        [SerializeField] bool directDirectoryBundles = true;
        [SerializeField] bool scanSubdirectories;
        [SerializeField] string nameSuffix = "";
        [SerializeField] string targetNodeId = "";
        [SerializeField] string outputNodeId = "";
        [SerializeField] bool uniformFilter;
        [SerializeField] bool wrapInComment = true;
        [SerializeField] string filterExtensions = "";
        [SerializeField] string filterInclude = "*";
        [SerializeField] string filterExclude = "";
        readonly HashSet<string> selected = new HashSet<string>();
        List<ABDirectoryRuleImporter.Entry> rows;
        Vector2 scroll, listScroll;
        string message;
        Action<ABDirectoryRuleImporter.Result> completed;
        static readonly string[] Modes = { "单文件一个 AB", ABPackRulePresentation.DirectoryLabel, "每个一级子目录合为一个 AB", ABPackRulePresentation.CountLabel, ABPackRulePresentation.SubdirectoryLabel };
        static readonly string[] ImportRules = { "每目录一个 AB（仅直属资源）", "一级子目录分支（自定义规则）" };

        internal static void Open(ABBuildGraph graph, Action<ABDirectoryRuleImporter.Result> completed)
        {
            var window = GetWindow<ABDirectoryImportWindow>(true, "批量导入目录规则", true);
            window.minSize = new Vector2(600, 460);
            if (window.graph != graph) { window.targetNodeId = ""; window.outputNodeId = ""; }
            window.graph = graph; window.completed = completed;
            window.rows = null; window.selected.Clear(); window.message = null;
            string selection = AssetDatabase.GetAssetPath(Selection.activeObject);
            if (AssetDatabase.IsValidFolder(selection)) window.parent = AssetDatabase.LoadAssetAtPath<DefaultAsset>(selection);
            window.Show();
        }
        void OnGUI()
        {
            scroll = EditorGUILayout.BeginScrollView(scroll);
            EditorGUILayout.LabelField("父目录 → 批量生成目录规则", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox("默认每个目录只打包直属有效资源，子目录独立成包。递归扫描只增加目录，不把后代资源并入父包；父目录自身的文件不在本次导入范围。", MessageType.Info);
            using (new EditorGUI.DisabledScope(true)) EditorGUILayout.ObjectField("目标配置", graph, typeof(ABBuildGraph), false);
            EditorGUI.BeginChangeCheck();
            parent = (DefaultAsset)ABFieldHelp.ObjectField("父目录", parent, typeof(DefaultAsset), false, ABHelpTexts.DirImportParent);
            directDirectoryBundles = ABFieldHelp.Popup("导入规则", directDirectoryBundles ? 0 : 1, ImportRules, ABHelpTexts.DirImportRule) == 0;
            if (directDirectoryBundles)
                scanSubdirectories = ABFieldHelp.Toggle("递归扫描子目录", scanSubdirectories, "关闭：只扫描父目录的一级子目录。\n开启：递归扫描父目录下的所有层级子目录，每个含有直属有效资源的目录各自生成一条非递归分包分支（子目录资源绝不会混入父目录包），空目录自动跳过但继续扫描其下级。");
            else DrawTarget();
            bool sharedTarget = !directDirectoryBundles && !string.IsNullOrEmpty(targetNodeId);
            if (!sharedTarget && graph != null && graph.deliveryMode != ABDeliveryMode.FullLocal)
                DrawOutputStageSelector();
            bool validTarget = !sharedTarget || (graph != null && graph.nodes.Count(n => n != null && n.id == targetNodeId && ABDirectoryRuleImporter.CanTarget(n)) == 1);
            if (!directDirectoryBundles)
            {
                using (new EditorGUI.DisabledScope(sharedTarget))
                {
                    mode = (PackMode)ABFieldHelp.Popup("统一分包方式", (int)mode, Modes, ABHelpTexts.PackModeAll);
                    if (mode == PackMode.ByCount)
                        assetsPerBundle = ABFieldHelp.IntField("每包资源数", assetsPerBundle, ABHelpTexts.PackAssetsPerBundle);
                }
                if (!sharedTarget && mode == PackMode.ByCount)
                {
                    if (assetsPerBundle <= 0) EditorGUILayout.HelpBox("每包资源数必须大于 0。", MessageType.Error);
                    EditorGUILayout.HelpBox(ABPackRulePresentation.CountHint, MessageType.None);
                }
                recursive = ABFieldHelp.Toggle("收集子目录内全部层级资源", recursive, ABHelpTexts.SourceRecursive);
            }
            nameSuffix = ABFieldHelp.TextField("名称后缀", nameSuffix, "为批量导入生成的新节点标题与逻辑分组名追加统一后缀（例如填写 _VFX，则子目录 Fire 生成 Fire_VFX）。留空保持原目录名。");
            wrapInComment = ABFieldHelp.Toggle("自动生成备注分组框包裹", wrapInComment, "开启（默认）：批量导入后自动创建一个类似 UE 蓝图的 Comment 备注分组框，把本批生成的所有输入、过滤与分包节点框起来；之后只需拖动备注框标题栏即可整组平移。");
            uniformFilter = ABFieldHelp.Toggle("统一过滤（每个目录）", uniformFilter, "开启后，在每个导入的目录输入与分包之间自动插入一个相同筛选条件的【筛选 / 排除】节点（不会因为过滤把多个目录合并成同一个包）。");
            if (uniformFilter)
            {
                EditorGUI.indentLevel++;
                filterExtensions = ABFieldHelp.TextField("保留扩展名", filterExtensions, ABHelpTexts.FilterExtensions);
                filterInclude = ABFieldHelp.TextField("包含路径", filterInclude, ABHelpTexts.FilterInclude);
                filterExclude = ABFieldHelp.TextField("排除路径", filterExclude, ABHelpTexts.FilterExclude);
                EditorGUI.indentLevel--;
                EditorGUILayout.HelpBox("每个目录生成一份同条件过滤节点，再接各自分包或所选目标，不因过滤合并目录。排除示例：*.unity;*.scene;*/使用说明.txt;*/Samples/*。仅筛选显式输入，必要依赖仍会自动补齐；不会删除文件。", MessageType.None);
            }
            if (EditorGUI.EndChangeCheck()) { rows = null; selected.Clear(); message = null; }
            EditorGUILayout.HelpBox(directDirectoryBundles ? "每个有效目录生成独立的非递归输入 → 分包 → 唯一输出。同名目录按完整路径区分；无直属有效资源不建分支。已有规则不覆盖，公共依赖仍按原规则补齐。新增子目录需重新扫描导入；已导入目录内新增直属资源会自动纳入预览 / 构建。" : sharedTarget ? "新建的目录输入全部连接所选节点，不额外新建分包或输出。名称后缀只影响新输入标题；已有过滤条件、分包设置和下游连线保持不变。目标到输出的连线由现有规则决定。支持一次 Undo 撤销整批。" : "新节点名称为“子目录名 + 后缀”，分包节点另加“ · 分包”；非空后缀也用于集合包逻辑名称，留空保持目录自动命名。公用依赖仍独立分包；已覆盖的输入和同名冲突跳过，不覆盖手工设置。支持一次 Undo 撤销整批。", MessageType.None);
            if (!validTarget) EditorGUILayout.HelpBox("接入目标已删除或类型已改变，请重新选择过滤 / 打包节点。不会自动改接其他节点。", MessageType.Error);
            using (new EditorGUI.DisabledScope(graph == null || !validTarget))
                if (GUILayout.Button(directDirectoryBundles && scanSubdirectories ? "递归扫描子目录 / 预览导入清单" : "扫描一级子目录 / 预览导入清单", GUILayout.Height(26))) Preview();
            if (rows != null)
            {
                EditorGUILayout.LabelField("共 " + rows.Count + " 个子目录 · 可导入 " + rows.Count(r => r.available) + " · 已选择 " + selected.Count);
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button("全选可导入")) foreach (var row in rows.Where(r => r.available)) selected.Add(row.guid);
                    if (GUILayout.Button("全不选")) selected.Clear();
                }
                listScroll = EditorGUILayout.BeginScrollView(listScroll, GUILayout.Height(210));
                foreach (var row in rows)
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        using (new EditorGUI.DisabledScope(!row.available))
                        {
                            string label = directDirectoryBundles ? row.path.Substring(AssetDatabase.GetAssetPath(parent).Length + 1) + (nameSuffix ?? "").Trim() : row.name;
                            bool chosen = EditorGUILayout.ToggleLeft(new GUIContent(label, row.path), selected.Contains(row.guid), GUILayout.Width(230));
                            if (chosen) selected.Add(row.guid); else selected.Remove(row.guid);
                        }
                        EditorGUILayout.LabelField(row.status, EditorStyles.miniLabel);
                    }
                EditorGUILayout.EndScrollView();
                using (new EditorGUI.DisabledScope(selected.Count == 0 || graph == null || !validTarget))
                    if (GUILayout.Button("导入所选目录并自动连线", GUILayout.Height(30))) Import();
            }
            if (!string.IsNullOrEmpty(message)) EditorGUILayout.HelpBox(message, MessageType.Info);
            EditorGUILayout.EndScrollView();
        }
        void DrawTarget()
        {
            var targets = graph == null ? new List<BuildNode>() : graph.nodes.Where(ABDirectoryRuleImporter.CanTarget).ToList();
            var labels = new List<string> { "新建独立分包（原方式）" };
            var ids = new List<string> { "" };
            foreach (var node in targets)
            {
                // IDs disambiguate same-title nodes and survive reorder/rename.
                string id = node.id ?? "";
                labels.Add((node.kind == BuildNodeKind.Filter ? "过滤：" : "打包：") + node.title + " [" + id.Substring(0, Math.Min(8, id.Length)) + "]");
                ids.Add(id);
            }
            int current = ids.IndexOf(targetNodeId ?? "");
            if (current < 0) { current = ids.Count; ids.Add(targetNodeId); labels.Add("目标已失效，请重新选择"); }
            int next = ABFieldHelp.Popup("统一接入节点", current, labels.ToArray(), "默认选择【新建独立分包（原方式）】为每个子目录创建独立分包；若选择画布上已有的某个过滤或分包节点，则所有新导入目录的输入节点全部汇入该已有节点。");
            targetNodeId = ids[next];
        }
        void Preview()
        {
            try
            {
                rows = directDirectoryBundles
                    ? ABDirectoryRuleImporter.PreviewDirectDirectories(graph, AssetDatabase.GetAssetPath(parent), scanSubdirectories, nameSuffix, ImportFilter())
                    : ABDirectoryRuleImporter.Preview(graph, AssetDatabase.GetAssetPath(parent), mode, recursive, nameSuffix, targetNodeId);
                selected.Clear(); foreach (var row in rows.Where(r => r.available)) selected.Add(row.guid);
                message = rows.Count == 0 ? "该目录没有一级子目录。" : null;
            }
            catch (Exception ex) { rows = null; selected.Clear(); message = ex.Message; }
        }
        void DrawOutputStageSelector()
        {
            var outputs = graph.nodes.Where(n => n != null && n.kind == BuildNodeKind.Output).OrderBy(n => (int)n.outputTier).ToList();
            if (outputs.Count == 0) return;
            if (string.IsNullOrEmpty(outputNodeId) || !outputs.Any(o => o.id == outputNodeId))
            {
                var preferred = graph.FindOutputByTier(graph.deliveryMode == ABDeliveryMode.WeixinMiniGameThreeStage ? ABDeliveryTier.OnDemand : ABDeliveryTier.Secondary) ?? outputs[0];
                outputNodeId = preferred.id;
            }
            int current = outputs.FindIndex(o => o.id == outputNodeId);
            int next = ABFieldHelp.Popup("接入阶段输出", Mathf.Max(0, current), outputs.Select(o => o.title).ToArray(), ABHelpTexts.DirImportOutputStage);
            outputNodeId = outputs[next].id;
        }
        void Import()
        {
            try
            {
                var filter = ImportFilter();
                var result = directDirectoryBundles
                    ? ABDirectoryRuleImporter.ApplyDirectDirectories(graph, AssetDatabase.GetAssetPath(parent), scanSubdirectories, selected, nameSuffix, filter, outputNodeId, wrapInComment)
                    : ABDirectoryRuleImporter.Apply(graph, AssetDatabase.GetAssetPath(parent), mode, recursive, selected, nameSuffix, targetNodeId, filter, assetsPerBundle, outputNodeId, wrapInComment);
                completed?.Invoke(result);
                Preview(); message = "已导入 " + result.count + " 个目录规则，" + (directDirectoryBundles || string.IsNullOrEmpty(targetNodeId) ? "通过独立分包连接到目标输出" : "资源输入全部连接到所选节点") + "；跳过 " + result.skipped + " 项。配置尚未保存，请回主窗口预览 / 校验后保存。";
            }
            catch (Exception ex) { message = ex.Message; }
        }
        ABDirectoryRuleImporter.FilterSettings ImportFilter()
        { return uniformFilter ? new ABDirectoryRuleImporter.FilterSettings { extensions = filterExtensions, includePattern = filterInclude, excludePattern = filterExclude } : null; }
    }
}
