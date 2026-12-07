using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace SoftKitty
{
    internal static class ProjectilePathPreview
    {
        private const float ReferenceDistance = 8f;

        private readonly struct Callout
        {
            public readonly Vector3 world;
            public readonly string topText;
            public readonly string sideText;

            public Callout(Vector3 world, string topText, string sideText)
            {
                this.world = world;
                this.topText = topText;
                this.sideText = sideText;
            }
        }

        internal static void Draw(SkillProjectile shot)
        {
            if (shot == null) return;
            if (shot.IsOrbit)
            {
                DrawOrbit(shot);
                return;
            }

            bool directional = shot.IsDirectional;
            float distance = directional ? Mathf.Max(0.5f, shot.maxDistance) : ReferenceDistance;
            Vector3 start = shot.launchOffset;
            Vector3 aim = directional
                ? start + Vector3.forward * distance
                : Vector3.forward * distance + shot.impactOffset;
            var path = new ProjectilePathContext(start, aim, Quaternion.identity);

            string modeLabel = directional
                ? $"朝前直线 · 最远 {distance:0.##} 米"
                : shot.UsesLaunchDisplacement
                    ? $"从发射点向目标取点 · 参考距离 {distance:0.##} 米"
                    : shot.trajectory switch
                    {
                        SkillProjectile.TrajectoryType.Sine => $"公式曲线（正弦） · 参考距离 {distance:0.##} 米",
                        SkillProjectile.TrajectoryType.Waypoints => $"路径点曲线 · 参考距离 {distance:0.##} 米",
                        _ => $"直线飞行 · 参考距离 {distance:0.##} 米"
                    };

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField("轨迹示意图 · " + modeLabel, EditorStyles.miniBoldLabel);
                using (new EditorGUILayout.HorizontalScope())
                {
                    Rect top = GUILayoutUtility.GetRect(0, 136, GUILayout.ExpandWidth(true));
                    Rect side = GUILayoutUtility.GetRect(0, 136, GUILayout.ExpandWidth(true));
                    if (Event.current.type != EventType.Repaint) return;

                    IProjectileTrajectory trajectory = directional
                        ? StraightProjectileTrajectory.Instance
                        : shot.CreateTrajectory();
                    var samples = Sample(shot, trajectory, path, directional);
                    var callouts = BuildCallouts(shot, trajectory, path, directional);
                    DrawProjection(top, samples, callouts, distance, directional, true);
                    DrawProjection(side, samples, callouts, distance, directional, false);
                }
            }
        }

        internal static void DrawOrbit(SkillProjectile shot)
        {
            if (shot == null) return;
            float radius = Mathf.Max(0.01f, shot.orbitRadius);
            float sweepDeg = shot.orbitAngularSpeed * Mathf.Max(0.001f, shot.flightSeconds);
            string dirText = Mathf.Abs(shot.orbitAngularSpeed) < 0.01f
                ? "固定相位伴随"
                : (shot.orbitAngularSpeed > 0f ? "顺时针" : "逆时针") + $" {Mathf.Abs(shot.orbitAngularSpeed):0.#}°/s";

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField($"公转示意图 · 半径 {radius:0.##} 米 · {dirText}", EditorStyles.miniBoldLabel);
                using (new EditorGUILayout.HorizontalScope())
                {
                    Rect top = GUILayoutUtility.GetRect(0, 136, GUILayout.ExpandWidth(true));
                    Rect side = GUILayoutUtility.GetRect(0, 136, GUILayout.ExpandWidth(true));
                    if (Event.current.type != EventType.Repaint) return;

                    DrawOrbitTop(top, shot, radius, sweepDeg);
                    DrawOrbitSide(side, shot, radius);
                }
            }
        }

        private static Vector3[] Sample(SkillProjectile shot, IProjectileTrajectory trajectory, ProjectilePathContext path, bool directional)
        {
            if (directional || shot.IsStraight)
                return new[] { path.Start, Vector3.Lerp(path.Start, path.Aim, 0.5f), path.Aim };

            if (shot.trajectory == SkillProjectile.TrajectoryType.Sine)
            {
                int steps = Mathf.Max(48, Mathf.Clamp(shot.sineHalfWaves, 1, 16) * 24);
                var sineSamples = new Vector3[steps + 1];
                for (int i = 0; i <= steps; i++)
                    sineSamples[i] = trajectory.EvaluatePosition(path, i / (float)steps);
                return sineSamples;
            }

            var points = shot.pathPoints ?? new List<ProjectilePathPoint>();
            var stops = points.Select(p => p.progress).Where(t => t > 0f && t < 1f).Distinct().OrderBy(t => t);
            var samples = new List<Vector3> { trajectory.EvaluatePosition(path, 0f) };
            float start = 0f;
            foreach (float end in stops.Append(1f))
            {
                const int steps = 16;
                for (int i = 1; i <= steps; i++)
                    samples.Add(trajectory.EvaluatePosition(path, Mathf.Lerp(start, end, i / (float)steps)));
                start = end;
            }
            return samples.ToArray();
        }

        private static Callout[] BuildCallouts(SkillProjectile shot, IProjectileTrajectory trajectory, ProjectilePathContext path, bool directional)
        {
            if (directional) return Array.Empty<Callout>();

            if (shot.trajectory == SkillProjectile.TrajectoryType.Waypoints && shot.pathPoints != null)
            {
                return shot.pathPoints.Select((p, i) =>
                {
                    string num = (i + 1).ToString();
                    return new Callout(trajectory.EvaluatePosition(path, p.progress), num, num);
                }).ToArray();
            }

            if (shot.trajectory == SkillProjectile.TrajectoryType.Sine)
            {
                int waves = Mathf.Clamp(shot.sineHalfWaves, 1, 16);
                int shown = Mathf.Min(waves, 2);
                var list = new List<Callout>(shown);
                for (int k = 0; k < shown; k++)
                {
                    float t = (2 * k + 1) / (2f * waves);
                    float sign = (k % 2 == 0) ? 1f : -1f;
                    float dx = shot.sineAmplitude.x * sign;
                    float dy = shot.sineAmplitude.y * sign;
                    string topLabel = Mathf.Abs(dx) >= 0.01f
                        ? (dx > 0f ? $"右偏 {dx:0.##}m" : $"左偏 {-dx:0.##}m")
                        : "";
                    string sideLabel = Mathf.Abs(dy) >= 0.01f
                        ? (dy > 0f ? $"高 +{dy:0.##}m" : $"低 {dy:0.##}m")
                        : "";
                    if (topLabel.Length > 0 || sideLabel.Length > 0)
                        list.Add(new Callout(trajectory.EvaluatePosition(path, t), topLabel, sideLabel));
                }
                return list.ToArray();
            }

            return Array.Empty<Callout>();
        }

        private static void DrawProjection(Rect area, Vector3[] samples, Callout[] callouts, float distance, bool directional, bool top)
        {
            if (area.width < 48f) return;
            bool dark = EditorGUIUtility.isProSkin;
            EditorGUI.DrawRect(area, dark ? new Color(0.14f, 0.16f, 0.18f) : new Color(0.88f, 0.90f, 0.92f));
            GUI.Label(new Rect(area.x + 6f, area.y + 2f, area.width - 12f, 16f),
                top ? "俯视图（左右偏摆）" : "侧视图（高度起伏）", EditorStyles.miniBoldLabel);

            Color axisHint = dark ? new Color(0.68f, 0.72f, 0.76f) : new Color(0.32f, 0.35f, 0.38f);
            var hintStyle = new GUIStyle(EditorStyles.miniLabel) { normal = { textColor = axisHint } };
            GUI.Label(new Rect(area.x + 6f, area.y + 18f, 64f, 15f), top ? "↑ 左 (-X)" : "↑ 上 (+Y)", hintStyle);
            GUI.Label(new Rect(area.x + 6f, area.yMax - 17f, 64f, 15f), top ? "↓ 右 (+X)" : "↓ 下 (-Y)", hintStyle);

            Vector2 Project(Vector3 p) => new Vector2(p.z, top ? p.x : -p.y);
            Vector2 casterRef = Vector2.zero;
            Vector2 targetRef = new Vector2(distance, 0f);
            Vector2 min = Vector2.Min(casterRef, targetRef);
            Vector2 max = Vector2.Max(casterRef, targetRef);
            foreach (var sample in samples)
            {
                var point = Project(sample);
                min = Vector2.Min(min, point);
                max = Vector2.Max(max, point);
            }
            // Keep at least +/-1m vertical span so flat lines stay centered with visible left/right or up/down room.
            min.y = Mathf.Min(min.y, -1f);
            max.y = Mathf.Max(max.y, 1f);

            Rect plot = Rect.MinMaxRect(area.xMin + 24f, area.yMin + 34f, area.xMax - 24f, area.yMax - 22f);
            float scale = Mathf.Min(plot.width / Mathf.Max(0.1f, max.x - min.x), plot.height / Mathf.Max(0.1f, max.y - min.y));
            Vector2 center = (min + max) * 0.5f;
            Vector2 Pixel(Vector3 p) => plot.center + (Project(p) - center) * scale;

            // Baseline axis from caster root (0,0,0) to reference end (0,0,distance)
            Vector2 baseStart = plot.center + (casterRef - center) * scale;
            Vector2 baseEnd = plot.center + (targetRef - center) * scale;
            using (new Handles.DrawingScope(dark ? new Color(1f, 1f, 1f, 0.22f) : new Color(0f, 0f, 0f, 0.22f)))
                Handles.DrawDottedLine(baseStart, baseEnd, 3f);

            Vector2 origin = Pixel(samples[0]);
            Vector2 target = Pixel(samples[samples.Length - 1]);
            if ((origin - baseStart).sqrMagnitude > 4f || (target - baseEnd).sqrMagnitude > 4f)
            {
                using (new Handles.DrawingScope(dark ? Color.gray : Color.grey * 0.65f))
                    Handles.DrawDottedLine(origin, target, 4f);
            }

            Color line = dark ? new Color(0.31f, 0.84f, 0.77f) : new Color(0.02f, 0.39f, 0.36f);
            using (new Handles.DrawingScope(line))
            {
                Handles.DrawAAPolyLine(2.6f, Array.ConvertAll(samples, p => (Vector3)Pixel(p)));
                DrawDirectionArrow(samples, Pixel);
            }

            var calloutStyle = new GUIStyle(EditorStyles.miniBoldLabel) { normal = { textColor = line } };
            foreach (var c in callouts)
            {
                string label = top ? c.topText : c.sideText;
                if (string.IsNullOrEmpty(label)) continue;
                Vector2 p = Pixel(c.world);
                EditorGUI.DrawRect(new Rect(p.x - 2.5f, p.y - 2.5f, 5f, 5f), line);
                float labelY = p.y <= plot.center.y ? p.y - 16f : p.y + 3f;
                GUI.Label(new Rect(Mathf.Clamp(p.x - 24f, area.xMin + 4f, area.xMax - 68f), labelY, 72f, 16f), label, calloutStyle);
            }

            Color endColor = dark ? new Color(1f, 0.78f, 0.32f) : new Color(0.72f, 0.42f, 0.02f);
            EditorGUI.DrawRect(new Rect(origin.x - 2.5f, origin.y - 2.5f, 5f, 5f), line);
            EditorGUI.DrawRect(new Rect(target.x - 2.5f, target.y - 2.5f, 5f, 5f), endColor);
            GUI.Label(new Rect(Mathf.Max(area.xMin + 4f, origin.x - 14f), Mathf.Min(area.yMax - 17f, origin.y + 3f), 36f, 16f), "起点", EditorStyles.miniLabel);
            GUI.Label(new Rect(Mathf.Min(area.xMax - 36f, target.x - 14f), Mathf.Min(area.yMax - 17f, target.y + 3f), 38f, 16f), directional ? "最远" : "目标", EditorStyles.miniLabel);
        }

        private static void DrawDirectionArrow(Vector3[] samples, Func<Vector3, Vector2> pixel)
        {
            if (samples.Length < 2) return;
            int mid = samples.Length / 2;
            Vector2 p0 = pixel(samples[Mathf.Max(0, mid - 1)]);
            Vector2 p1 = pixel(samples[Mathf.Min(samples.Length - 1, mid)]);
            Vector2 dir = p1 - p0;
            if (dir.sqrMagnitude < 0.25f)
            {
                p0 = pixel(samples[0]);
                p1 = pixel(samples[samples.Length - 1]);
                dir = p1 - p0;
                p1 = (p0 + p1) * 0.5f;
            }
            if (dir.sqrMagnitude < 0.25f) return;
            dir.Normalize();
            Vector2 normal = new Vector2(-dir.y, dir.x);
            Handles.DrawAAPolyLine(2.2f, p1 - dir * 6f + normal * 3.8f, p1, p1 - dir * 6f - normal * 3.8f);
        }

        private static void DrawOrbitTop(Rect area, SkillProjectile shot, float radius, float sweepDeg)
        {
            if (area.width < 48f) return;
            bool dark = EditorGUIUtility.isProSkin;
            EditorGUI.DrawRect(area, dark ? new Color(0.14f, 0.16f, 0.18f) : new Color(0.88f, 0.90f, 0.92f));
            GUI.Label(new Rect(area.x + 6f, area.y + 2f, area.width - 12f, 16f), "俯视图（绕施法者公转）", EditorStyles.miniBoldLabel);

            Rect plot = Rect.MinMaxRect(area.xMin + 24f, area.yMin + 28f, area.xMax - 24f, area.yMax - 20f);
            Vector2 centerOffset = new Vector2(shot.launchOffset.z, shot.launchOffset.x);
            float extent = radius + Mathf.Max(Mathf.Abs(centerOffset.x), Mathf.Abs(centerOffset.y));
            float scale = Mathf.Min(plot.width, plot.height) * 0.42f / Mathf.Max(0.1f, extent);
            Vector2 casterPos = plot.center - centerOffset * scale * 0.35f;
            Vector2 orbitCenter = casterPos + centerOffset * scale;
            float pixelRadius = radius * scale;

            Color muted = dark ? new Color(1f, 1f, 1f, 0.25f) : new Color(0f, 0f, 0f, 0.25f);
            Color line = dark ? new Color(0.31f, 0.84f, 0.77f) : new Color(0.02f, 0.39f, 0.36f);
            using (new Handles.DrawingScope(muted))
            {
                Handles.DrawWireDisc(orbitCenter, Vector3.forward, pixelRadius);
                Handles.DrawDottedLine(casterPos, casterPos + Vector2.right * (pixelRadius + 10f), 3f);
            }

            Vector2 PointAtDeg(float deg)
            {
                float rad = deg * Mathf.Deg2Rad;
                // 0 deg = forward (+Z -> right), +90 deg = right (+X -> down in top view)
                return orbitCenter + new Vector2(Mathf.Cos(rad), Mathf.Sin(rad)) * pixelRadius;
            }

            int steps = 48;
            float clampedSweep = Mathf.Clamp(sweepDeg, -360f, 360f);
            if (Mathf.Abs(clampedSweep) >= 1f)
            {
                var arc = new Vector3[steps + 1];
                for (int i = 0; i <= steps; i++)
                    arc[i] = PointAtDeg(shot.orbitStartAngle + clampedSweep * (i / (float)steps));
                using (new Handles.DrawingScope(line))
                {
                    Handles.DrawAAPolyLine(2.6f, arc);
                    Vector2 tip = arc[steps];
                    Vector2 prev = arc[steps - 1];
                    Vector2 dir = (tip - prev).normalized;
                    if (dir.sqrMagnitude > 0.1f)
                    {
                        Vector2 n = new Vector2(-dir.y, dir.x);
                        Handles.DrawAAPolyLine(2.2f, tip - dir * 6f + n * 3.8f, tip, tip - dir * 6f - n * 3.8f);
                    }
                }
            }

            Vector2 startPt = PointAtDeg(shot.orbitStartAngle);
            EditorGUI.DrawRect(new Rect(casterPos.x - 2.5f, casterPos.y - 2.5f, 5f, 5f), Color.white);
            EditorGUI.DrawRect(new Rect(startPt.x - 3f, startPt.y - 3f, 6f, 6f), line);
            GUI.Label(new Rect(casterPos.x - 18f, casterPos.y + 3f, 42f, 16f), "施法者", EditorStyles.miniLabel);
            GUI.Label(new Rect(Mathf.Clamp(startPt.x + 4f, area.xMin + 4f, area.xMax - 64f), Mathf.Clamp(startPt.y - 14f, area.yMin + 18f, area.yMax - 16f), 64f, 16f),
                $"起点 {shot.orbitStartAngle:0.#}°", EditorStyles.miniLabel);
        }

        private static void DrawOrbitSide(Rect area, SkillProjectile shot, float radius)
        {
            if (area.width < 48f) return;
            bool dark = EditorGUIUtility.isProSkin;
            EditorGUI.DrawRect(area, dark ? new Color(0.14f, 0.16f, 0.18f) : new Color(0.88f, 0.90f, 0.92f));
            GUI.Label(new Rect(area.x + 6f, area.y + 2f, area.width - 12f, 16f), "侧视图（公转高度）", EditorStyles.miniBoldLabel);

            Rect plot = Rect.MinMaxRect(area.xMin + 24f, area.yMin + 32f, area.xMax - 24f, area.yMax - 22f);
            float h = shot.launchOffset.y;
            float minY = Mathf.Min(0f, h) - 0.8f;
            float maxY = Mathf.Max(1.6f, h + 0.8f);
            float scale = Mathf.Min(plot.width / Mathf.Max(0.5f, radius * 2.2f), plot.height / Mathf.Max(0.5f, maxY - minY));
            float midY = (minY + maxY) * 0.5f;
            Vector2 Pixel(float z, float y) => new Vector2(plot.center.x + z * scale, plot.center.y - (y - midY) * scale);

            Color muted = dark ? new Color(1f, 1f, 1f, 0.22f) : new Color(0f, 0f, 0f, 0.22f);
            Color line = dark ? new Color(0.31f, 0.84f, 0.77f) : new Color(0.02f, 0.39f, 0.36f);
            using (new Handles.DrawingScope(muted))
            {
                Handles.DrawDottedLine(Pixel(-radius, 0f), Pixel(radius, 0f), 3f);
                Handles.DrawLine(Pixel(0f, 0f), Pixel(0f, Mathf.Max(1.4f, h)));
            }
            using (new Handles.DrawingScope(line))
                Handles.DrawAAPolyLine(2.8f, Pixel(-radius + shot.launchOffset.z, h), Pixel(radius + shot.launchOffset.z, h));

            Vector2 foot = Pixel(0f, 0f);
            EditorGUI.DrawRect(new Rect(foot.x - 2.5f, foot.y - 2.5f, 5f, 5f), Color.white);
            GUI.Label(new Rect(foot.x - 18f, Mathf.Min(area.yMax - 17f, foot.y + 2f), 42f, 16f), "施法者", EditorStyles.miniLabel);
            Vector2 ring = Pixel(0f, h);
            GUI.Label(new Rect(Mathf.Clamp(ring.x + 6f, area.xMin + 4f, area.xMax - 76f), ring.y - 16f, 76f, 16f),
                $"高度 {h:0.##}m", EditorStyles.miniLabel);
        }
    }
}
