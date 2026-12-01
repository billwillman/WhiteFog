using System.Linq;
using UnityEditor;
using UnityEngine;

namespace SoftKitty
{
    [CustomEditor(typeof(NsLibSkillAssetLoader))]
    internal sealed class NsLibSkillAssetLoaderEditor : Editor
    {
        public override void OnInspectorGUI()
        {
            EditorGUILayout.HelpBox("仅供战斗逻辑模块读取技能图、伤害公式、选目标规则等共享配置。\n" +
                "加载和释放使用同一文件地址，保留目录和扩展名，例如 Assets/Resources/逻辑资源/Common/选目标规则/最近的存活敌人.asset。\n" +
                "运行时每次取得非文本逻辑资产后，用完调用一次 ReleaseAsset。普通文本读取无需归还。整包预加载由 ReleaseAllBundles 统一释放。",
                MessageType.Info);
            DrawDefaultInspector();
            var records = ((NsLibSkillAssetLoader)target).PreloadedAssets;
            EditorGUILayout.LabelField($"当前预加载资源（{records.Count}）", EditorStyles.boldLabel);
            foreach (var bundle in records.OrderBy(entry => entry.BundlePath, System.StringComparer.OrdinalIgnoreCase)
                         .ThenBy(entry => entry.Address, System.StringComparer.OrdinalIgnoreCase)
                         .GroupBy(entry => entry.BundlePath))
            {
                EditorGUILayout.LabelField(bundle.Key, EditorStyles.wordWrappedLabel);
                using (new EditorGUI.IndentLevelScope())
                {
                    foreach (var entry in bundle)
                    {
                        EditorGUILayout.SelectableLabel(entry.Address, EditorStyles.textField,
                            GUILayout.Height(EditorGUIUtility.singleLineHeight));
                        using (new EditorGUI.DisabledScope(true))
                            EditorGUILayout.ObjectField(entry.Asset, typeof(Object), false);
                    }
                }
            }
        }

        public override bool RequiresConstantRepaint() => EditorApplication.isPlaying;
    }
}
