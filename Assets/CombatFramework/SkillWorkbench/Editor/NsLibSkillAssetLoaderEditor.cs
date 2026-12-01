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
