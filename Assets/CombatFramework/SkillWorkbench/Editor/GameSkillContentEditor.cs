using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace SoftKitty
{
    internal static class GameSkillContentEditor
    {
        internal static event System.Action ConfigurationChanged;

        [InitializeOnLoadMethod]
        private static void Initialize()
        {
            if (!AssetDatabase.IsAssetImportWorkerProcess()) EditorApplication.delayCall += SyncRegisteredConfiguration;
        }

        private static void SyncRegisteredConfiguration()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            var current = GameSkillPaths.Current;
            if (!current) return;
            EditorBuildSettings.TryGetConfigObject(SGD_Settings.CONFIG_NAME, out SGD_Settings registered);
            if (registered != current.mccSettings) Activate(current);
        }

        internal static void Activate(GameSkillPaths profile)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            var previous = GameSkillPaths.Current;
            EditorBuildSettings.TryGetConfigObject(SGD_Settings.CONFIG_NAME, out SGD_Settings previousData);
            var currentPreloads = PlayerSettings.GetPreloadedAssets();
            if (previous == profile && (!profile || previousData == profile.mccSettings &&
                currentPreloads.OfType<GameSkillPaths>().SequenceEqual(new[] { profile }) &&
                currentPreloads.OfType<SGD_Settings>().SequenceEqual(profile.mccSettings ? new[] { profile.mccSettings } : Array.Empty<SGD_Settings>()))) return;
            var preloaded = currentPreloads.Where(o => !(o is GameSkillPaths)).ToList();
            if (profile)
            {
                EditorBuildSettings.AddConfigObject(GameSkillPaths.SettingsKey, profile, true);
                preloaded.RemoveAll(o => o is SGD_Settings);
                if (profile.mccSettings)
                {
                    EditorBuildSettings.AddConfigObject(SGD_Settings.CONFIG_NAME, profile.mccSettings, true);
                    preloaded.Add(profile.mccSettings);
                }
                else EditorBuildSettings.RemoveConfigObject(SGD_Settings.CONFIG_NAME);
                preloaded.Add(profile);
            }
            else EditorBuildSettings.RemoveConfigObject(GameSkillPaths.SettingsKey);
            PlayerSettings.SetPreloadedAssets(preloaded.ToArray());
            ConfigurationChanged?.Invoke();
            if (profile && previousData != profile.mccSettings) EditorUtility.RequestScriptReload();
        }

        [MenuItem("Assets/Create/Soft Kitty/游戏技能路径总配置")]
        internal static void NewProjectConfiguration()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            string folder = AssetDatabase.GetAssetPath(Selection.activeObject);
            if (!string.IsNullOrEmpty(folder) && !AssetDatabase.IsValidFolder(folder)) folder = Path.GetDirectoryName(folder);
            if (string.IsNullOrEmpty(folder)) folder = "Assets";
            string path = EditorUtility.SaveFilePanelInProject("新建并绑定游戏技能路径总配置", "游戏技能路径总配置", "asset", "选择游戏内容目录。保存后使用新配置。", folder);
            if (string.IsNullOrEmpty(path)) return;
            var profile = CreateProjectConfiguration(path);
            Selection.activeObject = profile;
            EditorUtility.OpenPropertyEditor(profile);
        }

        internal static GameSkillPaths CreateProjectConfiguration(string path, bool configureManually = true)
        {
            string folder = Path.GetDirectoryName(path)?.Replace('\\', '/');
            if (!AssetDatabase.IsValidFolder(folder)) throw new ArgumentException("请选择已存在的游戏内容目录。", nameof(path));
            var profile = ScriptableObject.CreateInstance<GameSkillPaths>();
            profile.contentFolder = AssetDatabase.LoadAssetAtPath<DefaultAsset>(folder);
            profile.gameName = Path.GetFileName(folder);
            if (configureManually)
            {
                profile.skillFolder = profile.roleFolder = profile.formulaFolder = profile.artFolder = profile.contentFolder;
                EditorBuildSettings.TryGetConfigObject(SGD_Settings.CONFIG_NAME, out profile.mccSettings);
            }
            path = AssetDatabase.GenerateUniqueAssetPath(path);
            AssetDatabase.CreateAsset(profile, path);
            if (!AssetDatabase.Contains(profile)) throw new InvalidOperationException("总配置创建失败，请检查保存目录。");
            if (!configureManually) return profile;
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
                serializedObject.Update();
                var tagLibrary = serializedObject.FindProperty(nameof(GameSkillPaths.tags));
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.PropertyField(tagLibrary, new GUIContent("Unit Tag 标签库", "拖入已有 Tag Asset，角色、选目标和碰撞筛选共用这份库。"));
                    if (!tagLibrary.objectReferenceValue && GUILayout.Button("新建标签库", GUILayout.ExpandWidth(false)))
                    {
                        serializedObject.ApplyModifiedProperties();
                        GameplayTagEditor.CreateLibrary(profile);
                        serializedObject.Update();
                    }
                }
                DrawPropertiesExcluding(serializedObject, "m_Script", nameof(GameSkillPaths.tags));
                if (serializedObject.ApplyModifiedProperties()) AssetDatabase.SaveAssetIfDirty(profile);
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
                string path = current ? AssetDatabase.GetAssetPath(current) : "拖入本工程的游戏技能路径总配置";
                GUILayout.Label(new GUIContent("游戏技能路径总配置", path), EditorStyles.miniLabel, GUILayout.ExpandWidth(false));
                var profile = (GameSkillPaths)EditorGUILayout.ObjectField(current, typeof(GameSkillPaths), false,
                    GUILayout.Width(270), GUILayout.Height(EditorGUIUtility.singleLineHeight));
                if (profile != current) GameSkillContentEditor.Activate(profile);
                if (GUILayout.Button(new GUIContent("新建配置", "创建并绑定新的总配置和标签库"), EditorStyles.toolbarButton, GUILayout.Width(70)))
                    GameSkillContentEditor.NewProjectConfiguration();
                if (current)
                {
                    if (GUILayout.Button(new GUIContent("查看配置", path), EditorStyles.toolbarButton, GUILayout.Width(70))) EditorUtility.OpenPropertyEditor(current);
                    var link = new GUIContent(path, "在 Project 中定位 " + path);
                    Rect remaining = EditorGUILayout.GetControlRect(false, EditorGUIUtility.singleLineHeight);
                    if (remaining.width >= EditorStyles.linkLabel.CalcSize(link).x && GUI.Button(remaining, link, EditorStyles.linkLabel))
                        EditorGUIUtility.PingObject(current);
                }
            }
        }
    }
}
