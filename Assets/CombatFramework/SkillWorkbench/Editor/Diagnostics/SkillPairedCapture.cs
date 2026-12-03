using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using SoftKitty;
using UnityEditor;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

// Editor-only controlled comparison. Only temporary graph copies and presentation templates are changed.
internal sealed class SkillPairedCapture
{
    [Serializable] class Manifest { public string sourceRoot; public Entry[] entries; }
    [Serializable] class Entry { public string bundle, asset, output, graphOutput, modelBundle, modelAsset; public string[] dependencies; }
    [Serializable] class Point { public string name; public Vector3 world, pixel; }
    [Serializable] class Frame
    {
        public int frame;
        public float clipTime, elapsed, fps, fov, orthoSize;
        public Vector3 cameraPosition;
        public Quaternion cameraRotation;
        public Matrix4x4 projection;
        public List<Point> points = new List<Point>();
    }

    static string Arg(string prefix) => Environment.GetCommandLineArgs()
        .FirstOrDefault(a => a.StartsWith(prefix,StringComparison.Ordinal))?.Substring(prefix.Length);
    internal static bool Requested => Arg("-pairedSide=") != null;
    readonly Manifest effects, clips;
    readonly Dictionary<string, AssetBundle> bundles = new Dictionary<string, AssetBundle>();
    readonly Dictionary<string,string> names = new Dictionary<string,string>();
    readonly Dictionary<string,GameObject> templates = new Dictionary<string,GameObject>();
    readonly FieldInfo playable = typeof(SkillClipPlayer).GetField("motion",BindingFlags.Instance | BindingFlags.NonPublic);
    readonly GameObject pool;
    readonly bool source;
    internal bool Direct { get; private set; }
    readonly string directory;
    Camera camera;
    EntityComponent caster, victim;
    AnimationClip activeClip;
    string trialDirectory;
    float started;
    int lastFrame = -1;
    Transform muzzle, targetBone;
    Transform hand;
    Transform referenceHand;
    Animator referenceRig;
    PlayableGraph referenceGraph;
    AnimationClipPlayable referenceClip;
    readonly string handName = Arg("-pairedHand=");

    internal SkillPairedCapture(Camera view, EntityComponent actor, EntityComponent target)
    {
        var side = Arg("-pairedSide=");
        if (side != "source" && side != "project" && side!="direct") throw new InvalidDataException("Invalid comparison side");
        source = side == "source";
        Direct = side == "direct";
        directory = Path.Combine(Arg("-pairedOutput="), side);
        clips = Load("-clipManifest=");
        effects = Load("-effectManifest=");
        camera=view; caster=actor; victim=target;
        pool=new GameObject("Inactive comparison templates");
        pool.SetActive(false);
        Time.captureFramerate=30;
        RenderPipelineManager.endCameraRendering += Rendered;
    }

    static Manifest Load(string key) => JsonUtility.FromJson<Manifest>(File.ReadAllText(Arg(key)));
    public static void ExportAvatar()
    {
        var manifest=Load("-clipManifest=");
        var modelBundle=Arg("-avatarModelBundle=");
        if (!manifest.entries.Any(e=>e.modelBundle==modelBundle)) throw new InvalidDataException("Model is not in the motion manifest");
        var path=Arg("-pairedAvatarAsset=");
        if (string.IsNullOrEmpty(path) || !path.StartsWith("Assets/",StringComparison.Ordinal) ||
            path.Contains("..") || !path.EndsWith(".asset",StringComparison.Ordinal) || File.Exists(path))
            throw new IOException("Expected a new project asset: "+path);
        var bundle=AssetBundle.LoadFromFile(Path.Combine(manifest.sourceRoot,modelBundle));
        if (!bundle) throw new FileNotFoundException(modelBundle);
        try
        {
            var original=bundle.LoadAllAssets<GameObject>().SelectMany(o=>o.GetComponentsInChildren<Animator>(true))
                .Select(a=>a.avatar).Where(a=>a).Distinct().Single();
            var copy=Object.Instantiate(original);
            copy.name=original.name;
            copy.hideFlags=HideFlags.None;
            AssetDatabase.CreateAsset(copy,path);
            AssetDatabase.SaveAssets();
            Debug.Log($"[PAIR] Avatar {path} source={original.name} valid={copy.isValid} human={copy.isHuman}");
        }
        finally {bundle.Unload(true);}
    }
    AssetBundle Bundle(string root,string path)
    {
        var file=Path.Combine(root,path);
        if (!bundles.TryGetValue(file,out var bundle))
        {
            bundle=AssetBundle.LoadFromFile(file);
            if (!bundle) throw new FileNotFoundException(file);
            bundles.Add(file,bundle);
        }
        return bundle;
    }

    GameObject Template(GameObject asset)
    {
        if (!asset) return null;
        var path=AssetDatabase.GetAssetPath(asset);
        if (templates.TryGetValue(path,out var existing)) return existing;
        var entry=effects.entries.Single(e=>e.output==path);
        GameObject input=asset;
        if (source)
        {
            foreach (string dep in entry.dependencies) Bundle(effects.sourceRoot,dep);
            input=Bundle(effects.sourceRoot,entry.bundle).LoadAsset<GameObject>(entry.asset);
            if (!input) throw new FileNotFoundException(entry.asset);
        }
        var template=Object.Instantiate(input,pool.transform,false);
        template.name=Path.GetFileNameWithoutExtension(entry.output);
        if (template.GetComponentsInChildren<Renderer>(true).SelectMany(r=>r.sharedMaterials)
            .Any(m=>!m || !m.shader || !m.shader.isSupported)) throw new InvalidDataException("Unsupported material: "+path);
        var systems=template.GetComponentsInChildren<ParticleSystem>(true);
        for (int i=0;i<systems.Length;i++)
        {
            systems[i].useAutoRandomSeed=false;
            systems[i].randomSeed=(uint)(100+i);
        }
        templates.Add(path,template);
        names[template.name+"(Clone)"]=template.name;
        return template;
    }

    internal OriginalSkillGraph Prepare(OriginalSkillGraph asset)
    {
        var entry=clips.entries.Single(e=>e.graphOutput==AssetDatabase.GetAssetPath(asset));
        var graph=Direct ? asset : Object.Instantiate(asset);
        if (!Direct) graph.name=asset.name;
        var originalClip=Bundle(clips.sourceRoot,entry.bundle).LoadAsset<AnimationClip>(entry.asset);
        var models=Bundle(clips.sourceRoot,entry.modelBundle);
        var model=string.IsNullOrEmpty(entry.modelAsset) ? models.LoadAllAssets<GameObject>().Single()
            : models.LoadAsset<GameObject>(entry.modelAsset);
        if (referenceGraph.IsValid()) referenceGraph.Destroy();
        if (referenceRig) Object.Destroy(referenceRig.gameObject);
        var rigObject=Object.Instantiate(model);
        referenceRig=rigObject.GetComponentInChildren<Animator>();
        foreach(var renderer in rigObject.GetComponentsInChildren<Renderer>(true)) renderer.enabled=false;
        referenceRig.cullingMode=AnimatorCullingMode.AlwaysAnimate;
        referenceRig.applyRootMotion=false;
        referenceGraph=PlayableGraph.Create("Original rig motion reference");
        referenceGraph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
        referenceClip=AnimationClipPlayable.Create(referenceGraph,originalClip);
        AnimationPlayableOutput.Create(referenceGraph,"Original",referenceRig).SetSourcePlayable(referenceClip);
        referenceGraph.Play();
        var localAvatar=Arg("-pairedAvatarAsset=");
        if (source || !string.IsNullOrEmpty(localAvatar))
        {
            var avatar=string.IsNullOrEmpty(localAvatar) ? referenceRig.avatar : AssetDatabase.LoadAssetAtPath<Avatar>(localAvatar);
            if (!avatar || !avatar.isValid) throw new InvalidDataException("Invalid avatar: "+localAvatar);
            caster.SkillAnimator.avatar=avatar;
            caster.SkillAnimator.Rebind();
        }
        referenceHand=referenceRig.GetComponentsInChildren<Transform>(true).Single(t=>t.name==handName);
        hand=caster.SkillAnimator.GetComponentsInChildren<Transform>(true).First(t=>t.name==handName);
        activeClip=(source || Direct) ? originalClip
            : AssetDatabase.LoadAssetAtPath<AnimationClip>(entry.output);
        if (!activeClip) throw new FileNotFoundException(entry.asset);
        if (!Direct) graph.transientCastMotion=activeClip;
        foreach (var action in graph.RootSet.Actions)
        {
            var cuePrefab = SkillPrefabField.Resolve(action.visualEffect?.prefabBinding);
            var projPrefab = SkillPrefabField.Resolve(action.projectileSnap?.settings?.prefabBinding);
            if (Direct)
            {
                foreach (var fx in new[]{cuePrefab,projPrefab})
                    if (fx) names[fx.name+"(Clone)"]=fx.name;
                continue;
            }
            if (SkillMotion.UsesBinding(action))
            {
                action.motion ??= SkillMotion.For(action, graph);
                action.motion.transientClip=activeClip;
            }
            if (cuePrefab) Template(cuePrefab);
            if (action.projectileSnap)
            {
                Template(projPrefab);
                Template(SkillPrefabField.Resolve(action.projectileSnap.settings?.trailBinding));
                Template(SkillPrefabField.Resolve(action.projectileSnap.settings?.impactBinding));
            }
        }
        var shot=graph.RootSet.Actions.Select(a=>a.projectileSnap).FirstOrDefault(s=>s);
        Transform Find(EntityComponent entity,string name) => entity.GetComponentsInChildren<Transform>(true).FirstOrDefault(t=>t.name==name);
        muzzle=shot ? Find(caster,shot.settings.launchBone) : null;
        var hit=graph.RootSet.Actions.Select(a=>a.visualEffect).FirstOrDefault(c=>c!=null && c.onTarget && SkillPrefabField.Resolve(c.prefabBinding));
        targetBone=hit!=null ? Find(victim,hit.bone) : null;
        trialDirectory=Path.Combine(directory,graph.sourceId.ToString());
        Directory.CreateDirectory(trialDirectory);
        if (!Direct) graph.InvalidateCompiledGraph();
        started=Time.time;
        return graph;
    }

    void Rendered(ScriptableRenderContext context, Camera view)
    {
        if (view!=camera || !activeClip || lastFrame==Time.frameCount || Time.time-started>3f) return;
        try
        {
            var player=caster.SkillAnimator.GetComponent<SkillClipPlayer>();
            if (!player || !player.enabled) return;
            var motion=(AnimationClipPlayable)playable.GetValue(player);
            if (!motion.IsValid()) return;
            var playing=motion.GetAnimationClip();
            if (Direct)
            {
                if (!playing || !playing.isHumanMotion || playing==activeClip || playing.name!=activeClip.name) return;
            }
            else if (playing!=activeClip) return;
            lastFrame=Time.frameCount;
            float time=(float)motion.GetTime();
            var record=new Frame { frame=Mathf.RoundToInt(time*30),clipTime=time,elapsed=Time.time-started,
                fps=activeClip.frameRate,cameraPosition=camera.transform.position,cameraRotation=camera.transform.rotation,
                projection=camera.projectionMatrix, fov=camera.fieldOfView,orthoSize=camera.orthographicSize };
            void Add(string name,Transform t)
            {
                if (t) record.points.Add(new Point {name=name,world=t.position,pixel=camera.WorldToScreenPoint(t.position)});
            }
            Add("caster",caster.transform); Add("victim",victim.transform); Add("muzzle",muzzle); Add("targetBone",targetBone);
            Add("hand",hand);
            referenceClip.SetTime(time);
            referenceGraph.Evaluate(0);
            var referencePos=caster.SkillAnimator.transform.TransformPoint(referenceRig.transform.InverseTransformPoint(referenceHand.position));
            record.points.Add(new Point {name="originalRigHand",world=referencePos,pixel=camera.WorldToScreenPoint(referencePos)});
            foreach (var t in Object.FindObjectsOfType<Transform>())
                if (names.TryGetValue(t.name,out var fx))
                {
                    Add(fx,t);
                    var skin=t.GetComponentInChildren<SkinnedMeshRenderer>();
                    if (skin && skin.bones.Length>0) Add(fx+"/bone/"+skin.bones[skin.bones.Length-1].name,skin.bones[skin.bones.Length-1]);
                }
            string path=Path.Combine(trialDirectory,record.frame.ToString("D3"));
            var previous=RenderTexture.active;
            var rt=camera.targetTexture;
            var image=new Texture2D(rt.width,rt.height,TextureFormat.RGB24,false);
            try
            {
                RenderTexture.active=rt;
                image.ReadPixels(new Rect(0,0,rt.width,rt.height),0,0);
                File.WriteAllBytes(path+".png",image.EncodeToPNG());
                File.WriteAllText(path+".json",JsonUtility.ToJson(record));
            }
            finally { RenderTexture.active=previous; Object.Destroy(image); }
        }
        catch (Exception e) { Debug.LogException(e); EditorApplication.Exit(1); }
    }
}
