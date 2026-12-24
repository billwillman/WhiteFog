using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SoftKitty
{
    [UnityEngine.Scripting.Preserve]
    public sealed class OriginalSkillVisualAction : Action
    {
        [System.NonSerialized] private SkillMotion legacyMotion;

        public OriginalSkillVisualAction() { }
        private OriginalSkillVisualAction(Action data) : base(data) { }
        [UnityEngine.Scripting.Preserve]
        public OriginalSkillVisualAction InitAction(Action data) => new OriginalSkillVisualAction(data);

        public override void Run(GraphInstance instance, GraphRuntimeState state)
        {
            if (state.sampledPoint.hasValue && samplePointFilterMode != SamplePointFilterMode.EveryPoint &&
                !SampleAreaPointsAction.MatchesPointFilter(this, state.sampledPoint.index, state.sampledPoint.count))
                return;
            if (IntValues[0] == 3) { ProjectileAction.Schedule(this, instance, state); return; }
            if (IntValues[0] != 6) { base.Run(instance, state); return; }

            var caster = SkillPlayback.ReadEntity(this, 1, state);
            var target = SkillPlayback.ReadEntity(this, 2, state);
            var graph = instance.mGraph as OriginalSkillGraph;
            if (caster == null) return;
            var host = SkillPlayback.On(instance);
            state.NodeStates[NodeIndex].lastBool = true;
            var fallback = host.OriginalProjectileImpact;
            var cue = EffectFor(this, graph);
            bool usesSampledPoint = sampledPointUsage == SampledPointUsageMode.AtSampledPoint && state.sampledPoint.hasValue;
            if (cue == null || (!usesSampledPoint && cue.onTarget && target == null && !SkillPresentationTargets.UsesRule(this))) return;
            var dealer = new SkillEntityHandle(caster);
            var aimed = new SkillEntityHandle(target);
            uint ordinal = 0;
            host.ScheduleReleases(state, caster, WaitTime, FormulaImpactAction.SegmentCount(this), Interval,
                () =>
                {
                    var release = state.ForRelease(Uid, ordinal++);
                    if (!ConditionsMet(ref release)) return;
                    var onHit = cue.triggerHit ? ProjectileAction.ContactHandler(this, instance.mGraph, host.ProjectileHost(), release, dealer.Value, fallback, effectContact: true) : null;
                    PlayCue(host, cue, dealer.Value, aimed.Value, onHit, release);
                });
        }

        public static OriginalSkillGraph.EffectCue EffectFor(Action node, OriginalSkillGraph graph)
        {
            if (node.visualEffect != null) return node.visualEffect;
            int stage = node.IntValues.Count > 0 ? node.IntValues[0] : 0;
            if (!graph) return new OriginalSkillGraph.EffectCue();
            if (stage == 1) return new OriginalSkillGraph.EffectCue
            {
                prefabBinding = graph.castEffectBinding?.Copy(),
                bone = "root",
                followBone = true,
                duration = graph.castSeconds
            };
            if (stage == 2) return new OriginalSkillGraph.EffectCue
            {
                prefabBinding = graph.weaponEffectBinding?.Copy(),
                bone = graph.weaponBone,
                followBone = true,
                followRotation = true,
                duration = graph.weaponSeconds
            };
            int index = node.IntValues.Count > 1 ? node.IntValues[1] : -1;
            if (index < 0 || index >= graph.effects.Length || graph.effects[index] == null) return null;
            var cue = graph.effects[index].Copy();
            cue.triggerHit = cue.onTarget;
            return cue;
        }

        internal static Transform Anchor(EntityComponent actor, string name)
        {
            if (string.IsNullOrEmpty(name)) return actor.transform;
            foreach (var bone in actor.GetComponentsInChildren<Transform>())
                if (bone.name == name) return bone;
            if (name == "weapon_r")
                foreach (var bone in actor.GetComponentsInChildren<Transform>())
                    if (bone.name == "Bip01 R Hand") return bone;
            return ActorRoot(actor.transform);
        }

        private void PlayCue(SkillPlayback host, OriginalSkillGraph.EffectCue cue, Entity source, Entity recipient,
            System.Action<Entity, Vector3> impact, GraphRuntimeState state)
        {
            if (sampledPointUsage == SampledPointUsageMode.AtSampledPoint && state.sampledPoint.hasValue)
            {
                PlayCueAtSampledPoint(host, cue, source, impact, state);
                return;
            }
            var actor = SkillPlayback.FindActor(cue.onTarget ? recipient : source);
            if (SkillPresentationTargets.UsesRule(this))
            {
                foreach (var selected in SkillPresentationTargets.Select(this, state)) ShowCue(host, cue, selected);
            }
            else if (actor && (actor.AvailableForInteraction || state.AllowsPresentation(actor.RegisteredRuntimeId))) ShowCue(host, cue, actor);
            if (!cue.triggerHit || recipient == null || impact == null || !actor || !actor.AvailableForInteraction) return;

            var anchor = Anchor(actor, cue.bone);
            var baseFacing = cue.followRotation ? anchor.rotation : actor.transform.rotation;
            Quaternion rotOffset = cue.HasRotation ? Quaternion.Euler(cue.rotation) : Quaternion.identity;
            var point = CuePoint(actor, anchor, cue.bone) + (cue.HasOffset ? baseFacing * cue.offset : Vector3.zero);
            var facing = cue.HasRotation ? baseFacing * rotOffset : baseFacing;
            var hitTarget = new SkillEntityHandle(recipient);
            var anchorOwner = new SkillEntityHandle(actor);
            void TestHit()
            {
                var target = hitTarget.Actor;
                if (!target) return;
                var center = point;
                var hitFacing = facing;
                var owner = cue.followBone ? anchorOwner.Actor : null;
                if (owner)
                {
                    var liveAnchor = Anchor(owner, cue.bone);
                    var liveBaseFacing = cue.followRotation ? liveAnchor.rotation : owner.transform.rotation;
                    center = CuePoint(owner, liveAnchor, cue.bone) + (cue.HasOffset ? liveBaseFacing * cue.offset : Vector3.zero);
                    hitFacing = cue.HasRotation ? liveBaseFacing * rotOffset : liveBaseFacing;
                }
                if (SkillProjectile.OverlapsTarget(target, center, hitFacing, cue.EffectiveHitBoxSize, ~0))
                    impact(target.mData, center);
            }
            if (cue.hitDelay > 0)
            {
                var timer = state.detachedDerived ? host : host.ProjectileHost();
                if (GameSkillPaths.UseCoroutineFreeScheduler)
                    SkillScheduler.ScheduleDelayCallback(timer, cue.hitDelay, TestHit, timer);
                else
                    timer.Schedule(DelayedHit(cue.hitDelay, TestHit));
            }
            else TestHit();
        }

        internal static Vector3 CuePoint(EntityComponent actor, Transform anchor, string bone) =>
            bone == "vfx_p_hit" && anchor.name != bone ? SkillPlayback.Position(actor.mData, actor) : anchor.position;

        private static void ShowCue(SkillPlayback host, OriginalSkillGraph.EffectCue cue, EntityComponent actor)
        {
            if (cue?.prefabBinding == null || !cue.prefabBinding.TryGetAddress(out string address) || !actor)
                return;

            var anchor = Anchor(actor, cue.bone);
            var baseFacing = cue.followRotation ? anchor.rotation : actor.transform.rotation;
            Quaternion rotOffset = cue.HasRotation ? Quaternion.Euler(cue.rotation) : Quaternion.identity;
            var point = CuePoint(actor, anchor, cue.bone) + (cue.HasOffset ? baseFacing * cue.offset : Vector3.zero);
            var facing = cue.HasRotation ? baseFacing * rotOffset : baseFacing;
            Vector3 effectScale = Vector3.one * cue.EffectiveScale;
            double startedAt = CombatClock.Now();

            if (!cue.followBone)
            {
                SkillWorldEffectPlayback.Spawn(
                    actor.gameObject.scene,
                    address,
                    point,
                    facing,
                    effectScale,
                    cue.duration,
                    startedAt);
                return;
            }

            var actorHandle = new SkillEntityHandle(actor);
            string boneName = cue.bone ?? "";
            Vector3 localOffset = cue.offset;

            if (cue.followRotation)
            {
                SkillOwnedPrefabSlot.Create(
                    actor.ResourceLoader,
                    anchor,
                    "技能挂点特效",
                    address,
                    startedAt,
                    timed: true,
                    configuredDuration: cue.duration,
                    applyCatchUp: true,
                    scale: effectScale,
                    resetRootPose: true,
                    onSpawned: spawned =>
                    {
                        var liveActor = actorHandle.Actor;
                        if (!liveActor || !spawned || !spawned.transform.parent) return;
                        var slotRoot = spawned.transform.parent;
                        var liveAnchor = Anchor(liveActor, boneName);
                        if (liveAnchor && slotRoot.parent != liveAnchor)
                            slotRoot.SetParent(liveAnchor, false);
                        if (liveAnchor)
                        {
                            slotRoot.position = CuePoint(liveActor, liveAnchor, boneName) +
                                (localOffset != Vector3.zero ? liveAnchor.rotation * localOffset : Vector3.zero);
                            slotRoot.rotation = liveAnchor.rotation * rotOffset;
                        }
                    },
                    beforeBegin: s =>
                    {
                        s.BindBoneParent(boneName, localOffset, rotOffset);
                        s.transform.SetPositionAndRotation(point, facing);
                    });
                return;
            }

            SkillOwnedPrefabSlot.Create(
                actor.ResourceLoader,
                null,
                "技能跟随特效",
                address,
                startedAt,
                timed: true,
                configuredDuration: cue.duration,
                applyCatchUp: true,
                scale: effectScale,
                resetRootPose: true,
                beforeBegin: s =>
                {
                    s.transform.SetPositionAndRotation(point, facing);
                    s.BindActorFollow(actorHandle, boneName, localOffset);
                });
        }

        private void PlayCueAtSampledPoint(SkillPlayback host, OriginalSkillGraph.EffectCue cue, Entity source,
            System.Action<Entity, Vector3> impact, GraphRuntimeState state)
        {
            var pt = state.sampledPoint;
            var baseFacing = pt.rotation;
            Quaternion rotOffset = cue.HasRotation ? Quaternion.Euler(cue.rotation) : Quaternion.identity;
            Vector3 point = pt.position + (cue.HasOffset ? baseFacing * cue.offset : Vector3.zero);
            Quaternion facing = cue.HasRotation ? baseFacing * rotOffset : baseFacing;
            Scene scene = host ? host.gameObject.scene : SceneManager.GetActiveScene();

            if (cue.prefabBinding != null && cue.prefabBinding.TryGetAddress(out string address))
            {
                SkillWorldEffectPlayback.Spawn(
                    scene,
                    address,
                    point,
                    facing,
                    Vector3.one * cue.EffectiveScale,
                    cue.duration,
                    CombatClock.Now());
            }

            if (!cue.triggerHit || impact == null || !host) return;
            var dealerHandle = new ProjectileSource(source);
            Vector3 boxSize = cue.EffectiveHitBoxSize;
            PhysicsScene physics = scene.GetPhysicsScene();
            var externalScope = state.EffectiveExternalTargets;
            void TestAreaHit()
            {
                var visited = new HashSet<ulong>();
                var query = new SkillProjectile.HitQuery(null, dealerHandle, default(SkillEntityHandle), physics, visited, enemiesOnly: true, externalTargets: externalScope);
                EntityComponent struck;
                while ((struck = SkillProjectile.Sweep(query, point, point, facing, boxSize, ~0, out _, true)))
                {
                    visited.Add(struck.mData.RuntimeId);
                    impact(struck.mData, point);
                }
            }
            if (cue.hitDelay > 0f)
            {
                var timer = state.detachedDerived ? host : host.ProjectileHost();
                if (GameSkillPaths.UseCoroutineFreeScheduler)
                    SkillScheduler.ScheduleDelayCallback(timer, cue.hitDelay, TestAreaHit, timer);
                else
                    timer.Schedule(DelayedHit(cue.hitDelay, TestAreaHit));
            }
            else TestAreaHit();
        }

        private static IEnumerator DelayedHit(float delay, System.Action test)
        {
            yield return new WaitForSeconds(delay);
            test();
        }

        public override void Execute(GraphRuntimeState state)
        {
            var instance = state.RootState.RootInstance.GetComponent<GraphInstance>();
            var graph = instance.mGraph as OriginalSkillGraph;
            var caster = SkillPlayback.FindActor(SkillPlayback.ReadEntity(this, 1, state));
            if (!caster) return;
            if (IntValues[0] == 0)
            {
                state.includeWallMotionDuration = state.CountsWallMotion(this);
                var binding = motion;
                if (binding == null)
                {
                    if (legacyMotion == null ||
                        !SkillAnimationClipBinding.Same(legacyMotion.clipBinding, graph ? graph.castMotionBinding : null) ||
                        !ReferenceEquals(legacyMotion.transientClip, graph ? graph.transientCastMotion : null))
                        legacyMotion = SkillMotion.For(this, graph);
                    binding = legacyMotion;
                }
                void PlayMotion(EntityComponent actor)
                {
                    if (!binding.isBaseAnimation && state.detachedDerived && actor.RegisteredRuntimeId == state.CasterSnapshot?.DealerId &&
                        HitReactionClipPlayer.HasCastMotion(actor)) return;
                    if (!binding.isBaseAnimation || state.socketMotions == null || !state.socketMotions.ContainsKey(actor.RegisteredRuntimeId))
                        state.RecordSocketMotion(actor.mData, Uid);
                    string context = instance.mGraph.name + " · " + Uid;
                    if (!actor.PlaySkillMotion(binding, state, out var error, context) && error != null)
                        Debug.LogWarning(context + " · " + error, actor);
                }
                if (SkillPresentationTargets.UsesRule(this))
                {
                    foreach (var selected in SkillPresentationTargets.Select(this, state)) PlayMotion(selected);
                }
                else PlayMotion(caster);
                return;
            }
            var target = SkillPlayback.FindActor(SkillPlayback.ReadEntity(this, 2, state));
            if (!target && IntValues[0] == 3 && !SkillProjectile.CanFindOwnTarget(this)) return;
            if ((IntValues[0] == 1 || IntValues[0] == 2) && (visualEffect != null || !graph || SkillPresentationTargets.UsesRule(this)))
            {
                var effect = EffectFor(this, graph);
                if (effect != null) PlayCue(SkillPlayback.On(instance), effect, caster.mData, target ? target.mData : null, null, state);
                return;
            }
            switch (IntValues[0])
            {
                case 1:
                case 2:
                    var legacyCue = EffectFor(this, graph);
                    if (legacyCue != null)
                        PlayCue(SkillPlayback.On(instance), legacyCue, caster.mData, target ? target.mData : null, null, state);
                    break;
                case 3:
                    ProjectileAction.LaunchNow(this, state);
                    break;
                case 6:
                    var cue = EffectFor(this, graph);
                    if (cue != null)
                    {
                        var host = SkillPlayback.On(instance);
                        var onHit = cue.triggerHit ? ProjectileAction.ContactHandler(this, instance.mGraph, host.ProjectileHost(), state, caster.mData, host.OriginalProjectileImpact, effectContact: true) : null;
                        PlayCue(host, cue, caster.mData, target ? target.mData : null, onHit, state);
                    }
                    break;
            }
        }

        internal static Transform ActorRoot(Transform actor)
        {
            var animator = actor.GetComponentInChildren<Animator>();
            if (!animator) return actor;
            var root = animator.transform.Find("root");
            return root ? root : actor;
        }

    }
}
