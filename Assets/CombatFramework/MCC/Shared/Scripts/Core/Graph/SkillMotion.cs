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

        [NonSerialized] internal bool searchAllLayers;
        [NonSerialized] internal bool restartFromZero;

        internal static SkillMotion ForLegacyMecanim(string stateName) => new SkillMotion
        {
            source = Source.AnimatorState,
            layer = "",
            state = stateName ?? "",
            transitionSeconds = 0f,
            searchAllLayers = true,
            restartFromZero = true,
        };

        public SkillMotion Copy()
        {
            var copy = (SkillMotion)MemberwiseClone();
            copy.clipBinding = clipBinding?.Copy();
            return copy;
        }

        private static bool StartsWithLayerPrefix(string statePath, string layerName) =>
            !string.IsNullOrEmpty(statePath) &&
            !string.IsNullOrEmpty(layerName) &&
            statePath.Length > layerName.Length &&
            statePath[layerName.Length] == '.' &&
            statePath.StartsWith(layerName, StringComparison.Ordinal);

        public string StatePath
        {
            get
            {
                if (string.IsNullOrEmpty(state)) return "";
                if (string.IsNullOrEmpty(layer) || StartsWithLayerPrefix(state, layer)) return state;
                return layer + "." + state;
            }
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

        public string Check(Animator animator) => Check(animator, out _, out _);

        private string Check(Animator animator, out int resolvedLayer, out int resolvedHash)
        {
            resolvedLayer = 0;
            resolvedHash = 0;
            if (!animator) return "角色缺少 Animator";
            string configError = CheckConfigOnly();
            if (configError != null) return configError;
            if (source == Source.AnimationClip) return null;
            return TryResolveAnimatorState(animator, out resolvedLayer, out resolvedHash, out _, out string error) ? null : error;
        }

        internal bool TryResolveAnimatorState(
            Animator animator,
            out int resolvedLayerIndex,
            out int resolvedFullPathHash,
            out string resolvedStatePath,
            out string error) =>
            TryResolveAnimatorState(animator, out resolvedLayerIndex, out resolvedFullPathHash, out resolvedStatePath, out error, out _);

        internal bool TryResolveAnimatorState(
            Animator animator,
            out int resolvedLayerIndex,
            out int resolvedFullPathHash,
            out string resolvedStatePath,
            out string error,
            out bool isPathAmbiguity)
        {
            resolvedLayerIndex = -1;
            resolvedFullPathHash = 0;
            resolvedStatePath = "";
            isPathAmbiguity = false;

            if (!animator)
            {
                error = "角色缺少 Animator";
                return false;
            }
            if (source != Source.AnimatorState)
            {
                error = null;
                return false;
            }
            if (string.IsNullOrEmpty(state))
            {
                error = "请选择 Animator State";
                return false;
            }
            var controller = animator.runtimeAnimatorController;
            if (!controller)
            {
                error = "角色的 Animator 缺少 Controller";
                return false;
            }

            int layerCount = animator.layerCount;
            bool scanAllLayers = searchAllLayers || string.IsNullOrEmpty(layer);
            int configuredLayer = scanAllLayers ? -1 : animator.GetLayerIndex(layer);
            bool hasConfiguredLayer = configuredLayer >= 0 && configuredLayer < layerCount;

            // The workbench stores a path relative to the selected layer. A child state
            // machine may have the same name as another layer, so check this path first.
            if (hasConfiguredLayer)
            {
                string candidate = StatePath;
                int hash = Animator.StringToHash(candidate);
                if (animator.HasState(configuredLayer, hash))
                {
                    resolvedLayerIndex = configuredLayer;
                    resolvedFullPathHash = hash;
                    resolvedStatePath = candidate;
                    error = null;
                    return true;
                }
            }

            // Preserve explicit fully qualified paths when no configured state matched.
            int directHash = Animator.StringToHash(state);
            bool matchedExplicitLayerPrefix = false;
            for (int l = 0; l < layerCount; ++l)
            {
                string layerName = animator.GetLayerName(l);
                if (!StartsWithLayerPrefix(state, layerName))
                    continue;
                matchedExplicitLayerPrefix = true;
                if (animator.HasState(l, directHash))
                {
                    resolvedLayerIndex = l;
                    resolvedFullPathHash = directHash;
                    resolvedStatePath = state;
                    error = null;
                    return true;
                }
            }

            if (!scanAllLayers)
            {
                if (hasConfiguredLayer && !matchedExplicitLayerPrefix && animator.HasState(configuredLayer, directHash))
                {
                    isPathAmbiguity = true;
                    error = BuildBareSubStateError(controller, configuredLayer, state);
                    return false;
                }
                error = "角色缺少 Animator State " + (matchedExplicitLayerPrefix ? state : StatePath);
                return false;
            }

            // Only unbound / legacy inputs may search all layers for a relative path.
            int relativeMatchCount = 0;
            int firstRelativeLayer = -1;
            int firstRelativeHash = 0;
            string firstRelativePath = "";
            System.Collections.Generic.List<string> multiLayerPaths = null;
            for (int l = 0; l < layerCount; ++l)
            {
                string candidatePath = animator.GetLayerName(l) + "." + state;
                int candidateHash = Animator.StringToHash(candidatePath);
                if (!animator.HasState(l, candidateHash)) continue;
                if (relativeMatchCount == 0)
                {
                    firstRelativeLayer = l;
                    firstRelativeHash = candidateHash;
                    firstRelativePath = candidatePath;
                }
                else
                {
                    if (multiLayerPaths == null)
                        multiLayerPaths = new System.Collections.Generic.List<string> { firstRelativePath };
                    multiLayerPaths.Add(candidatePath);
                }
                relativeMatchCount++;
            }
            if (relativeMatchCount == 1)
            {
                resolvedLayerIndex = firstRelativeLayer;
                resolvedFullPathHash = firstRelativeHash;
                resolvedStatePath = firstRelativePath;
                error = null;
                return true;
            }
            if (relativeMatchCount > 1)
            {
                isPathAmbiguity = true;
                error = $"状态 \"{state}\" 在多个动画层中重名（{string.Join(" / ", multiLayerPaths)}），无法唯一定位，请填写含层名的完整状态路径。";
                return false;
            }

            // Bare sub-state short name across all layers ("Stab" or "Dup" without sub-state machine path):
            // Rejected identically in both Editor and Player so runtime never guesses among sub-states.
            if (!matchedExplicitLayerPrefix)
            {
                int shortMatchLayerCount = 0;
                int firstShortLayer = -1;
                System.Collections.Generic.List<int> shortLayers = null;
                for (int l = 0; l < layerCount; ++l)
                {
                    if (!animator.HasState(l, directHash)) continue;
                    if (shortMatchLayerCount == 0)
                        firstShortLayer = l;
                    else
                    {
                        if (shortLayers == null)
                            shortLayers = new System.Collections.Generic.List<int> { firstShortLayer };
                        shortLayers.Add(l);
                    }
                    shortMatchLayerCount++;
                }
                if (shortMatchLayerCount > 0)
                {
                    isPathAmbiguity = true;
                    error = shortMatchLayerCount == 1
                        ? BuildBareSubStateError(controller, firstShortLayer, state)
                        : BuildBareSubStateErrorMultiLayer(controller, shortLayers, state);
                    return false;
                }
            }

            error = "角色缺少 Animator State " + StatePath;
            return false;
        }

        private static string BuildBareSubStateError(RuntimeAnimatorController controller, int layerIndex, string shortName)
        {
#if UNITY_EDITOR
            if (TryCollectEditorSubStatePaths(controller, layerIndex, shortName, out var matches) && matches.Count > 0)
            {
                if (matches.Count > 1)
                    return $"子状态短名 \"{shortName}\" 在同一动画层中重名（{string.Join(" / ", matches)}），无法唯一定位，请填写完整状态路径。";
                return $"子状态短名 \"{shortName}\" 缺少子状态机路径（匹配到 {matches[0]}），运行时无法保证唯一定位，请填写含子状态机路径的完整状态名。";
            }
#endif
            return $"子状态短名 \"{shortName}\" 缺少子状态机路径，运行时无法保证唯一定位，请填写含子状态机路径的状态名（如 \"<子状态机>.{shortName}\" 或完整状态路径）。";
        }

        private static string BuildBareSubStateErrorMultiLayer(RuntimeAnimatorController controller, System.Collections.Generic.List<int> layers, string shortName)
        {
#if UNITY_EDITOR
            var allMatches = new System.Collections.Generic.List<string>();
            for (int i = 0; i < layers.Count; ++i)
            {
                if (TryCollectEditorSubStatePaths(controller, layers[i], shortName, out var layerMatches))
                    allMatches.AddRange(layerMatches);
            }
            if (allMatches.Count > 0)
                return $"子状态短名 \"{shortName}\" 在多个动画层中重名（{string.Join(" / ", allMatches)}），无法唯一定位，请填写含层名的完整状态路径。";
#endif
            return $"子状态短名 \"{shortName}\" 在多个动画层中重名且缺少子状态机路径，无法唯一定位，请填写含层名的完整状态路径。";
        }

        internal bool SameBaseTarget(SkillMotion other)
        {
            if (other == null || source != other.source || KeepBasePlaying != other.KeepBasePlaying) return false;
            if (source == Source.AnimatorState)
                return string.Equals(StatePath, other.StatePath, StringComparison.Ordinal);
            if (transientClip || other.transientClip)
                return ReferenceEquals(transientClip, other.transientClip);
            return SkillAnimationClipBinding.Same(clipBinding, other.clipBinding);
        }

        public bool Play(Animator animator, GraphRuntimeState cast, out string error) =>
            PlayAtTime(animator, cast, 0d, out error);

        public bool PlayAtTime(Animator animator, GraphRuntimeState cast, double initialTime, out string error)
        {
            if (GameSkillPaths.PresentationDisabled) { error = null; return true; }
            error = Check(animator, out int resolvedLayer, out int resolvedHash);
            if (error != null || (!isBaseAnimation && cast.CastInterrupted)) return false;
            var actor = animator.GetComponentInParent<EntityComponent>();
            var binding = isBaseAnimation && actor
                ? actor.RegisterBaseMotion(animator, this, cast, resolvedLayer)
                : this;
            return binding == null || binding.PlayResolved(animator, actor, cast, initialTime, resolvedLayer, resolvedHash, out error);
        }

        internal void RestoreBaseMotion(Animator animator, EntityComponent actor)
        {
            // A restored binding can outlive its controller. Resolve it on the current model without registering it again.
            if (GameSkillPaths.PresentationDisabled || Check(animator, out int layerIndex, out int hash) != null) return;
            PlayResolved(animator, actor, default, 0d, layerIndex, hash, out _);
        }

        private bool PlayResolved(Animator animator, EntityComponent actor, GraphRuntimeState cast, double initialTime,
            int resolvedLayer, int resolvedHash, out string error)
        {
            error = null;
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
                        player.PlayBaseState(animator, resolvedHash, resolvedLayer, transitionSeconds, initialTime);
                    }
                    else if (actor)
                    {
                        actor.PlayBaseAnimatorState(animator, resolvedHash, resolvedLayer, transitionSeconds, initialTime);
                    }
                    else
                    {
                        if (player) player.ClearBaseClip(transitionSeconds);
                        ApplyAnimatorState(animator, resolvedHash, resolvedLayer, transitionSeconds, initialTime, idempotent: true);
                    }
                    return true;
                }

                actor?.RecordSkillState(animator, resolvedHash, resolvedLayer);
                if (player)
                {
                    player.StopOverlayClip();
                    player.NotifyUpperAnimatorStateStarted(transitionSeconds);
                }
                if (initialTime > 0.0001d)
                {
                    SkillClipPlayer.PlayForegroundState(animator, resolvedHash, resolvedLayer, (float)initialTime);
                    animator.Update(0f);
                    var stateInfo = animator.GetCurrentAnimatorStateInfo(resolvedLayer);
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
                else if (restartFromZero || transitionSeconds <= 0.0001f)
                {
                    SkillClipPlayer.PlayForegroundState(animator, resolvedHash, resolvedLayer, 0f);
                }
                else
                {
                    SkillClipPlayer.PlayForegroundState(animator, resolvedHash, resolvedLayer, 0f, transitionSeconds);
                }
            }
            return true;
        }

#if UNITY_EDITOR
        private static bool TryCollectEditorSubStatePaths(RuntimeAnimatorController runtime, int layerIndex, string shortName, out System.Collections.Generic.List<string> matches)
        {
            matches = null;
            var wrapped = runtime as AnimatorOverrideController;
            var controller = (wrapped ? wrapped.runtimeAnimatorController : runtime) as UnityEditor.Animations.AnimatorController;
            if (!controller || layerIndex < 0 || layerIndex >= controller.layers.Length) return false;
            var layer = controller.layers[layerIndex];
            var machine = layer.syncedLayerIndex >= 0 ? controller.layers[layer.syncedLayerIndex].stateMachine : layer.stateMachine;
            if (!machine) return false;
            matches = new System.Collections.Generic.List<string>();
            CollectStatePathsByShortName(machine, layer.name + ".", shortName, matches);
            return true;
        }

        private static void CollectStatePathsByShortName(UnityEditor.Animations.AnimatorStateMachine machine, string prefix, string shortName, System.Collections.Generic.List<string> results)
        {
            foreach (var child in machine.states)
            {
                if (child.state && string.Equals(child.state.name, shortName, StringComparison.Ordinal))
                    results.Add(prefix + child.state.name);
            }
            foreach (var sub in machine.stateMachines)
            {
                if (sub.stateMachine)
                    CollectStatePathsByShortName(sub.stateMachine, prefix + sub.stateMachine.name + ".", shortName, results);
            }
        }
#endif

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
