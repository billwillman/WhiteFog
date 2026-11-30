using System;
using UnityEditor;
using UnityEngine;

namespace ResourceBuildGraph
{
    public sealed partial class ABPublishPanel : IDisposable
    {
        Action pending;
        ABBuildGraph pendingGraph;
        bool executing, disposed, pendingInvalidation;
        internal bool IsBusy => pending != null || executing;
        // Test observation only; null in the normal editor. Does not replace actions.
        internal Action<string, Rect> buttonDrawn;

        bool OperationButton(string label, string id)
        {
            bool clicked = GUILayout.Button(label);
            if (Event.current.type == EventType.Repaint)
                buttonDrawn?.Invoke(id, GUIUtility.GUIToScreenRect(GUILayoutUtility.GetLastRect()));
            return clicked;
        }

        internal bool QueueAction(ABBuildGraph graph, Action action, bool invalidatePreview = false)
        {
            if (disposed || IsBusy || graph == null || graph != owner || action == null) return false;
            pendingGraph = graph; pending = action; pendingInvalidation = invalidatePreview;
            EditorApplication.update += RunPending;
            return true;
        }

        internal void RunPending()
        {
            // One-shot editor update also works when the window is hidden. A
            // native dialog can pump updates, so never enter from a GUI event.
            if (Event.current != null) return;
            EditorApplication.update -= RunPending;
            var action = pending; var expected = pendingGraph; bool invalidate = pendingInvalidation;
            pending = null; pendingGraph = null; pendingInvalidation = false;
            if (disposed || action == null || expected == null || expected != owner) return;
            executing = true;
            try
            {
                if (EditorApplication.isCompiling || EditorApplication.isPlayingOrWillChangePlaymode)
                { message = "编辑器正在编译或切换运行模式，本次操作未执行；请等待完成后重试。"; return; }
                Execute(action, invalidate);
            }
            finally { executing = false; }
        }

        void CancelPending()
        {
            EditorApplication.update -= RunPending;
            pending = null; pendingGraph = null; pendingInvalidation = false;
        }

        public void Dispose()
        {
            disposed = true; Invalidate(); owner = null; packages = null; buttonDrawn = null;
        }
    }
}
