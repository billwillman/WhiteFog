using UnityEngine;
using UnityEditor.Experimental.GraphView;
using UnityEngine.UIElements;
using UnityEditor;
using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;

namespace SoftKitty
{
    public class ActionNode : CustomNodeEditor
    {
        private Action m_data;
        public Action data => m_data;
        public ActionNode(Action _action)
        {
            m_data = _action;
            if (_action.ClassName == "BoneHitbox" || _action.ClassName == "RedirectProjectile" || SkillProjectile.IsLaunch(_action) || SkillProjectile.IsImpactLaunch(_action)) _action.EnsureArrivalPort();
        }
       

        void CountUp()
        {
            baseSettings.Q<IntegerField>("Count").value++;
        }

        void CountDown()
        {
            baseSettings.Q<IntegerField>("Count").value--;
        }



        public override void Init()
        {
            titleIcon.style.backgroundImage = new StyleBackground(mainDataObject.NodeIconSprites[1]);
            titleContainer.style.backgroundColor = new StyleColor(new Color(0.4F, 0.2F, 0.2F, 1F));

            VisualTreeAsset uiAsset = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>("Assets/CombatFramework/MCC/Shared/Editor/Graph/UXML/ActionNode.uxml");
            baseSettings = InstantiateSettings(uiAsset);
            baseSettings.style.width = 250;
            baseSettings.Q<DropdownField>("Type").choices.Clear();
            baseSettings.Q<DropdownField>("Type").choices.AddRange(mainDataObject.ActionClassNames);
            baseSettings.Q<DropdownField>("Type").index = mainDataObject.ActionClassNames.IndexOf(m_data.ClassName);
            baseSettings.Q<DropdownField>("Type").value = m_data.ClassName;
            baseSettings.Q<DropdownField>("Type").RegisterValueChangedCallback(x =>
            {
                if (x.target is not DropdownField) return;
                Undo.RegisterCompleteObjectUndo(mainDataObject, "切换动作");
                m_data.ClassName = x.newValue;
                var execParents = SkillWorkbench.ExecutionSources(mainDataObject.RootSet)[m_data.Uid + "#0"].ToArray();
                bool onlySampledPointParent = execParents.Length > 0 && execParents.All(p => SkillWorkbench.IsSampledPointOnlyParent(mainDataObject.RootSet, p));
                if (onlySampledPointParent && m_data.ClassName == "OriginalSkillVisual")
                {
                    while (m_data.IntValues.Count == 0) m_data.IntValues.Add(6);
                    m_data.IntValues[0] = 6;
                }
                InitializeSelectionRule();
                if (m_data.ClassName == "Projectile") m_data.requiresProjectileSnap = true;
                if (m_data.ClassName == "SampleAreaPoints") m_data.areaPointSample ??= new AreaPointSampleSettings();
                DeleteAllCustomPort(m_data,1);
                m_data.ResetInputPortSetting();
                if (onlySampledPointParent)
                    SkillWorkbench.ApplyDefaultSampledPointBinding(mainDataObject.RootSet, m_data, execParents[0]);
                if (mainDataObject is PassiveSkillGraph passive)
                {
                    SkillWorkbench.InitializePassiveInputs(passive, m_data);
                    if (onlySampledPointParent)
                        SkillWorkbench.ApplyDefaultSampledPointBinding(mainDataObject.RootSet, m_data, execParents[0]);
                    EditorUtility.SetDirty(passive);
                    MasterGraphWindow.ReloadGraph(passive);
                    return;
                }
                RefreshProjectilePort();
                LoadClassInterface(m_data,"Action",1);
                DrawFormulaLinks();
                var view = GetFirstAncestorOfType<MasterGraphView>();
                if (m_data.ClassName == "TriggerHitReaction")
                    foreach (var parent in SkillWorkbench.ExecutionSources(mainDataObject.RootSet)[m_data.Uid + "#0"])
                        SkillWorkbench.BindNewReactionTiming(parent, m_data);
                EditorUtility.SetDirty(mainDataObject);
                view?.RefreshHitLinks();
            });

            baseSettings.Q<DropdownField>("ExcuteType").choices.Clear();
            baseSettings.Q<DropdownField>("ExcuteType").choices.AddRange(Enum.GetNames(typeof(ActionType)));
            baseSettings.Q<DropdownField>("ExcuteType").value = m_data.Type.ToString();
            baseSettings.Q<DropdownField>("ExcuteType").index = (int)m_data.Type;
            baseSettings.Q<DropdownField>("ExcuteType").RegisterValueChangedCallback(x =>
            {
                if (x.target is not DropdownField) return;
                m_data.Type =(ActionType)((DropdownField)x.target).index;
                FormatType();
            });

            baseSettings.Q<Button>("AdjustUp").clicked += CountUp;
            baseSettings.Q<Button>("AdjustDown").clicked += CountDown;

            baseSettings.Q<FloatField>("WaitTime").value = m_data.WaitTime;
            baseSettings.Q<FloatField>("WaitTime").RegisterValueChangedCallback(x =>
            {
                m_data.WaitTime = x.newValue;
                if (SkillWorkbench.IsSourceTime(m_data)) DrawFormulaLinks();
                if (SkillWorkbench.IsHitSource(m_data, mainDataObject)) GetFirstAncestorOfType<MasterGraphView>()?.RefreshHitLinks();
            });

            baseSettings.Q<IntegerField>("Count").value = m_data.Count;
            baseSettings.Q<IntegerField>("Count").RegisterValueChangedCallback(x =>
            {
                m_data.Count =x.newValue;
            });

            baseSettings.Q<FloatField>("KeepTime").value = m_data.KeepTime;
            baseSettings.Q<FloatField>("KeepTime").RegisterValueChangedCallback(x =>
            {
                m_data.KeepTime = x.newValue;
            });

            baseSettings.Q<FloatField>("IntervalTime").value = m_data.Interval;
            baseSettings.Q<FloatField>("IntervalTime").RegisterValueChangedCallback(x =>
            {
                m_data.Interval = x.newValue;
            });
            FormatType();
            extensionContainer.Add(baseSettings);
            InitializeSelectionRule();
            m_data.ResetInputPortSetting();
            LoadClassInterface(m_data,"Action",1);
            if (SkillWorkbench.IsHitSource(m_data, mainDataObject) && output.Count == 0) RefreshProjectilePort();
            DrawFormulaLinks();
            RefreshExpandedState();
        }

        private void InitializeSelectionRule()
        {
            if (mainDataObject is PassiveSkillGraph)
            {
                SkillWorkbench.LockPassiveImpact(m_data);
                if (m_data.ClassName is "SelectTarget" or "CountTargets")
                    m_data.selectionRules ??= SkillTargetSelection.CreateForHitReaction(false);
            }
            else if (!SkillWorkbench.HasCastTargetRoster(mainDataObject) && m_data.ClassName is "SelectTarget" or "CountTargets" && m_data.selectionRules == null)
                m_data.selectionRules = SkillTargetSelection.CreateForHitReaction(
                    SkillWorkbench.AfterProjectileContact(mainDataObject.RootSet, m_data));
        }

        protected override void OnIntegerSettingChanged(string uid)
        {
            if (uid == "stage" && SkillProjectile.IsLaunch(m_data)) m_data.requiresProjectileSnap = true;
            if (uid == "action" && m_data.ClassName == "OverTimeEffect")
            {
                m_data.EnsureStatusRemovalPort();
                RefreshProjectilePort();
                GetFirstAncestorOfType<MasterGraphView>()?.RefreshHitLinks();
            }
            if ((uid == "stage" || uid == "cue") && m_data.ClassName == "OriginalSkillVisual" ||
                uid == "AnimType" && m_data.ClassName == "Animation" ||
                uid == "style" && (m_data.ClassName == "SkillImpact" || m_data.ClassName == "FormulaImpact"))
            {
                RefreshProjectilePort();
                DrawFormulaLinks();
                GetFirstAncestorOfType<MasterGraphView>()?.RefreshHitLinks();
            }
        }

        private void RefreshProjectilePort()
        {
            if (SkillWorkbench.IsHitSource(m_data, mainDataObject))
            {
                m_data.EnsureArrivalPort();
                if (output.Count > 0) return;
                var port = InstantiatePort(Orientation.Horizontal, Direction.Output, Port.Capacity.Multi, typeof(NodeBase));
                port.portName = m_data.outputPort[0].Name;
                port.portColor = portColors[m_data.outputPort[0].Type];
                output.Add(port);
                outputContainer.Add(port);
            }
            // A mode or effect change can temporarily disable the event. Keep authored wires.
            else if (m_data.outputPort.Count > 0 && m_data.outputPort[0].uid.Count == 0)
            {
                if (output.Count > 0)
                {
                    DisconnectOutput(0);
                    outputContainer.Remove(output[0]);
                    output.RemoveAt(0);
                }
                m_data.outputPort.Clear();
            }
            RefreshPorts();
        }

        internal void RefreshHitLinks(MasterGraphView view, IEnumerable<NodeBase> sources)
        {
            extensionContainer.Q<VisualElement>("hitLinks")?.RemoveFromHierarchy();
            var sourceArr = sources.ToArray();
            var type = baseSettings.Q<DropdownField>("Type");
            bool onlySampledPoint = sourceArr.Length > 0 &&
                sourceArr.All(s => SkillWorkbench.IsSampledPointOnlyParent(mainDataObject.RootSet, s));
            bool allowFeedback = mainDataObject is not PassiveSkillGraph &&
                (m_data.ClassName == "TriggerHitReaction" || (!onlySampledPoint && sourceArr.Any(source => SkillWorkbench.CanAddReactionFeedback(mainDataObject, source))));
            var desiredChoices = new List<string>(mainDataObject.ActionClassNames.Count + 1);
            foreach (var cls in mainDataObject.ActionClassNames)
            {
                if (cls == m_data.ClassName)
                {
                    desiredChoices.Add(cls);
                    continue;
                }
                if (onlySampledPoint && !SkillWorkbench.IsSampledPointAllowedClass(cls)) continue;
                if (cls == "TriggerHitReaction" && !allowFeedback) continue;
                desiredChoices.Add(cls);
            }
            if (allowFeedback && !desiredChoices.Contains("TriggerHitReaction"))
                desiredChoices.Add("TriggerHitReaction");
            if (!desiredChoices.Contains(m_data.ClassName) && !string.IsNullOrEmpty(m_data.ClassName))
                desiredChoices.Add(m_data.ClassName);
            if (!type.choices.SequenceEqual(desiredChoices))
            {
                type.choices.Clear();
                type.choices.AddRange(desiredChoices);
                type.SetValueWithoutNotify(m_data.ClassName);
            }
            bool emits = SkillWorkbench.IsHitSource(m_data, mainDataObject);
            var parents = sourceArr.Where(n => SkillWorkbench.IsHitSource(n, mainDataObject)).OfType<Action>().Distinct().ToArray();
            var color = new Color(.97f, .69f, .28f);
            if (input.Count > 0)
            {
                bool onlyHits = parents.Length > 0 && sourceArr.All(s => SkillWorkbench.IsHitSource(s, mainDataObject));
                input[0].portName = onlyHits ? (parents.Any(p => p.ClassName is "SelectTarget" or "CountTargets" or "SampleAreaPoints" || p.ProducesStatusRemovalResult) ? "事件输入" : "命中输入") : GraphEditorText.Localize(m_data.inputPort[0].Name);
                input[0].portColor = parents.Length > 0 ? color : portColors[m_data.inputPort[0].Type];
            }
            if (output.Count > 0)
            {
                string requirement = SkillWorkbench.HitActionPrerequisite(m_data, mainDataObject);
                output[0].style.display = requirement != null && m_data.outputPort[0].uid.Count == 0
                    ? DisplayStyle.None : DisplayStyle.Flex;
                output[0].SetEnabled(requirement == null);
                output[0].tooltip = requirement ?? SkillWorkbench.HitEventName(m_data);
                output[0].portName = requirement == null ? SkillWorkbench.HitEventName(m_data) : "事件未启用";
                output[0].portColor = emits ? color : portColors[m_data.outputPort[0].Type];
            }
            if (parents.Length == 0 && (!emits || m_data.EmitsSettledHit && m_data.outputPort.FirstOrDefault()?.uid.Count == 0)) return;
            var panel = new VisualElement { name = "hitLinks" };
            var heading = new Label(emits ? SkillWorkbench.HitSourceLabel(m_data) : SkillWorkbench.HitActionLabel(m_data));
            heading.style.unityFontStyleAndWeight = FontStyle.Bold;
            panel.Add(heading);
            void Link(string uid, string text)
            {
                var button = new Button(() => view.FocusNode(uid)) { text = text, tooltip = "定位 " + uid };
                button.style.whiteSpace = WhiteSpace.Normal;
                button.style.height = StyleKeyword.Auto;
                panel.Add(button);
            }
            foreach (var parent in parents)
                Link(parent.Uid, "触发事件  " + SkillWorkbench.HitEventSource(parent) + SkillWorkbench.HitTiming(parent, m_data));
            if (m_data.ClassName == "FormulaImpact") panel.Add(new Label(SkillWorkbench.CalculationSource(m_data)));
            if (emits)
            {
                var links = m_data.outputPort.FirstOrDefault()?.uid;
                if (links == null || links.Count == 0)
                {
                    if (!m_data.EmitsSettledHit) panel.Add(new Label("未连接命中动作"));
                }
                else foreach (var link in links)
                {
                    string uid = link.Split('#')[0];
                    if (!view.NodeDic.TryGetValue(uid, out var child)) continue;
                    string target = child is ActionNode a ? SkillWorkbench.HitActionLabel(a.data) : child.title + " " + uid;
                    if (child is ActionNode impact && impact.data.ClassName == "FormulaImpact")
                        target += "\n" + SkillWorkbench.CalculationSource(impact.data);
                    string when = child is ActionNode childAction ? SkillWorkbench.HitTiming(m_data, childAction.data) : "";
                    Link(uid, SkillWorkbench.HitEventName(m_data) + when + " → " + target);
                }
            }
            extensionContainer.Insert(0, panel);
        }

        internal void DisconnectWallOutput()
        {
            if (output.Count == 0) return;
            DisconnectOutput(0);
            outputContainer.Remove(output[0]);
            output.RemoveAt(0);
        }

        internal void ApplyReactionEdit(System.Action write)
        {
            var reaction = (HitReactionGraph)mainDataObject;
            bool hadWallPort = m_data.knockback?.enableWallCheck == true;
            Undo.RegisterCompleteObjectUndo(reaction, "编辑受击动作");
            write();
            reaction.RefreshAutoDuration();
            reaction.InvalidateCompiledGraph();
            EditorUtility.SetDirty(reaction);
            if (reaction.autoSave) reaction.pendingSave = true;
            RefreshKnockbackInputs();
            if (m_data.ClassName != "HitKnockback" || hadWallPort == m_data.knockback.enableWallCheck) return;
            RefreshProjectilePort();
            // Rebuild both ends of all connections, including cards removed by orphan cleanup.
            EditorApplication.delayCall += () => MasterGraphWindow.ReloadGraph(reaction);
        }

        private void RefreshKnockbackInputs()
        {
            if (m_data.ClassName != "HitKnockback" || !customItemDic.TryGetValue("multiplier", out var field)) return;
            bool fixedMode = m_data.knockback?.distanceMode == HitKnockbackSettings.DistanceMode.FixedDistance;
            field.style.display = fixedMode || m_data.inputPort[2].uid.Count > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            field.SetEnabled(fixedMode);
            field.tooltip = fixedMode ? "固定退距的数值倍率" : "已存连线仅在固定退距模式生效";
        }

        private void DrawFormulaLinks()
        {
            RefreshKnockbackInputs();
            extensionContainer.Q<IMGUIContainer>("buffVariables")?.RemoveFromHierarchy();
            if (m_data.ClassName == "OverTimeEffect")
            {
                var buffPanel = new IMGUIContainer(() =>
                {
                    using var disabled = new EditorGUI.DisabledScope(EditorApplication.isPlaying);
                    SkillWorkbench.DrawStatusActionScope(m_data, write => SkillWorkbench.EditGraphVariables(mainDataObject, write));
                    if (customItemDic.TryGetValue("id", out var statusId))
                        statusId.style.display = SkillWorkbench.UsesStatusTag(m_data) ? DisplayStyle.None : DisplayStyle.Flex;
                    SkillWorkbench.DrawBuffOverrides(mainDataObject, m_data,
                        write => SkillWorkbench.EditGraphVariables(mainDataObject, write));
                }) { name = "buffVariables" };
                buffPanel.style.width = 290;
                extensionContainer.Add(buffPanel);
            }
            extensionContainer.Q<IMGUIContainer>("reactionSettings")?.RemoveFromHierarchy();
            if (mainDataObject is HitReactionGraph reaction)
            {
                var reactionPanel = new IMGUIContainer(() =>
                {
                    using var disabled = new EditorGUI.DisabledScope(EditorApplication.isPlaying);
                    SkillWorkbench.DrawReactionSettings(reaction, m_data, ApplyReactionEdit, DisconnectWallOutput);
                }) { name = "reactionSettings" };
                reactionPanel.style.width = 250;
                extensionContainer.Add(reactionPanel);
            }
            extensionContainer.Q<IMGUIContainer>("passiveSnapshot")?.RemoveFromHierarchy();
            if (mainDataObject is PassiveSkillGraph passiveOwner && SkillWorkbench.SupportsPassiveSnapshotSetting(m_data))
            {
                var passivePanel = new IMGUIContainer(() =>
                {
                    using var disabled = new EditorGUI.DisabledScope(EditorApplication.isPlaying);
                    SkillWorkbench.DrawPassiveActionSnapshotField(passiveOwner, m_data, write =>
                    {
                        Undo.RegisterCompleteObjectUndo(passiveOwner, "修改被动属性快照来源");
                        write();
                        passiveOwner.InvalidateCompiledGraph();
                        EditorUtility.SetDirty(passiveOwner);
                        if (passiveOwner.autoSave) passiveOwner.pendingSave = true;
                    });
                }) { name = "passiveSnapshot" };
                passivePanel.style.width = 250;
                extensionContainer.Add(passivePanel);
            }
            extensionContainer.Q<IMGUIContainer>("projectileAimRule")?.RemoveFromHierarchy();
            if (SkillProjectile.IsLaunch(m_data) || SkillProjectile.IsImpactLaunch(m_data))
            {
                var aim = new IMGUIContainer(() =>
                {
                    using (new EditorGUI.DisabledScope(EditorApplication.isPlaying))
                        SkillWorkbench.DrawProjectileAimSource(m_data, write =>
                        {
                            Undo.RegisterCompleteObjectUndo(mainDataObject, "修改投射物瞄准规则");
                            write();
                            mainDataObject.InvalidateCompiledGraph();
                            EditorUtility.SetDirty(mainDataObject);
                            if (mainDataObject.autoSave) mainDataObject.pendingSave = true;
                        }, mainDataObject.CastTargetLimit, mainDataObject);
                }) { name = "projectileAimRule" };
                aim.style.width = 250;
                extensionContainer.Add(aim);
            }
            extensionContainer.Q<IMGUIContainer>("hitReactionKey")?.RemoveFromHierarchy();
            if (m_data.ClassName == "TriggerHitReaction")
            {
                var keyField = new IMGUIContainer(() =>
                {
                    using var disabled = new EditorGUI.DisabledScope(EditorApplication.isPlaying);
                    SkillWorkbench.DrawHitReactionKeyField(mainDataObject, m_data, compact: true);
                }) { name = "hitReactionKey" };
                keyField.style.width = 250;
                extensionContainer.Add(keyField);
            }
            extensionContainer.Q<IMGUIContainer>("motionSummary")?.RemoveFromHierarchy();
            extensionContainer.Q<VisualElement>("formulaLinks")?.RemoveFromHierarchy();
            if (SkillWorkbench.IsSourceTime(m_data))
            {
                var help = new Label(SkillWorkbench.SourceTimeHelp(m_data)) { name = "formulaLinks" };
                help.style.width = 250;
                help.style.whiteSpace = WhiteSpace.Normal;
                extensionContainer.Add(help);
                return;
            }
            if (SkillMotion.UsesBinding(m_data))
            {
                var motionGui = new IMGUIContainer(() =>
                {
                    using (new EditorGUI.DisabledScope(EditorApplication.isPlaying))
                        SkillAnimationClipField.DrawNodeMotionSummary(m_data, mainDataObject, write =>
                        {
                            Undo.RegisterCompleteObjectUndo(mainDataObject, "修改动作片段");
                            write();
                            mainDataObject.InvalidateCompiledGraph();
                            EditorUtility.SetDirty(mainDataObject);
                            if (mainDataObject.autoSave) mainDataObject.pendingSave = true;
                        });
                }) { name = "motionSummary" };
                motionGui.style.width = 250;
                extensionContainer.Add(motionGui);
            }
            if (m_data.ClassName == "LinkEffect")
            {
                var linkPanel = new VisualElement { name = "formulaLinks" };
                var fields = new IMGUIContainer(() =>
                {
                    float width = EditorGUIUtility.labelWidth;
                    try
                    {
                        EditorGUIUtility.labelWidth = 100;
                        if (SkillPresentationTargets.UsesRule(m_data, 1)) EditorGUILayout.LabelField("起点按规则选人，保留连线但不读取");
                        if (SkillPresentationTargets.UsesRule(m_data, 2)) EditorGUILayout.LabelField("终点按规则选人，保留连线但不读取");
                        using (new EditorGUI.DisabledScope(EditorApplication.isPlaying))
                            SkillWorkbench.DrawLinkEffect(m_data, write =>
                            {
                                Undo.RegisterCompleteObjectUndo(mainDataObject, "编辑链接特效");
                                write();
                                mainDataObject.InvalidateCompiledGraph();
                                EditorUtility.SetDirty(mainDataObject);
                                if (mainDataObject.autoSave) mainDataObject.pendingSave = true;
                            });
                    }
                    finally { EditorGUIUtility.labelWidth = width; }
                });
                fields.style.width = 250;
                linkPanel.Add(fields);
                linkPanel.Add(new Button(() => SkillWorkbench.OpenAction(mainDataObject, m_data.Uid))
                    { text = "编辑起点和终点选人规则" });
                extensionContainer.Add(linkPanel);
                return;
            }
            if (m_data.ClassName == "RedirectProjectile")
            {
                var edit = new Button(() => SkillWorkbench.OpenAction(mainDataObject, m_data.Uid))
                    { name = "formulaLinks", text = "续飞轨迹 · " + SkillWorkbench.RedirectTrajectorySummary(m_data) };
                extensionContainer.Add(edit);
                return;
            }
            if (m_data.ClassName == "CinemachineTrack")
            {
                var cameraPanel = new VisualElement { name = "formulaLinks" };
                var summary = new Label(SkillWorkbench.CameraTrackSummary(m_data));
                summary.style.width = 250;
                summary.style.whiteSpace = WhiteSpace.Normal;
                cameraPanel.Add(summary);
                cameraPanel.Add(new Button(() => SkillWorkbench.OpenAction(mainDataObject, m_data.Uid))
                    { text = "查看镜头设置" });
                extensionContainer.Add(cameraPanel);
                return;
            }
            if (m_data.ClassName is "ModifySkillCooldown" or "TriggerDerivedSkill" or "SampleAreaPoints" || SkillWorkbench.ReactionOnly(m_data.ClassName) || m_data.ClassName == "TriggerHitReaction" || m_data.ClassName == "BoneHitbox" || m_data.ClassName is "SelectTarget" or "CountTargets" || m_data.ClassName == "Projectile" || m_data.ClassName == "OriginalSkillVisual" || SkillPresentationTargets.Input(m_data) >= 0)
            {
                var edit = new Button(() => SkillWorkbench.OpenAction(mainDataObject, m_data.Uid))
                    { name = "formulaLinks", text = "编辑动作属性" };
                extensionContainer.Add(edit);
                return;
            }
            if (m_data.ClassName == "SkillImpact")
            {
                extensionContainer.Add(new Button(() => SkillWorkbench.OpenAction(mainDataObject, m_data.Uid))
                    { name = "formulaLinks", text = "编辑命中设置" });
                return;
            }
            if (m_data.ClassName != "FormulaImpact") return;
            var panel = new VisualElement { name = "formulaLinks" };
            var config = m_data.calculation;
            if (config == null) panel.Add(new Label("请在工作台配置攻击公式"));
            else
            {
                void Formula(string label, SkillFormula formula, string explanation)
                {
                    var button = new Button(() => MasterGraphWindow.OpenWindow(formula))
                        { text = label + " · " + (formula ? formula.name : "未绑定") };
                    button.SetEnabled(formula);
                    panel.Add(SkillDamageHelp.WithButton(button, label, explanation));
                }
                if (config.EffectiveMode == SkillCalculation.Mode.NativeGraph)
                {
                    var native = config.nativeGraph;
                    var open = new Button(() => MasterGraphWindow.OpenWindow(native))
                        { text = "MCC 原生伤害图 · " + (native ? native.name : "未绑定") };
                    open.SetEnabled(native);
                    panel.Add(open);
                    if (config.nativeParameters != null)
                        foreach (var field in config.nativeParameters)
                            if (field != null) panel.Add(new Label(field.key + " = " + field.value.ToString("G6")));
                }
                else if (config.ActiveFlow || config.UsesLinkedAssets)
                {
                    panel.Add(new Label("技能伤害流程 · " + (config.ActiveFlow ? config.ActiveFlow.name : "动作内置流程")));
                    if (config.independentSegment) panel.Add(new Label("逻辑段 " + config.logicIndex));
                    foreach (var stage in config.GetStageEntries())
                    {
                        if (stage == null || !config.IsStageEnabled(stage.id)) continue;
                        if (stage.kind == SkillDamageFlow.Kind.ModifyDamage && stage.conditionChance)
                            Formula(stage.label + "触发概率", stage.conditionChance, SkillDamageHelp.Condition);
                        if (stage.formula) Formula(stage.label, stage.formula, SkillDamageHelp.Formula(stage.kind));
                        else panel.Add(new Label(stage.label));
                    }
                }
                else panel.Add(new Label("伤害流程 · 未绑定"));
                panel.Add(new Button(() => Selection.activeObject = config.levels)
                    { text = "等级表 · " + (config.levels ? config.levels.name : "未绑定") });
                panel.Add(new Label("各段占比（%）  " + string.Join(" / ", config.segmentPercent)));
            }
            panel.Add(new Button(() => SkillWorkbench.OpenAction(mainDataObject, m_data.Uid)) { text = "配置伤害流程" });
            extensionContainer.Add(panel);
        }


        private void FormatType()
        {
            baseSettings.style.height = m_data.Type == ActionType.Only_Once ? 105 : 165;
            baseSettings.Q<Button>("AdjustUp").style.display = m_data.Type == ActionType.Multiple_Time ? DisplayStyle.Flex : DisplayStyle.None;
            baseSettings.Q<Button>("AdjustDown").style.display = m_data.Type == ActionType.Multiple_Time ? DisplayStyle.Flex : DisplayStyle.None;
            baseSettings.Q<IntegerField>("Count").style.display = m_data.Type == ActionType.Multiple_Time ? DisplayStyle.Flex : DisplayStyle.None;
            baseSettings.Q<FloatField>("KeepTime").style.display = m_data.Type == ActionType.For_X_Seconds ? DisplayStyle.Flex : DisplayStyle.None;
            baseSettings.Q<FloatField>("IntervalTime").style.display = m_data.Type != ActionType.Only_Once ? DisplayStyle.Flex : DisplayStyle.None;
        }


    }
}
