using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace SoftKitty
{
    internal static class GameSkillContentEditor
    {
        internal static event System.Action ConfigurationChanged;

        internal static bool IsResourcePath(string path) =>
            path != null && path.StartsWith("Assets/Resources/", StringComparison.Ordinal) &&
            !path.Contains("/../") && !path.Contains("/./") && !path.Contains('\\');

        internal static string SaveAssetPath(string title, string name, string extension, string message, string folder = null)
        {
            const string root = "Assets/Resources";
            if (!AssetDatabase.IsValidFolder(root)) AssetDatabase.CreateFolder("Assets", "Resources");
            if (!IsResourcePath(folder) || !AssetDatabase.IsValidFolder(folder))
                folder = GameSkillPaths.PathOf(GameSkillPaths.Current?.skillFolder);
            if (!IsResourcePath(folder) || !AssetDatabase.IsValidFolder(folder)) folder = root;
            string path = EditorUtility.SaveFilePanelInProject(title, name, extension, message, folder);
            if (string.IsNullOrEmpty(path) || IsResourcePath(path)) return path;
            EditorUtility.DisplayDialog(title, "技能资产必须保存在 Assets/Resources/ 下。", "确定");
            return null;
        }

        [InitializeOnLoadMethod]
        private static void Initialize()
        {
            if (AssetDatabase.IsAssetImportWorkerProcess()) return;
            EditorApplication.delayCall += SyncRegisteredConfiguration;
            EditorApplication.projectChanged += SyncCharacterTable;
        }

        private static void SyncCharacterTable()
        {
            if (!EditorApplication.isPlayingOrWillChangePlaymode && GameSkillPaths.Current)
                GameSkillPaths.Current.SyncCharacters();
        }

        private const string SharedNsLibLoaderPrefabPath = "Assets/Resources/逻辑资源/Common/NsLibSkillAssetLoader.prefab";
        private const string BindNsLibLoaderMenu = "Tools/技能工作台/SGD_Settings 一键设置 NsLibSkillAssetLoader";

        [MenuItem(BindNsLibLoaderMenu, false, 1)]
        internal static void BindNsLibSkillAssetLoaderMenu()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                EditorUtility.DisplayDialog("一键设置 NsLibSkillAssetLoader", "请先退出 Play 模式再执行设置。", "确定");
                return;
            }
            BindAllSgdSettingsToNsLibLoader(showDialog: !Application.isBatchMode);
        }

        [MenuItem(BindNsLibLoaderMenu, true)]
        private static bool CanBindNsLibSkillAssetLoaderMenu() => !EditorApplication.isPlayingOrWillChangePlaymode;

        internal static NsLibSkillAssetLoader ResolveOrCreateNsLibLoaderPrefab()
        {
            var loaderPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(SharedNsLibLoaderPrefabPath);
            var nsLoader = loaderPrefab ? loaderPrefab.GetComponent<NsLibSkillAssetLoader>() : null;
            if (nsLoader) return nsLoader;

            foreach (string guid in AssetDatabase.FindAssets("t:Prefab", new[] { "Assets/Resources" }))
            {
                string candidatePath = AssetDatabase.GUIDToAssetPath(guid);
                var candidateGo = AssetDatabase.LoadAssetAtPath<GameObject>(candidatePath);
                if (candidateGo && candidateGo.TryGetComponent<NsLibSkillAssetLoader>(out nsLoader))
                    return nsLoader;
            }

            string dir = Path.GetDirectoryName(SharedNsLibLoaderPrefabPath)?.Replace('\\', '/') ?? "Assets/Resources/逻辑资源/Common";
            string[] parts = dir.Split('/');
            string current = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                string next = current + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next))
                    AssetDatabase.CreateFolder(current, parts[i]);
                current = next;
            }

            var temp = new GameObject("NsLibSkillAssetLoader", typeof(NsLibSkillAssetLoader));
            try
            {
                var created = PrefabUtility.SaveAsPrefabAsset(temp, SharedNsLibLoaderPrefabPath);
                return created ? created.GetComponent<NsLibSkillAssetLoader>() : null;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(temp);
            }
        }

        internal static bool BindNsLibLoaderToSettings(SGD_Settings settings, bool saveImmediately = true)
        {
            if (!settings) return false;
            var nsLoader = ResolveOrCreateNsLibLoaderPrefab();
            if (!nsLoader)
                throw new InvalidOperationException("无法定位或创建 NsLibSkillAssetLoader.prefab：" + SharedNsLibLoaderPrefabPath);
            if (settings.CustomLoader == nsLoader)
                return false;
            Undo.RecordObject(settings, "SGD_Settings 绑定 NsLibSkillAssetLoader");
            settings.CustomLoader = nsLoader;
            EditorUtility.SetDirty(settings);
            if (saveImmediately && !EditorApplication.isUpdating)
                AssetDatabase.SaveAssetIfDirty(settings);
            return true;
        }

        internal static int BindAllSgdSettingsToNsLibLoader(bool showDialog = false)
        {
            var nsLoader = ResolveOrCreateNsLibLoaderPrefab();
            if (!nsLoader)
                throw new InvalidOperationException("无法定位或创建 NsLibSkillAssetLoader.prefab：" + SharedNsLibLoaderPrefabPath);

            var allSettings = new List<SGD_Settings>();
            void Collect(SGD_Settings s)
            {
                if (s && !allSettings.Contains(s))
                    allSettings.Add(s);
            }

            var profile = GameSkillPaths.Current;
            Collect(profile ? profile.mccSettings : null);
            if (EditorBuildSettings.TryGetConfigObject(SGD_Settings.CONFIG_NAME, out SGD_Settings registered))
                Collect(registered);
            foreach (string guid in AssetDatabase.FindAssets("t:SGD_Settings", new[] { "Assets" }))
                Collect(AssetDatabase.LoadAssetAtPath<SGD_Settings>(AssetDatabase.GUIDToAssetPath(guid)));

            if (allSettings.Count == 0)
            {
                const string missingMsg = "工程内未找到任何 SGD_Settings 资产，请先运行「Tools/技能工作台/一键搭建技能环境」。";
                Debug.LogWarning(missingMsg);
                if (showDialog) EditorUtility.DisplayDialog("一键设置 NsLibSkillAssetLoader", missingMsg, "确定");
                return 0;
            }

            int changed = 0;
            var paths = new List<string>();
            foreach (var s in allSettings)
            {
                if (s.CustomLoader != nsLoader)
                {
                    Undo.RecordObject(s, "SGD_Settings 一键设置 NsLibSkillAssetLoader");
                    s.CustomLoader = nsLoader;
                    EditorUtility.SetDirty(s);
                    changed++;
                }
                AssetDatabase.SaveAssetIfDirty(s);
                paths.Add(AssetDatabase.GetAssetPath(s));
            }

            if (profile)
                SyncBuildPreloadedAssets(profile);
            else if (allSettings[0])
                EditorBuildSettings.AddConfigObject(SGD_Settings.CONFIG_NAME, allSettings[0], true);

            AssetDatabase.SaveAssets();

            var primary = (profile && profile.mccSettings) ? profile.mccSettings : allSettings[0];
            if (primary && !Application.isBatchMode)
            {
                Selection.activeObject = primary;
                EditorGUIUtility.PingObject(primary);
            }

            string loaderPath = AssetDatabase.GetAssetPath(nsLoader.gameObject);
            string summary = $"已将 {allSettings.Count} 份 SGD_Settings（本次更新 {changed} 份）绑定到新版加载器：\n{loaderPath}\n\n已同步配置列表：\n- " +
                             string.Join("\n- ", paths);
            Debug.Log("[技能工作台] " + summary);
            if (showDialog)
                EditorUtility.DisplayDialog("SGD_Settings 加载器设置完成", summary, "确定");
            return changed;
        }

        internal static void EnsureNsLibCustomLoader(SGD_Settings settings)
        {
            if (!settings) return;
#pragma warning disable CS0618
            if (settings.CustomLoader && settings.CustomLoader.GetType() != typeof(AssetLoader))
                return;
#pragma warning restore CS0618
            BindNsLibLoaderToSettings(settings, saveImmediately: true);
        }

        private static void SyncRegisteredConfiguration()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            var current = GameSkillPaths.Current;
            if (!current) return;
            current.SyncCharacters();
            EnsureNsLibCustomLoader(current.mccSettings);
            EditorBuildSettings.TryGetConfigObject(SGD_Settings.CONFIG_NAME, out SGD_Settings registered);
            if (registered != current.mccSettings || !HasMatchingPreloadedAssets(current)) Activate(current);
        }

        internal static bool HasMatchingPreloadedAssets(GameSkillPaths profile)
        {
            var currentPreloads = PlayerSettings.GetPreloadedAssets();
            if (!profile) return !currentPreloads.OfType<GameSkillPaths>().Any();
            return currentPreloads.OfType<GameSkillPaths>().SequenceEqual(new[] { profile }) &&
                currentPreloads.OfType<SGD_Settings>().SequenceEqual(profile.mccSettings ? new[] { profile.mccSettings } : Array.Empty<SGD_Settings>());
        }

        internal static void SyncBuildPreloadedAssets(GameSkillPaths profile)
        {
            if (!profile) return;
            profile.SyncCharacters();
            EditorBuildSettings.AddConfigObject(GameSkillPaths.SettingsKey, profile, true);
            var preloaded = PlayerSettings.GetPreloadedAssets().Where(o => !(o is GameSkillPaths) && !(o is SGD_Settings)).ToList();
            if (profile.mccSettings)
            {
                EnsureNsLibCustomLoader(profile.mccSettings);
                EditorBuildSettings.AddConfigObject(SGD_Settings.CONFIG_NAME, profile.mccSettings, true);
                preloaded.Add(profile.mccSettings);
            }
            else EditorBuildSettings.RemoveConfigObject(SGD_Settings.CONFIG_NAME);
            preloaded.Add(profile);
            PlayerSettings.SetPreloadedAssets(preloaded.ToArray());
        }

        internal static void Activate(GameSkillPaths profile)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            var previous = GameSkillPaths.Current;
            EditorBuildSettings.TryGetConfigObject(SGD_Settings.CONFIG_NAME, out SGD_Settings previousData);
            if (previous == profile && (!profile || previousData == profile.mccSettings) && HasMatchingPreloadedAssets(profile)) return;
            var preloaded = PlayerSettings.GetPreloadedAssets().Where(o => !(o is GameSkillPaths)).ToList();
            if (profile)
            {
                profile.SyncCharacters();
                EditorBuildSettings.AddConfigObject(GameSkillPaths.SettingsKey, profile, true);
                preloaded.RemoveAll(o => o is SGD_Settings);
                if (profile.mccSettings)
                {
                    EnsureNsLibCustomLoader(profile.mccSettings);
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
            string path = SaveAssetPath("新建并绑定游戏技能路径总配置", "游戏技能路径总配置", "asset", "选择游戏内容目录。保存后使用新配置。", folder);
            if (string.IsNullOrEmpty(path)) return;
            var profile = CreateProjectConfiguration(path);
            Selection.activeObject = profile;
            EditorUtility.OpenPropertyEditor(profile);
        }

        internal static GameSkillPaths CreateProjectConfiguration(string path, bool configureManually = true)
        {
            string folder = Path.GetDirectoryName(path)?.Replace('\\', '/');
            if (!IsResourcePath(path) || !AssetDatabase.IsValidFolder(folder)) throw new ArgumentException("请选择已存在的游戏内容目录。", nameof(path));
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
        private static readonly Dictionary<Type, (FieldInfo field, GUIContent label)[]> Fields = new();

        // Author a skill in the library, then use the workbench's two-actor quick preview.
        private static readonly HashSet<string> QuickPreviewRequirements = new()
        {
            nameof(GameSkillPaths.mccSettings), nameof(GameSkillPaths.skillFolder), nameof(GameSkillPaths.previewScene),
            nameof(GameSkillPaths.friendlyUid), nameof(GameSkillPaths.enemyUid)
        };

        private static (FieldInfo field, GUIContent label)[] Labels(Type type)
        {
            if (!Fields.TryGetValue(type, out var labels))
            {
                labels = type.GetFields(BindingFlags.Instance | BindingFlags.Public)
                    .Select(field =>
                    {
                        string name = field.GetCustomAttribute<InspectorNameAttribute>()?.displayName ?? field.Name;
                        bool required = type == typeof(GameSkillPaths) && QuickPreviewRequirements.Contains(field.Name);
                        return (field, new GUIContent(name + (required ? " (必填)" : " (选填)"), field.GetCustomAttribute<TooltipAttribute>()?.tooltip));
                    }).ToArray();
                Fields.Add(type, labels);
            }
            return labels;
        }

        public override void OnInspectorGUI()
        {
            var profile = (GameSkillPaths)target;
            var previous = profile.mccSettings;
            EditorGUILayout.HelpBox("标记按「从技能库制作一招，再用快速试放」显示。一键搭建会填好五项必填配置。只在 Unity 试放时，网页导出和角色 GLB 都可留空。", MessageType.Info);
            using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode))
            {
                serializedObject.Update();
                var fields = Labels(typeof(GameSkillPaths));
                var tag = fields.First(entry => entry.field.Name == nameof(GameSkillPaths.tags));
                DrawField(serializedObject.FindProperty(tag.field.Name), tag.field.FieldType, tag.label);
                if (!profile.tags && GUILayout.Button("新建标签库"))
                {
                    serializedObject.ApplyModifiedProperties();
                    GameplayTagEditor.CreateLibrary(profile);
                    serializedObject.Update();
                }
                foreach (var entry in fields)
                    if (entry.field != tag.field)
                        DrawField(serializedObject.FindProperty(entry.field.Name), entry.field.FieldType, entry.label);
                if (serializedObject.ApplyModifiedProperties()) AssetDatabase.SaveAssetIfDirty(profile);
                if (profile == GameSkillPaths.Current && previous != profile.mccSettings)
                    GameSkillContentEditor.Activate(profile);
            }
        }

        private static void DrawField(SerializedProperty property, Type type, GUIContent label, SerializedProperty list = null, int index = -1)
        {
            if (property.propertyType != SerializedPropertyType.Generic)
            {
                float height = EditorGUI.GetPropertyHeight(property, label, false);
                var line = EditorGUILayout.GetControlRect(true, height);
                var button = new Rect(line.xMax - 22, line.yMax - EditorGUIUtility.singleLineHeight, 22, EditorGUIUtility.singleLineHeight);
                line.xMax = button.xMin - 3;
                if (list != null)
                {
                    var menu = new Rect(line.xMax - 42, button.y, 42, button.height);
                    line.xMax = menu.xMin - 3;
                    DrawItemMenu(menu, list, index);
                }
                EditorGUI.PropertyField(line, property, label, false);
                SkillFieldHelp.Button(button, label.text, label.tooltip);
                return;
            }
            using (new SkillFieldHelp.Row(label.text, label.tooltip))
            {
                property.isExpanded = EditorGUILayout.Foldout(property.isExpanded, label, true);
                if (list != null) DrawItemMenu(GUILayoutUtility.GetRect(42, EditorGUIUtility.singleLineHeight, GUILayout.Width(42)), list, index);
            }
            if (!property.isExpanded) return;
            using (new EditorGUI.IndentLevelScope())
            {
                if (type.IsArray) DrawList(property, type.GetElementType(), label);
                else foreach (var entry in Labels(type))
                    DrawField(property.FindPropertyRelative(entry.field.Name), entry.field.FieldType, entry.label);
            }
        }

        private static void DrawList(SerializedProperty list, Type elementType, GUIContent label)
        {
            using (new SkillFieldHelp.Row(label.text + "数量", "填写列表项数。增加数量可继续填写，减少数量会移除末尾的项。"))
            {
                int count = Mathf.Max(0, EditorGUILayout.DelayedIntField("数量 (选填)", list.arraySize));
                if (count != list.arraySize) list.arraySize = count;
            }
            for (int i = 0; i < list.arraySize; i++)
            {
                var element = list.GetArrayElementAtIndex(i);
                var item = new GUIContent("第 " + (i + 1) + " 项 (选填)", label.tooltip);
                DrawField(element, elementType, item, list, i);
            }
        }

        private static void DrawItemMenu(Rect rect, SerializedProperty list, int index)
        {
            if (!EditorGUI.DropdownButton(rect, new GUIContent("操作"), FocusType.Passive, EditorStyles.miniPullDown)) return;
            var owner = list.serializedObject.targetObject;
            string path = list.propertyPath;
            var menu = new GenericMenu();
            void Add(string title, bool enabled, System.Action<SerializedProperty> apply)
            {
                var name = new GUIContent(title);
                if (!enabled) { menu.AddDisabledItem(name); return; }
                menu.AddItem(name, false, () =>
                {
                    if (!owner) return;
                    using var data = new SerializedObject(owner);
                    var array = data.FindProperty(path);
                    if (array == null || index >= array.arraySize) return;
                    apply(array);
                    if (data.ApplyModifiedProperties()) AssetDatabase.SaveAssetIfDirty(owner);
                });
            }
            Add("上移", index > 0, a => a.MoveArrayElement(index, index - 1));
            Add("下移", index + 1 < list.arraySize, a => a.MoveArrayElement(index, index + 1));
            Add("复制此项", true, a => a.GetArrayElementAtIndex(index).DuplicateCommand());
            Add("移除此项", true, a =>
            {
                var element = a.GetArrayElementAtIndex(index);
                if (element.propertyType == SerializedPropertyType.ObjectReference) element.objectReferenceValue = null;
                a.DeleteArrayElementAtIndex(index);
            });
            menu.DropDown(rect);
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
