using System;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace SoftKitty
{
    public partial class SkillWorkbench
    {
        private string newEntityUid = "";
        private bool showHitSlots, showTiltBones;
        private static readonly (string key, string label)[] ReactionKeyPresets = {
            ("light_hit", "轻受击"), ("heavy_hit", "重受击"), ("shield_break", "破盾受击"), ("knockdown", "击倒")
        };
        private static readonly string[] ReactionResponses = { "绑定受击图", "显式忽略此 Key" };

        private void DrawRoleReactionSettings(SkillLibraryCharacter role)
        {
            void EditRole(System.Action write) => EditRoleData(role, "编辑角色受击配置", write);
            var slots = role.hitReactionSlots ?? Array.Empty<HitReactionSlot>();
            showHitSlots = EditorGUILayout.Foldout(showHitSlots, "受击图绑定表 · " + slots.Length, true);
            if (showHitSlots)
            {
                void Add(string key, string label) => EditRole(() => role.hitReactionSlots = slots.Append(new HitReactionSlot {
                    key = key, displayName = label
                }).ToArray());
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button("添加绑定")) Add("", "");
                    foreach (var preset in ReactionKeyPresets)
                        if (!role.TryFindHitReactionSlot(preset.key, out _) && GUILayout.Button(preset.label))
                            Add(preset.key, preset.label);
                }
                var profile = GameSkillPaths.Current;
                bool folderReady = ReactionFolderReady(profile);
                bool needsFolder = false;
                for (int i = 0; i < slots.Length; i++)
                {
                    var slot = slots[i];
                    using var row = new EditorGUILayout.VerticalScope(EditorStyles.helpBox);
                    if (GUILayout.Button("移除绑定 " + (i + 1)))
                    { EditRole(() => role.hitReactionSlots = slots.Where((s, n) => n != i).ToArray()); break; }
                    if (slot == null) continue;
                    string key = EditorGUILayout.DelayedTextField("受击 Key", slot.key ?? "");
                    string label = EditorGUILayout.DelayedTextField("显示名称", slot.displayName ?? "");
                    bool ignore = EditorGUILayout.Popup("响应方式", slot.ignore ? 1 : 0, ReactionResponses) == 1;
                    if (key != slot.key || label != slot.displayName || ignore != slot.ignore)
                        EditRole(() => { slot.key = key; slot.displayName = label; slot.ignore = ignore; });
                    if (string.IsNullOrWhiteSpace(key) || slots.Count(s => string.Equals(s?.key, key, StringComparison.Ordinal)) > 1)
                        EditorGUILayout.HelpBox("请填写此角色内唯一且非空的受击 Key。", MessageType.Warning);
                    if (slot.ignore)
                    {
                        if (slot.binding?.HasValue == true) EditorGUILayout.LabelField("已保留受击图绑定，切回绑定模式后可继续使用。");
                        continue;
                    }
                    SkillHitReactionField.Draw(slot, EditRole);
                    var bound = SkillHitReactionField.Resolve(slot.binding);
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        if (bound && GUILayout.Button("打开受击图")) { SelectGraph(bound); GUIUtility.ExitGUI(); }
                        if (folderReady && GUILayout.Button("新建受击图"))
                            ReactionTemplateMenu(asset => EditRole(() => slot.binding = SkillHitReactionField.FromGraph(asset)));
                    }
                    needsFolder |= !folderReady;
                }
                if (needsFolder) DrawReactionFolder(profile);
            }
            var bones = role.hitTiltBones ?? Array.Empty<HitTiltBoneEntry>();
            showTiltBones = EditorGUILayout.Foldout(showTiltBones, "受击程序化微倾骨骼覆盖 · " + bones.Length, true);
            if (!showTiltBones) return;
            EditorGUILayout.HelpBox("留空时 Humanoid 自动使用 Spine（0.3）和 Chest（0.7），Generic 按 Bip01 Spine / Spine 等名称查找。覆盖时按列表顺序使用前两根有效骨骼。", MessageType.Info);
            for (int i = 0; i < bones.Length; i++)
            {
                var bone = bones[i];
                using var row = new EditorGUILayout.VerticalScope(EditorStyles.helpBox);
                if (GUILayout.Button("移除骨骼 " + (i + 1)))
                { EditRole(() => role.hitTiltBones = bones.Where((b, n) => n != i).ToArray()); break; }
                if (bone == null) continue;
                string name = EditorGUILayout.DelayedTextField("骨骼名称", bone.boneName);
                var human = (HumanBodyBones)EditorGUILayout.EnumPopup("Humanoid 骨骼", bone.humanBone);
                float weight = Nonnegative("权重", bone.weight);
                if (name != bone.boneName || human != bone.humanBone || weight != bone.weight)
                    EditRole(() => { bone.boneName = name; bone.humanBone = human; bone.weight = weight; });
            }
            if (GUILayout.Button("添加骨骼覆盖")) EditRole(() => role.hitTiltBones = bones.Append(new HitTiltBoneEntry()).ToArray());
        }

        private static Entity Template(string uid)
        {
            var db = GameManager.EntityManagerData;
            return db && !string.IsNullOrEmpty(uid) ? db.EntityData.EntityList.Find(e => e.uid == uid) : null;
        }

        private static void SaveRoleData(UnityEngine.Object asset)
        {
            if (asset is DataObject data) data.GenerateUniqueHash();
            if (asset is SkillLibraryCharacter && GameSkillPaths.Current) GameSkillPaths.Current.SyncCharacters();
            EditorUtility.SetDirty(asset);
            AssetDatabase.SaveAssetIfDirty(asset);
        }

        private static void EditRoleData(UnityEngine.Object asset, string operation, System.Action edit)
        {
            Undo.RegisterCompleteObjectUndo(asset, operation);
            edit();
            SaveRoleData(asset);
        }

        private void DrawRolePage()
        {
            var previous = selectedLibraryCharacter;
            if (!DrawRoleSelector(false)) return;
            var role = selectedLibraryCharacter;
            using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode)) DrawRoleReactionSettings(role);
            if (previous != role) newEntityUid = "";
            var db = GameManager.EntityManagerData;
            var defs = GameManager.AttributeData;
            if (!db)
            {
                EditorGUILayout.LabelField("角色实体 UID", string.IsNullOrEmpty(role.entityUid) ? "未绑定" : role.entityUid);
                string savedModel = SkillPrefabField.NameOf(role.enemyPreviewModelBinding);
                if (!string.IsNullOrEmpty(savedModel)) EditorGUILayout.LabelField("已存敌位模型", savedModel);
                EditorGUILayout.HelpBox("请在 MCC 数据设置中绑定实体库后查看角色的初始属性。", MessageType.Warning);
                if (GUILayout.Button("打开数据设置")) SettingsService.OpenProjectSettings("Project/SoftKitty/Data Settings");
                return;
            }
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                EditorGUILayout.HelpBox("Play 中显示实体模板的初始值。退出 Play 后可以修改绑定和初始属性。", MessageType.Info);
            using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode))
            {
                EditorGUILayout.LabelField(role.name, EditorStyles.boldLabel);
                var uids = db.EntityData.EntityList.Select(e => e.uid).Prepend("未绑定").ToArray();
                int index = Array.IndexOf(uids, role.entityUid, 1);
                bool missing = index < 0 && !string.IsNullOrEmpty(role.entityUid);
                if (missing) { index = uids.Length; uids = uids.Append("缺少实体 · " + role.entityUid).ToArray(); }
                index = Mathf.Max(0, index);
                int next = EditorGUILayout.Popup("MCC 实体 UID", index, uids);
                if (next != index)
                    EditRoleData(role, "绑定角色实体", () => role.entityUid = next == 0 ? "" : uids[next]);

                if (role.camp == SkillLibraryCharacter.Camp.Enemy)
                {
                    var nextModel = SkillPrefabField.Draw("敌位预览模型", role.enemyPreviewModelBinding,
                        "敌方角色在快速试放与网页预览中使用的模型预制体。", out bool modelChanged, out _);
                    if (modelChanged) EditRoleData(role, "修改试放模型", () => role.enemyPreviewModelBinding = nextModel);
                }
                else
                {
                    string savedModel = SkillPrefabField.NameOf(role.enemyPreviewModelBinding);
                    if (!string.IsNullOrEmpty(savedModel))
                        EditorGUILayout.LabelField("已存敌位模型", savedModel + "（角色位于敌方时使用）");
                }
                var entity = Template(role.entityUid);
                if (!defs)
                {
                    EditorGUILayout.HelpBox("请绑定属性库后编辑初值或创建实体。已有的 UID 和初值保留在实体上。", MessageType.Warning);
                    if (GUILayout.Button("打开数据设置")) SettingsService.OpenProjectSettings("Project/SoftKitty/Data Settings");
                    if (entity != null)
                    {
                        DrawRoleTags(db, entity);
                        foreach (var entry in entity.Attributes) DrawMissingAttribute(entry);
                    }
                    return;
                }
                if (entity == null)
                {
                    EditorGUILayout.HelpBox(missing ? "绑定的实体已移除，请重新选择或创建。" : "选择实体后可编辑初始属性，也可以创建一条实体记录。", MessageType.Info);
                    if (EditorApplication.isPlayingOrWillChangePlaymode) return;
                    newEntityUid = EditorGUILayout.TextField("新实体 UID", newEntityUid);
                    string uid = newEntityUid.Trim();
                    if (uid.Length > 0 && (Template(uid) != null || db.IdManager.idToKey.Any(pair => pair.key == uid)))
                        EditorGUILayout.HelpBox("该 UID 已占用。可从实体列表选择现有记录，或填写新 UID。", MessageType.Warning);
                    else if (uid.Length > 0 && GUILayout.Button("创建实体并绑定"))
                    {
                        CreateRoleEntity(role, db, defs, uid);
                        newEntityUid = "";
                    }
                    return;
                }
                var shared = LibraryRoles.Where(r => r != role && r.entityUid == entity.uid).Select(r => r.name).ToArray();
                if (shared.Length > 0) EditorGUILayout.HelpBox("共用此实体配置的角色还有 " + string.Join("、", shared), MessageType.Info);
                int level = Mathf.Max(0, EditorGUILayout.DelayedIntField("属性升级等级", entity.AttributesUpgradeLevel));
                if (level != entity.AttributesUpgradeLevel) EditRoleData(db, "修改属性升级等级", () => entity.AttributesUpgradeLevel = level);
                DrawRoleTags(db, entity);
                EditorGUILayout.LabelField("初始属性", EditorStyles.boldLabel);
                for (int i = 0; i < entity.Attributes.Count; i++)
                {
                    var entry = entity.Attributes[i];
                    var def = defs.AttributeList.Find(d => d.uid == entry.uid);
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        if (def == null) DrawMissingAttribute(entry);
                        else DrawEntityValue(db, entry, def);
                        if (GUILayout.Button("移除", GUILayout.Width(48)))
                        {
                            EditRoleData(db, "移除角色属性", () => entity.Attributes.Remove(entry));
                            break;
                        }
                    }
                }
                var available = defs.AttributeList.Where(d => entity.Attributes.All(a => a.uid != d.uid)).ToArray();
                if (available.Length > 0)
                {
                    int add = EditorGUILayout.Popup("添加属性", 0,
                        available.Select(d => d.name + " · " + d.uid).Prepend("选择属性").ToArray());
                    if (add > 0) EditRoleData(db, "添加角色属性", () => entity.AddAttributeData(available[add - 1].uid));
                }
            }
        }

        internal static void CreateRoleEntity(SkillLibraryCharacter role, EntityManagerObject db, AttributeObject defs, string uid)
        {
            Undo.RegisterCompleteObjectUndo(new UnityEngine.Object[] { db, role }, "创建并绑定角色实体");
            var entity = db.NewEntity(uid);
            db.IdManager.GetId(uid);
            foreach (var def in defs.AttributeList.Where(d => d.coreStats)) entity.AddAttributeData(def.uid);
            role.entityUid = uid;
            SaveRoleData(db);
            SaveRoleData(role);
        }

        private static void DrawMissingAttribute(AttributeData entry)
        {
            EditorGUILayout.LabelField("缺少属性定义 · " + entry.uid,
                "已存数值 " + (entry.isFixed ? entry.floatValue.ToString() : entry.minValue + " 至 " + entry.maxValue)
                + (string.IsNullOrEmpty(entry.stringValue) ? "" : "，文本 " + entry.stringValue), EditorStyles.wordWrappedLabel);
        }

        private static void DrawEntityValue(EntityManagerObject db, AttributeData entry, Attribute def)
        {
            string label = def.name + " · " + def.uid;
            if (def.stringValue)
            {
                var value = EditorGUILayout.DelayedTextField(label, entry.stringValue);
                if (value != entry.stringValue) EditRoleData(db, "修改初始文本", () => entry.stringValue = value);
                return;
            }
            EditorGUILayout.LabelField(label, GUILayout.Width(EditorGUIUtility.labelWidth));
            bool fixedValue = EditorGUILayout.Popup(entry.isFixed ? 0 : 1, ValueModes, GUILayout.Width(55)) == 0;
            if (fixedValue != entry.isFixed)
                EditRoleData(db, "切换初始值类型", () => entry.isFixed = fixedValue);
            if (fixedValue)
            {
                float value = EditorGUILayout.DelayedFloatField(entry.floatValue);
                if (Finite(value) && value != entry.floatValue)
                    EditRoleData(db, "修改初始数值", () => entry.floatValue = value);
                if (entry.minValue != 0 || entry.maxValue != 0)
                    GUILayout.Label("已存范围 " + entry.minValue + " 至 " + entry.maxValue + "（范围模式生效）", EditorStyles.miniLabel);
            }
            else
            {
                float min = EditorGUILayout.DelayedFloatField(entry.minValue);
                GUILayout.Label("至", GUILayout.Width(18));
                float max = EditorGUILayout.DelayedFloatField(entry.maxValue);
                if (Finite(min) && Finite(max) && min <= max && (min != entry.minValue || max != entry.maxValue))
                    EditRoleData(db, "修改初始数值范围", () => { entry.minValue = min; entry.maxValue = max; });
                GUILayout.Label("已存固定值 " + entry.floatValue + "（固定模式生效）", EditorStyles.miniLabel);
            }
        }

        private static readonly string[] ValueModes = { "固定", "范围" };
        private static bool Finite(float n) => !float.IsNaN(n) && !float.IsInfinity(n);
    }
}
