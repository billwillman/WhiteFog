using System;
using System.IO;
using System.Linq;
using SoftKitty;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class OriginalSkillWebBuild
{
    public static void Build()
    {
        string sourceScene = GameSkillPaths.PathOf(GameSkillPaths.Current?.previewScene);
        if (!GameSkillPaths.Current || string.IsNullOrEmpty(sourceScene)) throw new InvalidOperationException("请在当前游戏配置中指定预览场景。");
        var outputKey = GameSkillPaths.Current.webOutputVariable;
        string output = Environment.GetEnvironmentVariable(outputKey);
        if (string.IsNullOrEmpty(output)) throw new ArgumentException("请设置网页构建目录环境变量 " + outputKey);
        string tempScene = AssetDatabase.GenerateUniqueAssetPath(Path.GetDirectoryName(sourceScene) + "/网页试放.unity");
        var compression = PlayerSettings.WebGL.compressionFormat;
        bool fallback = PlayerSettings.WebGL.decompressionFallback;
        Scene scene = default;
        if (!AssetDatabase.CopyAsset(sourceScene, tempScene)) throw new IOException(tempScene);
        try
        {
            scene = EditorSceneManager.OpenScene(tempScene, OpenSceneMode.Additive);
            var members = scene.GetRootGameObjects().SelectMany(x => x.GetComponentsInChildren<EntityComponent>(true)).ToArray();
            var driver = new GameObject(GameSkillPaths.Current.webReceiver).AddComponent<OriginalSkillWebBattle>();
            driver.movement = GameSkillPaths.Current.webMovement;
            driver.center = GameSkillPaths.Current.previewCenter;
            driver.reverseEnemyVisual = GameSkillPaths.Current.reverseEnemyVisual;
            SceneManager.MoveGameObjectToScene(driver.gameObject, scene);
            driver.hero = members.Single(x => x.uid == GameSkillPaths.Current.friendlyUid);
            driver.enemy = members.Single(x => x.uid == GameSkillPaths.Current.enemyUid);
            driver.bird = string.IsNullOrEmpty(GameSkillPaths.Current.enemyVisual) ? null : driver.enemy.transform.Find(GameSkillPaths.Current.enemyVisual);
            driver.skills = GameSkillPaths.Find("t:OriginalSkillGraph", GameSkillPaths.Current?.skillFolder)
                .Select(k => AssetDatabase.LoadAssetAtPath<OriginalSkillGraph>(AssetDatabase.GUIDToAssetPath(k))).ToArray();
            driver.editorSkillIds = OriginalSkillEditorExport.SkillIds();
            driver.editorSkills = driver.editorSkillIds.Select(id =>
                AssetDatabase.LoadAssetAtPath<GraphObject>(AssetDatabase.GUIDToAssetPath(id))).ToArray();
            var camera = scene.GetRootGameObjects().Select(x => x.GetComponent<Camera>()).Single(x => x && x.CompareTag("MainCamera"));
            camera.transform.rotation = Quaternion.Euler(38,0,0);
            camera.transform.position = driver.center + Vector3.up * 1.05f - camera.transform.forward * 16;
            camera.orthographicSize = 4.86f;
            if (!EditorSceneManager.SaveScene(scene)) throw new IOException(tempScene);
            PlayerSettings.WebGL.compressionFormat = WebGLCompressionFormat.Gzip;
            PlayerSettings.WebGL.decompressionFallback = true;
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions{
                scenes = new[]{tempScene}, locationPathName = output, target = BuildTarget.WebGL,
                options = BuildOptions.None });
            if (report.summary.result != BuildResult.Succeeded)
                throw new Exception("WebGL " + report.summary.result + " (" + report.summary.totalErrors + " errors)");
            Debug.Log("QINGYUN_WEB_BUILD_OK " + report.summary.totalSize);
        }
        finally
        {
            PlayerSettings.WebGL.compressionFormat = compression;
            PlayerSettings.WebGL.decompressionFallback = fallback;
            if (scene.IsValid() && scene.isLoaded) EditorSceneManager.CloseScene(scene, true);
            AssetDatabase.DeleteAsset(tempScene);
        }
    }
}
