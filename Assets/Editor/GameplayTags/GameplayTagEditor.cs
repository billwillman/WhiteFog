using System;
using System.Linq;
using Taco.Gameplay;
using UnityEditor;
using UnityEngine;

namespace SoftKitty
{
    internal static class GameplayTagEditor
    {
        internal const string AssetPath = "Assets/WhiteFog/Skills/Resources/GameplayTagData.asset";
        internal static GameplayTagData CreateLibrary()
        {
            var existing = GameplayTagData.Shared;
            if (existing) return existing;
            // Reuse a moved library so existing node GUIDs continue to resolve.
            var matches = AssetDatabase.FindAssets("t:GameplayTagData");
            if (matches.Length > 1) throw new InvalidOperationException("存在多份标签库，请先将要使用的库移回 " + AssetPath);
            if (AssetDatabase.LoadMainAssetAtPath(AssetPath)) throw new InvalidOperationException("标签库路径已被其他资源占用。");
            if (matches.Length == 1)
            {
                string error = AssetDatabase.MoveAsset(AssetDatabase.GUIDToAssetPath(matches[0]), AssetPath);
                if (!string.IsNullOrEmpty(error)) throw new InvalidOperationException(error);
            }
            else AssetDatabase.CreateAsset(ScriptableObject.CreateInstance<GameplayTagData>(), AssetPath);
            return AssetDatabase.LoadAssetAtPath<GameplayTagData>(AssetPath);
        }

        internal static string Label(string id)
        {
            var item = GameplayTagData.Shared?.Find(id);
            return item == null ? (string.IsNullOrEmpty(id) ? "选择 Tag…" : "缺失 Tag · " + id)
                : string.IsNullOrEmpty(item.Description) ? item.Name : item.Name + " · " + item.Description;
        }

        internal static string Field(Rect rect, string id, string unregistered = null)
        {
            if (!EditorGUI.DropdownButton(rect, new GUIContent(unregistered ?? Label(id), "从全工程共享标签库选择，可在选择器中新建标签。"), FocusType.Keyboard)) return id;
            var picker = ScriptableObject.CreateInstance<UnitTagPicker>();
            picker.titleContent = new GUIContent("选择 Unit Tag");
            picker.minSize = new Vector2(350, 320);
            picker.result = id;
            picker.ShowModalUtility();
            string next = picker.result;
            if (next != id) GUI.changed = true;
            return next;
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
            scroll = EditorGUILayout.BeginScrollView(scroll);
            foreach (var tag in library.Definitions.OrderBy(t => t.Name, StringComparer.Ordinal))
            {
                string label = GameplayTagEditor.Label(tag.Guid);
                if (label.IndexOf(search, StringComparison.OrdinalIgnoreCase) < 0) continue;
                if (GUILayout.Button(label, EditorStyles.miniButton)) { result = tag.Guid; Close(); break; }
            }
            EditorGUILayout.EndScrollView();
            string path = search.Trim();
            using (new EditorGUI.DisabledScope(!GameplayTagData.ValidPath(path) || library.Definitions.Any(t => t.Name == path)))
                if (GUILayout.Button("新建并选中 Tag"))
                {
                    GameplayTagEditor.Edit(library, "创建 Tag", () => result = library.AddPath(path).Guid);
                    Close();
                }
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
