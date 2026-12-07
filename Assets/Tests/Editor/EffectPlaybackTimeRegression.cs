using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using SoftKitty;
using SoftKitty.MasterCombatCore.Demo;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace WhiteFog.Tests
{
    public static class EffectPlaybackTimeRegression
    {
        private const string Pending = "WhiteFog.Tests.EffectPlaybackTime";

        public static void Run()
        {
            if (!Application.isBatchMode) throw new InvalidOperationException("Run in batch mode.");
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            SessionState.SetBool(Pending, true);
            EditorApplication.EnterPlaymode();
        }

        [InitializeOnLoadMethod]
        private static void Register() => EditorApplication.playModeStateChanged += Verify;

        private static async void Verify(PlayModeStateChange state)
        {
            if (state != PlayModeStateChange.EnteredPlayMode || !SessionState.GetBool(Pending, false)) return;
            SessionState.EraseBool(Pending);
            try
            {
                await Task.Yield();
                SkillPreviewResources.EnsureInitialized();
                await WaitUntil(() => !SkillPreviewResources.IsLoading, "初始化资源索引");
                var holder = new GameObject("Demo character fixture");
                holder.SetActive(false);
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(RegressionArguments.Get("-timingCharacter"));
                var character = UnityEngine.Object.Instantiate(prefab, holder.transform).GetComponent<CharacterControl>();
                foreach (var script in character.GetComponentsInChildren<MonoBehaviour>(true))
                    if (script && !(script is EntityComponent)) script.enabled = false;
                holder.SetActive(true);
                var enemies = GameManager.EntityManagerData.EntityList.Where(e => e.hasMatchingTag("hostile"))
                    .Take(2).Select(e => Enemy(e.uid)).ToArray();
                Require(enemies.Length == 2, "The fixture needs two distinct hostile entities.");
                var action = new InstantiateAction { ClassName = "Instantiate", path = "Assets/Resources/逻辑资源/Common/SoftKittyShared/HintManager.prefab", asChild = true };
                action.BoolValues.Add(true);
                SkillPresentationTargets.SetRuleMode(action, true);
                action.selectionRules.sceneEnemies = true;
                action.selectionRules.maxTargets = 2;
                var graph = new GraphRuntimeState();
                graph.RootState.InvolvedEntityDic = new Dictionary<string, ulong>();
                graph.RootState.SetInvolvedEntity("Dealer", character.EntityInstance.mData);
                int selected = SkillPresentationTargets.Select(action, graph).Count();
                Require(selected == 2, $"Expected two recipients, found {selected}.");
                double spawnTime = CombatClock.Now();
                action.Execute(graph);
                await WaitUntil(() =>
                    enemies[0].GetComponentInChildren<SkillEffectPlaybackTime>(true) &&
                    enemies[1].GetComponentInChildren<SkillEffectPlaybackTime>(true),
                    "等待两个目标完成表现实例化");
                var a = enemies[0].GetComponentInChildren<SkillEffectPlaybackTime>(true);
                var b = enemies[1].GetComponentInChildren<SkillEffectPlaybackTime>(true);
                Require(a && b && a != b && a.StartedAt == spawnTime && b.StartedAt == spawnTime,
                    "Expected an independent timing component on each selected actor's new object.");

                string buff = RegressionArguments.Get("-timingBuff");
                var chest = character.mAnimator.GetBoneTransform(HumanBodyBones.UpperChest);
                double applied = CombatClock.Now();
                character.OnOverTimeChange(buff, null, OverTimeEffectEventType.Add);
                await WaitUntil(() => chest.GetComponentsInChildren<SkillEffectPlaybackTime>(true).Length == 1,
                    "等待初始 Buff 特效生成");
                var original = chest.GetComponentsInChildren<SkillEffectPlaybackTime>(true).Single();
                Require(original.StartedAt == applied, "Missing initial Buff start.");
                await Task.Yield();
                Require(CombatClock.Now() > applied, "The battle clock did not advance.");
                character.OnOverTimeChange(buff, null, OverTimeEffectEventType.Update);
                Require(chest.GetComponentsInChildren<SkillEffectPlaybackTime>(true).Single() == original
                    && original.StartedAt == applied, "Refreshing the same Buff changed its visual or start.");
                character.OnOverTimeChange(buff, null, OverTimeEffectEventType.Remove);
                double reapplied = CombatClock.Now();
                character.OnOverTimeChange(buff, null, OverTimeEffectEventType.Add);
                await WaitUntil(() => chest.GetComponentsInChildren<SkillEffectPlaybackTime>(true).Any(t => t != original),
                    "等待重新施加的 Buff 特效生成");
                var replacement = chest.GetComponentsInChildren<SkillEffectPlaybackTime>(true).Single(t => t != original);
                Require(replacement.StartedAt == reapplied && original.StartedAt == applied, "Reapplied Buff timing leaked across instances.");
                Debug.Log($"EFFECT_PLAYBACK_TIME PASS targets=2 applied={applied:F4} refreshed={original.StartedAt:F4} reapplied={reapplied:F4}");
                EditorApplication.Exit(0);
            }
            catch (Exception error)
            {
                Debug.LogException(error);
                EditorApplication.Exit(1);
            }
        }

        private static EntityComponent Enemy(string uid)
        {
            var go = new GameObject("Effect recipient");
            go.SetActive(false);
            var actor = go.AddComponent<EntityComponent>();
            actor.uid = uid;
            go.SetActive(true);
            actor.AvailableForInteraction = true;
            actor.mData.SetAttributeValue("chp", 80);
            return actor;
        }

        private static async Task WaitUntil(Func<bool> predicate, string detail, double timeoutSeconds = 8d)
        {
            double deadline = EditorApplication.timeSinceStartup + timeoutSeconds;
            while (!predicate())
            {
                if (EditorApplication.timeSinceStartup > deadline)
                    throw new TimeoutException("等待超时：" + detail);
                await Task.Yield();
            }
        }

        private static void Require(bool condition, string detail)
        {
            if (!condition) throw new InvalidOperationException(detail);
        }
    }
}
