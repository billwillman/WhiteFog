using System;
using System.IO;
using UnityEngine;

namespace SoftKitty
{
    [Serializable]
    public sealed class SkillAnimationClipBinding
    {
        public string path = "";
        public string guid = "";
        public float clipLength;
        public bool isLooping;
        public float frameRate = 30f;

        public bool HasValue => !string.IsNullOrEmpty(path) || !string.IsNullOrEmpty(guid);

        public string ClipName => !string.IsNullOrWhiteSpace(path)
            ? Path.GetFileNameWithoutExtension(path)
            : "";

        public SkillAnimationClipBinding Copy() => new SkillAnimationClipBinding
        {
            path = path,
            guid = guid,
            clipLength = clipLength,
            isLooping = isLooping,
            frameRate = frameRate,
        };

        public static bool Same(SkillAnimationClipBinding a, SkillAnimationClipBinding b) =>
            (a?.guid ?? "") == (b?.guid ?? "") && (a?.path ?? "") == (b?.path ?? "");

        internal bool TryGetAddress(out string address) =>
            SkillResourceAddresses.TryGetFileName(path, out address);
    }

    [Serializable]
    public sealed class SkillMotion
    {
        public enum Source { AnimatorState, AnimationClip }
        public Source source;
        public string layer = "Base Layer";
        public string state = "";
        public SkillAnimationClipBinding clipBinding;
#if UNITY_EDITOR
        [SerializeField, UnityEngine.Serialization.FormerlySerializedAs("clip"), HideInInspector]
        public AnimationClip legacyClip;
#endif
        [NonSerialized] public AnimationClip transientClip;
        public float transitionSeconds = .04f;

        [NonSerialized] private string cachedLayer;
        [NonSerialized] private string cachedState;
        [NonSerialized] private string cachedPath;
        [NonSerialized] private int stateHash;
        [NonSerialized] private RuntimeAnimatorController cachedController;
        [NonSerialized] private int layerIndex = -1;

        public SkillMotion Copy()
        {
            var copy = (SkillMotion)MemberwiseClone();
            copy.clipBinding = clipBinding?.Copy();
            if (source == Source.AnimatorState) copy.PrepareStatePath();
            return copy;
        }

        public string StatePath => string.IsNullOrEmpty(state) ? "" : layer + "." + state;

        private void PrepareStatePath()
        {
            if (cachedPath != null && layer == cachedLayer && state == cachedState) return;
            if (layer != cachedLayer) cachedController = null;
            cachedLayer = layer;
            cachedState = state;
            cachedPath = StatePath;
            stateHash = Animator.StringToHash(cachedPath);
        }

        public static bool UsesBinding(Action action) =>
            (action.ClassName == "Animation" && action.IntValues.Count > 0 &&
                (action.IntValues[0] == (int)AnimationAction.AnimTypes.SkillMotionBinding ||
                 action.IntValues[0] == (int)AnimationAction.AnimTypes.CharacterHitSlot)) ||
            (action.ClassName == "OriginalSkillVisual" && action.IntValues.Count > 0 && action.IntValues[0] == 0);

        public static SkillMotion For(Action action, OriginalSkillGraph graph)
        {
            // Older graphs stored one castMotion. Keep their original state and transition time.
            if (action.motion != null) return action.motion;
            if (!graph) return new SkillMotion();
            var binding = graph.castMotionBinding;
            var transient = graph.transientCastMotion;
#if UNITY_EDITOR
            if (!transient && (binding == null || !binding.HasValue) && graph.legacyCastMotion)
                transient = graph.legacyCastMotion;
#endif
            string stateName = transient ? transient.name : (binding != null ? binding.ClipName : "");
            float rate = transient ? transient.frameRate : (binding != null && binding.frameRate > 0f ? binding.frameRate : 0f);
            return new SkillMotion
            {
                state = stateName,
                clipBinding = binding?.Copy(),
                transientClip = transient,
                transitionSeconds = rate > 0f ? 1f / Mathf.Max(1f, rate) : 0f
            };
        }

        public string CheckConfigOnly()
        {
            if (source == Source.AnimationClip)
            {
                if (transientClip)
                    return transientClip.legacy ? "Animator 无法播放 Legacy 片段 " + transientClip.name : null;
                if (clipBinding != null && clipBinding.TryGetAddress(out _))
                    return null;
#if UNITY_EDITOR
                if (legacyClip)
                    return legacyClip.legacy ? "Animator 无法播放 Legacy 片段 " + legacyClip.name : null;
#endif
                return "请选择 Animation Clip";
            }
            return string.IsNullOrEmpty(state) ? "请选择 Animator State" : null;
        }

        public string Check(Animator animator)
        {
            if (!animator) return "角色缺少 Animator";
            string configError = CheckConfigOnly();
            if (configError != null) return configError;
            if (source == Source.AnimationClip) return null;
            var controller = animator.runtimeAnimatorController;
            if (!controller) return "角色的 Animator 缺少 Controller";
            PrepareStatePath();
            if (controller != cachedController || layerIndex < 0)
            {
                layerIndex = animator.GetLayerIndex(layer);
                cachedController = controller;
            }
            return layerIndex >= 0 && animator.HasState(layerIndex, stateHash) ? null : "角色缺少 Animator State " + cachedPath;
        }

        public bool Play(Animator animator, GraphRuntimeState cast, out string error) =>
            PlayAtTime(animator, cast, 0d, out error);

        public bool PlayAtTime(Animator animator, GraphRuntimeState cast, double initialTime, out string error)
        {
            error = Check(animator);
            if (error != null || cast.CastInterrupted) return false;
            var player = animator.GetComponent<SkillClipPlayer>();
            if (source == Source.AnimationClip)
            {
                AnimationClip directClip = transientClip;
#if UNITY_EDITOR
                if (!directClip && (clipBinding == null || !clipBinding.HasValue))
                    directClip = legacyClip;
#endif
                if (directClip)
                {
                    if (initialTime > 0d)
                    {
                        if (!directClip.isLooping && initialTime >= directClip.length)
                        {
                            if (player) player.StopClip();
                            return true;
                        }
                        if (directClip.isLooping && directClip.length > 0.0001f)
                            initialTime %= directClip.length;
                    }
                    if (!player) player = animator.gameObject.AddComponent<SkillClipPlayer>();
                    player.Play(animator, directClip, cast, initialTime);
                    return true;
                }

                if (clipBinding == null || !clipBinding.TryGetAddress(out string address))
                {
                    error = "请选择 Animation Clip";
                    return false;
                }
                if (initialTime > 0d && !clipBinding.isLooping && clipBinding.clipLength > 0f && initialTime >= clipBinding.clipLength)
                {
                    SkillClipPlayer.RecordPreExpiredSkip();
                    if (player) player.StopClip();
                    return true;
                }
                var actor = animator.GetComponentInParent<EntityComponent>();
                var loader = actor ? actor.ResourceLoader : animator.GetComponentInParent<BaseResLoaderAsyncMono>();
                if (!loader)
                {
                    SkillPlayback.EnsureResourceLoader(animator.gameObject);
                    loader = animator.GetComponent<BaseResLoaderAsyncMono>();
                }
                if (!player) player = animator.gameObject.AddComponent<SkillClipPlayer>();
                if (!player.PlayAddress(animator, loader, address, cast, initialTime))
                {
                    error = "动作片段加载失败：" + address;
                    return false;
                }
            }
            else
            {
                animator.GetComponentInParent<EntityComponent>()?.RecordSkillState(animator, stateHash, layerIndex);
                if (player) player.StopClip();
                if (initialTime > 0.0001d)
                {
                    animator.PlayInFixedTime(stateHash, layerIndex, (float)initialTime);
                    animator.Update(0f);
                    var stateInfo = animator.GetCurrentAnimatorStateInfo(layerIndex);
                    if (!stateInfo.loop && stateInfo.length > 0f && initialTime >= stateInfo.length)
                    {
                        animator.Rebind();
                        animator.Update(0f);
                    }
                }
                else
                {
                    animator.CrossFadeInFixedTime(stateHash, Mathf.Max(0f, transitionSeconds), layerIndex, 0f);
                }
            }
            return true;
        }
    }
}
