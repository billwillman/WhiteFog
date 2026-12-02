using System;
using System.Linq;
using SoftKitty;
using UnityEditor;
using UnityEditor.Build;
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

            VerifyAudioEditorPipeline();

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
            string lateSoundPath = AssetDatabase.GenerateUniqueAssetPath("Assets/Resources/SkillRegressionLateSound.wav");
            string hitSound = AssetDatabase.GUIDToAssetPath("52040f88281710544afda0111f66a70c");
            if (!AssetDatabase.CopyAsset(hitSound, soundPath) || !AssetDatabase.CopyAsset(hitSound, lateSoundPath))
                throw new InvalidOperationException("Could not stage the MCC hit sounds for the Player regression.");
            try
            {
                test.soundAddress = soundPath;
                test.lateSoundAddress = lateSoundPath;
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
                AssetDatabase.DeleteAsset(lateSoundPath);
            }
        }

        public static void VerifyAudioEditorPipeline()
        {
            const string tempRoot = "Assets/Resources/_SkillAudioPipelineCheck";
            AssetDatabase.DeleteAsset(tempRoot);
            AssetDatabase.CreateFolder("Assets/Resources", "_SkillAudioPipelineCheck");
            AssetDatabase.CreateFolder(tempRoot, "Sub");
            try
            {
                string sourceHit = AssetDatabase.GUIDToAssetPath("52040f88281710544afda0111f66a70c");
                string clipAPath = tempRoot + "/Sub/ClipA.wav";
                string clipBPath = tempRoot + "/ClipB.wav";
                if (!AssetDatabase.CopyAsset(sourceHit, clipAPath) || !AssetDatabase.CopyAsset(sourceHit, clipBPath))
                    throw new InvalidOperationException("Failed to copy test audio clips.");

                var clipA = AssetDatabase.LoadAssetAtPath<AudioClip>(clipAPath);
                string buildErr = null;
                if (!clipA || !SkillAudioClipField.TryBuildBinding(clipA, out var binding, out buildErr))
                    throw new InvalidOperationException("TryBuildBinding failed: " + buildErr);

                var tempGraph = ScriptableObject.CreateInstance<OriginalSkillGraph>();
                tempGraph.RootSet = new Root { Uid = "Node0", ClassName = "Combat" };
                var soundAction = new SoftKitty.Action(tempGraph.RootSet) { ClassName = "PlaySound", WaitTime = 0.25f };
                soundAction.ResetInputPortSetting();
                SkillAudioClipField.ApplyBinding(soundAction, binding);
                tempGraph.RootSet.Actions.Add(soundAction);
                string graphPath = tempRoot + "/TempAudioSkill.asset";
                AssetDatabase.CreateAsset(tempGraph, graphPath);
                AssetDatabase.SaveAssets();

                if (SkillAudioClipField.Resolve(soundAction, out bool missing0, out _) != clipA || missing0 ||
                    !SkillAudioClipField.TimelineInfo(soundAction, out string tlName, out float tlSec) ||
                    tlName != "ClipA" || Mathf.Abs(tlSec - clipA.length) > 0.0001f)
                    throw new InvalidOperationException("Audio binding or TimelineInfo did not resolve ClipA.");

                // 1) Rename file and move parent folder; verify unopened asset updates path + StringValues[0].
                string renamedPath = tempRoot + "/Sub/ClipA_Renamed.wav";
                if (!string.IsNullOrEmpty(AssetDatabase.MoveAsset(clipAPath, renamedPath)))
                    throw new InvalidOperationException("Failed to rename ClipA.");
                string movedFolder = tempRoot + "/MovedSub";
                if (!string.IsNullOrEmpty(AssetDatabase.MoveAsset(tempRoot + "/Sub", movedFolder)))
                    throw new InvalidOperationException("Failed to move parent audio folder.");
                SkillAudioClipField.FlushPendingSaves();

                string expectedMovedPath = movedFolder + "/ClipA_Renamed.wav";
                Resources.UnloadAsset(tempGraph);
                var reloaded = AssetDatabase.LoadAssetAtPath<OriginalSkillGraph>(graphPath);
                var reloadedAction = reloaded.RootSet.Actions[0];
                if (reloadedAction.audioBinding?.path != expectedMovedPath ||
                    reloadedAction.StringValues[0] != expectedMovedPath ||
                    reloadedAction.audioBinding.guid != binding.guid ||
                    SkillAudioClipField.Resolve(reloadedAction, out bool missingAfterMove, out _) == null || missingAfterMove)
                    throw new InvalidOperationException("Moving audio file/folder did not update stored path: " + reloadedAction.audioBinding?.path);

                SkillAudioClipField.CheckBuild();

                // 2) Delete original clip and place imposter with different GUID at the exact old path.
                AssetDatabase.DeleteAsset(expectedMovedPath);
                if (!AssetDatabase.CopyAsset(clipBPath, expectedMovedPath))
                    throw new InvalidOperationException("Failed to stage imposter audio at old path.");

                var resolvedImposter = SkillAudioClipField.Resolve(reloadedAction, out bool missingImposter, out _);
                if (resolvedImposter != null || !missingImposter)
                    throw new InvalidOperationException("Broken GUID mistakenly bound to same-path imposter AudioClip.");

                bool blockedInvalidGuid = false;
                try { SkillAudioClipField.CheckBuild(); }
                catch (BuildFailedException) { blockedInvalidGuid = true; }
                if (!blockedInvalidGuid)
                    throw new InvalidOperationException("CheckBuild did not reject broken GUID with imposter file.");

                Debug.Log($"AUDIO_EDITOR_PIPELINE PASS guid={binding.guid} length={binding.clipLength:0.000} movedPath={expectedMovedPath} imposterRejected=true");
            }
            finally
            {
                AssetDatabase.DeleteAsset(tempRoot);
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
