#if SKILL_CINEMACHINE
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Entry = SoftKitty.SkillCameraPriorityCatalog.Entry;
using Policy = SoftKitty.SkillCameraPriorityCatalog.SameKeyPolicy;

namespace SoftKitty
{
    public partial class SkillWorkbench
    {
        private const int CameraPriorityPage = TagPage + 1;
        private static readonly string[] CameraPolicies = { "忽略新请求", "替换当前镜头" };
        private SkillCameraPriorityCatalog editedCameraCatalog;
        private Entry cameraDraft;
        private Vector2 cameraScroll;

        private void DrawCameraPriorities(GameSkillPaths profile)
        {
            using var locked = new EditorGUI.DisabledScope(IsPlayModeLocked);
            var catalog = profile.CameraPriorities;
            using (new EditorGUILayout.HorizontalScope())
            {
                var selected = (SkillCameraPriorityCatalog)SkillFieldHelp.ObjectField("全局镜头优先级定义", catalog,
                    typeof(SkillCameraPriorityCatalog), false, "当前总配置下所有镜头节点共享这份定义。换库后找不到原标识的节点会保留原配置并跳过播放。");
                if (!catalog && GUILayout.Button("新建定义库", GUILayout.Width(100)))
                {
                    var path = GameSkillContentEditor.SaveAssetPath("新建全局镜头优先级定义", "全局镜头优先级定义",
                        "asset", "选择逻辑资源目录。", Path.GetDirectoryName(AssetDatabase.GetAssetPath(profile))?.Replace('\\', '/'));
                    if (!string.IsNullOrEmpty(path))
                    {
                        selected = CreateInstance<SkillCameraPriorityCatalog>();
                        AssetDatabase.CreateAsset(selected, AssetDatabase.GenerateUniqueAssetPath(path));
                    }
                }
                if (selected != catalog)
                {
                    if (selected && !GameSkillContentEditor.IsResourcePath(AssetDatabase.GetAssetPath(selected)))
                        EditorUtility.DisplayDialog("无法绑定", "定义库必须放在 Assets/Resources/ 下。", "确定");
                    else
                    {
                        Undo.RecordObject(profile, "绑定全局镜头优先级定义");
                        profile.CameraPriorities = selected;
                        EditorUtility.SetDirty(profile);
                        AssetDatabase.SaveAssetIfDirty(profile);
                        GUIUtility.ExitGUI();
                    }
                }
            }
            if (!catalog) return;
            if (editedCameraCatalog != catalog || !string.IsNullOrEmpty(cameraDraft.id) && !catalog.TryGetById(cameraDraft.id, out _))
            {
                editedCameraCatalog = catalog;
                cameraDraft = default;
            }
            EditorGUILayout.HelpBox("不同 KEY 由优先级高的镜头接管。同 KEY 按该行策略处理。被替换的镜头不会恢复，镜头结束后交还场景相机。", MessageType.Info);
            using var scrollArea = new EditorGUILayout.ScrollViewScope(cameraScroll);
            cameraScroll = scrollArea.scrollPosition;
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                GUILayout.Label("KEY", GUILayout.MinWidth(110));
                GUILayout.Label("中文名称", GUILayout.MinWidth(110));
                GUILayout.Label("优先级", GUILayout.Width(80));
                GUILayout.Label("同 KEY 策略", GUILayout.Width(130));
                GUILayout.Space(110);
            }
            foreach (var row in catalog.Entries.OrderByDescending(item => item.priority))
            {
                using var line = new EditorGUILayout.HorizontalScope();
                GUILayout.Label(row.key, GUILayout.MinWidth(110));
                GUILayout.Label(row.displayName, GUILayout.MinWidth(110));
                GUILayout.Label(row.priority.ToString(), GUILayout.Width(80));
                GUILayout.Label(CameraPolicies[(int)row.sameKey], GUILayout.Width(130));
                if (GUILayout.Button("编辑", GUILayout.Width(52))) { GUI.FocusControl(null); cameraDraft = row; }
                if (GUILayout.Button("删除", GUILayout.Width(52)))
                {
                    var usedBy = GameSkillPaths.FindSkills("t:GraphObject").Concat(GameSkillPaths.FindHitReactions("t:HitReactionGraph"))
                        .Select(guid => AssetDatabase.LoadAssetAtPath<GraphObject>(AssetDatabase.GUIDToAssetPath(guid)))
                        .FirstOrDefault(item => item && item.RootSet?.Actions.Any(a => a.ClassName == "CinemachineTrack" &&
                            CinemachineTrackAction.PriorityId(a) == row.id) == true);
                    if (usedBy) EditorUtility.DisplayDialog("仍有镜头引用", $"请先修改「{usedBy.name}」中的镜头优先级。", "确定");
                    else if (EditorUtility.DisplayDialog("删除镜头优先级", $"确定删除 {row.key}（{row.displayName}）？", "删除", "取消"))
                    {
                        Undo.RecordObject(catalog, "删除镜头优先级");
                        catalog.RemoveEntry(row.id);
                        EditorUtility.SetDirty(catalog);
                        AssetDatabase.SaveAssetIfDirty(catalog);
                        GUIUtility.ExitGUI();
                    }
                }
            }
            EditorGUILayout.Space();
            using var box = new EditorGUILayout.VerticalScope(EditorStyles.helpBox);
            bool adding = string.IsNullOrEmpty(cameraDraft.id);
            GUILayout.Label(adding ? "新增镜头优先级" : "编辑镜头优先级", EditorStyles.boldLabel);
            cameraDraft.key = SkillFieldHelp.TextField("KEY", cameraDraft.key ?? "", "全局唯一。节点保存内部标识，改名后原节点仍引用此项。");
            cameraDraft.displayName = SkillFieldHelp.TextField("中文名称", cameraDraft.displayName ?? "", "显示在动作节点的优先级下拉列表中。");
            cameraDraft.priority = SkillFieldHelp.DelayedIntField("优先级", cameraDraft.priority, "数值越大优先级越高。不同 KEY 不可使用相同数值。");
            cameraDraft.sameKey = (Policy)SkillFieldHelp.Popup("同 KEY 策略", (int)cameraDraft.sameKey, CameraPolicies,
                "忽略时继续播放原镜头，不延长时长。替换时立即切到新镜头，重新计算时长。");
            string error = catalog.ValidationError(cameraDraft);
            if (error != null && (!adding || cameraDraft.key.Length > 0)) EditorGUILayout.HelpBox(error, MessageType.Warning);
            using var buttons = new EditorGUILayout.HorizontalScope();
            using (new EditorGUI.DisabledScope(error != null))
                if (GUILayout.Button(adding ? "添加" : "保存修改"))
                {
                    Undo.RecordObject(catalog, "保存镜头优先级");
                    catalog.SaveEntry(cameraDraft);
                    EditorUtility.SetDirty(catalog);
                    AssetDatabase.SaveAssetIfDirty(catalog);
                    cameraDraft = default;
                    GUI.FocusControl(null);
                    GUIUtility.ExitGUI();
                }
            if (!adding && GUILayout.Button("取消")) { cameraDraft = default; GUI.FocusControl(null); }
        }
    }
}
#endif
