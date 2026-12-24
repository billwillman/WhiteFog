using UnityEngine;
using System.Collections;
using System.Collections.Generic;

namespace SoftKitty
{
    /// <summary>
    /// EntityComponent is a behavior class attached to a GameObject in Unity, responsible for linking entity data with a game entity's behavior. It manages the entity's interactions and updates in the game world.
    /// </summary>
    [RequireComponent(typeof(BaseResLoaderAsyncMono))]
    public class EntityComponent : MonoBehaviour
    {

        // Also callable from animation events and gameplay state transitions.
        public void InterruptCast()
        {
            ClearPendingOverlayMotion();
            bool hadSkillState = skillStateHash != 0;
            skillStateHash = 0;
            skillStateFrame = 0;
            mData?.InterruptCast();
            if (hadSkillState)
            {
                if (hasBaseAnimatorState)
                {
                    pendingBaseAnimatorState = false;
                    TryResumeBaseAnimatorState(SkillAnimator, immediate: false);
                }
                else if (hasPendingControllerRestore)
                {
                    FlushPendingControllerRestore(SkillAnimator, immediate: false);
                }
            }
        }

        private struct PendingMotion
        {
            public SkillMotion binding;
            public GraphRuntimeState cast;
            public ulong unitRuntimeId;
            public double startedAt, initialLag;
            public string contextLabel;
        }

        private sealed class BaseAnimatorResumeTask : ISkillScheduledTask
        {
            private readonly EntityComponent owner;
            private bool disposed;

            public MonoBehaviour Owner => owner;
            public SkillPlayback BusyHost => null;
            public int EnqueueFrame { get; }
            public bool IsTimedWait => false;
            public double WakeTime => 0d;
            public ulong WakeSequence { get; }

            public BaseAnimatorResumeTask(EntityComponent owner)
            {
                this.owner = owner;
                EnqueueFrame = CombatClock.FrameCount;
                WakeSequence = SkillScheduler.NextSequence();
            }

            public bool PreTick() => !disposed && owner && (owner.hasBaseAnimatorState || owner.hasPendingControllerRestore);

            public bool Step()
            {
                if (!PreTick())
                {
                    OnDisposed();
                    return false;
                }
                if (owner.HasActiveSkillState)
                    return true;
                int watchLayer = owner.hasBaseAnimatorState ? owner.baseStateLayer : owner.pendingControllerRestoreLayer;
                if (HitReactionClipPlayer.IsPlayingStateOn(owner, watchLayer))
                    return true;
                bool shouldResume = owner.skillStateHash != 0 || owner.pendingBaseAnimatorState || owner.hasPendingControllerRestore;
                owner.skillStateHash = 0;
                owner.skillStateFrame = 0;
                owner.pendingBaseAnimatorState = false;
                if (shouldResume)
                {
                    if (owner.hasBaseAnimatorState)
                        owner.TryResumeBaseAnimatorState(owner.SkillAnimator, immediate: false);
                    else if (owner.hasPendingControllerRestore)
                        owner.FlushPendingControllerRestore(owner.SkillAnimator, immediate: false);
                }
                OnDisposed();
                return false;
            }

            public void OnDisposed()
            {
                if (disposed) return;
                disposed = true;
                if (owner && owner.baseResumeTask == this)
                    owner.baseResumeTask = null;
            }
        }

        private struct BuffBaseLease
        {
            public string buffUid;
            public ulong holderRuntimeId;
            public SkillMotion motion;
            public ulong order;
        }

        private int skillStateHash, skillStateLayer, precedingState, skillStateFrame;
        private int baseStateHash, baseStateLayer, baseStateAnimatorId;
        private float baseStateTransition;
        private bool hasBaseAnimatorState, pendingBaseAnimatorState;
        private BaseAnimatorResumeTask baseResumeTask;
        private ulong baseMotionOrderCounter;
        private bool hasPermanentBase;
        private SkillMotion permanentBaseMotion;
        private ulong permanentBaseOrder;
        private bool hasInitialControllerSnapshot;
        private int initialControllerAnimatorId, initialControllerLayer, initialControllerStateHash;
        private readonly List<BuffBaseLease> buffBaseLeases = new List<BuffBaseLease>();
        private readonly HashSet<ulong> observedBaseBuffHolderIds = new HashSet<ulong>();
        private bool subscribedBaseBuffExitHook;
        private bool hasPendingControllerRestore;
        private int pendingControllerRestoreAnimatorId, pendingControllerRestoreLayer, pendingControllerRestoreHash;
        private float pendingControllerRestoreTransition;

        internal bool HasBaseAnimatorState => hasBaseAnimatorState;
        internal int BaseAnimatorStateHash => baseStateHash;
        internal int BaseAnimatorStateLayer => baseStateLayer;

        internal bool TryGetBaseAnimatorState(Animator animator, int layer, out int stateHash)
        {
            if (hasBaseAnimatorState && animator && animator.GetInstanceID() == baseStateAnimatorId &&
                baseStateLayer == layer && baseStateHash != 0 && animator.HasState(layer, baseStateHash))
            {
                stateHash = baseStateHash;
                return true;
            }
            stateHash = 0;
            return false;
        }

        internal void RecordSkillState(Animator animator, int hash, int layer)
        {
            if (hasBaseAnimatorState && baseStateLayer == layer && baseStateHash != 0)
                precedingState = baseStateHash;
            else if (!HasActiveSkillState || layer != skillStateLayer)
                precedingState = animator.GetCurrentAnimatorStateInfo(layer).fullPathHash;
            skillStateHash = hash;
            skillStateLayer = layer;
            skillStateFrame = Time.frameCount;
            if (hasBaseAnimatorState && baseStateLayer == layer)
                EnsureBaseAnimatorResumeMonitor();
        }

        internal void ClearActiveSkillStateForOverlayClip()
        {
            skillStateHash = 0;
            skillStateFrame = 0;
        }

        internal void OnBaseAnimationSetToPlayable()
        {
            hasBaseAnimatorState = false;
            pendingBaseAnimatorState = false;
            baseStateHash = 0;
            baseStateLayer = 0;
            baseStateAnimatorId = 0;
            baseStateTransition = 0f;
            baseResumeTask?.OnDisposed();
        }

        internal void PlayBaseAnimatorState(Animator animator, int stateHash, int layerIndex, float transitionSeconds, double initialTime)
        {
            if (!animator) return;
            hasBaseAnimatorState = true;
            baseStateHash = stateHash;
            baseStateLayer = layerIndex;
            baseStateTransition = Mathf.Max(0f, transitionSeconds);
            baseStateAnimatorId = animator.GetInstanceID();

            if (animator.TryGetComponent<SkillClipPlayer>(out var player))
                player.ClearBaseClip(transitionSeconds);

            if (HasActiveSkillState && skillStateLayer == layerIndex)
            {
                precedingState = stateHash;
                pendingBaseAnimatorState = true;
                EnsureBaseAnimatorResumeMonitor();
                return;
            }

            if (HitReactionClipPlayer.IsPlayingStateOn(this, layerIndex))
            {
                HitReactionClipPlayer.UpdateBaselineResumeState(this, animator, layerIndex, stateHash);
                pendingBaseAnimatorState = true;
                EnsureBaseAnimatorResumeMonitor();
                return;
            }

            pendingBaseAnimatorState = false;
            SkillMotion.ApplyAnimatorState(animator, stateHash, layerIndex, transitionSeconds, initialTime, idempotent: true);
        }

        internal bool TryResumeBaseAnimatorState(Animator animator, bool immediate)
        {
            if (!hasBaseAnimatorState || !animator || !animator.runtimeAnimatorController ||
                animator.GetInstanceID() != baseStateAnimatorId ||
                baseStateLayer < 0 || baseStateLayer >= animator.layerCount ||
                !animator.HasState(baseStateLayer, baseStateHash))
                return false;

            SkillMotion.ApplyAnimatorState(animator, baseStateHash, baseStateLayer, immediate ? 0f : baseStateTransition, 0d, idempotent: true);
            return true;
        }

        private void EnsureBaseAnimatorResumeMonitor()
        {
            if ((!hasBaseAnimatorState && !hasPendingControllerRestore) || baseResumeTask != null || !gameObject.activeInHierarchy) return;
            baseResumeTask = new BaseAnimatorResumeTask(this);
            SkillScheduler.EnqueuePreCountedUpdateTask(baseResumeTask);
        }

        private void CaptureInitialControllerStateIfNeeded(Animator animator, int layerIndex)
        {
            if (hasInitialControllerSnapshot || hasPermanentBase || buffBaseLeases.Count > 0) return;
            if (!animator || !animator.runtimeAnimatorController) return;
            int layer = layerIndex >= 0 && layerIndex < animator.layerCount ? layerIndex : 0;
            if (layer >= animator.layerCount) return;
            int hash = HasActiveSkillState && skillStateLayer == layer && precedingState != 0
                ? precedingState
                : (animator.IsInTransition(layer)
                    ? animator.GetNextAnimatorStateInfo(layer).fullPathHash
                    : animator.GetCurrentAnimatorStateInfo(layer).fullPathHash);
            if (hash == 0) return;
            hasInitialControllerSnapshot = true;
            initialControllerAnimatorId = animator.GetInstanceID();
            initialControllerLayer = layer;
            initialControllerStateHash = hash;
        }

        private void FlushPendingControllerRestore(Animator animator, bool immediate)
        {
            if (!hasPendingControllerRestore) return;
            int animId = pendingControllerRestoreAnimatorId;
            int layer = pendingControllerRestoreLayer;
            int hash = pendingControllerRestoreHash;
            float transition = immediate ? 0f : pendingControllerRestoreTransition;
            hasPendingControllerRestore = false;
            pendingControllerRestoreAnimatorId = 0;
            pendingControllerRestoreLayer = 0;
            pendingControllerRestoreHash = 0;
            pendingControllerRestoreTransition = 0f;
            if (!animator || animator.GetInstanceID() != animId) return;
            SkillMotion.ApplyAnimatorState(animator, hash, layer, transition, 0d, idempotent: true);
        }

        private void RestoreToInitialControllerState(Animator animator, SkillMotion removedMotion)
        {
            OnBaseAnimationSetToPlayable();
            if (!animator) return;
            float fadeSeconds = removedMotion != null
                ? (removedMotion.source == SkillMotion.Source.AnimationClip
                    ? (removedMotion.enableClipBlend ? Mathf.Max(0f, removedMotion.clipBlendInSeconds) : 0f)
                    : Mathf.Max(0f, removedMotion.transitionSeconds))
                : 0f;
            if (animator.TryGetComponent<SkillClipPlayer>(out var player))
                player.ClearBaseClip(fadeSeconds);

            if (!hasInitialControllerSnapshot || animator.GetInstanceID() != initialControllerAnimatorId ||
                !animator.runtimeAnimatorController || initialControllerLayer < 0 ||
                initialControllerLayer >= animator.layerCount ||
                !animator.HasState(initialControllerLayer, initialControllerStateHash))
                return;

            if (HasActiveSkillState && skillStateLayer == initialControllerLayer)
            {
                precedingState = initialControllerStateHash;
                hasPendingControllerRestore = true;
                pendingControllerRestoreAnimatorId = initialControllerAnimatorId;
                pendingControllerRestoreLayer = initialControllerLayer;
                pendingControllerRestoreHash = initialControllerStateHash;
                pendingControllerRestoreTransition = fadeSeconds;
                EnsureBaseAnimatorResumeMonitor();
                return;
            }

            if (HitReactionClipPlayer.IsPlayingStateOn(this, initialControllerLayer))
            {
                HitReactionClipPlayer.UpdateBaselineResumeState(this, animator, initialControllerLayer, initialControllerStateHash);
                hasPendingControllerRestore = true;
                pendingControllerRestoreAnimatorId = initialControllerAnimatorId;
                pendingControllerRestoreLayer = initialControllerLayer;
                pendingControllerRestoreHash = initialControllerStateHash;
                pendingControllerRestoreTransition = fadeSeconds;
                EnsureBaseAnimatorResumeMonitor();
                return;
            }

            SkillMotion.ApplyAnimatorState(animator, initialControllerStateHash, initialControllerLayer, fadeSeconds, 0d, idempotent: true);
        }

        private void EnsureObservingBaseBuffHolder(ulong holderRuntimeId)
        {
            if (holderRuntimeId == 0 || !observedBaseBuffHolderIds.Add(holderRuntimeId)) return;
            var holder = GameManager.GetEntityByRuntimeId(holderRuntimeId);
            if (holder != null) holder.RegisterOverTimeChangeCallback(OnObservedBaseBuffChanged);
            if (!subscribedBaseBuffExitHook)
            {
                subscribedBaseBuffExitHook = true;
                GameManager.RuntimeEntityUnregistering -= OnObservedBaseBuffHolderExiting;
                GameManager.RuntimeEntityUnregistering += OnObservedBaseBuffHolderExiting;
            }
        }

        private void PruneUnusedBaseBuffHolders()
        {
            if (observedBaseBuffHolderIds.Count == 0) return;
            List<ulong> stale = null;
            foreach (ulong holderId in observedBaseBuffHolderIds)
            {
                bool stillUsed = false;
                for (int i = 0; i < buffBaseLeases.Count; i++)
                {
                    if (buffBaseLeases[i].holderRuntimeId == holderId)
                    {
                        stillUsed = true;
                        break;
                    }
                }
                if (!stillUsed)
                {
                    stale ??= new List<ulong>();
                    stale.Add(holderId);
                }
            }
            if (stale != null)
            {
                for (int i = 0; i < stale.Count; i++)
                {
                    observedBaseBuffHolderIds.Remove(stale[i]);
                    GameManager.GetEntityByRuntimeId(stale[i])?.UnRegisterOverTimeChangeCallback(OnObservedBaseBuffChanged);
                }
            }
            if (observedBaseBuffHolderIds.Count == 0 && subscribedBaseBuffExitHook)
            {
                subscribedBaseBuffExitHook = false;
                GameManager.RuntimeEntityUnregistering -= OnObservedBaseBuffHolderExiting;
            }
        }

        private void UnregisterAllBaseBuffObservers()
        {
            foreach (ulong holderId in observedBaseBuffHolderIds)
                GameManager.GetEntityByRuntimeId(holderId)?.UnRegisterOverTimeChangeCallback(OnObservedBaseBuffChanged);
            observedBaseBuffHolderIds.Clear();
            buffBaseLeases.Clear();
            if (subscribedBaseBuffExitHook)
            {
                subscribedBaseBuffExitHook = false;
                GameManager.RuntimeEntityUnregistering -= OnObservedBaseBuffHolderExiting;
            }
        }

        private void OnObservedBaseBuffHolderExiting(ulong runtimeId, EntityComponent exitingActor)
        {
            if (runtimeId == 0 || !observedBaseBuffHolderIds.Contains(runtimeId)) return;
            observedBaseBuffHolderIds.Remove(runtimeId);
            GameManager.GetEntityByRuntimeId(runtimeId)?.UnRegisterOverTimeChangeCallback(OnObservedBaseBuffChanged);
            if (!this || !gameObject || exitingActor == this)
            {
                UnregisterAllBaseBuffObservers();
                return;
            }
            SkillMotion removedMotion = null;
            bool removedAny = false;
            for (int i = buffBaseLeases.Count - 1; i >= 0; i--)
            {
                if (buffBaseLeases[i].holderRuntimeId != runtimeId) continue;
                removedMotion ??= buffBaseLeases[i].motion;
                buffBaseLeases.RemoveAt(i);
                removedAny = true;
            }
            PruneUnusedBaseBuffHolders();
            if (removedAny) ReapplyEffectiveBaseAnimation(removedMotion);
        }

        private void OnObservedBaseBuffChanged(string uid, OverTimeEffectData data, OverTimeEffectEventType change)
        {
            if (change != OverTimeEffectEventType.Remove || !this || !gameObject || buffBaseLeases.Count == 0)
                return;

            SkillMotion removedMotion = null;
            bool removedAny = false;
            for (int i = buffBaseLeases.Count - 1; i >= 0; i--)
            {
                var lease = buffBaseLeases[i];
                if (!string.Equals(lease.buffUid, uid, System.StringComparison.Ordinal))
                    continue;
                var holder = GameManager.GetEntityByRuntimeId(lease.holderRuntimeId);
                if (holder != null && holder.GetOverTimeEffect(uid) != null)
                    continue;
                removedMotion ??= lease.motion;
                buffBaseLeases.RemoveAt(i);
                removedAny = true;
            }

            if (!removedAny) return;
            PruneUnusedBaseBuffHolders();
            ReapplyEffectiveBaseAnimation(removedMotion);
        }

        private bool TrySelectEffectiveBaseMotion(out SkillMotion motion)
        {
            motion = null;
            ulong bestOrder = 0;
            if (hasPermanentBase && permanentBaseMotion != null)
            {
                motion = permanentBaseMotion;
                bestOrder = permanentBaseOrder;
            }
            for (int i = 0; i < buffBaseLeases.Count; i++)
            {
                var lease = buffBaseLeases[i];
                if (lease.motion != null && lease.order >= bestOrder)
                {
                    motion = lease.motion;
                    bestOrder = lease.order;
                }
            }
            return motion != null;
        }

        private void ReapplyEffectiveBaseAnimation(SkillMotion removedMotion)
        {
            var animator = SkillAnimator;
            if (!animator) return;
            if (TrySelectEffectiveBaseMotion(out var effective))
            {
                hasPendingControllerRestore = false;
                effective.PlayAtTimeDirect(animator, this, default, 0d, out _);
                return;
            }
            RestoreToInitialControllerState(animator, removedMotion);
        }

        internal bool ApplyBaseMotion(Animator animator, SkillMotion binding, GraphRuntimeState cast, double initialTime, out string error)
        {
            if (!animator || binding == null)
            {
                error = !animator ? "角色缺少 Animator" : "未配置角色动作";
                return false;
            }

            bool isRestoreBuff = cast.isBuffTick && binding.restoreBaseOnBuffEnd && !string.IsNullOrEmpty(cast.RootState.instanceUid);
            if (isRestoreBuff)
            {
                string buffUid = cast.RootState.instanceUid;
                Entity holder = mData != null && mData.GetOverTimeEffect(buffUid) != null
                    ? mData
                    : cast.RootState.GetInvolvedEntity("Target");
                ulong holderId = holder != null ? holder.RuntimeId : 0UL;
                if (holder == null || holderId == 0UL || holder.GetOverTimeEffect(buffUid) == null)
                {
                    error = null;
                    return true;
                }

                int targetLayer = 0;
                if (binding.source == SkillMotion.Source.AnimatorState &&
                    binding.TryResolveAnimatorState(animator, out int resolvedLayer, out _, out _, out _))
                    targetLayer = resolvedLayer;
                CaptureInitialControllerStateIfNeeded(animator, targetLayer);

                int existingIdx = -1;
                for (int i = 0; i < buffBaseLeases.Count; i++)
                {
                    if (string.Equals(buffBaseLeases[i].buffUid, buffUid, System.StringComparison.Ordinal) &&
                        buffBaseLeases[i].holderRuntimeId == holderId)
                    {
                        existingIdx = i;
                        break;
                    }
                }

                if (existingIdx >= 0 && buffBaseLeases[existingIdx].motion.SameBaseTarget(binding))
                {
                    if (TrySelectEffectiveBaseMotion(out var active) && active.SameBaseTarget(binding))
                    {
                        hasPendingControllerRestore = false;
                        return binding.PlayAtTimeDirect(animator, this, cast, initialTime, out error);
                    }
                    error = null;
                    return true;
                }

                var snapshot = binding.Copy();
                ulong order = ++baseMotionOrderCounter;
                var lease = new BuffBaseLease { buffUid = buffUid, holderRuntimeId = holderId, motion = snapshot, order = order };
                if (existingIdx >= 0) buffBaseLeases[existingIdx] = lease;
                else buffBaseLeases.Add(lease);
                EnsureObservingBaseBuffHolder(holderId);
                hasPendingControllerRestore = false;
                return snapshot.PlayAtTimeDirect(animator, this, cast, initialTime, out error);
            }

            hasPermanentBase = true;
            permanentBaseMotion = binding.Copy();
            permanentBaseOrder = ++baseMotionOrderCounter;
            hasPendingControllerRestore = false;
            return permanentBaseMotion.PlayAtTimeDirect(animator, this, cast, initialTime, out error);
        }

        internal void ClearBaseAnimation()
        {
            ClearPendingBaseMotion();
            UnregisterAllBaseBuffObservers();
            hasPermanentBase = false;
            permanentBaseMotion = null;
            permanentBaseOrder = 0;
            hasInitialControllerSnapshot = false;
            initialControllerAnimatorId = initialControllerLayer = initialControllerStateHash = 0;
            hasPendingControllerRestore = false;
            pendingControllerRestoreAnimatorId = pendingControllerRestoreLayer = pendingControllerRestoreHash = 0;
            pendingControllerRestoreTransition = 0f;
            OnBaseAnimationSetToPlayable();
        }

        internal void LeaveSkillStateForReaction()
        {
            int resume = hasBaseAnimatorState && baseStateLayer == skillStateLayer && baseStateHash != 0 ? baseStateHash : precedingState;
            if (HasActiveSkillState && resume != skillStateHash && SkillAnimator && SkillAnimator.HasState(skillStateLayer, resume))
                SkillClipPlayer.PlayForegroundState(SkillAnimator, resume, skillStateLayer, 0f);
        }

        internal bool HasActiveSkillState
        {
            get
            {
                var animator = SkillAnimator;
                if (skillStateHash == 0 || !animator || !animator.runtimeAnimatorController || skillStateLayer >= animator.layerCount) return false;
                if (skillStateFrame == Time.frameCount) return true;
                var info = animator.IsInTransition(skillStateLayer) ? animator.GetNextAnimatorStateInfo(skillStateLayer) :
                    animator.GetCurrentAnimatorStateInfo(skillStateLayer);
                return info.fullPathHash == skillStateHash && info.normalizedTime < 1f;
            }
        }

        private Animator skillAnimator;
        private BaseResLoaderAsyncMono resourceLoader;
        private SkillOwnedPrefabSlot modelSlot;
        private bool hasPendingMotion;
        private PendingMotion pendingMotion;
        private bool hasPendingBaseMotion;
        private PendingMotion pendingBaseMotion;

        public BaseResLoaderAsyncMono ResourceLoader =>
            resourceLoader ? resourceLoader : (resourceLoader = GetComponent<BaseResLoaderAsyncMono>());

        public GameObject ActiveModelInstance => modelSlot ? modelSlot.Instance : null;
        public bool IsModelLoading => modelSlot && modelSlot.IsLoading;
        internal bool HasPendingMotion => hasPendingMotion;

        internal bool HasActiveCastAnimation(uint sourceCastVersion)
        {
            if (hasPendingMotion && pendingMotion.cast.sourceCastVersion == sourceCastVersion)
                return true;
            if (HasActiveSkillState)
                return true;
            var animator = SkillAnimator;
            if (animator && animator.TryGetComponent<SkillClipPlayer>(out var player) && player.IsPlayingForCast(sourceCastVersion))
                return true;
            return false;
        }

        public void ClearPendingMotion()
        {
            ClearPendingOverlayMotion();
            ClearPendingBaseMotion();
        }

        private void ClearPendingOverlayMotion()
        {
            hasPendingMotion = false;
            pendingMotion = default;
        }

        private void ClearPendingBaseMotion()
        {
            hasPendingBaseMotion = false;
            pendingBaseMotion = default;
        }

        public bool PlaySkillMotion(SkillMotion binding, GraphRuntimeState cast, out string error, string contextLabel = null)
        {
            if (GameSkillPaths.PresentationDisabled) { error = null; return true; }
            if (binding == null)
            {
                error = "未配置角色动作";
                return false;
            }
            if (cast.RootState.isHitReaction)
            {
                if (!TryGetComponent<HitReactionClipPlayer>(out var player)) player = gameObject.AddComponent<HitReactionClipPlayer>();
                error = binding.CheckConfigOnly();
                return error == null && player.Play(RegisteredRuntimeId, cast.ReactionOwnerId, cast.ReactionRunId, binding,
                    !cast.wallReactionBranch || cast.includeWallMotionDuration);
            }
            var animator = SkillAnimator;
            if (!animator && IsModelLoading)
            {
                error = binding.CheckConfigOnly();
                if (error != null || (!binding.isBaseAnimation && cast.CastInterrupted)) return false;
                var queued = new PendingMotion
                {
                    binding = binding.Copy(),
                    cast = cast,
                    unitRuntimeId = mData != null ? mData.RuntimeId : 0UL,
                    startedAt = CombatClock.Now(),
                    initialLag = UnitHitLagDriver.AccumulatedDelay(RegisteredRuntimeId),
                    contextLabel = contextLabel,
                };
                if (binding.isBaseAnimation)
                {
                    hasPendingBaseMotion = true;
                    pendingBaseMotion = queued;
                }
                else
                {
                    hasPendingMotion = true;
                    pendingMotion = queued;
                }
                return true;
            }

            if (binding.isBaseAnimation) ClearPendingBaseMotion();
            else ClearPendingOverlayMotion();
            return binding.Play(animator, cast, out error);
        }

        private void ReplayPendingMotion()
        {
            if (hasPendingBaseMotion)
            {
                var pendingBase = pendingBaseMotion;
                ClearPendingBaseMotion();
                ReplayOnePendingMotion(pendingBase);
            }
            if (hasPendingMotion)
            {
                var pending = pendingMotion;
                ClearPendingOverlayMotion();
                ReplayOnePendingMotion(pending);
            }
        }

        private void ReplayOnePendingMotion(PendingMotion pending)
        {
            if (pending.binding == null || (!pending.binding.isBaseAnimation && pending.cast.CastInterrupted))
                return;
            if (pending.unitRuntimeId != 0UL && (mData == null || mData.RuntimeId != pending.unitRuntimeId))
                return;

            var animator = SkillAnimator;
            if (!animator) return;

            double elapsed = System.Math.Max(0d, CombatClock.Now() - pending.startedAt -
                (UnitHitLagDriver.AccumulatedDelay(pending.unitRuntimeId) - pending.initialLag));
            if (!pending.binding.PlayAtTime(animator, pending.cast, elapsed, out var error) && error != null)
            {
                string prefix = !string.IsNullOrEmpty(pending.contextLabel) ? pending.contextLabel + " · " : "";
                Debug.LogWarning(prefix + error, this);
            }
        }

        public SkillOwnedPrefabSlot LoadModelPrefab(
            SkillPrefabBinding binding,
            string slotName = "角色外观",
            System.Action<GameObject> onLoaded = null,
            float loadingTimeoutSeconds = 30f,
            System.Action onFailed = null)
        {
            ClearModelPrefab();
            if (binding == null || !binding.TryGetAddress(out string address))
            {
                onFailed?.Invoke();
                return null;
            }

            var selfHandle = new SkillEntityHandle(this);
            bool callbackInvoked = false;
            var createdSlot = SkillOwnedPrefabSlot.Create(
                ResourceLoader,
                transform,
                slotName,
                address,
                CombatClock.Now(),
                timed: false,
                applyCatchUp: false,
                onSpawned: instance =>
                {
                    callbackInvoked = true;
                    var actor = selfHandle.Actor
                        ? selfHandle.Actor
                        : (instance ? instance.GetComponentInParent<EntityComponent>() : null);
                    if (actor)
                    {
                        if (instance && !instance.activeSelf)
                            instance.SetActive(true);
                        if (!actor.modelSlot && instance)
                            actor.modelSlot = instance.GetComponentInParent<SkillOwnedPrefabSlot>();
                        actor.skillAnimator = null;
                        actor.RebindBoneSlots();
                        if (actor.TryGetComponent<UnitFlash>(out var flash))
                            flash.RefreshPendingRenderers();
                        actor.ReplayPendingMotion();
                        if (actor.TryGetComponent<HitReactionClipPlayer>(out var reaction)) reaction.ResumeWithModel();
                    }
                    onLoaded?.Invoke(instance);
                },
                loadingTimeoutSeconds: loadingTimeoutSeconds,
                trackTemporary: false,
                onFailed: () =>
                {
                    callbackInvoked = true;
                    var actor = selfHandle.Actor;
                    if (actor && actor.modelSlot && actor.modelSlot.IsDisposed)
                        actor.modelSlot = null;
                    onFailed?.Invoke();
                });
            if (!callbackInvoked)
                modelSlot = createdSlot;
            return modelSlot;
        }

        private void RebindBoneSlots()
        {
            var anim = SkillAnimator;
            foreach (var childSlot in GetComponentsInChildren<SkillOwnedPrefabSlot>(true))
            {
                if (!childSlot || childSlot == modelSlot) continue;
                if (childSlot.AttachedHumanBone.HasValue)
                {
                    var humanAnchor = anim && anim.avatar && anim.isHuman
                        ? anim.GetBoneTransform(childSlot.AttachedHumanBone.Value)
                        : null;
                    if (humanAnchor && childSlot.transform.parent != humanAnchor)
                    {
                        childSlot.transform.SetParent(humanAnchor, false);
                        childSlot.transform.localPosition = Vector3.zero;
                        childSlot.transform.localRotation = Quaternion.identity;
                    }
                    continue;
                }
                if (childSlot.AttachedBoneName == null) continue;
                var anchor = OriginalSkillVisualAction.Anchor(this, childSlot.AttachedBoneName);
                if (!anchor || childSlot.transform.parent == anchor) continue;
                childSlot.transform.SetParent(anchor, false);
                childSlot.transform.position = OriginalSkillVisualAction.CuePoint(this, anchor, childSlot.AttachedBoneName) +
                    (childSlot.AttachedLocalOffset != Vector3.zero ? anchor.rotation * childSlot.AttachedLocalOffset : Vector3.zero);
                childSlot.transform.rotation = anchor.rotation * childSlot.AttachedLocalRotation;
            }
        }

        public void ClearModelPrefab()
        {
            ClearBaseAnimation();
            ClearPendingMotion();
            if (!modelSlot) return;
            foreach (var clipPlayer in modelSlot.GetComponentsInChildren<SkillClipPlayer>(true))
            {
                if (clipPlayer) clipPlayer.StopClip();
            }
            modelSlot.DisposeSlot();
            modelSlot = null;
            skillAnimator = null;
        }

        public Animator SkillAnimator
        {
            get
            {
                if (!skillAnimator || !skillAnimator.gameObject.activeInHierarchy ||
                    !skillAnimator.transform.IsChildOf(transform))
                    skillAnimator = GetComponentInChildren<Animator>();
                return skillAnimator;
            }
        }

        private void OnTransformChildrenChanged()
        {
            skillAnimator = null;
        }

        #region Variables
        /// <summary>
        /// A reference to the entity's data.
        /// </summary>
        public Entity mData
        {
            get
            {
                if (!SGD_Settings.isRuntime)
                {
                    return GameManager.GetEntity(uid);
                }
                if (id == -1) id = GameManager.EntityManagerData.GetId(uid);
                if (GameManager.GetEntity(id) == null)
                {
                    return null;
                }
                if (GameManager.GetEntity(id).MultipleInstances)
                {
                    if (_multipleInstanceData == null)_multipleInstanceData = GameManager.GetEntity(id).Copy();
                    return _multipleInstanceData;
                }
                else
                {
                    if (_data == null) _data = GameManager.GetEntity(id);
                    return _data;
                }
             
            }
        }
        /// <summary>
        /// The unique string ID for this entity, which connects it to its corresponding entity data.
        /// </summary>
        public string uid;
        /// <summary>
        /// Returns whether this instance represents the player entity.
        /// </summary>
        public bool isPlayer { get {  return uid.ToLower() == "player"; } }
        /// <summary>
        /// Returns whether this entity is currently engaged in some action or interaction.
        /// </summary>
        public bool Engage = false;
        /// <summary>
        /// Returns the target entity that this entity is currently engaging with.
        /// </summary>
        [SerializeReference]
        public EntityComponent EngagedEntity = null;
        /// <summary>
        /// Determines whether this entity can be interacted with or controlled. When set to false, all calculations and controls stop, such as for a dead character.
        /// </summary>
        public bool AvailableForInteraction
        {
            get
            {
                if (mData == null) return false;
                return mData.AvailableForInteraction;
            }
            set
            {
                if (mData != null) mData.AvailableForInteraction = value;
            }
        }
        /// <summary>
        /// The CharacterController component attached on this Entity.
        /// </summary>
        public CharacterController MyCharacterController
        {
            get
            {
                if (mControler == null)
                {
                    if (GetComponent<CharacterController>()) 
                        mControler = GetComponent<CharacterController>();
                    else if(GetComponentInParent<CharacterController>())
                        mControler = GetComponentInParent<CharacterController>();
                }
                return mControler;
            }
        }
        /// <summary>
        /// The Rigidbody component attached on this Entity.
        /// </summary>
        public Rigidbody MyRigidbody
        {
            get
            {
                if (mRigidbody == null)
                {
                    if (GetComponent<Rigidbody>())
                        mRigidbody = GetComponent<Rigidbody>();
                    else if (GetComponentInParent<Rigidbody>())
                        mRigidbody = GetComponentInParent<Rigidbody>();
                }
                return mRigidbody;
            }
        }
        /// <summary>
        /// The position of the entity in the world space.
        /// </summary>
        public Vector3 Position
        {
            get
            {
                return transform.position;
            }
        }
        /// <summary>
        /// The forward direction of the entity. Used instead of rotation since, in many calculations, only the forward direction matters. The up direction can be inferred from the forward vector.
        /// </summary>
        public Vector3 Forward
        {
            get
            {
                return transform.forward;
            }
        }
        /// <summary>
        /// The local scale of the entity.
        /// </summary>
        public Vector3 LocalScale
        {
            get
            {
                return transform.localScale;
            }
        }

        #endregion


        #region MonoBehaviour
        public virtual void OnDestroy()
        {
            ClearBaseAnimation();
            ClearPendingMotion();
            GameManager.RemoveEntityInstance(uid, this);
        }
        public virtual void Awake()
        {
            // Existing prefabs and scenes predate the component requirement.
            SkillPlayback.EnsureResourceLoader(gameObject);
            skillAnimator = GetComponentInChildren<Animator>();
            if (id == -1) id = GameManager.EntityManagerData.GetId(uid);
            RefreshData();
            if (!string.IsNullOrEmpty(uid))
            {
                ApplyData();
                GameManager.SetEntityInstance(uid, this);
            }
            inited = true;
        }
        public virtual void Update()
        {
            if (!inited) return;
            internalTimer += Time.deltaTime;
            if (internalTimer >= GameManager.OverTimeEffectData.OverTimeEffectInterval)
            {
                if (mData != null) mData.UpdateOverTimeEffect(internalTimer);
                internalTimer = 0F;
            }
            UpdateData();
        }
        #endregion

        #region Internal Methods
        public bool UiFold = false; //=====Editor UI

        [System.NonSerialized] protected bool inited = false;
        [SerializeReference, System.NonSerialized] protected Entity _data = null;
        [HideInInspector]
        public Entity _multipleInstanceData = null;
        private ulong registeredRuntimeId;
        internal event System.Action<ulong> RuntimeEntityChanged;
        internal ulong RegisteredRuntimeId
        {
            get => registeredRuntimeId;
            set
            {
                if (registeredRuntimeId == value) return;
                registeredRuntimeId = value;
                RuntimeEntityChanged?.Invoke(value);
            }
        }
        private int id = -1;
        private CharacterController mControler;
        private Rigidbody mRigidbody;
        private float internalTimer = 0F;
        IEnumerator RotateCo(Vector3 _angleOffset, float _duration, bool _worldSpace)
        {
            float _timer = 0F;
            while (_timer < _duration)
            {
                if (_worldSpace)
                {
                    transform.localEulerAngles += _angleOffset * Time.deltaTime / _duration;
                }
                else
                {
                    transform.eulerAngles += _angleOffset * Time.deltaTime / _duration;
                }
                yield return 1;
                _timer += _duration * Time.deltaTime;
            }
        }
        IEnumerator MoveCo(Vector3 _positionOffset, float _duration, bool _worldSpace, bool _stickToGround, Entity interruptOnMove)
        {
            float elapsed = 0f;
            Vector3 worldOffset = _worldSpace ? _positionOffset : transform.TransformDirection(_positionOffset);
            var fixedStep = new WaitForFixedUpdate();
            yield return fixedStep;
            while (elapsed < _duration)
            {
                float next = Mathf.Min(_duration, elapsed + Time.fixedDeltaTime);
                Vector3 delta = worldOffset * ((next - elapsed) / _duration);
                elapsed = next;
                var controller = MyCharacterController;
                var body = controller ? null : MyRigidbody;
                var before = body ? body.position : controller ? controller.transform.position : transform.position;
                if (controller)
                {
                    controller.Move(delta);
                }
                else if (body)
                {
                    body.MovePosition(before + delta);
                }
                else
                {
                    Vector3 _pos = transform.position + delta;
                    if (_stickToGround)
                    {
                        RaycastHit hit;
                        if (Physics.Raycast(_pos, Vector3.down, out hit, 500f, SGD_Settings.Instance.GroundLayer, QueryTriggerInteraction.Ignore))
                        {
                            _pos.y = hit.point.y + 0.01f;
                        }
                    }
                    transform.position = _pos;
                }
                if (interruptOnMove != null && !body && (controller ? controller.transform.position : transform.position) != before)
                {
                    interruptOnMove.InterruptCast();
                    interruptOnMove = null;
                }

                yield return fixedStep;
                // Rigidbody.MovePosition is observable after physics has advanced.
                if (interruptOnMove != null && body && body.position != before)
                {
                    interruptOnMove.InterruptCast();
                    interruptOnMove = null;
                }
            }
        }
        IEnumerator ScaleCo(Vector3 _target, float _duration)
        {
            float _timer = 0F;
            while (_timer < _duration)
            {
                transform.localScale = Vector3.Lerp(transform.localScale, _target, Time.deltaTime / _duration);
                yield return 1;
                _timer += _duration * Time.deltaTime;
            }
        }
        #endregion

        #region Methods

        /// <summary>
        /// Retrieve an extension Module by its type.
        /// </summary>
        /// <typeparam name="T"></typeparam>
        /// <returns></returns>
        public T GetModule<T>() where T : EntityModule
        {
            if (mData == null) return null;
            return mData.GetModule<T>();
        }


        /// <summary>
        /// Returns whether the entity has a matching tag with the provided tag string.
        /// </summary>
        /// <param name="_filter"></param>
        /// <returns></returns>
        public bool hasMatchingTag(string _filter)
        {
            if (mData != null)
            {
                return mData.hasMatchingTag(_filter);
            }
            return false;
        }
        /// <summary>
        /// Returns whether the entity has a matching tag from the provided list of tag strings.
        /// </summary>
        /// <param name="_filters"></param>
        /// <returns></returns>
        public bool hasMatchingTag(List<string> _filters)
        {
            foreach (var obj in _filters) {
                if (hasMatchingTag(obj)) return true;
            }
            return false;
        }

        /// <summary>
        /// Relink the Entity data with database.
        /// </summary>
        public void RefreshData()
        {
            internalTimer = 0f;
            id = -1;
            _data = null;
            _multipleInstanceData = null;
            if (RegisteredRuntimeId != 0) GameManager.BindSceneEntity(this, mData);
        }

        /// <summary>
        /// Registers a callback for changes to the entity's attributes.
        /// </summary>
        /// <param name="_callback"></param>
        public void RegisterAttributeChangeCallback(AttributeChangeEvent _callback)
        {
             mData.RegisterAttributeChangeCallback(_callback);
        }
        /// <summary>
        /// Unregisters a previously registered attribute change callback.
        /// </summary>
        /// <param name="_callback"></param>
        public void UnRegisterAttributeChangeCallback(AttributeChangeEvent _callback)
        {
            mData.UnRegisterAttributeChangeCallback(_callback);
        }
        /// <summary>
        /// Clears all registered attribute change callbacks.
        /// </summary>
        public void ClearAttributeChangeCallback()
        {
            mData.ClearAttributeChangeCallback();
        }
        /// <summary>
        /// Registers a callback for entity events.
        /// </summary>
        /// <param name="_callback"></param>
        public void RegisterEntityEventCallback(EntityEvent _callback)
        {
            mData.RegisterEntityEventCallback(_callback);
        }
        /// <summary>
        /// Unregisters a previously registered entity event callback.
        /// </summary>
        /// <param name="_callback"></param>
        public void UnRegisterEntityEventCallback(EntityEvent _callback)
        {
            mData.UnRegisterEntityEventCallback(_callback);
        }
        /// <summary>
        /// Clears all registered entity event callbacks.
        /// </summary>
        public void ClearEntityEventCallback()
        {
            mData.ClearEntityEventCallback();
        }
        /// <summary>
        /// Registers a callback for over-time effect changes on this entity.
        /// </summary>
        /// <param name="_callback"></param>
        public void RegisterOverTimeChangeCallback(OverTimeEffectChangeEvent _callback)
        {
            mData.RegisterOverTimeChangeCallback(_callback);
        }
        /// <summary>
        /// Unregisters a previously registered over-time effect change callback.
        /// </summary>
        /// <param name="_callback"></param>
        public void UnRegisterOverTimeChangeCallback(OverTimeEffectChangeEvent _callback)
        {
            mData.UnRegisterOverTimeChangeCallback(_callback);
        }
        /// <summary>
        /// Clears all registered over-time effect change callbacks.
        /// </summary>
        public void ClearOverTimeChangeCallback()
        {
            mData.ClearOverTimeChangeCallback();
        }
        /// <summary>
        /// Applies entity data from the database to this instance, such as position, rotation, and scale. Developers can override this for extra data specific to their needs.
        /// </summary>
        public virtual void ApplyData() {
            if (mData == null) return;
            if (mData.MultipleInstances) return;
            if (MyCharacterController) MyCharacterController.enabled = false;
            transform.position = mData.Position;
            transform.rotation = Quaternion.LookRotation(mData.Forward,Vector3.up);
            transform.localScale = mData.Scale;
            if (MyCharacterController) MyCharacterController.enabled = true;
        }
        /// <summary>
        /// Updates the entity data to the database, including position, rotation, and scale. Developers can override this for extra data updates.
        /// </summary>
        public virtual void UpdateData()
        {
            if (mData == null) return;
            mData.Position = transform.position;
            mData.Forward = transform.forward;
            mData.Scale = transform.localScale;
        }


        public int GetOverTimeEffectCountByTag(string tag) => mData?.GetOverTimeEffectCountByTag(tag) ?? 0;

        public int GetOverTimeEffectLayersByTag(string tag) => mData?.GetOverTimeEffectLayersByTag(tag) ?? 0;

        public float GetOverTimeEffectRemainingTicks(string key, bool byTag) =>
            mData?.GetOverTimeEffectRemainingTicks(key, byTag) ?? 0f;

        public float GetOverTimeEffectRemainingVariableSum(string key, bool byTag, string variableUid, float fallback = 1f) =>
            mData?.GetOverTimeEffectRemainingVariableSum(key, byTag, variableUid, fallback) ?? 0f;

        public int DispellOverTimeEffectsByTag(string tag, out int affectedCount)
        {
            affectedCount = 0;
            return mData?.DispellOverTimeEffectsByTag(tag, out affectedCount) ?? 0;
        }

        public int RemoveOverTimeEffectsByTag(string tag, out int removedCount)
        {
            removedCount = 0;
            return mData?.RemoveOverTimeEffectsByTag(tag, out removedCount) ?? 0;
        }

        /// <summary>
        /// Adds an over-time effect by its string UID and the dealer entity. Returns the OverTimeEffectData.
        /// </summary>
        /// <param name="_uid"></param>
        /// <param name="_dealer"></param>
        /// <returns></returns>
        public OverTimeEffectData AddOverTimeEffect(string _uid, Entity _dealer)
        {
            if (mData == null) return null;
            return mData.AddOverTimeEffect(_uid, _dealer);
        }
        /// <summary>
        /// Dispels an over-time effect by its string UID. The success depends on the settings, and it only removes one layer of the effect.
        /// </summary>
        /// <param name="_uid"></param>
        /// <returns></returns>
        public OverTimeEffectData DispellOverTimeEffect(string _uid)
        {
            if (mData == null) return null;
            return mData.DispellOverTimeEffect(_uid);
        }
        /// <summary>
        /// Completely removes an over-time effect by its string UID, ensuring success and removing all layers.
        /// </summary>
        /// <param name="_uid"></param>
        public void RemoveOverTimeEffect(string _uid)
        {
            if (mData == null) return;
            mData.RemoveOverTimeEffect(_uid);
        }

        /// <summary>
        /// Sets the entity's position in world space. If _stickToGround is true, it will adjust the Y-axis to match the ground height.
        /// </summary>
        /// <param name="_pos"></param>
        /// <param name="_stickToGround"></param>
        public void SetPosition(Vector3 _pos, bool _stickToGround = true)
        {
            if (_stickToGround)
            {
                RaycastHit hit;
                if (Physics.Raycast(transform.position, Vector3.down, out hit, 500f, SGD_Settings.Instance.GroundLayer, QueryTriggerInteraction.Ignore))
                {
                    _pos.y = hit.point.y + 0.01f;
                }
            }
            transform.position = _pos;
        }
        /// <summary>
        /// Sets the euler angles in world space or local space.
        /// </summary>
        /// <param name="_angle"></param>
        /// <param name="_worldSpace"></param>
        public void SetEulerAngles(Vector3 _angle,bool _worldSpace=true)
        {
            if (_worldSpace)
            {
                transform.eulerAngles = _angle;
            }
            else
            {
                transform.localEulerAngles = _angle;
            }
        }
        /// <summary>
        /// Sets the scale in local space.
        /// </summary>
        /// <param name="_scale"></param>
        public void SetScale(Vector3 _scale)
        {
            transform.localScale = _scale;
        }
        /// <summary>
        /// Moves the entity over a specified duration, optionally sticking to the ground.
        /// </summary>
        /// <param name="_positionOffset"></param>
        /// <param name="_duration"></param>
        /// <param name="_worldSpace"></param>
        /// <param name="_stickToGround"></param>
        public void Move(Vector3 _positionOffset, float _duration,bool _worldSpace,bool _stickToGround=true)
        {
            Move(_positionOffset, _duration, _worldSpace, _stickToGround, false);
        }

        public void Move(Vector3 offset, float duration, bool worldSpace, bool stickToGround, bool interruptCast)
        {
            if (offset == Vector3.zero) return;
            float dur = Mathf.Max(CombatClock.FixedDeltaTime, duration);
            var interrupt = interruptCast ? mData : null;
            if (GameSkillPaths.UseCoroutineFreeScheduler)
            {
                SkillScheduler.ScheduleEntityFixedMove(this, offset, dur, worldSpace, stickToGround, interrupt);
                return;
            }
            SkillPlayback.CountLegacyCoroutine();
            StartCoroutine(MoveCo(offset, dur, worldSpace, stickToGround, interrupt));
        }

        /// <summary>
        /// Rotates the entity over a specified duration.
        /// </summary>
        /// <param name="_angleOffset"></param>
        /// <param name="_duration"></param>
        /// <param name="_worldSpace"></param>
        public void Rotate(Vector3 _angleOffset, float _duration, bool _worldSpace)
        {
            float dur = Mathf.Max(CombatClock.DeltaTime, _duration);
            if (GameSkillPaths.UseCoroutineFreeScheduler)
            {
                SkillScheduler.ScheduleEntityRotate(this, _angleOffset, dur, _worldSpace);
                return;
            }
            SkillPlayback.CountLegacyCoroutine();
            StartCoroutine(RotateCo(_angleOffset, dur, _worldSpace));
        }

        /// <summary>
        /// Scales the entity over a specified duration.
        /// </summary>
        /// <param name="_scale"></param>
        /// <param name="_duration"></param>
        public void Scale(Vector3 _scale, float _duration)
        {
            float dur = Mathf.Max(CombatClock.DeltaTime, _duration);
            if (GameSkillPaths.UseCoroutineFreeScheduler)
            {
                SkillScheduler.ScheduleEntityScale(this, _scale, dur);
                return;
            }
            SkillPlayback.CountLegacyCoroutine();
            StartCoroutine(ScaleCo(_scale, dur));
        }

        /// <summary>
        /// Retrieves a custom float value for the entity by its unique UID.
        /// </summary>
        /// <param name="_uid"></param>
        /// <returns></returns>
        public float GetCustomFloat(string _uid)
        {
            if (mData == null) return 0F;
            return mData.GetCustomFloat(_uid);
        }
        /// <summary>
        /// Retrieves a custom integer value for the entity by its unique UID.
        /// </summary>
        /// <param name="_uid"></param>
        /// <returns></returns>
        public int GetCustomInt(string _uid)
        {
            if (mData == null) return 0;
            return mData.GetCustomInt(_uid);
        }
        /// <summary>
        /// Retrieves a custom boolean value for the entity by its unique UID.
        /// </summary>
        /// <param name="_uid"></param>
        /// <returns></returns>
        public bool GetCustomBool(string _uid)
        {
            if (mData == null) return false;
            return mData.GetCustomBool(_uid);
        }
        /// <summary>
        /// Retrieves a custom string value for the entity by its unique UID.
        /// </summary>
        /// <param name="_uid"></param>
        /// <returns></returns>
        public string GetCustomString(string _uid)
        {
            if (mData == null) return "";
            return mData.GetCustomString(_uid);
        }
        /// <summary>
        /// Retrieves a custom integer list for the entity by its unique UID.
        /// </summary>
        /// <param name="_uid"></param>
        /// <returns></returns>
        public IntList GetCustomIntList(string _uid)
        {
            if (mData == null) return new IntList();
            return mData.GetCustomIntList(_uid);
        }
        /// <summary>
        /// Retrieves a custom ID-to-integer list for the entity by its unique UID.
        /// </summary>
        /// <param name="_uid"></param>
        /// <returns></returns>
        public IdIntList GetCustomIdIntList(string _uid)
        {
            if (mData == null) return new IdIntList();
            return mData.GetCustomIdIntList(_uid);
        }
        /// <summary>
        /// Retrieves a custom ID-to-float list for the entity by its unique UID.
        /// </summary>
        /// <param name="_uid"></param>
        /// <returns></returns>
        public IdFloatList GetCustomIdFloatList(string _uid)
        {
            if (mData == null) return new IdFloatList();
            return mData.GetCustomIdFloatList(_uid);
        }
        /// <summary>
        /// Overrides the custom float value for the entity by its unique UID.
        /// </summary>
        /// <param name="_uid"></param>
        /// <param name="_value"></param>
        public void SetCustomFloat(string _uid, float _value)
        {
            if (mData == null) return;
            mData.SetCustomFloat(_uid, _value);
        }
        /// <summary>
        /// Overrides the custom integer value for the entity by its unique UID.
        /// </summary>
        /// <param name="_uid"></param>
        /// <param name="_value"></param>
        public void SetCustomInt(string _uid, int _value)
        {
            if (mData == null) return;
            mData.SetCustomInt(_uid, _value);
        }
        /// <summary>
        /// Overrides the custom boolean value for the entity by its unique UID.
        /// </summary>
        /// <param name="_uid"></param>
        /// <param name="_value"></param>
        public void SetCustomBool(string _uid, bool _value)
        {
            if (mData == null) return;
            mData.SetCustomBool(_uid, _value);
        }
        /// <summary>
        /// Overrides the custom string value for the entity by its unique UID.
        /// </summary>
        /// <param name="_uid"></param>
        /// <param name="_value"></param>
        public void SetCustomString(string _uid, string _value)
        {
            if (mData == null) return;
            mData.SetCustomString(_uid, _value);
        }
        /// <summary>
        /// Retrieves the attribute associated with the entity by its unique UID.
        /// </summary>
        /// <param name="_uid"></param>
        /// <returns></returns>
        public Attribute GetAttribute(string _uid)
        {
            return GameManager.GetAttribute(_uid);
        }
        /// <summary>
        /// Retrieves the attribute data associated with the entity by its unique UID.
        /// </summary>
        /// <param name="_uid"></param>
        /// <returns></returns>
        public AttributeData GetAttributeData(string _uid)
        {
            if (mData == null) return null;
            return mData.GetAttributeData(_uid);
        }
        /// <summary>
        /// Retrieves the float value of an attribute by its unique UID.
        /// </summary>
        /// <param name="_uid"></param>
        /// <returns></returns>
        public float GetAttributeFloat(string _uid)
        {
            if (mData == null) return 0F;
            return mData.GetAttributeFloat(_uid);
        }
        /// <summary>
        /// Retrieves the string value of an attribute by its unique UID.
        /// </summary>
        /// <param name="_uid"></param>
        /// <returns></returns>
        public string GetAttributeString(string _uid)
        {
            if (mData == null) return "";
            return mData.GetAttributeString(_uid);
        }
        /// <summary>
        /// Retrieves the integer value of an attribute by its unique UID.
        /// </summary>
        /// <param name="_uid"></param>
        /// <returns></returns>
        public int GetAttributeInt(string _uid)
        {
            if (mData == null) return 0;
            return mData.GetAttributeInt(_uid);
        }
        /// <summary>
        /// Sets the value of an attribute by its unique UID (float).
        /// </summary>
        /// <param name="_uid"></param>
        /// <param name="_value"></param>
        /// <param name="_dealer"></param>
        public void SetAttributeValue(string _uid, float _value, Entity _dealer=null)
        {
            if (mData == null) return;
            mData.GetAttributeData(_uid).SetValue(_value, _dealer);
        }
        /// <summary>
        /// Sets the value of an attribute by its unique UID (string).
        /// </summary>
        /// <param name="_uid"></param>
        /// <param name="_value"></param>
        public void SetAttributeValue(string _uid, string _value)
        {
            if (mData == null) return;
            mData.GetAttributeData(_uid).SetValue(_value);
        }
        /// <summary>
        /// Sets the value of an attribute by its unique UID (integer).
        /// </summary>
        /// <param name="_uid"></param>
        /// <param name="_value"></param>
        /// <param name="_dealer"></param>
        public void SetAttributeValue(string _uid, int _value, Entity _dealer = null)
        {
            if (mData == null) return;
            mData.GetAttributeData(_uid).SetValue(_value, _dealer);
        }
        /// <summary>
        /// Sets the value of an attribute by its integer ID (float).
        /// </summary>
        /// <param name="_id"></param>
        /// <param name="_value"></param>
        /// <param name="_dealer"></param>
        public void SetAttributeValue(int _id, float _value, Entity _dealer = null)
        {
            if (mData == null) return;
            mData.GetAttributeData(_id).SetValue(_value, _dealer);
        }
        /// <summary>
        /// Sets the value of an attribute by its integer ID (string).
        /// </summary>
        /// <param name="_id"></param>
        /// <param name="_value"></param>
        public void SetAttributeValue(int _id, string _value)
        {
            if (mData == null) return;
            mData.GetAttributeData(_id).SetValue(_value);
        }
        /// <summary>
        /// Sets the value of an attribute by its integer ID (integer).
        /// </summary>
        /// <param name="_id"></param>
        /// <param name="_value"></param>
        /// <param name="_dealer"></param>
        public void SetAttributeValue(int _id, int _value, Entity _dealer = null)
        {
            if (mData == null) return;
            mData.GetAttributeData(_id).SetValue(_value, _dealer);
        }
        /// <summary>
        /// Adds a float value to an existing attribute by its unique UID and returns the result.
        /// </summary>
        /// <param name="_uid"></param>
        /// <param name="_value"></param>
        /// <param name="_dealer"></param>
        /// <returns></returns>
        public float AddAttributeValue(string _uid, float _value, Entity _dealer = null)
        {
            if (mData == null) return 0F;
            return mData.GetAttributeData(_uid).AddValue(_value, _dealer);
        }
        /// <summary>
        /// Adds an integer value to an existing attribute by its unique UID and returns the result.
        /// </summary>
        /// <param name="_uid"></param>
        /// <param name="_value"></param>
        /// <param name="_dealer"></param>
        /// <returns></returns>
        public int AddAttributeValue(string _uid, int _value, Entity _dealer = null)
        {
            if (mData == null) return 0;
            return mData.GetAttributeData(_uid).AddValue(_value, _dealer);
        }
        /// <summary>
        /// Adds a float value to an existing attribute by its integer ID and returns the result.
        /// </summary>
        /// <param name="_id"></param>
        /// <param name="_value"></param>
        /// <param name="_dealer"></param>
        /// <returns></returns>
        public float AddAttributeValue(int _id, float _value, Entity _dealer = null)
        {
            if (mData == null) return 0F;
            return mData.GetAttributeData(_id).AddValue(_value, _dealer);
        }
        /// <summary>
        /// Adds an integer value to an existing attribute by its integer ID and returns the result.
        /// </summary>
        /// <param name="_id"></param>
        /// <param name="_value"></param>
        /// <param name="_dealer"></param>
        /// <returns></returns>
        public int AddAttributeValue(int _id, int _value, Entity _dealer = null)
        {
            if (mData == null) return 0;
            return mData.GetAttributeData(_id).AddValue(_value, _dealer);
        }
        /// <summary>
        /// Adds a float value to an existing attribute by its unique UID, clamps the result, and returns the updated value.
        /// </summary>
        /// <param name="_uid"></param>
        /// <param name="_value"></param>
        /// <param name="_min"></param>
        /// <param name="_max"></param>
        /// <param name="_dealer"></param>
        /// <returns></returns>
        public float AddAttributeValueClamp(string _uid, float _value, float _min, float _max,  Entity _dealer = null)
        {
            if (mData == null) return 0F;
            return mData.GetAttributeData(_uid).AddValueClamp(_value, _min, _max, _dealer);
        }
        /// <summary>
        /// Adds a integer value to an existing attribute by its unique UID, clamps the result, and returns the updated value.
        /// </summary>
        /// <param name="_uid"></param>
        /// <param name="_value"></param>
        /// <param name="_min"></param>
        /// <param name="_max"></param>
        /// <param name="_dealer"></param>
        /// <returns></returns>
        public int AddAttributeValueClamp(string _uid, int _value, int _min, int _max, Entity _dealer = null)
        {
            if (mData == null) return 0;
            return mData.GetAttributeData(_uid).AddValueClamp(_value, _min, _max, _dealer);
        }
        /// <summary>
        /// Adds a float value to an existing attribute by its integer ID, clamps the result, and returns the updated value.
        /// </summary>
        /// <param name="_id"></param>
        /// <param name="_value"></param>
        /// <param name="_min"></param>
        /// <param name="_max"></param>
        /// <param name="_dealer"></param>
        /// <returns></returns>
        public float AddAttributeValueClamp(int _id, float _value, float _min, float _max, Entity _dealer = null)
        {
            if (mData == null) return 0F;
            return mData.GetAttributeData(_id).AddValueClamp(_value, _min, _max, _dealer);
        }
        /// <summary>
        /// Adds a integer value to an existing attribute by its integer ID, clamps the result, and returns the updated value.
        /// </summary>
        /// <param name="_id"></param>
        /// <param name="_value"></param>
        /// <param name="_min"></param>
        /// <param name="_max"></param>
        /// <param name="_dealer"></param>
        /// <returns></returns>
        public int AddAttributeValueClamp(int _id, int _value, int _min, int _max, Entity _dealer = null)
        {
            if (mData == null) return 0;
            return mData.GetAttributeData(_id).AddValueClamp(_value, _min, _max, _dealer);
        }


        #endregion 
    }
}
