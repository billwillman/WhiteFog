using System;
using System.Collections.Generic;
using SoftKitty.MasterCombatCore;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SoftKitty
{
    internal readonly struct SkillEntityHandle
    {
        internal readonly ulong Id;
        private readonly int actorInstance;
        internal SkillEntityHandle(Entity entity) { Id = entity?.RuntimeId ?? 0; actorInstance = 0; }
        internal SkillEntityHandle(EntityComponent actor)
        {
            Id = actor ? actor.mData?.RuntimeId ?? 0 : 0;
            actorInstance = actor ? actor.GetInstanceID() : 0;
        }
        internal Entity Value => GameManager.GetEntityByRuntimeId(Id);
        internal EntityComponent Actor => GameManager.FindEntityInstance(Value, actorInstance);
        internal AttributeData Health => Value?.GetAttributeData("chp");
        internal Vector3 Position => SkillPlayback.Position(Value, Actor);
        internal bool CanSettle(SkillPlayback.Style style) => SkillPlayback.CanSettle(style, Value, Actor);
        internal bool Matches(EntityComponent actor) => actor && Id != 0 && actor.mData == Value &&
            (actorInstance == 0 || actor.GetInstanceID() == actorInstance);
    }

    internal readonly struct ProjectileSource
    {
        internal readonly ulong CasterId;
        internal readonly string EnemyTagAtLaunch;
        internal Entity Caster => GameManager.GetEntityByRuntimeId(CasterId);
        internal ProjectileSource(Entity caster)
        {
            CasterId = caster?.RuntimeId ?? 0;
            EnemyTagAtLaunch = SkillTargetSelection.EnemyTag(caster);
        }
    }

    [Serializable]
    [UnityEngine.Scripting.APIUpdating.MovedFrom(true, "SoftKitty", "Assembly-CSharp")]
    public sealed class SkillProjectile
    {
        public const float MaxOrbitAngularSpeed = 7200f;
        public enum LaunchDirection { AimAtActor, CasterForward, MuzzleForward, OrbitCaster }
        public enum OffsetSpace { CasterRotation = 0, LaunchSocket = 1 }
        public enum PathFacingMode { TowardTarget = 0, AlongCurveTangent = 1 }
        public LaunchDirection launchDirection;
        public float maxDistance = 10f;
        public float orbitRadius = 2f;
        public float orbitAngularSpeed = 360f;
        public float orbitStartAngle;
        public string orbitSpeedVariableUid = "";
        public OffsetSpace launchOffsetSpace;
        public Vector3 launchOffsetPivot;
        public Vector3 launchOffsetRotation;
        public Vector3 launchAngles;
        public float trajectoryRoll;
        public bool inheritSocketRoll;
        public PathFacingMode pathFacing;
        public Vector3 visualRotation;
        public bool syncVisualWithTrajectoryRoll;
        public Vector3 orbitPlaneAngles;
        public bool pierce, repeatHits;
        public int maxHitActors = 3, hitsPerActor = 2;
        public float repeatInterval = .5f;
        public bool IsOrbit => launchDirection == LaunchDirection.OrbitCaster;
        public bool IsDirectional => launchDirection != LaunchDirection.AimAtActor;
        public enum FlightPath { LaunchPositionToTargetPosition, FollowTarget }
        public enum TrajectoryType { Straight = 0, Sine = 1, Waypoints = 2, FromLaunchToTarget = 3 }
        public enum ProgressMode { Speed, Duration, FromLaunch }
        public TrajectoryType trajectory;
        public ProgressMode progressMode;
        public float flightSeconds = .5f;
        public Vector3 sineAmplitude = Vector3.up;
        public int sineHalfWaves = 1;
        public List<ProjectilePathPoint> pathPoints = new List<ProjectilePathPoint>();
        public bool bakeTrajectory;
        public float bakeTolerance = .02f;
        [SerializeField, HideInInspector] private int bakedShape;
        [SerializeField, HideInInspector] private ProjectilePathPoint[] bakedPoints;
        internal bool WantsBakedTrajectory => bakeTrajectory && !IsStraight;
        internal int BakedPointCount => bakedPoints?.Length ?? 0;
        internal bool HasCurrentBake => WantsBakedTrajectory && BakedPointCount >= 2 && bakedShape == ShapeSignature();

        // Only the shape and accuracy affect the table. Roll is applied by ProjectilePathContext.
        private int ShapeSignature()
        {
            unchecked
            {
                int hash = 31 + (int)EffectiveTrajectory;
                void Add(float f)
                {
                    int bits = BitConverter.SingleToInt32Bits(f);
                    hash = hash * 31 + (bits ^ (bits >> 16));
                }
                void Offset(Vector3 v) { Add(v.x); Add(v.y); Add(v.z); }
                Add(bakeTolerance);
                if (EffectiveTrajectory == TrajectoryType.Sine)
                {
                    Add(sineHalfWaves);
                    Offset(sineAmplitude);
                }
                else if (pathPoints != null)
                    foreach (var p in pathPoints) { Add(p.progress); Offset(p.offset); }
                return hash;
            }
        }

        internal void RebakeTrajectory()
        {
            if (!WantsBakedTrajectory) return;
            bakedPoints = BakedProjectileTrajectory.Bake(this);
            bakedShape = ShapeSignature();
        }

        public TrajectoryType EffectiveTrajectory => IsOrbit
            ? TrajectoryType.Straight
            : (IsDirectional && trajectory == TrajectoryType.FromLaunchToTarget ? TrajectoryType.Straight : trajectory);
        internal bool IsStraight => EffectiveTrajectory == TrajectoryType.Straight || EffectiveTrajectory == TrajectoryType.FromLaunchToTarget;
        public bool UsesLaunchDisplacement => EffectiveTrajectory == TrajectoryType.FromLaunchToTarget ||
            (!IsStraight && progressMode == ProgressMode.FromLaunch);
        public FlightPath EffectiveAim => EffectiveTrajectory == TrajectoryType.FromLaunchToTarget ? FlightPath.FollowTarget : path;
        public Vector3 EffectiveLocalLaunchOffset => launchOffsetRotation == Vector3.zero
            ? launchOffset
            : launchOffsetPivot + Quaternion.Euler(launchOffsetRotation) * (launchOffset - launchOffsetPivot);

        public Vector3 RotateCurveOffset(Vector3 offset) => Mathf.Abs(trajectoryRoll) > .0001f
            ? Quaternion.AngleAxis(-trajectoryRoll, Vector3.forward) * offset
            : offset;

        public ProjectilePathPoint[] EffectivePathPoints()
        {
            if (pathPoints == null || pathPoints.Count == 0) return Array.Empty<ProjectilePathPoint>();
            var result = new ProjectilePathPoint[pathPoints.Count];
            for (int i = 0; i < pathPoints.Count; i++)
            {
                var p = pathPoints[i];
                result[i] = new ProjectilePathPoint { progress = p.progress, offset = RotateCurveOffset(p.offset) };
            }
            return result;
        }

        public IProjectileTrajectory CreateTrajectory()
        {
            if (!WantsBakedTrajectory) return CreateSourceTrajectory();
            // Node overrides can change the inherited shape. Never use a stale table.
            if (!HasCurrentBake) RebakeTrajectory();
            return new BakedProjectileTrajectory(bakedPoints);
        }

        internal IProjectileTrajectory CreateSourceTrajectory()
        {
            switch (EffectiveTrajectory)
            {
                case TrajectoryType.Sine: return new SineProjectileTrajectory(sineAmplitude, sineHalfWaves);
                case TrajectoryType.Waypoints: return new WaypointProjectileTrajectory(pathPoints);
                default: return StraightProjectileTrajectory.Instance;
            }
        }

        // End sweeps at authored waypoints even when a fast shot finishes within a single frame.
        internal float NextSampleProgress(float current)
        {
            if (IsStraight) return 1;
            if (EffectiveTrajectory == TrajectoryType.Sine)
                return Mathf.Min(1, current + .125f / Mathf.Clamp(sineHalfWaves, 1, 16));
            float next = Mathf.Min(1, current + .0625f);
            if (pathPoints != null)
                foreach (var point in pathPoints)
                    if (point.progress > current && point.progress < next) next = point.progress;
            return next;
        }

        public enum HitRecipients { DesignatedTarget, FirstMatchingEntity }
        public HitRecipients hitRecipients;
        public List<string> hitTags = new List<string>();
        public enum TagMatch { Legacy, Any, All, Unrestricted }
        public enum Relation { Any, Enemy, Ally }
        public TagMatch hitTagMode;
        public Relation hitRelation;
        public List<UnitTagQuery> hitTagConditions = new List<UnitTagQuery>();

        public bool MatchesHitFilter(Entity source, Entity candidate) =>
            MatchesHitFilter(candidate, SkillTargetSelection.EnemyTag(source));

        private bool MatchesHitFilter(Entity candidate, string enemy)
        {
            if (candidate == null) return false;
            if (hitTagMode == TagMatch.Legacy) return hitTags != null && candidate.hasMatchingTag(hitTags);
            if (hitRelation != Relation.Any)
            {
                if (enemy == null) return false;
                if (hitRelation == Relation.Enemy ? !candidate.hasMatchingTag(enemy) :
                    SkillTargetSelection.EnemyTag(candidate) != enemy) return false;
            }
            if (hitTagMode == TagMatch.Unrestricted) return true;
            if (hitTagConditions == null || hitTagConditions.Count == 0) return false;
            bool all = hitTagMode == TagMatch.All;
            foreach (var query in hitTagConditions)
            {
                bool matches = query.Matches(candidate);
                if (all && !matches) return false;
                if (!all && matches) return true;
            }
            return all;
        }
        public SkillPrefabBinding prefabBinding, trailBinding, impactBinding;
        public string launchBone, targetBone;
        public Vector3 launchOffset, impactOffset;
        public FlightPath path;
        public float speed = 15f, acceleration, trailSeconds, impactScale = 1f, impactDuration;
        [Min(0)] public float accelerationDelay;
        public float projectileScale = 1f;
        public float trackingTimeout = 10f;
        public Vector3 hitBoxSize = new Vector3(1.3f, 1.3f, 1.3f), hitBoxOffset;
        public LayerMask hitLayers = ~0;

        public float hitBoxStart, hitBoxSeconds;

        public float EffectiveProjectileScale => projectileScale <= 0f ? 1f : Mathf.Max(0.01f, projectileScale);
        public bool HasProjectileScale => Mathf.Abs(EffectiveProjectileScale - 1f) > 1e-4f;
        public Vector3 EffectiveHitBoxSize => HasProjectileScale ? Vector3.Max(Vector3.one * 0.01f, hitBoxSize * EffectiveProjectileScale) : hitBoxSize;
        public Vector3 EffectiveHitBoxOffset => HasProjectileScale ? hitBoxOffset * EffectiveProjectileScale : hitBoxOffset;

        private static Collider[] overlaps = new Collider[16];
        private static RaycastHit[] sweepHits = new RaycastHit[16];

        internal readonly struct HitQuery
        {
            internal readonly PhysicsScene physics;
            private readonly ProjectileSource source;
            private readonly SkillEntityHandle aimed;
            private readonly SkillProjectile projectile;
            private readonly HashSet<ulong> visited;
            internal readonly bool designated;
            private readonly bool enemiesOnly;
            private readonly Predicate<Entity> accepts;
            private readonly string enemyTag;
            private readonly SkillExternalTargetScope externalTargets;

            internal HitQuery(SkillProjectile shot, Entity source, EntityComponent aimActor, PhysicsScene physics, HashSet<ulong> visited = null, bool enemiesOnly = false, Predicate<Entity> accepts = null, SkillExternalTargetScope externalTargets = null)
                : this(shot, new ProjectileSource(source), new SkillEntityHandle(aimActor), physics, visited, enemiesOnly, accepts, externalTargets) { }

            internal HitQuery(SkillProjectile shot, ProjectileSource source, SkillEntityHandle aimed, PhysicsScene physics,
                HashSet<ulong> visited, bool enemiesOnly = false, Predicate<Entity> accepts = null, SkillExternalTargetScope externalTargets = null)
            {
                this.physics = physics;
                this.visited = visited;
                this.accepts = accepts;
                this.source = source;
                this.aimed = aimed;
                this.externalTargets = externalTargets;
                this.enemiesOnly = enemiesOnly || (shot != null && (shot.IsDirectional || shot.pierce) && shot.hitRecipients == HitRecipients.DesignatedTarget);
                enemyTag = source.EnemyTagAtLaunch;
                designated = !this.enemiesOnly && (shot == null || shot.hitRecipients == HitRecipients.DesignatedTarget);
                projectile = shot;
            }

            internal bool AimIsLive => IsLive(aimed.Actor);

            internal EntityComponent Eligible(Collider collider)
            {
                if (!collider || !collider.TryGetComponent<DamageReciever>(out var receiver) ||
                    !receiver.isActiveAndEnabled || !receiver.Enable) return null;
                var actor = receiver.Entity;
                if (!actor || (designated && !aimed.Matches(actor))) return null;
                var entity = actor.mData;
                if (entity == null || (externalTargets != null && !externalTargets.ContainsId(entity.RuntimeId)) ||
                    (visited != null && visited.Contains(entity.RuntimeId)) || (accepts != null && !accepts(entity))) return null;
                if (!designated && (entity.RuntimeId == source.CasterId || enemiesOnly && (enemyTag == null || !entity.hasMatchingTag(enemyTag)))) return null;
                bool legacyFilteredContact = !designated && !enemiesOnly;
                if (projectile != null && (legacyFilteredContact || projectile.hitTagMode != TagMatch.Legacy) &&
                    !projectile.MatchesHitFilter(entity, source.Caster is Entity current ? SkillTargetSelection.EnemyTag(current) : enemyTag)) return null;
                return IsLive(actor) ? actor : null;
            }
        }

        internal static bool IsLive(Entity entity)
        {
            if (entity == null || !entity.AvailableForInteraction) return false;
            return !entity.Attributes.Exists(attribute => attribute.uid == "chp") || entity.GetAttributeFloat("chp") > 0;
        }

        internal static bool IsLive(EntityComponent actor) =>
            actor && actor.isActiveAndEnabled && IsLive(actor.mData);

        internal static bool OverlapsTarget(EntityComponent target, Vector3 center, Quaternion facing, Vector3 size, int layers)
        {
            if (!target) return false;
            var query = new HitQuery(null, null, target, target.gameObject.scene.GetPhysicsScene());
            return Sweep(query, center, center, facing, size, layers, out _);
        }

        internal static EntityComponent Sweep(HitQuery query, Vector3 from, Vector3 to, Quaternion facing, Vector3 size,
            int layers, out float fraction, bool syncTransforms = true)
        {
            fraction = 0;
            if (!query.physics.IsValid() || size.x <= 0 || size.y <= 0 || size.z <= 0) return null;
            if (syncTransforms) Physics.SyncTransforms();
            Vector3 half = size * .5f;
            int count;
            while ((count = query.physics.OverlapBox(from, half, overlaps, facing, layers, QueryTriggerInteraction.Collide)) == overlaps.Length)
                Array.Resize(ref overlaps, overlaps.Length * 2);
            EntityComponent first = null;
            // Initial overlaps all occur at t=0. Break the tie independently of PhysX result order.
            for (int i = 0; i < count; i++)
            {
                var actor = query.Eligible(overlaps[i]);
                if (actor && (!first || actor.GetInstanceID() < first.GetInstanceID())) first = actor;
                overlaps[i] = null;
            }
            if (first) return first;

            Vector3 delta = to - from;
            float distance = delta.magnitude;
            if (distance < .00001f) return null;
            while ((count = query.physics.BoxCast(from, half, delta / distance, sweepHits, facing, distance, layers,
                QueryTriggerInteraction.Collide)) == sweepHits.Length) Array.Resize(ref sweepHits, sweepHits.Length * 2);
            float nearest = float.PositiveInfinity;
            for (int i = 0; i < count; i++)
            {
                var hit = sweepHits[i];
                if (hit.distance > nearest) continue;
                var actor = query.Eligible(hit.collider);
                if (!actor || (hit.distance == nearest && first && first.GetInstanceID() <= actor.GetInstanceID())) continue;
                first = actor;
                nearest = hit.distance;
            }
            if (first) fraction = Mathf.Clamp01(nearest / distance);
            return first;
        }

        internal EntityComponent Contact(HitQuery query, Vector3 from, Vector3 to, Quaternion facing, float start, float end,
            out Vector3 point) => Contact(query, from, to, facing, start, end, out point, out _);

        internal EntityComponent Contact(HitQuery query, Vector3 from, Vector3 to, Quaternion facing, float start, float end,
            out Vector3 point, out float time, bool syncTransforms = true)
        {
            point = to;
            time = end;
            float opens = Mathf.Max(start, hitBoxStart);
            float closes = hitBoxSeconds > 0 ? Mathf.Min(end, hitBoxStart + hitBoxSeconds) : end;
            if (closes < opens) return null;
            float duration = end - start;
            var a = Vector3.Lerp(from, to, duration > 0 ? (opens - start) / duration : 0);
            var b = Vector3.Lerp(from, to, duration > 0 ? (closes - start) / duration : 1);
            Vector3 offset = facing * EffectiveHitBoxOffset;
            var actor = Sweep(query, a + offset, b + offset, facing, EffectiveHitBoxSize, hitLayers, out var fraction, syncTransforms);
            if (!actor) return null;
            point = Vector3.Lerp(a, b, fraction);
            time = Mathf.Lerp(opens, closes, fraction);
            return actor;
        }

        [Flags]
        public enum Field : long
        {
            None = 0,
            Prefab = 1 << 0,
            Trail = 1 << 1,
            TrailSeconds = 1 << 2,
            LaunchBone = 1 << 3,
            LaunchOffset = 1 << 4,
            TargetBone = 1 << 5,
            ImpactOffset = 1 << 6,
            Path = 1 << 7,
            Speed = 1 << 8,
            Acceleration = 1 << 9,
            TrackingTimeout = 1 << 10,
            HitRecipients = 1 << 11,
            HitTags = 1 << 12,
            HitBoxSize = 1 << 13,
            HitBoxStart = 1 << 14,
            HitBoxSeconds = 1 << 15,
            HitBoxOffset = 1 << 16,
            HitLayers = 1 << 17,
            Impact = 1 << 18,
            ImpactScale = 1 << 19,
            Trajectory = 1 << 20,
            ProgressMode = 1 << 21,
            FlightSeconds = 1 << 22,
            SineAmplitude = 1 << 23,
            SineHalfWaves = 1 << 24,
            PathPoints = 1 << 25,
            LaunchDirection = 1 << 29,
            MaxDistance = 1 << 30,
            Pierce = 1L << 32,
            MaxHitActors = 1L << 33,
            RepeatHits = 1L << 34,
            RepeatInterval = 1L << 35,
            HitsPerActor = 1L << 36,
            ImpactDuration = 1L << 39,
            OrbitRadius = 1L << 40,
            OrbitAngularSpeed = 1L << 41,
            OrbitStartAngle = 1L << 42,
            OrbitSpeedVariable = 1L << 43,
            LaunchOffsetSpace = 1L << 44,
            LaunchOffsetPivot = 1L << 45,
            LaunchOffsetRotation = 1L << 46,
            LaunchAngles = 1L << 47,
            TrajectoryRoll = 1L << 48,
            InheritSocketRoll = 1L << 49,
            PathFacing = 1L << 50,
            VisualRotation = 1L << 51,
            SyncVisualRoll = 1L << 52,
            OrbitPlaneAngles = 1L << 53,
            ProjectileScale = 1L << 54,
            AccelerationDelay = 1L << 55,
            TrajectoryBake = 1L << 56,
        }

        public SkillProjectile WithOverrides(Action node)
        {
            var result = Copy();
            if (node.projectileOverrides != null)
                result.CopyFieldsFrom(node.projectileOverrides, node.projectileOverrideFields);
            result.speed = LaunchSpeed(node);
            return result;
        }

        internal void CopyFieldsFrom(SkillProjectile source, Field fields)
        {
            if ((fields & Field.LaunchDirection) != 0) launchDirection = source.launchDirection;
            if ((fields & Field.Pierce) != 0) pierce = source.pierce;
            if ((fields & Field.MaxHitActors) != 0) maxHitActors = source.maxHitActors;
            if ((fields & Field.RepeatHits) != 0) repeatHits = source.repeatHits;
            if ((fields & Field.RepeatInterval) != 0) repeatInterval = source.repeatInterval;
            if ((fields & Field.HitsPerActor) != 0) hitsPerActor = source.hitsPerActor;
            if ((fields & Field.MaxDistance) != 0) maxDistance = source.maxDistance;
            if ((fields & Field.Trajectory) != 0) trajectory = source.trajectory;
            if ((fields & Field.ProgressMode) != 0) progressMode = source.progressMode;
            if ((fields & Field.FlightSeconds) != 0) flightSeconds = source.flightSeconds;
            if ((fields & Field.SineAmplitude) != 0) sineAmplitude = source.sineAmplitude;
            if ((fields & Field.SineHalfWaves) != 0) sineHalfWaves = source.sineHalfWaves;
            if ((fields & Field.PathPoints) != 0) pathPoints = source.CopyPathPoints();
            if ((fields & Field.TrajectoryBake) != 0)
            {
                bakeTrajectory = source.bakeTrajectory;
                bakeTolerance = source.bakeTolerance;
                bakedShape = source.bakedShape;
                // Immutable after baking. Rebaking replaces the array, including on per-shot copies.
                bakedPoints = source.bakedPoints;
            }
            if ((fields & Field.Prefab) != 0) prefabBinding = source.prefabBinding?.Copy();
            if ((fields & Field.Trail) != 0) trailBinding = source.trailBinding?.Copy();
            if ((fields & Field.TrailSeconds) != 0) trailSeconds = source.trailSeconds;
            if ((fields & Field.LaunchBone) != 0) launchBone = source.launchBone;
            if ((fields & Field.LaunchOffset) != 0) launchOffset = source.launchOffset;
            if ((fields & Field.TargetBone) != 0) targetBone = source.targetBone;
            if ((fields & Field.ImpactOffset) != 0) impactOffset = source.impactOffset;
            if ((fields & Field.Path) != 0) path = source.path;
            if ((fields & Field.Speed) != 0) speed = source.speed;
            if ((fields & Field.Acceleration) != 0) acceleration = source.acceleration;
            if ((fields & Field.AccelerationDelay) != 0) accelerationDelay = source.accelerationDelay;
            if ((fields & Field.TrackingTimeout) != 0) trackingTimeout = source.trackingTimeout;
            if ((fields & Field.HitRecipients) != 0) hitRecipients = source.hitRecipients;
            if ((fields & Field.HitTags) != 0) CopyHitTags(source);
            if ((fields & Field.HitBoxSize) != 0) hitBoxSize = source.hitBoxSize;
            if ((fields & Field.HitBoxStart) != 0) hitBoxStart = source.hitBoxStart;
            if ((fields & Field.HitBoxSeconds) != 0) hitBoxSeconds = source.hitBoxSeconds;
            if ((fields & Field.HitBoxOffset) != 0) hitBoxOffset = source.hitBoxOffset;
            if ((fields & Field.HitLayers) != 0) hitLayers = source.hitLayers;
            if ((fields & Field.Impact) != 0)
            {
                if (!SkillPrefabBinding.Same(impactBinding, source.impactBinding) && (fields & Field.ImpactDuration) == 0)
                    impactDuration = 0f;
                impactBinding = source.impactBinding?.Copy();
            }
            if ((fields & Field.ImpactScale) != 0) impactScale = source.impactScale;
            if ((fields & Field.ImpactDuration) != 0) impactDuration = source.impactDuration;
            if ((fields & Field.OrbitRadius) != 0) orbitRadius = source.orbitRadius;
            if ((fields & Field.OrbitAngularSpeed) != 0) orbitAngularSpeed = source.orbitAngularSpeed;
            if ((fields & Field.OrbitStartAngle) != 0) orbitStartAngle = source.orbitStartAngle;
            if ((fields & Field.OrbitSpeedVariable) != 0) orbitSpeedVariableUid = source.orbitSpeedVariableUid ?? "";
            if ((fields & Field.LaunchOffsetSpace) != 0) launchOffsetSpace = source.launchOffsetSpace;
            if ((fields & Field.LaunchOffsetPivot) != 0) launchOffsetPivot = source.launchOffsetPivot;
            if ((fields & Field.LaunchOffsetRotation) != 0) launchOffsetRotation = source.launchOffsetRotation;
            if ((fields & Field.LaunchAngles) != 0) launchAngles = source.launchAngles;
            if ((fields & Field.TrajectoryRoll) != 0) trajectoryRoll = source.trajectoryRoll;
            if ((fields & Field.InheritSocketRoll) != 0) inheritSocketRoll = source.inheritSocketRoll;
            if ((fields & Field.PathFacing) != 0) pathFacing = source.pathFacing;
            if ((fields & Field.VisualRotation) != 0) visualRotation = source.visualRotation;
            if ((fields & Field.SyncVisualRoll) != 0) syncVisualWithTrajectoryRoll = source.syncVisualWithTrajectoryRoll;
            if ((fields & Field.OrbitPlaneAngles) != 0) orbitPlaneAngles = source.orbitPlaneAngles;
            if ((fields & Field.ProjectileScale) != 0) projectileScale = source.EffectiveProjectileScale;
        }

        public float LaunchSpeed(Action node) =>
            (node.projectileOverrideFields & Field.Speed) != 0 && node.projectileOverrides != null
                ? node.projectileOverrides.speed : node.projectileSpeedOverride > 0 ? node.projectileSpeedOverride : speed;

        private List<ProjectilePathPoint> CopyPathPoints() => pathPoints == null
            ? new List<ProjectilePathPoint>() : new List<ProjectilePathPoint>(pathPoints);

        public SkillProjectile Copy()
        {
            var copy = (SkillProjectile)MemberwiseClone();
            if (copy.projectileScale <= 0f) copy.projectileScale = 1f;
            copy.prefabBinding = prefabBinding?.Copy();
            copy.trailBinding = trailBinding?.Copy();
            copy.impactBinding = impactBinding?.Copy();
            copy.pathPoints = CopyPathPoints();
            copy.CopyHitTags(this);
            return copy;
        }

        private void CopyHitTags(SkillProjectile source)
        {
            hitTagMode = source.hitTagMode;
            hitRelation = source.hitRelation;
            hitTags = source.hitTags == null ? new List<string>() : new List<string>(source.hitTags);
            hitTagConditions = source.hitTagConditions == null ? new List<UnitTagQuery>() : new List<UnitTagQuery>(source.hitTagConditions);
        }

        public static bool IsLaunch(Action node) => node.ClassName == "Projectile" ||
            (node.ClassName == "OriginalSkillVisual" && node.IntValues.Count > 0 && node.IntValues[0] == 3);

        public static bool IsImpactLaunch(Action node) =>
            (node.ClassName == "SkillImpact" || node.ClassName == "FormulaImpact") &&
            node.IntValues.Count > 0 && node.IntValues[0] == (int)SkillPlayback.Style.Projectile;

        public static bool DirectionalFor(Action node) =>
            (node.OverridesProjectileField(Field.LaunchDirection) ? node.projectileOverrides : node.projectileSnap ? node.projectileSnap.settings : null)?.IsDirectional == true;

        public static bool OrbitFor(Action node) =>
            (node.OverridesProjectileField(Field.LaunchDirection) ? node.projectileOverrides : node.projectileSnap ? node.projectileSnap.settings : null)?.IsOrbit == true;

        public static bool PiercesFor(Action node) =>
            (node.OverridesProjectileField(Field.Pierce) ? node.projectileOverrides : node.projectileSnap?.settings)?.pierce == true;

        internal static bool CanFindOwnTarget(Action node) =>
            DirectionalFor(node) || node.ActiveAimRule || node.castTargetIndex > 0;

        public static SkillProjectile For(Action node, GraphObject skill)
        {
            if (node.projectileSnap && node.projectileSnap.settings != null) return node.projectileSnap.settings;
            if (node.projectile != null) return node.projectile;
            if (node.ClassName == "OriginalSkillVisual" && skill is OriginalSkillGraph original)
                return new SkillProjectile {
                    prefabBinding = original.projectileBinding?.Copy(),
                    trailBinding = original.tailBinding?.Copy(),
                    impactBinding = original.impactBinding?.Copy(),
                    impactDuration = original.impactDuration,
                    launchBone = original.projectileBone, launchOffset = original.launchOffset, impactOffset = original.impactOffset,
                    speed = original.projectileSpeed, acceleration = original.projectileAcceleration,
                    trailSeconds = original.tailSeconds, impactScale = original.impactScale
                };
            return new SkillProjectile();
        }
    }
}
