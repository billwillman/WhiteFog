using System;
using System.Linq;
using Taco.Gameplay;
using UnityEditor;
using UnityEngine;

namespace SoftKitty
{
    internal static class GameplayTagEditor
    {
        internal static string AssetPath => GameSkillPaths.PathOf(GameplayTagData.Shared);
        internal static GameplayTagData CreateLibrary() => CreateLibrary(GameSkillPaths.Current);

        internal static GameplayTagData CreateLibrary(GameSkillPaths config)
        {
            if (!config) throw new InvalidOperationException("请先在技能工作台绑定本工程的游戏技能路径总配置。");
            if (config.tags) return config.tags;
            string path = GameSkillContentEditor.SaveAssetPath("新建当前游戏的标签库", "GameplayTagData", "asset", "选择游戏内容目录",
                System.IO.Path.GetDirectoryName(AssetDatabase.GetAssetPath(config)));
            return string.IsNullOrEmpty(path) ? null : CreateLibrary(config, path);
        }

        internal static GameplayTagData CreateLibrary(GameSkillPaths config, string path)
        {
            if (config.tags) return config.tags;
            var tags = GameplayTagData.CreateWithMccDefaults();
            AssetDatabase.CreateAsset(tags, AssetDatabase.GenerateUniqueAssetPath(path));
            if (!AssetDatabase.Contains(tags)) throw new InvalidOperationException("标签库创建失败，请检查保存目录。");
            Undo.RecordObject(config, "绑定游戏标签库");
            config.tags = tags;
            EditorUtility.SetDirty(config);
            AssetDatabase.SaveAssetIfDirty(config);
            return tags;
        }

        internal static string Label(string id)
        {
            var item = GameplayTagData.Shared?.Find(id);
            return item == null ? (string.IsNullOrEmpty(id) ? "选择 Tag…" : "缺失 Tag · " + id)
                : string.IsNullOrEmpty(item.Description) ? item.Name : item.Name + " · " + item.Description;
        }

        private const string PickedCommandName = "SoftKitty_UnitTagPicked";
        private static readonly int PickerControlHint = "SoftKitty_UnitTagField".GetHashCode();
        private static int pendingControlId;
        private static string pendingPickedGuid;
        private static bool hasPendingPick;

        internal static void FieldAsync(Rect rect, string id, string unregistered, System.Action<string> onPicked)
        {
            if (!EditorGUI.DropdownButton(rect, new GUIContent(unregistered ?? Label(id), "从当前游戏的共享标签库选择，可在选择器中新建标签。"), FocusType.Keyboard))
                return;
            var hostWindow = EditorWindow.focusedWindow ?? EditorWindow.mouseOverWindow;
            string currentId = id;
            EditorApplication.delayCall += () =>
            {
                string next = ShowModalPicker(currentId);
                if (next != currentId)
                {
                    onPicked?.Invoke(next);
                }
                if (hostWindow) hostWindow.Repaint();
            };
        }

        internal static string Field(Rect rect, string id, string unregistered = null)
        {
            int controlId = GUIUtility.GetControlID(PickerControlHint, FocusType.Keyboard, rect);
            var evt = Event.current;
            if (hasPendingPick && pendingControlId == controlId && evt.type == EventType.ExecuteCommand && evt.commandName == PickedCommandName)
            {
                hasPendingPick = false;
                pendingControlId = 0;
                string picked = pendingPickedGuid;
                pendingPickedGuid = null;
                evt.Use();
                if (picked != id) GUI.changed = true;
                return picked;
            }
            if (!EditorGUI.DropdownButton(rect, new GUIContent(unregistered ?? Label(id), "从当前游戏的共享标签库选择，可在选择器中新建标签。"), FocusType.Keyboard))
                return id;
            var hostWindow = EditorWindow.focusedWindow ?? EditorWindow.mouseOverWindow;
            string currentId = id;
            EditorApplication.delayCall += () =>
            {
                string next = ShowModalPicker(currentId);
                if (next != currentId && hostWindow)
                {
                    pendingControlId = controlId;
                    pendingPickedGuid = next;
                    hasPendingPick = true;
                    hostWindow.SendEvent(EditorGUIUtility.CommandEvent(PickedCommandName));
                }
                if (hostWindow) hostWindow.Repaint();
            };
            return id;
        }

        private static string ShowModalPicker(string initialId)
        {
            var picker = ScriptableObject.CreateInstance<UnitTagPicker>();
            picker.titleContent = new GUIContent("选择 Unit Tag");
            picker.minSize = new Vector2(350, 320);
            picker.result = initialId;
            picker.ShowModalUtility();
            return picker.result;
        }

        internal static string Field(string id)
        {
            using (new SkillFieldHelp.Row("Tag", "选择共享标签库中的定义。改名或移动后仍引用同一个 Tag。"))
                return Field(EditorGUI.PrefixLabel(EditorGUILayout.GetControlRect(), new GUIContent("Tag")), id);
        }

        internal static string NativeFilter(string label, string key)
        {
            var library = GameplayTagData.Shared;
            var current = library ? library.FromStorage(key) : null;
            using (new EditorGUILayout.HorizontalScope())
            {
                var rect = EditorGUI.PrefixLabel(EditorGUILayout.GetControlRect(), new GUIContent(label, "MCC 精确匹配此标签。"));
                string selected = Field(rect, current?.Guid, current == null && !string.IsNullOrEmpty(key) ? key : null);
                if (GUILayout.Button("清空", GUILayout.Width(44))) return "";
                return selected != current?.Guid && library && library.Find(selected) is GameplayTagInfo tag ? tag.StorageKey : key;
            }
        }

        internal static void Edit(GameplayTagData library, string undo, System.Action edit)
        {
            Undo.RecordObject(library, undo);
            edit();
            EditorUtility.SetDirty(library);
            AssetDatabase.SaveAssetIfDirty(library);
        }
    }

    [CustomEditor(typeof(GameplayTagData))]
    internal sealed class GameplayTagLibraryInspector : Editor
    {
        public override void OnInspectorGUI()
        {
            EditorGUILayout.LabelField("标签定义", ((GameplayTagData)target).Definitions.Count + " 项");
            if (GUILayout.Button("在技能工作台中编辑共享标签库")) SkillWorkbench.OpenTagLibrary();
        }
    }

    internal sealed class UnitTagPicker : EditorWindow
    {
        internal string result;
        private string search = "", error;
        private Vector2 scroll;

        private void OnGUI()
        {
            var library = GameplayTagData.Shared;
            if (!string.IsNullOrEmpty(error)) EditorGUILayout.HelpBox(error, MessageType.Warning);
            if (!library)
            {
                if (GUILayout.Button("创建共享 Tag Asset"))
                    try { GameplayTagEditor.CreateLibrary(); error = null; } catch (Exception ex) { error = ex.Message; }
                return;
            }
            search = EditorGUILayout.TextField("搜索 / 新标签完整路径", search);
            bool shouldClose = false;
            scroll = EditorGUILayout.BeginScrollView(scroll);
            foreach (var tag in library.Definitions.OrderBy(t => t.Name, StringComparer.Ordinal))
            {
                string label = GameplayTagEditor.Label(tag.Guid);
                if (label.IndexOf(search, StringComparison.OrdinalIgnoreCase) < 0) continue;
                if (GUILayout.Button(label, EditorStyles.miniButton)) { result = tag.Guid; shouldClose = true; break; }
            }
            EditorGUILayout.EndScrollView();
            string path = search.Trim();
            using (new EditorGUI.DisabledScope(!GameplayTagData.ValidPath(path) || library.Definitions.Any(t => t.Name == path)))
                if (GUILayout.Button("新建并选中 Tag"))
                {
                    GameplayTagEditor.Edit(library, "创建 Tag", () => result = library.AddPath(path).Guid);
                    shouldClose = true;
                }
            if (shouldClose) Close();
        }
    }

    [CustomPropertyDrawer(typeof(UnitTagQuery))]
    internal sealed class UnitTagQueryDrawer : PropertyDrawer
    {
        public override float GetPropertyHeight(SerializedProperty property, GUIContent label) =>
            3 * EditorGUIUtility.singleLineHeight + 2 * EditorGUIUtility.standardVerticalSpacing;

        public override void OnGUI(Rect rect, SerializedProperty property, GUIContent label)
        {
            rect.height = EditorGUIUtility.singleLineHeight;
            float step = rect.height + EditorGUIUtility.standardVerticalSpacing;
            var id = property.FindPropertyRelative("guid");
            id.stringValue = GameplayTagEditor.Field(EditorGUI.PrefixLabel(rect, new GUIContent("候选 Unit 的 Tag")), id.stringValue);
            rect.y += step;
            var exclude = property.FindPropertyRelative("exclude");
            exclude.boolValue = EditorGUI.Popup(rect, "判断", exclude.boolValue ? 1 : 0, new[] { "包含", "不包含" }) == 1;
            rect.y += step;
            var children = property.FindPropertyRelative("includeChildren");
            children.boolValue = EditorGUI.Toggle(rect, "包含子标签", children.boolValue);
        }
    }
}
