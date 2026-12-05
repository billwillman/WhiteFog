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

            if (binding.source == SkillMotion.Source.AnimationClip)
            {
                if (!string.IsNullOrEmpty(binding.state)) EditorGUILayout.LabelField("已存 Animator State", binding.StatePath + "（状态模式生效）");
                SkillAnimationClipField.DrawMotionClip("Animation Clip", action, binding, Change);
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
    }
}
