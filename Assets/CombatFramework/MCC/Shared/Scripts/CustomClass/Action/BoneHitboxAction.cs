using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SoftKitty
{
    [System.Serializable]
    [UnityEngine.Scripting.APIUpdating.MovedFrom(true, "SoftKitty", "Assembly-CSharp")]
    public sealed class SkillBoneHitbox
    {
        public SkillPrefabBinding prefabBinding;
        public string prefabRootName = "";
        public string boxRelativePath = "";
        public Vector3 boxSize;
        public bool hasBox;
        public float seconds = .15f;
        public int limit;

        public void ClearBox()
        {
            boxRelativePath = "";
            boxSize = Vector3.zero;
            hasBox = false;
        }

        public SkillBoneHitbox Copy()
        {
            var copy = (SkillBoneHitbox)MemberwiseClone();
            copy.prefabBinding = prefabBinding?.Copy();
            return copy;
        }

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

        public BoxCollider Resolve(Transform caster)
        {
            if (!caster || !hasBox) return null;
            string path = boxRelativePath ?? "";
            string rootName = prefabRootName ?? "";
            // Prefer the complete prefab path; an actor model can also be renamed when equipped.
            BoxCollider best = null;
            int highest = 0, matches = 0;
            foreach (var candidate in caster.GetComponentsInChildren<BoxCollider>(true))
            {
                if (candidate.enabled || !candidate.gameObject.activeInHierarchy) continue;
                string actual = RelativePath(caster.transform, candidate.transform);
                string full = (caster.name + "/" + actual).TrimEnd('/').Replace("(Clone)", "");
                string asset = path.Length == 0 ? rootName : (rootName.Length == 0 ? path : rootName + "/" + path);
                int rank = asset.Length > 0 && (full == asset || full.EndsWith("/" + asset, System.StringComparison.Ordinal)) ? 2 :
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
            var owner = new SkillEntityHandle(source);
            uint ordinal = 0;
            host.ScheduleReleases(state, source, WaitTime, FormulaImpactAction.SegmentCount(this), Interval, () =>
            {
                if (!state.detachedDerived && !state.RootState.isHitReaction && owner.Value?.CastInterruptionVersion != version) return;
                var release = state.ForRelease(Uid, ordinal++);
                if (ConditionsMet(ref release)) Execute(release);
            });
        }

        public override void Execute(GraphRuntimeState state)
        {
            var caster = SkillPlayback.FindActor(SkillPlayback.ReadEntity(this, 1, state));
            if (!SkillProjectile.IsLive(caster) || state.CastInterrupted || boneHitbox == null || boneHitbox.seconds <= 0) return;
            bool baked = socketBake?.enabled == true;
            var box = baked ? null : boneHitbox.Resolve(caster.transform);
            if (!baked && !box)
            {
                if (GameSkillPaths.UseAsyncPresentation)
                    Debug.LogError(Uid + " 角色或武器骨骼尚未加载就绪，不会在施法时触发加载，请为该骨骼命中盒节点勾选挂点烘焙（Bake）。", caster);
                else
                    Debug.LogWarning(Uid + " 找不到唯一的骨骼命中盒，请检查装备、挂点路径和 BoxCollider 是否已禁用。", caster);
                return;
            }
            var instance = state.RootState.RootInstance.GetComponent<GraphInstance>();
            var host = SkillPlayback.On(instance);
            var notify = ProjectileAction.ContactHandler(this, instance.mGraph, host, state, caster.mData, null, true);
            if (notify == null) return;
            ulong casterId = caster.mData.RuntimeId;
            int boxId = box ? box.GetInstanceID() : 0;
            if (box) SkillActorBindings.For(caster).RememberBox(box);
            uint version = caster.mData.CastInterruptionVersion;
            var hit = new HashSet<ulong>();
            var query = new SkillProjectile.HitQuery(null, caster.mData, null, caster.gameObject.scene.GetPhysicsScene(), hit, enemiesOnly: true);
            bool Sweep(Vector3 start, Vector3 end, Quaternion turn, Vector3 size)
            {
                EntityComponent actor;
                while ((actor = SkillProjectile.Sweep(query, start, end, turn, size, ~0, out float along, false)))
                {
                    hit.Add(actor.mData.RuntimeId);
                    state.castProjectileHits?.Add(actor.mData.RuntimeId);
                    notify(actor.mData, Vector3.Lerp(start, end, along));
                    if ((boneHitbox.limit > 0 && hit.Count >= boneHitbox.limit) || state.CastInterrupted ||
                        (!baked && !FindBox(casterId, boxId)) || !IsCurrent(casterId, state, version)) return false;
                    Physics.SyncTransforms();
                }
                return true;
            }
            if (baked)
            {
                if (!socketBake.Resolve(state, caster, instance, out var track, out var time, out _))
                {
                    Debug.LogWarning(Uid + " 本次动作没有对应的命中盒轨迹，请重新烘焙。", caster);
                    return;
                }
                host.SampleAfterAnimation(BakedWindow(casterId, state, version, instance, track, time, Sweep));
            }
            else host.SampleAfterAnimation(Window(casterId, boxId, state, version, Sweep));
        }

        private delegate bool SweepBox(Vector3 start, Vector3 end, Quaternion rotation, Vector3 size);

        private struct RootPose
        {
            public Vector3 position, scale;
            public Quaternion rotation;
            public RootPose(Transform root)
            {
                position = root.position;
                rotation = root.rotation;
                scale = root.lossyScale;
            }
            public SkillSocketBake.Sample World(SkillSocketBake.Sample local, RootPose next, float t)
            {
                var turn = Quaternion.Slerp(rotation, next.rotation, t);
                var stretch = Vector3.Lerp(scale, next.scale, t);
                return local.InWorld(Vector3.Lerp(position, next.position, t), turn, stretch);
            }
        }

        private IEnumerator BakedWindow(ulong casterId, GraphRuntimeState state, uint version,
            GraphInstance instance, SkillSocketBake.Track track, float start, SweepBox sweep)
        {
            if (!IsCurrent(casterId, state, version)) yield break;
            float previousSpeed = 1;
            if (track.useStateClock && !socketBake.Resolve(state, GameManager.FindEntityInstance(casterId), instance, out track, out start, out previousSpeed)) yield break;
            var root = new RootPose(GameManager.FindEntityInstance(casterId).transform);
            var last = root.World(track.Read(start), root, 0);
            Physics.SyncTransforms();
            if (!sweep(last.position, last.position, last.rotation, last.size)) yield break;
            float elapsed = 0, motionTime = start;
            while (IsCurrent(casterId, state, version))
            {
                yield return null;
                if (!IsCurrent(casterId, state, version)) yield break;
                float dt = UnitHitLagDriver.EffectiveDeltaTime(state.TimingOwnerId);
                if (dt <= 0) continue;
                var next = new RootPose(GameManager.FindEntityInstance(casterId).transform);
                float end = Mathf.Min(boneHitbox.seconds, elapsed + dt);
                float frameEnd = (end - elapsed) / dt;
                float timeAfterFrame = motionTime + dt;
                float speed = previousSpeed;
                var nextTrack = track;
                if (track.useStateClock && !socketBake.Resolve(state, GameManager.FindEntityInstance(casterId), instance, out nextTrack, out timeAfterFrame, out speed))
                {
                    Debug.LogWarning(Uid + " 当前 Animator 分支没有可用轨迹。", GameManager.FindEntityInstance(casterId));
                    yield break;
                }
                Physics.SyncTransforms();
                if (nextTrack == track)
                {
                    if (!SweepTrack(track, motionTime, Mathf.Lerp(motionTime,timeAfterFrame,frameEnd), root,next,0,frameEnd,sweep)) yield break;
                }
                else
                {
                    // Zero-duration state switches jump poses. Sweep each side of the switch separately.
                    float switchAt = speed != 0 ? Mathf.Clamp01(1f - timeAfterFrame / (dt * speed)) : 1;
                    float oldFraction = Mathf.Min(switchAt, frameEnd);
                    if (!SweepTrack(track,motionTime,motionTime+dt*previousSpeed*oldFraction,root,next,0,oldFraction,sweep)) yield break;
                    if (frameEnd >= switchAt && !SweepTrack(nextTrack,0,dt*speed*(frameEnd-switchAt),root,next,switchAt,frameEnd,sweep)) yield break;
                }
                if (end >= boneHitbox.seconds) yield break;
                elapsed = end;
                track = nextTrack;
                motionTime = timeAfterFrame;
                previousSpeed = speed;
                root = next;
            }
        }

        private static bool SweepTrack(SkillSocketBake.Track track, float from, float to, RootPose root, RootPose next,
            float frameStart, float frameEnd, SweepBox sweep)
        {
            SkillSocketBake.Sample Pose(float u) => root.World(track.Read(Mathf.Lerp(from,to,u)),next,Mathf.Lerp(frameStart,frameEnd,u));
            var last = Pose(0);
            float at = 0;
            bool Span(float boundary)
            {
                var finish = Pose(boundary);
                float travel = Quaternion.Angle(last.rotation, finish.rotation) * Mathf.Deg2Rad * Mathf.Max(last.size.magnitude, finish.size.magnitude) * .5f;
                float width = Mathf.Max(.001f, Mathf.Min(last.size.x, last.size.y, last.size.z) * .25f);
                // Chord error for a cubic can vanish at its midpoint. Inspect two interior positions.
                float bend = 0;
                for (int k = 1; k <= 2; k++)
                {
                    float u = k / 3f;
                    bend = Mathf.Max(bend, Vector3.Distance(Pose(Mathf.Lerp(at,boundary,u)).position, Vector3.Lerp(last.position,finish.position,u)));
                }
                int count = Mathf.Clamp(Mathf.CeilToInt(Mathf.Max(travel / width, Mathf.Sqrt(12f * bend / width))), 1, 512);
                for (int i = 1; i <= count; i++)
                {
                    var pose = Pose(Mathf.Lerp(at,boundary,(float)i/count));
                    if (!sweep(last.position,pose.position,pose.rotation,pose.size)) return false;
                    last = pose;
                }
                at = boundary;
                return true;
            }
            if (track.samples.Length > 1 && from != to)
            {
                float step = track.duration / (track.samples.Length - 1);
                float first = (from-track.start)/step, final = (to-track.start)/step;
                int direction = to > from ? 1 : -1;
                int knot = direction > 0 ? Mathf.FloorToInt(first)+1 : Mathf.CeilToInt(first)-1;
                for (; direction*(final-knot)>0; knot+=direction)
                    if (!Span((knot-first)/(final-first))) return false;
            }
            return Span(1);
        }

        private struct JointPose
        {
            public Vector3 position, scale;
            public Quaternion rotation;
            public float reach;
            public int jointId;
        }

        // Sample local joint rotations. The centre of an offset blade follows an arc even if the collider's own centre is zero.
        private static bool IsCurrent(ulong id, GraphRuntimeState state, uint version)
        {
            var caster = GameManager.FindEntityInstance(id);
            return SkillProjectile.IsLive(caster) && !state.CastInterrupted &&
                (state.detachedDerived || state.RootState.isHitReaction || caster.mData.CastInterruptionVersion == version);
        }

        private static BoxCollider FindBox(ulong id, int boxId)
        {
            var caster = GameManager.FindEntityInstance(id);
            return caster ? SkillActorBindings.For(caster).FindBox(boxId) : null;
        }

        private static int JointCount(ulong id, int boxId)
        {
            var box = FindBox(id, boxId);
            if (!box) return 0;
            var root = GameManager.FindEntityInstance(id).transform;
            int count = 0;
            for (var joint = box.transform; joint; joint = joint.parent)
            {
                count++;
                if (joint == root) return count;
            }
            return 0;
        }

        private static bool Capture(ulong id, int boxId, JointPose[] frame, JointPose[] previous,
            out Vector3 localCenter, out Vector3 localSize)
        {
            localCenter = localSize = default;
            var box = FindBox(id, boxId);
            if (!box) return false;
            localCenter = box.center;
            localSize = box.size;
            var center = box.transform.TransformPoint(localCenter);
            float halfDiagonal = Vector3.Scale(localSize, box.transform.lossyScale).magnitude * .5f;
            var joint = box.transform;
            for (int i = frame.Length - 1; i >= 0; --i, joint = joint.parent)
            {
                if (!joint || (previous != null && previous[i].jointId != joint.GetInstanceID())) return false;
                frame[i] = new JointPose {
                    position = i == 0 ? joint.position : joint.localPosition,
                    rotation = i == 0 ? joint.rotation : joint.localRotation,
                    scale = i == 0 ? joint.lossyScale : joint.localScale,
                    jointId = joint.GetInstanceID(),
                    reach = Vector3.Distance(joint.position, center) + halfDiagonal
                };
            }
            return true;
        }

        private static void Sample(JointPose[] previous, JointPose[] current, float t, Vector3 localCenter, Vector3 localSize,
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
            center = pose.MultiplyPoint3x4(localCenter);
            var scale = pose.lossyScale;
            size = Vector3.Scale(localSize, new Vector3(Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z)));
        }

        private IEnumerator Window(ulong casterId, int boxId, GraphRuntimeState state, uint version, SweepBox sweep)
        {
            int count = JointCount(casterId, boxId);
            if (count == 0) yield break;
            var previous = new JointPose[count];
            var current = new JointPose[count];
            if (!Capture(casterId, boxId, previous, null, out _, out _)) yield break;
            float remaining = boneHitbox.seconds;
            float fraction = 1;
            while (IsCurrent(casterId, state, version))
            {
                if (!Capture(casterId, boxId, current, previous, out var localCenter, out var localSize)) yield break;
                Sample(previous, current, 0, localCenter, localSize, out var start, out var size, out _);
                float travel = 0;
                for (int j = 0; j < count; j++)
                    travel += Quaternion.Angle(previous[j].rotation, current[j].rotation) * Mathf.Deg2Rad * Mathf.Max(previous[j].reach, current[j].reach);
                float spacing = Mathf.Max(.001f, Mathf.Min(size.x, size.y, size.z) * .25f);
                int steps = Mathf.Clamp(Mathf.CeilToInt(fraction * travel / spacing), 1, 512);
                Physics.SyncTransforms();
                for (int i = 1; i <= steps; i++)
                {
                    Sample(previous, current, fraction * i / steps, localCenter, localSize, out var end, out size, out var rotation);
                    if (!sweep(start, end, rotation, size)) yield break;
                    start = end;
                }
                if (remaining <= 0) yield break;
                (previous, current) = (current, previous);
                yield return null;
                float dt = UnitHitLagDriver.EffectiveDeltaTime(state.TimingOwnerId);
                fraction = dt > 0 ? Mathf.Min(1f, remaining / dt) : 0;
                remaining -= dt;
            }
        }
    }
}
