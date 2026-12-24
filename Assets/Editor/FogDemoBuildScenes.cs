using System.Linq;
using UnityEditor;

// Select the startup scene for the standard build window without changing the
// shared scene list read directly by the MiniGame exporter.
public static class FogDemoBuildScenes
{
    const string MiniGameMain = "Assets/Main.scene";
    const string Desktop = "Assets/Scenes/WhiteFog.unity";
    const string Mobile = "Assets/Scenes/WhiteFog_WeChat.unity";

    [InitializeOnLoadMethod]
    static void OnLoad() => BuildPlayerWindow.RegisterGetBuildPlayerOptionsHandler(GetBuildOptions);

    static BuildPlayerOptions GetBuildOptions(BuildPlayerOptions defaults)
    {
        var options = BuildPlayerWindow.DefaultBuildMethods.GetBuildPlayerOptions(defaults);
        options.scenes = Select(options.target, EditorBuildSettings.scenes, options.scenes);
        return options;
    }

    internal static string[] Select(BuildTarget target, EditorBuildSettingsScene[] scenes, string[] defaults)
    {
        string activeScene = target == BuildTarget.MiniGame && scenes.Any(s => s.path == MiniGameMain)
            ? MiniGameMain
            : (target == BuildTarget.MiniGame || target == BuildTarget.WebGL ? Mobile : Desktop);
        if (!scenes.Any(s => s.path == activeScene)) return defaults;

        return scenes.Where(s => s.path == activeScene ||
                (s.enabled && s.path != MiniGameMain && s.path != Desktop && s.path != Mobile))
            .Select(s => s.path).ToArray();
    }
}
