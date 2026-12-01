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
                "材质、贴图和特效由显示对象通过 BaseResLoaderAsyncMono 同步持有。音效沿用现有播放入口。\n" +
                "每次成功加载逻辑资产，调用方用完即调用一次 ReleaseAsset。其他模块持有的引用继续有效。",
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
