using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace SoftKitty
{
    internal static class GameSkillContentEditor
    {
        [InitializeOnLoadMethod]
        private static void Initialize()
        {
            if (!AssetDatabase.IsAssetImportWorkerProcess()) EditorApplication.delayCall += SelectOnlyProfile;
        }

        private static void SelectOnlyProfile()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            if (GameSkillPaths.Current)
            {
                EditorBuildSettings.TryGetConfigObject(SGD_Settings.CONFIG_NAME, out SGD_Settings registered);
                if (registered != GameSkillPaths.Current.mccSettings) Activate(GameSkillPaths.Current);
                return;
            }
            var profiles = AssetDatabase.FindAssets("t:GameSkillPaths");
            if (profiles.Length == 1) Activate(AssetDatabase.LoadAssetAtPath<GameSkillPaths>(AssetDatabase.GUIDToAssetPath(profiles[0])));
        }

        internal static void Activate(GameSkillPaths profile)
        {
            if (!profile || EditorApplication.isPlayingOrWillChangePlaymode) return;
            var previous = GameSkillPaths.Current;
            if (previous && previous != profile) return;
            EditorBuildSettings.TryGetConfigObject(SGD_Settings.CONFIG_NAME, out SGD_Settings previousData);
            EditorBuildSettings.AddConfigObject(GameSkillPaths.SettingsKey, profile, true);
            var preloaded = PlayerSettings.GetPreloadedAssets().Where(o => o && !(o is GameSkillPaths) && !(o is SGD_Settings)).ToList();
            if (profile.mccSettings) preloaded.Add(profile.mccSettings);
            preloaded.Add(profile);
            PlayerSettings.SetPreloadedAssets(preloaded.ToArray());
            if (profile.mccSettings)
                EditorBuildSettings.AddConfigObject(SGD_Settings.CONFIG_NAME, profile.mccSettings, true);
            else EditorBuildSettings.RemoveConfigObject(SGD_Settings.CONFIG_NAME);
            if (previousData != profile.mccSettings) EditorUtility.RequestScriptReload();
        }

        [MenuItem("Assets/Create/Soft Kitty/游戏技能路径总配置")]
        internal static void OpenOrCreateProjectConfiguration()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            var profile = GameSkillPaths.Current;
            if (!profile)
            {
                string folder = AssetDatabase.GetAssetPath(Selection.activeObject);
                if (!string.IsNullOrEmpty(folder) && !AssetDatabase.IsValidFolder(folder)) folder = Path.GetDirectoryName(folder);
                if (string.IsNullOrEmpty(folder)) folder = "Assets";
                string path = EditorUtility.SaveFilePanelInProject("新建本工程的游戏技能路径总配置", "游戏技能路径总配置", "asset", "选择游戏内容目录。标签库会保存在同一目录。", folder);
                if (string.IsNullOrEmpty(path)) return;
                profile = CreateProjectConfiguration(path);
            }
            Selection.activeObject = profile;
            EditorUtility.OpenPropertyEditor(profile);
        }

        internal static GameSkillPaths CreateProjectConfiguration(string path)
        {
            if (GameSkillPaths.Current) return GameSkillPaths.Current;
            string folder = Path.GetDirectoryName(path)?.Replace('\\', '/');
            if (!AssetDatabase.IsValidFolder(folder)) throw new ArgumentException("请选择已存在的游戏内容目录。", nameof(path));
            var profile = ScriptableObject.CreateInstance<GameSkillPaths>();
            profile.contentFolder = AssetDatabase.LoadAssetAtPath<DefaultAsset>(folder);
            profile.gameName = Path.GetFileName(folder);
            EditorBuildSettings.TryGetConfigObject(SGD_Settings.CONFIG_NAME, out profile.mccSettings);
            path = AssetDatabase.GenerateUniqueAssetPath(path);
            AssetDatabase.CreateAsset(profile, path);
            if (!AssetDatabase.Contains(profile)) throw new InvalidOperationException("总配置创建失败，请检查保存目录。");
            try
            {
                GameplayTagEditor.CreateLibrary(profile, folder + "/GameplayTagData.asset");
            }
            catch
            {
                AssetDatabase.DeleteAsset(path);
                throw;
            }
            Activate(profile);
            return profile;
        }
    }

    [CustomEditor(typeof(GameSkillPaths))]
    internal sealed class GameSkillPathsInspector : Editor
    {
        public override void OnInspectorGUI()
        {
            var profile = (GameSkillPaths)target;
            var previous = profile.mccSettings;
            using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode))
            {
                DrawDefaultInspector();
                if (profile == GameSkillPaths.Current && previous != profile.mccSettings)
                    GameSkillContentEditor.Activate(profile);
            }
        }
    }

    public partial class SkillWorkbench
    {
        private void DrawContentPicker()
        {
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode))
            {
                var current = GameSkillPaths.Current;
                if (current)
                {
                    GUILayout.Label("游戏技能路径总配置", EditorStyles.miniLabel, GUILayout.ExpandWidth(false));
                    string path = AssetDatabase.GetAssetPath(current);
                    var link = new GUIContent(path, AssetDatabase.GetCachedIcon(path), path + "\n点击在 Project 中定位配置");
                    if (GUILayout.Button(link, EditorStyles.linkLabel, GUILayout.MinWidth(0), GUILayout.ExpandWidth(true)))
                    {
                        EditorUtility.FocusProjectWindow();
                        Selection.activeObject = current;
                        EditorGUIUtility.PingObject(current);
                    }
                    if (GUILayout.Button("查看配置", EditorStyles.toolbarButton, GUILayout.Width(70))) EditorUtility.OpenPropertyEditor(current);
                    return;
                }
                var existing = (GameSkillPaths)EditorGUILayout.ObjectField("绑定本工程的总配置", null, typeof(GameSkillPaths), false);
                if (existing) GameSkillContentEditor.Activate(existing);
                if (GUILayout.Button("新建配置", EditorStyles.toolbarButton, GUILayout.Width(70))) GameSkillContentEditor.OpenOrCreateProjectConfiguration();
            }
        }
    }
}
