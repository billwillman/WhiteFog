using System;
using UnityEngine;

namespace SoftKitty
{
    // Samples belong to one action on one skill. Times are relative to its motion, never world time.
    [Serializable]
    [UnityEngine.Scripting.APIUpdating.MovedFrom(true, "SoftKitty", "Assembly-CSharp")]
    public sealed class SkillSocketBake
    {
        public bool enabled;
        public int rate = 60;
#if UNITY_EDITOR
        public SkillPrefabBinding referenceRigBinding;
        public string sourceHash;
#endif
        [Serializable]
        public struct Sample
        {
            public Vector3 position, size, centerOffset;
            public Quaternion rotation;

            public static Sample Lerp(Sample a, Sample b, float t) => new Sample {
                position = Vector3.Lerp(a.position, b.position, t),
                rotation = Quaternion.Slerp(a.rotation, b.rotation, t),
                size = Vector3.Lerp(a.size, b.size, t), centerOffset = Vector3.Lerp(a.centerOffset, b.centerOffset, t)
            };

            public Sample InWorld(Transform root) => InWorld(root.position, root.rotation, root.lossyScale);
            public Sample InWorld(Vector3 origin, Quaternion turn, Vector3 scale)
            {
                var center = position + rotation * centerOffset;
                return new Sample { position = origin + turn * Vector3.Scale(scale, center),
                    rotation = turn * rotation, size = size == Vector3.zero ? Vector3.zero :
                        Abs((Matrix4x4.Scale(scale) * Matrix4x4.TRS(Vector3.zero, rotation, size)).lossyScale) };
            }

            public static Vector3 Abs(Vector3 v) => new Vector3(Mathf.Abs(v.x), Mathf.Abs(v.y), Mathf.Abs(v.z));
        }

        [Serializable]
        public sealed class Track
        {
            public string sourceUid, statePath, layer, clipName;
            public int ordinal;
            public bool useMotionClock, useStateClock, loop;
            public float start, duration;
            public Sample[] samples;

            public Sample Read(float seconds)
            {
                if (samples.Length == 1) return samples[0];
                float offset = loop && duration > 0 ? Mathf.Repeat(seconds - start, duration) : seconds - start;
                float index = Mathf.Clamp01(offset / duration) * (samples.Length - 1);
                int lower = Mathf.Min(Mathf.FloorToInt(index), samples.Length - 2);
                float t = index - lower;
                Sample a = samples[lower], b = samples[lower + 1];
                var pose = Sample.Lerp(a, b, t);
                // Uniform time knots. Extrapolated endpoint controls preserve the end tangent.
                Vector3 p = lower > 0 ? samples[lower - 1].position : 2 * a.position - b.position;
                Vector3 q = lower + 2 < samples.Length ? samples[lower + 2].position : 2 * b.position - a.position;
                pose.position = CatmullRom(p, a.position, b.position, q, t);
                return pose;
            }

            public static Vector3 CatmullRom(Vector3 p, Vector3 a, Vector3 b, Vector3 q, float t)
            {
                if (t <= 0 || a.Equals(b)) return a;
                if (t >= 1) return b;
                return a + .5f * t * ((b - p) + t * ((2*p - 5*a + 4*b - q) + t * (3*(a-b) + q-p)));
            }
        }

        public Track[] tracks = Array.Empty<Track>();
        // Replaced atomically on rebake. Compiled actions share the immutable sample arrays.
        public SkillSocketBake Copy()
        {
            var copy = (SkillSocketBake)MemberwiseClone();
#if UNITY_EDITOR
            copy.referenceRigBinding = referenceRigBinding?.Copy();
#endif
            return copy;
        }

        public readonly struct Playback
        {
            public readonly string source;
            public readonly int graphId;
            public readonly bool virtualClock;
            private readonly float startTime;
            private readonly ulong actorId;
            private readonly double initialLag;
            public float started => startTime + (float)(UnitHitLagDriver.AccumulatedDelay(actorId) - initialLag);

            public Playback(int graphId, string source, float started, ulong actorId = 0, bool virtualClock = false)
            {
                this.graphId = graphId;
                this.source = source;
                this.actorId = actorId;
                this.virtualClock = virtualClock;
                startTime = started;
                initialLag = UnitHitLagDriver.AccumulatedDelay(actorId);
            }
        }

        internal bool Resolve(GraphRuntimeState state, EntityComponent actor, out Track track, out float time, bool clampAfterEnd = false)
            => Resolve(state, actor, out track, out time, out _, clampAfterEnd);

        internal bool Resolve(GraphRuntimeState state, EntityComponent actor, out Track track, out float time, out float speed, bool clampAfterEnd = false)
            => Resolve(state, actor, state.RootState.RootInstance.GetComponent<GraphInstance>(), out track, out time, out speed, clampAfterEnd);

        internal bool Resolve(GraphRuntimeState state, EntityComponent actor, GraphInstance host, out Track track, out float time, out float speed, bool clampAfterEnd = false)
        {
            track = null;
            time = 0;
            speed = 1;
            if (actor.mData == null || state.socketMotions == null ||
                !state.socketMotions.TryGetValue(actor.mData.RuntimeId, out var played)) return false;
            if (!host || !host.mGraph || host.mGraph.GetInstanceID() != played.graphId) return false;
            Track fallbackAfterEnd = null;
            float fallbackTime = 0f;
            foreach (var item in tracks)
            {
                if (item.sourceUid != played.source || (!item.useMotionClock && item.ordinal != state.releaseOrdinal)) continue;
                if (item.useStateClock)
                {
                    var animator = played.virtualClock ? null : actor.SkillAnimator;
                    if (!animator || !animator.runtimeAnimatorController)
                    {
                        if (!played.virtualClock && !GameSkillPaths.UseAsyncPresentation) continue;
                        time = Time.time - played.started;
                        if (!item.loop && time > item.duration)
                        {
                            if (clampAfterEnd && fallbackAfterEnd == null)
                            {
                                fallbackAfterEnd = item;
                                fallbackTime = item.duration;
                            }
                            continue;
                        }
                    }
                    else
                    {
                        int index = animator.GetLayerIndex(item.layer);
                        if (index < 0) continue;
                        var info = animator.GetCurrentAnimatorStateInfo(index);
                        if (!info.IsName(item.statePath))
                        {
                            float elapsed = Time.time - played.started;
                            if (clampAfterEnd && !item.loop && elapsed >= item.duration && fallbackAfterEnd == null)
                            {
                                fallbackAfterEnd = item;
                                fallbackTime = item.duration;
                            }
                            continue;
                        }
                        time = info.normalizedTime * item.duration;
                        speed = animator.speed * info.speed * info.speedMultiplier;
                        float scale = UnitHitLagDriver.GetTimeScale(state.TimingOwnerId);
                        if (scale > 0f && scale < 1f) speed /= scale; // The sweep already advances by scaled delta time.
                    }
                }
                else time = item.useMotionClock ? Time.time - played.started : item.start;
                if (item.useMotionClock && !item.useStateClock && !item.loop && time > item.duration)
                {
                    if (!clampAfterEnd) return false;
                    time = item.duration;
                }
                track = item;
                return true;
            }
            if (fallbackAfterEnd != null)
            {
                track = fallbackAfterEnd;
                time = fallbackTime;
                return true;
            }
            return false;
        }
    }
}
