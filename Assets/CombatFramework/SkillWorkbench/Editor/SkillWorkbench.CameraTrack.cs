using System.Linq;
using UnityEditor;
using UnityEngine;

namespace SoftKitty
{
    public partial class SkillWorkbench
    {
        internal static bool CanAddCameraTrack(GraphObject asset)
        {
#if SKILL_CINEMACHINE
            return asset && (asset is HitReactionGraph || asset is not (PassiveSkillGraph or SkillFormula)
                && !IsBuffDesignGraph(asset) && !IsNativeDamageGraph(asset));
#else
            return false;
#endif
        }

        internal static string CameraTrackSummary(Action action)
        {
            var id = CinemachineTrackAction.PriorityId(action);
            var shot = System.IO.Path.GetFileNameWithoutExtension(action.prefabBinding?.path);
            var catalog = GameSkillPaths.Current?.CameraPriorities;
            var key = catalog && catalog.TryGetById(id, out var row) ? row.key :
                string.IsNullOrEmpty(id) ? "未选优先级" : "优先级已失效";
            return $"{(string.IsNullOrEmpty(shot) ? "未选镜头" : shot)} · {key} · {CinemachineTrackAction.Duration(action):0.###} 秒";
        }

        private void DrawCameraTrack(Action action)
        {
#if SKILL_CINEMACHINE
            var catalog = GameSkillPaths.Current.CameraPriorities;
            var id = CinemachineTrackAction.PriorityId(action);
            if (catalog && catalog.Entries.Count > 0)
            {
                var rows = catalog.Entries.OrderByDescending(item => item.priority).ToArray();
                int index = System.Array.FindIndex(rows, item => item.id == id);
                var labels = new[] { index < 0 && id.Length > 0 ? "原 KEY 已失效，重新选择" : "请选择优先级" }
                    .Concat(rows.Select(item => $"{item.key} · {item.displayName}")).ToArray();
                int next = SkillFieldHelp.Popup("优先级 KEY", index + 1, labels,
                    "节点触发时按全局定义判断是否接管。即使镜头资源加载失败或晚到，优先级和结束时间仍保持不变。") - 1;
                if (next != index) Change(() =>
                {
                    Fill(action.StringValues, 0, "");
                    action.StringValues[0] = next >= 0 ? rows[next].id : "";
                });
                if (next >= 0)
                    EditorGUILayout.LabelField("全局设置（只读）", $"优先级 {rows[next].priority}　·　同 KEY {CameraPolicies[(int)rows[next].sameKey]}");
            }
            else EditorGUILayout.HelpBox("请先新建或绑定全局镜头优先级定义，并添加一个 KEY。", MessageType.Info);
            if (GUILayout.Button("打开全局镜头优先级定义")) { page = CameraPriorityPage; GUIUtility.ExitGUI(); }

            EditValue(action.FloatValues, 0, 1f, value => Mathf.Max(.01f, SkillFieldHelp.DelayedFloatField("镜头时长（秒）", value,
                "从节点取得镜头使用权时开始计时。新镜头加载完成后才切换画面，晚到只播放剩余时间。到期后切回场景默认镜头。旧相机在 Cinemachine Brain 完成混合后释放。")));
            var binding = SkillPrefabField.Draw("虚拟相机 Prefab", action.prefabBinding,
                "拖入根物体挂有 Cinemachine 虚拟相机的 Prefab。只保存 GUID 和路径。优先级只写入实例。\n" +
                "加载方式跟随「游戏技能路径总配置 → 表现资源加载模式」。同步时当场加载，异步时等新相机就绪后切换。禁用表现时只保留优先级与时长，不加载相机。",
                out bool changed, out var prefab);
            if (prefab && !CinemachineTrackNode.VirtualCamera(prefab))
                EditorGUILayout.HelpBox("请选择根物体带有 Cinemachine 虚拟相机组件的 Prefab。", MessageType.Warning);
            else if (changed) Change(() => action.prefabBinding = binding?.Copy());

            if (!catalog || !catalog.TryGetById(CinemachineTrackAction.PriorityId(action), out _))
                EditorGUILayout.HelpBox("未选择有效的优先级 KEY，节点不会参与抢占。", MessageType.Warning);
            else if (!prefab)
                EditorGUILayout.HelpBox("没有可播放的虚拟相机。节点仍会按优先级参与抢占。", MessageType.Warning);
            string loadMode = GameSkillPaths.PresentationDisabled ? "禁用表现" : GameSkillPaths.UseAsyncPresentation ? "异步加载" : "同步加载";
            EditorGUILayout.HelpBox($"镜头 Prefab 跟随全局表现资源设置，当前为{loadMode}。场景输出相机需要 Cinemachine Brain。请确保所选 KEY 的优先级高于常驻相机，并使用相同的输出通道。", MessageType.None);
#else
            EditorGUILayout.HelpBox("未安装 Cinemachine。镜头配置已保留，运行时跳过。", MessageType.Info);
            EditorGUILayout.LabelField("镜头设置（只读）", CameraTrackSummary(action));
            using (new EditorGUI.DisabledScope(true))
                EditorGUILayout.ObjectField("虚拟相机 Prefab", SkillPrefabField.Resolve(action.prefabBinding), typeof(GameObject), false);
#endif
        }
    }
}
