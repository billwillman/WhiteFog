using UnityEditor;
using UnityEditor.Callbacks;
using UnityEngine;

namespace ResourceBuildGraph
{
    [CustomEditor(typeof(ABBuildGraph))]
    public sealed class ABBuildGraphInspector : Editor
    {
        public override void OnInspectorGUI()
        {
            var graph = (ABBuildGraph)target;
            EditorGUILayout.HelpBox("Editor 专用 AB 打包配置。名称中的 @、_ 无特殊含义，运行时不读取此配置。", MessageType.Info);
            EditorGUILayout.LabelField("节点 / 连线", graph.nodes.Count + " / " + graph.edges.Count);
            if (graph.nodes.Count == 0 && GUILayout.Button("创建默认图（单文件分包）"))
            { Undo.RecordObject(graph, "初始化节点图"); graph.CreateDefault(); EditorUtility.SetDirty(graph); }
            if (GUILayout.Button("打开节点编辑器")) ABBuildGraphWindow.Open().SetGraph(graph);
        }
        [OnOpenAsset]
        static bool OpenGraph(int instanceId, int line)
        {
            var graph = EditorUtility.InstanceIDToObject(instanceId) as ABBuildGraph;
            if (graph == null) return false;
            ABBuildGraphWindow.Open().SetGraph(graph); return true;
        }
    }
}
