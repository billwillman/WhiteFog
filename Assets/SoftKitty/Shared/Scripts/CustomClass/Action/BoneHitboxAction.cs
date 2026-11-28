using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SoftKitty
{
    [System.Serializable]
    public sealed class SkillBoneHitbox
    {
        public GameObject prefab;
        public BoxCollider box;
        public float seconds = .15f;
        public int limit;
        public SkillBoneHitbox Copy() => (SkillBoneHitbox)MemberwiseClone();

        public static string RelativePath(Transform root, Transform child)
        {
            var path = new Stack<string>();
            while (child && child != root)
            {
                path.Push(child.name);
                child = child.parent;
            }
            return child ? string.Join("/", path) : null;
        }

        internal BoxCollider Resolve(EntityComponent caster)
        {
            if (!box || !prefab || box.enabled) return null;
            string path = RelativePath(prefab.transform, box.transform);
            if (path == null) return null;
            // Prefer the complete prefab path; an actor model can also be renamed when equipped.
            BoxCollider best = null;
            int highest = 0, matches = 0;
            foreach (var candidate in caster.GetComponentsInChildren<BoxCollider>(true))
            {
                if (candidate.enabled || !candidate.gameObject.activeInHierarchy) continue;
                string actual = RelativePath(caster.transform, candidate.transform);
                string full = (caster.name + "/" + actual).TrimEnd('/').Replace("(Clone)", "");
                string asset = path.Length == 0 ? prefab.name : prefab.name + "/" + path;
                int rank = full == asset || full.EndsWith("/" + asset, System.StringComparison.Ordinal) ? 2 :
                    path.Length > 0 && (actual == path || actual.EndsWith("/" + path, System.StringComparison.Ordinal)) ? 1 : 0;
                if (rank == 0 || rank < highest) continue;
                if (rank > highest) { highest = rank; matches = 0; }
                best = candidate;
                matches++;
            }
            return matches == 1 ? best : null;
        }
    }

    [UnityEngine.Scripting.Preserve]
    public sealed class BoneHitboxAction : Action
    {
        public BoneHitboxAction() { }
        private BoneHitboxAction(Action data) : base(data) { }
        [UnityEngine.Scripting.Preserve]
        public BoneHitboxAction InitAction(Action data) => new BoneHitboxAction(data);

        public override void Run(GraphInstance instance, GraphRuntimeState state)
        {
            var source = SkillPlayback.ReadEntity(this, 1, state);
            if (source == null) return;
            var host = SkillPlayback.On(instance);
            state.NodeStates[NodeIndex].lastBool = true;
            uint version = source.CastInterruptionVersion;
            uint ordinal = 0;
            host.ScheduleReleases(state, source, WaitTime, FormulaImpactAction.SegmentCount(this), Interval, () =>
            {
                if (source.CastInterruptionVersion != version) return;
                var release = state.ForRelease(Uid, ordinal++);
                if (ConditionsMet(ref release)) Execute(release);
            });
        }

        public override void Execute(GraphRuntimeState state)
        {
            var caster = SkillPlayback.FindActor(SkillPlayback.ReadEntity(this, 1, state));
            if (!SkillProjectile.IsLive(caster) || state.CastInterrupted || boneHitbox == null || boneHitbox.seconds <= 0) return;
            var box = boneHitbox.Resolve(caster);
            if (!box)
            {
                Debug.LogWarning(Uid + " 找不到唯一的骨骼命中盒，请检查装备、挂点路径和 BoxCollider 是否已禁用。", caster);
                return;
            }
            var instance = state.RootState.RootInstance.GetComponent<GraphInstance>();
            var host = SkillPlayback.On(instance);
            var notify = ProjectileAction.ContactHandler(this, instance.mGraph, host, state, caster.mData, null, true);
            if (notify != null) host.SampleAfterAnimation(Window(caster, box, state, caster.mData.CastInterruptionVersion, notify));
        }

        private struct JointPose
        {
            public Vector3 position, scale;
            public Quaternion rotation;
            public float reach;
        }

        // Sample local joint rotations. The centre of an offset blade follows an arc even if the collider's own centre is zero.
        private static void Capture(Transform[] joints, JointPose[] frame, BoxCollider box)
        {
            var center = box.transform.TransformPoint(box.center);
            float halfDiagonal = Vector3.Scale(box.size, box.transform.lossyScale).magnitude * .5f;
            for (int i = 0; i < joints.Length; i++)
            {
                Transform joint = joints[i];
                frame[i] = new JointPose {
                    position = i == 0 ? joint.position : joint.localPosition,
                    rotation = i == 0 ? joint.rotation : joint.localRotation,
                    scale = i == 0 ? joint.lossyScale : joint.localScale,
                    reach = Vector3.Distance(joint.position, center) + halfDiagonal
                };
            }
        }

        private static void Sample(JointPose[] previous, JointPose[] current, float t, BoxCollider box,
            out Vector3 center, out Vector3 size, out Quaternion rotation)
        {
            Matrix4x4 pose = Matrix4x4.identity;
            rotation = Quaternion.identity;
            for (int i = 0; i < previous.Length; i++)
            {
                var from = previous[i];
                var to = current[i];
                var turn = Quaternion.Slerp(from.rotation, to.rotation, t);
                rotation *= turn;
                pose *= Matrix4x4.TRS(Vector3.Lerp(from.position, to.position, t), turn, Vector3.Lerp(from.scale, to.scale, t));
            }
            center = pose.MultiplyPoint3x4(box.center);
            var scale = pose.lossyScale;
            size = Vector3.Scale(box.size, new Vector3(Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z)));
        }

        private IEnumerator Window(EntityComponent caster, BoxCollider box, GraphRuntimeState state, uint version, System.Action<Entity, Vector3> notify)
        {
            var hit = new HashSet<Entity>();
            var query = new SkillProjectile.HitQuery(null, caster.mData, null, caster.gameObject.scene.GetPhysicsScene(), hit, enemiesOnly: true);
            var chain = new Stack<Transform>();
            for (var joint = box.transform; joint; joint = joint.parent)
            {
                chain.Push(joint);
                if (joint == caster.transform) break;
            }
            var joints = chain.ToArray();
            var previous = new JointPose[joints.Length];
            var current = new JointPose[joints.Length];
            Capture(joints, previous, box);
            float remaining = boneHitbox.seconds;
            float fraction = 1;
            while (box && box.gameObject.activeInHierarchy && SkillProjectile.IsLive(caster) && caster.mData.CastInterruptionVersion == version && !state.CastInterrupted)
            {
                for (int j = 1; j < joints.Length; j++)
                    if (!joints[j] || joints[j].parent != joints[j - 1]) yield break;
                Capture(joints, current, box);
                Sample(previous, current, 0, box, out var start, out var size, out _);
                float travel = 0;
                for (int j = 0; j < joints.Length; j++)
                    travel += Quaternion.Angle(previous[j].rotation, current[j].rotation) * Mathf.Deg2Rad * Mathf.Max(previous[j].reach, current[j].reach);
                float spacing = Mathf.Max(.001f, Mathf.Min(size.x, size.y, size.z) * .25f);
                int steps = Mathf.Clamp(Mathf.CeilToInt(fraction * travel / spacing), 1, 512);
                Physics.SyncTransforms();
                for (int i = 1; i <= steps; i++)
                {
                    Sample(previous, current, fraction * i / steps, box, out var end, out size, out var rotation);
                    EntityComponent actor;
                    while ((actor = SkillProjectile.Sweep(query, start, end, rotation, size, ~0, out float along, false)))
                    {
                        hit.Add(actor.mData);
                        state.castProjectileHits?.Add(actor.mData);
                        notify(actor.mData, Vector3.Lerp(start, end, along));
                        if ((boneHitbox.limit > 0 && hit.Count >= boneHitbox.limit) || state.CastInterrupted || !box || !SkillProjectile.IsLive(caster) || caster.mData.CastInterruptionVersion != version) yield break;
                        Physics.SyncTransforms();
                    }
                    start = end;
                }
                if (remaining <= 0) yield break;
                (previous, current) = (current, previous);
                yield return null;
                float dt = Time.deltaTime;
                fraction = dt > 0 ? Mathf.Min(1f, remaining / dt) : 0;
                remaining -= dt;
            }
        }
    }
}
