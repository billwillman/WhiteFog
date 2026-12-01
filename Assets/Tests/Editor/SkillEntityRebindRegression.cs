using System;
using System.Linq;
using System.Threading.Tasks;
using SoftKitty;
using SoftKitty.MasterCombatCore;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

namespace WhiteFog.Tests
{
    [InitializeOnLoad]
    public static class SkillEntityRebindRegression
    {
        private const string Flag = "WhiteFog.Tests.SkillEntityRebind";
        private const float HitDelay = 0.5f;

        static SkillEntityRebindRegression() => EditorApplication.playModeStateChanged += OnPlayMode;

        public static void Run()
        {
            if (!Application.isBatchMode) throw new InvalidOperationException("Run this regression in batch mode.");
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            SessionState.SetBool(Flag, true);
            EditorApplication.EnterPlaymode();
        }

        private static EntityComponent CreateActor(string uid, float x)
        {
            var go = new GameObject("Test actor");
            go.SetActive(false);
            go.transform.position = Vector3.right * x;
            var actor = go.AddComponent<EntityComponent>();
            actor.uid = uid;
            go.AddComponent<BoxCollider>();
            go.AddComponent<DamageReciever>();
            go.SetActive(true);
            actor.mData.GetAttributeData("chp").SetValue(500);
            return actor;
        }

        private static void Cast(GraphObject graph, EntityComponent caster, EntityComponent target,
            System.Action<Entity, Entity> impact)
        {
            var host = new GameObject("Delayed hit").AddComponent<CombatDamage>();
            host.mGraph = graph;
            SkillPlayback.On(host).OriginalProjectileImpact = impact;
            host.DealDamage(caster.mData, target.mData);
        }

        private static void CheckDamageNumberRebind(EntityComponent actor)
        {
            SkillDamageNumbers.Observe(actor);
            var previous = actor.mData;
            actor.RefreshData();
            if (ReferenceEquals(actor.mData, previous)) throw new InvalidOperationException("Expected new actor data.");
            previous.GetAttributeData("chp").AddValue(-7);
            actor.mData.GetAttributeData("chp").AddValue(-3);
            var labels = actor.GetComponentsInChildren<Text>(true).Where(text => text.enabled).ToArray();
            if (labels.Length != 1 || labels[0].text != "-3")
                throw new InvalidOperationException("Expected one damage number from the new entity only.");
        }

        private static async void OnPlayMode(PlayModeStateChange change)
        {
            if (change != PlayModeStateChange.EnteredPlayMode || !SessionState.GetBool(Flag, false)) return;
            SessionState.EraseBool(Flag);
            try
            {
                var uid = GameSkillPaths.Current.enemyUid;
                GameManager.GetEntity(uid).MultipleInstances = true;
                var caster = CreateActor(uid, -12);
                var recycled = CreateActor(uid, 3);
                var stable = CreateActor(uid, 12);
                var graph = ScriptableObject.CreateInstance<GraphObject>();
                graph.RootSet = SkillWorkbench.CreateSkillRoot(0, false);
                var action = SkillWorkbench.AddConfiguredAction(graph.RootSet, "OriginalSkillVisual", 6, 0);
                action.visualEffect = new OriginalSkillGraph.EffectCue
                {
                    onTarget = true, followBone = true, triggerHit = true,
                    hitDelay = HitDelay, hitBoxSize = Vector3.one * 2
                };
                int hits = 0;
                void OnHit(Entity source, Entity target)
                {
                    hits++;
                    SkillPlayback.ApplyIncomingDamage(source, target, 17);
                }
                Cast(graph, caster, recycled, OnHit);
                Cast(graph, caster, stable, OnHit);
                var oldId = recycled.mData.RuntimeId;
                GameManager.RemoveEntityInstance(uid, recycled);
                GameManager.SetEntityInstance(uid, recycled);
                if (oldId == recycled.mData.RuntimeId) throw new InvalidOperationException("Expected a new runtime ID.");
                var deadline = Time.time + HitDelay + 0.5f;
                while (Time.time < deadline) await Task.Yield();
                if (hits != 1 || stable.mData.GetAttributeFloat("chp") != 483 || recycled.mData.GetAttributeFloat("chp") != 500)
                    throw new InvalidOperationException("The delayed hit must damage only the original, still registered target.");
                CheckDamageNumberRebind(recycled);
                Debug.Log("Entity rebind regression passed. Stable target 483, recycled target 500, new damage number -3.");
                EditorApplication.Exit(0);
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                EditorApplication.Exit(1);
            }
        }
    }
}
