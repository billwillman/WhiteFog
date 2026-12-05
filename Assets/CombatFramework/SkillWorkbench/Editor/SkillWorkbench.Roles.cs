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
        private const string HitSlotsHelp =
            "配置该角色被技能命中时，不同『受击 Key』（如轻受击 light_hit、重受击 heavy_hit）各自触发哪张受击图。\n\n" +
            "• 每个角色/怪物拥有独立的绑定表，同一技能打在不同体型或品种的怪物上可播放各自专属的受击表现。\n" +
            "• 角色未登记某个 Key 时，被该 Key 命中不会播放受击，并会打印 Debug.LogError 提醒补配。\n" +
            "• 若 Boss 或霸体怪设计上免疫某类受击且不希望报错，请添加该 Key 并将响应方式设为『显式忽略此 Key』。";
        private const string TiltBonesHelp =
            "配合受击图中的『程序化骨骼微倾』节点使用：指定角色挨打瞬间，用代码驱动哪 1～2 根骨骼顺着受击方向后仰回弹（无需制作受击动画）。\n\n" +
            "• 绝大多数角色无需配置（保持 0 即可）：留空时系统会自动查找骨骼——人形（Humanoid）自动弯曲腰部 Spine（占 30%）与胸口 Chest（占 70%）；非人形（Generic）自动按 Bip01 Spine / Spine 等常见躯干骨骼名查找。\n" +
            "• 何时需要配置：仅当特殊异形怪（如蜘蛛、史莱姆、机关兽、飞剑灵体等）骨骼命名不规则，导致挨打无后仰或歪错部位时，点『添加骨骼覆盖』手动指定该模型上要晃动的 1～2 根骨骼名称与分担权重。";

        private void DrawRoleReactionSettings(SkillLibraryCharacter role)
        {
            void EditRole(System.Action write) => EditRoleData(role, "编辑角色受击配置", write);
            var slots = role.hitReactionSlots ?? Array.Empty<HitReactionSlot>();
            using (new SkillFieldHelp.Row("受击图绑定表", HitSlotsHelp))
                showHitSlots = EditorGUILayout.Foldout(showHitSlots, "受击图绑定表 · " + slots.Length, true);
            if (showHitSlots)
            {
                EditorGUILayout.HelpBox(
                    "按『受击 Key』为当前角色绑定专属受击图。未配置的 Key 在命中时会打印报错且不播受击；免疫某受击的怪物请添加该 Key 并选『显式忽略此 Key』。",
                    MessageType.Info);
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
                    string key = SkillFieldHelp.DelayedTextField("受击 Key", slot.key ?? "",
                        "与技能『添加受击反馈（触发受击图）』节点中填写的受击 Key 严格对应（区分大小写，如 light_hit、heavy_hit）。角色受击时按此 Key 查找本绑定表。");
                    string label = SkillFieldHelp.DelayedTextField("显示名称", slot.displayName ?? "",
                        "仅用于在编辑器内备注该受击条目的中文说明（如『轻受击』『破盾硬直』），不影响运行时匹配。");
                    bool ignore = SkillFieldHelp.Popup("响应方式", slot.ignore ? 1 : 0, ReactionResponses,
                        "• 绑定受击图：被该 Key 命中时播放下方绑定的受击图。\n• 显式忽略此 Key：用于霸体怪或免疫该类受击的角色，被命中时静默跳过，不播受击也不打印未配置报错。") == 1;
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
            using (new SkillFieldHelp.Row("受击程序化微倾骨骼覆盖", TiltBonesHelp))
                showTiltBones = EditorGUILayout.Foldout(showTiltBones, "受击程序化微倾骨骼覆盖 · " + bones.Length, true);
            if (!showTiltBones) return;
            EditorGUILayout.HelpBox(
                "【作用】配合受击图中的『程序化骨骼微倾』节点，指定挨打瞬间用代码往后仰/晃动哪几根骨头（无需受击动画）。\n" +
                "【默认无需填写（保持 0 即可）】留空时系统自动找骨骼：人形自动弯腰部 Spine（30%）+ 胸口 Chest（70%）；非人形自动查找 Bip01 Spine / Spine 等躯干骨骼。\n" +
                "【何时填写】仅当蜘蛛、史莱姆、机关兽等异形怪骨骼命名特殊，导致挨打不后仰或歪错部位时，点下方『添加骨骼覆盖』指定最多 2 根有效骨骼。",
                MessageType.Info);
            for (int i = 0; i < bones.Length; i++)
            {
                var bone = bones[i];
                using var row = new EditorGUILayout.VerticalScope(EditorStyles.helpBox);
                if (GUILayout.Button("移除骨骼 " + (i + 1)))
                { EditRole(() => role.hitTiltBones = bones.Where((b, n) => n != i).ToArray()); break; }
                if (bone == null) continue;
                string name = SkillFieldHelp.DelayedTextField("骨骼名称", bone.boneName,
                    "填写该角色模型子层级（Hierarchy）中实际要受击后仰的骨骼节点名称（不能填根节点，如填 Body_01、Bone_Shell）。优先按此名称精确查找；留空时若为 Humanoid 模型则使用下方 Humanoid 骨骼槽位。");
                HumanBodyBones human;
                using (new SkillFieldHelp.Row("Humanoid 骨骼",
                    "仅当模型为 Humanoid 人形且上方『骨骼名称』未匹配/留空时生效（默认 Last Bone 表示不按人形槽位查找）。非人形异形怪（Generic）请直接填写上方『骨骼名称』。"))
                    human = (HumanBodyBones)EditorGUILayout.EnumPopup("Humanoid 骨骼", bone.humanBone);
                float weight = Mathf.Max(0f, SkillFieldHelp.DelayedFloatField("权重", bone.weight,
                    "必须大于 0 才生效。配置 2 根骨骼时按权重比例分担总后仰角度（例如腰部 0.3、胸口 0.7）；只配 1 根骨骼时填 1 即可。列表超过 2 项时只取前 2 根有效骨骼。"));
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
