using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

// Bake poses on the authoring machine so the H5 renderer needs neither an Animator nor a Unity player.
public static class LocalBattleActorExport
{
    private const string Art = "Assets/WhiteFog/OriginalSkills/";
    [Serializable] private class Actor { public List<Part> parts = new List<Part>(); public List<Clip> clips = new List<Clip>(); }
    [Serializable] private class Part { public string attachment, bone, uv, indices, texture; public float cutoff; }
    [Serializable] private class Anchor { public string name; public Vector3[] positions; }
    [Serializable] private class Clip { public Anchor[] anchors; public string name; public float duration; public int frames; public string[] vertices; public bool[] floatVertices; }

    private static string Pack(short[] values)
    {
        byte[] bytes = new byte[values.Length * 2];
        Buffer.BlockCopy(values, 0, bytes, 0, bytes.Length);
        return Convert.ToBase64String(bytes);
    }

    // The hair texture stores colour regions. Render its Unity material into a diffuse plate.
    private static byte[] MaterialPixels(Material mat, Texture tex)
    {
        if (mat.shader.name != "WhiteFog/Original Hair Preview")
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

    private static readonly string[] HeroClips = {
        "chr_male_lod1@idle_yj", "chr_male_001@jian_pokong_25090", "SourceCombat/chr_male_001@jian_jichu_21020",
        "SourceCombat/chr_male_001@jian_liuxing_25120", "SourceCombat/Shaoyang/chr_male_001@zhi_shaoyang_22020",
        "SourceCombat/补录/chr_male_001@jian_baihong_22030", "SourceCombat/杨家枪与冰魄箭/chr_male_001@anqi_bingpo_23060"
    };
    private static readonly string[] EnemyClips = {"SourceCombat/boss_dubi@attidle","SourceCombat/boss_dubi@skill02_102412"};

    internal static string MotionAsset(AnimationClip clip, bool enemy)
    {
        string path = AssetDatabase.GetAssetPath(clip);
        return (enemy ? EnemyClips : HeroClips).Any(name => Art + name + ".anim" == path)
            ? "" : AssetDatabase.AssetPathToGUID(path);
    }

    [MenuItem("Tools/技能工作台/烘焙 H5 剑修战斗模型")]
    public static void Export()
    {
        var library = AssetDatabase.FindAssets("t:OriginalSkillGraph", new[]{"Assets/WhiteFog/Skills/宗师之上"})
            .Select(guid => AssetDatabase.LoadAssetAtPath<SoftKitty.OriginalSkillGraph>(AssetDatabase.GUIDToAssetPath(guid))).ToArray();
        Bake("男角色001", HeroClips, true, "local-swordsman.js", "localSwordsman", library.Where(g => !g.previewAsOpponent));
        Bake("SourceCombat/独臂木侠", EnemyClips, false, "local-wooden-swordsman.js", "localWoodenSwordsman", library.Where(g => g.previewAsOpponent));
        BakeFlyingTarget();
    }

    private static void BakeFlyingTarget()
    {
        const string path = "Assets/WhiteFog/SkillPreview/角色预览.unity";
        var scene = SceneManager.GetSceneByPath(path);
        bool opened = !scene.IsValid() || !scene.isLoaded;
        if (opened) scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
        try {
            var view = scene.GetRootGameObjects().SelectMany(go => go.GetComponentsInChildren<Animation>(true))
                .Single(animation => animation.name == "小雕 · 飞行");
            var root = new GameObject("H5 小雕采样");
            try {
                var model = UnityEngine.Object.Instantiate(view.gameObject, root.transform, false);
                model.transform.localPosition = view.transform.localPosition;
                model.transform.localRotation = Quaternion.identity;
                WriteRig(root, model, Array.Empty<Transform>(), new List<GameObject>(), new[]{view.clip},
                    _ => "", "local-flying-target.js", "localFlyingTarget", view.clip.frameRate);
            } finally { UnityEngine.Object.DestroyImmediate(root); }
        } finally { if (opened) EditorSceneManager.CloseScene(scene, true); }
    }

    private static void Bake(string prefab, string[] animations, bool mounted, string file, string binding, IEnumerable<SoftKitty.OriginalSkillGraph> skills)
    {
        var root = new GameObject("H5 骨骼采样");
        try {
            GameObject Place(string name, Transform parent) => UnityEngine.Object.Instantiate(
                AssetDatabase.LoadAssetAtPath<GameObject>(Art + name + ".prefab"), parent, false);
            var hero = Place(prefab, root.transform);
            var bones = hero.GetComponentsInChildren<Transform>(true);
            var anchors = bones.Where(b => new[] {"root","weapon_r","vfx_p_hit","Bip01 R Hand"}.Contains(b.name)).ToArray();
            var weapons = new List<GameObject>();
            if (mounted) {
                Place("御剑坐骑", root.transform);
                foreach (var bone in new[] {"Bip01 R Hand","weapon_r"})
                    weapons.Add(Place("eff_cha_JianPugong_Weapon", bones.Single(b => b.name == bone)));
            }
            var clips = animations.Select(name => AssetDatabase.LoadAssetAtPath<AnimationClip>(Art + name + ".anim"))
                .Concat(skills.SelectMany(graph => graph.RootSet.Actions.Where(action => action.ClassName == "Animation")
                    .Select(action => SoftKitty.SkillMotion.For(action, graph).clip)).Where(clip => clip)).Distinct();
            WriteRig(root, hero, anchors, weapons, clips, clip => MotionAsset(clip, !mounted), file, binding, 24);
        } finally { UnityEngine.Object.DestroyImmediate(root); }
    }

    private static void WriteRig(GameObject root, GameObject hero, Transform[] anchors, List<GameObject> weapons,
        IEnumerable<AnimationClip> clips, Func<AnimationClip,string> motionId, string file, string binding, float sampleRate)
    {
        var actor = new Actor();
        var mesh = new Mesh();
        try {
            var renderers = root.GetComponentsInChildren<Renderer>(true).Where(r => r is MeshRenderer || r is SkinnedMeshRenderer).ToArray();
            Mesh Source(Renderer r) => r is SkinnedMeshRenderer sk ? sk.sharedMesh : r.GetComponent<MeshFilter>().sharedMesh;
            foreach (var r in renderers) {
                var src = Source(r);
                var mat = r.sharedMaterial;
                if (!src || !mat || src.subMeshCount != 1) throw new InvalidDataException("模型或材质缺失 " + r.name);
                var tex = mat.HasProperty("_BaseMap") ? mat.GetTexture("_BaseMap") : mat.mainTexture;
                if (!tex) tex = mat.mainTexture;
                if (!tex) throw new InvalidDataException("缺少贴图 " + mat.name);
                actor.parts.Add(new Part {
                    attachment = weapons.Any(w => r.transform.IsChildOf(w.transform)) ? "eff_cha_JianPugong_Weapon" : "",
                    bone = weapons.FirstOrDefault(w => r.transform.IsChildOf(w.transform))?.transform.parent.name,
                    texture = "data:image/png;base64," + Convert.ToBase64String(MaterialPixels(mat,tex)),
                    cutoff = mat.HasProperty("_Cutoff") ? mat.GetFloat("_Cutoff") : .01f,
                    uv = Pack(src.uv.SelectMany(v => new[]{(short)Mathf.RoundToInt(v.x*4096), (short)Mathf.RoundToInt(v.y*4096)}).ToArray()),
                    indices = Pack(src.triangles.Select(i => unchecked((short)checked((ushort)i))).ToArray())
                });
            }
            var folder = Path.Combine(Path.GetDirectoryName(Application.dataPath), "QingyunSect/LoginDemo/battle-art");
            Directory.CreateDirectory(Path.Combine(folder, "motions"));
            foreach (var source in clips) {
                int count = Mathf.CeilToInt(source.length * sampleRate) + 1;
                var data = new Clip { name=source.name, anchors=anchors.Select(b => new Anchor {name=b.name, positions=new Vector3[count]}).ToArray(), frames=count, duration=source.length, vertices=new string[renderers.Length] };
                var streams = renderers.Select(r => new List<float>()).ToArray();
                for (int frame=0; frame<count; frame++) {
                    source.SampleAnimation(hero, source.length*frame/(count-1));
                    for (int a=0; a<anchors.Length; a++) data.anchors[a].positions[frame]=anchors[a].position;
                    for (int i=0; i<renderers.Length; i++) {
                        var r = renderers[i];
                        bool animated = r is SkinnedMeshRenderer || weapons.Any(w => r.transform.IsChildOf(w.transform));
                        if (frame > 0 && !animated) continue;
                        var src = Source(r);
                        if (r is SkinnedMeshRenderer sk) { sk.BakeMesh(mesh); src=mesh; }
                        foreach (var v in src.vertices) {
                            var p = r.transform.TransformPoint(v);
                            for (int axis=0; axis<3; axis++) streams[i].Add(p[axis]);
                        }
                    }
                }
                for (int i=0; i<renderers.Length; i++) {
                    var values = streams[i];
                    if (values.Any(v => float.IsNaN(v) || float.IsInfinity(v)))
                        throw new InvalidDataException(source.name + " contains a non-finite vertex on " + renderers[i].name);
                    if (values.Any(v => v * 2048f > short.MaxValue || v * 2048f < short.MinValue)) {
                        // Preserve the remaining vertices' precision even if just one animated bone travels far out of frame.
                        if (data.floatVertices == null) data.floatVertices = new bool[renderers.Length];
                        data.floatVertices[i] = true;
                        var bytes = new byte[values.Count * sizeof(float)];
                        Buffer.BlockCopy(values.ToArray(), 0, bytes, 0, bytes.Length);
                        data.vertices[i] = Convert.ToBase64String(bytes);
                    } else {
                        data.vertices[i] = Pack(values.Select(v => checked((short)Mathf.RoundToInt(v * 2048f))).ToArray());
                    }
                }
                string id = motionId(source);
                if (id.Length == 0) actor.clips.Add(data);
                else File.WriteAllText(Path.Combine(folder, "motions", id + ".js"),
                    "window.localBattleMotions ??= {};\nwindow.localBattleMotions['" + id + "']='" + Compress(data) + "';\n", new UTF8Encoding(false));
            }
            File.WriteAllText(Path.Combine(folder,file), "window." + binding + "='" + Compress(actor) + "';\n", new UTF8Encoding(false));
        } finally { UnityEngine.Object.DestroyImmediate(mesh); }
    }

    private static string Compress<T>(T data)
    {
        using var bytes = new MemoryStream();
        using (var zip = new GZipStream(bytes, CompressionMode.Compress, true)) {
            var json = Encoding.UTF8.GetBytes(JsonUtility.ToJson(data));
            zip.Write(json,0,json.Length);
        }
        return Convert.ToBase64String(bytes.ToArray());
    }
}
