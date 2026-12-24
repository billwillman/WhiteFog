using UnityEngine;
using UnityEditor.Experimental.GraphView;
using UnityEngine.UIElements;
using UnityEditor;
using System.Collections.Generic;
using System;

namespace SoftKitty
{
    public class HandlerNode : CustomNodeEditor
    {
        private Handler m_data;
        public Handler data => m_data;
        public HandlerNode(Handler _handler)
        {
            m_data = _handler;
        }
        private Label StateHintLabel;
        private IntegerField TicksField;
        void TickUp()
        {
            if (TicksField.value < 30)
                TicksField.value++;
        }

        void TickDown()
        {
            if (TicksField.value > 2)
                TicksField.value--;
        }

        public override void Init()
        {
            titleIcon.style.backgroundImage = new StyleBackground(mainDataObject.NodeIconSprites[1]);
            titleContainer.style.backgroundColor = new StyleColor(new Color(0.2F, 0.4F, 0.2F, 1F));

            VisualTreeAsset uiAsset = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>("Assets/CombatFramework/MCC/Shared/Editor/Graph/UXML/HandlerNode.uxml");
            baseSettings = InstantiateSettings(uiAsset);
            baseSettings.style.width = 250;
            baseSettings.style.height = 50;
            StateHintLabel = baseSettings.Q<Label>("StateHint");
            var typeField = baseSettings.Q<DropdownField>("Type");
            typeField.choices.Clear();
            typeField.choices.AddRange(mainDataObject.HandlerClassNames);
            int classIndex = mainDataObject.HandlerClassNames.IndexOf(m_data.ClassName);
            if (classIndex >= 0)
            {
                typeField.index = classIndex;
                typeField.value = m_data.ClassName;
            }
            else
            {
                typeField.SetValueWithoutNotify(m_data.ClassName);
            }
            typeField.RegisterValueChangedCallback(x =>
            {
                if (x.target is not DropdownField) return;
                m_data.ClassName = x.newValue;
                // 按键条件没有实体输入，切换时也要移除旧条件的第一个端口。
                DeleteAllCustomPort(m_data, mainDataObject is PassiveSkillGraph || m_data.ClassName == "IsPressKeyNode" ? 0 : 1);
                m_data.ResetInputPortSetting();
                SkillWorkbench.ApplyNewHandlerDefaults(m_data);
                if (mainDataObject is PassiveSkillGraph passive)
                {
                    SkillWorkbench.InitializePassiveInputs(passive, m_data);
                    EditorUtility.SetDirty(passive);
                    MasterGraphWindow.ReloadGraph(passive);
                    return;
                }
                if (mainDataObject is HitReactionGraph) SkillWorkbench.SetReactionHandlerDefault(m_data);
                mainDataObject?.InvalidateCompiledGraph();
                FormatStateType();
                LoadClassInterface(m_data, "Handler", 0);
            });
            baseSettings.Q<DropdownField>("StateType").choices.Clear();
            baseSettings.Q<DropdownField>("StateType").choices.AddRange(Enum.GetNames(typeof(HandlerStateType)));
            baseSettings.Q<DropdownField>("StateType").index = (int)m_data.StateType;
            baseSettings.Q<DropdownField>("StateType").value = m_data.StateType.ToString();
            baseSettings.Q<DropdownField>("StateType").RegisterValueChangedCallback(x =>
            {
                if (x.target is not DropdownField) return;
                m_data.StateType = (HandlerStateType)((DropdownField)x.target).index;
                mainDataObject?.InvalidateCompiledGraph();
                FormatStateType();
                RefreshExpandedState();
            });
            baseSettings.Q<Button>("TickUp").clicked += TickUp;
            baseSettings.Q<Button>("TickDown").clicked += TickDown;

            TicksField = baseSettings.Q<IntegerField>("Ticks");
            TicksField.value = m_data.xTimeCount;
            TicksField.RegisterValueChangedCallback(x =>
            {
                if (x.newValue < 2 || x.newValue > 30)
                {
                    TicksField.value = Mathf.Clamp(x.newValue, 2, 30);
                    m_data.xTimeCount = TicksField.value;
                }
                else
                {
                    m_data.xTimeCount = x.newValue;
                }
            });
            extensionContainer.Add(baseSettings);
            if (mainDataObject is PassiveSkillGraph && m_data.ClassName is "TriggerSkill" or "PassiveConditionAsset" or "AttributeValue")
                extensionContainer.Add(new IMGUIContainer(() => SkillWorkbench.DrawPassiveHandler(mainDataObject, m_data, write =>
                {
                    Undo.RegisterCompleteObjectUndo(mainDataObject, "编辑被动条件");
                    write();
                    mainDataObject.InvalidateCompiledGraph();
                    EditorUtility.SetDirty(mainDataObject);
                    if (mainDataObject.autoSave) mainDataObject.pendingSave = true;
                })));
            FormatStateType();

            m_data.ResetInputPortSetting();
            extensionContainer.Add(new IMGUIContainer(() =>
            {
                if (m_data.ClassName == "VariableRange" && mainDataObject?.RootSet != null)
                {
                    SkillWorkbench.DrawVariableRangeHint(mainDataObject.RootSet, m_data);
                    return;
                }
                if (m_data.ClassName != "OverTimeEffect") return;
                using var disabled = new EditorGUI.DisabledScope(EditorApplication.isPlaying);
                SkillWorkbench.DrawOverTimeEffectHandler(m_data, write => SkillWorkbench.EditGraphVariables(mainDataObject, write));
            }));
            LoadClassInterface(m_data, "Handler",0);
            RefreshExpandedState();
        }

        private void FormatStateType()
        {
            if (mainDataObject is SkillFormula)
            {
                var stateField = baseSettings.Q<DropdownField>("StateType");
                var hintBox = StateHintLabel?.parent;
                bool validClass = SkillFormula.IsAllowedHandlerClass(m_data.ClassName);
                bool validState = m_data.StateType == HandlerStateType.Default;
                if (validClass && validState)
                {
                    if (stateField != null) stateField.style.display = DisplayStyle.None;
                    TicksField.style.display = DisplayStyle.None;
                    if (hintBox != null) hintBox.style.display = DisplayStyle.None;
                    baseSettings.style.height = 42;
                    return;
                }
                if (stateField != null) stateField.style.display = validState ? DisplayStyle.None : DisplayStyle.Flex;
                TicksField.style.display = DisplayStyle.None;
                if (hintBox != null) hintBox.style.display = DisplayStyle.Flex;
                if (StateHintLabel != null)
                {
                    StateHintLabel.text = !validClass
                        ? "数值公式图仅支持区间判断（VariableRange）与比较变量（VariableCompare），请切换条件类型。"
                        : "数值公式图仅支持即时判断（Default），请将更新方式切换回 Default。";
                }
                baseSettings.style.height = validState ? 115 : 150;
                return;
            }
            switch (m_data.StateType)
            {
                case HandlerStateType.Default:
                    StateHintLabel.text = "条件满足时，向触发器输出一次真。";
                    break;
                case HandlerStateType.Every_X_Time:
                    StateHintLabel.text = "每累计满足指定次数，向触发器输出一次真。";
                    break;
                case HandlerStateType.Keep_1_Frame:
                    StateHintLabel.text = "条件满足时，向触发器持续输出真 1 帧。";
                    break;
                case HandlerStateType.Keep_5_Frame:
                    StateHintLabel.text = "条件满足时，向触发器持续输出真 5 帧。";
                    break;
                case HandlerStateType.Keep_1_Second:
                    StateHintLabel.text = "条件满足时，向触发器持续输出真 1 秒。";
                    break;
                case HandlerStateType.Switch:
                    StateHintLabel.text = "条件满足时输出真，保持到触发器重置。";
                    break;
            }
            TicksField.style.display = m_data.StateType == HandlerStateType.Every_X_Time ? DisplayStyle.Flex : DisplayStyle.None;
            baseSettings.style.height = m_data.StateType== HandlerStateType.Every_X_Time?180:150;
            
        }

    }
}
