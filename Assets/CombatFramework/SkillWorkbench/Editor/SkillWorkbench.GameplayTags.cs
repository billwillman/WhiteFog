using System;
using System.Collections.Generic;
using System.Linq;
using Taco.Gameplay;
using UnityEditor;
using UnityEngine;

namespace SoftKitty
{
    public partial class SkillWorkbench
    {
        private string selectedTag, tagSearch = "", tagPath = "", tagDescription = "", tagMccKey = "", tagError;
        private readonly HashSet<string> foldedTags = new HashSet<string>();
        private string[] tagReferences;
        private GameplayTagData displayedTagLibrary;
        private GUIStyle tagRowStyle;
        private bool tagRowsUseDarkSkin;

        private static bool RequiresMccBinding(GameplayTagData library, GameplayTagInfo tag) =>
            !string.IsNullOrEmpty(tag.MccKey) || library.Definitions.Any(child =>
                !string.IsNullOrEmpty(child.MccKey) && GameplayTagData.IsAtOrBelow(child.Name, tag.Name));

        private void DrawTagRow(GameplayTagData library, GameplayTagInfo tag, string label)
        {
            bool dark = EditorGUIUtility.isProSkin;
            if (tagRowStyle == null || tagRowsUseDarkSkin != dark)
            {
                tagRowsUseDarkSkin = dark;
                tagRowStyle = new GUIStyle(EditorStyles.label) { alignment = TextAnchor.MiddleLeft, clipping = TextClipping.Clip };
                tagRowStyle.normal.textColor = dark ? new Color(.94f, .94f, .94f) : new Color(.12f, .12f, .12f);
                tagRowStyle.onNormal.textColor = Color.white;
            }

            bool selected = selectedTag == tag.Guid;
            string status = "无引用可删";
            if (RequiresMccBinding(library, tag)) status = "必须保留";
            else if (selected && tagReferences != null) status = tagReferences.Length == 0 ? "可删除" : "已被引用";

            Rect row = EditorGUILayout.GetControlRect(false, EditorGUIUtility.singleLineHeight + 2);
            var content = new GUIContent(label, tag.Description);
            if (Event.current.type == EventType.Repaint)
            {
                if (selected) EditorGUI.DrawRect(row, new Color(.19f, .36f, .53f));
                else if (row.Contains(Event.current.mousePosition))
                    EditorGUI.DrawRect(row, dark ? new Color(1, 1, 1, .08f) : new Color(0, 0, 0, .06f));

                var statusContent = new GUIContent(status);
                float width = tagRowStyle.CalcSize(new GUIContent("无引用可删")).x + 8;
                var nameRect = new Rect(row.x + 4, row.y, Mathf.Max(0, row.width - width - 4), row.height);
                var statusRect = new Rect(row.xMax - width, row.y, width, row.height);
                tagRowStyle.Draw(nameRect, content, false, false, selected, false);
                tagRowStyle.Draw(statusRect, statusContent, false, false, selected, false);
            }
            if (GUI.Button(row, new GUIContent("", tag.Description), GUIStyle.none) && !selected)
                SelectTag(tag);
        }

        private const string RoleInitialTagsHelp =
            "【初始单位标签（角色出生自带的 Entity.Tags）】\n\n" +
            "• 这句话干嘛用：给角色配好一进战斗就天生挂在身上的身份/属性标签（例如阵营、种族、精英/Boss 身份等）。\n\n" +
            "• 父子标签怎么配合生效：\n" +
            "  • 一般在角色身上挂【具体子标签】（比如 Unit.Boss.WoodenLeader 或 Faction.Hostile）；\n" +
            "  • 当技能、Buff、受击或选目标条件检查它的【上层父标签】（比如检查是否是 Unit.Boss 或 Faction）且开启「包含子标签」时，这个角色会自动命中！\n" +
            "  • 当然你也可以直接给角色挂父标签本身。\n\n" +
            "• 安全保护：\n" +
            "  槽位 1 固定放阵营（友方/敌方）；战斗中技能或 Buff 临时赋予的 ActiveTags 到期回收时，绝不会误删这里配好的天生标签。";

        private const string TagLibraryTreeHelp =
            "【共享标签库与父子层级规则】\n\n" +
            "• 全工程共用这一份标签库（主动技能、被动、Buff、受击、选目标、投射物、角色属性都从这里选）。\n\n" +
            "• 怎么建父子关系：\n" +
            "  用英文点号「.」分隔层级即可，例如填 Attack.Melee.Heavy，系统会自动帮你把上层父节点 Attack 和 Attack.Melee 一并建好，树状折叠展示。\n\n" +
            "• 选择时父节点和叶子节点都能选：\n" +
            "  在任何选 Tag 的弹窗里，既可以直接选父标签（如 Attack，代表这一整类），也可以展开选具体的子标签（如 Attack.Melee）。";

        private const string TagFullPathHelp =
            "【完整路径（用英文点号 . 分隔父子层级）】\n\n" +
            "• 写法规则：每段只能用字母、数字、下划线 _ 或连字符 -，父子之间用英文点号「.」连起来。\n" +
            "  例子：State.Control.Stun（状态 → 控制 → 眩晕）、Attack.Ranged（攻击 → 远程）。\n\n" +
            "• 改名搬家不丢引用：\n" +
            "  每个标签底层都有独立的唯一 ID（GUID）。以后你在这里修改父标签前缀，它和底下所有子标签会自动一起改名搬家，所有技能里已经选好的标签引用都会自动跟着更新，绝不会断掉。";

        private const string TagDescriptionHelp =
            "【中文说明】\n\n" +
            "• 给策划自己看的中文备注（例如给 Faction.Hostile 写“敌方阵营”，给 State.Control.Stun 写“眩晕控制”）。\n" +
            "• 填好后，在工作台所有选 Tag 的下拉框和树形弹窗里都会直接显示「标签名 · 中文说明」，也支持直接用中文关键字搜索。";

        private const string TagMccKeyHelp =
            "【已有 MCC 标签（仅兼容老数据选填，新建自定义标签请留空）】\n\n" +
            "• 这句话干嘛用：只有当你需要把 MCC 原生老配置里写死的字符串（如 friendly、hostile、character）映射进父子标签树时才填它。\n" +
            "• 平时新建业务标签（如 Attack.Melee、State.Burn 等）这里直接【留空】即可，系统会自动用唯一 GUID 存储。";

        private static void DrawRoleTags(EntityManagerObject db, Entity entity)
        {
            var library = GameplayTagData.Shared;
            if (!library)
            {
                var saved = entity.Tags.Where(key => !UnitGameplayTags.IsVacant(key)).ToArray();
                EditorGUILayout.LabelField("初始单位标签", saved.Length > 0 ? string.Join("、", saved) : "无");
                EditorGUILayout.HelpBox("在「标签」页创建共享标签库后可编辑单位标签。", MessageType.Info);
                return;
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField("初始单位标签", EditorStyles.boldLabel);
                SkillFieldHelp.Button("初始单位标签", RoleInitialTagsHelp);
            }
            for (int i = 0; i < entity.Tags.Count; i++)
            {
                string key = entity.Tags[i];
                if (UnitGameplayTags.IsVacant(key)) continue;
                var tag = library.FromStorage(key);
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.LabelField("MCC 槽位 " + (i + 1), GUILayout.Width(80));
                    if (tag == null) EditorGUILayout.LabelField(key, GUILayout.MaxWidth(120));
                    string next = GameplayTagEditor.Field(EditorGUILayout.GetControlRect(), tag?.Guid);
                    if (next != tag?.Guid && library.Find(next) is GameplayTagInfo picked && !entity.Tags.Contains(picked.StorageKey))
                        EditRoleData(db, "替换单位标签", () => entity.Tags[i] = picked.StorageKey);
                    if (GUILayout.Button("移除", GUILayout.Width(48)))
                    {
                        EditRoleData(db, "移除单位标签", () => UnitGameplayTags.RemoveAt(entity, i));
                        break;
                    }
                }
            }
            string add = GameplayTagEditor.Field("添加单位标签", null, RoleInitialTagsHelp);
            if (library.Find(add) is GameplayTagInfo newTag && !entity.Tags.Contains(newTag.StorageKey))
                EditRoleData(db, "添加单位标签", () => UnitGameplayTags.Set(entity, add, false));
        }

        private void SelectTag(GameplayTagInfo tag)
        {
            selectedTag = tag?.Guid;
            tagPath = tag?.Name ?? "";
            tagDescription = tag?.Description ?? "";
            tagMccKey = "";
            tagError = null;
            tagReferences = null;
        }

        internal static void OpenTagLibrary()
        {
            Open(null);
            var window = GetWindow<SkillWorkbench>();
            window.page = TagPage;
            window.Repaint();
        }

        private void DrawTagPage()
        {
            var library = GameplayTagData.Shared;
            if (displayedTagLibrary != library)
            {
                displayedTagLibrary = library;
                SelectTag(null);
            }
            if (!library)
            {
                EditorGUILayout.HelpBox("本工程的技能共用一份 Tag Asset。新建标签库时会带上 MCC 的友方、敌方和角色标签。", MessageType.Info);
                if (GUILayout.Button("创建共享 Tag Asset"))
                    try { GameplayTagEditor.CreateLibrary(); tagError = null; } catch (Exception ex) { tagError = ex.Message; }
                if (!string.IsNullOrEmpty(tagError)) EditorGUILayout.HelpBox(tagError, MessageType.Warning);
                return;
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField("共享标签库", AssetDatabase.GetAssetPath(library));
                if (GUILayout.Button("定位 Asset", GUILayout.Width(80))) EditorGUIUtility.PingObject(library);
                SkillFieldHelp.Button("共享标签库与父子层级规则", TagLibraryTreeHelp);
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox, GUILayout.Width(Mathf.Clamp(position.width * .38f, 220, 420))))
                {
                    tagSearch = EditorGUILayout.TextField("搜索标签", tagSearch);
                    if (GUILayout.Button("新建根标签")) SelectTag(null);
                    foreach (var tag in library.Definitions.OrderBy(t => t.Name, StringComparer.Ordinal))
                    {
                        string[] parts = tag.Name.Split('.');
                        bool searching = tagSearch.Length > 0;
                        if (searching && GameplayTagEditor.Label(tag.Guid).IndexOf(tagSearch, StringComparison.OrdinalIgnoreCase) < 0) continue;
                        if (!searching && foldedTags.Any(parent => tag.Name.StartsWith(parent + ".", StringComparison.Ordinal))) continue;
                        using (new EditorGUILayout.HorizontalScope())
                        {
                            if (!searching) GUILayout.Space((parts.Length - 1) * 16);
                            if (!searching && library.Definitions.Any(t => t.Name.StartsWith(tag.Name + ".", StringComparison.Ordinal)))
                            {
                                bool open = !foldedTags.Contains(tag.Name);
                                if (EditorGUI.Foldout(GUILayoutUtility.GetRect(14, 18, GUILayout.Width(14)), open, GUIContent.none, true) != open)
                                {
                                    if (open) foldedTags.Add(tag.Name); else foldedTags.Remove(tag.Name);
                                }
                            }
                            else if (!searching) GUILayout.Space(18);
                            string label = searching ? tag.Name : parts[parts.Length - 1];
                            DrawTagRow(library, tag, label);
                        }
                    }
                }
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    var current = library.Find(selectedTag);
                    EditorGUILayout.LabelField(current == null ? "新建 Tag" : "标签定义", EditorStyles.boldLabel);
                    tagPath = SkillFieldHelp.TextField("完整路径", tagPath, TagFullPathHelp);
                    tagDescription = SkillFieldHelp.TextField("中文说明", tagDescription, TagDescriptionHelp);
                    if (current == null)
                        tagMccKey = SkillFieldHelp.TextField("已有 MCC 标签（选填）", tagMccKey, TagMccKeyHelp);
                    if (current != null) EditorGUILayout.SelectableLabel("ID  " + current.Guid, EditorStyles.miniLabel, GUILayout.Height(18));
                    string path = tagPath.Trim();
                    string issue = !GameplayTagData.ValidPath(path) ? "请填写完整路径，每段使用文字、数字、下划线或连字符，以点分隔。"
                        : library.Definitions.Any(t => t != current && t.Name == path) ? "该路径已被其他标签使用。"
                        : current != null && current.Name != path && GameplayTagData.IsAtOrBelow(path, current.Name) ? "标签不能移到自己的子级。"
                        : current == null && library.FromStorage(tagMccKey.Trim()) != null ? "此 MCC 键已有绑定。" : null;
                    if (issue != null) EditorGUILayout.HelpBox(issue, MessageType.Info);
                    else if (GUILayout.Button(current == null ? "创建 Tag" : "保存定义"))
                    {
                        try
                        {
                            GameplayTagEditor.Edit(library, "编辑 Tag 定义", () =>
                            {
                                var item = current ?? library.AddPath(path, tagMccKey.Trim());
                                library.Edit(item.Guid, path, tagDescription);
                                SelectTag(item);
                            });
                        }
                        catch (ArgumentException ex) { tagError = ex.Message; }
                    }
                    if (!string.IsNullOrEmpty(tagError)) EditorGUILayout.HelpBox(tagError, MessageType.Warning);
                    if (current == null) return;
                    if (!string.IsNullOrEmpty(current.MccKey)) EditorGUILayout.LabelField("旧配置使用的 MCC 键", current.MccKey);
                    if (GUILayout.Button("新建子标签")) { SelectTag(null); tagPath = current.Name + "."; }
                    if (GUILayout.Button(tagReferences == null ? "查看引用" : "刷新引用")) { tagReferences = FindTagReferences(library, current.Name); tagError = null; }
                    if (tagReferences != null)
                    {
                        EditorGUILayout.LabelField("引用此标签或子标签 ID 的资源 · " + tagReferences.Length, EditorStyles.boldLabel);
                        foreach (string asset in tagReferences)
                            if (GUILayout.Button(asset, EditorStyles.miniButton)) EditorGUIUtility.PingObject(AssetDatabase.LoadMainAssetAtPath(asset));
                    }
                    if (RequiresMccBinding(library, current)) EditorGUILayout.HelpBox("此标签或其子标签绑定了旧 MCC 键，需保留该定义。", MessageType.Info);
                    else if (tagReferences != null && tagReferences.Length > 0)
                        EditorGUILayout.HelpBox("请先更换上列资源的标签，再刷新引用即可删除。", MessageType.Info);
                    else if (GUILayout.Button("删除标签及子标签"))
                    {
                        tagReferences = FindTagReferences(library, current.Name);
                        if (tagReferences.Length == 0 && EditorUtility.DisplayDialog("删除 Tag", "删除 " + current.Name + " 及其子标签？", "删除", "取消"))
                        {
                            GameplayTagEditor.Edit(library, "删除 Tag", () => library.RemoveTree(current.Name));
                            SelectTag(null);
                        }
                    }
                }
            }
        }

        private static string[] FindTagReferences(GameplayTagData library, string path)
        {
            var ids = new HashSet<string>(library.Definitions.Where(t => GameplayTagData.IsAtOrBelow(t.Name, path)).Select(t => t.Guid));
            var paths = new SortedSet<string>(StringComparer.Ordinal);
            foreach (string type in new[] { "t:GraphObject", "t:SkillTargetRule", "t:SkillProjectileSnap", "t:EntityManagerObject", "t:OverTimeEffectObject", "t:PassiveConditionAsset", "t:HitReactionConditionAsset" })
                foreach (string guid in GameSkillPaths.FindContent(type))
                {
                    string assetPath = AssetDatabase.GUIDToAssetPath(guid);
                    if (paths.Contains(assetPath)) continue;
                    foreach (var obj in AssetDatabase.LoadAllAssetsAtPath(assetPath))
                    {
                        if (!(obj is GraphObject || obj is SkillTargetRule || obj is SkillProjectileSnap || obj is EntityManagerObject || obj is OverTimeEffectObject || obj is PassiveConditionAssetBase || obj is HitReactionConditionAsset)) continue;
                        using (var serialized = new SerializedObject(obj))
                        {
                            var iterator = serialized.GetIterator();
                            // Iterate serialized managed references once, even for graphs with back references.
                            var visited = new HashSet<long>();
                            bool enter = true;
                            while (iterator.Next(enter))
                            {
                                enter = iterator.propertyType != SerializedPropertyType.String &&
                                    (iterator.propertyType != SerializedPropertyType.ManagedReference || visited.Add(iterator.managedReferenceId));
                                if (iterator.propertyType != SerializedPropertyType.String || !ids.Contains(iterator.stringValue)) continue;
                                paths.Add(assetPath);
                                break;
                            }
                        }
                    }
                }
            return paths.ToArray();
        }
    }
}
