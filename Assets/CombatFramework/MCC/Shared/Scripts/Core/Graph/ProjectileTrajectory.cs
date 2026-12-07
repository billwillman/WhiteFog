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
