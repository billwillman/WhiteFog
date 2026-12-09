using SoftKitty;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

public static class LocalBattleActorExport
{
    // The hair texture stores colour regions. Render its Unity material into a diffuse plate.
    internal static byte[] MaterialPixels(Material mat, Texture tex)
    {
        if (mat.shader != GameSkillPaths.Current?.bakeDiffuseShader)
            return File.ReadAllBytes(AssetDatabase.GetAssetPath(tex));
        var previous = RenderTexture.active;
        var target = RenderTexture.GetTemporary(tex.width, tex.height, 0, RenderTextureFormat.ARGB32);
        var pixels = new Texture2D(tex.width, tex.height, TextureFormat.RGB24, false);
        try {
            Graphics.Blit(tex,target,mat,0);
            RenderTexture.active=target;
            pixels.ReadPixels(new Rect(0,0,tex.width,tex.height),0,0);
            pixels.Apply();
            return pixels.EncodeToPNG();
        } finally {
            RenderTexture.active=previous;
            RenderTexture.ReleaseTemporary(target);
            UnityEngine.Object.DestroyImmediate(pixels);
        }
    }

    private static bool UsesRig(OriginalSkillGraph skill, GameSkillPaths.ActorBake rig) =>
        rig.opponent == skill.previewAsOpponent && (!rig.opponent || rig.model == SkillPrefabField.Resolve(skill.previewEnemyBinding));

    internal static string MotionAsset(AnimationClip clip, OriginalSkillGraph skill)
    {
        var rigs = GameSkillPaths.Current?.actorBakes;
        if (skill && rigs != null && rigs.Any(r => UsesRig(skill, r) && r.animations != null && r.animations.Contains(clip))) return "";
        return AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(clip));
    }

    [Serializable] private class ActorBakeSpec
    {
        public string modelPath, binding, file;
        public bool opponent = true;
        public string[] anchors, animationPaths;
    }
    [Serializable] private class ActorBakeSpecList { public ActorBakeSpec[] items; }

    public static void RegisterActorBakesAndExport()
    {
        string jsonPath = null;
        foreach (var arg in Environment.GetCommandLineArgs())
            if (arg.StartsWith("-bakesJson=", StringComparison.OrdinalIgnoreCase))
                jsonPath = arg.Substring("-bakesJson=".Length).Trim('"');
        var config = GameSkillPaths.Current;
        if (!config) throw new InvalidDataException("Missing game skill paths.");
        if (!string.IsNullOrWhiteSpace(jsonPath) && File.Exists(jsonPath))
        {
            var specList = JsonUtility.FromJson<ActorBakeSpecList>(File.ReadAllText(jsonPath, Encoding.UTF8));
            var list = new List<GameSkillPaths.ActorBake>(config.actorBakes ?? Array.Empty<GameSkillPaths.ActorBake>());
            var existing = new HashSet<string>(list.Where(x => x != null && !string.IsNullOrWhiteSpace(x.binding)).Select(x => x.binding));
            int added = 0;
            foreach (var spec in specList?.items ?? Array.Empty<ActorBakeSpec>())
            {
                if (string.IsNullOrWhiteSpace(spec.binding)) continue;
                var clips = (spec.animationPaths ?? Array.Empty<string>())
                    .Select(p => AssetDatabase.LoadAssetAtPath<AnimationClip>(p)).Where(c => c).ToArray();
                var match = list.FirstOrDefault(x => x != null && x.binding == spec.binding);
                if (match != null)
                {
                    var merged = (match.animations ?? Array.Empty<AnimationClip>()).Concat(clips).Where(c => c).Distinct().ToArray();
                    if (merged.Length != (match.animations?.Length ?? 0))
                    {
                        match.animations = merged;
                        added++;
                    }
                    continue;
                }
                var model = AssetDatabase.LoadAssetAtPath<GameObject>(spec.modelPath);
                if (!model) throw new InvalidDataException("Cannot load model at " + spec.modelPath);
                list.Add(new GameSkillPaths.ActorBake
                {
                    model = model,
                    opponent = spec.opponent,
                    binding = spec.binding,
                    file = spec.file,
                    anchors = spec.anchors ?? Array.Empty<string>(),
                    animations = clips
                });
                existing.Add(spec.binding);
                added++;
            }
            if (added > 0)
            {
                config.actorBakes = list.ToArray();
                EditorUtility.SetDirty(config);
                AssetDatabase.SaveAssets();
                Debug.Log($"[LocalBattleActorExport] Registered {added} new actor bakes.");
            }
        }
        Export();
    }

    [MenuItem("Tools/\u6280\u80fd\u5de5\u4f5c\u53f0/\u5bfc\u51fa\u5f53\u524d\u6e38\u620f H5 \u89d2\u8272 GLB")]
    public static void Export()
    {
        var config = GameSkillPaths.Current;
        if (!config || string.IsNullOrWhiteSpace(config.battleOutput))
            throw new InvalidDataException("Configure the battle output directory before exporting.");
        ExportTo(Path.Combine(Path.GetDirectoryName(Application.dataPath), config.battleOutput));
    }

    internal static void ExportTo(string folder, ISet<string> bindings = null)
    {
        var config = GameSkillPaths.Current;
        if (!config) throw new InvalidDataException("Missing game skill paths.");
        var library = GameSkillPaths.FindSkills("t:OriginalSkillGraph")
            .Select(id => AssetDatabase.LoadAssetAtPath<OriginalSkillGraph>(AssetDatabase.GUIDToAssetPath(id)))
            .Where(g => g).ToArray();
        var files = new Dictionary<string, object>();
        foreach (var rig in config.actorBakes)
        {
            if (bindings != null && !bindings.Contains(rig.binding)) continue;
            ExportActor(rig, library.Where(g => UsesRig(g, rig)), folder, files);
        }
        if (config.sceneActorGlb && !string.IsNullOrWhiteSpace(config.sceneActorBinding) &&
            (bindings == null || bindings.Contains(config.sceneActorBinding)))
            WriteActor(config.sceneActorGlb.bytes, config.sceneActorBinding, folder, files);

        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "actor-glb-index.js"),
            "window.localBattleGlbFiles = " + LocalBattleGlb.Json(files) + ";\n", new UTF8Encoding(false));
    }

    private static void ExportActor(GameSkillPaths.ActorBake rig, IEnumerable<OriginalSkillGraph> skills,
        string folder, Dictionary<string, object> files)
    {
        var root = new GameObject("H5 骨骼采样");
        try {
            if (!rig.model) throw new InvalidDataException("Missing model for " + rig.binding);
            var hero = UnityEngine.Object.Instantiate(rig.model, root.transform, false);
            var bones = hero.GetComponentsInChildren<Transform>(true);
            var anchors = bones.Where(b => rig.anchors?.Contains(b.name) == true).ToArray();
            var weapons = new List<GameObject>();
            if (rig.mount) UnityEngine.Object.Instantiate(rig.mount, root.transform, false);
            if (rig.weapon)
                foreach (var bone in rig.weaponBones)
                    weapons.Add(UnityEngine.Object.Instantiate(rig.weapon, bones.Single(b => b.name == bone), false));
            var clips = (rig.animations ?? Array.Empty<AnimationClip>()).Where(clip => clip)
                .Concat(skills.SelectMany(graph => graph.RootSet.Actions.Where(action => action.ClassName == "Animation")
                    .Select(action => SkillAnimationClipField.Resolve(SoftKitty.SkillMotion.For(action, graph)))).Where(clip => clip)).Distinct();
            WriteRig(root, hero, anchors, weapons, clips, rig.binding, 24, folder, files);
        } finally { UnityEngine.Object.DestroyImmediate(root); }
    }

    private static void WriteRig(GameObject root, GameObject hero, Transform[] anchors, IReadOnlyList<GameObject> weapons,
        IEnumerable<AnimationClip> clips, string binding, float sampleRate, string folder, Dictionary<string, object> files)
    {
        var ordered = clips.ToArray();
        if (ordered.Length == 0) throw new InvalidDataException("Missing animations for " + binding);
        var glb = new LocalBattleGlb(root);
        var particleShader = GameSkillPaths.Current?.particleShader;
        foreach (var renderer in root.GetComponentsInChildren<Renderer>(true))
            if ((renderer is MeshRenderer || renderer is SkinnedMeshRenderer) &&
                (particleShader == null || renderer.sharedMaterial?.shader != particleShader))
                glb.AddRenderer(renderer, weapons);

        var rootAnim = hero.GetComponent<Animator>();
        var childAnim = rootAnim ? rootAnim : hero.GetComponentInChildren<Animator>(true);
        var animRoot = childAnim ? childAnim.gameObject : hero;
        foreach (var clip in ordered)
            glb.AddAnimation(animRoot, clip, AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(clip)), sampleRate);

        WriteActor(glb.Encode(anchors, ordered[0].name), binding, folder, files);
    }

    private static void WriteActor(byte[] bytes, string binding, string folder, Dictionary<string, object> files)
    {
        if (string.IsNullOrWhiteSpace(binding) || binding.Any(c => !char.IsLetterOrDigit(c) && c != '_' && c != '-'))
            throw new InvalidDataException("Invalid H5 actor binding " + binding);
        if (bytes.Length < 20 || BitConverter.ToUInt32(bytes, 0) != 0x46546c67 ||
            BitConverter.ToUInt32(bytes, 4) != 2 || BitConverter.ToUInt32(bytes, 8) != bytes.Length)
            throw new InvalidDataException("Invalid GLB 2.0 for " + binding);
        string actorFolder = Path.Combine(folder, "actors");
        Directory.CreateDirectory(actorFolder);
        File.WriteAllBytes(Path.Combine(actorFolder, binding + ".glb"), bytes);
        // Offline previews opened with file:// load the same GLB through a script.
        File.WriteAllText(Path.Combine(actorFolder, binding + ".glb.js"),
            "window.localBattleGlbs ??= {};\nwindow.localBattleGlbs['" + binding + "']='" +
            Convert.ToBase64String(bytes) + "';\n", new UTF8Encoding(false));
        files.Add(binding, "actors/" + binding + ".glb");
    }
}
