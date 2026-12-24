using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace SoftKitty
{
    public partial class SkillWorkbench
    {
        private RuntimeAnimatorController motionBrowserController;
        private static readonly string[] MotionSources = { "Animator State", "直接播放 Animation Clip" };

        internal static bool CanConfigureBaseAnimation(GraphObject asset) =>
            asset && !(asset is PassiveSkillGraph or HitReactionGraph or SkillFormula) && !IsNativeDamageGraph(asset);

        internal static void DrawBasePlayback(Action action, SkillMotion binding, System.Action<System.Action> change)
        {
            if (!binding.isBaseAnimation) return;
            bool keepPlaying = SkillFieldHelp.Toggle("后台持续播放", binding.KeepBasePlaying,
                binding.source == SkillMotion.Source.AnimationClip
                    ? "默认勾选。挥剑或受击时，基底片段继续播放，恢复时接上当前进度。取消勾选后，覆盖期间暂停片段，开始混回时从第 0 帧重播。关闭融合时也生效。"
                    : "开启后用独立控制器播放基底状态。挥剑期间跑步仍在推进，挥剑结束或被打断时混回当前步伐。每个启用的角色会多运行一份控制器。默认关闭，同层动作结束后重新进入基底状态。");
            if (keepPlaying != binding.KeepBasePlaying)
                change(() => { binding.KeepBasePlaying = keepPlaying; action.motion = binding; });
        }

        private static EntityType? MotionEntity(GraphObject skill, Action action)
        {
            var uid = action.inputPort.ElementAtOrDefault(1)?.uid.FirstOrDefault()?.Split('#')[0];
            return skill.RootSet.Entities.Find(e => e.Uid == uid)?.Type;
        }

        private RuntimeAnimatorController MotionController(GraphObject skill, Action action) =>
            motionBrowserController ? motionBrowserController : skill is HitReactionGraph ? null : DefaultMotionController(skill, action);

        internal static RuntimeAnimatorController DefaultMotionController(GraphObject skill, Action action)
        {
            var entity = MotionEntity(skill, action);
            GameObject actor = null;
            if (entity == EntityType.Player || entity == EntityType.Dealer || entity == EntityType.Target)
            {
                bool opponent = entity == EntityType.Target ? !skill.previewAsOpponent : entity == EntityType.Dealer && skill.previewAsOpponent;
                actor = opponent ? SkillPrefabField.Resolve((skill as OriginalSkillGraph)?.previewEnemyBinding) : GameSkillPaths.Current?.previewHero;
            }
            return actor ? actor.GetComponentInChildren<Animator>()?.runtimeAnimatorController : null;
        }

        // State names may repeat in different layers or sub-state machines.
        internal static IEnumerable<(string path, AnimatorState state)> MotionStates(AnimatorStateMachine machine, string prefix)
        {
            foreach (var child in machine.states) yield return (prefix + child.state.name, child.state);
            foreach (var child in machine.stateMachines)
                foreach (var entry in MotionStates(child.stateMachine, prefix + child.stateMachine.name + ".")) yield return entry;
        }

        private static void LocateMotion(Object asset)
        {
            Selection.activeObject = asset;
            EditorGUIUtility.PingObject(asset);
        }

        private void DrawMotion(Action action, GraphObject skill, bool chooseSource = true)
        {
            var binding = SkillMotion.For(action, skill as OriginalSkillGraph);
            if (chooseSource)
            {
                int mode = SkillFieldHelp.Popup("动作来源", (int)binding.source, MotionSources, "选择通过角色 Animator Controller 中的状态播放动作，或直接播放指定的动画片段。");
                if (mode != (int)binding.source)
                    Change(() => { binding.source = (SkillMotion.Source)mode; action.motion = binding; });
            }

            if (CanConfigureBaseAnimation(skill))
            {
                bool isBase = SkillFieldHelp.Toggle(
                    "是否是基底动画",
                    binding.isBaseAnimation,
                    "默认不勾选（上层动作：覆盖在基底之上播放，非循环播完或施法被打断后回落到基底）。勾选后作为角色常驻底层基底动画：上层动作播放期间切换基底不会打断上层（基底权重为 0），等上层播完淡出时自然落到新基底；重复触发同一基底时无缝续播不重头跳帧。");
                if (isBase != binding.isBaseAnimation)
                    Change(() => { binding.isBaseAnimation = isBase; action.motion = binding; });

                if (binding.isBaseAnimation)
                {
                    DrawBasePlayback(action, binding, Change);
                    if (IsBuffDesignGraph(skill))
                    {
                        bool restoreOnEnd = SkillFieldHelp.Toggle(
                            "Buff 结束时还原基底动画",
                            binding.restoreBaseOnBuffEnd,
                            "默认不勾选（Buff 过期、被驱散或被清除后保持当前基底不变，需由其他动作切回）。勾选后，当该 Buff 结束时自动撤回此基底覆盖并平滑恢复到之前的基底动画（若叠多个还原类 Buff，自动回退到剩余最新的那个）。");
                        if (restoreOnEnd != binding.restoreBaseOnBuffEnd)
                            Change(() => { binding.restoreBaseOnBuffEnd = restoreOnEnd; action.motion = binding; });
                    }
                    else if (binding.restoreBaseOnBuffEnd)
                    {
                        EditorGUILayout.HelpBox("已保存「Buff 结束时还原基底动画」勾选（仅在 Buff 周期效果图生效，当前保留原值）。", MessageType.None);
                    }
                }
            }
            else if (binding.isBaseAnimation)
            {
                EditorGUILayout.HelpBox("当前图类型不支持基底动画，已保存的「是否是基底动画」勾选暂不生效并保留原值。", MessageType.Info);
            }

            if (binding.source == SkillMotion.Source.AnimationClip)
            {
                if (!string.IsNullOrEmpty(binding.state)) EditorGUILayout.LabelField("已存 Animator State", binding.StatePath + "（状态模式生效）");
                SkillAnimationClipField.DrawMotionClip("Animation Clip", action, binding, Change);
                if (!(skill is HitReactionGraph))
                    DrawClipBlendSettings(action, skill, binding);
                DrawMotionResult(MotionTimeline(action));
                return;
            }

            var runtime = MotionController(skill, action);
            string savedClipName = SkillAnimationClipField.NameOf(binding);
            if (!string.IsNullOrEmpty(savedClipName)) EditorGUILayout.LabelField("已存 Animation Clip", savedClipName + "（片段模式生效）");
            bool directStateEntry = skill is HitReactionGraph;
            if (directStateEntry)
            {
                string layerName = SkillFieldHelp.DelayedTextField("Layer", binding.layer ?? "Base Layer",
                    "受击者 Animator Controller 中播放该动作所在的层名称（默认 Base Layer）。若受击者模型不存在该层，运行时静默跳过动画。");
                string stateName = SkillFieldHelp.DelayedTextField("State Name", binding.state ?? "",
                    "受击者 Animator Controller 中的受击状态名（如 Hit_01；子状态机可填 SubMachine.Hit_01）。也可在下方拖入该怪物的 Controller 后从下拉框直接点选；若目标模型缺少此状态，运行时静默跳过动画。");
                float transition = Mathf.Max(0f, SkillFieldHelp.DelayedFloatField("过渡时间（秒）", binding.transitionSeconds,
                    "切入该受击状态时的 CrossFade 融合时长（秒）。填 0 表示立即切入；连击重复进入同一受击状态时会自动从第 0 帧重新起播。"));
                if (layerName != binding.layer || stateName != binding.state || transition != binding.transitionSeconds)
                    Change(() =>
                    {
                        binding.layer = layerName;
                        binding.state = stateName;
                        binding.transitionSeconds = transition;
                        action.motion = binding;
                    });
            }
            else if (CanConfigureBaseAnimation(skill) && binding.isBaseAnimation)
            {
                float transition = Mathf.Max(0f, SkillFieldHelp.DelayedFloatField("过渡时间（秒）", binding.transitionSeconds,
                    "切换至该基底状态的混合时长。开启后台持续播放后，同层技能状态结束时也用这段时间混回基底。填 0 表示立即切换。"));
                if (!Mathf.Approximately(transition, binding.transitionSeconds))
                    Change(() =>
                    {
                        binding.transitionSeconds = transition;
                        action.motion = binding;
                    });
            }
            var picked = (RuntimeAnimatorController)SkillFieldHelp.ObjectField(
                "参考 Controller", runtime, typeof(RuntimeAnimatorController), false, "用于列出状态。播放时使用所连角色自己的 Animator。");
            if (picked != runtime) motionBrowserController = picked;
            runtime = MotionController(skill, action);
            var controller = runtime as AnimatorController;
            var overrides = runtime as AnimatorOverrideController;
            if (overrides) controller = overrides.runtimeAnimatorController as AnimatorController;
            if (!controller || controller.layers.Length == 0)
            {
                if (!directStateEntry)
                {
                    EditorGUILayout.LabelField("Animator State", binding.StatePath);
                    EditorGUILayout.HelpBox("选择角色的 Animator Controller 后可列出 Layer 和 State。", MessageType.Info);
                }
                return;
            }

            var layers = controller.layers;
            var layerNames = layers.Select(l => l.name).ToArray();
            int layer = System.Array.IndexOf(layerNames, binding.layer);
            int nextLayer = SkillFieldHelp.Popup(directStateEntry ? "参考层" : "Layer", layer, layerNames,
                directStateEntry ? "从参考 Controller 快捷填写 Layer。状态列表显示这一层的状态。" : "在参考 Animator Controller 中选择动画层。状态列表会显示这一层的状态。");
            if (nextLayer != layer && nextLayer >= 0)
            {
                Change(() => { binding.layer = layerNames[nextLayer]; action.motion = binding; });
                layer = nextLayer;
            }
            if (layer < 0)
            {
                if (!directStateEntry)
                {
                    if (!string.IsNullOrEmpty(binding.state)) EditorGUILayout.LabelField("已存 Animator State", binding.StatePath);
                    EditorGUILayout.HelpBox("参考控制器缺少图中配置的层 " + binding.layer + "。请选择 Layer。", MessageType.Warning);
                }
                else EditorGUILayout.HelpBox("参考 Controller 中没有配置的 Layer：" + binding.layer, MessageType.Info);
                return;
            }

            var layerData = layers[layer];
            var machine = layerData.syncedLayerIndex >= 0 ? layers[layerData.syncedLayerIndex].stateMachine : layerData.stateMachine;
            var states = MotionStates(machine, "").ToArray();
            if (states.Length == 0)
            {
                if (!directStateEntry && !string.IsNullOrEmpty(binding.state))
                    EditorGUILayout.LabelField("已存 Animator State", binding.StatePath);
                EditorGUILayout.HelpBox(directStateEntry ? "参考 Controller 的这一层没有可选状态。" : "此层没有状态。选择包含状态的 Layer 后可配置 Animator State。", MessageType.Info);
                return;
            }
            int index = System.Array.FindIndex(states, item => item.path == binding.state);
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.PrefixLabel(directStateEntry ? "参考状态" : "Animator State");
                string buttonText = directStateEntry ? (index < 0 ? "选择状态" : binding.StatePath)
                    : (string.IsNullOrEmpty(binding.state) ? "选择状态" : binding.StatePath);
                if (EditorGUILayout.DropdownButton(new GUIContent(buttonText), FocusType.Keyboard))
                {
                    var menu = new GenericMenu();
                    var owner = graph;
                    foreach (var entry in states)
                    {
                        var entryPath = entry.path;
                        menu.AddItem(new GUIContent(entryPath.Replace('.', '/')), entryPath == binding.state,
                            () => { if (graph == owner) Change(() => { binding.state = entryPath; action.motion = binding; }); });
                    }
                    menu.ShowAsContext();
                }
                SkillFieldHelp.Button("Animator State", "选择角色要进入的动画状态。运行时会在角色自己的 Animator 的对应层里查找这个状态。");
                if (index >= 0 && GUILayout.Button("定位状态", GUILayout.Width(80)))
                {
                    AssetDatabase.OpenAsset(controller);
                    Selection.activeObject = states[index].state;
                }
            }
            if (index < 0)
            {
                if (!string.IsNullOrEmpty(binding.state))
                    EditorGUILayout.HelpBox((directStateEntry ? "参考 Controller 中找不到 " : "此控制器中找不到 ") + binding.StatePath,
                        directStateEntry ? MessageType.Info : MessageType.Warning);
                return;
            }
            Motion motion = controller.GetStateEffectiveMotion(states[index].state, layer);
            if (overrides && motion is AnimationClip baseClip) motion = overrides[baseClip] ?? baseClip;
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField("State Motion", motion ? motion.name : "（空）");
                if (motion && GUILayout.Button("定位资源", GUILayout.Width(80))) LocateMotion(motion);
            }
            DrawMotionParameters(runtime, controller);
            DrawMotionResult(MotionTimeline(action));
        }

        private void DrawClipBlendSettings(Action action, GraphObject skill, SkillMotion binding)
        {
            bool isBase = CanConfigureBaseAnimation(skill) && binding.isBaseAnimation;
            bool enableBlend = SkillFieldHelp.Toggle(
                "动作过渡融合",
                binding.enableClipBlend,
                isBase
                    ? "开启后，从底层 Animator 首次切入基底片段或从旧基底片段切换至本基底片段时平滑交叉融合；基底片段常驻底层不自动切出。关闭则保持 0 秒直接硬切，已填写的融合时长仍会保留。"
                    : "开启后，动作起手从角色当前底层姿态（Animator 状态或基底片段）平滑切入，技能未播完直接放下一招时在双槽混合器内交叉过渡（3B），非循环片段结束时平滑淡出回当前基底。关闭则保持 0 秒直接硬切，已填写的融合时长仍会保留。");
            if (enableBlend != binding.enableClipBlend)
                Change(() => { binding.enableClipBlend = enableBlend; action.motion = binding; });

            if (!binding.enableClipBlend)
                return;

            var clip = SkillAnimationClipField.Resolve(binding);
            bool isLooping = clip ? clip.isLooping : binding.clipBinding?.isLooping == true;
            float clipLength = clip ? clip.length : (binding.clipBinding?.clipLength ?? 0f);
            var runtimeController = DefaultMotionController(skill, action);

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                float blendIn = Mathf.Max(0f, SkillFieldHelp.DelayedFloatField(
                    "切入融合时长（秒）",
                    binding.clipBlendInSeconds,
                    isBase
                        ? "角色当前由底层 Animator 驱动且尚无基底片段时，切入本基底片段的融合时长。填 0 表示立即切入。"
                        : "角色处于底层待机/移动状态或基底片段时起手进入本动作，输出权重从 0 升至 1 的时长。填 0 表示起手立即硬切。"));
                float crossfade = Mathf.Max(0f, SkillFieldHelp.DelayedFloatField(
                    isBase ? "切换基底融合时长（秒）" : "换招融合时长（秒）",
                    binding.clipCrossfadeSeconds,
                    isBase
                        ? "角色已处于上一条基底 Animation Clip 时切换到本基底片段，旧基底（1→0）与本基底（0→1）交叉过渡的时长。若此时上层技能动作正在满权重播放，将在底层静默替换不打断上层。"
                        : "角色上一条技能动画尚未播完或尚未淡出完就触发本动作时，混合器内旧片段（1→0）与本片段（0→1）交叉过渡的时长。填 0 表示换招直接覆盖。"));

                float blendOut = binding.clipBlendOutSeconds;
                float earlyExit = binding.clipEarlyExitSeconds;
                if (isBase)
                {
                    EditorGUILayout.LabelField("切出融合", isLooping ? "基底动画常驻底层不自动切出（循环）" : "基底动画常驻底层不自动切出（非循环停在尾帧）", EditorStyles.miniLabel);
                }
                else if (isLooping)
                {
                    EditorGUILayout.LabelField("切出融合", "循环片段不自动切回待机", EditorStyles.miniLabel);
                }
                else
                {
                    blendOut = Mathf.Max(0f, SkillFieldHelp.DelayedFloatField(
                        "切出融合时长（秒）",
                        binding.clipBlendOutSeconds,
                        "非循环片段结束回到当前底层基底（Animator 状态或基底片段）时，输出权重从 1 降至 0 的时长。填 0 表示播完立即切回。"));
                    if (blendOut > 0f)
                    {
                        float maxEarly = clipLength > 0f ? clipLength : 60f;
                        earlyExit = Mathf.Clamp(SkillFieldHelp.DelayedFloatField(
                            "提前切出时间（秒）",
                            binding.clipEarlyExitSeconds,
                            "填 0 表示完整播完 100% 正片后停在尾帧再淡出回待机（对齐 1.3.0 原作）；大于 0 表示距片尾还剩多少秒时提前开始淡出，适合跳过动作末尾多余的静止定帧。"), 0f, maxEarly);
                    }
                }

                if (!Mathf.Approximately(blendIn, binding.clipBlendInSeconds) ||
                    !Mathf.Approximately(crossfade, binding.clipCrossfadeSeconds) ||
                    !Mathf.Approximately(blendOut, binding.clipBlendOutSeconds) ||
                    !Mathf.Approximately(earlyExit, binding.clipEarlyExitSeconds))
                {
                    Change(() =>
                    {
                        binding.clipBlendInSeconds = blendIn;
                        binding.clipCrossfadeSeconds = crossfade;
                        binding.clipBlendOutSeconds = blendOut;
                        binding.clipEarlyExitSeconds = earlyExit;
                        action.motion = binding;
                    });
                }

                bool hasCustom = !Mathf.Approximately(binding.clipBlendInSeconds, SkillMotion.DefaultClipBlendInSeconds) ||
                                 !Mathf.Approximately(binding.clipCrossfadeSeconds, SkillMotion.DefaultClipCrossfadeSeconds) ||
                                 (!isBase && (!Mathf.Approximately(binding.clipBlendOutSeconds, SkillMotion.DefaultClipBlendOutSeconds) ||
                                              !Mathf.Approximately(binding.clipEarlyExitSeconds, SkillMotion.DefaultClipEarlyExitSeconds)));

                if (runtimeController == null)
                {
                    EditorGUILayout.HelpBox(isBase
                        ? "当前预览模型未绑定 Animator Controller：首次切入基底为 0 秒直通，基底片段之间仍按「切换基底融合时长」交叉过渡。"
                        : "当前所选角色的预览模型未绑定 Animator Controller：若运行时也未设置基底 Animation Clip，则自动按 0 秒直通播放。",
                        MessageType.None);
                }
                else if (clipLength > 0.001f)
                {
                    DrawClipBlendEnvelope(clipLength, isLooping, isBase, binding);
                }

                if (hasCustom)
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        GUILayout.FlexibleSpace();
                        if (GUILayout.Button("恢复参考默认值", EditorStyles.miniButton, GUILayout.Width(108)))
                        {
                            Change(() =>
                            {
                                binding.clipBlendInSeconds = SkillMotion.DefaultClipBlendInSeconds;
                                binding.clipCrossfadeSeconds = SkillMotion.DefaultClipCrossfadeSeconds;
                                binding.clipBlendOutSeconds = SkillMotion.DefaultClipBlendOutSeconds;
                                binding.clipEarlyExitSeconds = SkillMotion.DefaultClipEarlyExitSeconds;
                                action.motion = binding;
                            });
                        }
                    }
                }
            }
        }

        private static void DrawClipBlendEnvelope(float clipLength, bool isLooping, bool isBase, SkillMotion binding)
        {
            bool persistent = isLooping || isBase;
            float blendIn = Mathf.Max(0f, binding.clipBlendInSeconds);
            float crossfade = Mathf.Max(0f, binding.clipCrossfadeSeconds);
            float blendOut = persistent ? 0f : Mathf.Max(0f, binding.clipBlendOutSeconds);
            float earlyExit = blendOut > 0f ? Mathf.Clamp(binding.clipEarlyExitSeconds, 0f, clipLength) : 0f;
            float outStart = persistent ? clipLength : Mathf.Max(0f, clipLength - earlyExit);
            float total = Mathf.Max(0.05f, persistent ? Mathf.Max(clipLength, Mathf.Max(blendIn, crossfade)) : outStart + blendOut);
            float inEnd = Mathf.Min(blendIn, outStart);

            var bar = GUILayoutUtility.GetRect(10f, 30f, GUILayout.ExpandWidth(true));
            if (Event.current.type == EventType.Repaint)
            {
                EditorGUI.DrawRect(bar, new Color(0.12f, 0.16f, 0.18f));
                float X(float sec) => bar.x + Mathf.Clamp01(sec / total) * bar.width;
                float yTop = bar.y + 4f;
                float yBot = bar.yMax - 3f;

                var prevColor = Handles.color;
                //Blend-in ramp (0 -> 1)
                if (inEnd > 0.001f)
                {
                    Handles.color = new Color(0.95f, 0.73f, 0.42f, 0.85f);
                    Handles.DrawAAConvexPolygon(
                        new Vector3(X(0f), yBot, 0f),
                        new Vector3(X(inEnd), yTop, 0f),
                        new Vector3(X(inEnd), yBot, 0f));
                }
                // Full weight plateau (1.0)
                if (outStart > inEnd + 0.001f)
                {
                    EditorGUI.DrawRect(Rect.MinMaxRect(X(inEnd), yTop, X(outStart), yBot), new Color(0.31f, 0.72f, 0.62f, 0.85f));
                }
                // Blend-out ramp (1 -> 0)
                if (!persistent && blendOut > 0.001f && total > outStart + 0.001f)
                {
                    Handles.color = new Color(0.95f, 0.73f, 0.42f, 0.85f);
                    Handles.DrawAAConvexPolygon(
                        new Vector3(X(outStart), yTop, 0f),
                        new Vector3(X(total), yBot, 0f),
                        new Vector3(X(outStart), yBot, 0f));
                }
                // Crossfade indicator bar along top edge
                if (crossfade > 0.001f)
                {
                    float crossEnd = Mathf.Min(crossfade, total);
                    EditorGUI.DrawRect(Rect.MinMaxRect(X(0f), bar.y + 1f, Mathf.Max(X(0f) + 2f, X(crossEnd)), bar.y + 3f),
                        new Color(0.42f, 0.84f, 0.98f, 0.95f));
                }
                // Clip natural end marker
                if (!persistent && Mathf.Abs(total - clipLength) > 0.002f)
                {
                    EditorGUI.DrawRect(new Rect(X(clipLength) - 0.5f, bar.y + 1f, 1.5f, bar.height - 2f), new Color(1f, 1f, 1f, 0.65f));
                }
                Handles.color = prevColor;
            }

            string summary = isBase
                ? $"基底切入 {blendIn:0.##}s  |  顶青线：切换基底交叉 {crossfade:0.##}s  |  片段 {clipLength:0.##}s（{(isLooping ? "循环常驻" : "尾帧常驻")}）"
                : isLooping
                    ? $"切入 {blendIn:0.##}s  |  顶青线：换招交叉 {crossfade:0.##}s  |  单圈 {clipLength:0.##}s（循环）"
                    : $"切入 {blendIn:0.##}s  |  顶青线：换招交叉 {crossfade:0.##}s  |  白线：正片尾 {clipLength:0.##}s  |  切出 {blendOut:0.##}s → 总 {total:0.##}s";
            EditorGUILayout.LabelField(summary, EditorStyles.wordWrappedMiniLabel);
        }
    }
}
