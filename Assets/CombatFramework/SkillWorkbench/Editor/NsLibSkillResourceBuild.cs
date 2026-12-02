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
                "SkillLevelTable", "SkillDamageFlow", "SkillProjectileSnap", "SkillLibraryCharacter", "GameplayTagData" };
            var misplaced = types.SelectMany(type => AssetDatabase.FindAssets("t:" + type, new[] { "Assets" }))
                .Distinct().Select(AssetDatabase.GUIDToAssetPath)
                .Where(path => path.EndsWith(".asset", System.StringComparison.OrdinalIgnoreCase) && !GameSkillContentEditor.IsResourcePath(path))
                .OrderBy(path => path, System.StringComparer.Ordinal).ToArray();
            if (misplaced.Length > 0)
                throw new BuildFailedException("请将以下技能资产连同 .meta 移到 Assets/Resources/ 下：\n" + string.Join("\n", misplaced));
            SkillAudioClipField.CheckBuild();
            SkillPrefabField.CheckBuild();
        }
    }
}
