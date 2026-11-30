using UnityEngine;

namespace ResourceBuildGraph
{
    // Area boundaries must be identical during Layout and Repaint. Do not derive
    // BeginArea rectangles from GUILayoutUtility.GetRect's Layout placeholders.
    internal static class ABWindowLayout
    {
        internal struct Window
        {
            public Rect toolbar, actions, tabs, notice, preview, content;
            public bool compact;
        }

        internal struct Dependencies
        {
            public Rect title, direction, root, allRoots, collapse, hint, tree, details;
            public bool stacked;
        }

        internal static Window Main(Vector2 size, float noticeHeight)
        {
            float width = Mathf.Max(0, size.x);
            bool compact = width < 820;
            float toolbarHeight = compact ? 48 : 24;
            float tabsHeight = width < 700 ? 44 : 24;
            float tabsY = toolbarHeight + 4;
            float noticeY = tabsY + tabsHeight + 4;
            float previewY = noticeY + (noticeHeight > 0 ? noticeHeight + 4 : 0);
            float previewHeight = width < 492 ? 70 : 46;
            float contentY = previewY + previewHeight + 4;
            return new Window
            {
                compact = compact,
                toolbar = new Rect(0, 0, width, 24),
                actions = new Rect(0, compact ? 24 : 0, width, 24),
                tabs = new Rect(6, tabsY, Mathf.Max(0, width - 12), tabsHeight),
                notice = new Rect(6, noticeY, Mathf.Max(0, width - 12), noticeHeight),
                preview = new Rect(6, previewY, Mathf.Max(0, width - 12), previewHeight),
                content = new Rect(0, contentY, width, Mathf.Max(0, size.y - contentY))
            };
        }

        internal static Dependencies DependencyPanel(Rect area, float hintHeight)
        {
            float width = Mathf.Max(0, area.width - 12), x = area.x + 6, y = area.y + 4;
            var result = new Dependencies { title = new Rect(x, y, width, 22), stacked = width < 808 };
            y += 26;
            bool twoRows = width < 570;
            result.direction = new Rect(x, y, twoRows ? width : 270, 24);
            if (twoRows) y += 28;
            float actionX = twoRows ? x : x + 280;
            result.root = new Rect(actionX, y, 116, 24);
            result.allRoots = new Rect(actionX + 122, y, 88, 24);
            result.collapse = new Rect(actionX + 216, y, 62, 24);
            y += 28;
            result.hint = new Rect(x, y, width, hintHeight);
            y += hintHeight + 8;
            float height = Mathf.Max(0, area.yMax - y - 6);
            if (result.stacked)
            {
                float gap = Mathf.Min(8, height), treeHeight = (height - gap) * .55f;
                result.tree = new Rect(x, y, width, treeHeight);
                result.details = new Rect(x, y + treeHeight + gap, width, height - treeHeight - gap);
            }
            else
            {
                float left = Mathf.Floor((width - 8) * .64f);
                result.tree = new Rect(x, y, left, height);
                result.details = new Rect(x + left + 8, y, width - left - 8, height);
            }
            return result;
        }
    }
}
