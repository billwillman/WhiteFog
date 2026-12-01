using System.Collections;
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
            if (cue == null || (cue.onTarget && target == null && !SkillPresentationTargets.UsesRule(this))) return;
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
            if (stage == 1) return new OriginalSkillGraph.EffectCue { prefab = graph.castEffect, bone = "root", followBone = true };
            if (stage == 2) return new OriginalSkillGraph.EffectCue { prefab = graph.weaponEffect, bone = graph.weaponBone,
                followBone = true, followRotation = true, duration = graph.weaponSeconds };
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
            var actor = SkillPlayback.FindActor(cue.onTarget ? recipient : source);
            if (SkillPresentationTargets.UsesRule(this))
            {
                foreach (var selected in SkillPresentationTargets.Select(this, state)) ShowCue(host, cue, selected);
            }
            else if (actor && actor.AvailableForInteraction) ShowCue(host, cue, actor);
            if (!cue.triggerHit || recipient == null || impact == null || !actor || !actor.AvailableForInteraction) return;

            var anchor = Anchor(actor, cue.bone);
            var point = CuePoint(actor, anchor, cue.bone);
            var facing = cue.followRotation ? anchor.rotation : actor.transform.rotation;
            var hitTarget = new SkillEntityHandle(recipient);
            var anchorOwner = new SkillEntityHandle(actor);
            void TestHit()
            {
                var target = hitTarget.Actor;
                if (!target) return;
                var center = point;
                var owner = cue.followBone ? anchorOwner.Actor : null;
                if (owner) center = Anchor(owner, cue.bone).position;
                if (SkillProjectile.OverlapsTarget(target, center, facing, cue.hitBoxSize, ~0))
                    impact(target.mData, center);
            }
            if (cue.hitDelay > 0) host.ProjectileHost().Schedule(DelayedHit(cue.hitDelay, TestHit));
            else TestHit();
        }

        private static Vector3 CuePoint(EntityComponent actor, Transform anchor, string bone) =>
            bone == "vfx_p_hit" && anchor.name != bone ? SkillPlayback.Position(actor.mData, actor) : anchor.position;

        private static void ShowCue(SkillPlayback host, OriginalSkillGraph.EffectCue cue, EntityComponent actor)
        {
            var anchor = Anchor(actor, cue.bone);
            var point = CuePoint(actor, anchor, cue.bone);
            var fx = Spawn(cue.prefab, point, cue.followRotation ? anchor.rotation : actor.transform.rotation,
                cue.followBone && cue.followRotation ? anchor : null, cue.duration <= 0, actor.gameObject.scene);
            if (fx && cue.duration > 0) Object.Destroy(fx, cue.duration);
            if (fx && cue.followBone && !cue.followRotation)
                host.ProjectileHost().Schedule(FollowPosition(fx.transform, anchor));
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
                var binding = motion;
                if (binding == null)
                {
                    var clip = graph ? graph.castMotion : null;
                    if (legacyMotion == null || !ReferenceEquals(legacyMotion.clip, clip))
                        legacyMotion = SkillMotion.For(this, graph);
                    binding = legacyMotion;
                }
                void PlayMotion(EntityComponent actor)
                {
                    state.RecordSocketMotion(actor.mData, Uid);
                    if (!binding.Play(actor.SkillAnimator, state, out var error) && error != null)
                        Debug.LogWarning(instance.mGraph.name + " · " + Uid + " · " + error, actor);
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
                    var castRoot = ActorRoot(caster.transform);
                    var cast = Spawn(graph.castEffect, castRoot.position, castRoot.rotation, scene: caster.gameObject.scene);
                    if (cast) SkillPlayback.On(instance).ProjectileHost().Schedule(FollowPosition(cast.transform, castRoot));
                    break;
                case 2:
                    var bones = caster.GetComponentsInChildren<Transform>(true);
                    var hand = System.Array.Find(bones, bone => bone.name == graph.weaponBone);
                    if (hand && graph.weaponEffect)
                    {
                        double startedAt = CombatClock.Now();
                        var weapon = Object.Instantiate(graph.weaponEffect, hand, false);
                        SkillEffectPlaybackTime.Bind(weapon, startedAt);
                        SkillPlayback.EnsureResourceLoader(weapon);
                        SkillPlayback.TrackTemporaryObject(weapon);
                        weapon.SetActive(true);
                        Object.Destroy(weapon, graph.weaponSeconds);
                    }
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

        internal static GameObject Spawn(GameObject prefab, Vector3 at, Quaternion facing, Transform parent = null,
            bool timed = true, Scene scene = default)
        {
            if (!prefab) return null;
            double startedAt = CombatClock.Now();
            var effect = Object.Instantiate(prefab, at, facing, parent);
            if (!parent && scene.IsValid() && effect.scene != scene)
                SceneManager.MoveGameObjectToScene(effect, scene);
            SkillEffectPlaybackTime.Bind(effect, startedAt);
            SkillPlayback.EnsureResourceLoader(effect);
            SkillPlayback.TrackTemporaryObject(effect);
            effect.SetActive(true);
            if (timed)
            {
                // 原作轨道未指定时长时，BaseEffect 按预制体的 mMaxTime 回收。
                if (prefab.TryGetComponent<OriginalEffectLifetime>(out var lifetime))
                {
                    Object.Destroy(effect, lifetime.seconds);
                    return effect;
                }
                float seconds = .1f;
                foreach (var system in effect.GetComponentsInChildren<ParticleSystem>(true))
                {
                    var settings = system.main;
                    seconds = Mathf.Max(seconds, settings.startDelay.constantMax + settings.duration + settings.startLifetime.constantMax);
                }
                Object.Destroy(effect, seconds);
            }
            return effect;
        }

        internal static Transform ActorRoot(Transform actor)
        {
            var animator = actor.GetComponentInChildren<Animator>();
            if (!animator) return actor;
            var root = animator.transform.Find("root");
            return root ? root : actor;
        }

        private static IEnumerator FollowPosition(Transform effect, Transform anchor)
        {
            while (effect && anchor)
            {
                effect.position = anchor.position;
                yield return null;
            }
        }

    }
}
