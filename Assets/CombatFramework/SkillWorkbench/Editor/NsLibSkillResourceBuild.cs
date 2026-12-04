using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;

namespace SoftKitty
{
    internal sealed class NsLibSkillResourceBuild : IPreprocessBuildWithReport
    {
        public int callbackOrder => 0;

        public void OnPreprocessBuild(BuildReport report)
        {
            string[] types = { "GraphObject", "DataObject", "SGD_Settings", "GameSkillPaths", "SkillTargetRule",
                "SkillLevelTable", "SkillDamageFlow", "SkillProjectileSnap", "SkillLibraryCharacter", "GameplayTagData",
                "HitReactionConditionAsset", "HitReactionGraph", "PassiveSkillGraph", "PassiveConditionAssetBase" };
            var misplaced = types.SelectMany(type => AssetDatabase.FindAssets("t:" + type, new[] { "Assets" }))
                .Distinct().Select(AssetDatabase.GUIDToAssetPath)
                .Where(path => path.EndsWith(".asset", System.StringComparison.OrdinalIgnoreCase) && !GameSkillContentEditor.IsResourcePath(path))
                .OrderBy(path => path, System.StringComparer.Ordinal).ToArray();
            if (misplaced.Length > 0)
                throw new BuildFailedException("请将以下技能资产连同 .meta 移到 Assets/Resources/ 下：\n" + string.Join("\n", misplaced));
            if (GameSkillPaths.Current)
            {
                GameSkillPaths.Current.SyncCharacters();
                AssetDatabase.SaveAssetIfDirty(GameSkillPaths.Current);
            }
            CheckPreloadedConfiguration();
            SkillAudioClipField.CheckBuild();
            SkillPrefabField.CheckBuild();
            SkillAnimationClipField.CheckBuild();
            SkillHitReactionField.CheckBuild();
            SkillPassiveField.CheckBuild();
        }

        internal static void CheckPreloadedConfiguration()
        {
            var profile = GameSkillPaths.Current;
            if (!profile)
            {
                if (AssetDatabase.FindAssets("t:GameSkillPaths", new[] { "Assets" }).Length > 0)
                    UnityEngine.Debug.LogWarning("[技能出包检查] 工程内存在 GameSkillPaths 资产但当前未绑定总配置，Player 将以默认同步模式运行。");
                return;
            }
            if (!GameSkillContentEditor.HasMatchingPreloadedAssets(profile))
                GameSkillContentEditor.SyncBuildPreloadedAssets(profile);
            if (!GameSkillContentEditor.HasMatchingPreloadedAssets(profile))
                throw new BuildFailedException(
                    "游戏技能路径总配置或战斗数据库未能写入 PlayerSettings.PreloadedAssets，Player 运行时将无法读取 GameSkillPaths.Current（如表现异步/同步加载模式）：" +
                    AssetDatabase.GetAssetPath(profile));
        }
    }
}
