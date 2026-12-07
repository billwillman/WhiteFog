using UnityEngine;
using UnityEditor.Experimental.GraphView;
using UnityEngine.UIElements;
using UnityEditor;
using System;
using System.Collections.Generic;

namespace SoftKitty
{
    public class EntityNode : NodeBaseEditor
    {
        private EntityClass m_data;
        public EntityClass data => m_data;
        private TextField uidField;
        private IntegerField selectedIndexField;


        public EntityNode(EntityClass _entity)
        {
            m_data = _entity;
        }

        public override void Init()
        {
            titleIcon.style.backgroundImage = new StyleBackground(mainDataObject.NodeIconSprites[5]);
            titleContainer.style.backgroundColor = new StyleColor(new Color(0.1F, 0.3F, 0.4F, 1F));

            VisualTreeAsset uiAsset = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>("Assets/CombatFramework/MCC/Shared/Editor/Graph/UXML/EntityNode.uxml");
            baseSettings = InstantiateSettings(uiAsset);
            baseSettings.style.width = 250;
            baseSettings.style.height = 100;
            if (mainDataObject is HitReactionGraph)
            {
                var field = baseSettings.Q<DropdownField>("Type");
                field.formatSelectedValueCallback = GraphEditorText.ReactionRole;
                field.formatListItemCallback = GraphEditorText.ReactionRole;
            }
            baseSettings.Q<DropdownField>("Type").choices.Clear();
            baseSettings.Q<DropdownField>("Type").choices.AddRange(Enum.GetNames(typeof(EntityType)));
            if (mainDataObject is PassiveSkillGraph passive)
            {
                var field = baseSettings.Q<DropdownField>("Type");
                field.choices.Remove(nameof(EntityType.NextCastTarget));
                void UpdateSelectedRole()
                {
                    const string selected = nameof(EntityType.SelectedTarget);
                    if (!SkillWorkbench.PassiveSelectionAvailable(passive, m_data)) field.choices.Remove(selected);
                    else if (!field.choices.Contains(selected)) field.choices.Add(selected);
                }
                UpdateSelectedRole();
                field.RegisterCallback<PointerDownEvent>(_ => UpdateSelectedRole(), TrickleDown.TrickleDown);
                field.formatSelectedValueCallback = SkillWorkbench.PassiveRole;
                field.formatListItemCallback = SkillWorkbench.PassiveRole;
            }
            baseSettings.Q<DropdownField>("Type").value = m_data.Type.ToString();
            baseSettings.Q<DropdownField>("Type").RegisterValueChangedCallback(x =>
            {
                if (x.target is not DropdownField) return;
                Undo.RecordObject(mainDataObject, "修改实体绑定");
                m_data.Type = (EntityType)Enum.Parse(typeof(EntityType), x.newValue);
                mainDataObject.InvalidateCompiledGraph();
                EditorUtility.SetDirty(mainDataObject);
                FormatType();
                RefreshExpandedState();
            });

            uidField= baseSettings.Q<TextField>("Uid");
            uidField.value = m_data.EntityUid;

            selectedIndexField = new IntegerField("名单序号（0=当前）") { value = Mathf.Max(0, m_data.selectedListIndex) };
            selectedIndexField.RegisterValueChangedCallback(evt =>
            {
                int clamped = Mathf.Max(0, evt.newValue);
                if (clamped != evt.newValue) selectedIndexField.SetValueWithoutNotify(clamped);
                if (m_data.selectedListIndex == clamped) return;
                Undo.RecordObject(mainDataObject, "修改已选名单序号");
                m_data.selectedListIndex = clamped;
                mainDataObject.InvalidateCompiledGraph();
                EditorUtility.SetDirty(mainDataObject);
            });
            baseSettings.Add(selectedIndexField);

            FormatType();
            extensionContainer.Add(baseSettings);
            RefreshExpandedState();
        }

        private void FormatType()
        {
            if (m_data.Type == EntityType.Specified)
            {
                baseSettings.style.height = 80;
                uidField.style.display = DisplayStyle.Flex;
                if (selectedIndexField != null) selectedIndexField.style.display = DisplayStyle.None;
            }
            else if (m_data.Type == EntityType.SelectedTarget)
            {
                baseSettings.style.height = 80;
                uidField.style.display = DisplayStyle.None;
                if (selectedIndexField != null)
                {
                    selectedIndexField.SetValueWithoutNotify(Mathf.Max(0, m_data.selectedListIndex));
                    selectedIndexField.style.display = DisplayStyle.Flex;
                }
            }
            else
            {
                baseSettings.style.height = 50;
                uidField.style.display = DisplayStyle.None;
                if (selectedIndexField != null) selectedIndexField.style.display = DisplayStyle.None;
            }
            if (title.Contains("Entity (Player)")|| title.Contains("Entity (Dealer)") || title.Contains("Entity (Target)") || title.Contains("Entity (Specified)"))
            {
                title = GraphEditorText.TypedTitle("Entity", m_data.Type.ToString());
            }
        }

    }
}
