using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Scripting;

namespace SoftKitty
{
    public enum SamplePointFilterMode
    {
        EveryPoint = 0,
        SpecificIndices = 1,
        LastPoint = 2,
    }

    public enum SampledPointUsageMode
    {
        None = 0,
        AtSampledPoint = 1,
        FlyToSampledPoint = 2,
        DropFromAboveSampledPoint = 3,
    }

    public struct SampledPointContext
    {
        public bool hasValue;
        public Vector3 position;
        public Quaternion rotation;
        public Vector3 areaCenter;
        public int index;
        public int count;
        public float distance;
        public ulong centerEntityId;
    }

    [Serializable]
    public sealed class AreaPointSampleSettings
    {
        public enum CenterMode
        {
            EntityOrRule = 0,
            UpstreamPoint = 1,
        }

        public enum FacingMode
        {
            CasterToCenter = 0,
            CenterForward = 1,
            LookAtReferenceEntity = 2,
            WorldForward = 3,
        }

        public enum ShapeMode
        {
            Circle = 0,
            Ellipse = 1,
            Sector = 2,
            Rectangle = 3,
        }

        public enum DistributionMode
        {
            UniformRandom = 0,
            EvenStratifiedJitter = 1,
        }

        public CenterMode centerMode = CenterMode.EntityOrRule;
        public bool onlyFirstRuleTarget = false;
        public FacingMode facingMode = FacingMode.CasterToCenter;
        public float yawOffsetDegrees = 0f;
        public Vector3 localOffset = Vector3.zero;

        public ShapeMode shape = ShapeMode.Circle;
        [Min(0f)] public float outerRadius = 4f;
        [Min(0f)] public float innerRadius = 0f;
        [Min(0f)] public float ellipseRadiusX = 3f;
        [Min(0f)] public float ellipseRadiusZ = 5f;
        [Range(0f, 1f)] public float innerRatio = 0f;
        [Range(1f, 360f)] public float sectorAngle = 120f;
        [Min(0f)] public float rectWidth = 4f;
        [Min(0f)] public float rectLength = 6f;

        public DistributionMode distribution = DistributionMode.UniformRandom;
        public SkillFormula pointCountFormula;
        [Min(0f)] public float minPointSpacing = 0f;
        [Range(0f, 1f)] public float jitterRatio = 0.35f;
        public bool projectToGround = true;

        [Min(0f)] public float pointInterval = 0f;
        public bool cancelRemainingOnInterrupt = true;

        public AreaPointSampleSettings Copy() => (AreaPointSampleSettings)MemberwiseClone();

        public string SummaryLabel(int previewCount = -1)
        {
            string shapeText = shape switch
            {
                ShapeMode.Circle => innerRadius > 0.001f ? $"圆环 {innerRadius:0.##}~{outerRadius:0.##}m" : $"圆形 R={outerRadius:0.##}m",
                ShapeMode.Ellipse => innerRatio > 0.001f ? $"椭圆环 {ellipseRadiusX:0.##}×{ellipseRadiusZ:0.##}m" : $"椭圆 {ellipseRadiusX:0.##}×{ellipseRadiusZ:0.##}m",
                ShapeMode.Sector => $"扇形 R={outerRadius:0.##}m/{sectorAngle:0.#}°",
                ShapeMode.Rectangle => $"矩形 {rectWidth:0.##}×{rectLength:0.##}m",
                _ => "区域"
            };
            string countText = previewCount > 0 ? $" · {previewCount} 个位置" : "";
            string intervalText = pointInterval > 0.0001f ? $" · 间隔 {pointInterval:0.###}s" : "";
            return shapeText + countText + intervalText;
        }
    }

    [Preserve]
    public sealed class SampleAreaPointsAction : Action
    {
        public const int MaxSamplePoints = 64;
        private const int BestCandidateAttempts = 24;

        public SampleAreaPointsAction() { }
        private SampleAreaPointsAction(Action data) : base(data) { }

        [Preserve]
        public SampleAreaPointsAction InitAction(Action data) => new SampleAreaPointsAction(data);

        public static float EstimateEmissionSpan(Action action, Root fallbackRoot = null)
        {
            if (action?.ClassName != "SampleAreaPoints" || action.areaPointSample == null) return 0f;
            float interval = Mathf.Max(0f, action.areaPointSample.pointInterval);
            if (interval <= 0.0001f) return 0f;
            int count = PreviewConstantCount(action, fallbackRoot);
            return Mathf.Max(0, count - 1) * interval;
        }

        public static int PreviewConstantCount(Action action, Root fallbackRoot = null)
        {
            if (action == null) return 1;
            var root = fallbackRoot ?? action.RuntimeRoot;
            if (root != null && action.inputPort != null && action.inputPort.Count > 3 && action.inputPort[3].uid.Count > 0)
            {
                string varUid = action.inputPort[3].uid[0].Split('#')[0];
                var variable = root.Variables.Find(v => v != null && v.Uid == varUid);
                if (variable != null)
                    return Mathf.Clamp(Mathf.RoundToInt(variable.Constant), 1, MaxSamplePoints);
            }
            return 4;
        }

        /// <summary>
        /// Pure geometric preview sampler for the SkillWorkbench Inspector 2D distribution canvas.
        /// Uses the exact same deterministic sampling & anti-overlap algorithm as runtime without scene physics raycasts.
        /// Coordinates are returned in the base reference frame (origin = Vector3.zero, base forward = +Z, rotated by yawOffsetDegrees + localOffset).
        /// </summary>
        public static SampledPointContext[] PreviewSampleLocalPoints(AreaPointSampleSettings settings, int count, uint previewSeed)
        {
            settings ??= new AreaPointSampleSettings();
            int clampedCount = Mathf.Clamp(count, 0, MaxSamplePoints);
            if (clampedCount <= 0) return Array.Empty<SampledPointContext>();

            var previewCopy = settings.Copy();
            previewCopy.projectToGround = false;

            Quaternion basisRot = Mathf.Abs(previewCopy.yawOffsetDegrees) > 1e-4f
                ? Quaternion.Euler(0f, previewCopy.yawOffsetDegrees, 0f)
                : Quaternion.identity;
            Vector3 shiftedOrigin = previewCopy.localOffset != Vector3.zero
                ? basisRot * new Vector3(previewCopy.localOffset.x, 0f, previewCopy.localOffset.z)
                : Vector3.zero;

            var anchor = new CenterAnchor
            {
                scene = default,
                origin = shiftedOrigin,
                basisRotation = basisRot,
                centerEntityId = 0UL
            };
            var roll = new CombatRoll().With(previewSeed).With("workbenchPreview");
            return GeneratePoints(previewCopy, in anchor, clampedCount, roll);
        }

        public static bool MatchesPointFilter(Action child, int index1Based, int totalCount)
        {
            if (child == null || child.samplePointFilterMode == SamplePointFilterMode.EveryPoint)
                return true;
            if (index1Based <= 0 || totalCount <= 0)
                return false;
            if (child.samplePointFilterMode == SamplePointFilterMode.LastPoint)
                return index1Based == totalCount;
            return MatchesIndexSpec(child.samplePointIndicesSpec, index1Based);
        }

        public static bool MatchesIndexSpec(string spec, int index1Based)
        {
            if (string.IsNullOrWhiteSpace(spec))
                return index1Based == 1;

            int i = 0;
            int len = spec.Length;
            while (i < len)
            {
                while (i < len && IsSeparator(spec[i])) i++;
                if (i >= len) break;

                int start = i;
                while (i < len && !IsSeparator(spec[i])) i++;
                string token = spec.Substring(start, i - start).Trim();
                if (token.Length == 0) continue;

                int dash = token.IndexOf('-');
                if (dash < 0) dash = token.IndexOf('~');
                if (dash > 0 && dash < token.Length - 1)
                {
                    if (int.TryParse(token.Substring(0, dash).Trim(), out int lo) &&
                        int.TryParse(token.Substring(dash + 1).Trim(), out int hi))
                    {
                        if (lo > hi) (lo, hi) = (hi, lo);
                        if (index1Based >= lo && index1Based <= hi)
                            return true;
                    }
                }
                else if (int.TryParse(token, out int exact) && index1Based == exact)
                {
                    return true;
                }
            }
            return false;
        }

        public static string FilterTimingLabel(Action child)
        {
            if (child == null) return "";
            return child.samplePointFilterMode switch
            {
                SamplePointFilterMode.LastPoint => " · 仅最后一个位置",
                SamplePointFilterMode.SpecificIndices => $" · 仅第 {(string.IsNullOrWhiteSpace(child.samplePointIndicesSpec) ? "1" : child.samplePointIndicesSpec.Trim())} 个位置",
                _ => " · 每个位置"
            };
        }

        private static bool IsSeparator(char c) => c == ',' || c == '，' || c == ';' || c == '；' || c == ' ' || c == '\t';

        public override void Run(GraphInstance instance, GraphRuntimeState state)
        {
            if (!state.isPassiveHost) state.selectionInstance = instance;
            var contact = state.projectileHit;
            if (contact == null || !SelectTargetAction.CanSteer(this, new HashSet<NodeBase>()))
            {
                base.Run(instance, state);
                return;
            }
            contact.Hold();
            RunTimed(instance, state, contact.Release);
        }

        public override void Execute(GraphRuntimeState state)
        {
            if (state.CastInterrupted || outputPort.Count == 0 || outputPort[0].connectedNodes.Count == 0)
                return;

            var settings = areaPointSample ?? new AreaPointSampleSettings();
            var instance = state.selectionInstance ? state.selectionInstance : state.ExecutionHost;
            var centers = ResolveCenters(settings, state, instance);
            if (centers.Count == 0) return;

            for (int c = 0; c < centers.Count; c++)
            {
                var center = centers[c];
                int count = ResolvePointCount(settings, state, center.centerEntityId, (uint)c);
                if (count <= 0) continue;
                var roll = state.EventKey.With("sampleArea").With(Uid).With((uint)c);
                var points = GeneratePoints(settings, center, count, roll);
                if (points.Length == 0) continue;

                // Point 1 always fires immediately upon action execution.
                EmitSinglePoint(this, instance, state, (uint)c, in points[0]);

                if (points.Length <= 1) continue;

                if (settings.pointInterval <= 0.0001f || !instance || !instance.gameObject.activeInHierarchy)
                {
                    for (int p = 1; p < points.Length; p++)
                    {
                        if (settings.cancelRemainingOnInterrupt && state.CastInterrupted) break;
                        EmitSinglePoint(this, instance, state, (uint)c, in points[p]);
                    }
                }
                else
                {
                    var busyHost = SkillPlayback.On(instance);
                    SkillScheduler.EnqueueUpdateTask(new AreaPointSequenceTask(
                        instance, busyHost, this, state, (uint)c, points, 1,
                        Mathf.Max(0.01f, settings.pointInterval), settings.cancelRemainingOnInterrupt));
                }
            }
        }

        private int ResolvePointCount(AreaPointSampleSettings settings, GraphRuntimeState state, ulong centerEntityId, uint centerOrdinal)
        {
            float raw = 4f;
            var evalState = state;
            if (centerEntityId != 0 && SkillPresentationTargets.UsesRule(this))
            {
                evalState.selectedTargetId = centerEntityId;
                evalState.RootState.InvolvedEntityDic = state.RootState.InvolvedEntityDic != null
                    ? new Dictionary<string, ulong>(state.RootState.InvolvedEntityDic) : new Dictionary<string, ulong>();
                evalState.RootState.InvolvedEntityDic["Target"] = centerEntityId;
            }
            if (settings?.pointCountFormula != null)
            {
                SkillAttributeSnapshot snap = evalState.CasterSnapshot;
                if (evalState.isPassiveHost)
                {
                    ulong dealerId = evalState.RootState.InvolvedEntityDic != null &&
                        evalState.RootState.InvolvedEntityDic.TryGetValue("Dealer", out var id) ? id : 0;
                    snap = evalState.ResolvePassiveActionSnapshot(passiveSnapshotMode, dealerId, GameManager.GetEntityByRuntimeId(dealerId));
                }
                var evalContext = evalState.RootState;
                evalContext.RandomKey = state.EventKey.With("sampleCountFormula").With(Uid).With(centerOrdinal);
                raw = settings.pointCountFormula.EvaluateWithAttributes(evalContext, snap);
            }
            else if (inputPort.Count > 3 && inputPort[3].connectedNodes.Count > 0)
            {
                evalState.Hash = NextExecutionHash();
                raw = GetVariableValue(inputPort[3].connectedNodes[0], evalState, 4f);
            }
            if (float.IsNaN(raw) || float.IsInfinity(raw)) return 0;
            return Mathf.Clamp(Mathf.RoundToInt(raw), 0, MaxSamplePoints);
        }

        private struct CenterAnchor
        {
            public Scene scene;
            public Vector3 origin;
            public Quaternion basisRotation;
            public ulong centerEntityId;
        }

        private List<CenterAnchor> ResolveCenters(AreaPointSampleSettings settings, GraphRuntimeState state, GraphInstance instance)
        {
            var results = new List<CenterAnchor>(2);
            Entity dealer = state.RootState.GetInvolvedEntity("Dealer");
            EntityComponent casterActor = SkillPlayback.FindActor(dealer);
            Scene fallbackScene = casterActor ? casterActor.gameObject.scene
                : (instance ? instance.gameObject.scene
                    : (state.RootState.RootInstance ? state.RootState.RootInstance.scene : SceneManager.GetActiveScene()));

            Entity aimEntity = settings.facingMode == AreaPointSampleSettings.FacingMode.LookAtReferenceEntity && inputPort.Count > 2
                ? SkillPlayback.ReadEntity(this, 2, state) : null;
            EntityComponent aimActor = SkillPlayback.FindActor(aimEntity);
            Vector3? aimPos = aimActor ? aimActor.transform.position : (aimEntity != null ? aimEntity.Position : (Vector3?)null);
            Vector3? casterPos = casterActor ? casterActor.transform.position : (dealer != null ? dealer.Position : (Vector3?)null);

            Quaternion BuildBasis(Vector3 centerPos, Vector3 centerForward)
            {
                Vector3 fwd = Vector3.forward;
                switch (settings.facingMode)
                {
                    case AreaPointSampleSettings.FacingMode.CasterToCenter:
                        if (casterPos.HasValue)
                        {
                            Vector3 delta = centerPos - casterPos.Value;
                            delta.y = 0f;
                            if (delta.sqrMagnitude > 1e-6f) { fwd = delta.normalized; break; }
                        }
                        fwd = PlanarOrForward(centerForward);
                        break;
                    case AreaPointSampleSettings.FacingMode.CenterForward:
                        fwd = PlanarOrForward(centerForward);
                        break;
                    case AreaPointSampleSettings.FacingMode.LookAtReferenceEntity:
                        if (aimPos.HasValue)
                        {
                            Vector3 toAim = aimPos.Value - centerPos;
                            toAim.y = 0f;
                            if (toAim.sqrMagnitude > 1e-6f) { fwd = toAim.normalized; break; }
                        }
                        fwd = PlanarOrForward(centerForward);
                        break;
                    case AreaPointSampleSettings.FacingMode.WorldForward:
                        fwd = Vector3.forward;
                        break;
                }
                Quaternion rot = Quaternion.LookRotation(fwd, Vector3.up);
                if (Mathf.Abs(settings.yawOffsetDegrees) > 1e-4f)
                    rot = rot * Quaternion.Euler(0f, settings.yawOffsetDegrees, 0f);
                return rot;
            }

            void AddAnchor(Scene sc, Vector3 rawPos, Vector3 rawFwd, ulong entityId)
            {
                Quaternion rot = BuildBasis(rawPos, rawFwd);
                Vector3 shifted = rawPos + (settings.localOffset != Vector3.zero ? rot * settings.localOffset : Vector3.zero);
                results.Add(new CenterAnchor
                {
                    scene = sc.IsValid() ? sc : fallbackScene,
                    origin = shifted,
                    basisRotation = rot,
                    centerEntityId = entityId
                });
            }

            if (settings.centerMode == AreaPointSampleSettings.CenterMode.UpstreamPoint)
            {
                if (state.sampledPoint.hasValue)
                {
                    AddAnchor(fallbackScene, state.sampledPoint.position, state.sampledPoint.rotation * Vector3.forward, state.sampledPoint.centerEntityId);
                    return results;
                }
                if (state.hitPoint.HasValue)
                {
                    Vector3 hitFwd = state.contactDirection.sqrMagnitude > 1e-6f ? state.contactDirection : (casterActor ? casterActor.transform.forward : Vector3.forward);
                    AddAnchor(fallbackScene, state.hitPoint.Value, hitFwd, state.RootState.GetInvolvedEntity("Target")?.RuntimeId ?? 0UL);
                    return results;
                }
            }

            if (SkillPresentationTargets.UsesRule(this))
            {
                var rule = EffectiveSelection;
                if (rule == null) return results;
                var candidates = rule.PickMany(state);
                for (int i = 0; i < candidates.Count; i++)
                {
                    var cand = candidates[i];
                    if (!cand.HasValidTarget) continue;
                    var actor = cand.Actor;
                    if (actor && actor.isActiveAndEnabled)
                    {
                        AddAnchor(actor.gameObject.scene, actor.transform.position, actor.transform.forward, cand.RuntimeId);
                    }
                    else if (state.HasExternalTargets && cand.Entity != null)
                    {
                        AddAnchor(fallbackScene, cand.Entity.Position, cand.Entity.Forward, cand.RuntimeId);
                    }
                    else continue;

                    if (settings.onlyFirstRuleTarget) break;
                }
                return results;
            }

            Entity centerEntity = inputPort.Count > 1 && inputPort[1].connectedNodes.Count > 0
                ? SkillPlayback.ReadEntity(this, 1, state)
                : (state.RootState.GetInvolvedEntity("Target") ?? dealer);
            EntityComponent centerActor = SkillPlayback.FindActor(centerEntity);
            if (centerActor)
            {
                AddAnchor(centerActor.gameObject.scene, centerActor.transform.position, centerActor.transform.forward, centerEntity?.RuntimeId ?? centerActor.RegisteredRuntimeId);
            }
            else if (centerEntity != null && state.HasExternalTargets)
            {
                AddAnchor(fallbackScene, centerEntity.Position, centerEntity.Forward, centerEntity.RuntimeId);
            }
            else if (state.sampledPoint.hasValue)
            {
                AddAnchor(fallbackScene, state.sampledPoint.position, state.sampledPoint.rotation * Vector3.forward, state.sampledPoint.centerEntityId);
            }
            else if (state.hitPoint.HasValue)
            {
                AddAnchor(fallbackScene, state.hitPoint.Value, casterActor ? casterActor.transform.forward : Vector3.forward, 0UL);
            }
            return results;
        }

        private static Vector3 PlanarOrForward(Vector3 v)
        {
            v.y = 0f;
            return v.sqrMagnitude > 1e-6f ? v.normalized : Vector3.forward;
        }

        private static SampledPointContext[] GeneratePoints(AreaPointSampleSettings settings, in CenterAnchor center, int count, CombatRoll baseRoll)
        {
            var localOffsets = new Vector3[count];
            bool useSpacing = settings.distribution == AreaPointSampleSettings.DistributionMode.UniformRandom && settings.minPointSpacing > 0.0001f;
            float minSpacingSq = settings.minPointSpacing * settings.minPointSpacing;

            for (int i = 0; i < count; i++)
            {
                if (settings.distribution == AreaPointSampleSettings.DistributionMode.EvenStratifiedJitter)
                {
                    var roll = baseRoll.With("strat").With((uint)i);
                    float u1 = roll.With(0u).Range(0f, 1f);
                    float u2 = roll.With(1u).Range(0f, 1f);
                    localOffsets[i] = SampleStratifiedLocal(settings, i, count, u1, u2);
                }
                else if (!useSpacing || i == 0)
                {
                    var roll = baseRoll.With("pt").With((uint)i);
                    float u1 = roll.With(0u).Range(0f, 1f);
                    float u2 = roll.With(1u).Range(0f, 1f);
                    localOffsets[i] = SampleUniformLocal(settings, u1, u2);
                }
                else
                {
                    Vector3 best = Vector3.zero;
                    float bestNearestSq = -1f;
                    for (int attempt = 0; attempt < BestCandidateAttempts; attempt++)
                    {
                        var roll = baseRoll.With("cand").With((uint)i).With((uint)attempt);
                        float u1 = roll.With(0u).Range(0f, 1f);
                        float u2 = roll.With(1u).Range(0f, 1f);
                        Vector3 candidate = SampleUniformLocal(settings, u1, u2);
                        float nearestSq = float.PositiveInfinity;
                        for (int prev = 0; prev < i; prev++)
                        {
                            float dx = candidate.x - localOffsets[prev].x;
                            float dz = candidate.z - localOffsets[prev].z;
                            float dSq = dx * dx + dz * dz;
                            if (dSq < nearestSq) nearestSq = dSq;
                        }
                        if (nearestSq >= minSpacingSq)
                        {
                            best = candidate;
                            bestNearestSq = nearestSq;
                            break;
                        }
                        if (nearestSq > bestNearestSq)
                        {
                            bestNearestSq = nearestSq;
                            best = candidate;
                        }
                    }
                    localOffsets[i] = best;
                }
            }

            int groundMask = settings.projectToGround && SGD_Settings.Instance ? (int)SGD_Settings.Instance.GroundLayer : 0;
            bool canProject = groundMask != 0 && center.scene.IsValid();
            PhysicsScene physics = canProject ? center.scene.GetPhysicsScene() : default;

            var output = new SampledPointContext[count];
            for (int i = 0; i < count; i++)
            {
                Vector3 local = localOffsets[i];
                Vector3 world = center.origin + center.basisRotation * local;
                if (canProject && physics.Raycast(world + Vector3.up * 8f, Vector3.down, out RaycastHit hit, 24f, groundMask, QueryTriggerInteraction.Ignore))
                {
                    world.y = hit.point.y;
                }
                float planarDist = Mathf.Sqrt(local.x * local.x + local.z * local.z);
                Quaternion pointRot = center.basisRotation;
                if (planarDist > 1e-4f && settings.shape == AreaPointSampleSettings.ShapeMode.Sector)
                {
                    Vector3 outward = center.basisRotation * new Vector3(local.x, 0f, local.z);
                    outward.y = 0f;
                    if (outward.sqrMagnitude > 1e-6f)
                        pointRot = Quaternion.LookRotation(outward.normalized, Vector3.up);
                }

                output[i] = new SampledPointContext
                {
                    hasValue = true,
                    position = world,
                    rotation = pointRot,
                    areaCenter = center.origin,
                    index = i + 1,
                    count = count,
                    distance = planarDist,
                    centerEntityId = center.centerEntityId
                };
            }
            return output;
        }

        private static Vector3 SampleUniformLocal(AreaPointSampleSettings s, float u1, float u2)
        {
            switch (s.shape)
            {
                case AreaPointSampleSettings.ShapeMode.Circle:
                {
                    float rMax = Mathf.Max(0f, s.outerRadius);
                    float rMin = Mathf.Clamp(s.innerRadius, 0f, rMax);
                    float r = Mathf.Sqrt(rMin * rMin + u1 * (rMax * rMax - rMin * rMin));
                    float theta = u2 * Mathf.PI * 2f;
                    return new Vector3(r * Mathf.Sin(theta), 0f, r * Mathf.Cos(theta));
                }
                case AreaPointSampleSettings.ShapeMode.Ellipse:
                {
                    float rx = Mathf.Max(0f, s.ellipseRadiusX);
                    float rz = Mathf.Max(0f, s.ellipseRadiusZ);
                    float rho0 = Mathf.Clamp01(s.innerRatio);
                    float rho = Mathf.Sqrt(rho0 * rho0 + u1 * (1f - rho0 * rho0));
                    float theta = u2 * Mathf.PI * 2f;
                    return new Vector3(rx * rho * Mathf.Sin(theta), 0f, rz * rho * Mathf.Cos(theta));
                }
                case AreaPointSampleSettings.ShapeMode.Sector:
                {
                    float rMax = Mathf.Max(0f, s.outerRadius);
                    float rMin = Mathf.Clamp(s.innerRadius, 0f, rMax);
                    float r = Mathf.Sqrt(rMin * rMin + u1 * (rMax * rMax - rMin * rMin));
                    float halfRad = Mathf.Clamp(s.sectorAngle, 1f, 360f) * 0.5f * Mathf.Deg2Rad;
                    float theta = Mathf.Lerp(-halfRad, halfRad, u2);
                    return new Vector3(r * Mathf.Sin(theta), 0f, r * Mathf.Cos(theta));
                }
                case AreaPointSampleSettings.ShapeMode.Rectangle:
                {
                    float w = Mathf.Max(0f, s.rectWidth);
                    float l = Mathf.Max(0f, s.rectLength);
                    return new Vector3((u1 - 0.5f) * w, 0f, (u2 - 0.5f) * l);
                }
                default:
                    return Vector3.zero;
            }
        }

        private static Vector3 SampleStratifiedLocal(AreaPointSampleSettings s, int index, int count, float u1, float u2)
        {
            float jitter = Mathf.Clamp01(s.jitterRatio);
            if (s.shape == AreaPointSampleSettings.ShapeMode.Rectangle)
            {
                float w = Mathf.Max(0f, s.rectWidth);
                float l = Mathf.Max(0f, s.rectLength);
                float aspect = l > 1e-4f ? Mathf.Clamp(w / l, 0.1f, 10f) : 1f;
                int cols = Mathf.Clamp(Mathf.RoundToInt(Mathf.Sqrt(count * aspect)), 1, count);
                int rows = Mathf.CeilToInt((float)count / cols);
                int col = index % cols;
                int row = index / cols;
                int colsInThisRow = row == rows - 1 ? Mathf.Max(1, count - row * cols) : cols;
                float nx = (col + 0.5f + (u1 - 0.5f) * jitter) / colsInThisRow;
                float nz = (row + 0.5f + (u2 - 0.5f) * jitter) / rows;
                return new Vector3((Mathf.Clamp01(nx) - 0.5f) * w, 0f, (Mathf.Clamp01(nz) - 0.5f) * l);
            }

            float radialU = Mathf.Clamp01(0.5f + (u1 - 0.5f) * Mathf.Max(0.0001f, jitter));
            float angularU = (index + 0.5f + (u2 - 0.5f) * jitter) / Mathf.Max(1, count);

            if (s.shape == AreaPointSampleSettings.ShapeMode.Sector)
            {
                float rMax = Mathf.Max(0f, s.outerRadius);
                float rMin = Mathf.Clamp(s.innerRadius, 0f, rMax);
                float r = Mathf.Sqrt(rMin * rMin + (jitter > 0.0001f ? radialU : 1f) * (rMax * rMax - rMin * rMin));
                float halfRad = Mathf.Clamp(s.sectorAngle, 1f, 360f) * 0.5f * Mathf.Deg2Rad;
                float theta = Mathf.Lerp(-halfRad, halfRad, Mathf.Clamp01(angularU));
                return new Vector3(r * Mathf.Sin(theta), 0f, r * Mathf.Cos(theta));
            }

            float angle = angularU * Mathf.PI * 2f;
            if (s.shape == AreaPointSampleSettings.ShapeMode.Ellipse)
            {
                float rx = Mathf.Max(0f, s.ellipseRadiusX);
                float rz = Mathf.Max(0f, s.ellipseRadiusZ);
                float rho0 = Mathf.Clamp01(s.innerRatio);
                float rho = Mathf.Sqrt(rho0 * rho0 + (jitter > 0.0001f ? radialU : 1f) * (1f - rho0 * rho0));
                return new Vector3(rx * rho * Mathf.Sin(angle), 0f, rz * rho * Mathf.Cos(angle));
            }
            else
            {
                float rMax = Mathf.Max(0f, s.outerRadius);
                float rMin = Mathf.Clamp(s.innerRadius, 0f, rMax);
                float r = Mathf.Sqrt(rMin * rMin + (jitter > 0.0001f ? radialU : 1f) * (rMax * rMax - rMin * rMin));
                return new Vector3(r * Mathf.Sin(angle), 0f, r * Mathf.Cos(angle));
            }
        }

        internal static void EmitSinglePoint(Action sourceAction, GraphInstance instance, in GraphRuntimeState baseState, uint centerOrdinal, in SampledPointContext point)
        {
            if (sourceAction == null || sourceAction.outputPort.Count == 0) return;
            var branch = baseState.ForSampledPoint(sourceAction.Uid, centerOrdinal, in point);
            if (point.centerEntityId != 0 && SkillPresentationTargets.UsesRule(sourceAction))
                branch.selectedTargetId = point.centerEntityId;
            var host = instance ? instance : (branch.selectionInstance ? branch.selectionInstance : branch.ExecutionHost);
            var children = sourceAction.outputPort[0].connectedNodes;
            for (int i = 0; i < children.Count; i++)
            {
                var next = children[i];
                if (next == null) continue;
                if (next is Action childAction && !MatchesPointFilter(childAction, point.index, point.count))
                    continue;
                if (host != null) next.Run(host, branch);
                else ExecuteChecked(next, branch);
            }
        }

        private sealed class AreaPointSequenceTask : ISkillScheduledTask
        {
            public MonoBehaviour Owner { get; }
            public SkillPlayback BusyHost { get; }
            public int EnqueueFrame { get; private set; }
            public bool IsTimedWait => true;
            public double WakeTime => due;
            public ulong WakeSequence { get; private set; }

            private readonly GraphInstance instance;
            private readonly Action sourceAction;
            private readonly GraphRuntimeState baseState;
            private readonly uint centerOrdinal;
            private readonly SampledPointContext[] points;
            private readonly float interval;
            private readonly bool cancelOnInterrupt;
            private int nextIndex;
            private double due;

            public AreaPointSequenceTask(GraphInstance instance, SkillPlayback busyHost, Action sourceAction,
                GraphRuntimeState baseState, uint centerOrdinal, SampledPointContext[] points, int startIndex,
                float interval, bool cancelOnInterrupt)
            {
                Owner = instance;
                BusyHost = busyHost;
                this.instance = instance;
                this.sourceAction = sourceAction;
                this.baseState = baseState;
                this.centerOrdinal = centerOrdinal;
                this.points = points;
                this.nextIndex = startIndex;
                this.interval = Mathf.Max(0.01f, interval);
                this.cancelOnInterrupt = cancelOnInterrupt;
                EnqueueFrame = CombatClock.FrameCount;
                WakeSequence = SkillScheduler.NextSequence();
                due = CombatClock.Now() + this.interval;
            }

            public bool PreTick()
            {
                if (cancelOnInterrupt && baseState.CastInterrupted)
                    return false;
                if (baseState.TimingOwnerId != 0)
                    due += CombatClock.DeltaTime - UnitHitLagDriver.EffectiveDeltaTime(baseState.TimingOwnerId);
                return true;
            }

            public bool Step()
            {
                if (cancelOnInterrupt && baseState.CastInterrupted)
                    return false;
                if (CombatClock.Now() < due)
                    return true;
                if (nextIndex >= points.Length)
                    return false;

                EmitSinglePoint(sourceAction, instance, in baseState, centerOrdinal, in points[nextIndex]);
                nextIndex++;
                if (nextIndex >= points.Length)
                    return false;

                due = CombatClock.Now() + interval;
                EnqueueFrame = CombatClock.FrameCount;
                WakeSequence = SkillScheduler.NextSequence();
                return true;
            }

            public void OnDisposed() { }
        }
    }
}
