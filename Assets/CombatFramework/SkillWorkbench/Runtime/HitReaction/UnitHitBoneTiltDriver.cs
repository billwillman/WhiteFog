using System;
using System.Collections.Generic;
using UnityEngine;

namespace SoftKitty
{
    // Restoration and application need different Unity execution orders, so the hooks are separate behaviours.
    public static class UnitHitBoneTiltDriver
    {
        private struct Pose
        {
            public int boneId;
            public Quaternion savedPreTiltLocalRotation;
            public bool hasSavedPose;
        }

        // Owned by the actor, never by the static reaction registry.
        internal sealed class Rig
        {
            internal Transform first, second;
            internal float a, b;
            internal int revision, animatorId, avatarId;
        }

        private sealed class Tilt
        {
            public int scene, startedFrame;
            public ulong ownerId, runId;
            public bool yieldToAnimation, waitedForModel, countDuration;
            public Vector3 worldAxis;
            public float angle, duration, remaining;
            public Pose first, second;
        }

        private static readonly Dictionary<ulong, Tilt> states = new();
        private static readonly string[] commonNames = {
            "Bip01 Spine1", "Bip01 Spine", "mixamorig:Spine1", "Spine1", "Spine_02", "Spine", "Chest", "Body", "Torso", "pelvis"
        };

        public static void Apply(ulong victimRuntimeId, Vector3 hitDirection, float degrees = 32f,
            float duration = .5f, ulong reactionRunId = 0) =>
            Apply(victimRuntimeId, hitDirection, degrees, duration, reactionRunId, victimRuntimeId, false);

        internal static void Apply(ulong victimRuntimeId, Vector3 hitDirection, float degrees, float duration,
            ulong reactionRunId, ulong reactionOwnerId, bool yieldToAnimation, bool countDuration = false)
        {
            var actor = GameManager.FindEntityInstance(victimRuntimeId);
            if (reactionOwnerId == 0) reactionOwnerId = victimRuntimeId;
            if (!actor || duration <= 0 || (reactionRunId != 0 && HitReactionRunner.IsReactionInterrupted(reactionOwnerId, reactionRunId))) return;
            var runner = HitReactionRunner.For(actor.gameObject.scene);
            if (!runner.TryGetComponent<HitTiltRestore>(out _)) runner.gameObject.AddComponent<HitTiltRestore>();
            if (!runner.TryGetComponent<HitTiltApply>(out _)) runner.gameObject.AddComponent<HitTiltApply>();
            if (!states.TryGetValue(victimRuntimeId, out var tilt))
                states.Add(victimRuntimeId, tilt = new Tilt { scene = actor.gameObject.scene.handle });
            var flat = Vector3.ProjectOnPlane(hitDirection, Vector3.up).normalized;
            if (flat == Vector3.zero) flat = Vector3.forward;
            tilt.worldAxis = Vector3.Cross(Vector3.up, flat).normalized;
            tilt.angle = Mathf.Clamp(degrees, 0f, 55f);
            tilt.duration = Mathf.Min(.7f, duration + tilt.remaining);
            tilt.remaining = tilt.duration;
            tilt.startedFrame = Time.frameCount;
            tilt.ownerId = reactionOwnerId;
            tilt.runId = reactionRunId;
            if (victimRuntimeId != reactionOwnerId) HitReactionRunner.TrackMotion(reactionOwnerId, reactionRunId, victimRuntimeId);
            tilt.yieldToAnimation = yieldToAnimation;
            tilt.waitedForModel = false;
            tilt.countDuration = countDuration && victimRuntimeId == reactionOwnerId;
        }

        private static void Restore(EntityComponent actor, Tilt tilt)
        {
            if ((!tilt.first.hasSavedPose && !tilt.second.hasSavedPose) || !actor) return;
            var rig = SkillActorBindings.For(actor).TiltRig;
            if (rig != null)
            {
                RestoreBone(actor.transform, rig.first, tilt.first);
                RestoreBone(actor.transform, rig.second, tilt.second);
            }
            tilt.first.hasSavedPose = tilt.second.hasSavedPose = false;
        }

        private static void RestoreBone(Transform owner, Transform bone, Pose pose)
        {
            if (pose.hasSavedPose && bone && bone.GetInstanceID() == pose.boneId && bone.IsChildOf(owner))
                bone.localRotation = pose.savedPreTiltLocalRotation;
        }

        private static void Rotate(Transform bone, Vector3 axis, float angle, ref Pose pose)
        {
            if (!bone) return;
            pose.savedPreTiltLocalRotation = bone.localRotation;
            pose.hasSavedPose = true;
            pose.boneId = bone.GetInstanceID();
            var parent = bone.parent ? bone.parent.rotation : Quaternion.identity;
            var localDelta = Quaternion.Inverse(parent) * Quaternion.AngleAxis(angle, axis) * parent;
            bone.localRotation = localDelta * pose.savedPreTiltLocalRotation;
        }

        private static Transform Named(Transform[] bones, string name)
        {
            if (!string.IsNullOrEmpty(name))
                foreach (var bone in bones)
                    if (string.Equals(bone.name, name, StringComparison.OrdinalIgnoreCase)) return bone;
            return null;
        }

        private static void AddBone(Transform bone, float weight, Transform actorRoot,
            ref Transform first, ref float a, ref Transform second, ref float b)
        {
            if (!bone || bone == actorRoot || bone == first || weight <= 0f) return;
            if (!first) { first = bone; a = weight; }
            else if (!second) { second = bone; b = weight; }
        }

        private static void BindRig(EntityComponent actor, Animator animator, Rig rig)
        {
            var root = animator ? animator.transform : actor.transform;
            var bones = root.GetComponentsInChildren<Transform>(false);
            var character = GameSkillPaths.Current?.FindCharacter(actor);
            Transform first = null, second = null;
            float a = 0, b = 0;
            bool human = animator && animator.avatar && animator.isHuman;
            if (character && character.hitTiltBones != null)
                foreach (var item in character.hitTiltBones)
                {
                    if (item == null) continue;
                    var bone = Named(bones, item.boneName);
                    if (!bone && human && item.humanBone != HumanBodyBones.LastBone)
                        bone = animator.GetBoneTransform(item.humanBone);
                    AddBone(bone, item.weight, actor.transform, ref first, ref a, ref second, ref b);
                    if (second) break;
                }
            if (!first && human)
            {
                var chest = animator.GetBoneTransform(HumanBodyBones.Chest);
                if (!chest) chest = animator.GetBoneTransform(HumanBodyBones.UpperChest);
                AddBone(animator.GetBoneTransform(HumanBodyBones.Spine), .3f, actor.transform, ref first, ref a, ref second, ref b);
                AddBone(chest, .7f, actor.transform, ref first, ref a, ref second, ref b);
            }
            if (!first)
                foreach (var name in commonNames)
                {
                    AddBone(Named(bones, name), 1f, actor.transform, ref first, ref a, ref second, ref b);
                    if (second) break;
                }
            if (!first)
            {
                foreach (var skin in root.GetComponentsInChildren<SkinnedMeshRenderer>())
                {
                    var mesh = skin.sharedMesh;
                    if (!mesh || !mesh.isReadable) continue;
                    var skeletonRoot = skin.rootBone ? skin.rootBone : root;
                    var skinBones = skin.bones;
                    var weights = mesh.GetAllBoneWeights();
                    for (int i = 0; i < weights.Length; i++)
                    {
                        int index = weights[i].boneIndex;
                        if (weights[i].weight <= 0f || index < 0 || index >= skinBones.Length) continue;
                        var bone = skinBones[index];
                        if (bone && bone.parent == skeletonRoot && bone.IsChildOf(root) && bone.position.y > skeletonRoot.position.y)
                            AddBone(bone, 1f, actor.transform, ref first, ref a, ref second, ref b);
                        if (first) break;
                    }
                    if (first) break;
                }
            }
            rig.first = first;
            rig.second = second;
            rig.a = a;
            rig.b = b;
        }

        private static bool Invalid(Transform bone, Transform owner) =>
            !ReferenceEquals(bone, null) && (!bone || !bone.gameObject.activeInHierarchy || !bone.IsChildOf(owner));

        private static void ApplyPose(EntityComponent actor, Tilt tilt)
        {
            var bindings = SkillActorBindings.For(actor);
            var animator = bindings.ActiveAnimator();
            int animatorId = animator ? animator.GetInstanceID() : 0;
            int avatarId = animator && animator.avatar ? animator.avatar.GetInstanceID() : 0;
            var rig = bindings.TiltRig ??= new Rig();
            if (rig.revision != bindings.Revision || rig.animatorId != animatorId || rig.avatarId != avatarId ||
                Invalid(rig.first, actor.transform) || Invalid(rig.second, actor.transform))
            {
                BindRig(actor, animator, rig);
                rig.revision = bindings.Revision;
                rig.animatorId = animatorId;
                rig.avatarId = avatarId;
            }
            if (!rig.first) return;
            float angle = tilt.angle * Mathf.SmoothStep(0, 1, tilt.remaining / tilt.duration);
            Rotate(rig.first, tilt.worldAxis, angle * rig.a / (rig.a + rig.b), ref tilt.first);
            Rotate(rig.second, tilt.worldAxis, angle * rig.b / (rig.a + rig.b), ref tilt.second);
        }

        internal static void Tick(int scene, bool afterAnimation, List<ulong> keys)
        {
            keys.Clear();
            foreach (var pair in states) if (pair.Value.scene == scene) keys.Add(pair.Key);
            foreach (var id in keys)
            {
                var tilt = states[id];
                var actor = GameManager.FindEntityInstance(id);
                if (!actor || tilt.remaining <= 0f || (tilt.runId != 0 && HitReactionRunner.IsReactionInterrupted(tilt.ownerId, tilt.runId)))
                {
                    Clear(id, actor);
                    continue;
                }
                var clip = tilt.yieldToAnimation ? SkillActorBindings.For(actor).Reaction : null;
                if (clip)
                {
                    if (clip.HasMatchedMotion) { Clear(id, actor); continue; }
                    if (afterAnimation && clip.IsWaitingForModel) { tilt.waitedForModel = true; continue; }
                }
                if (!afterAnimation) Restore(actor, tilt);
                else
                {
                    if (tilt.waitedForModel)
                    {
                        if (tilt.countDuration) HitReactionRunner.ExtendActiveReactionDuration(id, tilt.runId, tilt.remaining);
                        tilt.waitedForModel = false;
                    }
                    else if (tilt.startedFrame != Time.frameCount)
                        tilt.remaining -= UnitHitLagDriver.EffectiveDeltaTime(id);
                    if (tilt.remaining > 0f) ApplyPose(actor, tilt);
                    else Clear(id, actor);
                }
            }
        }

        internal static void Clear(ulong id, EntityComponent actor)
        {
            if (!states.TryGetValue(id, out var tilt)) return;
            Restore(actor, tilt);
            if (actor) SkillActorBindings.For(actor).TiltRig = null;
            states.Remove(id);
        }

        internal static void EndRun(ulong owner, ulong run)
        {
            if (states.TryGetValue(owner, out var tilt) && tilt.runId == run) Clear(owner, GameManager.FindEntityInstance(owner));
        }

        internal static void ClearScene(int scene)
        {
            foreach (var id in new List<ulong>(states.Keys))
                if (states[id].scene == scene) Clear(id, GameManager.FindEntityInstance(id));
        }

        public static void ClearAll()
        {
            foreach (var id in new List<ulong>(states.Keys)) Clear(id, GameManager.FindEntityInstance(id));
        }
    }
}
