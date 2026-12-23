using System;
using System.Collections.Generic;
using UnityEngine;

namespace SoftKitty
{
    [DisallowMultipleComponent]
    internal sealed class AreaWarningDriver : MonoBehaviour
    {
        private static readonly int ExpandPropertyId = Shader.PropertyToID("_Expand");

        private SkillOwnedPrefabSlot slot;
        private double startedAt;
        private float duration;
        private bool hasFillProperty;
        private int fillPropertyId;
        private Renderer[] fillRenderers;
        private MaterialPropertyBlock propertyBlock;

        private bool cancelOnInterrupt;
        private ulong watchCasterId;
        private uint watchCastVersion;
        private ulong watchOriginId;
        private GraphRuntimeState interruptWatch;

        internal float LastAppliedFill { get; private set; }

        internal void Initialize(
            SkillOwnedPrefabSlot ownerSlot,
            GameObject spawned,
            double triggerStartedAt,
            float displaySeconds,
            AreaWarningAction.ShapeMode shape,
            float coneAngle,
            string fillPropertyName,
            bool destroyOnInterrupt,
            ulong casterId,
            uint casterInterruptionVersion,
            ulong originActorId,
            GraphRuntimeState castInterruptWatch)
        {
            slot = ownerSlot;
            startedAt = triggerStartedAt;
            duration = Mathf.Max(0.01f, displaySeconds);
            cancelOnInterrupt = destroyOnInterrupt;
            watchCasterId = casterId;
            watchCastVersion = casterInterruptionVersion;
            watchOriginId = originActorId;
            interruptWatch = castInterruptWatch;
            propertyBlock = new MaterialPropertyBlock();

            if (spawned)
            {
                if (shape != AreaWarningAction.ShapeMode.KeepPrefabScale)
                    spawned.transform.localScale = Vector3.one;

                if (shape == AreaWarningAction.ShapeMode.Cone)
                    ApplyConeGeometry(spawned, coneAngle, propertyBlock);

                if (!string.IsNullOrWhiteSpace(fillPropertyName))
                {
                    fillPropertyId = Shader.PropertyToID(fillPropertyName.Trim());
                    fillRenderers = CollectFillRenderers(spawned, fillPropertyId);
                    hasFillProperty = fillRenderers.Length > 0;
                }
            }

            if (ShouldAbortForInterrupt())
            {
                slot?.DisposeSlot();
                return;
            }

            ApplyCurrentFill();
        }

        private static void ApplyConeGeometry(GameObject spawned, float coneAngle, MaterialPropertyBlock block)
        {
            float clampedAngle = Mathf.Clamp(coneAngle, 0f, 360f);
            float expand = Mathf.Clamp01(clampedAngle / 360f);

            foreach (var renderer in spawned.GetComponentsInChildren<Renderer>(false))
            {
                var mat = renderer ? renderer.sharedMaterial : null;
                if (!mat || !mat.HasProperty(ExpandPropertyId)) continue;
                renderer.GetPropertyBlock(block);
                block.SetFloat(ExpandPropertyId, expand);
                renderer.SetPropertyBlock(block);
            }

            bool showBorders = clampedAngle > 0.05f && clampedAngle < 359.9f;
            float half = clampedAngle * 0.5f;
            var left = FindDirectOrNested(spawned.transform, "LBorder");
            if (left)
            {
                left.gameObject.SetActive(showBorders);
                if (showBorders) left.localRotation = Quaternion.Euler(90f, -half, 0f);
            }
            var right = FindDirectOrNested(spawned.transform, "RBorder");
            if (right)
            {
                right.gameObject.SetActive(showBorders);
                if (showBorders) right.localRotation = Quaternion.Euler(90f, half, 0f);
            }
        }

        private static Transform FindDirectOrNested(Transform root, string childName)
        {
            var direct = root.Find(childName);
            if (direct) return direct;
            foreach (var child in root.GetComponentsInChildren<Transform>(true))
                if (child != root && child.name == childName) return child;
            return null;
        }

        private static Renderer[] CollectFillRenderers(GameObject spawned, int propId)
        {
            var baseNode = spawned.transform.Find("Base");
            if (baseNode && baseNode.gameObject.activeInHierarchy &&
                baseNode.TryGetComponent<Renderer>(out var baseRenderer) &&
                baseRenderer.enabled && baseRenderer.sharedMaterial && baseRenderer.sharedMaterial.HasProperty(propId))
            {
                return new[] { baseRenderer };
            }

            var list = new List<Renderer>();
            foreach (var renderer in spawned.GetComponentsInChildren<Renderer>(false))
            {
                if (!renderer || !renderer.enabled) continue;
                var mat = renderer.sharedMaterial;
                if (mat && mat.HasProperty(propId))
                    list.Add(renderer);
            }
            return list.ToArray();
        }

        private bool ShouldAbortForInterrupt()
        {
            if (!cancelOnInterrupt) return false;
            if (interruptWatch.CastInterrupted)
                return true;

            if (watchCasterId != 0UL)
            {
                var caster = GameManager.GetEntityByRuntimeId(watchCasterId);
                if (caster == null || caster.CastInterruptionVersion != watchCastVersion)
                    return true;
                var casterActor = SkillPlayback.FindActor(caster);
                if (!SkillProjectile.IsLive(casterActor))
                    return true;
            }

            if (watchOriginId != 0UL && watchOriginId != watchCasterId)
            {
                var origin = GameManager.GetEntityByRuntimeId(watchOriginId);
                if (origin == null) return true;
            }

            return false;
        }

        private void ApplyCurrentFill()
        {
            double elapsed = Math.Max(0d, CombatClock.Now() - startedAt);
            float fill = duration > 0f ? Mathf.Clamp01((float)(elapsed / duration)) : 1f;
            LastAppliedFill = fill;
            if (!hasFillProperty || fillRenderers == null) return;

            for (int i = 0; i < fillRenderers.Length; i++)
            {
                var r = fillRenderers[i];
                if (!r) continue;
                r.GetPropertyBlock(propertyBlock);
                propertyBlock.SetFloat(fillPropertyId, fill);
                r.SetPropertyBlock(propertyBlock);
            }
        }

        private void Update()
        {
            if (!slot || slot.IsDisposed)
            {
                enabled = false;
                return;
            }

            if (ShouldAbortForInterrupt())
            {
                slot.DisposeSlot();
                return;
            }

            ApplyCurrentFill();
        }
    }

    [UnityEngine.Scripting.Preserve]
    public sealed class AreaWarningAction : Action
    {
        public enum FacingMode
        {
            LookAtTarget = 0,
            OriginForward = 1
        }

        public enum ShapeMode
        {
            Cone = 0,
            Circle = 1,
            Rectangle = 2,
            KeepPrefabScale = 3
        }

        public const string DefaultFillProperty = "_Fill";
        public const float DefaultOffsetY = 0.3f;
        public const float DefaultRange = 5f;
        public const float DefaultConeAngle = 120f;
        public const float DefaultRectWidth = 2f;
        public const float DefaultCustomScale = 1f;
        public const float DefaultDuration = 1.5f;

        public AreaWarningAction() { }
        private AreaWarningAction(Action data) : base(data) { }

        [UnityEngine.Scripting.Preserve]
        public AreaWarningAction InitAction(Action data) => new AreaWarningAction(data);

        public static void EnsureDefaults(Action action)
        {
            if (action == null) return;
            bool fresh = action.FloatValues.Count == 0;
            while (action.StringValues.Count < 2) action.StringValues.Add("");
            if (fresh && string.IsNullOrEmpty(action.StringValues[1]))
                action.StringValues[1] = DefaultFillProperty;

            while (action.IntValues.Count < 2) action.IntValues.Add(0);

            if (fresh)
            {
                action.FloatValues.Clear();
                action.FloatValues.Add(0f);               // 0: yawOffset
                action.FloatValues.Add(0f);               // 1: offsetX
                action.FloatValues.Add(DefaultOffsetY);   // 2: offsetY
                action.FloatValues.Add(0f);               // 3: offsetZ
                action.FloatValues.Add(DefaultRange);     // 4: range
                action.FloatValues.Add(DefaultConeAngle); // 5: coneAngle
                action.FloatValues.Add(DefaultRectWidth); // 6: rectWidth
                action.FloatValues.Add(DefaultCustomScale); // 7: customScale
                action.FloatValues.Add(DefaultDuration);  // 8: duration

                if (action.BoolValues.Count == 0) action.BoolValues.Add(true);
                else action.BoolValues[0] = true;
            }
            else
            {
                while (action.FloatValues.Count < 9) action.FloatValues.Add(0f);
                while (action.BoolValues.Count < 1) action.BoolValues.Add(true);
            }
        }

        public static float DurationFor(Action action) =>
            action != null && action.FloatValues.Count > 8 && action.FloatValues[8] > 0f
                ? action.FloatValues[8]
                : DefaultDuration;

        public static SkillPrefabBinding EffectiveBinding(Action action)
        {
            if (action == null) return null;
            if (action.prefabBinding != null && action.prefabBinding.HasValue)
                return action.prefabBinding;
            string legacyPath = action.StringValues.Count > 0 ? action.StringValues[0] : "";
            return string.IsNullOrWhiteSpace(legacyPath)
                ? null
                : new SkillPrefabBinding { path = legacyPath };
        }

        public override void Execute(GraphRuntimeState runtime)
        {
            if (GameSkillPaths.PresentationDisabled || runtime.CastInterrupted) return;

            var binding = EffectiveBinding(this);
            string effectivePath = binding?.path ?? "";
            if (!SkillResourceAddresses.TryGetFileName(effectivePath, out string address))
            {
                if (SGD_Settings.Instance.DebugLevel >= 1)
                    Debug.LogWarning($"AreaWarningAction {Uid} 缺少有效的预警 Prefab 地址：{effectivePath}");
                return;
            }

            double startedAt = CombatClock.Now();
            FacingMode facing = IntValues.Count > 0 && IntValues[0] == 1 ? FacingMode.OriginForward : FacingMode.LookAtTarget;
            ShapeMode shape = IntValues.Count > 1 && IntValues[1] >= 0 && IntValues[1] <= 3
                ? (ShapeMode)IntValues[1]
                : ShapeMode.Cone;

            float yawOffset = FloatValues.Count > 0 ? FloatValues[0] : 0f;
            Vector3 localOffset = new Vector3(
                FloatValues.Count > 1 ? FloatValues[1] : 0f,
                FloatValues.Count > 2 ? FloatValues[2] : DefaultOffsetY,
                FloatValues.Count > 3 ? FloatValues[3] : 0f);
            float range = FloatValues.Count > 4 ? Mathf.Max(0.01f, FloatValues[4]) : DefaultRange;
            float coneAngle = FloatValues.Count > 5 ? FloatValues[5] : DefaultConeAngle;
            float rectWidth = FloatValues.Count > 6 ? Mathf.Max(0.01f, FloatValues[6]) : DefaultRectWidth;
            float customScale = FloatValues.Count > 7 && FloatValues[7] > 0f ? FloatValues[7] : DefaultCustomScale;
            float duration = DurationFor(this);
            string fillProperty = StringValues.Count > 1 ? StringValues[1] : DefaultFillProperty;
            bool cancelOnInterrupt = BoolValues.Count == 0 || BoolValues[0];

            Entity aimEntity = facing == FacingMode.LookAtTarget ? SkillPlayback.ReadEntity(this, 2, runtime) : null;
            EntityComponent aimActor = aimEntity != null ? SkillPlayback.FindActor(aimEntity) : null;
            Vector3? aimWorldPos = aimActor ? aimActor.transform.position : (Vector3?)null;

            Entity dealer = runtime.RootState.GetInvolvedEntity("Dealer");
            ulong casterId = dealer?.RuntimeId ?? 0UL;
            uint casterVersion = dealer?.CastInterruptionVersion ?? 0U;
            var interruptWatch = default(GraphRuntimeState);
            interruptWatch.InheritCastOwner(runtime);

            Vector3 worldScale = ComputeWorldScale(shape, range, rectWidth, customScale);

            if (sampledPointUsage == SampledPointUsageMode.AtSampledPoint && runtime.sampledPoint.hasValue)
            {
                EntityComponent casterActor = SkillPlayback.FindActor(dealer);
                BaseResLoaderAsyncMono loader = casterActor ? casterActor.ResourceLoader : null;
                if (!loader && runtime.ExecutionHost)
                {
                    SkillPlayback.EnsureResourceLoader(runtime.ExecutionHost.gameObject);
                    loader = runtime.ExecutionHost.GetComponent<BaseResLoaderAsyncMono>();
                }
                if (loader)
                {
                    SpawnAtWorldPose(loader, runtime.sampledPoint.position, runtime.sampledPoint.rotation, address, startedAt,
                        duration, facing, aimWorldPos, yawOffset, localOffset, shape, worldScale, coneAngle, fillProperty,
                        cancelOnInterrupt, casterId, casterVersion, 0UL, interruptWatch);
                }
                return;
            }

            if (SkillPresentationTargets.UsesRule(this))
            {
                foreach (var originActor in SkillPresentationTargets.Select(this, runtime))
                {
                    if (originActor && (originActor.AvailableForInteraction || runtime.AllowsPresentation(originActor.RegisteredRuntimeId)))
                    {
                        SpawnForOrigin(originActor, address, startedAt, duration, facing, aimWorldPos, yawOffset, localOffset,
                            shape, worldScale, coneAngle, fillProperty, cancelOnInterrupt, casterId, casterVersion, interruptWatch);
                    }
                }
                return;
            }

            Entity originEntity = SkillPlayback.ReadEntity(this, 1, runtime);
            EntityComponent singleOrigin = SkillPlayback.FindActor(originEntity);
            if (singleOrigin && (singleOrigin.AvailableForInteraction || runtime.AllowsPresentation(singleOrigin.RegisteredRuntimeId)))
            {
                ulong effectiveCasterId = casterId != 0UL ? casterId : (originEntity?.RuntimeId ?? 0UL);
                uint effectiveVersion = casterId != 0UL ? casterVersion : (originEntity?.CastInterruptionVersion ?? 0U);
                SpawnForOrigin(singleOrigin, address, startedAt, duration, facing, aimWorldPos, yawOffset, localOffset,
                    shape, worldScale, coneAngle, fillProperty, cancelOnInterrupt, effectiveCasterId, effectiveVersion, interruptWatch);
            }
        }

        public static Vector3 ComputeWorldScale(ShapeMode shape, float range, float rectWidth, float customScale)
        {
            return shape switch
            {
                ShapeMode.Cone or ShapeMode.Circle => Vector3.one * Mathf.Max(0.02f, range * 2f),
                ShapeMode.Rectangle => new Vector3(Mathf.Max(0.02f, rectWidth), 1f, Mathf.Max(0.02f, range)),
                _ => Vector3.one * Mathf.Max(0.01f, customScale)
            };
        }

        public static void ComputePose(
            Transform originTransform,
            FacingMode facing,
            Vector3? aimWorldPos,
            float yawOffsetDegrees,
            Vector3 localOffset,
            out Vector3 worldPosition,
            out Quaternion worldRotation)
        {
            Vector3 originPos = originTransform ? originTransform.position : Vector3.zero;
            Vector3 planarForward = PlanarForward(originTransform);

            if (facing == FacingMode.LookAtTarget && aimWorldPos.HasValue)
            {
                Vector3 toAim = aimWorldPos.Value - originPos;
                toAim.y = 0f;
                if (toAim.sqrMagnitude > 1e-6f)
                    planarForward = toAim.normalized;
            }

            worldRotation = Quaternion.LookRotation(planarForward, Vector3.up);
            if (Mathf.Abs(yawOffsetDegrees) > 1e-4f)
                worldRotation = worldRotation * Quaternion.Euler(0f, yawOffsetDegrees, 0f);

            worldPosition = originPos + (localOffset != Vector3.zero ? worldRotation * localOffset : Vector3.zero);
        }

        private static Vector3 PlanarForward(Transform t)
        {
            if (!t) return Vector3.forward;
            Vector3 fwd = t.forward;
            fwd.y = 0f;
            return fwd.sqrMagnitude > 1e-6f ? fwd.normalized : Vector3.forward;
        }

        public static void ComputePoseFromWorld(
            Vector3 originPos,
            Quaternion originRotation,
            FacingMode facing,
            Vector3? aimWorldPos,
            float yawOffsetDegrees,
            Vector3 localOffset,
            out Vector3 worldPosition,
            out Quaternion worldRotation)
        {
            Vector3 fwd = originRotation * Vector3.forward;
            fwd.y = 0f;
            Vector3 planarForward = fwd.sqrMagnitude > 1e-6f ? fwd.normalized : Vector3.forward;

            if (facing == FacingMode.LookAtTarget && aimWorldPos.HasValue)
            {
                Vector3 toAim = aimWorldPos.Value - originPos;
                toAim.y = 0f;
                if (toAim.sqrMagnitude > 1e-6f)
                    planarForward = toAim.normalized;
            }

            worldRotation = Quaternion.LookRotation(planarForward, Vector3.up);
            if (Mathf.Abs(yawOffsetDegrees) > 1e-4f)
                worldRotation = worldRotation * Quaternion.Euler(0f, yawOffsetDegrees, 0f);

            worldPosition = originPos + (localOffset != Vector3.zero ? worldRotation * localOffset : Vector3.zero);
        }

        private void SpawnAtWorldPose(
            BaseResLoaderAsyncMono loader,
            Vector3 basePos,
            Quaternion baseRot,
            string address,
            double startedAt,
            float duration,
            FacingMode facing,
            Vector3? aimWorldPos,
            float yawOffset,
            Vector3 localOffset,
            ShapeMode shape,
            Vector3 worldScale,
            float coneAngle,
            string fillProperty,
            bool cancelOnInterrupt,
            ulong casterId,
            uint casterVersion,
            ulong originRuntimeId,
            GraphRuntimeState interruptWatch)
        {
            ComputePoseFromWorld(basePos, baseRot, facing, aimWorldPos, yawOffset, localOffset, out Vector3 point, out Quaternion yawRot);

            SkillOwnedPrefabSlot createdSlot = null;
            createdSlot = SkillOwnedPrefabSlot.Create(
                loader,
                parent: null,
                label: "技能范围预警_" + Uid,
                address: address,
                startedAt: startedAt,
                timed: true,
                configuredDuration: duration,
                applyCatchUp: true,
                scale: worldScale,
                resetRootPose: true,
                beforeBegin: s =>
                {
                    createdSlot = s;
                    s.transform.SetPositionAndRotation(point, yawRot);
                },
                onSpawned: spawned =>
                {
                    var ownerSlot = createdSlot ? createdSlot : (spawned ? spawned.GetComponentInParent<SkillOwnedPrefabSlot>() : null);
                    if (!ownerSlot || ownerSlot.IsDisposed || !spawned) return;
                    var driver = ownerSlot.gameObject.AddComponent<AreaWarningDriver>();
                    driver.Initialize(
                        ownerSlot,
                        spawned,
                        startedAt,
                        duration,
                        shape,
                        coneAngle,
                        fillProperty,
                        cancelOnInterrupt,
                        casterId,
                        casterVersion,
                        originRuntimeId,
                        interruptWatch);
                });
        }

        private void SpawnForOrigin(
            EntityComponent originActor,
            string address,
            double startedAt,
            float duration,
            FacingMode facing,
            Vector3? aimWorldPos,
            float yawOffset,
            Vector3 localOffset,
            ShapeMode shape,
            Vector3 worldScale,
            float coneAngle,
            string fillProperty,
            bool cancelOnInterrupt,
            ulong casterId,
            uint casterVersion,
            GraphRuntimeState interruptWatch)
        {
            ComputePose(originActor.transform, facing, aimWorldPos, yawOffset, localOffset, out Vector3 point, out Quaternion yawRot);
            ulong originRuntimeId = originActor.mData?.RuntimeId ?? originActor.RegisteredRuntimeId;

            SkillOwnedPrefabSlot createdSlot = null;
            createdSlot = SkillOwnedPrefabSlot.Create(
                originActor.ResourceLoader,
                parent: null,
                label: "技能范围预警_" + Uid,
                address: address,
                startedAt: startedAt,
                timed: true,
                configuredDuration: duration,
                applyCatchUp: true,
                scale: worldScale,
                resetRootPose: true,
                beforeBegin: s =>
                {
                    createdSlot = s;
                    s.transform.SetPositionAndRotation(point, yawRot);
                },
                onSpawned: spawned =>
                {
                    var ownerSlot = createdSlot ? createdSlot : (spawned ? spawned.GetComponentInParent<SkillOwnedPrefabSlot>() : null);
                    if (!ownerSlot || ownerSlot.IsDisposed || !spawned) return;
                    var driver = ownerSlot.gameObject.AddComponent<AreaWarningDriver>();
                    driver.Initialize(
                        ownerSlot,
                        spawned,
                        startedAt,
                        duration,
                        shape,
                        coneAngle,
                        fillProperty,
                        cancelOnInterrupt,
                        casterId,
                        casterVersion,
                        originRuntimeId,
                        interruptWatch);
                });
        }
    }
}
