using System;
using System.Collections.Generic;
using System.Linq;
using Taco.Gameplay;
using UnityEditor;
using UnityEngine;

namespace SoftKitty
{
    internal static class GameplayTagEditor
    {
        internal const string PickerHelp =
            "【如何选择父子标签（Unit Tag）】\n\n" +
            "标签采用「父标签.子标签」的树形分类结构（例如 Faction 是父标签，Faction.Friendly 和 Faction.Hostile 是它的子标签）：\n\n" +
            "1. 怎么展开/折叠：\n" +
            "   • 点击行最左侧的小三角「▸ / ▾」，只会展开或收起它的下级子标签，不会误选中关窗。\n\n" +
            "2. 父节点和叶子节点都能直接选：\n" +
            "   • 点击右侧标签名称这一整行，无论是上层父标签（如 Faction、Attack）还是最底层的子标签（如 Faction.Friendly），都会立即被选中。\n" +
            "   • 选【父标签】通常代表“这一大类标签全算”（例如封锁或检查一整类状态）；选【子标签】代表“只针对这一个细分标签”。\n\n" +
            "3. 怎么新增或修改标签：\n" +
            "   • 选择器里只负责挑选已有标签，防止配招时手滑建出重复脏标签。\n" +
            "   • 如需新建父标签、子标签或修改中文说明，请点弹窗底部的「前往『标签 Tag』页」统一维护。";

        internal const string TagFieldHelp =
            "【选择共享 Unit Tag】\n\n" +
            "• 这句话干嘛用：从本工程唯一的共享标签库里挑选一个身份或状态标签。底层按稳定的 GUID 保存，以后你在「标签 Tag」页给标签改名或调整父子路径，这里已配好的引用也不会丢。\n\n" +
            "• 父子标签怎么选：\n" +
            "  点击下拉框打开树形选择器后，点左侧小三角「▸ / ▾」可展开子级；无论是上层父标签（如 Faction、Attack）还是下层子标签（如 Faction.Hostile），点名称都能直接选中。";

        internal const string NativeFilterHelp =
            "【MCC 原生精确标签槽位】\n\n" +
            "• 这句话干嘛用：供 MCC 原生旧版「Tag」动作或旧碰撞过滤读取角色身上的标签字符串。\n\n" +
            "• 注意区别（精确匹配 vs 父子匹配）：\n" +
            "  • 此处属于 MCC 原生旧接口，运行时【只认字面完全一致的那一个标签】，不会自动把子标签算进父标签里。\n" +
            "  • 如果你需要“选一个父标签就自动涵盖它底下所有子标签”的父子层级判断，请改用「判断 Unit 标签 (CheckUnitTag)」条件节点或选目标规则里的「候选 Unit 标签判断」。";

        internal const string QueryTagHelp =
            "【候选 Unit 的 Tag —— 要检查角色身上哪个标签】\n\n" +
            "• 这句话干嘛用：检查目标角色当前身上挂着的标签列表（Entity.Tags，包含角色天生自带的固有标签、节点图「修改角色标签」加上的标签，以及技能/Buff/受击激活期间临时挂上的 ActiveTags）。\n\n" +
            "• 父子标签都能选：\n" +
            "  你可以直接选一个大类父标签（比如 Faction 或 State.Control），也可以选具体的细分叶子标签（比如 Faction.Hostile 或 State.Control.Stun）。";

        internal const string QueryExcludeHelp =
            "【判断（包含 / 不包含）】\n\n" +
            "• 包含：候选角色身上【必须有】上面选的标签，才算符合条件。\n" +
            "• 不包含：候选角色身上【绝对不能有】上面选的标签，有就淘汰。\n\n" +
            "• 实战例子：\n" +
            "  想做“只打没处于无敌/霸体状态的敌人”，选标签 State.Immune，判断选「不包含」，再勾上「包含子标签」，就能把挂着任何免疫子标签的敌人都排除掉。";

        internal const string QueryIncludeChildrenHelp =
            "【包含子标签（父子层级匹配开关）】\n\n" +
            "• 勾选（推荐默认）：选了父标签时，角色身上挂着该父标签自己、或者它底下的【任意子孙标签】都算命中！\n" +
            "  例子：标签选父级 Faction，勾选「包含子标签」，那么挂着 Faction.Friendly 或 Faction.Hostile 的角色都会命中。\n\n" +
            "• 不勾选（仅精确匹配）：只有角色身上【一字不差正好挂着当前选中的这一个标签本身】才算命中，挂着它的子标签不算数。";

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

        internal static void FieldAsync(Rect rect, string id, string unregistered, System.Action<string> onPicked,
            string emptySelectionLabel = null)
        {
            if (!EditorGUI.DropdownButton(rect, new GUIContent(unregistered ?? Label(id), "从当前游戏的共享标签库按父子树形结构选择（父节点与子节点均可选）。"), FocusType.Keyboard))
                return;
            var hostWindow = EditorWindow.focusedWindow ?? EditorWindow.mouseOverWindow;
            string currentId = id;
            EditorApplication.delayCall += () =>
            {
                string next = ShowModalPicker(currentId, emptySelectionLabel);
                if (next != currentId)
                {
                    onPicked?.Invoke(next);
                }
                if (hostWindow) hostWindow.Repaint();
            };
        }

        internal static string Field(Rect rect, string id, string unregistered = null, string emptySelectionLabel = null)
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
            if (!EditorGUI.DropdownButton(rect, new GUIContent(unregistered ?? Label(id), "从当前游戏的共享标签库按父子树形结构选择（父节点与子节点均可选）。"), FocusType.Keyboard))
                return id;
            var hostWindow = EditorWindow.focusedWindow ?? EditorWindow.mouseOverWindow;
            string currentId = id;
            EditorApplication.delayCall += () =>
            {
                string next = ShowModalPicker(currentId, emptySelectionLabel);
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

        private static string ShowModalPicker(string initialId, string emptySelectionLabel = null)
        {
            var picker = ScriptableObject.CreateInstance<UnitTagPicker>();
            picker.titleContent = new GUIContent("选择 Unit Tag");
            picker.minSize = new Vector2(400, 360);
            picker.result = initialId;
            picker.emptyOptionLabel = emptySelectionLabel;
            picker.ShowModalUtility();
            return picker.result;
        }

        internal static string Field(string id) => Field("Tag", id, TagFieldHelp);

        internal static string Field(string label, string id, string helpText, string unregistered = null, string emptySelectionLabel = null)
        {
            using (new SkillFieldHelp.Row(label, helpText))
            {
                var rect = EditorGUI.PrefixLabel(EditorGUILayout.GetControlRect(), new GUIContent(label));
                return Field(rect, id, unregistered, emptySelectionLabel);
            }
        }

        internal static string NativeFilter(string label, string key)
        {
            var library = GameplayTagData.Shared;
            var current = library ? library.FromStorage(key) : null;
            using (new EditorGUILayout.HorizontalScope())
            {
                var rect = EditorGUI.PrefixLabel(EditorGUILayout.GetControlRect(), new GUIContent(label, "MCC 精确匹配此标签。"));
                string selected = Field(rect, current?.Guid, current == null && !string.IsNullOrEmpty(key) ? key : null);
                bool cleared = GUILayout.Button("清空", GUILayout.Width(44));
                SkillFieldHelp.Button(label, NativeFilterHelp);
                if (cleared) return "";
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
        internal readonly struct PickerRow
        {
            public readonly GameplayTagInfo Tag;
            public readonly int Depth;
            public readonly bool HasChildren;
            public readonly bool IsExpanded;
            public readonly string ShortLabel;

            public PickerRow(GameplayTagInfo tag, int depth, bool hasChildren, bool isExpanded, string shortLabel)
            {
                Tag = tag;
                Depth = depth;
                HasChildren = hasChildren;
                IsExpanded = isExpanded;
                ShortLabel = shortLabel;
            }
        }

        internal string result;
        internal string emptyOptionLabel;
        private string search = "";
        private Vector2 scroll;
        private readonly HashSet<string> foldedParents = new HashSet<string>(StringComparer.Ordinal);
        private GUIStyle rowTitleStyle;
        private GUIStyle rowPathStyle;
        private bool stylesDarkSkin;

        internal static List<PickerRow> BuildVisibleTreeRows(
            GameplayTagData library,
            string rawSearch,
            ISet<string> foldedParentNames)
        {
            var rows = new List<PickerRow>();
            if (!library || library.Definitions == null || library.Definitions.Count == 0)
                return rows;

            var sorted = library.Definitions
                .Where(t => t != null && !string.IsNullOrEmpty(t.Name))
                .OrderBy(t => t.Name, StringComparer.Ordinal)
                .ToArray();

            string keyword = string.IsNullOrWhiteSpace(rawSearch) ? "" : rawSearch.Trim();
            bool searching = keyword.Length > 0;

            HashSet<string> searchVisibleNames = null;
            if (searching)
            {
                searchVisibleNames = new HashSet<string>(StringComparer.Ordinal);
                for (int i = 0; i < sorted.Length; i++)
                {
                    var t = sorted[i];
                    bool hit = t.Name.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0 ||
                               (!string.IsNullOrEmpty(t.Description) &&
                                t.Description.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0);
                    if (!hit) continue;

                    // Include the matching node AND every ancestor prefix so the parent-child tree context is visible & selectable.
                    string prefix = "";
                    string[] segs = t.Name.Split('.');
                    for (int s = 0; s < segs.Length; s++)
                    {
                        prefix = s == 0 ? segs[0] : prefix + "." + segs[s];
                        searchVisibleNames.Add(prefix);
                    }
                }
            }

            for (int i = 0; i < sorted.Length; i++)
            {
                var tag = sorted[i];
                if (searching)
                {
                    if (!searchVisibleNames.Contains(tag.Name)) continue;
                }
                else if (foldedParentNames != null &&
                         foldedParentNames.Any(parent => tag.Name.StartsWith(parent + ".", StringComparison.Ordinal)))
                {
                    continue;
                }

                string[] parts = tag.Name.Split('.');
                int depth = parts.Length - 1;
                string childPrefix = tag.Name + ".";
                bool hasChildren = false;
                for (int j = i + 1; j < sorted.Length; j++)
                {
                    if (sorted[j].Name.StartsWith(childPrefix, StringComparison.Ordinal))
                    {
                        if (!searching || searchVisibleNames.Contains(sorted[j].Name))
                        {
                            hasChildren = true;
                            break;
                        }
                    }
                    else break;
                }

                bool isExpanded = searching || foldedParentNames == null || !foldedParentNames.Contains(tag.Name);
                string shortName = parts[parts.Length - 1];
                string shortLabel = string.IsNullOrEmpty(tag.Description)
                    ? shortName
                    : shortName + " · " + tag.Description;

                rows.Add(new PickerRow(tag, depth, hasChildren, isExpanded, shortLabel));
            }

            return rows;
        }

        private void EnsureStyles()
        {
            bool dark = EditorGUIUtility.isProSkin;
            if (rowTitleStyle != null && stylesDarkSkin == dark) return;
            stylesDarkSkin = dark;

            rowTitleStyle = new GUIStyle(EditorStyles.label)
            {
                alignment = TextAnchor.MiddleLeft,
                clipping = TextClipping.Clip
            };
            rowTitleStyle.normal.textColor = dark ? new Color(.94f, .94f, .94f) : new Color(.12f, .12f, .12f);

            rowPathStyle = new GUIStyle(EditorStyles.miniLabel)
            {
                alignment = TextAnchor.MiddleRight,
                clipping = TextClipping.Clip
            };
            rowPathStyle.normal.textColor = dark ? new Color(.65f, .68f, .72f) : new Color(.40f, .42f, .45f);
        }

        private void OnGUI()
        {
            EnsureStyles();
            var library = GameplayTagData.Shared;
            if (!library)
            {
                EditorGUILayout.Space(6);
                EditorGUILayout.HelpBox("当前工程尚未绑定共享标签库。标签的新增与层级定义统一在技能工作台「标签 Tag」页维护。", MessageType.Info);
                if (GUILayout.Button("前往「标签 Tag」页创建或绑定"))
                {
                    Close();
                    EditorApplication.delayCall += SkillWorkbench.OpenTagLibrary;
                }
                return;
            }

            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                EditorGUILayout.LabelField("搜索", GUILayout.Width(32));
                search = EditorGUILayout.TextField(search, EditorStyles.toolbarSearchField);
                if (!string.IsNullOrEmpty(search) && GUILayout.Button("清空", EditorStyles.toolbarButton, GUILayout.Width(38)))
                {
                    search = "";
                    GUI.FocusControl(null);
                }
                if (GUILayout.Button("展开", EditorStyles.toolbarButton, GUILayout.Width(38)))
                    foldedParents.Clear();
                if (GUILayout.Button("收起", EditorStyles.toolbarButton, GUILayout.Width(38)))
                {
                    foldedParents.Clear();
                    foreach (var t in library.Definitions)
                        if (t != null && library.Definitions.Any(c => c != null && c.Name.StartsWith(t.Name + ".", StringComparison.Ordinal)))
                            foldedParents.Add(t.Name);
                }
                SkillFieldHelp.Button("选择父子标签说明", GameplayTagEditor.PickerHelp);
            }

            EditorGUILayout.LabelField("点左侧 ▸/▾ 展开或收起；点右侧任意父节点或子节点名称可直接选中。", EditorStyles.miniLabel);

            bool searching = !string.IsNullOrWhiteSpace(search);
            var visibleRows = BuildVisibleTreeRows(library, search, foldedParents);
            bool shouldClose = false;
            bool openLibraryAfterClose = false;

            scroll = EditorGUILayout.BeginScrollView(scroll);

            if (!string.IsNullOrEmpty(emptyOptionLabel) &&
                (!searching || emptyOptionLabel.IndexOf(search.Trim(), StringComparison.OrdinalIgnoreCase) >= 0))
            {
                if (DrawSelectableRow(0, false, true, false, emptyOptionLabel, "不限制具体 Tag", string.IsNullOrEmpty(result), out _))
                {
                    result = "";
                    shouldClose = true;
                }
            }

            if (visibleRows.Count == 0)
            {
                EditorGUILayout.Space(8);
                EditorGUILayout.HelpBox(
                    searching ? "没有匹配的标签，请尝试其他关键字，或前往「标签 Tag」页添加新标签。" : "当前共享标签库暂无标签，请前往「标签 Tag」页新建。",
                    MessageType.Info);
            }
            else
            {
                for (int i = 0; i < visibleRows.Count; i++)
                {
                    var item = visibleRows[i];
                    bool isSelected = !string.IsNullOrEmpty(result) && result == item.Tag.Guid;
                    string rightHint = isSelected ? item.Tag.Name + "  ✓" : item.Tag.Name;

                    bool clicked = DrawSelectableRow(
                        item.Depth,
                        item.HasChildren,
                        item.IsExpanded,
                        !searching && item.HasChildren,
                        item.ShortLabel,
                        rightHint,
                        isSelected,
                        out bool toggledFoldout);

                    if (toggledFoldout)
                    {
                        if (item.IsExpanded) foldedParents.Add(item.Tag.Name);
                        else foldedParents.Remove(item.Tag.Name);
                        Repaint();
                    }
                    else if (clicked)
                    {
                        result = item.Tag.Guid;
                        shouldClose = true;
                        break;
                    }
                }
            }

            EditorGUILayout.EndScrollView();

            using (new EditorGUILayout.HorizontalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField("仅限选择已有标签（定义归「标签 Tag」页）", EditorStyles.miniLabel);
                if (GUILayout.Button("前往「标签 Tag」页", EditorStyles.miniButton, GUILayout.Width(116)))
                {
                    openLibraryAfterClose = true;
                    shouldClose = true;
                }
            }

            if (shouldClose)
            {
                Close();
                if (openLibraryAfterClose)
                    EditorApplication.delayCall += SkillWorkbench.OpenTagLibrary;
            }
        }

        private bool DrawSelectableRow(
            int depth,
            bool hasChildren,
            bool isExpanded,
            bool interactiveFoldout,
            string title,
            string rightPath,
            bool selected,
            out bool toggledFoldout)
        {
            toggledFoldout = false;
            bool dark = EditorGUIUtility.isProSkin;
            Rect row = EditorGUILayout.GetControlRect(false, EditorGUIUtility.singleLineHeight + 4f);
            float indent = depth * 16f;
            Rect arrowRect = new Rect(row.x + indent + 2f, row.y + 2f, 16f, row.height - 4f);
            Rect selectRect = new Rect(arrowRect.xMax + 2f, row.y, Mathf.Max(40f, row.xMax - (arrowRect.xMax + 2f)), row.height);

            if (interactiveFoldout)
            {
                bool nextOpen = EditorGUI.Foldout(arrowRect, isExpanded, GUIContent.none, false);
                if (nextOpen != isExpanded)
                {
                    toggledFoldout = true;
                    return false;
                }
            }
            else if (hasChildren && Event.current.type == EventType.Repaint)
            {
                EditorStyles.foldout.Draw(arrowRect, GUIContent.none, false, false, true, false);
            }

            if (Event.current.type == EventType.Repaint)
            {
                if (selected)
                    EditorGUI.DrawRect(selectRect, new Color(.19f, .36f, .53f));
                else if (selectRect.Contains(Event.current.mousePosition))
                    EditorGUI.DrawRect(selectRect, dark ? new Color(1f, 1f, 1f, .08f) : new Color(0f, 0f, 0f, .06f));

                float pathWidth = string.IsNullOrEmpty(rightPath)
                    ? 0f
                    : Mathf.Min(selectRect.width * 0.46f, rowPathStyle.CalcSize(new GUIContent(rightPath)).x + 10f);
                Rect titleRect = new Rect(selectRect.x + 4f, selectRect.y, Mathf.Max(20f, selectRect.width - pathWidth - 8f), selectRect.height);
                var prevTitleColor = rowTitleStyle.normal.textColor;
                if (selected) rowTitleStyle.normal.textColor = Color.white;
                rowTitleStyle.Draw(titleRect, new GUIContent(title), false, false, false, false);
                rowTitleStyle.normal.textColor = prevTitleColor;

                if (pathWidth > 0f)
                {
                    Rect pathRect = new Rect(selectRect.xMax - pathWidth - 4f, selectRect.y, pathWidth, selectRect.height);
                    var prevPathColor = rowPathStyle.normal.textColor;
                    if (selected) rowPathStyle.normal.textColor = new Color(.88f, .93f, 1f);
                    rowPathStyle.Draw(pathRect, new GUIContent(rightPath), false, false, false, false);
                    rowPathStyle.normal.textColor = prevPathColor;
                }
            }

            string tooltip = string.IsNullOrEmpty(rightPath) ? title : $"{title} ({rightPath})";
            return GUI.Button(selectRect, new GUIContent("", tooltip), GUIStyle.none);
        }
    }

    [CustomPropertyDrawer(typeof(UnitTagQuery))]
    internal sealed class UnitTagQueryDrawer : PropertyDrawer
    {
        private const float HelpBtnWidth = 22f;
        private const float HelpGap = 4f;

        public override float GetPropertyHeight(SerializedProperty property, GUIContent label) =>
            3 * EditorGUIUtility.singleLineHeight + 2 * EditorGUIUtility.standardVerticalSpacing;

        public override void OnGUI(Rect rect, SerializedProperty property, GUIContent label)
        {
            rect.height = EditorGUIUtility.singleLineHeight;
            float step = rect.height + EditorGUIUtility.standardVerticalSpacing;
            float fieldWidth = Mathf.Max(40f, rect.width - HelpBtnWidth - HelpGap);

            Rect row1Field = new Rect(rect.x, rect.y, fieldWidth, rect.height);
            Rect row1Help = new Rect(row1Field.xMax + HelpGap, rect.y, HelpBtnWidth, rect.height);
            var id = property.FindPropertyRelative("guid");
            id.stringValue = GameplayTagEditor.Field(EditorGUI.PrefixLabel(row1Field, new GUIContent("候选 Unit 的 Tag")), id.stringValue);
            SkillFieldHelp.Button(row1Help, "候选 Unit 的 Tag", GameplayTagEditor.QueryTagHelp);

            rect.y += step;
            Rect row2Field = new Rect(rect.x, rect.y, fieldWidth, rect.height);
            Rect row2Help = new Rect(row2Field.xMax + HelpGap, rect.y, HelpBtnWidth, rect.height);
            var exclude = property.FindPropertyRelative("exclude");
            exclude.boolValue = EditorGUI.Popup(row2Field, "判断", exclude.boolValue ? 1 : 0, new[] { "包含", "不包含" }) == 1;
            SkillFieldHelp.Button(row2Help, "判断（包含 / 不包含）", GameplayTagEditor.QueryExcludeHelp);

            rect.y += step;
            Rect row3Field = new Rect(rect.x, rect.y, fieldWidth, rect.height);
            Rect row3Help = new Rect(row3Field.xMax + HelpGap, rect.y, HelpBtnWidth, rect.height);
            var children = property.FindPropertyRelative("includeChildren");
            children.boolValue = EditorGUI.Toggle(row3Field, "包含子标签", children.boolValue);
            SkillFieldHelp.Button(row3Help, "包含子标签", GameplayTagEditor.QueryIncludeChildrenHelp);
        }
    }
}
