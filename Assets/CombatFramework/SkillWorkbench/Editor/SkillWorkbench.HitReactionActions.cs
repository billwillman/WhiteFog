using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;
using Timing = SoftKitty.HitReactionSubTiming;

namespace SoftKitty
{
    public partial class SkillWorkbench
    {
        // Both authoring surfaces snapshot the graph before calling this operation.
        internal static void SetWallCheck(Root root, Action action, bool enabled, System.Action disconnectView = null)
        {
            action.knockback ??= new HitKnockbackSettings();
            action.knockback.enableWallCheck = enabled;
            if (enabled)
            {
                action.EnsureArrivalPort();
                action.outputPort[0].Name = "撞墙触发";
                return;
            }
            if (action.outputPort.Count == 0) return;
            var links = action.outputPort[0].uid.ToArray();
            disconnectView?.Invoke();
            foreach (string link in links)
            {
                string[] parts = link.Split('#');
                var child = LayoutNodes(root).FirstOrDefault(n => n.Uid == parts[0]);
                if (child == null || parts.Length != 2 || !int.TryParse(parts[1], out int port) || port < 0 || port >= child.inputPort.Count) continue;
                Unlink(action, 0, child, port);
                CleanOrphanNodes(root, child);
            }
            action.outputPort.Clear();
        }

        internal static void DrawReactionSettings(HitReactionGraph reaction, Action action, System.Action<System.Action> change,
            System.Action disconnectView = null)
        {
            if (!reaction.entry.interruptCastOnEnter && (action.ClassName == "Animation" || SkillMotion.UsesBinding(action)))
                EditorGUILayout.HelpBox(CastYieldHelp, MessageType.Info);
            if (action.ClassName == "HitBoneTilt")
            {
                var tilt = action.tilt?.Copy() ?? new HitBoneTiltSettings();
                EditorGUI.BeginChangeCheck();
                if (reaction.RootSet.Actions.Any(a => a.ClassName == "Animation" || SkillMotion.UsesBinding(a)))
                    tilt.coexistence = (HitBoneTiltSettings.Coexistence)EditorGUILayout.Popup("与全身受击动画共存", (int)tilt.coexistence,
                        new[] { "全身动画让位或缺失时生效", "始终叠加" });
                else EditorGUILayout.HelpBox("本图未配置全身受击动画，程序化骨骼微倾始终生效。", MessageType.Info);
                tilt.angleMode = (HitBoneTiltSettings.AngleMode)EditorGUILayout.Popup("微倾角度", (int)tilt.angleMode, new[] { "固定角度", "按伤血占最大生命比例" });
                if (tilt.angleMode == HitBoneTiltSettings.AngleMode.FixedAngle)
                    tilt.fixedAngle = EditorGUILayout.Slider("固定角度（度）", tilt.fixedAngle, 0, 55);
                else
                {
                    tilt.fullRatio = EditorGUILayout.Slider("达到最大角度的伤血比例", tilt.fullRatio, .0001f, 1);
                    tilt.minAngle = EditorGUILayout.Slider("最小角度", tilt.minAngle, 0, 55);
                    tilt.maxAngle = EditorGUILayout.Slider("最大角度", tilt.maxAngle, tilt.minAngle, 55);
                }
                tilt.amplifyCritical = EditorGUILayout.Toggle("暴击放大角度", tilt.amplifyCritical);
                if (tilt.amplifyCritical) tilt.critMultiplier = Nonnegative("暴击倍率", tilt.critMultiplier);
                tilt.duration = Nonnegative("恢复时长（秒）", tilt.duration);
                if (EditorGUI.EndChangeCheck()) change(() => action.tilt = tilt);
            }
            if (action.ClassName == "HitLag")
            {
                var lag = action.lag?.Copy() ?? new HitLagSettings();
                EditorGUI.BeginChangeCheck();
                lag.scope = (HitLagSettings.Scope)EditorGUILayout.Popup("顿帧对象", (int)lag.scope, new[] { "仅受击者", "受击者和打击者" });
                if (lag.scope == HitLagSettings.Scope.VictimAndAttacker)
                {
                    lag.maxAttackerDistance = Nonnegative("双方最大距离（米，0 不限）", lag.maxAttackerDistance);
                    lag.oncePerCast = EditorGUILayout.Toggle("打击者每次施法仅一次", lag.oncePerCast);
                }
                else if (lag.oncePerCast || lag.maxAttackerDistance != 3f)
                    EditorGUILayout.LabelField($"已存距离 {lag.maxAttackerDistance} 米、每次施法仅一次 {lag.oncePerCast}，双方顿帧时生效。", EditorStyles.wordWrappedMiniLabel);
                lag.minSpeedScale = EditorGUILayout.Slider("最低播放速度", lag.minSpeedScale, 0, 1);
                lag.holdSeconds = EditorGUILayout.Slider("保持（秒）", lag.holdSeconds, 0, .4f);
                lag.recoverSeconds = EditorGUILayout.Slider("恢复（秒）", lag.recoverSeconds, 0, .4f - lag.holdSeconds);
                if (EditorGUI.EndChangeCheck()) change(() => action.lag = lag);
            }
            if (action.ClassName == "HitKnockback")
            {
                var k = action.knockback?.Copy() ?? new HitKnockbackSettings();
                bool previous = k.enableWallCheck;
                EditorGUI.BeginChangeCheck();
                k.distanceMode = (HitKnockbackSettings.DistanceMode)EditorGUILayout.Popup("退距模式", (int)k.distanceMode, new[] { "按伤血占最大生命比例", "固定距离" });
                if (k.distanceMode == HitKnockbackSettings.DistanceMode.FixedDistance) k.fixedDistance = Nonnegative("固定退距（米）", k.fixedDistance);
                else
                {
                    k.fullDamageHpRatio = EditorGUILayout.Slider("达到最大退距的伤血比例", k.fullDamageHpRatio, .0001f, 1);
                    k.maxDistance = Nonnegative("最大退距（米）", k.maxDistance);
                    k.minDistance = EditorGUILayout.Slider("最小退距（米）", k.minDistance, 0, k.maxDistance);
                    k.includeShieldInRatio = EditorGUILayout.Toggle("计入护盾吸收量", k.includeShieldInRatio);
                }
                k.curveMode = (HitKnockbackSettings.CurveMode)EditorGUILayout.Popup("速度曲线", (int)k.curveMode, new[] { "先快后慢", "匀速" });
                k.duration = Nonnegative("击退时长（秒）", k.duration);
                k.stickToGround = EditorGUILayout.Toggle("沿地面微移", k.stickToGround);
                k.enableWallCheck = SkillFieldHelp.Toggle("开启防穿墙检测", k.enableWallCheck, "碰到后方阻挡物时停止并触发撞墙分支。关闭会断开撞墙连线并清理游离节点，可撤销。");
                if (k.enableWallCheck)
                {
                    int mask = InternalEditorUtility.LayerMaskToConcatenatedLayersMask(k.obstacleLayers);
                    int next = EditorGUILayout.MaskField("阻挡物层", mask, InternalEditorUtility.layers);
                    if (next != mask) k.obstacleLayers = InternalEditorUtility.ConcatenatedLayersMaskToLayerMask(next);
                }
                if (EditorGUI.EndChangeCheck()) change(() =>
                {
                    action.knockback = k;
                    if (previous != k.enableWallCheck) SetWallCheck(reaction.RootSet, action, k.enableWallCheck, disconnectView);
                });
            }
            if (!IsWallDescendant(reaction.RootSet, action)) return;
            if (!reaction.TargetsVictim(action))
            {
                if (action.includeInReactionDuration)
                    EditorGUILayout.HelpBox(reaction.TargetsRole(action, EntityType.Target)
                        ? "当前动作作用于打击者，不计入受击者自身的受击总时长" : "当前动作未直接作用于受击者自身，已存计入设置暂不生效。", MessageType.Info);
                return;
            }
            const string help = "默认不计入。勾选后，在『受击入口』使用自动计算受击总时长时，将该撞墙后动作的耗时计入自动总时长并在撞墙触发时保障其播完；若『受击入口』已勾选手动指定受击总时长，手动填写的时间不受此项影响。";
            bool include = SkillFieldHelp.Toggle("计入受击总时长", action.includeInReactionDuration, help);
            if (include != action.includeInReactionDuration) change(() => action.includeInReactionDuration = include);
            EditorGUILayout.LabelField(help, EditorStyles.wordWrappedMiniLabel);
            if (reaction.entry.overrideDuration) EditorGUILayout.HelpBox("受击入口当前使用手动总时长，此设置在切回自动计算后生效。", MessageType.Info);
        }

        private void DrawReactionAnimationSource(Action action)
        {
            var type = (AnimationAction.AnimTypes)action.IntValues.FirstOrDefault();
            var motion = SkillMotion.For(action, null);
            var labels = new List<string> { "按角色受击动作槽位", "直接播放 Animation Clip", "Animator State" };
            var types = new List<AnimationAction.AnimTypes> { AnimationAction.AnimTypes.CharacterHitSlot,
                AnimationAction.AnimTypes.SkillMotionBinding, AnimationAction.AnimTypes.SkillMotionBinding };
            if (type == AnimationAction.AnimTypes.Legacy || !string.IsNullOrEmpty(action.StringValues.ElementAtOrDefault(0)))
            { labels.Add("已有 Legacy 动画"); types.Add(AnimationAction.AnimTypes.Legacy); }
            if (type == AnimationAction.AnimTypes.Mecanim || !string.IsNullOrEmpty(action.StringValues.ElementAtOrDefault(1)))
            { labels.Add("已有 Mecanim 状态"); types.Add(AnimationAction.AnimTypes.Mecanim); }
            int index = type == AnimationAction.AnimTypes.SkillMotionBinding
                ? (motion.source == SkillMotion.Source.AnimationClip ? 1 : 2) : types.IndexOf(type);
            int next = SkillFieldHelp.Popup("受击动画来源", index, labels.ToArray(), "槽位按播放角色的配置解析。直接播放使用本节点保存的片段或状态。");
            if (next != index) Change(() =>
            {
                Fill(action.IntValues, 0, 0);
                action.IntValues[0] = (int)types[next];
                if (next == 1 || next == 2)
                {
                    motion.source = next == 1 ? SkillMotion.Source.AnimationClip : SkillMotion.Source.AnimatorState;
                    action.motion = motion;
                }
            });
            string id = action.StringValues.ElementAtOrDefault(2) ?? "";
            if (!UsesHitSlot(action))
            {
                if (id.Length != 0) EditorGUILayout.LabelField("已保存的角色槽位", id + "（槽位模式生效）");
                return;
            }
            var slots = LibraryRoles.SelectMany(r => r.hitMotionSlots ?? Array.Empty<HitMotionSlot>())
                .Where(s => !string.IsNullOrEmpty(s?.slotId)).GroupBy(s => s.slotId).Select(g => g.First()).OrderBy(s => s.slotId).ToArray();
            int slot = Array.FindIndex(slots, s => s.slotId == id);
            using (new EditorGUILayout.HorizontalScope())
            {
                string picked = EditorGUILayout.DelayedTextField("受击槽位 ID", id);
                if (picked != id) Change(() => { Fill(action.StringValues, 2, ""); action.StringValues[2] = picked; });
                if (slots.Length > 0 && GUILayout.Button("从角色槽位选取", GUILayout.ExpandWidth(false)))
                {
                    var menu = new GenericMenu();
                    foreach (var s in slots)
                        menu.AddItem(new GUIContent(s.displayName + " · " + s.slotId), id == s.slotId,
                            () => Change(() => { Fill(action.StringValues, 2, ""); action.StringValues[2] = s.slotId; }));
                    menu.ShowAsContext();
                }
            }
            if (slot < 0) EditorGUILayout.HelpBox("当前角色库未定义此槽位，可在「角色属性」为受击角色配置。", MessageType.Info);
            if (motion.CheckConfigOnly() == null)
                EditorGUILayout.LabelField("槽位缺失时的备用动作", motion.source == SkillMotion.Source.AnimationClip ?
                    SkillAnimationClipField.NameOf(motion) : motion.StatePath);
        }

        private static float Nonnegative(string label, float value) => Mathf.Max(0f, EditorGUILayout.DelayedFloatField(label, value));

        private void DrawFeedback(Action action, IEnumerable<NodeBase> parents)
        {
            var sources = parents.Distinct().ToArray();
            bool nativeOuter = sources.OfType<Action>().Any(a => a.ClassName == "FormulaImpact" &&
                a.calculation?.EffectiveMode == SkillCalculation.Mode.NativeGraph);
            using (new EditorGUI.DisabledScope(nativeOuter)) SkillHitReactionField.Draw(action, Change);
            var bound = SkillHitReactionField.Resolve(action.hitReactionBinding);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (bound && GUILayout.Button("打开受击图")) { SelectGraph(bound); GUIUtility.ExitGUI(); }
                if (!nativeOuter && ReactionFolderReady(GameSkillPaths.Current) && GUILayout.Button("新建受击图"))
                    ReactionTemplateMenu(asset => Change(() => action.hitReactionBinding = SkillHitReactionField.FromGraph(asset)));
            }
            if (!nativeOuter && !ReactionFolderReady(GameSkillPaths.Current)) DrawReactionFolder(GameSkillPaths.Current);
            if (sources.Length != 1)
            {
                EditorGUILayout.HelpBox("单个受击反馈节点对应一个触发时机，请连接一个命中或结算分支。已保存的配置保留。", MessageType.Info);
                return;
            }
            var parent = sources[0] as Action;
            if (parent?.ClassName == "FormulaImpact")
            {
                var calc = parent.calculation;
                if (calc?.EffectiveMode == SkillCalculation.Mode.NativeGraph)
                {
                    EditorGUILayout.HelpBox("当前使用 MCC 原生伤害图，请打开原生伤害图在对应结算分支连接受击反馈节点。", MessageType.Info);
                    return;
                }
                if (calc == null) { EditorGUILayout.HelpBox("请先配置上游结算流程。", MessageType.Info); return; }
                bool matched = false;
                void Radio(string label, HitReactionTriggerMode mode, string id, Timing timing)
                {
                    bool selected = (action.hitReactionMode == mode && (mode != HitReactionTriggerMode.Stage ||
                        action.hitReactionStageId == id && action.hitReactionTiming == timing)) ||
                        action.hitReactionMode == HitReactionTriggerMode.Automatic && mode == HitReactionTriggerMode.Stage &&
                        timing == Timing.HealthLost && action.hitReactionTiming == timing && (action.hitReactionStageId == id || string.IsNullOrEmpty(action.hitReactionStageId)) && !matched;
                    matched |= selected;
                    if (GUILayout.Toggle(selected, label, EditorStyles.radioButton) && !selected)
                        Change(() => { action.hitReactionMode = mode; action.hitReactionStageId = id; action.hitReactionTiming = timing; });
                }
                if (SkillProjectile.IsImpactLaunch(parent)) Radio("投射物接触受击体时", HitReactionTriggerMode.ProjectileContact, "", Timing.HealthLost);
                var stages = calc.GetStageEntries() ?? Array.Empty<SkillDamageFlow.Stage>();
                foreach (var stage in stages)
                {
                    if (stage == null || !calc.IsStageEnabled(stage.id)) continue;
                    void Option(string text, Timing timing) => Radio(stage.label + " · " + text, HitReactionTriggerMode.Stage, stage.id, timing);
                    switch (stage.kind)
                    {
                        case SkillDamageFlow.Kind.HitChance:
                            Option("命中检定通过", Timing.HitChancePass); Option("未命中", Timing.HitChanceMiss); break;
                        case SkillDamageFlow.Kind.ModifyDamage:
                            if (stage.conditionChance)
                            {
                                Option("概率触发", Timing.ModifyChanceTriggered);
                                if (action.hitReactionStageId == stage.id && action.hitReactionTiming == Timing.ModifyChanceTriggered && calc.ActiveFlow)
                                {
                                    bool critical = SkillFieldHelp.Toggle("标记为暴击受击", stage.markCritical, "修改共享流程的此环节，所有使用该流程的技能同时生效。");
                                    if (critical != stage.markCritical) EditDamageFlow(calc.ActiveFlow, () => stage.markCritical = critical);
                                }
                            }
                            else Option("环节完成", Timing.ModifyCompleted);
                            break;
                        case SkillDamageFlow.Kind.Vulnerability: Option("易伤生效", Timing.VulnerabilityApplied); break;
                        case SkillDamageFlow.Kind.Shield:
                            Option("吸收未穿盾", Timing.ShieldAbsorbedAll); Option("护盾击破", Timing.ShieldBroken); break;
                        case SkillDamageFlow.Kind.ApplyHealth:
                            Option("实际扣血时 (hpLost > 0)", Timing.HealthLost); Option("致命一击时 (chp <= 0)", Timing.LethalHit);
                            Option("0 伤未扣血时", Timing.ZeroHealthLoss); break;
                    }
                }
                if (!matched)
                {
                    string reason = action.hitReactionMode == HitReactionTriggerMode.ProjectileContact ? "当前命中方式没有投射物接触时机" :
                        !stages.Any(s => s?.id == action.hitReactionStageId) ? "当前流程缺少此环节" :
                        !calc.IsStageEnabled(action.hitReactionStageId) ? "此环节在上游结算节点已关闭" : "环节类型或概率条件不再产生此时机";
                    EditorGUILayout.HelpBox($"已存 {action.hitReactionStageId} · {action.hitReactionTiming}（{action.hitReactionMode}）：{reason}。恢复原配置后生效。", MessageType.Warning);
                }
                return;
            }
            if (parent != null && CanAddReactionFeedback(graph, parent))
            {
                using (new EditorGUI.DisabledScope(true)) GUILayout.Toggle(true, "接触有效受击体时", EditorStyles.radioButton);
                return;
            }
            if ((sources[0] is Branch || sources[0] is Root) && IsNativeDamageGraph(graph))
            {
                bool critical = EditorGUILayout.Toggle("标记为暴击受击", action.markCritical);
                string tag = EditorGUILayout.DelayedTextField("自定义环节标签", action.customStageTag ?? "");
                if (critical != action.markCritical || tag != (action.customStageTag ?? ""))
                    Change(() => { action.markCritical = critical; action.customStageTag = tag; });
            }
            else EditorGUILayout.HelpBox("上游未启用受击事件，已保存的配置暂不生效。", MessageType.Info);
        }
    }
}
