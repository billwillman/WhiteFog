using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace ResourceBuildGraph
{
    // All scans are explicit button actions; OnGUI only draws cached results.
    public sealed partial class ABPublishPanel
    {
        ProjectCopyPlan preview;
        ABBuildGraph owner;
        readonly Dictionary<string, string[]> folders = new Dictionary<string, string[]>();
        readonly HashSet<string> expanded = new HashSet<string> { "Assets" };
        Vector2 scroll, folderScroll;
        float rawSectionY;
        bool jumpToRaw;
        string ordinaryInputError = "";
        string search = "", message = "", buildMessage = "";
        string lastProject = SessionState.GetString("ABGraph.LastPublishProject", "");
        int processId = SessionState.GetInt("ABGraph.PublishPID", 0);
        double nextStatus;
        ABPlayerBuildProgress progress;
        bool showFiles, showErrors;
        readonly ABPublishDependencyView dependencyView = new ABPublishDependencyView();
        UnityEditor.PackageManager.PackageInfo[] packages;
        public void Invalidate() { CancelPending(); folders.Clear(); preview = null; message = ""; dependencyView.Bind(null); }
        internal void SetPreview(ProjectCopyPlan value)
        {
            preview = value; dependencyView.Bind(value.dependencies);
            message = value.Valid ? "本次预检通过。生成 Proj 后仍需实际编译 / 出包验证。" : "本次预检未通过，共 " + value.errors.Count + " 项。完整分类与引用链见下方。";
        }

        public void Draw(Rect rect, ABBuildGraph graph, Action<string> changed)
        {
            if (disposed) return;
            if (owner != graph) { owner = graph; ordinaryInputError = ""; Invalidate(); }
            bool wasBusy = IsBusy;
            using (new GUILayout.AreaScope(rect))
            {
                EditorGUILayout.LabelField("发布工程 → " + graph.target + " Player", EditorStyles.boldLabel);
                RefreshStatus();
                DrawBuildProgress(); // Keep build state visible while settings scroll.
                if (jumpToRaw && Event.current.type == EventType.Layout) { scroll.y = rawSectionY; jumpToRaw = false; }
                using (var viewport = new EditorGUILayout.ScrollViewScope(scroll))
                using (new EditorGUI.DisabledScope(IsBusy))
                {
                    scroll = viewport.scrollPosition;
                    DrawContents(graph, changed);
                }
            }
            // Finish all groups before ending the click event; the operation is
            // still queued, never executed on this GUI/layout stack.
            if (!wasBusy && IsBusy) GUIUtility.ExitGUI();
        }

        void DrawContents(ABBuildGraph graph, Action<string> changed)
        {
            EditorGUILayout.HelpBox("普通资产按输入 / 依赖复制到 Proj；StreamingAssets 原始文件独立管理；平台 AB 由构建生成。复制进 Proj 不等于进入最终 Player（例如构建所需 Editor 代码）。预检不代替实际出包验证。", MessageType.Info);
            Undo.RecordObject(graph, "编辑发布配置"); EditorGUI.BeginChangeCheck();
            graph.outputRoot = EditorGUILayout.TextField("输出根目录", graph.outputRoot);
            VersionFields(graph);
            PerformanceFields(graph);
            graph.playerName = EditorGUILayout.TextField("Player 程序名", graph.playerName);
            graph.developmentPlayer = EditorGUILayout.Toggle("Development Build", graph.developmentPlayer);
            EditorGUILayout.LabelField("入口场景（顺序即 BuildPlayer 顺序）", EditorStyles.boldLabel);
            GuidList(graph.playerSceneGuids, true);
            if (GUILayout.Button("使用当前 Build Settings 已启用场景", GUILayout.Width(280)))
            { graph.playerSceneGuids = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => AssetDatabase.AssetPathToGUID(s.path)).Where(g => !string.IsNullOrEmpty(g)).Distinct().ToList(); GUI.changed = true; }
            EditorGUILayout.Space(); EditorGUILayout.LabelField("普通资产复制 · 输入与排除", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("额外输入：动态 Unity 资产 / 代码与插件", EditorStyles.wordWrappedLabel);
            GuidList(graph.playerCopyGuids, false);
            if (!string.IsNullOrEmpty(ordinaryInputError)) EditorGUILayout.HelpBox(ordinaryInputError, MessageType.Warning);
            EditorGUILayout.HelpBox(ABPublishPaths.ResourcesHint, MessageType.Info);
            EditorGUILayout.HelpBox("场景 / AB 引用的运行时代码按 Player 程序集及编译依赖自动收集，附带源码遵守忽略规则；预检不是编译成功。跨程序集反射、字符串加载和原生插件仍需显式配置。制作资产默认从 AB 输入过滤，正式资源实际引用 Editor-only 资产则报错并显示来源。", MessageType.None);
            EditorGUILayout.LabelField("普通复制 · 目录排除", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(ABPublishPaths.OrdinaryHint, MessageType.None);
            using (var viewport = new EditorGUILayout.ScrollViewScope(folderScroll, GUILayout.Height(230)))
            { folderScroll = viewport.scrollPosition; FolderRow(graph, "Assets", 0); }
            for (int i = 0; i < graph.excludedCopyPaths.Count; i++)
            {
                if (ABPublishPaths.IsStreaming(graph.excludedCopyPaths[i])) continue; // Legacy entries are explained in the independent section.
                using (new EditorGUILayout.HorizontalScope())
                { EditorGUILayout.LabelField(graph.excludedCopyPaths[i], EditorStyles.wordWrappedMiniLabel); if (GUILayout.Button("取消普通排除", GUILayout.Width(100))) { graph.excludedCopyPaths.RemoveAt(i--); GUI.changed = true; } }
            }
            EditorGUILayout.LabelField("普通复制 · 单文件例外", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox("仅复制列出的文件及必要 meta，不放开同目录其他文件。依赖仍逐项校验，缺失或目录条目会阻止发布。", MessageType.None);
            if (graph.allowedCopyFiles == null) graph.allowedCopyFiles = new List<string>();
            for (int i = 0; i < graph.allowedCopyFiles.Count; i++)
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.LabelField(graph.allowedCopyFiles[i], EditorStyles.wordWrappedMiniLabel);
                    if (GUILayout.Button("移除例外", GUILayout.Width(80))) { graph.allowedCopyFiles.RemoveAt(i--); GUI.changed = true; }
                }
            if (graph.allowedCopyFiles.Any(ABPublishPaths.IsStreaming)) EditorGUILayout.HelpBox("旧单文件例外含 StreamingAssets 文件：预检会拒绝发布。请先添加对应原始文件规则，再移除这里的旧条目；工具不会自动放宽复制范围。", MessageType.Error);
            var allowed = EditorGUILayout.ObjectField("添加允许复制的文件", null, typeof(UnityEngine.Object), false);
            if (allowed != null)
            {
                string path = AssetDatabase.GetAssetPath(allowed);
                if (AcceptOrdinaryInput(path))
                {
                    if (path.StartsWith("Assets/", StringComparison.Ordinal) && !AssetDatabase.IsValidFolder(path))
                    { if (!graph.allowedCopyFiles.Contains(path)) { graph.allowedCopyFiles.Add(path); GUI.changed = true; } }
                    else QueueAction(graph, () => EditorUtility.DisplayDialog("只能选择文件", "单文件例外只支持 Assets 中的具体文件，不接受目录。", "确定"));
                }
            }
            var rawAnchor = GUILayoutUtility.GetRect(0, 1);
            if (Event.current.type == EventType.Repaint) rawSectionY = rawAnchor.y;
            if (!string.IsNullOrEmpty(ordinaryInputError)) EditorGUILayout.HelpBox(ordinaryInputError, MessageType.Warning);
            DrawRawCopyRules(graph, buttonDrawn);
            try { DrawAudioDirectCopyRules(graph, buttonDrawn); }
            catch (ExitGUIException)
            {
                // A native folder picker ends this GUI event before the normal change check below.
                if (EditorGUI.EndChangeCheck()) { changed("编辑发布配置"); Invalidate(); }
                throw;
            }
            DrawSpecialDirectoryNotes();
            if (GUILayout.Button("显示 / 刷新 Package 排除列表", GUILayout.Width(270))) QueueAction(graph, () => packages = UnityEditor.PackageManager.PackageInfo.GetAllRegisteredPackages());
            if (packages != null)
            {
                EditorGUILayout.HelpBox("下方勾选 = 排除该包。会同时从 Proj 的 manifest 移除，不复制其本地内容；若被保留包或入口资产依赖，预检会拒绝。主工程 manifest 不变。", MessageType.None);
                foreach (var package in packages.Where(p => p.isDirectDependency || p.source == UnityEditor.PackageManager.PackageSource.Embedded).OrderBy(p => p.name))
                {
                    bool omitted = graph.excludedPackageNames.Contains(package.name);
                    bool next = EditorGUILayout.ToggleLeft("排除包 " + package.name + " [" + package.source + "]", omitted);
                    if (next != omitted) { if (next) graph.excludedPackageNames.Add(package.name); else graph.excludedPackageNames.Remove(package.name); }
                }
            }
            if (EditorGUI.EndChangeCheck()) { changed("编辑发布配置"); Invalidate(); GUIUtility.ExitGUI(); }
            using (new EditorGUILayout.HorizontalScope())
            {
                if (OperationButton("预检复制清单 / 大小", "preview")) QueueAction(graph, () =>
                { var result = ABProjectPublisher.Preview(graph); if (!disposed && owner == graph) SetPreview(result); }, true);
                using (new EditorGUI.DisabledScope(EditorApplication.isCompiling || EditorApplication.isPlayingOrWillChangePlaymode || Running()))
                {
                    if (OperationButton("构建 AB + 生成 Proj", "publish")) QueueAction(graph, () => Publish(graph, false), true);
                    if (OperationButton("构建 AB + Proj + Player 出包", "publish-player")) QueueAction(graph, () => Publish(graph, true), true);
                }
            }
            using (new EditorGUI.DisabledScope(EditorApplication.isCompiling || EditorApplication.isPlayingOrWillChangePlaymode || Running()))
                if (OperationButton("归档旧输出并重新发布", "archive")) QueueAction(graph, () => Publish(graph, false), true);
            EditorGUILayout.HelpBox("旧 Proj / 同版本 AB / Player 输出经确认后保留到输出目录的 .archives；其他版本不动。复制先写临时目录，完整后才生成正式 Proj。构建或复制失败会自动归档本次输出，修正问题后可以重试。", MessageType.None);
            EditorGUILayout.HelpBox(
                graph.deliveryMode == ABDeliveryMode.WeixinMiniGameThreeStage
                    ? "微信小游戏三段式输出布局：CDN 部署只需要顶层 version.txt + ab/ 目录（全部内容 MD5 命名的 AB、AssetBundles.xml 与 <清单内容MD5>.txt 资源总表均统一存放在 ab/ 下，不生成 <版本>/ 子目录）；Proj/Assets/StreamingAssets 本地 AB 置空；.manifest_<版本> 与 Library/ABBuild 仅本地构建留存，无需上传 CDN。"
                    : "沿用旧发布布局：.manifest_<版本> 只存 .manifest 清单；版本目录存内容 MD5 命名的 CDN AB；Proj/Assets/StreamingAssets 存文件名 MD5 命名的本地 AB。中间产物和报告放 Library/ABBuild，不放 .manifest 目录。",
                MessageType.None);
            if (preview != null)
            {
                EditorGUILayout.LabelField("源输入复制合计", preview.files.Count + " 文件 / " + (preview.Bytes / 1048576d).ToString("F2") + " MiB（另加生成 AB / 清单 / 出包入口）");
                EditorGUILayout.LabelField("Player 代码（含编译配置 / meta）", preview.automaticCodeFiles + " 文件 / " + (preview.automaticCodeBytes / 1048576d).ToString("F2") + " MiB");
                EditorGUILayout.LabelField("Proj Editor 编译补充（不含美术）", preview.editorCodeFiles + " 文件 / " + (preview.editorCodeBytes / 1048576d).ToString("F2") + " MiB");
                EditorGUILayout.LabelField("Shader include（含 meta）", preview.shaderIncludeFiles + " 文件 / " + (preview.shaderIncludeBytes / 1048576d).ToString("F3") + " MiB");
                EditorGUILayout.LabelField("原始文件（不进 AB，不含 meta）", preview.rawFileCount + " 文件 / " + (preview.rawFileBytes / 1048576d).ToString("F3") + " MiB");
                if (preview.excludedAssemblySources.Count > 0) EditorGUILayout.HelpBox("按忽略规则排除附带源码 " + preview.excludedAssemblySources.Count + " 个；需新 Proj 编译验证类型依赖，预检通过不代表已可出包。", MessageType.Warning);
                if (preview.errors.Count > 0) EditorGUILayout.HelpBox("预检有 " + preview.errors.Count + " 项错误。忽略冲突请在下方分类列表查看完整链；不自动修改忽略规则。", MessageType.Error);
                showErrors = EditorGUILayout.Foldout(showErrors, "校验错误明细（" + preview.errors.Count + "）", true);
                if (showErrors)
                {
                    foreach (var error in preview.errors.Take(20)) EditorGUILayout.HelpBox(error, MessageType.Error);
                    if (preview.errors.Count > 20) EditorGUILayout.LabelField("此处显示前 20 项；全部错误可随分类报告导出。", EditorStyles.wordWrappedMiniLabel);
                }
                foreach (var note in preview.notes) EditorGUILayout.HelpBox(note, MessageType.None);
                dependencyView.Draw(preview.dependencies, preview.errors);
                showFiles = EditorGUILayout.Foldout(showFiles, "复制文件明细", true);
                if (showFiles)
                {
                    search = EditorGUILayout.TextField("筛选", search);
                    int count = 0;
                    foreach (var file in preview.files.Where(f => f.relative.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0))
                    { if (count++ >= 200) { EditorGUILayout.LabelField("仅显示前 200 项；发布后完整清单见本次构建报告 CopyPlan.tsv。"); break; } EditorGUILayout.LabelField(file.relative, (file.bytes / 1048576d).ToString("F3") + " MiB · " + file.reason); }
                }
            }
            else dependencyView.Bind(null);
            if (!string.IsNullOrEmpty(message)) EditorGUILayout.HelpBox(message, preview != null && !preview.Valid ? MessageType.Error : MessageType.Info);
            if (!string.IsNullOrEmpty(lastProject))
            {
                EditorGUILayout.SelectableLabel(lastProject, GUILayout.Height(20));
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button("打开本次 outPath")) QueueAction(graph, () => EditorUtility.RevealInFinder(Directory.GetParent(lastProject).FullName));
                    if (GUILayout.Button("打开出包日志") && File.Exists(Path.Combine(Directory.GetParent(lastProject).FullName, "PlayerBuild.log"))) QueueAction(graph, () => EditorUtility.OpenWithDefaultApp(Path.Combine(Directory.GetParent(lastProject).FullName, "PlayerBuild.log")));
                    using (new EditorGUI.DisabledScope(Running()))
                        if (OperationButton("用已生成 Proj 出 Player 包", "launch")) QueueAction(graph, () => RememberProcess(ABProjectPublisher.Launch(lastProject)));
                }
                if (GUILayout.Button("打开本次构建报告（Library）")) QueueAction(graph, () =>
                {
                    string pointer = Path.Combine(lastProject, "ABBuildReports.txt");
                    if (!File.Exists(pointer)) throw new InvalidOperationException("该 Proj 未记录构建报告路径（可能来自旧版工具）。");
                    string reports = File.ReadAllText(pointer).Trim();
                    if (!Directory.Exists(reports)) throw new InvalidOperationException("构建缓存已清理或不可访问：" + reports);
                    EditorUtility.RevealInFinder(reports);
                });
            }
        }

        bool AcceptOrdinaryInput(string path)
        {
            ordinaryInputError = ABPublishPaths.OrdinaryInputError(path);
            if (ordinaryInputError.Length == 0) return true;
            jumpToRaw = true;
            return false;
        }

        void GuidList(List<string> guids, bool scenes)
        {
            for (int i = 0; i < guids.Count; i++)
                using (new EditorGUILayout.HorizontalScope())
                {
                    string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                    if (!scenes && ABPublishPaths.IsStreaming(path))
                    {
                        EditorGUILayout.LabelField(new GUIContent(path + " · 旧普通输入，需改用独立规则", ABPublishPaths.OrdinaryInputError(path)), EditorStyles.wordWrappedMiniLabel);
                        if (GUILayout.Button("移除", GUILayout.Width(45))) { guids.RemoveAt(i--); GUI.changed = true; }
                        continue; // Do not load a potentially huge binary TextAsset just to draw a legacy row.
                    }
                    var obj = AssetDatabase.LoadMainAssetAtPath(path);
                    var next = EditorGUILayout.ObjectField(obj, scenes ? typeof(SceneAsset) : typeof(UnityEngine.Object), false);
                    if (next != obj && next != null && (scenes || AcceptOrdinaryInput(AssetDatabase.GetAssetPath(next)))) guids[i] = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(next));
                    if (GUILayout.Button("×", GUILayout.Width(25))) { guids.RemoveAt(i--); GUI.changed = true; }
                }
            var added = EditorGUILayout.ObjectField(scenes ? "添加场景" : "添加目录 / 文件", null, scenes ? typeof(SceneAsset) : typeof(UnityEngine.Object), false);
            if (added != null && (scenes || AcceptOrdinaryInput(AssetDatabase.GetAssetPath(added)))) { string guid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(added)); if (!guids.Contains(guid)) { guids.Add(guid); GUI.changed = true; } }
        }

        void FolderRow(ABBuildGraph graph, string path, int depth)
        {
            bool streaming = ABPublishPaths.IsStreaming(path);
            bool inherited = graph.excludedCopyPaths.Any(p => path.StartsWith(p.TrimEnd('/') + "/", StringComparison.OrdinalIgnoreCase));
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Space(depth * 16);
                bool was = expanded.Contains(path);
                bool open = EditorGUILayout.Foldout(was, new GUIContent(Path.GetFileName(path), ABPublishPaths.FolderHint(path)), true);
                if (open != was) { if (open) expanded.Add(path); else expanded.Remove(path); }
                if (streaming)
                {
                    if (ABPublishPaths.IsPlatformBundle(path)) GUILayout.Label("构建生成", EditorStyles.miniLabel, GUILayout.Width(65));
                    else
                    {
                        if (GUILayout.Button("独立配置", GUILayout.Width(72))) jumpToRaw = true;
                        if (Event.current.type == EventType.Repaint) buttonDrawn?.Invoke("raw-settings:" + path, GUIUtility.GUIToScreenRect(GUILayoutUtility.GetLastRect()));
                    }
                }
                else using (new EditorGUI.DisabledScope(inherited))
                {
                    bool direct = graph.excludedCopyPaths.Contains(path);
                    bool excluded = GUILayout.Toggle(inherited || direct, new GUIContent(inherited ? "继承父级排除" : "排除普通复制", ABPublishPaths.OrdinaryHint), GUILayout.Width(110));
                    if (Event.current.type == EventType.Repaint) buttonDrawn?.Invoke("ordinary-exclude:" + path, GUIUtility.GUIToScreenRect(GUILayoutUtility.GetLastRect()));
                    if (!inherited && excluded != direct) { if (excluded) graph.excludedCopyPaths.Add(path); else graph.excludedCopyPaths.Remove(path); GUI.changed = true; }
                }
            }
            string hint = ABPublishPaths.FolderHint(path);
            if (hint.Length > 0)
                using (new EditorGUILayout.HorizontalScope())
                { GUILayout.Space(Mathf.Min(depth * 16 + 16, 96)); EditorGUILayout.LabelField(hint, EditorStyles.wordWrappedMiniLabel); }
            if (!expanded.Contains(path)) return;
            if (!folders.TryGetValue(path, out var children)) folders[path] = children = AssetDatabase.GetSubFolders(path);
            foreach (var child in children) FolderRow(graph, child, depth + 1);
        }

        internal static void DrawSpecialDirectoryNotes()
        {
            EditorGUILayout.Space(); EditorGUILayout.LabelField("其他特殊目录 · 用途说明", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox("Editor：构建所需代码可进入 Proj，但不进入 Player；脚本以实际程序集设置判断，不仅看目录名。\nEditor Default Resources / Gizmos：编辑器资源与可视化图标，不是运行时加载入口。\nPlugins：保留插件导入与平台设置，不是原始文件复制目录。", MessageType.None);
            EditorGUILayout.HelpBox("Packages：由包依赖配置管理，见下方包排除列表；被依赖的包不能直接排除。\nProjectSettings：由发布流程复制 / 生成工程配置。\nLibrary / Temp / Logs / UserSettings（工程根目录）：缓存或本地数据，不参与发布。Assets 下同名的普通业务目录不因此自动排除。", MessageType.None);
        }

        void Execute(Action action, bool invalidatePreview)
        {
            if (invalidatePreview) Invalidate();
            try { action(); }
            catch (ExitGUIException) { throw; } // Unity GUI control flow, never a publish failure.
            catch (OperationCanceledException ex) { message = "已取消。源工程未被覆盖。\n" + ex.Message; }
            catch (ABPublishValidationException ex) { SetPreview(ex.plan); UnityEngine.Debug.LogException(ex); }
            catch (Exception ex) { message = ex.Message; UnityEngine.Debug.LogException(ex); }
            finally { EditorUtility.ClearProgressBar(); }
        }
        void Publish(ABBuildGraph graph, bool launch)
        {
            var archive = ABPublishRecovery.Inspect(graph);
            string prompt = archive.HasOutput ? archive.Description + "\n\n归档旧输出后重新构建 AB 和 Proj？" : "版本 AB → <输出根>/<版本>；独立工程 → <输出根>/Proj。";
            prompt += launch ? "\n随后后台构建 " + graph.target + " Player。" : "\n此操作只生成 Proj，不启动 Player 出包。";
            if (!EditorUtility.DisplayDialog(archive.HasOutput ? "确认归档旧输出并重新发布" : "发布到新工程", prompt, archive.HasOutput ? "保留并归档，重新发布" : "继续", "取消")) return;
            lastProject = ABProjectPublisher.BuildAndStage(graph, false, archive.HasOutput ? archive : null);
            SessionState.SetString("ABGraph.LastPublishProject", lastProject);
            processId = 0; SessionState.SetInt("ABGraph.PublishPID", 0); nextStatus = 0;
            message = "Proj 工程已生成。";
            if (!launch) message += " 可使用此 Proj 继续构建 Player。";
            if (launch) RememberProcess(ABProjectPublisher.Launch(lastProject));
        }
        void RememberProcess(Process process) { processId = process.Id; SessionState.SetInt("ABGraph.PublishPID", processId); process.Dispose(); nextStatus = 0; RefreshStatus(); }
        bool Running()
        {
            if (progress != null) return progress.ProcessAlive;
            if (processId == 0) return false;
            try { using (var p = Process.GetProcessById(processId)) return !p.HasExited; } catch (ArgumentException) { return false; }
        }
        void RefreshStatus()
        {
            if (string.IsNullOrEmpty(lastProject) || EditorApplication.timeSinceStartup < nextStatus) return;
            nextStatus = EditorApplication.timeSinceStartup + 1;
            if (progress == null) progress = new ABPlayerBuildProgress();
            progress.Refresh(lastProject, DateTime.UtcNow);
            processId = progress.ProcessId;
            buildMessage = progress.Title + "\n" + progress.Detail;
        }

        void DrawBuildProgress()
        {
            if (string.IsNullOrEmpty(lastProject) || progress == null) return;
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField(progress.Title, EditorStyles.boldLabel);
                EditorGUILayout.LabelField("启动 → 资源导入 → 脚本编译 → 构建 Player → 完成", EditorStyles.wordWrappedMiniLabel);
                Rect bar = GUILayoutUtility.GetRect(0, 23, GUILayout.ExpandWidth(true));
                for (int i = 0; i < ABPlayerBuildProgress.Steps.Length; i++)
                {
                    var segment = new Rect(bar.x + i * bar.width / 5f, bar.y, bar.width / 5f - 2, bar.height);
                    Color color = new Color(.22f, .22f, .22f);
                    if (progress.Succeeded) color = new Color(.18f, .44f, .25f);
                    else if (i == progress.Step && progress.Failed) color = new Color(.57f, .22f, .20f);
                    else if (i == progress.Step && progress.Active) color = new Color(.16f, .42f, .65f);
                    EditorGUI.DrawRect(segment, color);
                    GUI.Label(segment, ABPlayerBuildProgress.Steps[i] + (i == progress.Step && progress.Active ? " ···" : ""), EditorStyles.centeredGreyMiniLabel);
                }
                var elapsed = TimeSpan.FromSeconds(progress.ElapsedSeconds);
                EditorGUILayout.LabelField("阶段指示，非耗时百分比 · 已用时 " + ((int)elapsed.TotalHours).ToString("00") + ":" + elapsed.Minutes.ToString("00") + ":" + elapsed.Seconds.ToString("00"), EditorStyles.miniLabel);
                if (progress.Active && progress.QuietSeconds >= 30)
                    EditorGUILayout.LabelField("最近 " + (int)progress.QuietSeconds + " 秒无新日志；不据此判定卡死。", EditorStyles.wordWrappedMiniLabel);
                if (!string.IsNullOrEmpty(progress.Detail))
                    EditorGUILayout.HelpBox(progress.Detail, progress.Failed ? MessageType.Error : MessageType.None);
                EditorGUILayout.LabelField("本次工程：" + lastProject, EditorStyles.wordWrappedMiniLabel);
            }
        }

        public static void PerformanceFields(ABBuildGraph graph)
        {
            graph.incrementalBundles = ABFieldHelp.Toggle("复用 AB 增量缓存", graph.incrementalBundles, ABHelpTexts.IncrementalBundles);
            graph.fileIoConcurrency = ABFieldHelp.IntSlider("文件 IO 并发", ABFileWork.Workers(graph.fileIoConcurrency), 1, 8, ABHelpTexts.FileIoConcurrency);
        }

        public static void VersionFields(ABBuildGraph graph)
        {
            graph.useProjectVersion = ABFieldHelp.Toggle("读取 buildVersion.cfg", graph.useProjectVersion, ABHelpTexts.UseProjectVersion);
            if (!graph.useProjectVersion) graph.releaseVersion = ABFieldHelp.TextField("资源版本", graph.releaseVersion, ABHelpTexts.ReleaseVersion);
            try
            {
                var layout = ABOutputLayout.Resolve(graph);
                EditorGUILayout.LabelField("当前 / 上一版本", layout.version + " / " + layout.lastVersion);
                EditorGUILayout.LabelField("版本 AB 目录", graph.outputRoot.TrimEnd('/', '\\') + "/" + layout.version, EditorStyles.wordWrappedMiniLabel);
            }
            catch (ExitGUIException) { throw; }
            catch (Exception ex) { EditorGUILayout.HelpBox(ex.Message, MessageType.Error); }
            EditorGUILayout.HelpBox("旧规则：根目录 buildVersion.cfg = 当前版本;上一版本，缺省 1.000。版本目录不额外套 ResourceManagerAB 或平台时间戳。", MessageType.None);
        }
    }
}
