using System;
using System.Collections.Generic;
using System.Linq;
using SoftKitty;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace WhiteFog.Tests
{
    public static class SectorSelectionRegression
    {
        private sealed class Recorder : SoftKitty.Action
        {
            public readonly List<string> targets = new List<string>();
            private readonly EntityClass selected = new EntityClass { Type = EntityType.SelectedTarget };
            public override void Run(GraphInstance instance, GraphRuntimeState state)
                => targets.Add(SkillPlayback.FindActor(selected.GetEntity(state)).name);
        }

        public static void Run()
        {
            if (Application.isPlaying) throw new InvalidOperationException("Run in Edit Mode.");
            var scene = EditorSceneManager.NewPreviewScene();
            var actors = new List<EntityComponent>();
            var previousPlayer = GameManager.GetPlayerInstance();
            string path = null;
            try
            {
                EntityComponent Place(string uid, string label, float x, float z)
                {
                    var go = new GameObject(label);
                    SceneManager.MoveGameObjectToScene(go, scene);
                    go.transform.position = new Vector3(x, 0, z);
                    var actor = go.AddComponent<EntityComponent>();
                    actor.uid = uid;
                    actors.Add(actor);
                    GameManager.SetEntityInstance(uid, actor);
                    return actor;
                }
                var caster = Place(GameSkillPaths.Current.friendlyUid, "caster", 0, 0);
                var enemies = GameManager.EntityManagerData.EntityData.EntityList
                    .Where(e => e.hasMatchingTag("hostile") && e.AvailableForInteraction && e.GetAttributeFloat("chp") > 0)
                    .Select(e => e.uid).Take(5).ToArray();
                if (enemies.Length < 5) throw new InvalidOperationException("This fixture needs five distinct live hostile templates.");
                Place(enemies[0], "rear", 0, -1);
                Place(enemies[1], "right", 2, 0);
                Place(enemies[2], "front", 0, 4);
                Place(enemies[3], "edge", 4, 4);
                Place(enemies[4], "far", 0, 9);
                var state = new GraphRuntimeState {
                    RootState = new RootRuntimeState {
                        RootInstance = caster.gameObject,
                        InvolvedEntityDic = new Dictionary<string, ulong> { { "Dealer", caster.mData.RuntimeId } },
                        DynamicVariableDic = new Dictionary<string, float>()
                    },
                    NodeStates = Array.Empty<NodeRuntimeState>(), HandlerStates = Array.Empty<HandlerRuntimeState>()
                };
                var local = new SkillTargetSelection { sceneEnemies = true, maxTargets = 2,
                    filters = new List<TargetFilter> { new TargetAlive() },
                    priorities = new List<TargetPriority> { new TargetNearest() } };
                var action = new SelectTargetAction { Uid = "selector", selectionRules = local };
                var recorder = new Recorder();
                action.outputPort.Add(new PortSetting());
                action.outputPort[0].connectedNodes.Add(recorder);
                void Check(string trial, params string[] expected)
                {
                    recorder.targets.Clear();
                    action.Execute(state);
                    string result = string.Join(", ", recorder.targets);
                    if (!expected.SequenceEqual(recorder.targets))
                        throw new InvalidOperationException(trial + ": expected " + string.Join(", ", expected) + ", got " + result);
                    Debug.Log("SECTOR_SELECTION " + trial + " => " + result);
                }
                Check("control without sector", "rear", "right");
                var sector = new TargetInSector { radius = 8, angle = 90 };
                local.filters.Add(sector);
                Check("local, facing forward", "front", "edge");
                local.maxTargets = 5;
                Check("radius excludes far even with spare slots", "front", "edge");
                local.maxTargets = 2;
                var asset = ScriptableObject.CreateInstance<SkillTargetRule>();
                asset.settings = new SkillTargetSelection { sceneEnemies = true, maxTargets = 2,
                    filters = new List<TargetFilter> { new TargetAlive(), new TargetInSector { radius = 8, angle = 90 } },
                    priorities = new List<TargetPriority> { new TargetNearest() } };
                path = AssetDatabase.GenerateUniqueAssetPath("Assets/Tests/Editor/SectorTrial.asset");
                AssetDatabase.CreateAsset(asset, path);
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
                action.selectionRuleAsset = AssetDatabase.LoadAssetAtPath<SkillTargetRule>(path);
                sector.yawOffset = 90;
                Check("shared asset, local offset ignored", "front", "edge");
                caster.transform.rotation = Quaternion.Euler(0, 90, 0);
                Check("shared asset, caster turns right", "right", "edge");
                caster.transform.rotation = Quaternion.identity;
                action.selectionRuleAsset = null;
                Check("local offset +90", "right", "edge");
                sector.angle = 60;
                Check("narrower angle", "right");
                sector.yawOffset = 180;
                Check("local offset 180", "rear");
                Debug.Log("SECTOR_SELECTION PASS");
            }
            finally
            {
                foreach (var actor in actors) GameManager.RemoveEntityInstance(actor.uid, actor);
                EditorSceneManager.ClosePreviewScene(scene);
                GameManager.SetPlayerInstance(previousPlayer);
                if (path != null) AssetDatabase.DeleteAsset(path);
            }
        }
    }
}
