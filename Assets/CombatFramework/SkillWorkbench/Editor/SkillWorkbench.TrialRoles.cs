using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace SoftKitty
{
    public partial class SkillWorkbench
    {
        [Serializable]
        private sealed class TrialValue
        {
            public string uid;
            public float value;
        }

        [Serializable]
        private sealed class TrialTemplateValues
        {
            public string uid;
            public List<TrialValue> values;
        }

        [Serializable]
        internal sealed class TrialPassiveSlot
        {
            public SkillPassiveBinding binding = new();
            public List<SkillDynamicVariableOverride> variableOverrides = new();
            public int level = 1;
            public bool enabled = true;
        }

        [Serializable]
        private sealed class TrialRole
        {
            public List<TrialPassiveSlot> passives = new();
            public bool showPassives;
            public SkillLibraryCharacter selected;
            public string templateUid;
            public bool expanded;
            public List<TrialValue> values = new List<TrialValue>();
            [SerializeField] private List<TrialTemplateValues> otherTemplates = new List<TrialTemplateValues>();

            public void UseTemplate(Entity template)
            {
                if (template == null || templateUid == template.uid) return;
                if (!string.IsNullOrEmpty(templateUid) && values.Count > 0)
                    otherTemplates.Add(new TrialTemplateValues { uid = templateUid, values = values });
                var saved = otherTemplates.Find(t => t.uid == template.uid);
                values = saved?.values ?? new List<TrialValue>();
                if (saved != null) otherTemplates.Remove(saved);
                templateUid = template.uid;
            }

            public void Apply(Entity entity)
            {
                if (entity.uid != templateUid) return;
                TrialValue hpOverride = null;
                TrialValue chpOverride = null;
                foreach (var field in values)
                {
                    var entry = entity.Attributes.Find(a => a.uid == field.uid);
                    if (entry != null && GameManager.AttributeData && GameManager.AttributeData.AttributeList.Exists(d => d.uid == field.uid && !d.stringValue))
                    {
                        entry.SetValue(field.value);
                        if (field.uid == "hp") hpOverride = field;
                        else if (field.uid == "chp") chpOverride = field;
                    }
                }
                if (hpOverride != null && chpOverride == null)
                {
                    var chpEntry = entity.Attributes.Find(a => a.uid == "chp");
                    if (chpEntry != null && GameManager.AttributeData && GameManager.AttributeData.AttributeList.Exists(d => d.uid == "chp" && !d.stringValue))
                        chpEntry.SetValue(hpOverride.value);
                }
                else if (chpOverride != null && hpOverride == null)
                {
                    var hpEntry = entity.Attributes.Find(a => a.uid == "hp");
                    if (hpEntry != null && chpOverride.value > entity.GetAttributeFloat("hp") &&
                        GameManager.AttributeData && GameManager.AttributeData.AttributeList.Exists(d => d.uid == "hp" && !d.stringValue))
                        hpEntry.SetValue(chpOverride.value);
                }
            }
        }

        [SerializeField] private TrialRole friendlyTrial = new TrialRole(), enemyTrial = new TrialRole();
        private string trialOpening;
        private string activeTrialModelPath = "";
        private int quickPreviewLoadToken;

        private SkillLibraryCharacter TrialCharacter(bool enemy)
        {
            var selected = enemy ? enemyTrial.selected : friendlyTrial.selected;
            var camp = enemy ? SkillLibraryCharacter.Camp.Enemy : SkillLibraryCharacter.Camp.Friendly;
            if (selected && selected.camp == camp) return selected;
            if (graph.libraryCharacter && graph.libraryCharacter.camp == camp) return graph.libraryCharacter;
            return LibraryRoles.FirstOrDefault(r => r.camp == camp && r.defaultForPreview);
        }

        private Entity TrialTemplate(bool enemy)
        {
            var role = TrialCharacter(enemy);
            return Template(role ? role.entityUid : enemy ? GameSkillPaths.Current?.enemyUid : GameSkillPaths.Current?.friendlyUid);
        }

        private SkillPrefabBinding TrialEnemyModelBinding()
        {
            var role = TrialCharacter(true);
            if (role && role.enemyPreviewModelBinding != null && role.enemyPreviewModelBinding.HasValue)
                return role.enemyPreviewModelBinding;
            bool useSkillModel = !enemyTrial.selected && (!graph.libraryCharacter || graph.libraryCharacter == role);
            return useSkillModel ? (graph as OriginalSkillGraph)?.previewEnemyBinding : null;
        }

        private GameObject TrialEnemyModel() => SkillPrefabField.Resolve(TrialEnemyModelBinding());

        private void DrawTrialRole(bool enemy, bool hiddenOpponent = false)
        {
            var config = enemy ? enemyTrial : friendlyTrial;
            var camp = enemy ? SkillLibraryCharacter.Camp.Enemy : SkillLibraryCharacter.Camp.Friendly;
            var roles = LibraryRoles.Where(c => c.camp == camp).ToArray();
            string side = enemy ? "敌方" : "友方";
            int current = Array.IndexOf(roles, config.selected) + 1;
            var labels = roles.Select(c => c.name + " · " + (string.IsNullOrEmpty(c.entityUid) ? "未绑定" : c.entityUid))
                .Prepend("自动（技能所属角色或场景默认）").ToArray();
            int index = EditorGUILayout.Popup(side + "角色", current, labels);
            if (index != current) config.selected = index == 0 ? null : roles[index - 1];
            var role = TrialCharacter(enemy);
            var template = TrialTemplate(enemy);
            config.UseTemplate(template);
            if (template == null)
            {
                EditorGUILayout.HelpBox(side + "角色 " + (role ? role.name : "") + " 缺少有效的 MCC 实体绑定。", MessageType.Warning);
                foreach (var field in config.values)
                    EditorGUILayout.LabelField(config.templateUid + " · " + field.uid, field.value + "（恢复该实体绑定后生效）");
                return;
            }
            string name = role ? role.name : enemy ? "敌方" : "友方";
            if (hiddenOpponent)
            {
                EditorGUILayout.LabelField("空场的" + side + "角色", name + " · " + template.uid + "（初始化站位后隐藏）");
                foreach (var field in config.values) EditorGUILayout.LabelField("已存覆盖 · " + field.uid, field.value.ToString());
                return;
            }
            DrawPassiveSlots(side, config.passives, ref config.showPassives);
            config.expanded = EditorGUILayout.Foldout(config.expanded, name + "（" + template.uid + "） · 临时基础值", true);
            if (!config.expanded) return;
            using (new EditorGUI.IndentLevelScope())
            {
                var defs = GameManager.AttributeData;
                EditorGUILayout.LabelField("模板初值", TrialStatLine(template, false), EditorStyles.wordWrappedMiniLabel);
                if (!defs)
                {
                    EditorGUILayout.HelpBox("绑定 MCC 属性库后可编辑临时覆盖。", MessageType.Warning);
                    foreach (var field in config.values) EditorGUILayout.LabelField(field.uid, field.value.ToString());
                    return;
                }
                var numbers = template.Attributes.Where(a => defs.AttributeList.Any(d => d.uid == a.uid && !d.stringValue)).ToArray();
                bool hasExplicitChp = config.values.Any(v => v.uid == "chp");
                foreach (var field in config.values.ToArray())
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        var definition = defs.AttributeList.Find(a => a.uid == field.uid);
                        if (!numbers.Any(a => a.uid == field.uid))
                            EditorGUILayout.LabelField(field.uid, field.value + "（当前模板缺少对应数值属性）");
                        else
                        {
                            float next = EditorGUILayout.DelayedFloatField(definition.name + " · " + field.uid, field.value);
                            if (Finite(next)) field.value = next;
                        }
                        if (GUILayout.Button("恢复", GUILayout.Width(48))) config.values.Remove(field);
                    }
                    if (field.uid == "hp" && !hasExplicitChp && numbers.Any(a => a.uid == "chp"))
                        EditorGUILayout.LabelField($"未单独覆盖 chp 时，试放开场当前生命将自动满血（{field.value:0.##}）", EditorStyles.wordWrappedMiniLabel);
                }
                var available = numbers.Where(a => config.values.All(v => v.uid != a.uid)).ToArray();
                if (available.Length > 0)
                {
                    var options = available.Select(a => defs.GetAttribute(a.uid).name + " · " + a.uid).Prepend("选择要覆盖的数值").ToArray();
                    int add = EditorGUILayout.Popup("临时覆盖", 0, options);
                    if (add > 0)
                    {
                        var entry = available[add - 1];
                        config.values.Add(new TrialValue { uid = entry.uid, value = entry.floatValue });
                    }
                }
            }
        }

        [SerializeField] private List<TrialPassiveSlot> sceneDealerPassives = new(), sceneTargetPassives = new();
        private bool showDealerPassives, showTargetPassives;
        private readonly Dictionary<ulong, string> passiveTrialActors = new();
        private readonly List<string> passiveNotices = new();
        private readonly List<PassiveSkillRunner.EquippedPassiveInfo> passiveInfos = new();
        private float passiveTrialStart;

        private static void DrawPassiveSlots(string side, List<TrialPassiveSlot> slots, ref bool expanded)
        {
            expanded = EditorGUILayout.Foldout(expanded, side + " · 试放挂载被动技能（" + slots.Count + "）", true);
            if (!expanded) return;
            foreach (var slot in slots.ToArray())
            {
                using var box = new EditorGUILayout.VerticalScope(EditorStyles.helpBox);
                SkillPassiveField.Draw("被动技能", slot.binding, v => slot.binding = v);
                if (SkillPassiveField.Resolve(slot.binding) is PassiveSkillGraph passive)
                    DrawVariableOverrides(passive.dynamicVariables, slot.variableOverrides, write => write());
                using var row = new EditorGUILayout.HorizontalScope();
                slot.level = Mathf.Max(1, EditorGUILayout.IntField("等级", slot.level));
                slot.enabled = GUILayout.Toggle(slot.enabled, "启用");
                if (GUILayout.Button("移除")) slots.Remove(slot);
            }
            if (GUILayout.Button("添加被动技能")) slots.Add(new TrialPassiveSlot());
        }

        internal void MountPreviewPassives(params (EntityComponent actor, List<TrialPassiveSlot> slots)[] participants)
        {
            PassiveSkillRunner.OnPassiveTriggered -= RecordPassiveTrigger;
            passiveTrialActors.Clear();
            passiveNotices.Clear();
            passiveTrialStart = Time.time;
            PassiveSkillRunner.OnPassiveTriggered += RecordPassiveTrigger;
            var roles = participants.Where(p => p.actor && p.actor.isActiveAndEnabled && p.actor.mData != null)
                .GroupBy(p => p.actor.mData.RuntimeId).ToArray();
            foreach (var role in roles)
            {
                ulong id = role.Key;
                var actor = role.First().actor;
                passiveTrialActors[id] = actor.name;
                PassiveSkillRunner.ClearEquipped(id);
                foreach (var slot in role.Select(p => p.slots).Where(s => s != null).Distinct().SelectMany(s => s))
                {
                    if (slot?.enabled != true) continue;
                    var asset = SkillPassiveField.Resolve(slot.binding) as PassiveSkillGraph;
                    if (!asset || PassiveSkillRunner.Equip(id, asset, slot.level, false, slot.variableOverrides) == 0)
                        passiveNotices.Add(actor.name + " · 无法挂载被动技能：" + slot.binding?.path);
                }
            }
            foreach (var role in roles)
            {
                var actor = role.First().actor;
                if (actor && actor.isActiveAndEnabled && GameManager.GetEntityByRuntimeId(role.Key) != null)
                    CombatPassiveEventBus.NotifyBattleEnter(role.Key, actor.gameObject.scene);
            }
        }

        private void RecordPassiveTrigger(PassiveSkillRunner.PassiveTriggeredNotice notice)
        {
            if (!passiveTrialActors.TryGetValue(notice.OwnerRuntimeId, out var actor)) return;
            passiveNotices.Add($"[被动触发] 约 {Time.time - passiveTrialStart:0.00} 秒 · {actor} 触发《{notice.PassiveName}》Lv.{notice.Level}（第 {notice.TriggerCount} 次）");
            Repaint();
        }

        private void DrawPassiveReadout()
        {
            if (!Application.isPlaying) return;
            foreach (var pair in passiveTrialActors)
            {
                PassiveSkillRunner.GetEquippedInfos(pair.Key, passiveInfos);
                foreach (var info in passiveInfos)
                    EditorGUILayout.LabelField(pair.Value, $"《{info.Name}》Lv.{info.Level} · 已触发 {info.TriggerCount} 次 · 冷却剩余 {info.CooldownRemaining:0.0}s");
            }
            foreach (var notice in passiveNotices) EditorGUILayout.LabelField(notice, EditorStyles.wordWrappedLabel);
        }

        private static string OpeningStats(EntityComponent actor)
        {
            return actor.uid + " · " + TrialStatLine(actor.mData, true);
        }

        private static readonly (string key, string label)[] TrialStats =
            { ("atk", "攻"), ("def", "防"), ("chp", "当前生命"), ("hp", "生命上限") };

        private static string TrialStatLine(Entity entity, bool live)
        {
            var fields = new List<string>();
            foreach (var stat in TrialStats)
            {
                var value = entity.Attributes.Find(a => a.uid == stat.key);
                if (value == null) continue;
                string text = live ? entity.GetAttributeFloat(stat.key).ToString("0.##") : value.isFixed ? value.floatValue.ToString("0.##")
                    : value.minValue.ToString("0.##") + "–" + value.maxValue.ToString("0.##");
                fields.Add(stat.label + " " + text);
            }
            return string.Join("，", fields);
        }
    }
}
