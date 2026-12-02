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
                "运行时每次取得非文本逻辑资产后，用完调用一次 ReleaseAsset。普通文本读取无需归还。整包预加载由 ReleaseAllBundles 统一释放。\n" +
                "跨场景生命周期由「游戏技能路径总配置 → 逻辑加载器跨场景常驻」控制：\n" +
                "• 默认不开启：随创建它的战斗场景卸载自动销毁并归还引用（适合进战斗场景后再加载技能逻辑）。\n" +
                "• 勾选开启（DontDestroyOnLoad）：适合在 Loading 过渡场景提前 PreloadBundle、多关卡连续切场景复用逻辑包或 Additive 临时子场景下首次初始化；开启后彻底退出战斗回大厅时须主动调用 NsLibSkillAssetLoader.ReleaseAll() 或 NsLibSkillAssetLoader.ReleasePreloadedBundles()。",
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
