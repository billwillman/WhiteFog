using SoftKitty;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Rendering;

// Capture the restored particle prefabs from the same camera elevation as the local battle.
public static class LocalBattleEffectExport
{
    [Serializable] private class Sheet {
        public string image, light;
        public int rate = 30, cell = 320, cols = 8, count;
        public float metres;
        public float bakedFlightSpeed;
        public bool depthCoverage;
        public float innerFraction;
    }

    // Reuse the particle shader's UV, dissolve and opacity calculations when recording visible depths.
    private sealed class ParticleDepth : IDisposable
    {
        private readonly List<(Renderer renderer, Material[] original, Material[] depth)> bindings = new();
        private readonly Dictionary<Material, Material> copies = new();
        public bool Available => bindings.Count > 0;

        public ParticleDepth(GameObject root, Camera camera)
        {
            var renderers = root.GetComponentsInChildren<Renderer>(true);
            var materials = renderers.SelectMany(r => r.sharedMaterials).Distinct().ToArray();
            if (materials.Length == 0 || materials.Any(m => !m || m.shader != GameSkillPaths.Current?.particleShader)) return;
            int always = (int)CompareFunction.Always;
            if (materials.All(m => m.GetFloat("_ZTest") == always)) return;
            float origin = camera.WorldToViewportPoint(root.transform.position).z;
            foreach (var source in materials)
            {
                var depth = new Material(source);
                depth.EnableKeyword("H5_PARTICLE_DEPTH_CAPTURE");
                depth.SetVector("_H5DepthCapture", new Vector4(origin, .5f / camera.orthographicSize,
                    source.GetFloat("_FxDstBlend") == (int)BlendMode.One ? 1 : 0, source.GetFloat("_ZTest") == always ? 1 : 0));
                depth.SetFloat("_FxSrcBlend", (int)BlendMode.One);
                depth.SetFloat("_FxDstBlend", (int)BlendMode.Zero);
                depth.SetFloat("_ZWrite", 1);
                copies.Add(source, depth);
            }
            foreach (var r in renderers)
            {
                var originals = r.sharedMaterials;
                bindings.Add((r, originals, originals.Select(m => copies[m]).ToArray()));
            }
        }

        public void Use(bool depth)
        {
            foreach (var binding in bindings) binding.renderer.sharedMaterials = depth ? binding.depth : binding.original;
        }
        public void Dispose()
        {
            foreach (var copy in copies.Values) UnityEngine.Object.DestroyImmediate(copy);
        }
    }

    [MenuItem("Tools/技能工作台/烘焙 H5 战斗粒子")]
    public static void Export()
    {
        var args = Environment.GetCommandLineArgs();
        var ids = ReadFilter(args, "-exportSkillIds")?.Select(int.Parse).ToHashSet();
        var effectNames = ReadFilter(args, "-exportEffectNames")?.ToHashSet(StringComparer.Ordinal);
        var skills = GameSkillPaths.FindSkills("t:OriginalSkillGraph")
            .Select(guid => AssetDatabase.LoadAssetAtPath<SoftKitty.OriginalSkillGraph>(AssetDatabase.GUIDToAssetPath(guid)));
        if (ids != null) skills = skills.Where(g => g && ids.Contains(g.sourceId));
        Export(skills, effectNames);
    }

    [MenuItem("Tools/技能工作台/烘焙选中技能的 H5 战斗粒子")]
    public static void Selected() => Export(Selection.objects.OfType<SoftKitty.OriginalSkillGraph>());

    private static string[] ReadFilter(string[] args, string option)
    {
        int index = Array.IndexOf(args, option);
        if (index < 0) return null;
        if (index + 1 == args.Length || args[index + 1].StartsWith("-", StringComparison.Ordinal))
            throw new ArgumentException(option + " requires a comma-separated value.");
        var values = args[index + 1].Split(',').Select(value => value.Trim()).ToArray();
        if (values.Any(string.IsNullOrEmpty))
            throw new ArgumentException(option + " requires non-empty values.");
        return values;
    }

    public static void Export(IEnumerable<SoftKitty.OriginalSkillGraph> skills) => Export(skills, null);

    private static void Export(IEnumerable<SoftKitty.OriginalSkillGraph> skills, HashSet<string> effectNames)
    {
        var scene = EditorSceneManager.NewPreviewScene();
        var cameraObject = new GameObject("H5 粒子相机");
        SceneManager.MoveGameObjectToScene(cameraObject, scene);
        var camera = cameraObject.AddComponent<Camera>();
        camera.scene = scene;
        camera.enabled = false;
        camera.orthographic = true;
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.allowHDR = true;
        camera.transform.rotation = Quaternion.Euler(38,0,0);
        camera.transform.position = -camera.transform.forward * 30;
        var folder = Path.Combine(Path.GetDirectoryName(Application.dataPath), GameSkillPaths.Current.battleOutput, "effects");
        Directory.CreateDirectory(folder);
        var captured = new HashSet<string>();
        try {
            foreach (var graph in skills) {
                foreach (var action in graph.RootSet.Actions) {
                    if (action.ClassName == "OriginalSkillVisual" && !SoftKitty.SkillProjectile.IsLaunch(action) && !SoftKitty.SkillWorkbench.IsSourceTime(action)) {
                        var cue = SoftKitty.OriginalSkillVisualAction.EffectFor(action,graph);
                        var cuePrefab = SkillPrefabField.Resolve(cue?.prefabBinding);
                        if (cuePrefab && (effectNames == null || effectNames.Contains(cuePrefab.name))) {
                            var effectKey = EffectKey(graph, action, cue);
                            using var boneMotion = effectKey == cuePrefab.name ? null : new BoneMotion(graph, action, cue, scene);
                            Capture(cuePrefab, graph.previewAsOpponent != cue.onTarget, effectKey: effectKey, boneMotion: boneMotion);
                            if (SoftKitty.SkillPresentationTargets.UsesRule(action))
                                Capture(cuePrefab, graph.previewAsOpponent == cue.onTarget, effectKey: effectKey, boneMotion: boneMotion);
                        }
                    } else if (SoftKitty.SkillProjectile.IsLaunch(action)) {
                        var shot = SoftKitty.SkillProjectile.For(action, graph)?.WithOverrides(action);
                        if (shot == null) throw new InvalidDataException(action.Uid + " 缺少投射物配置。");
                        Capture(SkillPrefabField.Resolve(shot.prefabBinding),graph.previewAsOpponent,shot.speed);
                        Capture(SkillPrefabField.Resolve(shot.trailBinding),graph.previewAsOpponent,shot.speed);
                        Capture(SkillPrefabField.Resolve(shot.impactBinding),false);
                    } else if (action.ClassName == "OverTimeEffect" && action.inputPort.Count > 2 && action.inputPort[2].uid.Count == 1) {
                        var varUid = action.inputPort[2].uid[0].Split('#')[0];
                        var vNode = graph.RootSet.Variables.FirstOrDefault(v => v.Uid == varUid && v.Type == VariableType.Constant);
                        var db = GameManager.OverTimeEffectData;
                        if (vNode != null && db != null) {
                            int statusId = Mathf.FloorToInt(vNode.Constant);
                            var keyEntry = db.IdManager.idToKey.FirstOrDefault(k => k.id == statusId);
                            var eff = keyEntry != null ? db.overTimeEffects.FirstOrDefault(e => e.uid == keyEntry.key) : null;
                            var vfxField = eff?.FindCustomField("vfx");
                            var vfxPrefab = vfxField != null
                                ? (SkillPrefabField.Resolve(new SkillPrefabBinding { path = vfxField.loadPath, guid = vfxField.assetGuid }) ?? vfxField.value as GameObject)
                                : null;
                            if (vfxPrefab) {
                                Capture(vfxPrefab, false);
                                Capture(vfxPrefab, true);
                            }
                        }
                    }
                }
                void Capture(GameObject prefab,bool reversed,float speed=0,string effectKey=null,BoneMotion boneMotion=null) {
                    if (!prefab || (effectNames != null && !effectNames.Contains(prefab.name))) return;
                    var key = (effectKey ?? prefab.name) + (reversed ? "-back" : "-front");
                    if (!captured.Add(key)) return;
                    var sheet = Render(prefab,reversed,scene,camera,speed,boneMotion);
                    File.WriteAllText(Path.Combine(folder,key+".js"),"window.localBattleSheets ??= {};\nwindow.localBattleSheets[\"" + key +
                        "\"] = " + JsonUtility.ToJson(sheet) + ";\n",new System.Text.UTF8Encoding(false));
                    Debug.Log("LOCAL_FX " + key + " frames=" + sheet.count);
                }
            }
        } finally { EditorSceneManager.ClosePreviewScene(scene); }
    }

    // A world-space particle trail attached to an animated bone needs the caster's pose during capture.
    internal static string EffectKey(OriginalSkillGraph graph, SoftKitty.Action node, OriginalSkillGraph.EffectCue cue)
    {
        var cuePrefab = SkillPrefabField.Resolve(cue?.prefabBinding);
        string baseName = cuePrefab ? cuePrefab.name : SkillPrefabField.NameOf(cue?.prefabBinding);
        if (!cuePrefab || !cue.followBone || cue.onTarget || string.IsNullOrEmpty(cue.bone) || !graph) return baseName;
        var systems = cuePrefab.GetComponentsInChildren<ParticleSystem>(true);
        if (!systems.Any(p => p.trails.enabled && p.trails.worldSpace &&
            p.GetComponent<ParticleSystemRenderer>()?.renderMode == ParticleSystemRenderMode.None)) return baseName;
        return baseName + "-" + AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(graph)) + "-" + node.Uid;
    }

    private sealed class BoneMotion : IDisposable
    {
        private readonly AnimationClip clip;
        private readonly GameObject actor;
        private readonly Transform bone;
        private readonly float start;
        private readonly bool rotate;

        public BoneMotion(OriginalSkillGraph graph, SoftKitty.Action action, OriginalSkillGraph.EffectCue cue, Scene scene)
        {
            var motion = graph.RootSet.Actions.Where(a => a.ClassName == "Animation" && a.WaitTime <= action.WaitTime)
                .OrderByDescending(a => a.WaitTime).FirstOrDefault();
            clip = motion == null ? null : SkillAnimationClipField.Resolve(SkillMotion.For(motion, graph));
            var enemyPrefab = SkillPrefabField.Resolve(graph.previewEnemyBinding);
            var rig = GameSkillPaths.Current.actorBakes.FirstOrDefault(r => r.opponent == graph.previewAsOpponent &&
                (!r.opponent || r.model == enemyPrefab));
            if (!clip || rig == null || !rig.model) throw new InvalidDataException("跟随挂点的拖尾缺少角色动作 " + graph.name);
            actor = UnityEngine.Object.Instantiate(rig.model);
            SceneManager.MoveGameObjectToScene(actor, scene);
            foreach (var renderer in actor.GetComponentsInChildren<Renderer>(true)) renderer.enabled = false;
            bone = actor.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == cue.bone);
            if (!bone) { Dispose(); throw new InvalidDataException(graph.name + " 缺少拖尾挂点 " + cue.bone); }
            start = action.WaitTime - motion.WaitTime;
            rotate = cue.followRotation;
        }

        public void Sample(float age, Quaternion facing, Transform effect)
        {
            clip.SampleAnimation(actor, Mathf.Min(clip.length, start + age));
            effect.SetPositionAndRotation(facing * bone.position, rotate ? facing * bone.rotation : facing);
        }

        public void Dispose() => UnityEngine.Object.DestroyImmediate(actor);
    }

    private static Sheet Render(GameObject prefab, bool reversed, Scene scene, Camera camera, float speed, BoneMotion boneMotion)
    {
        for (int extentPass=0; extentPass <= 6; extentPass++)
        {
            var sheet = RenderAtExtent(prefab, reversed, scene, camera, extentPass, speed, boneMotion);
            if (sheet != null) return sheet;
        }
        throw new InvalidDataException("特效图集超出取景范围 " + prefab.name);
    }

    private static Sheet RenderAtExtent(GameObject prefab, bool reversed, Scene scene, Camera camera, int extentPass, float speed, BoneMotion boneMotion)
    {
        var sheet = new Sheet();
        var go = UnityEngine.Object.Instantiate(prefab);
        SceneManager.MoveGameObjectToScene(go,scene);
        go.transform.SetPositionAndRotation(Vector3.zero,Quaternion.Euler(0,reversed?180:0,0));
        var systems = go.GetComponentsInChildren<ParticleSystem>(true);
        var animations = go.GetComponentsInChildren<Animation>(true).Where(a=>a.clip).ToArray();
        var animators = go.GetComponentsInChildren<Animator>(true).Where(a => a.runtimeAnimatorController).ToArray();
        var trails = go.GetComponentsInChildren<TrailRenderer>(true);
        bool moving = speed>0 && (trails.Length>0 || systems.Any(p=>
            p.emission.rateOverDistance.constantMax>0 || (p.trails.enabled && p.trails.worldSpace)));
        if (moving) sheet.bakedFlightSpeed = speed;
        var cameraStart = camera.transform.position;
        bool empty = go.GetComponentsInChildren<Renderer>(true).Length==0;
        var roots = systems.Where(p => !p.transform.parent || !p.transform.parent.GetComponentInParent<ParticleSystem>()).ToArray();
        for (int i=0; i<systems.Length; i++)
        {
            var p = systems[i];
            p.Stop(false,ParticleSystemStopBehavior.StopEmittingAndClear);
            if (p.useAutoRandomSeed) p.randomSeed = (uint)i + 1;
        }
        sheet.cell = extentPass==0 ? 320 : 480;
        int n = sheet.cell;
        // Recover emitted light and background transmission before the runtime target clamps their sum.
        var saved = RenderTexture.active;
        camera.orthographicSize=2.4f*Mathf.Pow(1.65f,extentPass);
        sheet.metres=camera.orthographicSize*2;
        sheet.innerFraction = Mathf.Min(.75f, 12f / sheet.metres);
        int resolution = Mathf.Min(2048, Mathf.CeilToInt(n * 1.5f / sheet.innerFraction));
        var rt = RenderTexture.GetTemporary(resolution,resolution,24,RenderTextureFormat.ARGBHalf,RenderTextureReadWrite.Linear);
        rt.filterMode = FilterMode.Bilinear;
        var cell = RenderTexture.GetTemporary(n,n,0,RenderTextureFormat.ARGBHalf,RenderTextureReadWrite.Linear);
        var sampling = new Material(Shader.Find("Hidden/WhiteFog/H5 Battle Atlas Sampling"));
        sampling.SetFloat("_InnerFraction", sheet.innerFraction);
        var buffer = new Texture2D(n,n,TextureFormat.RGBAHalf,false,true);
        camera.targetTexture=rt;
        var facing = go.transform.rotation;
        if (boneMotion != null) {
            boneMotion.Sample(0, facing, go.transform);
            camera.transform.position = cameraStart + go.transform.position;
        }
        using var depth = new ParticleDepth(go, camera);
        sheet.depthCoverage = depth.Available;
        var frames = new List<Color32[]>();
        var lightFrames = new List<Color32[]>();
        bool touchesEdge=false;
        try {
            // Capture a black and a white plate so both additive light and dark alpha-blended ink survive.
            const float simulationStep = 1f / 60f;
            int simulatedSteps = 0;
            int framesToBake = sheet.rate * 6;
            if (systems.Length == 0 && animations.Length == 0 && animators.Length == 0 && !moving)
                framesToBake = 1;
            else if (go.TryGetComponent<OriginalEffectLifetime>(out var lifetime) && lifetime.seconds > 0f)
                framesToBake = Mathf.Max(1, Mathf.CeilToInt(lifetime.seconds * sheet.rate));

            var trailHistory = trails.ToDictionary(t => t, _ => new Queue<(float time, Vector3 pos)>());
            foreach (var trail in trails) trail.Clear();
            for (int i=0;i<framesToBake;i++) {
                float age=(i+.5f)/sheet.rate;
                // A live system receives its first particle update on the frame it spawns.
                int targetSteps = 1 + Mathf.RoundToInt(age / simulationStep);
                while (simulatedSteps < targetSteps)
                {
                    if (boneMotion != null) {
                        boneMotion.Sample(simulationStep * simulatedSteps, facing, go.transform);
                        camera.transform.position = cameraStart + go.transform.position;
                    } else if(moving){
                        go.transform.position=go.transform.forward*(speed*simulationStep*simulatedSteps);
                        camera.transform.position=cameraStart+go.transform.position;
                    }
                    foreach(var animation in animations)
                        animation.clip.SampleAnimation(animation.gameObject, Mathf.Min(animation.clip.length,simulationStep*simulatedSteps));
                    foreach (var animator in animators)
                        if (animator.gameObject.activeInHierarchy) animator.Update(simulationStep);

                    // The preview scene has no advancing clock for TrailRenderer point expiration.
                    float simTime = simulationStep * (simulatedSteps + 1);
                    foreach (var trail in trails)
                    {
                        var history = trailHistory[trail];
                        while (history.Count > 0 && simTime - history.Peek().time > trail.time)
                            history.Dequeue();
                        if (trail.enabled && trail.emitting && trail.gameObject.activeInHierarchy)
                        {
                            var pos = trail.transform.position;
                            if (history.Count == 0 || (pos - history.Last().pos).sqrMagnitude >= 0.000025f)
                                history.Enqueue((simTime, pos));
                        }
                        trail.Clear();
                        if (trail.enabled && trail.gameObject.activeInHierarchy && history.Count >= 2)
                            trail.AddPositions(history.Select(h => h.pos).ToArray());
                    }
                    foreach (var p in roots) p.Simulate(simulationStep, true, simulatedSteps == 0, false);
                    simulatedSteps++;
                }
                Color[] Plate(Color background) {
                    camera.backgroundColor=background;camera.Render();Graphics.Blit(rt,cell,sampling);RenderTexture.active=cell;
                    buffer.ReadPixels(new Rect(0,0,n,n),0,0,false);return buffer.GetPixels();
                }
                var emission=Plate(Color.black); var white=Plate(Color.white);
                Color[] depths = null;
                if (depth.Available)
                {
                    depth.Use(true);
                    depths = Plate(Color.clear);
                    depth.Use(false);
                }
                var black=new Color32[emission.Length];
                var light=new Color32[black.Length];
                bool visible=false;
                for (int j=0;j<black.Length;j++) {
                    var a=emission[j];var b=white[j];
                    float transmission = Mathf.Clamp01(Mathf.Max(b.r-a.r,Mathf.Max(b.g-a.g,b.b-a.b)));
                    int alpha=Mathf.RoundToInt(255*(1f-transmission));
                    float peak=Mathf.Max(a.r,Mathf.Max(a.g,a.b));
                    if(peak>.0001f){float Pack(float c)=>Mathf.Sqrt(Mathf.Max(0,c)/(1f+Mathf.Max(0,c)));
                        light[j]=new Color(Pack(a.r),Pack(a.g),Pack(a.b),1f);}
                    black[j]=depth.Available
                        ? (Color32)new Color(alpha/255f,depths[j].r,depths[j].g,1)
                        : new Color32(0,0,0,(byte)alpha);
                    visible |= peak>.002f || alpha>2;
                    if((peak>.01f || alpha>8) && (j<n || j>=black.Length-n || j%n==0 || j%n==n-1)) touchesEdge=true;
                }
                frames.Add(black);lightFrames.Add(light);
                if(visible || empty)sheet.count=i+1;
                if(touchesEdge && extentPass<6)break;
                if(i>=sheet.rate && i-sheet.count>sheet.rate/2 && systems.All(p=>p.particleCount==0))break;
            }
            if(sheet.count==0)throw new InvalidDataException("特效未生成可见帧 "+prefab.name);
            if(touchesEdge && extentPass<6) {
                return null;
            }
            int rows=(sheet.count+sheet.cols-1)/sheet.cols;
            var atlas=new Texture2D(n*sheet.cols,n*rows,TextureFormat.RGBA32,false,true);
            try {
                atlas.SetPixels32(new Color32[atlas.width*atlas.height]);
                for(int i=0;i<sheet.count;i++) atlas.SetPixels32((i%sheet.cols)*n,(rows-1-i/sheet.cols)*n,n,n,frames[i]);
                atlas.Apply();sheet.image="data:image/png;base64,"+Convert.ToBase64String(atlas.EncodeToPNG());
                for(int i=0;i<sheet.count;i++) atlas.SetPixels32((i%sheet.cols)*n,(rows-1-i/sheet.cols)*n,n,n,lightFrames[i]);
                atlas.Apply();sheet.light="data:image/png;base64,"+Convert.ToBase64String(atlas.EncodeToPNG());
            } finally {UnityEngine.Object.DestroyImmediate(atlas);}
            return sheet;
        } finally {camera.transform.position=cameraStart;depth.Use(false);camera.targetTexture=null;RenderTexture.active=saved;RenderTexture.ReleaseTemporary(rt);
            RenderTexture.ReleaseTemporary(cell);UnityEngine.Object.DestroyImmediate(sampling);
            UnityEngine.Object.DestroyImmediate(buffer);UnityEngine.Object.DestroyImmediate(go);}
    }
}
