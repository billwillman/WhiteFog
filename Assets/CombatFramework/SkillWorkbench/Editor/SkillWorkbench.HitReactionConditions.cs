using UnityEditor;
using UnityEngine;

namespace SoftKitty
{
    public partial class SkillWorkbench
    {
        private const string HitConditionAttackerHelp =
            "【检查打击者标签】\n\n" +
            "• 默认只检查挨打的受击者自己身上的标签（如受击者是否有霸体/Boss 标签）；\n" +
            "• 勾选后，还会同时检查造成这次伤害的攻击者身上的标签（例如只有攻击者带有破霸体标签时才进入重受击）。";

        internal static void DrawHitReactionConditionAsset(HitReactionConditionAsset asset)
        {
            using var data = new SerializedObject(asset);
            SerializedProperty P(string name) => data.FindProperty(name);
            void Field(string name, string label) => EditorGUILayout.PropertyField(P(name), new GUIContent(label));
            void Queries(string name, string label, string sectionHelp)
            {
                var list = P(name);
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.LabelField(label + " · " + list.arraySize);
                    if (GUILayout.Button("添加标签", GUILayout.Width(76)))
                    {
                        int index = list.arraySize++;
                        var item = list.GetArrayElementAtIndex(index);
                        item.FindPropertyRelative("guid").stringValue = "";
                        item.FindPropertyRelative("legacyKey").stringValue = "";
                        item.FindPropertyRelative("includeChildren").boolValue = true;
                        item.FindPropertyRelative("exclude").boolValue = false;
                    }
                    SkillFieldHelp.Button(label, sectionHelp);
                }
                for (int i = 0; i < list.arraySize; i++)
                {
                    var item = list.GetArrayElementAtIndex(i);
                    var guid = item.FindPropertyRelative("guid");
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        var legacy = item.FindPropertyRelative("legacyKey");
                        var next = GameplayTagEditor.Field(EditorGUILayout.GetControlRect(), guid.stringValue,
                            string.IsNullOrEmpty(guid.stringValue) && !string.IsNullOrEmpty(legacy.stringValue) ? legacy.stringValue : null);
                        if (next != guid.stringValue) { guid.stringValue = next; legacy.stringValue = ""; }
                        if (!P("includeParentTags").boolValue)
                        {
                            var children = item.FindPropertyRelative("includeChildren");
                            children.boolValue = GUILayout.Toggle(children.boolValue, "包含子标签", GUILayout.Width(82));
                            SkillFieldHelp.Button("包含子标签", GameplayTagEditor.QueryIncludeChildrenHelp);
                        }
                        if (GUILayout.Button("移除", GUILayout.Width(48))) { list.DeleteArrayElementAtIndex(i); break; }
                    }
                }
            }
            void Participant(string prefix, string label)
            {
                Queries(prefix + "RequireTags", label + "必须持有", ConditionRequireTagsHelp);
                if (P(prefix + "RequireTags").arraySize > 1)
                    P(prefix + "RequireAny").boolValue = SkillFieldHelp.Toggle("满足任意一项即可", P(prefix + "RequireAny").boolValue, ConditionRequireAnyHelp);
                Queries(prefix + "ForbidTags", label + "禁止持有", ConditionForbidTagsHelp);
            }
            P("includeParentTags").boolValue = SkillFieldHelp.Toggle("所有条件包含子标签", P("includeParentTags").boolValue, ConditionIncludeAllChildrenHelp);
            Participant("victim", "受击者");
            P("checkAttackerTags").boolValue = SkillFieldHelp.Toggle("检查打击者标签", P("checkAttackerTags").boolValue, HitConditionAttackerHelp);
            if (P("checkAttackerTags").boolValue) Participant("attacker", "打击者");
            else if (P("attackerRequireTags").arraySize + P("attackerForbidTags").arraySize > 0)
                EditorGUILayout.LabelField("已存打击者标签条件，开启检查后生效。");
            Field("enableHpRatioCheck", "限制受击者剩余生命比例");
            if (P("enableHpRatioCheck").boolValue)
            {
                var min = P("minHpRatio"); var max = P("maxHpRatio");
                min.floatValue = EditorGUILayout.Slider("最低剩余比例", min.floatValue, 0, max.floatValue);
                max.floatValue = EditorGUILayout.Slider("最高剩余比例", max.floatValue, min.floatValue, 1);
            }
            else if (asset.minHpRatio != 0 || asset.maxHpRatio != 1)
                EditorGUILayout.LabelField($"已存生命窗口 {asset.minHpRatio:P0} 至 {asset.maxHpRatio:P0}，开启限制后生效。");
            var shield = P("shieldRequirement");
            shield.enumValueIndex = EditorGUILayout.Popup("受击者护盾", shield.enumValueIndex, new[] { "不限", "仍有护盾", "无剩余护盾" });
            var crit = P("critRequirement");
            crit.enumValueIndex = EditorGUILayout.Popup("暴击条件", crit.enumValueIndex, new[] { "不限", "仅暴击", "仅非暴击" });
            Field("minDamageAmount", "最小实际扣血量");
            Field("minDamageHpRatio", "最小伤血占最大生命比例");
            if (!data.hasModifiedProperties) return;
            Undo.RecordObject(asset, "编辑共享受击条件");
            data.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(asset);
        }
    }

    [CustomEditor(typeof(HitReactionConditionAsset))]
    internal sealed class HitReactionConditionInspector : Editor
    {
        public override void OnInspectorGUI() => SkillWorkbench.DrawHitReactionConditionAsset((HitReactionConditionAsset)target);
    }
}
