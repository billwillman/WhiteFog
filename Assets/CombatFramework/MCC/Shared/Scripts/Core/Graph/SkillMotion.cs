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

    public readonly struct SkillClipBlendSettings
    {
        public readonly bool enabled;
        public readonly float blendInSeconds;
        public readonly float crossfadeSeconds;
        public readonly float blendOutSeconds;
        public readonly float earlyExitSeconds;
        public readonly bool restartBaseClipOnReturn;

        public SkillClipBlendSettings(bool enabled, float blendInSeconds, float crossfadeSeconds, float blendOutSeconds, float earlyExitSeconds,
            bool restartBaseClipOnReturn = false)
        {
            this.enabled = enabled;
            this.blendInSeconds = Mathf.Max(0f, blendInSeconds);
            this.crossfadeSeconds = Mathf.Max(0f, crossfadeSeconds);
            this.blendOutSeconds = Mathf.Max(0f, blendOutSeconds);
            this.earlyExitSeconds = Mathf.Max(0f, earlyExitSeconds);
            this.restartBaseClipOnReturn = restartBaseClipOnReturn;
        }

        public static SkillClipBlendSettings None => default;
    }

    [Serializable]
    [UnityEngine.Scripting.APIUpdating.MovedFrom(true, "SoftKitty", "Assembly-CSharp")]
    public sealed class SkillMotion : ISerializationCallbackReceiver
    {
        public const float DefaultClipBlendInSeconds = 0.20f;
        public const float DefaultClipCrossfadeSeconds = 0.15f;
        public const float DefaultClipBlendOutSeconds = 0.25f;
        public const float DefaultClipEarlyExitSeconds = 0f;

        public enum Source { AnimatorState, AnimationClip }
        public Source source;
        public bool isBaseAnimation;
        public bool keepBaseStatePlaying;
        // Older clips always advanced underneath a skill. An absent serialized field means no restart.
        [SerializeField, HideInInspector] private bool restartBaseClipOnReturn;
        public bool KeepBasePlaying
        {
            get => source == Source.AnimationClip ? !restartBaseClipOnReturn : keepBaseStatePlaying;
            set
            {
                if (source == Source.AnimationClip) restartBaseClipOnReturn = !value;
                else keepBaseStatePlaying = value;
            }
        }
        public bool restoreBaseOnBuffEnd;
        public string layer = "Base Layer";
        public string state = "";
        public SkillAnimationClipBinding clipBinding;
#if UNITY_EDITOR
        [SerializeField, UnityEngine.Serialization.FormerlySerializedAs("clip"), HideInInspector]
        public AnimationClip legacyClip;
#endif
        [NonSerialized] public AnimationClip transientClip;
        public float transitionSeconds = .04f;
        public bool enableClipBlend = true;
        public float clipBlendInSeconds = DefaultClipBlendInSeconds;
        public float clipCrossfadeSeconds = DefaultClipCrossfadeSeconds;
        public float clipBlendOutSeconds = DefaultClipBlendOutSeconds;
        public float clipEarlyExitSeconds = DefaultClipEarlyExitSeconds;
        [SerializeField, HideInInspector] private int clipBlendVersion = 1;

        public SkillClipBlendSettings EffectiveClipBlend
        {
            get
            {
                bool restart = isBaseAnimation && source == Source.AnimationClip && restartBaseClipOnReturn;
                if (!enableClipBlend && !restart) return SkillClipBlendSettings.None;
                return new SkillClipBlendSettings(enableClipBlend, clipBlendInSeconds, clipCrossfadeSeconds,
                    clipBlendOutSeconds, clipEarlyExitSeconds, restart);
            }
        }

        public void OnBeforeSerialize()
        {
            if (clipBlendVersion < 1) clipBlendVersion = 1;
        }

        public void OnAfterDeserialize()
        {
            if (clipBlendVersion < 1)
            {
                clipBlendVersion = 1;
                enableClipBlend = true;
                clipBlendInSeconds = DefaultClipBlendInSeconds;
                clipCrossfadeSeconds = DefaultClipCrossfadeSeconds;
                clipBlendOutSeconds = DefaultClipBlendOutSeconds;
                clipEarlyExitSeconds = DefaultClipEarlyExitSeconds;
            }
        }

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
                action.IntValues[0] == (int)AnimationAction.AnimTypes.SkillMotionBinding) ||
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

        internal bool SameBaseTarget(SkillMotion other)
        {
            if (other == null || source != other.source || KeepBasePlaying != other.KeepBasePlaying) return false;
            if (source == Source.AnimatorState)
                return string.Equals(layer, other.layer, StringComparison.Ordinal) &&
                       string.Equals(state, other.state, StringComparison.Ordinal);
            if (transientClip || other.transientClip)
                return ReferenceEquals(transientClip, other.transientClip);
            return SkillAnimationClipBinding.Same(clipBinding, other.clipBinding);
        }

        public bool Play(Animator animator, GraphRuntimeState cast, out string error) =>
            PlayAtTime(animator, cast, 0d, out error);

        public bool PlayAtTime(Animator animator, GraphRuntimeState cast, double initialTime, out string error)
        {
            if (GameSkillPaths.PresentationDisabled) { error = null; return true; }
            error = Check(animator);
            if (error != null || (!isBaseAnimation && cast.CastInterrupted)) return false;
            var actor = animator.GetComponentInParent<EntityComponent>();
            if (isBaseAnimation && actor)
                return actor.ApplyBaseMotion(animator, this, cast, initialTime, out error);
            return PlayAtTimeDirect(animator, actor, cast, initialTime, out error);
        }

        internal bool PlayAtTimeDirect(Animator animator, EntityComponent actor, GraphRuntimeState cast, double initialTime, out string error)
        {
            if (GameSkillPaths.PresentationDisabled) { error = null; return true; }
            error = Check(animator);
            if (error != null || (!isBaseAnimation && cast.CastInterrupted)) return false;
            var player = animator.GetComponent<SkillClipPlayer>();
            if (source == Source.AnimationClip)
            {
                AnimationClip directClip = transientClip;
#if UNITY_EDITOR
                if (!directClip && (clipBinding == null || !clipBinding.HasValue))
                    directClip = legacyClip;
#endif
                if (isBaseAnimation)
                {
                    if (directClip)
                    {
                        if (initialTime > 0d)
                        {
                            if (directClip.isLooping && directClip.length > 0.0001f)
                                initialTime %= directClip.length;
                            else
                                initialTime = Math.Min(initialTime, directClip.length);
                        }
                        actor?.OnBaseAnimationSetToPlayable();
                        if (!player) player = animator.gameObject.AddComponent<SkillClipPlayer>();
                        player.PlayBase(animator, directClip, initialTime, EffectiveClipBlend);
                        return true;
                    }

                    if (clipBinding == null || !clipBinding.TryGetAddress(out string baseAddress))
                    {
                        error = "请选择 Animation Clip";
                        return false;
                    }
                    var baseLoader = actor ? actor.ResourceLoader : animator.GetComponentInParent<BaseResLoaderAsyncMono>();
                    if (!baseLoader)
                    {
                        SkillPlayback.EnsureResourceLoader(animator.gameObject);
                        baseLoader = animator.GetComponent<BaseResLoaderAsyncMono>();
                    }
                    actor?.OnBaseAnimationSetToPlayable();
                    if (!player) player = animator.gameObject.AddComponent<SkillClipPlayer>();
                    if (!player.PlayBaseAddress(animator, baseLoader, baseAddress, initialTime, EffectiveClipBlend))
                    {
                        error = "动作片段加载失败：" + baseAddress;
                        return false;
                    }
                    return true;
                }

                actor?.ClearActiveSkillStateForOverlayClip();
                if (directClip)
                {
                    if (initialTime > 0d)
                    {
                        if (!directClip.isLooping && initialTime >= directClip.length)
                        {
                            if (player) player.StopOverlayClip();
                            return true;
                        }
                        if (directClip.isLooping && directClip.length > 0.0001f)
                            initialTime %= directClip.length;
                    }
                    if (!player) player = animator.gameObject.AddComponent<SkillClipPlayer>();
                    player.Play(animator, directClip, cast, initialTime, EffectiveClipBlend);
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
                    if (player) player.StopOverlayClip();
                    return true;
                }
                var loader = actor ? actor.ResourceLoader : animator.GetComponentInParent<BaseResLoaderAsyncMono>();
                if (!loader)
                {
                    SkillPlayback.EnsureResourceLoader(animator.gameObject);
                    loader = animator.GetComponent<BaseResLoaderAsyncMono>();
                }
                if (!player) player = animator.gameObject.AddComponent<SkillClipPlayer>();
                if (!player.PlayAddress(animator, loader, address, cast, initialTime, EffectiveClipBlend))
                {
                    error = "动作片段加载失败：" + address;
                    return false;
                }
            }
            else
            {
                if (isBaseAnimation)
                {
                    if (keepBaseStatePlaying)
                    {
                        if (!player) player = animator.gameObject.AddComponent<SkillClipPlayer>();
                        actor?.OnBaseAnimationSetToPlayable();
                        player.PlayBaseState(animator, stateHash, layerIndex, transitionSeconds, initialTime);
                    }
                    else if (actor)
                    {
                        actor.PlayBaseAnimatorState(animator, stateHash, layerIndex, transitionSeconds, initialTime);
                    }
                    else
                    {
                        if (player) player.ClearBaseClip(transitionSeconds);
                        ApplyAnimatorState(animator, stateHash, layerIndex, transitionSeconds, initialTime, idempotent: true);
                    }
                    return true;
                }

                actor?.RecordSkillState(animator, stateHash, layerIndex);
                if (player)
                {
                    player.StopOverlayClip();
                    player.NotifyUpperAnimatorStateStarted(transitionSeconds);
                }
                if (initialTime > 0.0001d)
                {
                    SkillClipPlayer.PlayForegroundState(animator, stateHash, layerIndex, (float)initialTime);
                    animator.Update(0f);
                    var stateInfo = animator.GetCurrentAnimatorStateInfo(layerIndex);
                    if (!stateInfo.loop && stateInfo.length > 0f && initialTime >= stateInfo.length)
                    {
                        actor?.ClearActiveSkillStateForOverlayClip();
                        if ((!player || !player.HasBaseController) && (!actor || !actor.TryResumeBaseAnimatorState(animator, immediate: true)))
                        {
                            animator.Rebind();
                            animator.Update(0f);
                        }
                    }
                }
                else
                {
                    SkillClipPlayer.PlayForegroundState(animator, stateHash, layerIndex, 0f, Mathf.Max(0f, transitionSeconds));
                }
            }
            return true;
        }

        internal static bool IsAnimatorOnOrHeadingTo(Animator animator, int layerIndex, int stateHash)
        {
            if (!animator || !animator.runtimeAnimatorController || layerIndex < 0 || layerIndex >= animator.layerCount)
                return false;
            if (animator.IsInTransition(layerIndex))
                return animator.GetNextAnimatorStateInfo(layerIndex).fullPathHash == stateHash;
            return animator.GetCurrentAnimatorStateInfo(layerIndex).fullPathHash == stateHash;
        }

        internal static void ApplyAnimatorState(Animator animator, int stateHash, int layerIndex, float transitionSeconds, double initialTime, bool idempotent)
        {
            if (!animator || !animator.runtimeAnimatorController || layerIndex < 0 || layerIndex >= animator.layerCount ||
                !animator.HasState(layerIndex, stateHash))
                return;
            if (idempotent && IsAnimatorOnOrHeadingTo(animator, layerIndex, stateHash))
                return;
            if (initialTime > 0.0001d)
            {
                SkillClipPlayer.PlayForegroundState(animator, stateHash, layerIndex, (float)initialTime);
                animator.Update(0f);
            }
            else
            {
                SkillClipPlayer.PlayForegroundState(animator, stateHash, layerIndex, 0f, Mathf.Max(0f, transitionSeconds));
            }
        }
    }
}
