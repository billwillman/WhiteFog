using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace ResourceBuildGraph
{
    public sealed partial class ABPublishPanel
    {
        internal static void DrawAudioDirectCopyRules(ABBuildGraph graph, System.Action<string, Rect> drawn = null)
        {
            if (graph == null) return;
            if (graph.audioDirectCopyRules == null) graph.audioDirectCopyRules = new List<ABAudioDirectCopyRule>();
            var rules = graph.audioDirectCopyRules;
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("音频目录直拷 · Content-MD5 CDN 分发（不打 AB）", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox("命中目录内的音频不打入 AssetBundle、不拷入 Proj/Assets/Resources（避免打入 webgl.data），直接以 <contentMD5><扩展名> 输出至 CDN 并写入清单 raw:<logicalAddress>。严禁被场景/Prefab 直接序列化硬引用。", MessageType.None);
            EditorGUILayout.LabelField("已启用 " + rules.Count(r => r != null && r.enabled) + " 条，当前目标 " + graph.target +
                " 生效 " + rules.Count(graph.AppliesToCurrentTarget) + " 条。", EditorStyles.wordWrappedLabel);

            ABAudioDirectCopyRule browseRule = null;
            Undo.RecordObject(graph, "编辑音频直拷规则");
            EditorGUI.BeginChangeCheck();
            for (int i = 0; i < rules.Count; i++)
            {
                var rule = rules[i];
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        if (rule == null) EditorGUILayout.LabelField("无效音频直拷规则，请移除");
                        else
                        {
                            string status = graph.AppliesToCurrentTarget(rule) ? " · [当前目标生效]" : (!rule.enabled ? " · [已停用]" : " · [当前目标保持打 AB]");
                            rule.enabled = EditorGUILayout.ToggleLeft("启用音频直拷规则 " + (i + 1) + status, rule.enabled);
                        }
                        if (GUILayout.Button("移除", GUILayout.Width(55))) { rules.RemoveAt(i--); GUI.changed = true; continue; }
                    }
                    if (rule == null) continue;
                    using (new EditorGUI.DisabledScope(!rule.enabled))
                    {
                        using (new EditorGUILayout.HorizontalScope())
                        {
                            rule.sourceDirectory = EditorGUILayout.TextField(new GUIContent("音频源目录", "Assets/ 下的音频目录（如 Assets/Resources/Audio/BGM），不能为 Assets/StreamingAssets。"), rule.sourceDirectory);
                            if (GUILayout.Button("浏览...", GUILayout.Width(58))) browseRule = rule;
                        }
                        var chosenFolder = EditorGUILayout.ObjectField("从 Project 选择目录", null, typeof(DefaultAsset), false);
                        if (chosenFolder != null)
                        {
                            string picked = AssetDatabase.GetAssetPath(chosenFolder);
                            if (AssetDatabase.IsValidFolder(picked) && picked.StartsWith("Assets/", System.StringComparison.Ordinal) && !ABPublishPaths.IsStreaming(picked))
                            { rule.sourceDirectory = picked; GUI.changed = true; }
                        }
                        rule.onlyMiniGameAndWebGL = EditorGUILayout.Toggle(new GUIContent("仅小游戏 / WebGL 生效", "勾选后仅在 WebGL 与 WeixinMiniGame 平台直拷音频；Android / iOS / Windows 自动保持打入 AssetBundle。"), rule.onlyMiniGameAndWebGL);
                        rule.recursive = EditorGUILayout.Toggle("递归子目录", rule.recursive);
                        rule.includePattern = EditorGUILayout.TextField(new GUIContent("包含音频格式", "通配符，分号分隔，默认 *.ogg;*.wav;*.m4a;*.mp3;*.aac;*.flac;*.opus"), rule.includePattern);
                        rule.excludePattern = EditorGUILayout.TextField(new GUIContent("排除路径", "相对源目录的排除通配符，分号分隔，如 Backup/*;*.tmp"), rule.excludePattern);
                        rule.deliveryTier = (ABDeliveryTier)EditorGUILayout.EnumPopup(new GUIContent("分发阶段", "FirstPackage=1:base，Secondary=2:<分组>，OnDemand=3:ondemand"), rule.deliveryTier);
                        using (new EditorGUI.DisabledScope(rule.deliveryTier != ABDeliveryTier.Secondary))
                            rule.downloadGroup = EditorGUILayout.TextField(new GUIContent("下载章节分组", "仅二次下载 (Secondary) 时生效，默认 base；允许字母、数字、下划线和短横线。"), rule.downloadGroup);
                    }
                }
            }
            if (GUILayout.Button("添加音频目录直拷规则")) { rules.Add(new ABAudioDirectCopyRule()); GUI.changed = true; }
            if (Event.current.type == EventType.Repaint) drawn?.Invoke("add-audio-direct-copy", GUIUtility.GUIToScreenRect(GUILayoutUtility.GetLastRect()));
            if (EditorGUI.EndChangeCheck()) { EditorUtility.SetDirty(graph); GUI.changed = true; }

            if (browseRule == null) return;
            string folder = EditorUtility.OpenFolderPanel("选择 Assets 下的音频源目录", Application.dataPath, "");
            if (!string.IsNullOrEmpty(folder))
            {
                string assets = Application.dataPath.Replace('\\', '/').TrimEnd('/') + "/";
                folder = System.IO.Path.GetFullPath(folder).Replace('\\', '/').TrimEnd('/');
                var comparison = System.IO.Path.DirectorySeparatorChar == '\\' ? System.StringComparison.OrdinalIgnoreCase : System.StringComparison.Ordinal;
                string picked = folder.StartsWith(assets, comparison) ? "Assets/" + folder.Substring(assets.Length) : "";
                if (picked.Length > 0 && !ABPublishPaths.IsStreaming(picked))
                {
                    Undo.RecordObject(graph, "选择音频直拷目录");
                    browseRule.sourceDirectory = picked;
                    EditorUtility.SetDirty(graph);
                    GUI.changed = true;
                }
                else EditorUtility.DisplayDialog("目录无效", "请选择当前工程 Assets/ 下的具体子目录（且不能位于 Assets/StreamingAssets）。", "确定");
            }
            GUIUtility.ExitGUI();
        }

        internal static void DrawRawCopyRules(ABBuildGraph graph, System.Action<string, Rect> drawn = null)
        {
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("StreamingAssets · 原始文件独立管理", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(ABPublishPaths.StreamingHint, MessageType.Info);
            EditorGUILayout.HelpBox("平台 AB 子目录：由本次 AB 构建生成，不复制源工程旧 AB。\n原始文件：保持原格式与相对路径，不进 AB、不追踪 Unity 依赖；不能代替 Prefab / 材质等 Unity 资产引用。固定不复制 .meta / 隐藏文件。源缺失、空匹配、必需文件缺失、目标冲突会阻止发布。", MessageType.None);
            if (graph.rawCopyRules == null) graph.rawCopyRules = new List<ABRawCopyRule>();
            int enabled = graph.rawCopyRules.Count(r => r != null && r.enabled);
            EditorGUILayout.LabelField("配置状态：" + enabled + " 条规则已启用（实际匹配数量请执行预检）", EditorStyles.wordWrappedLabel);
            int legacy = ABPublishPaths.LegacyStreamingExclusions(graph);
            if (legacy > 0)
            {
                EditorGUILayout.HelpBox("旧配置保留了 " + legacy + " 条 StreamingAssets 普通排除项，现已不生效。下方规则才决定原始文件复制；清理旧项不会修改规则，支持 Undo。", MessageType.Warning);
                if (GUILayout.Button("清理已失效的 StreamingAssets 普通排除项"))
                { ABPublishPaths.ClearLegacyStreamingExclusions(graph); GUI.changed = true; }
                if (Event.current.type == EventType.Repaint) drawn?.Invoke("clean-legacy-streaming", GUIUtility.GUIToScreenRect(GUILayoutUtility.GetLastRect()));
            }
            for (int i = 0; i < graph.rawCopyRules.Count; i++)
            {
                var rule = graph.rawCopyRules[i];
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        if (rule != null) rule.enabled = EditorGUILayout.ToggleLeft("启用规则 " + (i + 1), rule.enabled);
                        else EditorGUILayout.LabelField("无效规则，请移除");
                        if (GUILayout.Button("移除", GUILayout.Width(55))) { graph.rawCopyRules.RemoveAt(i--); GUI.changed = true; continue; }
                    }
                    if (rule == null) continue;
                    using (new EditorGUI.DisabledScope(!rule.enabled))
                    {
                        rule.sourcePath = EditorGUILayout.TextField(new GUIContent("源文件 / 目录", "工程内 Assets/... 路径，可填写尚未由 Unity 导入的二进制文件。"), rule.sourcePath);
                        // Do not load a potentially huge TextAsset merely to paint the selector.
                        var chosen = EditorGUILayout.ObjectField("从 Project 选择源", null, typeof(Object), false);
                        if (chosen != null) rule.sourcePath = AssetDatabase.GetAssetPath(chosen);
                        rule.targetDirectory = EditorGUILayout.TextField(new GUIContent("目标子目录", "相对新 Proj/Assets/StreamingAssets；留空表示其根目录。源为文件时保留文件名。"), rule.targetDirectory);
                        rule.recursive = EditorGUILayout.Toggle("递归子目录", rule.recursive);
                        rule.includePattern = EditorGUILayout.TextField(new GUIContent("包含路径", "匹配相对源目录的路径；* / ? 通配符，多条用分号分隔，留空表示全部。"), rule.includePattern);
                        rule.excludePattern = EditorGUILayout.TextField(new GUIContent("排除路径", "同样匹配相对路径；排除优先，例如 *.snb;Backup/*。"), rule.excludePattern);
                        rule.requiredFiles = EditorGUILayout.TextField(new GUIContent("必需文件", "可选：相对源目录的精确文件名，分号分隔。被过滤也视为缺失；不会解析私有二进制依赖。"), rule.requiredFiles);
                    }
                }
            }
            if (GUILayout.Button("添加原始文件复制规则")) { graph.rawCopyRules.Add(new ABRawCopyRule()); GUI.changed = true; }
        }
    }
}
