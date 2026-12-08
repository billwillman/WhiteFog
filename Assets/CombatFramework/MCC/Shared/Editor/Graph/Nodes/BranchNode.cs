using UnityEngine;
using UnityEditor.Experimental.GraphView;
using UnityEngine.UIElements;
using UnityEditor;
using System;

namespace SoftKitty
{
    public class BranchNode : NodeBaseEditor
    {
        private Branch m_data;
        public Branch data => m_data;

        public BranchNode(Branch _branch)
        {
            m_data = _branch;
        }

        public override void Init()
        {
            titleIcon.style.backgroundImage = new StyleBackground(mainDataObject.NodeIconSprites[6]);
            titleContainer.style.backgroundColor = new StyleColor(new Color(0.1F, 0.5F, 0.45F, 1F));

            VisualTreeAsset uiAsset = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>("Assets/CombatFramework/MCC/Shared/Editor/Graph/UXML/BranchNode.uxml");
            baseSettings = InstantiateSettings(uiAsset);
            baseSettings.style.width = 250;
            baseSettings.style.height = 45;
            var typeField = baseSettings.Q<DropdownField>("Type");
            Label formulaWarn = null;
            bool isFormula = mainDataObject is SkillFormula;
            if (isFormula && m_data.Type == BranchType.Variable)
            {
                typeField.choices.Clear();
                typeField.choices.Add(BranchType.Variable.ToString());
                typeField.index = 0;
                typeField.value = BranchType.Variable.ToString();
                typeField.SetEnabled(false);
                typeField.tooltip = "数值公式图仅支持数值分支（Variable）。";
            }
            else
            {
                typeField.choices.Clear();
                typeField.choices.AddRange(Enum.GetNames(typeof(BranchType)));
                typeField.index = (int)m_data.Type;
                typeField.value = m_data.Type.ToString();
                if (isFormula)
                {
                    formulaWarn = new Label("公式图仅支持数值分支（Variable），请切换为 Variable。")
                    {
                        style = { color = new Color(1f, 0.72f, 0.25f), whiteSpace = WhiteSpace.Normal, marginLeft = 8, marginRight = 8, marginBottom = 4 }
                    };
                }
            }
            typeField.RegisterValueChangedCallback(x =>
            {
                if (x.target is not DropdownField dropdown) return;
                if (Enum.TryParse<BranchType>(dropdown.value, out var parsed))
                    m_data.Type = parsed;
                else
                    m_data.Type = (BranchType)Mathf.Clamp(dropdown.index, 0, Enum.GetValues(typeof(BranchType)).Length - 1);
                m_data.FormatPort();
                FormatType(true);
                if (isFormula && m_data.Type == BranchType.Variable)
                {
                    dropdown.choices.Clear();
                    dropdown.choices.Add(BranchType.Variable.ToString());
                    dropdown.SetValueWithoutNotify(BranchType.Variable.ToString());
                    dropdown.SetEnabled(false);
                    dropdown.tooltip = "数值公式图仅支持数值分支（Variable）。";
                    if (formulaWarn != null) formulaWarn.style.display = DisplayStyle.None;
                }
                mainDataObject?.InvalidateCompiledGraph();
                RefreshExpandedState();
            });
            FormatType(false);
            renameButton.style.display = DisplayStyle.None;
            extensionContainer.Add(baseSettings);
            if (formulaWarn != null) extensionContainer.Add(formulaWarn);
            RefreshExpandedState();
        }

        private void DisconnectAll()
        {

        }

        private void FormatType(bool _disConnect)
        {
            title = GraphEditorText.TypedTitle("Branch", m_data.Type.ToString());
            for (int i = 2; i >= 0; i--)
            {
                if(_disConnect) DisconnectInput(i);
                if (inputContainer.Contains(input[i])) inputContainer.Remove(input[i]);
                input.RemoveAt(i);
            }
            for (int i = 1; i >= 0; i--)
            {
                if (_disConnect) DisconnectOutput(i);
                if (outputContainer.Contains(output[i])) outputContainer.Remove(output[i]);
                output.RemoveAt(i);
            }
            
            InitPort();
            input[1].portColor = portColors[m_data.inputPort[1].Type];
            input[2].portColor = portColors[m_data.inputPort[2].Type];
            input[2].style.display = (m_data.Type!= BranchType.Action ? DisplayStyle.Flex : DisplayStyle.None);
            output[0].portColor = portColors[m_data.outputPort[0].Type];
            output[1].portColor = portColors[m_data.outputPort[0].Type];
            output[1].style.display = (m_data.Type == BranchType.Action ? DisplayStyle.Flex : DisplayStyle.None);

        }



    }
}
