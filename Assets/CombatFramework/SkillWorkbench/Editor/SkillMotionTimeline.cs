using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
using UnityEngine.SceneManagement;

namespace SoftKitty
{
    // Editor-only observation of one animator layer. Blending is one time interval shared by both states.
    internal sealed class SkillMotionTimeline
    {
        internal struct Band { public string name; public bool blend; public float start; }
        internal readonly List<Band> bands = new List<Band>();
        internal float seconds;
        internal string note;
        internal bool complete;

        internal string Description
        {
            get
            {
                string sequence = string.Join(" → ", bands.Where(b => !b.blend).Select(b => b.name));
                if (string.IsNullOrEmpty(sequence) && bands.Count > 0) sequence = bands[0].name;
                return sequence + (string.IsNullOrEmpty(note) ? "" : " · " + note);
            }
        }

        internal void Mark(float time, string name, bool blend)
        {
            seconds = time;
            if (bands.Count > 0 && bands[bands.Count - 1].name == name && bands[bands.Count - 1].blend == blend) return;
            bands.Add(new Band { name = name, start = time, blend = blend });
        }

        internal static SkillMotionTimeline Clip(
            AnimationClip clip,
            SkillMotion binding = null,
            RuntimeAnimatorController runtime = null,
            float? predecessorCutoff = null,
            bool crossfadeFromPrior = false)
        {
            var result = new SkillMotionTimeline();
            if (clip && clip.legacy)
            {
                result.note = "Animator 无法播放 Legacy 片段";
                return result;
            }
            if (!clip)
            {
                result.note = "未指定动画片段";
                return result;
            }

            bool isBase = binding != null && binding.isBaseAnimation;
            bool persistent = clip.isLooping || isBase;
            bool useBlend = binding != null && binding.enableClipBlend && (runtime != null || (isBase && crossfadeFromPrior));
            if (!useBlend)
            {
                float plainEnd = predecessorCutoff.HasValue ? Mathf.Min(clip.length, Mathf.Max(0f, predecessorCutoff.Value)) : clip.length;
                result.Mark(0, clip.name, false);
                result.seconds = plainEnd;
                result.complete = !persistent;
                if (isBase) result.note = clip.isLooping ? "基底动画 · 循环常驻底层" : "基底动画 · 常驻底层（尾帧保持）";
                else if (clip.isLooping) result.note = "循环片段，结束时间待定";
                else if (predecessorCutoff.HasValue && plainEnd < clip.length - 0.001f) result.note = $"在 {plainEnd:0.##}s 被后续动作接管";
                return result;
            }

            float enterSec = crossfadeFromPrior
                ? Mathf.Max(0f, binding.clipCrossfadeSeconds)
                : Mathf.Max(0f, binding.clipBlendInSeconds);
            float exitSec = !persistent ? Mathf.Max(0f, binding.clipBlendOutSeconds) : 0f;
            float earlySec = exitSec > 0f ? Mathf.Clamp(binding.clipEarlyExitSeconds, 0f, clip.length) : 0f;
            float fadeOutStart = persistent ? clip.length : Mathf.Max(0f, clip.length - earlySec);
            float naturalEnd = persistent ? clip.length : fadeOutStart + exitSec;
            float totalEnd = predecessorCutoff.HasValue ? Mathf.Min(naturalEnd, Mathf.Max(0f, predecessorCutoff.Value)) : naturalEnd;

            float bodyStart = Mathf.Min(enterSec, Mathf.Min(fadeOutStart, totalEnd));
            float bodyEnd = Mathf.Min(fadeOutStart, totalEnd);
            if (bodyStart > 0.001f)
                result.bands.Add(new Band { name = (crossfadeFromPrior ? (isBase ? "切换基底 → " : "换招融合 → ") : (isBase ? "底层 → " : "待机 → ")) + clip.name, start = 0f, blend = true });
            if (bodyEnd > bodyStart + 0.001f || result.bands.Count == 0)
                result.bands.Add(new Band { name = clip.name, start = bodyStart, blend = false });
            if (!persistent && !predecessorCutoff.HasValue && exitSec > 0.001f && totalEnd > bodyEnd + 0.001f)
                result.bands.Add(new Band { name = clip.name + " → 待机", start = bodyEnd, blend = true });

            result.seconds = totalEnd;
            result.complete = !persistent;
            if (isBase)
                result.note = (enterSec > 0.001f ? $"{(crossfadeFromPrior ? "切换基底" : "基底切入")} {enterSec:0.##}s · " : "基底动画 · ") +
                              (clip.isLooping ? "循环常驻底层不自动切出" : "非循环停在尾帧不自动切出");
            else if (clip.isLooping)
                result.note = enterSec > 0.001f ? $"{(crossfadeFromPrior ? "换招" : "切入")} {enterSec:0.##}s · 循环片段不自动切出" : "循环片段，结束时间待定";
            else if (predecessorCutoff.HasValue && totalEnd < naturalEnd - 0.001f)
                result.note = $"{(crossfadeFromPrior ? "换招" : "切入")} {enterSec:0.##}s · 在 {totalEnd:0.##}s 被后续动作接管";
            else
                result.note = $"{(crossfadeFromPrior ? "换招" : "切入")} {enterSec:0.##}s · 正片 {clip.length:0.##}s · 切出 {exitSec:0.##}s" +
                              (earlySec > 0.001f ? $"（提前 {earlySec:0.##}s）" : "");
            return result;
        }

        internal static SkillMotionTimeline Sample(RuntimeAnimatorController runtime, AnimatorController controller, SkillMotion binding,
            Dictionary<string, object> parameters)
        {
            var result = new SkillMotionTimeline();
            if (!runtime || !controller) { result.note = "未找到参考 Controller"; return result; }
            var layers = controller.layers;
            int layer = Array.FindIndex(layers, l => l.name == binding.layer);
            if (layer < 0) { result.note = "找不到层 " + binding.layer; return result; }
            var data = layers[layer];
            var machine = data.syncedLayerIndex >= 0 ? layers[data.syncedLayerIndex].stateMachine : data.stateMachine;
            var states = SkillWorkbench.MotionStates(machine, "").ToDictionary(
                s => Animator.StringToHash(data.name + "." + s.path), s => s);
            int start = Animator.StringToHash(binding.StatePath);
            if (!states.ContainsKey(start)) { result.note = "找不到状态 " + binding.StatePath; return result; }

            // A controller behaviour can invoke game code or depend on the live scene. Observe it in Play instead.
            if (controller.GetBehaviours<StateMachineBehaviour>()?.Length > 0)
            { result.note = "状态使用运行时脚本，请查看实播"; return result; }

            var scene = EditorSceneManager.NewPreviewScene();
            var graph = default(PlayableGraph);
            try
            {
                var go = EditorUtility.CreateGameObjectWithHideFlags("技能时间轴采样", HideFlags.HideAndDontSave, typeof(Animator));
                SceneManager.MoveGameObjectToScene(go, scene);
                var animator = go.GetComponent<Animator>();
                animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                animator.fireEvents = false;
                graph = PlayableGraph.Create("技能工作台动画时间轴");
                graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                var player = AnimatorControllerPlayable.Create(graph, runtime);
                AnimationPlayableOutput.Create(graph, "动画", animator).SetSourcePlayable(player);
                graph.Play();
                graph.Evaluate(0);
                foreach (var param in controller.parameters)
                {
                    if (!parameters.TryGetValue(param.name, out var value)) continue;
                    switch (param.type)
                    {
                        case AnimatorControllerParameterType.Bool when value is bool flag: player.SetBool(param.nameHash, flag); break;
                        case AnimatorControllerParameterType.Int when value is int number: player.SetInteger(param.nameHash, number); break;
                        case AnimatorControllerParameterType.Float when value is float scalar: player.SetFloat(param.nameHash, scalar); break;
                        case AnimatorControllerParameterType.Trigger when value is bool armed && armed: player.SetTrigger(param.nameHash); break;
                    }
                }
                player.CrossFadeInFixedTime(start, Mathf.Max(0, binding.transitionSeconds), layer, 0f);
                graph.Evaluate(0);
                const int rate = 120, limit = rate * 60;
                int lastHash = 0;
                float waitAt = 1;
                bool hasExit = false;
                for (int frame = 0; frame <= limit; frame++)
                {
                    float t = (float)frame / rate;
                    var now = player.GetCurrentAnimatorStateInfo(layer);
                    if (!states.TryGetValue(now.fullPathHash, out var current))
                    { result.note = "状态路径需实播确认"; break; }
                    bool blend = player.IsInTransition(layer);
                    var next = blend ? player.GetNextAnimatorStateInfo(layer) : default;
                    if (frame == 0 && !blend && now.fullPathHash != start)
                    {
                        graph.Evaluate(1f / rate);
                        continue;
                    }
                    string label = current.path;
                    if (blend && states.TryGetValue(next.fullPathHash, out var target))
                        label += " → " + target.path;
                    result.Mark(t, label, blend);
                    if (lastHash != now.fullPathHash)
                    {
                        lastHash = now.fullPathHash;
                        var exits = current.state.transitions.Where(tr => !tr.mute).ToArray();
                        hasExit = exits.Length > 0;
                        waitAt = Mathf.Max(1, exits.Where(tr => tr.hasExitTime).Select(tr => tr.exitTime).DefaultIfEmpty(1).Max());
                    }
                    if (!blend && now.loop && now.fullPathHash != start && current.state == machine.defaultState)
                    { result.complete = true; break; }
                    if (!blend && now.normalizedTime >= waitAt && frame > 0)
                    {
                        if (!now.loop && !hasExit) { result.complete = true; break; }
                        // Allow an exit at normalized time 1 to be consumed on the next evaluation.
                        if (now.normalizedTime > waitAt + .002f)
                        { result.note = hasExit ? "等待参数或 Trigger，结束时间待定" : "循环状态，结束时间待定"; break; }
                    }
                    if (!blend && frame > 1 && Mathf.Approximately(now.speed * now.speedMultiplier, 0))
                    { result.note = "状态暂停，结束时间待定"; break; }
                    if (frame == limit) { result.note = "60 秒预演范围内未结束"; break; }
                    graph.Evaluate(1f / rate);
                }
            }
            finally
            {
                if (graph.IsValid()) graph.Destroy();
                EditorSceneManager.ClosePreviewScene(scene);
            }
            return result;
        }
    }
}
