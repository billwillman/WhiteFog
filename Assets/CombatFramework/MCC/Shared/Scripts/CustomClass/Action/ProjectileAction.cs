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

        private static bool UsesSampledDestination(Action node, in GraphRuntimeState state) =>
            state.sampledPoint.hasValue &&
            (node.sampledPointUsage == SampledPointUsageMode.FlyToSampledPoint ||
             node.sampledPointUsage == SampledPointUsageMode.DropFromAboveSampledPoint);

        internal static void Schedule(Action node, GraphInstance instance, GraphRuntimeState state)
        {
            if (state.sampledPoint.hasValue && node.samplePointFilterMode != SamplePointFilterMode.EveryPoint &&
                !SampleAreaPointsAction.MatchesPointFilter(node, state.sampledPoint.index, state.sampledPoint.count))
                return;
            var source = SkillPlayback.ReadEntity(node, 1, state);
            var target = SkillPlayback.ReadEntity(node, 2, state);
            if (source == null || (target == null && !SkillProjectile.CanFindOwnTarget(node) && !UsesSampledDestination(node, in state))) return;
            var host = SkillPlayback.On(instance);
            var fallback = host.OriginalProjectileImpact;
            state.NodeStates[node.NodeIndex].lastBool = true;
            var dealer = new ProjectileSource(source);
            var aim = new SkillEntityHandle(target);
            uint ordinal = 0;
            host.ScheduleReleases(state, source, node.WaitTime, FormulaImpactAction.SegmentCount(node), node.Interval, () =>
            {
                var release = state.ForRelease(node.Uid, ordinal++);
                if (node.ConditionsMet(ref release)) Launch(node, instance, release, dealer.Caster, aim.Value, fallback);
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
            bool toSampled = UsesSampledDestination(node, in state);
            IReadOnlyList<Entity> targets = null;
            var victim = toSampled ? null : ResolveAim(node, state, source, target, out targets);
            if (!caster || (!toSampled && !SkillProjectile.DirectionalFor(node) && !SkillProjectile.IsLive(victim))) return;
            var host = SkillPlayback.On(instance).ProjectileHost();
            var skill = instance.mGraph;
            state.BeginTracedFlight(node.Uid);
            StartFlight(node, skill, host, state, caster, victim, targets, fallback, null);
        }

        internal static void LaunchImpact(Action node, GraphObject skill, SkillPlayback host, GraphRuntimeState state,
            Entity source, Entity target, System.Action<Entity, Vector3, ProjectileContact> settle)
        {
            if (!node.projectileSnap || node.projectileSnap.settings == null) return;
            var caster = SkillPlayback.FindActor(source);
            bool toSampled = UsesSampledDestination(node, in state);
            IReadOnlyList<Entity> targets = null;
            var victim = toSampled ? null : ResolveAim(node, state, source, target, out targets);
            if (!caster || (!toSampled && !SkillProjectile.DirectionalFor(node) && !SkillProjectile.IsLive(victim))) return;
            var origin = SkillPlayback.Position(source, caster);
            if (victim && node.FloatValues[0] > 0 && Vector3.Distance(origin, SkillPlayback.Position(victim.mData, victim)) > node.FloatValues[0])
            {
                if (node.BoolValues[0]) host.Signal(caster, origin, "超出射程", .35f, Color.gray);
                return;
            }
            // A formula launch creates a single projectile; its damage segments are settled downstream.
            state.releaseOrdinal = 0;
            StartFlight(node, skill, host, state, caster, victim, targets, null, settle);
        }

        private static EntityComponent ResolveAim(Action node, GraphRuntimeState state, Entity source, Entity target, out IReadOnlyList<Entity> flightTargets)
        {
            if (SkillProjectile.DirectionalFor(node))
            {
                flightTargets = null;
                return null;
            }
            int index = node.castTargetIndex;
            flightTargets = state.orderedTargets;
            var conditions = node.aimConditions;
            var matches = CompileAimConditions(conditions, source, state);
            if (node.useAimRule)
            {
                var asset = node.ActiveAimRule;
                flightTargets = asset ? asset.settings?.PickForProjectile(source, state, matches) : null;
                return SkillPlayback.FindActor(RosterTarget(flightTargets, Mathf.Max(1, index), node, state));
            }
            if (index > 0 && flightTargets != null)
                target = RosterTarget(flightTargets, index, node, state);
            else if (index > 1)
                target = null;
            else if (index <= 0 && target != null)
            {
                // MCC can resolve an unknown UID to entity ID zero. An explicit aim must match its binding.
                var input = node.inputPort[2].connectedNodes;
                if (input.Count == 1 && input[0] is EntityClass binding && binding.Type == EntityType.Specified && binding.EntityUid != target.uid)
                    return null;
            }
            if (target == null || matches == null) return SkillPlayback.FindActor(target);

            // A wired aim can sit outside the cast roster. Check it as well, while preserving the original continuation order.
            var candidates = flightTargets == null ? new List<Entity>() : new List<Entity>(flightTargets);
            if (!candidates.Contains(target)) candidates.Add(target);
            state.orderedTargets = SkillTargetRoster.Capture(candidates);
            var sameOrder = new SkillTargetSelection { maxTargets = int.MaxValue, filters = new List<TargetFilter>() };
            var eligible = sameOrder.PickForProjectile(source, state, matches);
            if (!eligible.Contains(target)) return null;
            if (flightTargets != null)
            {
                var remaining = new List<Entity>(flightTargets);
                for (int i = remaining.Count - 1; i >= 0; --i)
                    if (!eligible.Contains(remaining[i])) remaining.RemoveAt(i);
                flightTargets = remaining;
            }
            return SkillPlayback.FindActor(target);
        }

        private static Entity RosterTarget(IReadOnlyList<Entity> targets, int ordinal, Action node, GraphRuntimeState state)
        {
            if (targets == null || targets.Count == 0) return null;
            int index = ordinal - 1;
            if (index < targets.Count) return targets[index];
            return node.rosterShortfall switch
            {
                Action.RosterShortfall.Cycle => targets[index % targets.Count],
                Action.RosterShortfall.Last => targets[targets.Count - 1],
                Action.RosterShortfall.Random => targets[state.EventKey.With("projectileAimOverflow").With(node.Uid).Index(targets.Count)],
                _ => null
            };
        }

        private static System.Predicate<TargetCandidate> CompileAimConditions(List<Action.AimCondition> conditions,
            Entity source, GraphRuntimeState state)
        {
            if (conditions == null || conditions.Count == 0) return null;
            var filters = new List<TargetFilter>();
            HashSet<ulong> allowed = null;
            foreach (var condition in conditions)
            {
                if (!condition.useAsset)
                {
                    filters.Add(condition.Filter());
                    continue;
                }
                if (!condition.asset || condition.asset.settings == null) return _ => false;
                var chosen = condition.asset.settings.PickForProjectile(source, state);
                var ids = new HashSet<ulong>();
                foreach (var unit in chosen) if (unit != null) ids.Add(unit.RuntimeId);
                if (allowed == null) allowed = ids;
                else allowed.IntersectWith(ids);
                if (allowed.Count == 0) return _ => false;
            }
            return candidate =>
            {
                if (allowed != null && !allowed.Contains(candidate.RuntimeId)) return false;
                foreach (var filter in filters)
                    if (filter == null || !filter.Matches(candidate)) return false;
                return true;
            };
        }

        private static void StartFlight(Action node, GraphObject skill, SkillPlayback host, GraphRuntimeState state,
            EntityComponent caster, EntityComponent victim, IReadOnlyList<Entity> flightTargets, System.Action<Entity, Entity> fallback, System.Action<Entity, Vector3, ProjectileContact> settle)
        {
            if (!node.projectileSnap || node.projectileSnap.settings == null) return;
            if (state.RootState.isHitReaction) state.EnsureCasterSnapshot(state.ReactionContext.Victim ?? state.RootState.GetInvolvedEntity("Dealer"));
            else state.EnsureCasterSnapshot(caster.mData);
            var actions = BuildContactHandler(node, skill, host, state, caster.mData, fallback);
            var early = node.ClassName == "FormulaImpact" && node.outputPort.Count > 0 &&
                node.outputPort[0].connectedNodes.Exists(n => n is TriggerHitReactionAction reaction && reaction.MatchesContact(node, true))
                ? BuildContactHandler(node, skill, host, state, caster.mData, null, formulaContactOnly: true) : null;
            var shot = node.projectileSnap.settings.WithOverrides(node);
            if (shot.IsOrbit)
            {
                if (!string.IsNullOrWhiteSpace(shot.orbitSpeedVariableUid))
                {
                    string speedKey = shot.orbitSpeedVariableUid.Trim();
                    if (state.RootState.DynamicVariableDic != null &&
                        state.RootState.DynamicVariableDic.TryGetValue(speedKey, out float dynamicAngularSpeed) &&
                        !float.IsNaN(dynamicAngularSpeed) && !float.IsInfinity(dynamicAngularSpeed))
                    {
                        shot.orbitAngularSpeed = dynamicAngularSpeed;
                    }
                }
                if (!float.IsNaN(shot.orbitAngularSpeed) && !float.IsInfinity(shot.orbitAngularSpeed))
                    shot.orbitAngularSpeed = Mathf.Clamp(shot.orbitAngularSpeed, -SkillProjectile.MaxOrbitAngularSpeed, SkillProjectile.MaxOrbitAngularSpeed);
            }
            if (shot.IsDirectional && !shot.IsOrbit && SkillProjectile.IsImpactLaunch(node) && node.FloatValues[0] > 0)
                shot.maxDistance = Mathf.Min(shot.maxDistance, node.FloatValues[0]);
            Pose muzzle = default;
            Quaternion launchFacing = caster.transform.rotation;
            Vector3? fixedDestination = null;
            if (!shot.IsOrbit && state.sampledPoint.hasValue && node.sampledPointUsage != SampledPointUsageMode.None)
            {
                var pt = state.sampledPoint;
                if (node.sampledPointUsage == SampledPointUsageMode.AtSampledPoint)
                {
                    muzzle = new Pose(pt.position, pt.rotation);
                    launchFacing = pt.rotation;
                }
                else if (node.sampledPointUsage == SampledPointUsageMode.FlyToSampledPoint)
                {
                    if (!TryMuzzle(node, shot, caster, state, out muzzle)) return;
                    fixedDestination = pt.position + pt.rotation * shot.impactOffset;
                    Vector3 toPt = fixedDestination.Value - muzzle.position;
                    toPt.y = 0f;
                    if (toPt.sqrMagnitude > 1e-6f) launchFacing = Quaternion.LookRotation(toPt.normalized, Vector3.up);
                }
                else if (node.sampledPointUsage == SampledPointUsageMode.DropFromAboveSampledPoint)
                {
                    Vector3 dest = pt.position + pt.rotation * shot.impactOffset;
                    Vector3 spawnOffset = pt.rotation * node.sampledPointSpawnOffset;
                    Vector3 spawnPos = dest + spawnOffset;
                    Vector3 dropDir = dest - spawnPos;
                    Quaternion dropRot = dropDir.sqrMagnitude > 1e-6f ? Quaternion.LookRotation(dropDir.normalized, pt.rotation * Vector3.forward) : pt.rotation;
                    muzzle = new Pose(spawnPos, dropRot);
                    launchFacing = pt.rotation;
                    fixedDestination = dest;
                }
            }
            else if (!shot.IsOrbit && !TryMuzzle(node, shot, caster, state, out muzzle)) return;

            // Count this flight on its derived cast. The scene host still owns visuals and contact branches.
            var scheduler = state.trackPassiveDerivedFlights ? SkillPlayback.On(state.ExecutionHost) : host;
            state = state.ForFlight();
            ulong attackerId = caster.RegisteredRuntimeId;
            System.Action<Entity, Vector3, ProjectileContact> onImpact = (hit, point, contact) =>
            {
                if (PassiveSkillRunner.HasActivePassives)
                    CombatPassiveEventBus.NotifyCombatContact(state, attackerId, hit, point, contact.Number);
                state.trace?.Add(SkillCastTrace.Event.Contact, node.Uid, hit, state, via: contact.ArrivedVia, viaTrigger: contact.ArrivedViaTrigger);
                early?.Invoke(hit, point, contact);
                settle?.Invoke(hit, point, contact);
                actions?.Invoke(hit, point, contact);
            };
            System.Action<Vector3, Vector3> onPointArrival = null;
            if (fixedDestination.HasValue && node.triggerOnPointArrival && node.outputPort.Count > 0 && node.outputPort[0].connectedNodes.Count > 0)
            {
                var dealerSource = new ProjectileSource(caster.mData);
                var originPos = SkillPlayback.Position(caster.mData, caster);
                var savedHandlers = (HandlerRuntimeState[])state.HandlerStates.Clone();
                onPointArrival = (landPoint, dir) =>
                {
                    var arrival = state.ForCast(null);
                    arrival.HandlerStates = (HandlerRuntimeState[])savedHandlers.Clone();
                    arrival.projectileContact = true;
                    arrival.hitPoint = landPoint;
                    arrival.hitOrigin = originPos;
                    arrival.contactDirection = dir;
                    arrival.contactNumber = 1;
                    var fallbackTarget = arrival.RootState.GetInvolvedEntity("Target") ?? dealerSource.Caster;
                    if (fallbackTarget != null)
                        GraphInstance.RunOnProjectileHit(skill, node, arrival, host.gameObject, landPoint, dealerSource.Caster, fallbackTarget, false);
                };
            }
            if (GameSkillPaths.UseCoroutineFreeScheduler || fixedDestination.HasValue || shot.WantsBakedTrajectory ||
                shot.accelerationDelay > 0f || shot.progressMode == SkillProjectile.ProgressMode.FromLaunch)
            {
                LaunchScheduledFlight(scheduler, host, state.ReactionGraphAddress, state.passiveGraphAddress, shot, muzzle,
                    new ProjectileSource(caster.mData), launchFacing, caster.gameObject.scene.GetPhysicsScene(),
                    new SkillEntityHandle(victim), SkillTargetRoster.Capture(flightTargets), state.castProjectileHits,
                    state.EffectiveExternalTargets, onImpact, fixedDestination, onPointArrival);
                return;
            }
            scheduler.Schedule(Fly(host, state.ReactionGraphAddress, state.passiveGraphAddress, shot, muzzle, new ProjectileSource(caster.mData), launchFacing,
                caster.gameObject.scene.GetPhysicsScene(), new SkillEntityHandle(victim), SkillTargetRoster.Capture(flightTargets), state.castProjectileHits, state.EffectiveExternalTargets, onImpact));
        }

        internal static System.Action<Entity, Vector3> ContactHandler(Action node, GraphObject skill, SkillPlayback host,
            GraphRuntimeState state, Entity source, System.Action<Entity, Entity> fallback, bool effectContact = false,
            bool readSettlementVariables = false)
        {
            var notify = BuildContactHandler(node, skill, host, state, source, fallback,
                settlementVariables: readSettlementVariables ? state.RootState.DynamicVariableDic : null);
            state = state.ForFlight();
            ulong attackerId = source?.RegisteredId ?? state.CasterSnapshot?.DealerId ?? 0;
            if (effectContact && (notify != null || state.trace != null || PassiveSkillRunner.HasActivePassives))
                return (target, point) =>
                {
                    if (PassiveSkillRunner.HasActivePassives)
                        CombatPassiveEventBus.NotifyCombatContact(state, attackerId, target, point, 1);
                    state.trace?.Add(SkillCastTrace.Event.Contact, node.Uid, target, state);
                    notify?.Invoke(target, point, null);
                };
            if (notify == null) return null;
            return (target, point) => notify(target, point, null);
        }

        internal static System.Action<Entity, Vector3, ProjectileContact> BuildContactHandler(Action node, GraphObject skill,
            SkillPlayback host, GraphRuntimeState state, Entity source, System.Action<Entity, Entity> fallback,
            bool formulaContactOnly = false, IReadOnlyDictionary<string, float> settlementVariables = null)
        {
            state.sourceGraphInstanceId = state.RootState.RootInstance ? state.RootState.RootInstance.GetInstanceID() : state.sourceGraphInstanceId;
            var dealer = new ProjectileSource(source);
            var origin = source != null ? SkillPlayback.Position(source, GameManager.FindEntityInstance(source)) : (Vector3?)null;
            state = state.ForFlight();
            var output = node.outputPort.Count > 0 ? node.outputPort[0] : null;
            if (output == null || output.connectedNodes.Count == 0)
            {
                if (fallback == null) return null;
                if (state.trace == null) return (struck, point, contact) => fallback(dealer.Caster, struck);
                return (struck, point, contact) =>
                {
                    float before = struck.GetAttributeFloat("chp");
                    fallback(dealer.Caster, struck);
                    state.TraceLoss(node.Uid, struck, before);
                };
            }
            state.EnsureCasterSnapshot(source);
            var handlers = (HandlerRuntimeState[])state.HandlerStates.Clone();
            return (struck, point, contact) =>
            {
                MovementSpeedBuff.Observe(struck);
                var arrival = state.ForCast(null);
                if (settlementVariables != null)
                    foreach (var pair in settlementVariables) arrival.RootState.DynamicVariableDic[pair.Key] = pair.Value;
                arrival.HandlerStates = (HandlerRuntimeState[])handlers.Clone();
                arrival.projectileContact = true;
                arrival.projectileHit = contact;
                if (arrival.trace != null && arrival.traceOwner == null) arrival.traceTrigger = node.Uid;
                arrival.ClearSelectedTargets();
                arrival.hitPoint = point;
                arrival.hitOrigin = origin;
                arrival.contactDirection = contact?.Direction ?? Vector3.zero;
                arrival.contactNumber = contact?.Number ?? 0;
                GraphInstance.RunOnProjectileHit(skill, node, arrival, host.gameObject, point, dealer.Caster, struck, formulaContactOnly);
            };
        }

        // The speed coefficient changes only after the delay. The whole leg uses the same time origin.
        // Limit the final sweep to the time when the projectile reaches the aim point.
        private static float SampleFromLaunch(SkillProjectile shot, float elapsed, float axisLength, ref float dt)
        {
            float time = elapsed + dt;
            float delay = Mathf.Max(0f, shot.accelerationDelay);
            float displacement = (shot.speed + shot.acceleration * Mathf.Max(0f, time - delay)) * time;
            if (displacement < axisLength) return displacement / axisLength;

            dt = Mathf.Clamp(TimeAtDistance(shot, axisLength, true) - elapsed, 0, dt);
            return 1;
        }

        // Inverse for clipping the last sweep and timestamping collision segments.
        private static float TimeAtDistance(SkillProjectile shot, float axisLength, bool fromLaunch)
        {
            float delay = Mathf.Max(0f, shot.accelerationDelay);
            float distance = axisLength - shot.speed * delay;
            if (distance <= 0f) return axisLength <= 0f ? 0f : axisLength / shot.speed;
            float rate = fromLaunch ? shot.speed + shot.acceleration * delay : shot.speed;
            float term = (fromLaunch ? 4f : 2f) * shot.acceleration * distance;
            float endRate = Mathf.Sqrt(Mathf.Max(0f, rate * rate + term));
            return delay + 2f * distance / (rate + endRate);
        }

        // One ledger per released projectile, keyed by entity so compound colliders share a cooldown.
        private sealed class PierceContacts
        {
            private readonly SkillProjectile shot;
            private readonly Dictionary<ulong, (int count, float ready)> records = new Dictionary<ulong, (int, float)>();
            private readonly int actorLimit, perActor;
            private int total;
            private float cursorTime;
            internal readonly System.Predicate<Entity> Accepts;
            private readonly System.Action<EntityComponent, Vector3, int> notify;

            internal PierceContacts(SkillProjectile shot, System.Action<EntityComponent, Vector3, int> notify)
            {
                this.shot = shot;
                this.notify = notify;
                actorLimit = Mathf.Max(1, shot.maxHitActors);
                perActor = shot.repeatHits ? Mathf.Max(2, shot.hitsPerActor) : 1;
                Accepts = CanHit;
            }

            private bool CanHit(Entity entity) => records.TryGetValue(entity.RuntimeId, out var record)
                ? record.count < perActor && record.ready <= cursorTime
                : records.Count < actorLimit;

            // Sweep the remaining part of this very step after each contact. Split again when
            // a cooldown expires so a large frame cannot skip a hit or hit a departed actor.
            internal EntityComponent Scan(SkillProjectile.HitQuery query, Vector3 from, Vector3 to, Quaternion facing,
                float start, float end, out Vector3 stop)
            {
                stop = to;
                cursorTime = start;
                while (true)
                {
                    float nextReady = float.PositiveInfinity;
                    if (perActor > 1)
                        foreach (var record in records.Values)
                            if (record.count < perActor && record.ready > cursorTime)
                                nextReady = Mathf.Min(nextReady, record.ready);
                    float until = Mathf.Min(end, nextReady);
                    var next = until < end ? Vector3.Lerp(from, to, (until - cursorTime) / (end - cursorTime)) : to;
                    var actor = shot.Contact(query, from, next, facing, cursorTime, until, out var point, out float time);
                    if (actor)
                    {
                        var entity = actor.mData;
                        records.TryGetValue(entity.RuntimeId, out var record);
                        records[entity.RuntimeId] = (record.count + 1, time + Mathf.Max(.01f, shot.repeatInterval));
                        notify(actor, point, ++total);
                        if (total >= (long)actorLimit * perActor)
                        {
                            stop = point;
                            return actor;
                        }
                        from = point;
                        cursorTime = time;
                    }
                    else
                    {
                        if (nextReady > end) return null;
                        from = next;
                        cursorTime = until;
                    }
                }
            }
        }

        internal static bool TryMuzzle(Action node, SkillProjectile shot, EntityComponent caster, GraphRuntimeState state, out Pose pose)
        {
            if (node.socketBake?.enabled == true)
            {
                if (!node.socketBake.Resolve(state, caster, out var track, out var time, clampAfterEnd: true))
                {
                    Debug.LogWarning(node.Uid + " 本次动作没有对应的发射挂点记录，请检查动作来源并重新烘焙。", caster);
                    pose = default;
                    return false;
                }
                var sample = track.Read(time).InWorld(caster.transform);
                pose = new Pose(sample.position, sample.rotation);
            }
            else
            {
                var anchor = string.IsNullOrEmpty(shot.launchBone) ? OriginalSkillVisualAction.ActorRoot(caster.transform)
                    : OriginalSkillVisualAction.Anchor(caster, shot.launchBone);
                if (!string.IsNullOrEmpty(shot.launchBone) && anchor.name != shot.launchBone &&
                    !(shot.launchBone == "weapon_r" && anchor.name == "Bip01 R Hand") &&
                    GameSkillPaths.UseAsyncPresentation && !caster.SkillAnimator)
                {
                    Debug.LogWarning(node.Uid + " 角色骨骼尚未加载就绪，找不到发射挂点 " + shot.launchBone + "，建议为该投射物节点勾选挂点烘焙（Bake）。", caster);
                }
                pose = new Pose(anchor.position, anchor.rotation);
            }
            return true;
        }

        private static Vector3 TargetPoint(SkillProjectile shot, EntityComponent actor)
        {
            var anchor = string.IsNullOrEmpty(shot.targetBone) ? OriginalSkillVisualAction.ActorRoot(actor.transform)
                : OriginalSkillVisualAction.Anchor(actor, shot.targetBone);
            return anchor.position + actor.transform.rotation * shot.impactOffset;
        }

        private static IEnumerator Fly(SkillPlayback flightHost, string graphAddress, string passiveAddress, SkillProjectile shot, Pose muzzle, ProjectileSource source,
            Quaternion launchFacing, PhysicsScene physics, SkillEntityHandle aim, SkillTargetRoster targets, HashSet<ulong> castHits, SkillExternalTargetScope externalTargets, System.Action<Entity, Vector3, ProjectileContact> impact)
        {
            if (!shot.IsDirectional && !aim.Actor) yield break;
            int cursor = 0;
            while (targets != null && cursor < targets.Count && targets.IdAt(cursor) != aim.Id) cursor++;
            var visited = new HashSet<ulong>();
            ProjectileContact previousLeg = null;
            int hitNumber = 0;
            void RecordContact(EntityComponent actor, Vector3 at)
            {
                visited.Add(actor.mData.RuntimeId);
                castHits?.Add(actor.mData.RuntimeId);
                if (shot.impactBinding != null && shot.impactBinding.TryGetAddress(out string impactAddress))
                {
                    SkillWorldEffectPlayback.Spawn(
                        flightHost.gameObject.scene,
                        impactAddress,
                        at,
                        Quaternion.identity,
                        Vector3.one * shot.impactScale,
                        shot.impactDuration,
                        CombatClock.Now());
                }
            }
            Vector3 flightDirection = launchFacing * Vector3.forward;
            var piercing = shot.pierce ? new PierceContacts(shot, (actor, at, number) =>
            {
                RecordContact(actor, at);
                impact?.Invoke(actor.mData, at, new ProjectileContact(0, visited, null, number) { RollNumber = number, Direction = flightDirection });
            }) : null;
            Vector3 basisForward = Vector3.ProjectOnPlane(launchFacing * Vector3.forward, Vector3.up);
            if (basisForward.sqrMagnitude < .000001f) basisForward = Vector3.forward;
            Quaternion orbitBasis = Quaternion.LookRotation(basisForward.normalized, Vector3.up);
            if (shot.orbitPlaneAngles != Vector3.zero)
                orbitBasis = orbitBasis * Quaternion.Euler(shot.orbitPlaneAngles);

            Vector3 OrbitCenter(EntityComponent actor)
            {
                bool hasSocket = !string.IsNullOrEmpty(shot.launchBone) && shot.launchBone != "root";
                var anchor = hasSocket
                    ? OriginalSkillVisualAction.Anchor(actor, shot.launchBone)
                    : OriginalSkillVisualAction.ActorRoot(actor.transform);
                Quaternion centerBasis = shot.launchOffsetSpace == SkillProjectile.OffsetSpace.LaunchSocket && hasSocket
                    ? anchor.rotation
                    : launchFacing;
                return anchor.position + centerBasis * shot.EffectiveLocalLaunchOffset;
            }

            float OrbitAngle(float timeSeconds)
            {
                double raw = ((double)shot.orbitStartAngle + (double)shot.orbitAngularSpeed * timeSeconds) % 360.0;
                if (raw < 0.0) raw += 360.0;
                return (float)raw;
            }

            void EvaluateOrbit(Vector3 center, float angleDeg, out Vector3 orbitPos, out Quaternion orbitFacing)
            {
                Quaternion radial = orbitBasis * Quaternion.Euler(0f, angleDeg, 0f);
                orbitPos = center + radial * (Vector3.forward * shot.orbitRadius);
                Quaternion tangent = radial * Quaternion.Euler(0f, shot.orbitAngularSpeed < 0f ? -90f : 90f, 0f);
                orbitFacing = shot.visualRotation == Vector3.zero ? tangent : tangent * Quaternion.Euler(shot.visualRotation);
            }

            bool tracking = !shot.IsDirectional && shot.EffectiveAim == SkillProjectile.FlightPath.FollowTarget;
            var trajectory = shot.CreateTrajectory();
            bool fromLaunch = !shot.IsDirectional && shot.UsesLaunchDisplacement;
            bool timed = !fromLaunch && shot.progressMode == SkillProjectile.ProgressMode.Duration;
            bool straight = shot.IsStraight;
            bool useCurveTangent = fromLaunch || (!straight && shot.pathFacing == SkillProjectile.PathFacingMode.AlongCurveTangent);
            Quaternion dirBasis = shot.launchDirection == SkillProjectile.LaunchDirection.MuzzleForward ? muzzle.rotation : launchFacing;
            Quaternion dirRotation = shot.launchAngles == Vector3.zero ? dirBasis : dirBasis * Quaternion.Euler(shot.launchAngles);

            Vector3? PathUp() => shot.IsDirectional
                ? (Vector3?)(dirRotation * Vector3.up)
                : (shot.inheritSocketRoll ? (Vector3?)(muzzle.rotation * Vector3.up) : null);

            ProjectilePathContext MakeContext(Vector3 a, Vector3 b) =>
                new ProjectilePathContext(a, b, shot.IsDirectional ? dirRotation : launchFacing, shot.trajectoryRoll, PathUp());

            Vector3 point;
            Quaternion facing;
            Vector3 end = default;
            Vector3 prevOrbitCenter = default;

            Quaternion ComputeFacing(Vector3 currentPos, Vector3 nextOrTargetPos, bool useStepTangent)
            {
                Quaternion baseFacing;
                if (shot.IsDirectional && straight)
                {
                    baseFacing = dirRotation;
                }
                else
                {
                    Vector3 dir = useStepTangent ? (nextOrTargetPos - currentPos) : (end - currentPos);
                    if (dir.sqrMagnitude <= .000001f)
                    {
                        baseFacing = shot.IsDirectional ? dirRotation : launchFacing;
                    }
                    else if (!shot.IsDirectional && !shot.inheritSocketRoll && !shot.syncVisualWithTrajectoryRoll)
                    {
                        baseFacing = Quaternion.LookRotation(dir);
                    }
                    else
                    {
                        Vector3 dirNorm = dir.normalized;
                        Quaternion fallbackFacing = shot.IsDirectional ? dirRotation : launchFacing;
                        Vector3 refUp = shot.IsDirectional
                            ? (dirRotation * Vector3.up)
                            : (shot.inheritSocketRoll
                                ? (muzzle.rotation * Vector3.up)
                                : (Mathf.Abs(dirNorm.y) < .999f ? Vector3.up : fallbackFacing * Vector3.forward));
                        Vector3 projectedUp = Vector3.ProjectOnPlane(refUp, dirNorm);
                        if (projectedUp.sqrMagnitude < .000001f)
                            projectedUp = Vector3.ProjectOnPlane(Mathf.Abs(dirNorm.y) < .999f ? Vector3.up : fallbackFacing * Vector3.forward, dirNorm);
                        if (projectedUp.sqrMagnitude < .000001f)
                            projectedUp = Vector3.Cross(dirNorm, Vector3.right).sqrMagnitude > .000001f ? Vector3.Cross(dirNorm, Vector3.right) : Vector3.up;
                        baseFacing = Quaternion.LookRotation(dirNorm, projectedUp.normalized);
                        if (shot.syncVisualWithTrajectoryRoll && Mathf.Abs(shot.trajectoryRoll) > .0001f)
                            baseFacing = baseFacing * Quaternion.AngleAxis(-shot.trajectoryRoll, Vector3.forward);
                    }
                }
                return shot.visualRotation == Vector3.zero ? baseFacing : baseFacing * Quaternion.Euler(shot.visualRotation);
            }

            Quaternion InitialLegFacing(Vector3 fromPos, Vector3 toPos)
            {
                if (shot.IsDirectional && straight)
                    return ComputeFacing(fromPos, toPos, false);
                Vector3 lookTarget = toPos;
                bool tangent = false;
                if (!straight && useCurveTangent && (toPos - fromPos).sqrMagnitude > .000001f)
                {
                    lookTarget = trajectory.EvaluatePosition(MakeContext(fromPos, toPos), 0.02f);
                    tangent = true;
                }
                return ComputeFacing(fromPos, lookTarget, tangent);
            }

            if (shot.IsOrbit)
            {
                if (!(shot.orbitRadius > 0f) || float.IsInfinity(shot.orbitRadius) ||
                    float.IsNaN(shot.orbitAngularSpeed) || float.IsInfinity(shot.orbitAngularSpeed) ||
                    float.IsNaN(shot.orbitStartAngle) || float.IsInfinity(shot.orbitStartAngle) ||
                    !(shot.flightSeconds > 0f) || float.IsInfinity(shot.flightSeconds))
                    yield break;
                var initialCaster = GameManager.FindEntityInstance(source.Caster);
                if (!SkillProjectile.IsLive(initialCaster)) yield break;
                prevOrbitCenter = OrbitCenter(initialCaster);
                EvaluateOrbit(prevOrbitCenter, OrbitAngle(0f), out point, out facing);
                flightDirection = facing * Vector3.forward;
            }
            else
            {
                Quaternion offsetBasis = shot.launchOffsetSpace == SkillProjectile.OffsetSpace.LaunchSocket && !string.IsNullOrEmpty(shot.launchBone)
                    ? muzzle.rotation
                    : launchFacing;
                point = muzzle.position + offsetBasis * shot.EffectiveLocalLaunchOffset;
                Vector3 forward = dirRotation * Vector3.forward;
                if (shot.IsDirectional && shot.maxDistance <= 0) yield break;
                end = shot.IsDirectional ? point + forward * shot.maxDistance : TargetPoint(shot, aim.Actor);
                facing = InitialLegFacing(point, end);
            }
            // The projectile logic node owns in-flight visuals via its own BaseResLoaderAsyncMono.
            var projectileNode = new GameObject("投射物", typeof(BaseResLoaderAsyncMono));
            projectileNode.transform.SetParent(flightHost.transform, false);
            HitReactionGraphReference.Retain(projectileNode, graphAddress);
            PassiveGraphReference.Retain(projectileNode, passiveAddress);
            projectileNode.transform.SetPositionAndRotation(point, facing);
            SkillPlayback.TrackTemporaryObject(projectileNode);
            var projectileLoader = projectileNode.GetComponent<BaseResLoaderAsyncMono>();
            SkillOwnedPrefabSlot boltSlot = null;
            SkillOwnedPrefabSlot trailSlot = null;
            Vector3 visualScale = Vector3.one * shot.EffectiveProjectileScale;
            if (shot.prefabBinding != null && shot.prefabBinding.TryGetAddress(out string boltAddress))
            {
                boltSlot = SkillOwnedPrefabSlot.Create(
                    projectileLoader,
                    projectileNode.transform,
                    "剑身",
                    boltAddress,
                    CombatClock.Now(),
                    timed: false,
                    applyCatchUp: true,
                    movingWorldTrail: false,
                    scale: visualScale,
                    resetRootPose: true);
            }
            if (shot.trailBinding != null && shot.trailBinding.TryGetAddress(out string trailAddress))
            {
                trailSlot = SkillOwnedPrefabSlot.Create(
                    projectileLoader,
                    projectileNode.transform,
                    "拖尾",
                    trailAddress,
                    CombatClock.Now(),
                    timed: false,
                    applyCatchUp: true,
                    movingWorldTrail: true,
                    scale: visualScale,
                    resetRootPose: true);
            }
            float duration = Mathf.Max(.001f, shot.flightSeconds);
            // A negative coefficient ends this forward leg at its maximum displacement.
            float stopTime = fromLaunch && shot.acceleration < 0 ? -shot.speed / (2 * shot.acceleration) : float.PositiveInfinity;
            bool canStartFromRest = fromLaunch && shot.speed == 0 && shot.acceleration > 0;
            bool pursue = !fromLaunch && !timed && straight;
            try
            {
                if (shot.IsOrbit)
                {
                    var query = new SkillProjectile.HitQuery(shot, source, aim, physics,
                        piercing == null ? visited : null, accepts: piercing?.Accepts, externalTargets: externalTargets);
                    EntityComponent ScanOrbit(Vector3 a, Vector3 b, Quaternion boxFacing, float start, float finish, out Vector3 stop)
                    {
                        flightDirection = b != a ? (b - a).normalized : boxFacing * Vector3.forward;
                        return piercing == null ? shot.Contact(query, a, b, boxFacing, start, finish, out stop)
                            : piercing.Scan(query, a, b, boxFacing, start, finish, out stop);
                    }
                    float elapsed = 0f;
                    var contact = new SkillEntityHandle(ScanOrbit(point, point, facing, 0f, 0f, out var contactPoint));
                    while (contact.Id == 0 && elapsed < duration)
                    {
                        yield return null;
                        var liveCaster = GameManager.FindEntityInstance(source.Caster);
                        if (!SkillProjectile.IsLive(liveCaster)) break;
                        float frameDt = Mathf.Min(UnitHitLagDriver.EffectiveDeltaTime(source.CasterId), duration - elapsed);
                        Vector3 currentCenter = OrbitCenter(liveCaster);
                        if (frameDt <= 0f)
                        {
                            prevOrbitCenter = currentCenter;
                            EvaluateOrbit(currentCenter, OrbitAngle(elapsed), out point, out facing);
                            if (projectileNode) projectileNode.transform.SetPositionAndRotation(point, facing);
                            continue;
                        }
                        float angleSpan = Mathf.Abs(shot.orbitAngularSpeed) * frameDt;
                        int steps = Mathf.Clamp(Mathf.CeilToInt(angleSpan / 10f), 1, 512);
                        for (int s = 1; s <= steps && contact.Id == 0 && SkillProjectile.IsLive(GameManager.FindEntityInstance(source.Caster)); s++)
                        {
                            float u = (float)s / steps;
                            float stepStart = elapsed + frameDt * ((float)(s - 1) / steps);
                            float stepEnd = elapsed + frameDt * u;
                            Vector3 subCenter = Vector3.Lerp(prevOrbitCenter, currentCenter, u);
                            EvaluateOrbit(subCenter, OrbitAngle(stepEnd), out var nextPos, out var nextFacing);
                            contact = new SkillEntityHandle(ScanOrbit(point, nextPos, nextFacing, stepStart, stepEnd, out contactPoint));
                            point = contact.Id != 0 ? contactPoint : nextPos;
                            facing = nextFacing;
                        }
                        elapsed += frameDt;
                        prevOrbitCenter = currentCenter;
                        if (projectileNode) projectileNode.transform.SetPositionAndRotation(point, facing);
                    }
                    if (contact.Id != 0 && piercing == null && contact.Actor)
                    {
                        point = contactPoint;
                        if (projectileNode) projectileNode.transform.SetPositionAndRotation(point, facing);
                        RecordContact(contact.Actor, point);
                        var hitContext = new ProjectileContact(0, visited, null, 1) { RollNumber = 1, Direction = flightDirection };
                        impact?.Invoke(contact.Value, point, hitContext);
                    }
                }
                else
                while (true)
                {
                    var query = new SkillProjectile.HitQuery(shot, source, aim, physics,
                        piercing == null ? visited : null, accepts: piercing?.Accepts, externalTargets: externalTargets);
                    EntityComponent Scan(Vector3 a, Vector3 b, float start, float finish, out Vector3 stop)
                    {
                        flightDirection = b != a ? b - a : facing * Vector3.forward;
                        return piercing == null ? shot.Contact(query, a, b, facing, start, finish, out stop)
                            : piercing.Scan(query, a, b, facing, start, finish, out stop);
                    }
                    var origin = point;
                    float referenceDistance = Vector3.Distance(origin, end);
                    float progress = 0, elapsed = 0, speed = shot.speed;
                    bool instant = !timed && !fromLaunch && speed <= 0;
                    var contact = new SkillEntityHandle(Scan(point, instant ? end : point, 0, 0, out var contactPoint));
                    while (contact.Id == 0 && !instant && progress < 1 && elapsed < stopTime && (timed || speed > 0 || canStartFromRest))
                    {
                        yield return null;
                        bool aimIsLive = query.AimIsLive;
                        if (query.designated && !aimIsLive) break;
                        if (tracking && aimIsLive) end = TargetPoint(shot, aim.Actor);
                        float remaining = Time.deltaTime;
                        if (tracking) remaining = Mathf.Min(remaining, Mathf.Max(0, shot.trackingTimeout - elapsed));
                        var context = MakeContext(origin, end);
                        if (fromLaunch)
                        {
                            referenceDistance = Vector3.Distance(origin, end);
                            remaining = Mathf.Min(remaining, stopTime - elapsed);
                        }
                        while (remaining > 0 && progress < 1 && contact.Id == 0 && (timed || speed > 0 || canStartFromRest))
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
                            var segment = pursue ? MakeContext(point, end) : context;
                            var next = trajectory.EvaluatePosition(segment, nextProgress);
                            Vector3 lookTarget = useCurveTangent ? next : end;
                            if ((shot.IsDirectional && straight) || (lookTarget - point).sqrMagnitude > .000001f)
                                facing = ComputeFacing(point, lookTarget, useCurveTangent);
                            contact = new SkillEntityHandle(Scan(point, next, elapsed, elapsed + dt, out contactPoint));
                            point = contact.Id != 0 ? contactPoint : next;
                            elapsed += dt;
                            remaining -= dt;
                            progress = pursue && nextProgress < 1 ? 0 : nextProgress;
                            speed = Mathf.Max(0, speed + shot.acceleration * dt);
                        }
                        if (projectileNode) projectileNode.transform.SetPositionAndRotation(point, facing);
                        if (tracking && elapsed >= shot.trackingTimeout - .000001f) break;
                    }
                    if (contact.Id == 0 || piercing != null || !contact.Actor) break;
                    point = contactPoint;
                    if (projectileNode) projectileNode.transform.SetPositionAndRotation(point, facing);
                    RecordContact(contact.Actor, point);
                    hitNumber++;
                    ulong nextTarget = targets != null && ++cursor < targets.Count ? targets.IdAt(cursor) : 0;
                    var hitContext = new ProjectileContact(nextTarget, visited, targets, hitNumber) { Direction = flightDirection };
                    var completedLeg = aim.Matches(contact.Actor) ? previousLeg : null;
                    hitContext.ArrivedVia = completedLeg?.RedirectNode;
                    hitContext.ArrivedViaTrigger = completedLeg?.RedirectTrigger;
                    var arrival = completedLeg?.OnNextHit;
                    var nested = arrival == null ? null : new ProjectileContact(nextTarget, visited, targets, hitNumber) { Direction = flightDirection };
                    var recipient = contact;
                    impact?.Invoke(recipient.Value, point, hitContext);
                    if (shot.IsDirectional) break;
                    if (recipient.Value != null) arrival?.Invoke(recipient.Value, point, nested);
                    // A redirect authored on this leg takes precedence over the common on-hit redirect.
                    while (nested != null && nested.Waiting) yield return null;
                    previousLeg = nested != null && nested.TakeTarget() ? nested : hitContext;
                    while (previousLeg.Waiting) yield return null;
                    aim = new SkillEntityHandle(previousLeg.TakeTarget());
                    if (!aim.Actor) break;
                    cursor = 0;
                    while (targets != null && cursor < targets.Count && targets.IdAt(cursor) != aim.Id) cursor++;
                    end = TargetPoint(shot, aim.Actor);
                    if ((end - point).sqrMagnitude > .000001f) facing = InitialLegFacing(point, end);
                }
                if (boltSlot)
                {
                    boltSlot.DisposeSlot();
                    boltSlot = null;
                }
                if (trailSlot && trailSlot.Instance && shot.trailSeconds > 0f && projectileNode)
                {
                    projectileNode.transform.position = point;
                    foreach (var particles in trailSlot.Instance.GetComponentsInChildren<ParticleSystem>(true))
                        particles.Stop(false, ParticleSystemStopBehavior.StopEmitting);
                    Object.Destroy(projectileNode, shot.trailSeconds);
                    projectileNode = null;
                }
                else if (trailSlot)
                {
                    trailSlot.DisposeSlot();
                    trailSlot = null;
                }
            }
            finally
            {
                if (boltSlot) boltSlot.DisposeSlot();
                if (trailSlot && projectileNode) trailSlot.DisposeSlot();
                if (projectileNode) Object.Destroy(projectileNode);
            }
        }

        // ===================================================================================
        // Phase 2: Pooled Coroutine-Free Projectile State Machine (Legacy Fly kept 100% intact)
        // ===================================================================================

        private static void LaunchScheduledFlight(SkillPlayback busyHost, SkillPlayback flightHost, string graphAddress, string passiveAddress,
            SkillProjectile shot, Pose muzzle, ProjectileSource source, Quaternion launchFacing, PhysicsScene physics,
            SkillEntityHandle aim, SkillTargetRoster targets, HashSet<ulong> castHits, SkillExternalTargetScope externalTargets,
            System.Action<Entity, Vector3, ProjectileContact> impact, Vector3? fixedDestination = null,
            System.Action<Vector3, Vector3> onDestinationReached = null)
        {
            if (!busyHost || !busyHost.gameObject.activeInHierarchy || !flightHost || !flightHost.gameObject.activeInHierarchy)
                return;
            SkillScheduler.CountScheduledLaunch();
            var task = ActiveProjectileTask.Rent();
            task.Bind(busyHost, flightHost, graphAddress, passiveAddress, shot, muzzle, source, launchFacing, physics,
                aim, targets, castHits, externalTargets, impact, fixedDestination, onDestinationReached);
            bool keepAlive;
            try
            {
                keepAlive = task.StartInitial();
            }
            catch
            {
                task.OnDisposed();
                throw;
            }
            if (!keepAlive)
            {
                task.OnDisposed();
                return;
            }
            task.ResetEnqueueFrame();
            SkillScheduler.EnqueuePreCountedUpdateTask(task);
        }

        private sealed class ActiveProjectileTask : ISkillScheduledTask
        {
            private enum Phase : byte
            {
                None = 0,
                Orbiting = 1,
                FlyingLeg = 2,
                WaitingNestedRedirect = 3,
                WaitingLegRedirect = 4,
            }

            private static readonly Stack<ActiveProjectileTask> Pool = new Stack<ActiveProjectileTask>(32);

            [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
            private static void ClearPoolOnReload() => Pool.Clear();

            public static ActiveProjectileTask Rent()
            {
                if (Pool.Count > 0)
                {
                    var item = Pool.Pop();
                    item.inPool = false;
                    item.disposed = false;
                    return item;
                }
                return new ActiveProjectileTask();
            }

            public MonoBehaviour Owner => busyHost;
            public SkillPlayback BusyHost => busyHost;
            public int EnqueueFrame { get; private set; }
            public bool IsTimedWait => false;
            public double WakeTime => 0d;
            public ulong WakeSequence { get; private set; }
            public bool PreTick() => true;

            private bool inPool;
            private bool disposed;
            private Phase phase;

            private SkillPlayback busyHost;
            private SkillPlayback flightHost;
            private string graphAddress;
            private string passiveAddress;
            private SkillProjectile shot;
            private Pose muzzle;
            private ProjectileSource source;
            private Quaternion launchFacing;
            private PhysicsScene physics;
            private SkillEntityHandle aim;
            private SkillTargetRoster targets;
            private HashSet<ulong> castHits;
            private SkillExternalTargetScope externalTargets;
            private System.Action<Entity, Vector3, ProjectileContact> impact;
            private Vector3? fixedDestination;
            private System.Action<Vector3, Vector3> onDestinationReached;

            private HashSet<ulong> visited = new HashSet<ulong>();
            private bool sharedVisited;
            private int cursor;
            private ProjectileContact previousLeg;
            private ProjectileContact pendingHitContext;
            private ProjectileContact pendingNested;
            private int hitNumber;
            private Vector3 flightDirection;
            private PierceContacts piercing;
            private Quaternion orbitBasis;

            private bool tracking;
            private IProjectileTrajectory trajectory;
            private bool fromLaunch;
            private bool timed;
            private bool straight;
            private bool useCurveTangent;
            private Quaternion dirRotation;
            private float duration;
            private float stopTime;
            private bool canStartFromRest;
            private bool pursue;

            private Vector3 point;
            private Quaternion facing;
            private Vector3 end;
            private Vector3 prevOrbitCenter;

            private GameObject projectileNode;
            private SkillOwnedPrefabSlot boltSlot;
            private SkillOwnedPrefabSlot trailSlot;

            private SkillProjectile.HitQuery legQuery;
            private Vector3 legOrigin;
            private float legReferenceDistance;
            private float legProgress;
            private float legElapsed;
            private float legSpeed;
            private bool legInstant;
            private SkillEntityHandle legContact;
            private Vector3 legContactPoint;

            public void Bind(SkillPlayback busyHost, SkillPlayback flightHost, string graphAddress, string passiveAddress,
                SkillProjectile shot, Pose muzzle, ProjectileSource source, Quaternion launchFacing, PhysicsScene physics,
                SkillEntityHandle aim, SkillTargetRoster targets, HashSet<ulong> castHits, SkillExternalTargetScope externalTargets,
                System.Action<Entity, Vector3, ProjectileContact> impact, Vector3? fixedDestination = null,
                System.Action<Vector3, Vector3> onDestinationReached = null)
            {
                this.busyHost = busyHost;
                this.flightHost = flightHost;
                this.graphAddress = graphAddress;
                this.passiveAddress = passiveAddress;
                this.shot = shot;
                this.muzzle = muzzle;
                this.source = source;
                this.launchFacing = launchFacing;
                this.physics = physics;
                this.aim = aim;
                this.targets = targets;
                this.castHits = castHits;
                this.externalTargets = externalTargets;
                this.impact = impact;
                this.fixedDestination = fixedDestination;
                this.onDestinationReached = onDestinationReached;
                EnqueueFrame = CombatClock.FrameCount;
                WakeSequence = SkillScheduler.NextSequence();
                phase = Phase.None;
            }

            public void ResetEnqueueFrame() => EnqueueFrame = CombatClock.FrameCount;

            private void RecordContact(EntityComponent actor, Vector3 at)
            {
                visited.Add(actor.mData.RuntimeId);
                castHits?.Add(actor.mData.RuntimeId);
                if (shot.impactBinding != null && shot.impactBinding.TryGetAddress(out string impactAddress))
                {
                    SkillWorldEffectPlayback.Spawn(
                        flightHost.gameObject.scene,
                        impactAddress,
                        at,
                        Quaternion.identity,
                        Vector3.one * shot.impactScale,
                        shot.impactDuration,
                        CombatClock.Now());
                }
            }

            private void OnPierceContact(EntityComponent actor, Vector3 at, int number)
            {
                RecordContact(actor, at);
                sharedVisited = true;
                impact?.Invoke(actor.mData, at, new ProjectileContact(0, visited, null, number) { RollNumber = number, Direction = flightDirection });
            }

            private Vector3 OrbitCenter(EntityComponent actor)
            {
                bool hasSocket = !string.IsNullOrEmpty(shot.launchBone) && shot.launchBone != "root";
                var anchor = hasSocket
                    ? OriginalSkillVisualAction.Anchor(actor, shot.launchBone)
                    : OriginalSkillVisualAction.ActorRoot(actor.transform);
                Quaternion centerBasis = shot.launchOffsetSpace == SkillProjectile.OffsetSpace.LaunchSocket && hasSocket
                    ? anchor.rotation
                    : launchFacing;
                return anchor.position + centerBasis * shot.EffectiveLocalLaunchOffset;
            }

            private float OrbitAngle(float timeSeconds)
            {
                double raw = ((double)shot.orbitStartAngle + (double)shot.orbitAngularSpeed * timeSeconds) % 360.0;
                if (raw < 0.0) raw += 360.0;
                return (float)raw;
            }

            private void EvaluateOrbit(Vector3 center, float angleDeg, out Vector3 orbitPos, out Quaternion orbitFacing)
            {
                Quaternion radial = orbitBasis * Quaternion.Euler(0f, angleDeg, 0f);
                orbitPos = center + radial * (Vector3.forward * shot.orbitRadius);
                Quaternion tangent = radial * Quaternion.Euler(0f, shot.orbitAngularSpeed < 0f ? -90f : 90f, 0f);
                orbitFacing = shot.visualRotation == Vector3.zero ? tangent : tangent * Quaternion.Euler(shot.visualRotation);
            }

            private Vector3? PathUp() => shot.IsDirectional
                ? (Vector3?)(dirRotation * Vector3.up)
                : (shot.inheritSocketRoll ? (Vector3?)(muzzle.rotation * Vector3.up) : null);

            private ProjectilePathContext MakeContext(Vector3 a, Vector3 b) =>
                new ProjectilePathContext(a, b, shot.IsDirectional ? dirRotation : launchFacing, shot.trajectoryRoll, PathUp());

            private Quaternion ComputeFacing(Vector3 currentPos, Vector3 nextOrTargetPos, bool useStepTangent)
            {
                Quaternion baseFacing;
                if (shot.IsDirectional && !fixedDestination.HasValue && straight)
                {
                    baseFacing = dirRotation;
                }
                else
                {
                    Vector3 dir = useStepTangent ? (nextOrTargetPos - currentPos) : (end - currentPos);
                    if (dir.sqrMagnitude <= .000001f)
                    {
                        baseFacing = shot.IsDirectional && !fixedDestination.HasValue ? dirRotation : launchFacing;
                    }
                    else if (!shot.IsDirectional && !shot.inheritSocketRoll && !shot.syncVisualWithTrajectoryRoll &&
                             Mathf.Abs(dir.y) < dir.magnitude * .999f)
                    {
                        baseFacing = Quaternion.LookRotation(dir);
                    }
                    else
                    {
                        Vector3 dirNorm = dir.normalized;
                        Quaternion fallbackFacing = shot.IsDirectional ? dirRotation : launchFacing;
                        Vector3 refUp = shot.IsDirectional
                            ? (dirRotation * Vector3.up)
                            : (shot.inheritSocketRoll
                                ? (muzzle.rotation * Vector3.up)
                                : (Mathf.Abs(dirNorm.y) < .999f ? Vector3.up : fallbackFacing * Vector3.forward));
                        Vector3 projectedUp = Vector3.ProjectOnPlane(refUp, dirNorm);
                        if (projectedUp.sqrMagnitude < .000001f)
                            projectedUp = Vector3.ProjectOnPlane(Mathf.Abs(dirNorm.y) < .999f ? Vector3.up : fallbackFacing * Vector3.forward, dirNorm);
                        if (projectedUp.sqrMagnitude < .000001f)
                            projectedUp = Vector3.Cross(dirNorm, Vector3.right).sqrMagnitude > .000001f ? Vector3.Cross(dirNorm, Vector3.right) : Vector3.up;
                        baseFacing = Quaternion.LookRotation(dirNorm, projectedUp.normalized);
                        if (shot.syncVisualWithTrajectoryRoll && Mathf.Abs(shot.trajectoryRoll) > .0001f)
                            baseFacing = baseFacing * Quaternion.AngleAxis(-shot.trajectoryRoll, Vector3.forward);
                    }
                }
                return shot.visualRotation == Vector3.zero ? baseFacing : baseFacing * Quaternion.Euler(shot.visualRotation);
            }

            private Quaternion InitialLegFacing(Vector3 fromPos, Vector3 toPos)
            {
                if (shot.IsDirectional && !fixedDestination.HasValue && straight)
                    return ComputeFacing(fromPos, toPos, false);
                Vector3 lookTarget = toPos;
                bool tangent = false;
                if (!straight && useCurveTangent && (toPos - fromPos).sqrMagnitude > .000001f)
                {
                    lookTarget = trajectory.EvaluatePosition(MakeContext(fromPos, toPos), 0.02f);
                    tangent = true;
                }
                return ComputeFacing(fromPos, lookTarget, tangent);
            }

            private EntityComponent ScanOrbit(Vector3 a, Vector3 b, Quaternion boxFacing, float start, float finish, out Vector3 stop)
            {
                flightDirection = b != a ? (b - a).normalized : boxFacing * Vector3.forward;
                return piercing == null ? shot.Contact(legQuery, a, b, boxFacing, start, finish, out stop)
                    : piercing.Scan(legQuery, a, b, boxFacing, start, finish, out stop);
            }

            private EntityComponent ScanLeg(Vector3 a, Vector3 b, float start, float finish, out Vector3 stop, bool sync = true)
            {
                flightDirection = b != a ? b - a : facing * Vector3.forward;
                return piercing == null ? shot.Contact(legQuery, a, b, facing, start, finish, out stop, out _, sync)
                    : piercing.Scan(legQuery, a, b, facing, start, finish, out stop);
            }

            private bool CanContinueFlyingLeg()
                => legContact.Id == 0 && !legInstant && legProgress < 1f && legElapsed < stopTime && (timed || legSpeed > 0f || canStartFromRest);

            public bool StartInitial()
            {
                bool toFixedPoint = fixedDestination.HasValue;
                if (!shot.IsDirectional && !toFixedPoint && !aim.Actor) return false;
                cursor = 0;
                while (targets != null && cursor < targets.Count && targets.IdAt(cursor) != aim.Id) cursor++;
                previousLeg = null;
                pendingHitContext = null;
                pendingNested = null;
                hitNumber = 0;
                flightDirection = launchFacing * Vector3.forward;
                piercing = shot.pierce ? new PierceContacts(shot, OnPierceContact) : null;

                Vector3 basisForward = Vector3.ProjectOnPlane(launchFacing * Vector3.forward, Vector3.up);
                if (basisForward.sqrMagnitude < .000001f) basisForward = Vector3.forward;
                orbitBasis = Quaternion.LookRotation(basisForward.normalized, Vector3.up);
                if (shot.orbitPlaneAngles != Vector3.zero)
                    orbitBasis = orbitBasis * Quaternion.Euler(shot.orbitPlaneAngles);

                ConfigureTrajectory();
                Quaternion dirBasis = shot.launchDirection == SkillProjectile.LaunchDirection.MuzzleForward ? muzzle.rotation : launchFacing;
                dirRotation = shot.launchAngles == Vector3.zero ? dirBasis : dirBasis * Quaternion.Euler(shot.launchAngles);

                end = default;
                prevOrbitCenter = default;

                if (shot.IsOrbit)
                {
                    if (!(shot.orbitRadius > 0f) || float.IsInfinity(shot.orbitRadius) ||
                        float.IsNaN(shot.orbitAngularSpeed) || float.IsInfinity(shot.orbitAngularSpeed) ||
                        float.IsNaN(shot.orbitStartAngle) || float.IsInfinity(shot.orbitStartAngle) ||
                        !(shot.flightSeconds > 0f) || float.IsInfinity(shot.flightSeconds))
                        return false;
                    var initialCaster = GameManager.FindEntityInstance(source.Caster);
                    if (!SkillProjectile.IsLive(initialCaster)) return false;
                    prevOrbitCenter = OrbitCenter(initialCaster);
                    EvaluateOrbit(prevOrbitCenter, OrbitAngle(0f), out point, out facing);
                    flightDirection = facing * Vector3.forward;
                }
                else if (toFixedPoint)
                {
                    point = muzzle.position;
                    end = fixedDestination.Value;
                    facing = (end - point).sqrMagnitude > .000001f ? InitialLegFacing(point, end) : muzzle.rotation;
                }
                else
                {
                    Quaternion offsetBasis = shot.launchOffsetSpace == SkillProjectile.OffsetSpace.LaunchSocket && !string.IsNullOrEmpty(shot.launchBone)
                        ? muzzle.rotation
                        : launchFacing;
                    point = muzzle.position + offsetBasis * shot.EffectiveLocalLaunchOffset;
                    Vector3 forward = dirRotation * Vector3.forward;
                    if (shot.IsDirectional && shot.maxDistance <= 0f) return false;
                    end = shot.IsDirectional ? point + forward * shot.maxDistance : TargetPoint(shot, aim.Actor);
                    facing = InitialLegFacing(point, end);
                }

                projectileNode = new GameObject("投射物", typeof(BaseResLoaderAsyncMono));
                projectileNode.transform.SetParent(flightHost.transform, false);
                HitReactionGraphReference.Retain(projectileNode, graphAddress);
                PassiveGraphReference.Retain(projectileNode, passiveAddress);
                projectileNode.transform.SetPositionAndRotation(point, facing);
                SkillPlayback.TrackTemporaryObject(projectileNode);
                var projectileLoader = projectileNode.GetComponent<BaseResLoaderAsyncMono>();
                Vector3 visualScale = Vector3.one * shot.EffectiveProjectileScale;
                if (shot.prefabBinding != null && shot.prefabBinding.TryGetAddress(out string boltAddress))
                {
                    boltSlot = SkillOwnedPrefabSlot.Create(
                        projectileLoader,
                        projectileNode.transform,
                        "剑身",
                        boltAddress,
                        CombatClock.Now(),
                        timed: false,
                        applyCatchUp: true,
                        movingWorldTrail: false,
                        scale: visualScale,
                        resetRootPose: true);
                }
                if (shot.trailBinding != null && shot.trailBinding.TryGetAddress(out string trailAddress))
                {
                    trailSlot = SkillOwnedPrefabSlot.Create(
                        projectileLoader,
                        projectileNode.transform,
                        "拖尾",
                        trailAddress,
                        CombatClock.Now(),
                        timed: false,
                        applyCatchUp: true,
                        movingWorldTrail: true,
                        scale: visualScale,
                        resetRootPose: true);
                }

                if (shot.IsOrbit)
                {
                    legQuery = new SkillProjectile.HitQuery(shot, source, aim, physics,
                        piercing == null ? visited : null, accepts: piercing?.Accepts, externalTargets: externalTargets);
                    legElapsed = 0f;
                    legContact = new SkillEntityHandle(ScanOrbit(point, point, facing, 0f, 0f, out legContactPoint));
                    if (legContact.Id == 0 && legElapsed < duration)
                    {
                        phase = Phase.Orbiting;
                        return true;
                    }
                    CompleteOrbit();
                    FinishNormally();
                    return false;
                }

                return BeginLeg();
            }

            public bool Step()
            {
                if (!flightHost || !flightHost.gameObject.activeInHierarchy) return false;
                switch (phase)
                {
                    case Phase.Orbiting:
                        return StepOrbit();
                    case Phase.FlyingLeg:
                        return StepFlyingLeg();
                    case Phase.WaitingNestedRedirect:
                        if (pendingNested != null && pendingNested.Waiting)
                        {
                            WakeSequence = SkillScheduler.NextSequence();
                            return true;
                        }
                        return AfterNestedRedirectReady();
                    case Phase.WaitingLegRedirect:
                        if (previousLeg != null && previousLeg.Waiting)
                        {
                            WakeSequence = SkillScheduler.NextSequence();
                            return true;
                        }
                        return AfterLegRedirectReady();
                    default:
                        return false;
                }
            }

            private bool StepOrbit()
            {
                var liveCaster = GameManager.FindEntityInstance(source.Caster);
                if (!SkillProjectile.IsLive(liveCaster))
                {
                    CompleteOrbit();
                    FinishNormally();
                    return false;
                }
                float frameDt = Mathf.Min(UnitHitLagDriver.EffectiveDeltaTime(source.CasterId), duration - legElapsed);
                Vector3 currentCenter = OrbitCenter(liveCaster);
                if (frameDt <= 0f)
                {
                    prevOrbitCenter = currentCenter;
                    EvaluateOrbit(currentCenter, OrbitAngle(legElapsed), out point, out facing);
                    if (projectileNode) projectileNode.transform.SetPositionAndRotation(point, facing);
                }
                else
                {
                    float angleSpan = Mathf.Abs(shot.orbitAngularSpeed) * frameDt;
                    int steps = Mathf.Clamp(Mathf.CeilToInt(angleSpan / 10f), 1, 512);
                    for (int s = 1; s <= steps && legContact.Id == 0 && SkillProjectile.IsLive(GameManager.FindEntityInstance(source.Caster)); s++)
                    {
                        float u = (float)s / steps;
                        float stepStart = legElapsed + frameDt * ((float)(s - 1) / steps);
                        float stepEnd = legElapsed + frameDt * u;
                        Vector3 subCenter = Vector3.Lerp(prevOrbitCenter, currentCenter, u);
                        EvaluateOrbit(subCenter, OrbitAngle(stepEnd), out var nextPos, out var nextFacing);
                        legContact = new SkillEntityHandle(ScanOrbit(point, nextPos, nextFacing, stepStart, stepEnd, out legContactPoint));
                        point = legContact.Id != 0 ? legContactPoint : nextPos;
                        facing = nextFacing;
                    }
                    legElapsed += frameDt;
                    prevOrbitCenter = currentCenter;
                    if (projectileNode) projectileNode.transform.SetPositionAndRotation(point, facing);
                }

                if (legContact.Id == 0 && legElapsed < duration)
                {
                    WakeSequence = SkillScheduler.NextSequence();
                    return true;
                }
                CompleteOrbit();
                FinishNormally();
                return false;
            }

            private void CompleteOrbit()
            {
                if (legContact.Id != 0 && piercing == null && legContact.Actor)
                {
                    point = legContactPoint;
                    if (projectileNode) projectileNode.transform.SetPositionAndRotation(point, facing);
                    RecordContact(legContact.Actor, point);
                    sharedVisited = true;
                    var hitContext = new ProjectileContact(0, visited, null, 1) { RollNumber = 1, Direction = flightDirection };
                    impact?.Invoke(legContact.Value, point, hitContext);
                }
            }

            private void ConfigureTrajectory()
            {
                tracking = !shot.IsDirectional && !fixedDestination.HasValue && shot.EffectiveAim == SkillProjectile.FlightPath.FollowTarget;
                trajectory = shot.CreateTrajectory();
                fromLaunch = shot.UsesLaunchDisplacement;
                timed = !fromLaunch && shot.progressMode == SkillProjectile.ProgressMode.Duration;
                straight = shot.IsStraight;
                useCurveTangent = straight ? fromLaunch : shot.pathFacing == SkillProjectile.PathFacingMode.AlongCurveTangent;
                duration = Mathf.Max(.001f, shot.flightSeconds);
                float delay = Mathf.Max(0f, shot.accelerationDelay);
                stopTime = fromLaunch && shot.acceleration < 0f
                    ? Mathf.Max(delay, .5f * (delay - shot.speed / shot.acceleration))
                    : float.PositiveInfinity;
                canStartFromRest = fromLaunch && shot.speed == 0f && shot.acceleration > 0f;
                pursue = !fromLaunch && !timed && straight;
            }

            private bool BeginLeg()
            {
                legQuery = new SkillProjectile.HitQuery(shot, source, aim, physics,
                    piercing == null ? visited : null,
                    enemiesOnly: fixedDestination.HasValue && shot.hitRecipients == SkillProjectile.HitRecipients.DesignatedTarget,
                    accepts: piercing?.Accepts, externalTargets: externalTargets);
                legOrigin = point;
                legReferenceDistance = Vector3.Distance(legOrigin, end);
                legProgress = 0f;
                legElapsed = 0f;
                legSpeed = shot.speed;
                legInstant = !timed && !fromLaunch && legSpeed <= 0f;
                if (legInstant && trajectory is BakedProjectileTrajectory baked)
                    ScanBakedPath(baked, MakeContext(legOrigin, end), end, 1f, 0f);
                else
                    legContact = new SkillEntityHandle(ScanLeg(point, legInstant ? end : point, 0f, 0f, out legContactPoint));
                if (CanContinueFlyingLeg())
                {
                    phase = Phase.FlyingLeg;
                    WakeSequence = SkillScheduler.NextSequence();
                    return true;
                }
                return BeginPostLegContact();
            }

            private void StepBakedLeg(BakedProjectileTrajectory baked, ProjectilePathContext path, float delta)
            {
                // Sample the flight clock exactly once. A slow frame can cross the delay,
                // several bends and the destination without replaying any movement ticks.
                float elapsed = legElapsed + delta;
                float progress;
                if (timed)
                {
                    elapsed = Mathf.Min(elapsed, duration);
                    progress = elapsed / duration;
                }
                else if (fromLaunch)
                {
                    progress = SampleFromLaunch(shot, legElapsed, legReferenceDistance, ref delta);
                    elapsed = legElapsed + delta;
                }
                else
                {
                    float delay = Mathf.Max(0f, shot.accelerationDelay);
                    if (shot.acceleration < 0f)
                    {
                        float stop = delay - shot.speed / shot.acceleration;
                        if (elapsed >= stop) { elapsed = stop; legSpeed = 0f; }
                    }
                    float accelerated = Mathf.Max(0f, elapsed - delay);
                    float distance = shot.speed * elapsed + .5f * shot.acceleration * accelerated * accelerated;
                    if (distance >= legReferenceDistance)
                    {
                        elapsed = TimeAtDistance(shot, legReferenceDistance, false);
                        progress = 1f;
                    }
                    else progress = distance / legReferenceDistance;
                }

                var next = baked.EvaluatePosition(path, progress);
                ScanBakedPath(baked, path, next, progress, elapsed);
                legElapsed = elapsed;
                legProgress = progress;
            }

            private void ScanBakedPath(BakedProjectileTrajectory baked, ProjectilePathContext path,
                Vector3 next, float progress, float elapsed)
            {
                // Only sweep the crossed chords. The knots are local offsets, so tracking
                // and roll still use this frame's aim. No interpolation of the curve here.
                float start = legElapsed;
                bool forward = progress >= legProgress;
                int index = baked.FirstAfter(legProgress);
                if (!forward)
                {
                    index--;
                    if (baked.Points[index].progress == legProgress) index--;
                }
                // With an always-open, non-piercing box, intermediate sweeps need no clock.
                bool needsTime = piercing != null || shot.hitBoxStart > legElapsed || shot.hitBoxSeconds > 0f;
                bool sync = true;
                for (; index >= 0 && index < baked.Points.Length; index += forward ? 1 : -1)
                {
                    var knot = baked.Points[index];
                    if (forward ? knot.progress >= progress : knot.progress <= progress) break;
                    float until;
                    if (!needsTime || legInstant) until = elapsed;
                    else if (!forward) // A moving aim can increase the axis length and reduce progress.
                        until = Mathf.Lerp(legElapsed, elapsed, (knot.progress - legProgress) / (progress - legProgress));
                    else if (timed) until = duration * knot.progress;
                    else until = TimeAtDistance(shot, legReferenceDistance * knot.progress, fromLaunch);
                    until = Mathf.Clamp(until, start, elapsed);
                    SweepTo(path.Position(knot.progress, knot.offset), until);
                    if (legContact.Id != 0) return;
                }
                SweepTo(next, elapsed);

                void SweepTo(Vector3 to, float until)
                {
                    Vector3 look = useCurveTangent ? to : end;
                    if ((look - point).sqrMagnitude > .000001f)
                        facing = ComputeFacing(point, look, useCurveTangent);
                    legContact = new SkillEntityHandle(ScanLeg(point, to, start, until, out legContactPoint, sync));
                    // Non-piercing queries cannot change the scene before the first hit.
                    if (until >= shot.hitBoxStart) sync = false;
                    point = legContact.Id != 0 ? legContactPoint : to;
                    start = until;
                }
            }

            private bool StepFlyingLeg()
            {
                bool aimIsLive = legQuery.AimIsLive;
                if (!fixedDestination.HasValue && legQuery.designated && !aimIsLive) return BeginPostLegContact();
                if (tracking && aimIsLive) end = TargetPoint(shot, aim.Actor);
                float remaining = CombatClock.DeltaTime;
                if (tracking) remaining = Mathf.Min(remaining, Mathf.Max(0f, shot.trackingTimeout - legElapsed));
                var context = MakeContext(legOrigin, end);
                if (fromLaunch)
                {
                    legReferenceDistance = Vector3.Distance(legOrigin, end);
                    remaining = Mathf.Min(remaining, stopTime - legElapsed);
                }
                if (trajectory is BakedProjectileTrajectory baked)
                {
                    if (remaining > 0f) StepBakedLeg(baked, context, remaining);
                }
                else StepUnbakedLeg(context, remaining);

                if (projectileNode) projectileNode.transform.SetPositionAndRotation(point, facing);
                if (tracking && legElapsed >= shot.trackingTimeout - .000001f) return BeginPostLegContact();
                if (CanContinueFlyingLeg())
                {
                    WakeSequence = SkillScheduler.NextSequence();
                    return true;
                }
                return BeginPostLegContact();
            }

            private void StepUnbakedLeg(ProjectilePathContext context, float remaining)
            {
                while (remaining > 0f && legProgress < 1f && legContact.Id == 0 && (timed || legSpeed > 0f || canStartFromRest))
                {
                    float sampleEnd = straight ? 1f : shot.NextSampleProgress(legProgress);
                    float dt = straight ? remaining : Mathf.Min(remaining, 1f / 120f);
                    // Split a slow frame at the boundary so neither sweep borrows the other's acceleration.
                    float acceleration = shot.acceleration;
                    if (!timed && legElapsed < shot.accelerationDelay)
                    {
                        dt = Mathf.Min(dt, shot.accelerationDelay - legElapsed);
                        acceleration = 0f;
                    }
                    float nextProgress;
                    if (fromLaunch)
                    {
                        // Clamp this sweep to the next curve sample, even when a single frame crosses several points.
                        nextProgress = sampleEnd * SampleFromLaunch(shot, legElapsed, legReferenceDistance * sampleEnd, ref dt);
                    }
                    else if (timed)
                    {
                        float toSample = duration * (sampleEnd - legProgress);
                        nextProgress = dt >= toSample ? sampleEnd : legProgress + dt / duration;
                        dt = Mathf.Min(dt, toSample);
                    }
                    else
                    {
                        float distance = pursue ? Vector3.Distance(point, end) : legReferenceDistance * (sampleEnd - legProgress);
                        if (acceleration < 0f) dt = Mathf.Min(dt, legSpeed / -acceleration);
                        float step = dt * (legSpeed + .5f * acceleration * dt);
                        if (step >= distance)
                        {
                            dt = distance <= 0f ? 0f : 2f * distance / (legSpeed + Mathf.Sqrt(Mathf.Max(0f, legSpeed * legSpeed + 2f * acceleration * distance)));
                            nextProgress = sampleEnd;
                        }
                        else nextProgress = pursue ? step / distance : legProgress + step / legReferenceDistance;
                    }
                    if (nextProgress >= .999999f) nextProgress = 1f;
                    var segment = pursue ? MakeContext(point, end) : context;
                    var next = trajectory.EvaluatePosition(segment, nextProgress);
                    Vector3 lookTarget = useCurveTangent ? next : end;
                    if ((shot.IsDirectional && straight) || (lookTarget - point).sqrMagnitude > .000001f)
                        facing = ComputeFacing(point, lookTarget, useCurveTangent);
                    legContact = new SkillEntityHandle(ScanLeg(point, next, legElapsed, legElapsed + dt, out legContactPoint));
                    point = legContact.Id != 0 ? legContactPoint : next;
                    legElapsed += dt;
                    remaining -= dt;
                    legProgress = pursue && nextProgress < 1f ? 0f : nextProgress;
                    legSpeed = Mathf.Max(0f, legSpeed + acceleration * dt);
                }
            }

            private bool BeginPostLegContact()
            {
                if (legContact.Id == 0 || piercing != null || !legContact.Actor)
                {
                    if (legContact.Id == 0 && fixedDestination.HasValue && (legProgress >= 1f || legInstant))
                    {
                        if (shot.impactBinding != null && shot.impactBinding.TryGetAddress(out string impactAddress) && flightHost)
                        {
                            SkillWorldEffectPlayback.Spawn(
                                flightHost.gameObject.scene,
                                impactAddress,
                                point,
                                Quaternion.identity,
                                Vector3.one * shot.impactScale,
                                shot.impactDuration,
                                CombatClock.Now());
                        }
                        onDestinationReached?.Invoke(point, flightDirection);
                    }
                    FinishNormally();
                    return false;
                }
                point = legContactPoint;
                if (projectileNode) projectileNode.transform.SetPositionAndRotation(point, facing);
                RecordContact(legContact.Actor, point);
                hitNumber++;
                ulong nextTarget = targets != null && ++cursor < targets.Count ? targets.IdAt(cursor) : 0;
                sharedVisited = true;
                pendingHitContext = new ProjectileContact(nextTarget, visited, targets, hitNumber) { Direction = flightDirection };
                var completedLeg = aim.Matches(legContact.Actor) ? previousLeg : null;
                pendingHitContext.ArrivedVia = completedLeg?.RedirectNode;
                pendingHitContext.ArrivedViaTrigger = completedLeg?.RedirectTrigger;
                var arrival = completedLeg?.OnNextHit;
                pendingNested = arrival == null ? null : new ProjectileContact(nextTarget, visited, targets, hitNumber) { Direction = flightDirection };
                var recipient = legContact;
                impact?.Invoke(recipient.Value, point, pendingHitContext);
                if (shot.IsDirectional)
                {
                    FinishNormally();
                    return false;
                }
                if (recipient.Value != null) arrival?.Invoke(recipient.Value, point, pendingNested);
                if (pendingNested != null && pendingNested.Waiting)
                {
                    phase = Phase.WaitingNestedRedirect;
                    WakeSequence = SkillScheduler.NextSequence();
                    return true;
                }
                return AfterNestedRedirectReady();
            }

            private bool AfterNestedRedirectReady()
            {
                previousLeg = pendingNested != null && pendingNested.TakeTarget() ? pendingNested : pendingHitContext;
                pendingNested = null;
                pendingHitContext = null;
                if (previousLeg != null && previousLeg.Waiting)
                {
                    phase = Phase.WaitingLegRedirect;
                    WakeSequence = SkillScheduler.NextSequence();
                    return true;
                }
                return AfterLegRedirectReady();
            }

            private bool AfterLegRedirectReady()
            {
                aim = new SkillEntityHandle(previousLeg != null ? previousLeg.TakeTarget() : null);
                if (!aim.Actor)
                {
                    FinishNormally();
                    return false;
                }
                // Apply only the winning redirect, to this flight's private WithOverrides copy.
                // No override means keep the current leg's curve, including a previous redirect.
                if (previousLeg.NextTrajectory != null)
                {
                    shot.CopyFieldsFrom(previousLeg.NextTrajectory, RedirectProjectileAction.TrajectoryFields);
                    ConfigureTrajectory();
                }
                cursor = 0;
                while (targets != null && cursor < targets.Count && targets.IdAt(cursor) != aim.Id) cursor++;
                end = TargetPoint(shot, aim.Actor);
                if ((end - point).sqrMagnitude > .000001f) facing = InitialLegFacing(point, end);
                return BeginLeg();
            }

            private void FinishNormally()
            {
                if (boltSlot)
                {
                    boltSlot.DisposeSlot();
                    boltSlot = null;
                }
                if (trailSlot && trailSlot.Instance && shot.trailSeconds > 0f && projectileNode)
                {
                    projectileNode.transform.position = point;
                    foreach (var particles in trailSlot.Instance.GetComponentsInChildren<ParticleSystem>(true))
                        particles.Stop(false, ParticleSystemStopBehavior.StopEmitting);
                    Object.Destroy(projectileNode, shot.trailSeconds);
                    projectileNode = null;
                    trailSlot = null;
                }
                else if (trailSlot)
                {
                    trailSlot.DisposeSlot();
                    trailSlot = null;
                }
            }

            public void OnDisposed()
            {
                if (disposed) return;
                disposed = true;

                if (boltSlot)
                {
                    boltSlot.DisposeSlot();
                    boltSlot = null;
                }
                if (trailSlot && projectileNode)
                {
                    trailSlot.DisposeSlot();
                    trailSlot = null;
                }
                else
                {
                    trailSlot = null;
                }
                if (projectileNode)
                {
                    Object.Destroy(projectileNode);
                    projectileNode = null;
                }

                busyHost = null;
                flightHost = null;
                graphAddress = null;
                passiveAddress = null;
                shot = null;
                muzzle = default;
                source = default;
                aim = default;
                targets = null;
                castHits = null;
                externalTargets = default;
                impact = null;
                fixedDestination = null;
                onDestinationReached = null;
                piercing = null;
                trajectory = null;
                previousLeg = null;
                pendingHitContext = null;
                pendingNested = null;
                legQuery = default;
                legContact = default;
                phase = Phase.None;

                if (sharedVisited)
                {
                    visited = new HashSet<ulong>();
                    sharedVisited = false;
                }
                else
                {
                    visited.Clear();
                }

                if (!inPool && Pool.Count < 128)
                {
                    inPool = true;
                    Pool.Push(this);
                }
            }
        }
    }
}
