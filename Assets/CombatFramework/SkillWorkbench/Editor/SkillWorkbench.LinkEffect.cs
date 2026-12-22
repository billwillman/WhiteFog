using UnityEditor;
using UnityEngine;

namespace SoftKitty
{
    public partial class SkillWorkbench
    {
        internal static string LinkEffectSummary(Action action)
        {
            string name = System.IO.Path.GetFileNameWithoutExtension(action.prefabBinding?.path);
            return $"{(string.IsNullOrEmpty(name) ? "未选链接特效" : name)} · {action.linkEffect?.seconds ?? 1f:0.###} 秒";
        }

        internal static void DrawLinkEffect(Action action, System.Action<System.Action> change)
        {
            var settings = action.linkEffect;
            if (settings == null)
            {
                if (GUILayout.Button("配置链接特效")) change(() => action.linkEffect = new SkillLinkEffectSettings());
                return;
            }
            var binding = SkillPrefabField.Draw("链接特效 Prefab", action.prefabBinding,
                "选择两点式 LineRenderer，或从根节点沿本地 +Z 轴延伸 1 米的特效。随两端挂点实时调整位置和长度。加载方式跟随总配置。",
                out bool changed, out var prefab);
            if (changed) change(() => action.prefabBinding = binding?.Copy());
            if (!prefab) EditorGUILayout.HelpBox("请绑定链接特效 Prefab。未绑定时跳过本次表现。", MessageType.Info);
            float seconds = SkillFieldHelp.DelayedFloatField("链接时长（秒）", settings.seconds,
                "从动作执行开始计时。异步加载晚到只播剩余时间。任一端离场时提前结束。链接不改变伤害或施法时长。");
            if (seconds > 0f && !float.IsInfinity(seconds) && seconds != settings.seconds) change(() => settings.seconds = seconds);
            DrawEndpoint("起点", settings.start);
            DrawEndpoint("终点", settings.end);

            void DrawEndpoint(string label, SkillLinkEffectSettings.Endpoint endpoint)
            {
                string bone = SkillFieldHelp.DelayedTextField(label + "挂点", endpoint.bone, "填写角色上的挂点或骨骼名。留空使用角色根节点。");
                if (bone != endpoint.bone) change(() => endpoint.bone = bone);
                var offset = SkillFieldHelp.Vector3Field(label + "偏移（米）", endpoint.offset, "按该挂点的局部坐标偏移，随动作和转身更新。");
                if (offset != endpoint.offset) change(() => endpoint.offset = offset);
            }
        }
    }
}
