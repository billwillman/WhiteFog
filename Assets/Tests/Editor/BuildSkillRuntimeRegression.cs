using System;
using System.Linq;
using SoftKitty;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace WhiteFog.Tests
{
    // Batch entry. -regressionSkill is a projectile skill asset path and -regressionPlayer is the output .exe.
    public static class BuildSkillRuntimeRegression
    {
        public static void Run()
        {
            if (!Application.isBatchMode) throw new InvalidOperationException("Run the Player regression build in batch mode.");
            var skill = AssetDatabase.LoadAssetAtPath<OriginalSkillGraph>(RegressionArguments.Get("-regressionSkill"));
            var profile = GameSkillPaths.Current;
            if (!skill || !profile) throw new InvalidOperationException("Missing skill or active game profile.");
            var shot = skill.RootSet.Actions.Where(node => node.ClassName == "Projectile")
                .Select(node => node.projectileSnap).FirstOrDefault(snap => snap && snap.settings.prefab && snap.settings.trail);
            if (!shot) throw new InvalidOperationException("The test skill needs a projectile with both a flight effect and a trail.");

            string playerPath = RegressionArguments.Get("-regressionPlayer");
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var test = new GameObject("Skill runtime regression").AddComponent<SkillRuntimeRegression>();
            test.skill = skill;
            test.legacyLoaderPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(
                AssetDatabase.GUIDToAssetPath("f71070f623a62814c8245fd20066533f"));
            test.skillAddress = AssetDatabase.GetAssetPath(skill);
            test.iconAddress = AssetDatabase.GetDependencies(test.skillAddress, true).First(path =>
                path.Contains("/Resources/") && AssetDatabase.GetMainAssetTypeAtPath(path) == typeof(Texture2D));
            test.projectile = shot;
            test.casterUid = profile.friendlyUid;
            test.targetUid = profile.enemyUid;

            string scenePath = AssetDatabase.GenerateUniqueAssetPath("Assets/SkillRuntimeRegressionScene.unity");
            string soundPath = AssetDatabase.GenerateUniqueAssetPath("Assets/Resources/SkillRegressionHitSound.wav");
            string hitSound = AssetDatabase.GUIDToAssetPath("52040f88281710544afda0111f66a70c");
            if (!AssetDatabase.CopyAsset(hitSound, soundPath))
                throw new InvalidOperationException("Could not stage the MCC hit sound for the Player regression.");
            try
            {
                test.soundAddress = soundPath;
                if (!EditorSceneManager.SaveScene(scene, scenePath)) throw new InvalidOperationException("Failed to save test scene.");
                var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions {
                    scenes = new[] { scenePath },
                    target = BuildTarget.StandaloneWindows64,
                    locationPathName = playerPath,
                    options = BuildOptions.Development,
                    extraScriptingDefines = new[] { "WHITEFOG_SKILL_REGRESSION" }
                });
                if (report.summary.result != BuildResult.Succeeded)
                    throw new InvalidOperationException("Regression Player build failed: " + report.summary.result);
            }
            finally
            {
                AssetDatabase.DeleteAsset(scenePath);
                AssetDatabase.DeleteAsset(soundPath);
            }
        }
    }

    internal static class RegressionArguments
    {
        internal static string Get(string name)
        {
            string[] args = Environment.GetCommandLineArgs();
            int index = Array.IndexOf(args, name);
            if (index < 0 || index + 1 >= args.Length || string.IsNullOrWhiteSpace(args[index + 1])
                || args[index + 1].StartsWith("-", StringComparison.Ordinal))
                throw new ArgumentException("Missing value for " + name);
            return args[index + 1];
        }
    }
}
