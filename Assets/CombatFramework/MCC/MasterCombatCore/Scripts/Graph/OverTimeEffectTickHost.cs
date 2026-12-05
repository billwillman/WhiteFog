using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SoftKitty
{
    internal sealed class OverTimeEffectTickHost : GraphInstance
    {
        internal static void Run(GraphObject graph, Root root, GraphRuntimeState state)
        {
            var target = state.RootState.GetInvolvedEntity("Target");
            var actor = GameManager.FindEntityInstance(target?.RegisteredId ?? 0);
            var scene = actor ? actor.gameObject.scene : SceneManager.GetActiveScene();
            var go = new GameObject(graph.name + " tick");
            SceneManager.MoveGameObjectToScene(go, scene);
            if (actor) go.transform.position = actor.transform.position;
            var host = go.AddComponent<OverTimeEffectTickHost>();
            host.mGraph = graph;
            host.currentRootInstance = root;
            host.inited = true;
            host.impactHost = SkillPlayback.On(host);
            state.RootState.RootInstance = go;
            state.RootState.DynamicVariableDic = new Dictionary<string, float>(state.RootState.DynamicVariableDic);
            state.RootState.InvolvedEntityDic = new Dictionary<string, ulong>(state.RootState.InvolvedEntityDic);
            state.castProjectileHits ??= new HashSet<ulong>();
            state.NodeStates = (NodeRuntimeState[])state.NodeStates.Clone();
            state.HandlerStates = (HandlerRuntimeState[])state.HandlerStates.Clone();
            host.mRuntime = state;
            try { root.RunActions(host, state); }
            finally { host.impactHost.RetireAfter(0f); }
        }
    }
}
