using System;
using System.Collections.Generic;
using UnityEngine;

namespace SoftKitty
{
    public interface IProjectileTrajectory
    {
        Vector3 EvaluatePosition(ProjectilePathContext path, float progress);
    }

    public readonly struct ProjectilePathContext
    {
        public readonly Vector3 Start, Aim;
        private readonly Quaternion frame;

        public ProjectilePathContext(Vector3 start, Vector3 aim, Quaternion launchFacing)
            : this(start, aim, launchFacing, 0f, null)
        {
        }

        public ProjectilePathContext(Vector3 start, Vector3 aim, Quaternion launchFacing,
            float clockwiseRollDegrees, Vector3? referenceUp = null)
        {
            Start = start;
            Aim = aim;
            var direction = aim - start;
            Quaternion baseFrame;
            if (direction.sqrMagnitude < .000001f)
            {
                baseFrame = launchFacing;
            }
            else
            {
                direction.Normalize();
                Vector3 upCandidate = referenceUp ?? (Mathf.Abs(direction.y) < .999f ? Vector3.up : launchFacing * Vector3.forward);
                Vector3 projectedUp = Vector3.ProjectOnPlane(upCandidate, direction);
                if (projectedUp.sqrMagnitude < .000001f)
                    projectedUp = Vector3.ProjectOnPlane(Mathf.Abs(direction.y) < .999f ? Vector3.up : launchFacing * Vector3.forward, direction);
                if (projectedUp.sqrMagnitude < .000001f)
                    projectedUp = Vector3.Cross(direction, Vector3.right).sqrMagnitude > .000001f ? Vector3.Cross(direction, Vector3.right) : Vector3.up;
                baseFrame = Quaternion.LookRotation(direction, projectedUp.normalized);
            }
            frame = Mathf.Abs(clockwiseRollDegrees) > .0001f
                ? baseFrame * Quaternion.AngleAxis(-clockwiseRollDegrees, Vector3.forward)
                : baseFrame;
        }

        public Vector3 Position(float progress, Vector3 offset) => Vector3.Lerp(Start, Aim, progress) + frame * offset;
        public Quaternion Frame => frame;
    }

    [Serializable]
    public struct ProjectilePathPoint
    {
        [Range(0, 1)] public float progress;
        public Vector3 offset;
    }

    // Local offsets only. The current aim, launch frame and timing belong to the live flight.
    internal sealed class BakedProjectileTrajectory : IProjectileTrajectory
    {
        internal readonly ProjectilePathPoint[] Points;

        internal BakedProjectileTrajectory(ProjectilePathPoint[] points) => Points = points;

        internal int FirstAfter(float progress)
        {
            int lo = 0, hi = Points.Length;
            while (lo < hi)
            {
                int mid = (lo + hi) / 2;
                if (Points[mid].progress <= progress) lo = mid + 1;
                else hi = mid;
            }
            return lo;
        }

        public Vector3 EvaluatePosition(ProjectilePathContext path, float progress)
        {
            if (progress <= 0f) return path.Start;
            if (progress >= 1f) return path.Aim;
            int i = FirstAfter(progress);
            var a = Points[i - 1];
            var b = Points[i];
            float t = Mathf.InverseLerp(a.progress, b.progress, progress);
            return path.Position(progress, Vector3.Lerp(a.offset, b.offset, t));
        }

        internal static ProjectilePathPoint[] Bake(SkillProjectile shot)
        {
            // Bake in an identity frame with no forward travel. A change in target distance
            // adds a linear term and therefore does not change the interpolation error.
            var path = new ProjectilePathContext(Vector3.zero, Vector3.zero, Quaternion.identity);
            var original = shot.CreateSourceTrajectory();
            float tolerance = Mathf.Max(.001f, shot.bakeTolerance);
            var points = new List<ProjectilePathPoint> { default };
            var stops = new List<float>();
            bool sine = shot.EffectiveTrajectory == SkillProjectile.TrajectoryType.Sine;
            if (sine)
            {
                int waves = Mathf.Clamp(shot.sineHalfWaves, 1, 16);
                for (int i = 1; i < waves; i++) stops.Add(i / (float)waves);
            }
            else if (shot.pathPoints != null)
            {
                foreach (var p in shot.pathPoints)
                    if (p.progress > 0f && p.progress < 1f) stops.Add(p.progress);
                stops.Sort();
            }
            stops.Add(1f);
            foreach (float stop in stops)
            {
                var start = points[points.Count - 1];
                if (stop <= start.progress) continue;
                var end = Sample(stop);
                // On one authored interval, |offset''| is bounded by 6 * |delta|
                // for SmoothStep, or pi² * amplitude for one sine half-wave.
                float curvature = sine ? Mathf.PI * Mathf.PI * shot.sineAmplitude.magnitude
                    : 6f * (end.offset - start.offset).magnitude;
                Append(start, end, curvature, 0);
            }
            return points.ToArray();

            ProjectilePathPoint Sample(float t) => new ProjectilePathPoint {
                progress = t, offset = original.EvaluatePosition(path, t)
            };

            void Append(ProjectilePathPoint a, ProjectilePathPoint b, float curvature, int depth)
            {
                // Check the interior, including both lobes of an S bend. Midpoint alone
                // would mistake SmoothStep for a straight line. Bound the gaps by M*h²/8.
                const int probes = 12;
                float margin = tolerance - curvature / (8 * probes * probes);
                bool split = margin < 0f;
                for (int i = 1; !split && i < probes; i++)
                {
                    float t = i / (float)probes;
                    var delta = Sample(Mathf.Lerp(a.progress, b.progress, t)).offset - Vector3.Lerp(a.offset, b.offset, t);
                    split = delta.sqrMagnitude > margin * margin;
                }
                float mid = .5f * (a.progress + b.progress);
                if (split && depth < 12 && mid > a.progress && mid < b.progress)
                {
                    var middle = Sample(mid);
                    Append(a, middle, curvature * .25f, depth + 1);
                    Append(middle, b, curvature * .25f, depth + 1);
                    return;
                }
                int last = points.Count - 1;
                if (last > 0 && points[last - 1].offset.Equals(a.offset) && a.offset.Equals(b.offset))
                    points[last] = b;
                else points.Add(b);
            }
        }
    }

    internal sealed class StraightProjectileTrajectory : IProjectileTrajectory
    {
        internal static readonly StraightProjectileTrajectory Instance = new StraightProjectileTrajectory();
        public Vector3 EvaluatePosition(ProjectilePathContext path, float progress) => Vector3.Lerp(path.Start, path.Aim, progress);
    }

    internal sealed class SineProjectileTrajectory : IProjectileTrajectory
    {
        private readonly Vector3 amplitude;
        private readonly int halfWaves;

        internal SineProjectileTrajectory(Vector3 amplitude, int halfWaves)
        {
            this.amplitude = amplitude;
            this.halfWaves = Mathf.Clamp(halfWaves, 1, 16);
        }

        public Vector3 EvaluatePosition(ProjectilePathContext path, float progress)
        {
            if (progress <= 0) return path.Start;
            if (progress >= 1) return path.Aim;
            return path.Position(progress, amplitude * Mathf.Sin(progress * Mathf.PI * halfWaves));
        }
    }

    internal sealed class WaypointProjectileTrajectory : IProjectileTrajectory
    {
        private readonly List<ProjectilePathPoint> points;

        internal WaypointProjectileTrajectory(List<ProjectilePathPoint> points)
        {
            this.points = points;
        }

        public Vector3 EvaluatePosition(ProjectilePathContext path, float progress)
        {
            if (progress <= 0) return path.Start;
            if (progress >= 1) return path.Aim;
            float start = 0, end = 1;
            Vector3 from = Vector3.zero, to = Vector3.zero;
            if (points != null)
                foreach (var point in points)
                {
                    if (point.progress <= 0 || point.progress >= 1) continue;
                    if (point.progress <= progress && point.progress >= start)
                    {
                        start = point.progress;
                        from = point.offset;
                    }
                    else if (point.progress > progress && point.progress < end)
                    {
                        end = point.progress;
                        to = point.offset;
                    }
                }
            float t = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(start, end, progress));
            return path.Position(progress, Vector3.Lerp(from, to, t));
        }
    }
}
