using UnityEngine;

namespace ResourceBuildGraph
{
    internal static class ABGraphLineDrawing
    {
        internal const float EndOverlap = .5f;

        // GUI.matrix rotation can also rotate IMGUI's group clip. Clip geometry
        // in canvas coordinates BEFORE rotation, including stroke width/end cap.
        internal static bool ClipSegment(Rect viewport, float width, ref Vector2 a, ref Vector2 b)
        {
            if (!Finite(a.x) || !Finite(a.y) || !Finite(b.x) || !Finite(b.y) || !Finite(width) || width <= 0) return false;
            float inset = width * .5f + EndOverlap;
            if (viewport.width <= inset * 2 || viewport.height <= inset * 2) return false;
            var bounds = Rect.MinMaxRect(viewport.xMin + inset, viewport.yMin + inset, viewport.xMax - inset, viewport.yMax - inset);
            var delta = b - a;
            float start = 0, end = 1;
            if (!Clip(-delta.x, a.x - bounds.xMin, ref start, ref end) ||
                !Clip(delta.x, bounds.xMax - a.x, ref start, ref end) ||
                !Clip(-delta.y, a.y - bounds.yMin, ref start, ref end) ||
                !Clip(delta.y, bounds.yMax - a.y, ref start, ref end)) return false;
            b = a + delta * end; a += delta * start;
            return (b - a).sqrMagnitude >= .0001f;
        }
        static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        static bool Clip(float direction, float distance, ref float start, ref float end)
        {
            if (Mathf.Abs(direction) < .000001f) return distance >= 0;
            float t = distance / direction;
            if (direction < 0) { if (t > end) return false; start = Mathf.Max(start, t); }
            else { if (t < start) return false; end = Mathf.Min(end, t); }
            return true;
        }
        internal static void Draw(Vector2 a, Vector2 b, Color color, float width, Rect viewport)
        {
            if (Event.current.type != EventType.Repaint || !ClipSegment(viewport, width, ref a, ref b)) return;
            var delta = b - a; var matrix = GUI.matrix; var tint = GUI.color;
            try
            {
                GUI.color = color;
                GUIUtility.RotateAroundPivot(Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg, a);
                GUI.DrawTexture(new Rect(a.x, a.y - width * .5f, delta.magnitude + EndOverlap, width), Texture2D.whiteTexture);
            }
            finally { GUI.matrix = matrix; GUI.color = tint; }
        }
    }
}
