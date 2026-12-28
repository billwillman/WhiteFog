using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SoftKitty
{
    [Serializable]
    [UnityEngine.Scripting.APIUpdating.MovedFrom(true, "SoftKitty", "Assembly-CSharp")]
    public sealed class SkillPrefabBinding
    {
        public string path = "";
        public string guid = "";

        public bool HasValue => !string.IsNullOrEmpty(path) || !string.IsNullOrEmpty(guid);

        public SkillPrefabBinding Copy() => new SkillPrefabBinding
        {
            path = path,
            guid = guid
        };

        public static bool Same(SkillPrefabBinding a, SkillPrefabBinding b) =>
            (a?.guid ?? "") == (b?.guid ?? "") && (a?.path ?? "") == (b?.path ?? "");

        internal bool TryGetAddress(out string address) =>
            SkillResourceAddresses.TryGetFileName(path, out address);
    }

    public static class SkillEffectCatchUp
    {
        private const double MinCatchUpSeconds = 0.02d;
        private const float MaxCatchUpSeconds = 1.0f;

        public static float EstimateDuration(GameObject prefab, out bool hasLoopingParticles)
        {
            hasLoopingParticles = false;
            if (!prefab) return 0f;

            if (prefab.TryGetComponent<OriginalEffectLifetime>(out var lifetime) && lifetime.seconds > 0f)
                return lifetime.seconds;

            float maxSeconds = 0f;
            foreach (var ps in prefab.GetComponentsInChildren<ParticleSystem>(true))
            {
                var emission = ps.emission;
                if (!emission.enabled) continue;

                var main = ps.main;
                if (main.loop)
                {
                    hasLoopingParticles = true;
                    continue;
                }

                float emitSpan;
                if (emission.rateOverTime.constantMax > 0f || emission.rateOverDistance.constantMax > 0f)
                {
                    emitSpan = main.duration;
                }
                else
                {
                    int burstCount = emission.burstCount;
                    if (burstCount <= 0) continue;
                    bool hasAnyBurst = false;
                    emitSpan = 0f;
                    for (int i = 0; i < burstCount; i++)
                    {
                        var burst = emission.GetBurst(i);
                        if (burst.maxCount <= 0 && burst.count.constantMax <= 0f) continue;
                        hasAnyBurst = true;
                        float burstLast = burst.cycleCount == 0
                            ? main.duration
                            : Mathf.Min(main.duration, burst.time + Mathf.Max(0, burst.cycleCount - 1) * burst.repeatInterval);
                        if (burstLast > emitSpan) emitSpan = burstLast;
                    }
                    if (!hasAnyBurst) continue;
                }

                float end = main.startDelay.constantMax + emitSpan + main.startLifetime.constantMax;
                if (end > maxSeconds) maxSeconds = end;
            }

            foreach (var anim in prefab.GetComponentsInChildren<Animation>(true))
            {
                if (anim.clip && !anim.clip.isLooping && anim.clip.length > maxSeconds)
                    maxSeconds = anim.clip.length;
            }

            foreach (var animator in prefab.GetComponentsInChildren<Animator>(true))
            {
                var controller = animator ? animator.runtimeAnimatorController : null;
                if (!controller) continue;
                var clips = controller.animationClips;
                if (clips == null) continue;
                for (int i = 0; i < clips.Length; i++)
                {
                    var clip = clips[i];
                    if (clip && !clip.isLooping && clip.length > maxSeconds)
                        maxSeconds = clip.length;
                }
            }

            foreach (var trail in prefab.GetComponentsInChildren<TrailRenderer>(true))
            {
                if (trail.time > maxSeconds)
                    maxSeconds = trail.time;
            }

            return maxSeconds;
        }

        public static float ResolveRuntimeDuration(GameObject prefab, float configuredDuration)
        {
            if (configuredDuration > 0f) return configuredDuration;
            float estimated = EstimateDuration(prefab, out _);
            return estimated > 0f ? estimated : 0.1f;
        }

        public static void Advance(GameObject instance, double elapsedSeconds, bool movingWorldTrail = false)
        {
            if (!instance || elapsedSeconds <= MinCatchUpSeconds) return;
            float catchUp = Mathf.Min((float)elapsedSeconds, MaxCatchUpSeconds);

            if (movingWorldTrail)
            {
                foreach (var trail in instance.GetComponentsInChildren<TrailRenderer>(true))
                    trail.Clear();
            }

            var systems = instance.GetComponentsInChildren<ParticleSystem>(true);
            HashSet<ParticleSystem> subEmitters = null;
            for (int i = 0; i < systems.Length; i++)
            {
                var ps = systems[i];
                if (!ps) continue;
                var sub = ps.subEmitters;
                if (!sub.enabled) continue;
                for (int k = 0; k < sub.subEmittersCount; k++)
                {
                    var subPs = sub.GetSubEmitterSystem(k);
                    if (subPs) (subEmitters ??= new HashSet<ParticleSystem>()).Add(subPs);
                }
            }

            for (int i = 0; i < systems.Length; i++)
            {
                var ps = systems[i];
                if (!ps || HasAncestorParticleSystem(ps.transform, instance.transform)) continue;
                if (subEmitters != null && subEmitters.Contains(ps)) continue;
                if (!ps.main.playOnAwake) continue;

                if (movingWorldTrail && ContainsWorldSpaceSimulation(ps))
                {
                    ps.Clear(withChildren: true);
                    ps.Play(withChildren: true);
                    continue;
                }
                ps.Stop(withChildren: true, ParticleSystemStopBehavior.StopEmittingAndClear);
                ps.Simulate(catchUp, withChildren: true, restart: true, fixedTimeStep: false);
                foreach (var child in ps.GetComponentsInChildren<ParticleSystem>(true))
                {
                    if (!child) continue;
                    bool isRegisteredSub = subEmitters != null && subEmitters.Contains(child);
                    var childMain = child.main;
                    if (!childMain.playOnAwake && !isRegisteredSub)
                    {
                        child.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
                        continue;
                    }
                    if (!isRegisteredSub && !childMain.loop &&
                        catchUp >= childMain.startDelay.constantMax + childMain.duration &&
                        child.particleCount == 0)
                    {
                        child.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
                        continue;
                    }
                    if (child.isPaused)
                        child.Play(withChildren: false);
                }
            }

            foreach (var anim in instance.GetComponentsInChildren<Animation>(true))
            {
                if (!anim || !anim.playAutomatically || !anim.clip) continue;
                var state = anim[anim.clip.name];
                if (state == null) continue;
                if (!anim.isPlaying) anim.Play(anim.clip.name);
                state.time = anim.clip.isLooping && state.length > 0f
                    ? Mathf.Repeat(catchUp, state.length)
                    : Mathf.Min(catchUp, state.length);
                anim.Sample();
            }

            foreach (var animator in instance.GetComponentsInChildren<Animator>(true))
            {
                if (animator && animator.isActiveAndEnabled && animator.runtimeAnimatorController)
                    animator.Update(catchUp);
            }
        }

        internal static bool HasAncestorParticleSystem(Transform current, Transform stopAt)
        {
            for (var p = current.parent; p && p != stopAt.parent; p = p.parent)
            {
                if (p.TryGetComponent<ParticleSystem>(out _)) return true;
                if (p == stopAt) break;
            }
            return false;
        }

        private static bool ContainsWorldSpaceSimulation(ParticleSystem root)
        {
            foreach (var ps in root.GetComponentsInChildren<ParticleSystem>(true))
                if (ps.main.simulationSpace == ParticleSystemSimulationSpace.World)
                    return true;
            return false;
        }
    }

    internal static class SkillEffectScale
    {
        internal static bool IsIdentity(Vector3 s) =>
            Mathf.Abs(s.x - 1f) <= 1e-4f && Mathf.Abs(s.y - 1f) <= 1e-4f && Mathf.Abs(s.z - 1f) <= 1e-4f;

        internal static bool IsUniform(Vector3 s) =>
            Mathf.Abs(s.x - s.y) <= 1e-4f && Mathf.Abs(s.y - s.z) <= 1e-4f;

        private static float SafeInv(float v) => Mathf.Abs(v) > 1e-5f ? 1f / v : 1f;

        internal static ParticleSystem.MinMaxCurve MultiplyCurve(ParticleSystem.MinMaxCurve curve, float factor)
        {
            switch (curve.mode)
            {
                case ParticleSystemCurveMode.Constant:
                    curve.constant *= factor;
                    break;
                case ParticleSystemCurveMode.TwoConstants:
                    curve.constantMin *= factor;
                    curve.constantMax *= factor;
                    break;
                case ParticleSystemCurveMode.Curve:
                case ParticleSystemCurveMode.TwoCurves:
                    curve.curveMultiplier *= factor;
                    break;
            }
            return curve;
        }

        private static void ScaleParticleStartSize(ParticleSystem ps, Vector3 factor)
        {
            if (IsIdentity(factor)) return;
            var main = ps.main;
            if (main.startSize3D)
            {
                main.startSizeX = MultiplyCurve(main.startSizeX, Mathf.Abs(factor.x));
                main.startSizeY = MultiplyCurve(main.startSizeY, Mathf.Abs(factor.y));
                main.startSizeZ = MultiplyCurve(main.startSizeZ, Mathf.Abs(factor.z));
            }
            else if (IsUniform(factor))
            {
                main.startSize = MultiplyCurve(main.startSize, Mathf.Abs(factor.x));
            }
            else if (ps.TryGetComponent<ParticleSystemRenderer>(out var psr) && psr.renderMode == ParticleSystemRenderMode.Mesh)
            {
                var baseCurve = main.startSize;
                main.startSize3D = true;
                main.startSizeX = MultiplyCurve(baseCurve, Mathf.Abs(factor.x));
                main.startSizeY = MultiplyCurve(baseCurve, Mathf.Abs(factor.y));
                main.startSizeZ = MultiplyCurve(baseCurve, Mathf.Abs(factor.z));
            }
            else
            {
                float avg = (Mathf.Abs(factor.x) + Mathf.Abs(factor.y)) * 0.5f;
                main.startSize = MultiplyCurve(main.startSize, avg);
            }
        }

        private static Vector3 ComputeAuthoredAncestorScale(Transform target, Transform root, Vector3 authoredRootLocalScale)
        {
            if (target == root) return Vector3.one;
            Vector3 acc = Vector3.one;
            for (var p = target.parent; p != null; p = p.parent)
            {
                Vector3 s = p == root ? authoredRootLocalScale : p.localScale;
                acc = Vector3.Scale(acc, s);
                if (p == root) break;
            }
            return acc;
        }

        internal static void Apply(GameObject instance, Vector3 scale, bool scaleAppliedOnRootInstance, Vector3? unscaledRootLocalScale = null)
        {
            if (!instance || IsIdentity(scale)) return;

            Vector3 authoredRoot = unscaledRootLocalScale ?? instance.transform.localScale;
            float transverseScale = Mathf.Max(0.01f, (Mathf.Abs(scale.x) + Mathf.Abs(scale.y)) * 0.5f);

            foreach (var tr in instance.GetComponentsInChildren<TrailRenderer>(true))
            {
                if (!tr) continue;
                tr.widthMultiplier *= transverseScale;
                if (transverseScale < 1f)
                    tr.minVertexDistance *= transverseScale;
            }

            foreach (var lr in instance.GetComponentsInChildren<LineRenderer>(true))
            {
                if (!lr) continue;
                lr.widthMultiplier *= transverseScale;
            }

            var systems = instance.GetComponentsInChildren<ParticleSystem>(true);
            bool needRestart = false;
            for (int i = 0; i < systems.Length; i++)
            {
                var ps = systems[i];
                if (!ps) continue;

                Vector3 authoredAncestorScale = ComputeAuthoredAncestorScale(ps.transform, instance.transform, authoredRoot);
                var main = ps.main;
                var mode = main.scalingMode;
                if (mode == ParticleSystemScalingMode.Hierarchy)
                {
                    if (main.simulationSpace == ParticleSystemSimulationSpace.World && (ps.particleCount > 0 || ps.isPlaying))
                        needRestart = true;
                }
                else if (mode == ParticleSystemScalingMode.Local)
                {
                    if (!(scaleAppliedOnRootInstance && ps.transform == instance.transform))
                    {
                        main.scalingMode = ParticleSystemScalingMode.Hierarchy;
                        needRestart = true;
                        if (!IsIdentity(authoredAncestorScale))
                        {
                            Vector3 inv = new Vector3(
                                SafeInv(authoredAncestorScale.x),
                                SafeInv(authoredAncestorScale.y),
                                SafeInv(authoredAncestorScale.z));
                            ScaleParticleStartSize(ps, inv);
                            var shape = ps.shape;
                            if (shape.enabled)
                                shape.scale = Vector3.Scale(shape.scale, inv);
                        }
                    }
                    else if (ps.particleCount > 0 || ps.isPlaying)
                    {
                        needRestart = true;
                    }
                }
                else if (mode == ParticleSystemScalingMode.Shape)
                {
                    ScaleParticleStartSize(ps, scale);
                    needRestart = true;
                }

                var trMod = ps.trails;
                if (trMod.enabled && !trMod.sizeAffectsWidth)
                {
                    trMod.widthOverTrail = MultiplyCurve(trMod.widthOverTrail, transverseScale);
                    needRestart = true;
                }
            }

            if (needRestart && instance.activeInHierarchy && systems.Length > 0)
            {
                HashSet<ParticleSystem> subEmitters = null;
                for (int i = 0; i < systems.Length; i++)
                {
                    var ps = systems[i];
                    if (!ps) continue;
                    var sub = ps.subEmitters;
                    if (!sub.enabled) continue;
                    for (int k = 0; k < sub.subEmittersCount; k++)
                    {
                        var subPs = sub.GetSubEmitterSystem(k);
                        if (subPs) (subEmitters ??= new HashSet<ParticleSystem>()).Add(subPs);
                    }
                }

                for (int i = 0; i < systems.Length; i++)
                {
                    var ps = systems[i];
                    if (!ps || SkillEffectCatchUp.HasAncestorParticleSystem(ps.transform, instance.transform)) continue;
                    ps.Stop(withChildren: true, ParticleSystemStopBehavior.StopEmittingAndClear);
                }

                for (int i = 0; i < systems.Length; i++)
                {
                    var ps = systems[i];
                    if (!ps || !ps.gameObject.activeInHierarchy) continue;
                    if (subEmitters != null && subEmitters.Contains(ps)) continue;
                    if (ps.main.playOnAwake)
                        ps.Play(withChildren: false);
                }
            }
        }
    }

    [DisallowMultipleComponent]
    public sealed class SkillOwnedPrefabSlot : MonoBehaviour, ICustomLoaderEvent
    {
        private enum SlotState { Idle, Loading, Delivering, Active, Disposing }

        private BaseResLoaderAsyncMono ownerLoader;
        private string slotKey;
        private string address;
        private double startedAt;
        private bool timed;
        private float configuredDuration;
        private bool applyCatchUp;
        private bool movingWorldTrail;
        private bool resetRootPose;
        private bool activateOnSpawn = true;
        private float loadingTimeoutSeconds = 30f;
        private Vector3 instanceScale = Vector3.one;
        private Func<bool> canSpawn;
        private Action<GameObject> onSpawned;
        private System.Action onFailed;
        private SlotState state;
        private bool hasLoadedRef;
        private GameObject instance;
        private double expireAt;
        private float loadingElapsed;
        private bool hasActorFollow;
        private SkillEntityHandle followActor;
        private string followBoneName;
        private Vector3 followLocalOffset;
        private string attachedBoneName;
        private Vector3 attachedLocalOffset;
        private Quaternion attachedLocalRotation = Quaternion.identity;
        private HumanBodyBones? attachedHumanBone;

        public MonoBehaviour CustomLoaderBehaviour => this;
        internal GameObject Instance => instance;
        internal bool IsLoading => state == SlotState.Loading || state == SlotState.Delivering;
        internal bool IsDisposed => state == SlotState.Disposing;
        internal string AttachedBoneName => attachedBoneName;
        internal Vector3 AttachedLocalOffset => attachedLocalOffset;
        internal Quaternion AttachedLocalRotation => attachedLocalRotation;
        internal HumanBodyBones? AttachedHumanBone => attachedHumanBone;

        public static int TotalSpawnedCount { get; private set; }
        public static int TotalSkippedCount { get; private set; }

        public static void ResetDiagnostics()
        {
            TotalSpawnedCount = 0;
            TotalSkippedCount = 0;
        }

        internal void BindBoneParent(string boneName, Vector3 localOffset = default, Quaternion? localRotation = null)
        {
            attachedBoneName = boneName;
            attachedLocalOffset = localOffset;
            attachedLocalRotation = localRotation ?? Quaternion.identity;
        }

        internal void BindHumanoidBoneParent(HumanBodyBones bone)
        {
            attachedHumanBone = bone;
        }

        internal void BindActorFollow(SkillEntityHandle actorHandle, string boneName, Vector3 localOffset = default)
        {
            hasActorFollow = true;
            followActor = actorHandle;
            followBoneName = boneName ?? "";
            followLocalOffset = localOffset;
            enabled = true;
        }

        internal static SkillOwnedPrefabSlot Create(
            BaseResLoaderAsyncMono loader,
            Transform parent,
            string label,
            string address,
            double startedAt,
            bool timed,
            float configuredDuration = 0f,
            bool applyCatchUp = true,
            bool movingWorldTrail = false,
            Vector3? scale = null,
            Action<GameObject> onSpawned = null,
            bool activateOnSpawn = true,
            float loadingTimeoutSeconds = 30f,
            bool trackTemporary = true,
            System.Action onFailed = null,
            Action<SkillOwnedPrefabSlot> beforeBegin = null,
            bool resetRootPose = false)
        {
            if (GameSkillPaths.PresentationDisabled || !loader || string.IsNullOrEmpty(address)) return null;
            SkillPreviewResources.EnsureInitialized();

            var go = new GameObject(label);
            if (parent)
                go.transform.SetParent(parent, false);
            else if (loader.gameObject.scene.IsValid())
                SceneManager.MoveGameObjectToScene(go, loader.gameObject.scene);

            if (trackTemporary)
                SkillPlayback.TrackTemporaryObject(go);
            var slot = go.AddComponent<SkillOwnedPrefabSlot>();
            beforeBegin?.Invoke(slot);
            slot.Begin(loader, address, startedAt, timed, configuredDuration, applyCatchUp, movingWorldTrail,
                scale ?? Vector3.one, onSpawned, onFailed, activateOnSpawn, loadingTimeoutSeconds, resetRootPose);
            return slot && !slot.IsDisposed ? slot : null;
        }

        internal static SkillOwnedPrefabSlot CreateStandalone(
            UnityEngine.SceneManagement.Scene scene,
            string label,
            string address,
            double startedAt,
            Action<GameObject> onSpawned = null,
            bool activateOnSpawn = true,
            float loadingTimeoutSeconds = 30f,
            System.Action onFailed = null,
            Vector3? scale = null,
            Func<bool> canSpawn = null)
        {
            if (GameSkillPaths.PresentationDisabled || string.IsNullOrEmpty(address)) return null;
            SkillPreviewResources.EnsureInitialized();
            if (!scene.IsValid() || !scene.isLoaded) scene = SceneManager.GetActiveScene();

            var host = new GameObject(label, typeof(BaseResLoaderAsyncMono));
            if (scene.IsValid() && host.scene != scene)
                SceneManager.MoveGameObjectToScene(host, scene);
            SkillPlayback.TrackTemporaryObject(host);
            var hostLoader = host.GetComponent<BaseResLoaderAsyncMono>();
            var slot = host.AddComponent<SkillOwnedPrefabSlot>();
            slot.canSpawn = canSpawn;
            slot.Begin(hostLoader, address, startedAt, isTimed: false, duration: 0f, catchUp: true, worldTrail: false,
                scale: scale ?? Vector3.one, callback: onSpawned, failCallback: onFailed, activateInstance: activateOnSpawn, timeoutSeconds: loadingTimeoutSeconds, clearRootPose: false);
            return slot && !slot.IsDisposed ? slot : null;
        }

        private void Begin(
            BaseResLoaderAsyncMono loader,
            string prefabAddress,
            double triggerTime,
            bool isTimed,
            float duration,
            bool catchUp,
            bool worldTrail,
            Vector3 scale,
            Action<GameObject> callback,
            System.Action failCallback,
            bool activateInstance,
            float timeoutSeconds,
            bool clearRootPose)
        {
            ownerLoader = loader;
            if (loader.TryGetComponent<EntityComponent>(out var owner))
                lagOwnerId = hasActorFollow ? followActor.Id : owner.RegisteredRuntimeId;
            slotKey = "slot_" + GetInstanceID().ToString();
            address = prefabAddress;
            startedAt = triggerTime;
            timed = isTimed;
            configuredDuration = duration;
            applyCatchUp = catchUp;
            movingWorldTrail = worldTrail;
            resetRootPose = clearRootPose;
            instanceScale = scale;
            transform.localScale = SkillEffectScale.IsIdentity(scale) ? Vector3.one : scale;
            onSpawned = callback;
            onFailed = failCallback;
            activateOnSpawn = activateInstance;
            loadingTimeoutSeconds = timeoutSeconds;
            loadingElapsed = 0f;

            if (GameSkillPaths.UseAsyncPresentation)
            {
                state = SlotState.Loading;
                enabled = true;
                if (!ownerLoader.LoadPrefabAsync(address, this, slotKey))
                {
                    Debug.LogWarning("技能表现 Prefab 异步加载失败：" + address, ownerLoader);
                    NotifyFailedOnce();
                    DisposeImmediate();
                }
                return;
            }

            var prefab = ownerLoader.LoadPrefab(this, address, slotKey);
            if (!prefab)
            {
                Debug.LogWarning("技能表现 Prefab 同步加载失败：" + address, ownerLoader);
                NotifyFailedOnce();
                DisposeImmediate();
                return;
            }
            hasLoadedRef = true;
            state = SlotState.Delivering;
            Deliver(prefab, isAsyncCallback: false);
        }

        private void NotifyFailedOnce()
        {
            var cb = onFailed;
            onFailed = null;
            onSpawned = null;
            cb?.Invoke();
        }

        public bool OnLoaded(UnityEngine.Object targetRes, BaseResLoaderAsyncType asyncType, string resName, string tag)
        {
            if (state != SlotState.Loading || asyncType != BaseResLoaderAsyncType.PrefabAsset || !(targetRes is GameObject prefab) || !ownerLoader)
                return false;

            state = SlotState.Delivering;
            return Deliver(prefab, isAsyncCallback: true);
        }

        private ulong lagOwnerId;
        private List<(ParticleSystem system, float speed)> originalParticleSpeeds;

        // Includes world-parented slots following an actor by RuntimeId. A particle belongs to its nearest slot.
        internal void ApplyHitLag(float scale)
        {
            if (!instance || state != SlotState.Active || (scale >= 1f && originalParticleSpeeds == null)) return;
            if (originalParticleSpeeds == null)
            {
                originalParticleSpeeds = new List<(ParticleSystem, float)>();
                foreach (var particle in instance.GetComponentsInChildren<ParticleSystem>(true))
                    if (particle.GetComponentInParent<SkillOwnedPrefabSlot>() == this)
                        originalParticleSpeeds.Add((particle, particle.main.simulationSpeed));
            }
            foreach (var (particle, baseline) in originalParticleSpeeds)
            {
                if (!particle || !particle.transform.IsChildOf(instance.transform)) continue;
                var main = particle.main;
                main.simulationSpeed = baseline * scale;
            }
            if (timed && scale < 1f) expireAt += (1f - scale) * Time.deltaTime;
            if (scale >= 1f) originalParticleSpeeds = null;
        }

        internal static void RestoreLag(ulong id)
        {
            foreach (var slot in FindObjectsOfType<SkillOwnedPrefabSlot>(true))
                if (slot.lagOwnerId == id && slot.originalParticleSpeeds != null) slot.ApplyHitLag(1f);
        }

        private bool SyncActorFollow()
        {
            if (!hasActorFollow) return true;
            var actor = followActor.Actor;
            if (!actor || !actor.isActiveAndEnabled)
            {
                if (state == SlotState.Active)
                {
                    hasActorFollow = false;
                    return true;
                }
                DisposeSlot();
                return false;
            }
            var anchor = OriginalSkillVisualAction.Anchor(actor, followBoneName);
            transform.position = OriginalSkillVisualAction.CuePoint(actor, anchor, followBoneName) +
                (followLocalOffset != Vector3.zero ? actor.transform.rotation * followLocalOffset : Vector3.zero);
            return true;
        }

        private bool Deliver(GameObject prefab, bool isAsyncCallback)
        {
            if (!SyncActorFollow())
            {
                NotifyFailedOnce();
                return false;
            }

            double elapsed = isAsyncCallback ? Math.Max(0d, CombatClock.Now() - startedAt) : 0d;
            float total = timed ? SkillEffectCatchUp.ResolveRuntimeDuration(prefab, configuredDuration) : 0f;

            if (timed && isAsyncCallback && elapsed >= total)
            {
                TotalSkippedCount++;
                NotifyFailedOnce();
                state = SlotState.Disposing;
                gameObject.SetActive(false);
                Destroy(gameObject);
                return false;
            }

            try
            {
                // Active prefabs can run OnEnable inside Instantiate, before onSpawned.
                if (canSpawn != null && !canSpawn())
                {
                    TotalSkippedCount++;
                    NotifyFailedOnce();
                    DisposeSlot();
                    return false;
                }
                canSpawn = null;
                instance = ResourceMgr.Instance.InstantiateGameObj(prefab);
                if (!instance)
                {
                    NotifyFailedOnce();
                    DisposeSlot();
                    return false;
                }
                Vector3 authoredRootScale = instance.transform.localScale;
                transform.localScale = SkillEffectScale.IsIdentity(instanceScale) ? Vector3.one : instanceScale;
                instance.transform.SetParent(transform, false);
                if (resetRootPose)
                {
                    instance.transform.localPosition = Vector3.zero;
                    instance.transform.localRotation = Quaternion.identity;
                }
                SkillEffectScale.Apply(instance, instanceScale, scaleAppliedOnRootInstance: false, authoredRootScale);
                SkillEffectPlaybackTime.Bind(instance, startedAt);

                if (timed)
                    expireAt = CombatClock.Now() + Math.Max(0.001d, total - elapsed);

                if (activateOnSpawn && !instance.activeSelf)
                    instance.SetActive(true);

                var callback = onSpawned;
                onSpawned = null;
                onFailed = null;
                callback?.Invoke(instance);

                if (state == SlotState.Disposing || !this || !ownerLoader || !instance)
                {
                    DisposeSlot();
                    return false;
                }

                foreach (var tr in instance.GetComponentsInChildren<TrailRenderer>(true))
                    tr.Clear();

                if (isAsyncCallback && applyCatchUp && instance.activeInHierarchy)
                    SkillEffectCatchUp.Advance(instance, elapsed, movingWorldTrail);
            }
            catch (Exception ex)
            {
                Debug.LogException(ex, this);
                NotifyFailedOnce();
                DisposeSlot();
                return false;
            }

            if (isAsyncCallback)
                hasLoadedRef = true;

            TotalSpawnedCount++;
            state = SlotState.Active;
            enabled = true;
            return true;
        }

        private void Update()
        {
            if (state == SlotState.Loading)
            {
                if (!SyncActorFollow())
                {
                    NotifyFailedOnce();
                    return;
                }
                if (!ownerLoader || !ownerLoader.HasLoadingAsync(this, BaseResLoaderAsyncType.PrefabAsset, slotKey))
                {
                    Debug.LogWarning($"技能表现 Prefab 异步加载中途失败，已取消：{address}", ownerLoader);
                    NotifyFailedOnce();
                    DisposeSlot();
                    return;
                }
                if (loadingTimeoutSeconds > 0f)
                {
                    loadingElapsed += Time.unscaledDeltaTime;
                    if (loadingElapsed > loadingTimeoutSeconds)
                    {
                        Debug.LogWarning($"技能表现 Prefab 异步加载超时（>{loadingTimeoutSeconds:0.#}s），已取消：{address}", ownerLoader);
                        NotifyFailedOnce();
                        DisposeSlot();
                    }
                }
                return;
            }

            if (state != SlotState.Active)
            {
                enabled = false;
                return;
            }

            if (!instance)
            {
                DisposeSlot();
                return;
            }

            if (!SyncActorFollow()) return;

            if (lagOwnerId != 0 && UnitHitLagDriver.HasLagHistory && ownerLoader)
                ApplyHitLag(UnitHitLagDriver.GetTimeScale(lagOwnerId));
            if (timed && CombatClock.Now() >= expireAt)
                DisposeSlot();
        }

        public void StopParticlesAndDispose(float fadeSeconds)
        {
            if (state == SlotState.Disposing) return;
            if (state == SlotState.Loading || !instance || fadeSeconds <= 0f)
            {
                DisposeSlot();
                return;
            }

            foreach (var ps in instance.GetComponentsInChildren<ParticleSystem>(true))
                ps.Stop(false, ParticleSystemStopBehavior.StopEmitting);

            timed = true;
            expireAt = CombatClock.Now() + fadeSeconds;
            enabled = true;
        }

        public void DisposeSlot()
        {
            if (state == SlotState.Disposing) return;
            ReleaseResources();
            state = SlotState.Disposing;
            if (gameObject)
            {
                gameObject.SetActive(false);
                Destroy(gameObject);
            }
        }

        private void DisposeImmediate()
        {
            ReleaseResources();
            state = SlotState.Disposing;
            if (gameObject)
            {
                gameObject.SetActive(false);
                Destroy(gameObject);
            }
        }

        private void ReleaseResources()
        {
            originalParticleSpeeds = null;
            lagOwnerId = 0;
            canSpawn = null;
            onSpawned = null;
            onFailed = null;
            if (state == SlotState.Loading && ownerLoader)
                ownerLoader.OnDestroyObj(this);

            if (instance)
            {
                instance.SetActive(false);
                Destroy(instance);
                instance = null;
            }

            if (hasLoadedRef && ownerLoader)
            {
                ownerLoader.ClearPrefab(this, slotKey);
                hasLoadedRef = false;
            }
        }

        private void OnDestroy()
        {
            ReleaseResources();
            state = SlotState.Disposing;
        }
    }

    [DisallowMultipleComponent]
    [RequireComponent(typeof(BaseResLoaderAsyncMono))]
    public sealed class SkillWorldEffectPlayback : MonoBehaviour, ICustomLoaderEvent
    {
        private enum NodeState { Idle, Loading, Playing }

        private sealed class ScenePool : MonoBehaviour
        {
            private const int MaxIdleNodes = 16;
            private static readonly Dictionary<Scene, ScenePool> pools = new Dictionary<Scene, ScenePool>();
            private readonly Stack<SkillWorldEffectPlayback> idle = new Stack<SkillWorldEffectPlayback>();
            private Scene poolScene;

            internal int IdleCount => idle.Count;
            internal Scene PoolScene => poolScene;

            internal static ScenePool For(Scene scene)
            {
                if (!scene.IsValid() || !scene.isLoaded) return null;
                SkillPreviewResources.EnsureInitialized();
                // 试放重置先停用旧池，帧末才销毁。同帧起手的特效必须使用仍在运行的池。
                if (pools.TryGetValue(scene, out var existing) && existing && existing.isActiveAndEnabled)
                    return existing;

                var root = new GameObject("技能特效池");
                SceneManager.MoveGameObjectToScene(root, scene);
                var pool = root.AddComponent<ScenePool>();
                pool.poolScene = scene;
                pools[scene] = pool;
                SkillPlayback.TrackTemporaryObject(root);
                return pool;
            }

            internal static ScenePool TryGet(Scene scene) =>
                pools.TryGetValue(scene, out var existing) && existing && existing.gameObject ? existing : null;

            internal SkillWorldEffectPlayback Rent()
            {
                while (idle.Count > 0)
                {
                    var cached = idle.Pop();
                    if (cached && cached.gameObject) return cached;
                }

                var go = new GameObject("技能世界特效节点", typeof(BaseResLoaderAsyncMono), typeof(SkillWorldEffectPlayback));
                go.transform.SetParent(transform, false);
                return go.GetComponent<SkillWorldEffectPlayback>();
            }

            internal void Return(SkillWorldEffectPlayback node)
            {
                if (!node || !node.gameObject) return;
                if (!this || !gameObject || idle.Count >= MaxIdleNodes)
                {
                    Destroy(node.gameObject);
                    return;
                }
                node.transform.SetParent(transform, false);
                idle.Push(node);
            }

            private void OnDestroy()
            {
                if (pools.TryGetValue(poolScene, out var registered) && registered == this)
                    pools.Remove(poolScene);
                idle.Clear();
            }
        }

        public static int TotalPlayedCount { get; private set; }
        public static int TotalSkippedCount { get; private set; }

        public static void ResetDiagnostics()
        {
            TotalPlayedCount = 0;
            TotalSkippedCount = 0;
        }

        internal static int ActiveNodeCount(Scene scene)
        {
            var ownerPool = ScenePool.TryGet(scene);
            return ownerPool ? ownerPool.transform.childCount - ownerPool.IdleCount : 0;
        }

        internal static int IdleNodeCount(Scene scene)
        {
            var ownerPool = ScenePool.TryGet(scene);
            return ownerPool ? ownerPool.IdleCount : 0;
        }

        private BaseResLoaderAsyncMono loader;
        private ScenePool pool;
        private NodeState state;
        private string address;
        private double startedAt;
        private float configuredDuration;
        private Vector3 spawnPosition;
        private Quaternion spawnRotation = Quaternion.identity;
        private Vector3 effectScale = Vector3.one;
        private GameObject instance;
        private bool hasLoadedRef;
        private double expireAt;
        private float loadingElapsed;

        public MonoBehaviour CustomLoaderBehaviour => this;

        private void Awake()
        {
            loader = GetComponent<BaseResLoaderAsyncMono>();
            enabled = false;
        }

        internal static SkillWorldEffectPlayback Spawn(
            Scene scene,
            string address,
            Vector3 position,
            Quaternion rotation,
            Vector3 scale,
            float configuredDuration,
            double startedAt)
        {
            if (GameSkillPaths.PresentationDisabled || string.IsNullOrEmpty(address)) return null;
            if (!scene.IsValid() || !scene.isLoaded) scene = SceneManager.GetActiveScene();
            var ownerPool = ScenePool.For(scene);
            if (!ownerPool) return null;
            var node = ownerPool.Rent();
            node.Begin(ownerPool, address, position, rotation, scale, configuredDuration, startedAt);
            return node;
        }

        private void Begin(
            ScenePool ownerPool,
            string prefabAddress,
            Vector3 position,
            Quaternion rotation,
            Vector3 scale,
            float duration,
            double triggerTime)
        {
            pool = ownerPool;
            address = prefabAddress;
            startedAt = triggerTime;
            configuredDuration = duration;
            spawnPosition = position;
            spawnRotation = rotation;
            effectScale = scale;
            loadingElapsed = 0f;
            transform.SetPositionAndRotation(position, rotation);
            transform.localScale = SkillEffectScale.IsIdentity(scale) ? Vector3.one : scale;

            if (GameSkillPaths.UseAsyncPresentation)
            {
                state = NodeState.Loading;
                enabled = true;
                if (!loader.LoadPrefabAsync(address, this, address))
                {
                    Debug.LogWarning("技能世界特效异步加载失败：" + address, this);
                    Recycle(clearLoaded: false);
                }
                return;
            }

            var prefab = loader.LoadPrefab(this, address, address);
            if (!prefab)
            {
                Debug.LogWarning("技能世界特效同步加载失败：" + address, this);
                Recycle(clearLoaded: false);
                return;
            }
            hasLoadedRef = true;
            Deliver(prefab, isAsyncCallback: false);
        }

        public bool OnLoaded(UnityEngine.Object targetRes, BaseResLoaderAsyncType asyncType, string resName, string tag)
        {
            if (state != NodeState.Loading || asyncType != BaseResLoaderAsyncType.PrefabAsset || !(targetRes is GameObject prefab))
                return false;

            return Deliver(prefab, isAsyncCallback: true);
        }

        private bool Deliver(GameObject prefab, bool isAsyncCallback)
        {
            double elapsed = isAsyncCallback ? Math.Max(0d, CombatClock.Now() - startedAt) : 0d;
            float total = SkillEffectCatchUp.ResolveRuntimeDuration(prefab, configuredDuration);
            if (isAsyncCallback && elapsed >= total)
            {
                TotalSkippedCount++;
                Recycle(clearLoaded: false);
                return false;
            }

            try
            {
                if (!SkillEffectScale.IsIdentity(effectScale))
                {
                    instance = ResourceMgr.Instance.InstantiateGameObj(prefab);
                    if (!instance)
                    {
                        Recycle(clearLoaded: !isAsyncCallback);
                        return false;
                    }
                    Vector3 authoredRootScale = instance.transform.localScale;
                    transform.SetPositionAndRotation(spawnPosition, spawnRotation);
                    transform.localScale = effectScale;
                    instance.transform.SetParent(transform, false);
                    instance.transform.localPosition = Vector3.zero;
                    instance.transform.localRotation = Quaternion.identity;
                    SkillEffectScale.Apply(instance, effectScale, scaleAppliedOnRootInstance: false, authoredRootScale);
                }
                else
                {
                    instance = ResourceMgr.Instance.InstantiateGameObj(prefab, spawnPosition, spawnRotation);
                    if (!instance)
                    {
                        Recycle(clearLoaded: !isAsyncCallback);
                        return false;
                    }
                    if (pool && pool.PoolScene.IsValid() && instance.scene != pool.PoolScene)
                        SceneManager.MoveGameObjectToScene(instance, pool.PoolScene);
                }
                foreach (var tr in instance.GetComponentsInChildren<TrailRenderer>(true))
                    tr.Clear();
                SkillEffectPlaybackTime.Bind(instance, startedAt);
                SkillPlayback.TrackTemporaryObject(instance);
                instance.SetActive(true);

                if (!this || !instance)
                {
                    Recycle(clearLoaded: !isAsyncCallback);
                    return false;
                }

                if (isAsyncCallback && instance.activeInHierarchy)
                    SkillEffectCatchUp.Advance(instance, elapsed, movingWorldTrail: false);
            }
            catch (Exception ex)
            {
                Debug.LogException(ex, this);
                Recycle(clearLoaded: !isAsyncCallback);
                return false;
            }

            if (isAsyncCallback)
                hasLoadedRef = true;

            expireAt = CombatClock.Now() + Math.Max(0.001d, total - elapsed);
            state = NodeState.Playing;
            enabled = true;
            TotalPlayedCount++;
            return true;
        }

        private void Update()
        {
            if (state == NodeState.Loading)
            {
                if (!loader || !loader.HasLoadingAsync(this, BaseResLoaderAsyncType.PrefabAsset, address))
                {
                    Debug.LogWarning("技能世界特效异步加载中途失败，已取消：" + address, this);
                    Recycle(clearLoaded: false);
                    return;
                }
                loadingElapsed += Time.unscaledDeltaTime;
                if (loadingElapsed > 30f)
                {
                    Debug.LogWarning("技能世界特效异步加载超时（>30s），已取消：" + address, this);
                    loader.OnDestroyObj(this);
                    Recycle(clearLoaded: false);
                }
                return;
            }

            if (state != NodeState.Playing)
            {
                enabled = false;
                return;
            }

            if (!instance || CombatClock.Now() >= expireAt)
                Recycle(clearLoaded: true);
        }

        private void Recycle(bool clearLoaded)
        {
            string loadedAddress = address;
            state = NodeState.Idle;
            enabled = false;
            address = null;
            transform.localScale = Vector3.one;

            if (instance)
            {
                Destroy(instance);
                instance = null;
            }

            if (clearLoaded && hasLoadedRef && loader && !string.IsNullOrEmpty(loadedAddress))
                loader.ClearPrefab(this, loadedAddress);
            hasLoadedRef = false;

            var ownerPool = pool;
            pool = null;
            if (ownerPool) ownerPool.Return(this);
            else if (gameObject) Destroy(gameObject);
        }

        private void OnDestroy()
        {
            if (state == NodeState.Loading && loader)
                loader.OnDestroyObj(this);
            if (instance)
            {
                Destroy(instance);
                instance = null;
            }
            state = NodeState.Idle;
            hasLoadedRef = false;
        }
    }
}
