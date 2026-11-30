using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace ResourceBuildGraph
{
    public sealed partial class ABPublishPanel
    {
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
