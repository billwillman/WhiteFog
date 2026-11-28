using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SoftKitty
{
    [UnityEngine.Scripting.Preserve]
    public sealed class ProjectileAction : Action
    {
        public ProjectileAction() { }
        private ProjectileAction(Action data) : base(data) { }
        [UnityEngine.Scripting.Preserve]
        public ProjectileAction InitAction(Action data) => new ProjectileAction(data);

        public override void Run(GraphInstance instance, GraphRuntimeState state) => Schedule(this, instance, state);

        internal static void Schedule(Action node, GraphInstance instance, GraphRuntimeState state)
        {
            var source = SkillPlayback.ReadEntity(node, 1, state);
            var target = SkillPlayback.ReadEntity(node, 2, state);
            if (source == null || (target == null && !SkillProjectile.CanFindOwnTarget(node))) return;
            var host = SkillPlayback.On(instance);
            var fallback = host.OriginalProjectileImpact;
            state.NodeStates[node.NodeIndex].lastBool = true;
            uint ordinal = 0;
            host.ScheduleReleases(state, source, node.WaitTime, FormulaImpactAction.SegmentCount(node), node.Interval, () =>
            {
                var release = state.ForRelease(node.Uid, ordinal++);
                if (node.ConditionsMet(ref release)) Launch(node, instance, release, source, target, fallback);
            });
        }

        public override void Execute(GraphRuntimeState state) => LaunchNow(this, state);

        internal static void LaunchNow(Action node, GraphRuntimeState state)
        {
            var instance = state.RootState.RootInstance.GetComponent<GraphInstance>();
            Launch(node, instance, state, SkillPlayback.ReadEntity(node, 1, state), SkillPlayback.ReadEntity(node, 2, state),
                SkillPlayback.On(instance).OriginalProjectileImpact);
        }

        private static void Launch(Action node, GraphInstance instance, GraphRuntimeState state, Entity source, Entity target,
            System.Action<Entity, Entity> fallback)
        {
            var caster = SkillPlayback.FindActor(source);
            var victim = ResolveAim(node, state, source, target, out var flightTargets);
            if (!caster || (!SkillProjectile.DirectionalFor(node) && !SkillProjectile.IsLive(victim))) return;
            var host = SkillPlayback.On(instance).ProjectileHost();
            var skill = instance.mGraph;
            state.BeginTracedFlight(node.Uid);
            StartFlight(node, skill, host, state, caster, victim, flightTargets, fallback, null);
        }

        internal static void LaunchImpact(Action node, GraphObject skill, SkillPlayback host, GraphRuntimeState state,
            Entity source, Entity target, System.Action<Entity, Vector3> settle)
        {
            if (!node.projectileSnap || node.projectileSnap.settings == null) return;
            var caster = SkillPlayback.FindActor(source);
            var victim = ResolveAim(node, state, source, target, out var flightTargets);
            if (!caster || (!SkillProjectile.DirectionalFor(node) && !SkillProjectile.IsLive(victim))) return;
            var origin = SkillPlayback.Position(source, caster);
            if (victim && node.FloatValues[0] > 0 && Vector3.Distance(origin, SkillPlayback.Position(victim.mData, victim)) > node.FloatValues[0])
            {
                if (node.BoolValues[0]) host.Signal(caster, origin, "超出射程", .35f, Color.gray);
                return;
            }
            StartFlight(node, skill, host, state, caster, victim, flightTargets, null, settle);
        }

        private static EntityComponent ResolveAim(Action node, GraphRuntimeState state, Entity source, Entity target, out IReadOnlyList<Entity> flightTargets)
        {
            if (SkillProjectile.DirectionalFor(node))
            {
                flightTargets = null;
                return null;
            }
            var config = node.OverridesProjectileField(SkillProjectile.Field.CastTargetIndex)
                ? node.projectileOverrides : node.projectileSnap ? node.projectileSnap.settings : null;
            int index = config?.castTargetIndex ?? 0;
            flightTargets = state.orderedTargets;
            var conditions = SkillProjectile.AimConditionsFor(node);
            var matches = CompileAimConditions(conditions, source, state);
            var asset = SkillProjectile.AimRuleFor(node);
            if (asset)
            {
                flightTargets = asset.settings?.PickForProjectile(source, state, matches);
                int slot = Mathf.Max(1, index) - 1;
                return flightTargets != null && slot < flightTargets.Count ? SkillPlayback.FindActor(flightTargets[slot]) : null;
            }
            if (index > 0 && flightTargets != null)
                target = index <= flightTargets.Count ? flightTargets[index - 1] : null;
            else if (index > 1)
                target = null;
            if (target == null || matches == null) return SkillPlayback.FindActor(target);

            // A wired aim can sit outside the cast roster. Check it as well, while preserving the original continuation order.
            var candidates = flightTargets == null ? new List<Entity>() : new List<Entity>(flightTargets);
            if (!candidates.Contains(target)) candidates.Add(target);
            state.orderedTargets = candidates;
            var sameOrder = new SkillTargetSelection { maxTargets = int.MaxValue, filters = new List<TargetFilter>() };
            var eligible = sameOrder.PickForProjectile(source, state, matches);
            if (!eligible.Contains(target)) return null;
            if (flightTargets != null)
            {
                var remaining = new List<Entity>(flightTargets);
                remaining.RemoveAll(candidate => !eligible.Contains(candidate));
                flightTargets = remaining;
            }
            return SkillPlayback.FindActor(target);
        }

        private static System.Predicate<TargetCandidate> CompileAimConditions(List<SkillProjectile.AimCondition> conditions,
            Entity source, GraphRuntimeState state)
        {
            if (conditions == null || conditions.Count == 0) return null;
            var filters = new List<TargetFilter>();
            HashSet<Entity> allowed = null;
            foreach (var condition in conditions)
            {
                if (!condition.useAsset)
                {
                    filters.Add(condition.Filter());
                    continue;
                }
                if (!condition.asset || condition.asset.settings == null) return _ => false;
                var chosen = condition.asset.settings.PickForProjectile(source, state);
                if (allowed == null) allowed = new HashSet<Entity>(chosen);
                else allowed.IntersectWith(chosen);
                if (allowed.Count == 0) return _ => false;
            }
            return candidate =>
            {
                if (allowed != null && !allowed.Contains(candidate.Actor.mData)) return false;
                foreach (var filter in filters)
                    if (filter == null || !filter.Matches(candidate)) return false;
                return true;
            };
        }

        private static void StartFlight(Action node, GraphObject skill, SkillPlayback host, GraphRuntimeState state,
            EntityComponent caster, EntityComponent victim, IReadOnlyList<Entity> flightTargets, System.Action<Entity, Entity> fallback, System.Action<Entity, Vector3> settle)
        {
            if (!node.projectileSnap || node.projectileSnap.settings == null) return;
            var actions = BuildContactHandler(node, skill, host, state, caster.mData, fallback);
            var shot = node.projectileSnap.settings.WithOverrides(node);
            if (shot.IsDirectional && SkillProjectile.IsImpactLaunch(node) && node.FloatValues[0] > 0)
                shot.maxDistance = Mathf.Min(shot.maxDistance, node.FloatValues[0]);
            host.Schedule(Fly(shot, caster, victim, flightTargets, state.castProjectileHits, (hit, point, contact) =>
            {
                state.trace?.Add(SkillCastTrace.Event.Contact, node.Uid, hit, state, via: contact.ArrivedVia, viaTrigger: contact.ArrivedViaTrigger);
                settle?.Invoke(hit, point);
                actions?.Invoke(hit, point, contact);
            }));
        }

        internal static System.Action<Entity, Vector3> ContactHandler(Action node, GraphObject skill, SkillPlayback host,
            GraphRuntimeState state, Entity source, System.Action<Entity, Entity> fallback, bool effectContact = false)
        {
            var notify = BuildContactHandler(node, skill, host, state, source, fallback);
            if (effectContact && state.trace != null)
                return (target, point) =>
                {
                    state.trace.Add(SkillCastTrace.Event.Contact, node.Uid, target, state);
                    notify?.Invoke(target, point, null);
                };
            if (notify == null) return null;
            return (target, point) => notify(target, point, null);
        }

        internal static System.Action<Entity, Vector3, ProjectileContact> BuildContactHandler(Action node, GraphObject skill,
            SkillPlayback host, GraphRuntimeState state, Entity source, System.Action<Entity, Entity> fallback)
        {
            var output = node.outputPort.Count > 0 ? node.outputPort[0] : null;
            if (output == null || output.connectedNodes.Count == 0)
            {
                if (fallback == null) return null;
                if (state.trace == null) return (struck, point, contact) => fallback(source, struck);
                return (struck, point, contact) =>
                {
                    float before = struck.GetAttributeFloat("chp");
                    fallback(source, struck);
                    state.TraceLoss(node.Uid, struck, before);
                };
            }
            var flightState = state.ForCast(null);
            flightState.EnsureCasterSnapshot(source);
            var handlers = (HandlerRuntimeState[])state.HandlerStates.Clone();
            return (struck, point, contact) =>
            {
                MovementSpeedBuff.Observe(struck);
                var arrival = flightState.ForCast(null);
                arrival.HandlerStates = (HandlerRuntimeState[])handlers.Clone();
                arrival.projectileContact = true;
                arrival.projectileHit = contact;
                if (arrival.trace != null && arrival.traceOwner == null) arrival.traceTrigger = node.Uid;
                arrival.selectedTarget = null;
                GraphInstance.RunOnProjectileHit(skill, output, arrival, host.gameObject, point, source, struck);
            };
        }

        // Distance along the launch-to-aim axis is (v0 + a*t) * t.
        // Limit the final sweep to the time when the projectile reaches the aim point.
        private static float SampleFromLaunch(SkillProjectile shot, float elapsed, float axisLength, ref float dt)
        {
            float time = elapsed + dt;
            float displacement = (shot.speed + shot.acceleration * time) * time;
            if (displacement < axisLength) return displacement / axisLength;

            float endRate = Mathf.Sqrt(Mathf.Max(0, shot.speed * shot.speed + 4 * shot.acceleration * axisLength));
            float arrivalTime = axisLength <= 0 ? 0 : 2 * axisLength / (shot.speed + endRate);
            dt = Mathf.Clamp(arrivalTime - elapsed, 0, dt);
            return 1;
        }

        private static IEnumerator Fly(SkillProjectile shot, EntityComponent caster, EntityComponent victim,
            IReadOnlyList<Entity> targets, HashSet<Entity> castHits, System.Action<Entity, Vector3, ProjectileContact> impact)
        {
            var source = caster.mData;
            var physics = caster.gameObject.scene.GetPhysicsScene();
            int cursor = 0;
            while (targets != null && cursor < targets.Count && targets[cursor] != victim.mData) cursor++;
            var visited = new HashSet<Entity>();
            ProjectileContact previousLeg = null;
            var muzzle = string.IsNullOrEmpty(shot.launchBone) ? OriginalSkillVisualAction.ActorRoot(caster.transform)
                : OriginalSkillVisualAction.Anchor(caster, shot.launchBone);
            var hit = shot.IsDirectional ? null : string.IsNullOrEmpty(shot.targetBone) ? OriginalSkillVisualAction.ActorRoot(victim.transform)
                : OriginalSkillVisualAction.Anchor(victim, shot.targetBone);
            Vector3 point = muzzle.position + caster.transform.rotation * shot.launchOffset;
            Vector3 forward = shot.launchDirection == SkillProjectile.LaunchDirection.MuzzleForward ? muzzle.forward : caster.transform.forward;
            if (shot.IsDirectional && shot.maxDistance <= 0) yield break;
            Vector3 end = shot.IsDirectional ? point + forward * shot.maxDistance : hit.position + victim.transform.rotation * shot.impactOffset;
            var delta = end - point;
            var facing = delta.sqrMagnitude > .000001f ? Quaternion.LookRotation(delta) : caster.transform.rotation;
            var bolt = OriginalSkillVisualAction.Spawn(shot.prefab, point, facing, null, false);
            var trail = OriginalSkillVisualAction.Spawn(shot.trail, point, facing, null, false);
            bool tracking = !shot.IsDirectional && shot.EffectiveAim == SkillProjectile.FlightPath.FollowTarget;
            var trajectory = shot.IsDirectional ? StraightProjectileTrajectory.Instance : shot.CreateTrajectory();
            var launchFacing = caster.transform.rotation;
            bool fromLaunch = !shot.IsDirectional && shot.UsesLaunchDisplacement;
            bool timed = !fromLaunch && shot.progressMode == SkillProjectile.ProgressMode.Duration;
            bool straight = shot.IsDirectional || shot.IsStraight;
            float duration = Mathf.Max(.001f, shot.flightSeconds);
            // A negative coefficient ends this forward leg at its maximum displacement.
            float stopTime = fromLaunch && shot.acceleration < 0 ? -shot.speed / (2 * shot.acceleration) : float.PositiveInfinity;
            bool canStartFromRest = fromLaunch && shot.speed == 0 && shot.acceleration > 0;
            bool pursue = !fromLaunch && !timed && straight;
            try
            {
                while (true)
                {
                    var query = new SkillProjectile.HitQuery(shot, source, victim, physics, visited);
                    var origin = point;
                    float referenceDistance = Vector3.Distance(origin, end);
                    float progress = 0, elapsed = 0, speed = shot.speed;
                    bool instant = !timed && !fromLaunch && speed <= 0;
                    var contact = shot.Contact(query, point, instant ? end : point, facing, 0, 0, out var contactPoint);
                    while (!contact && !instant && progress < 1 && elapsed < stopTime && (timed || speed > 0 || canStartFromRest))
                    {
                        yield return null;
                        bool aimIsLive = query.AimIsLive;
                        if (query.designated && !aimIsLive) break;
                        if (tracking && aimIsLive && hit) end = hit.position + victim.transform.rotation * shot.impactOffset;
                        float remaining = Time.deltaTime;
                        if (tracking) remaining = Mathf.Min(remaining, Mathf.Max(0, shot.trackingTimeout - elapsed));
                        var context = new ProjectilePathContext(origin, end, launchFacing);
                        if (fromLaunch)
                        {
                            referenceDistance = Vector3.Distance(origin, end);
                            remaining = Mathf.Min(remaining, stopTime - elapsed);
                        }
                        while (remaining > 0 && progress < 1 && !contact && (timed || speed > 0 || canStartFromRest))
                        {
                            float sampleEnd = straight ? 1 : shot.NextSampleProgress(progress);
                            float dt = straight ? remaining : Mathf.Min(remaining, 1f / 120f);
                            float nextProgress;
                            if (fromLaunch)
                                nextProgress = SampleFromLaunch(shot, elapsed, referenceDistance, ref dt);
                            else if (timed)
                            {
                                float toSample = duration * (sampleEnd - progress);
                                nextProgress = dt >= toSample ? sampleEnd : progress + dt / duration;
                                dt = Mathf.Min(dt, toSample);
                            }
                            else
                            {
                                float distance = pursue ? Vector3.Distance(point, end) : referenceDistance * (sampleEnd - progress);
                                if (shot.acceleration < 0) dt = Mathf.Min(dt, speed / -shot.acceleration);
                                float step = dt * (speed + .5f * shot.acceleration * dt);
                                if (step >= distance)
                                {
                                    dt = distance <= 0 ? 0 : 2 * distance / (speed + Mathf.Sqrt(Mathf.Max(0, speed * speed + 2 * shot.acceleration * distance)));
                                    nextProgress = sampleEnd;
                                }
                                else nextProgress = pursue ? step / distance : progress + step / referenceDistance;
                            }
                            if (nextProgress >= .999999f) nextProgress = 1;
                            var segment = pursue ? new ProjectilePathContext(point, end, launchFacing) : context;
                            var next = trajectory.EvaluatePosition(segment, nextProgress);
                            var direction = fromLaunch ? next - point : end - point;
                            if (direction.sqrMagnitude > .000001f) facing = Quaternion.LookRotation(direction);
                            contact = shot.Contact(query, point, next, facing, elapsed, elapsed + dt, out contactPoint);
                            point = contact ? contactPoint : next;
                            elapsed += dt;
                            remaining -= dt;
                            progress = pursue && nextProgress < 1 ? 0 : nextProgress;
                            speed = Mathf.Max(0, speed + shot.acceleration * dt);
                        }
                        if (bolt) bolt.transform.SetPositionAndRotation(point, facing);
                        if (trail) trail.transform.SetPositionAndRotation(point, facing);
                        if (tracking && elapsed >= shot.trackingTimeout - .000001f) break;
                    }
                    if (!contact) break;
                    point = contactPoint;
                    if (bolt) bolt.transform.SetPositionAndRotation(point, facing);
                    if (trail) trail.transform.SetPositionAndRotation(point, facing);
                    var effect = OriginalSkillVisualAction.Spawn(shot.impact, point, Quaternion.identity);
                    if (effect) effect.transform.localScale *= shot.impactScale;
                    visited.Add(contact.mData);
                    castHits?.Add(contact.mData);
                    Entity nextTarget = targets != null && ++cursor < targets.Count ? targets[cursor] : null;
                    var hitContext = new ProjectileContact(nextTarget, visited, targets);
                    var completedLeg = contact == victim ? previousLeg : null;
                    hitContext.ArrivedVia = completedLeg?.RedirectNode;
                    hitContext.ArrivedViaTrigger = completedLeg?.RedirectTrigger;
                    var arrival = completedLeg?.OnNextHit;
                    var nested = arrival == null ? null : new ProjectileContact(nextTarget, visited, targets);
                    impact?.Invoke(contact.mData, point, hitContext);
                    if (shot.IsDirectional) break;
                    arrival?.Invoke(contact.mData, point, nested);
                    // A redirect authored on this leg takes precedence over the common on-hit redirect.
                    while (nested != null && nested.Waiting) yield return null;
                    previousLeg = nested != null && nested.TakeTarget() ? nested : hitContext;
                    while (previousLeg.Waiting) yield return null;
                    victim = previousLeg.TakeTarget();
                    if (!victim) break;
                    cursor = 0;
                    while (targets != null && cursor < targets.Count && targets[cursor] != victim.mData) cursor++;
                    hit = string.IsNullOrEmpty(shot.targetBone) ? OriginalSkillVisualAction.ActorRoot(victim.transform)
                        : OriginalSkillVisualAction.Anchor(victim, shot.targetBone);
                    end = hit.position + victim.transform.rotation * shot.impactOffset;
                    if ((end - point).sqrMagnitude > .000001f) facing = Quaternion.LookRotation(end - point);
                }
                if (trail)
                {
                    trail.transform.position = point;
                    foreach (var particles in trail.GetComponentsInChildren<ParticleSystem>(true))
                        particles.Stop(false, ParticleSystemStopBehavior.StopEmitting);
                    Object.Destroy(trail, shot.trailSeconds);
                    trail = null;
                }
            }
            finally
            {
                if (bolt) Object.Destroy(bolt);
                if (trail) Object.Destroy(trail);
            }
        }
    }
}
