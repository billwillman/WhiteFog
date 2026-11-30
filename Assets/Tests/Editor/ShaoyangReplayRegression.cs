using System;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using SoftKitty;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace WhiteFog.Tests
{
    public static class ShaoyangReplayRegression
    {
        private const string Pending = "WhiteFog.Tests.ShaoyangReplay";
        private const string SkillPath = "Assets/GameContent/宗师之上/Skills/宗师之上/少阳指.asset";

        public static void Run()
        {
            if (!Application.isBatchMode) throw new InvalidOperationException("Run the preview regression in batch mode.");
            var profile = GameSkillPaths.Current;
            if (!profile || !profile.previewScene) throw new InvalidOperationException("Missing workbench preview scene.");
            EditorSceneManager.OpenScene(AssetDatabase.GetAssetPath(profile.previewScene));
            SessionState.SetBool(Pending, true);
            EditorApplication.EnterPlaymode();
        }

        [InitializeOnLoadMethod]
        private static void Register()
        {
            if (Application.isBatchMode) EditorApplication.playModeStateChanged += OnPlayModeChanged;
        }

        private static async void OnPlayModeChanged(PlayModeStateChange state)
        {
            if (state != PlayModeStateChange.EnteredPlayMode || !SessionState.GetBool(Pending, false)) return;
            SessionState.EraseBool(Pending);
            try
            {
                await CheckReplay();
                Debug.Log("SHAOYANG_REPLAY PASS");
                EditorApplication.Exit(0);
            }
            catch (Exception error)
            {
                Debug.LogException(error);
                EditorApplication.Exit(1);
            }
        }

        private static async Task CheckReplay()
        {
            var skill = AssetDatabase.LoadAssetAtPath<OriginalSkillGraph>(SkillPath);
            Require(skill, "Missing Shaoyang skill at " + SkillPath);
            SkillWorkbench.Open(skill);
            var workbench = EditorWindow.GetWindow<SkillWorkbench>();
            var settings = new SerializedObject(workbench);
            settings.FindProperty("page").intValue = 3; // Workbench Preview tab.
            settings.FindProperty("previewMode").intValue = 0;
            settings.FindProperty("previewTargetPair").boolValue = true;
            settings.FindProperty("demoRange").floatValue = 8f;
            settings.ApplyModifiedPropertiesWithoutUndo();

            var enemyUid = GameSkillPaths.Current.enemyUid;
            var scene = SceneManager.GetActiveScene();
            EntityComponent previousRight = null;
            float initialLeftHp = 0, initialRightHp = 0;
            for (int cast = 1; cast <= 2; cast++)
            {
                // Queue cast 2 in the same continuation that observed cast 1's visible number.
                workbench.QueueDemoPreview();
                double deadline = EditorApplication.timeSinceStartup + 15;
                EntityComponent[] birds;
                do
                {
                    Require(EditorApplication.timeSinceStartup < deadline, $"Cast {cast} did not create a new target pair.");
                    await Task.Yield();
                    birds = UnityEngine.Object.FindObjectsOfType<EntityComponent>()
                        .Where(actor => actor.uid == enemyUid && actor.gameObject.scene == scene)
                        .OrderBy(actor => actor.transform.position.x).ToArray();
                } while (birds.Length != 2 || birds[1] == previousRight);

                var left = birds[0];
                var right = birds[1];
                previousRight = right;
                Require(left.transform.position.x < right.transform.position.x && !ReferenceEquals(left.mData, right.mData),
                    "Expected two separate targets with independent HP.");
                if (cast == 1)
                {
                    initialLeftHp = left.GetAttributeFloat("chp");
                    initialRightHp = right.GetAttributeFloat("chp");
                }
                Require(left.GetAttributeFloat("chp") == initialLeftHp && right.GetAttributeFloat("chp") == initialRightHp,
                    $"Cast {cast} did not start with both targets at their initial HP.");
                while (left.GetAttributeFloat("chp") == initialLeftHp)
                {
                    CheckTarget(right, initialRightHp, "", $"cast {cast}, right before hit");
                    CheckTarget(left, initialLeftHp, "", $"cast {cast}, left before hit");
                    Require(EditorApplication.timeSinceStartup < deadline, $"Cast {cast} did not damage the left target.");
                    await Task.Yield();
                }

                float remaining = left.GetAttributeFloat("chp");
                Require(remaining < initialLeftHp, $"Cast {cast} did not reduce the left target's HP.");
                string number = (remaining - initialLeftHp).ToString("0.##", CultureInfo.InvariantCulture);
                CheckTarget(left, remaining, number, $"cast {cast}, left on hit");
                CheckTarget(right, initialRightHp, "", $"cast {cast}, right on hit");
                Debug.Log($"SHAOYANG_REPLAY cast={cast} leftHP={initialLeftHp}->{remaining} leftText={number} rightHP={initialRightHp} rightText=none");

                if (cast == 2)
                {
                    while (VisibleNumbers(left) == number)
                    {
                        CheckTarget(right, initialRightHp, "", "right while replay number is visible");
                        Require(EditorApplication.timeSinceStartup < deadline, "The replay number did not expire.");
                        await Task.Yield();
                    }
                    CheckTarget(left, remaining, "", "left after expiry");
                    CheckTarget(right, initialRightHp, "", "right after expiry");
                }
            }
        }

        private static string VisibleNumbers(EntityComponent actor) => string.Join(",", actor.GetComponentsInChildren<Text>()
            .Where(t => t.isActiveAndEnabled && t.canvas && t.canvas.isActiveAndEnabled && t.text.StartsWith("-", StringComparison.Ordinal))
            .Select(t => t.text));

        private static void CheckTarget(EntityComponent actor, float expectedHp, string expectedNumbers, string phase)
        {
            float hp = actor.GetAttributeFloat("chp");
            string numbers = VisibleNumbers(actor);
            Require(hp == expectedHp && numbers == expectedNumbers,
                $"{phase}: expected HP {expectedHp} and text [{expectedNumbers}], saw HP {hp} and text [{numbers}].");
        }

        private static void Require(bool condition, string failure)
        {
            if (!condition) throw new InvalidOperationException(failure);
        }
    }
}
