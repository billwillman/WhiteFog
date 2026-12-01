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
            var settings = SGD_Settings.Instance;
            if (!settings || !(settings.CustomLoader is NsLibSkillAssetLoader loader)) return;
            var serialized = new SerializedObject(loader);
            var list = serialized.FindProperty("resourcePaths");
            var paths = NsLibSkillAssetLoader.CollectResourcePaths();
            if (list.arraySize == paths.Length && paths.Select((path, i) =>
                list.GetArrayElementAtIndex(i).stringValue == path).All(equal => equal)) return;
            list.arraySize = paths.Length;
            for (int i = 0; i < paths.Length; i++) list.GetArrayElementAtIndex(i).stringValue = paths[i];
            serialized.ApplyModifiedPropertiesWithoutUndo();
            PrefabUtility.SavePrefabAsset(loader.gameObject, out bool saved);
            if (!saved) throw new BuildFailedException("无法保存 NsLib 技能资源地址表。");
        }
    }
}
