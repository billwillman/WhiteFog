using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace SoftKitty
{
    public static class SkillSourceEffectImporter
    {
        [Serializable] private sealed class Manifest { public string sourceRoot; public Entry[] entries; public ShaderMap[] shaders; }
        [Serializable] private sealed class ShaderMap { public string original, asset; }
        [Serializable] private sealed class Entry { public string bundle, asset, output, textureFolder, singleStateClip; public string[] dependencies; }

        public static void BatchInspect()
        {
            var argument = Environment.GetCommandLineArgs().FirstOrDefault(a => a.StartsWith("-effectManifest=", StringComparison.Ordinal));
            if (argument == null) throw new InvalidDataException("缺少 -effectManifest 参数");
            var manifest = JsonUtility.FromJson<Manifest>(File.ReadAllText(argument.Substring("-effectManifest=".Length)));
            foreach (var entry in manifest.entries)
            {
                var dependencies = (entry.dependencies ?? Array.Empty<string>())
                    .Select(name => AssetBundle.LoadFromFile(Path.Combine(manifest.sourceRoot, name))).ToArray();
                var bundle = AssetBundle.LoadFromFile(Path.Combine(manifest.sourceRoot, entry.bundle));
                try
                {
                    var path = bundle.GetAllAssetNames().Single(a => string.Equals(a, entry.asset, StringComparison.OrdinalIgnoreCase));
                    var prefab = bundle.LoadAsset<GameObject>(path);
                    int particles = prefab.GetComponentsInChildren<ParticleSystem>(true).Length;
                    int materials = 0, supported = 0, textures = 0;
                    foreach (var renderer in prefab.GetComponentsInChildren<Renderer>(true))
                        foreach (var material in renderer.sharedMaterials)
                        {
                            if (!material) continue;
                            materials++;
                            if (material.shader && material.shader.isSupported) supported++;
                            if (material.mainTexture) textures++;
                            Debug.Log("原包特效材质：" + material.name + " · 贴图 " + (material.mainTexture ? material.mainTexture.name : "无"));
                        }
                    Debug.Log("原包特效运行态：" + entry.asset + " · 粒子 " + particles + " · 材质 " + materials + " · 支持的 Shader " + supported + " · 主贴图 " + textures);
                }
                finally
                {
                    if (bundle) bundle.Unload(true);
                    foreach (var dependency in dependencies) if (dependency) dependency.Unload(true);
                }
            }
        }

        public static void BatchImport()
        {
            var argument = Environment.GetCommandLineArgs().FirstOrDefault(a => a.StartsWith("-effectManifest=", StringComparison.Ordinal));
            if (argument == null) throw new InvalidDataException("缺少 -effectManifest 参数");
            var manifest = JsonUtility.FromJson<Manifest>(File.ReadAllText(argument.Substring("-effectManifest=".Length)));
            if (manifest?.entries == null || !Directory.Exists(manifest.sourceRoot)) throw new InvalidDataException("原包特效清单无效");
            foreach (var entry in manifest.entries)
            {
                string output = entry.output.Replace('\\', '/');
                if (!output.StartsWith("Assets/", StringComparison.Ordinal) || output.Contains("../"))
                    throw new InvalidDataException("输出路径无效：" + output);
                if (AssetDatabase.LoadMainAssetAtPath(output))
                {
                    Debug.Log("原作特效已存在，未覆盖：" + output);
                    continue;
                }
                var dependencies = (entry.dependencies ?? Array.Empty<string>())
                    .Select(name => AssetBundle.LoadFromFile(Path.Combine(manifest.sourceRoot, name))).ToArray();
                var bundle = AssetBundle.LoadFromFile(Path.Combine(manifest.sourceRoot, entry.bundle));
                try
                {
                    if (!bundle) throw new InvalidDataException("无法加载特效包：" + entry.bundle);
                    var path = bundle.GetAllAssetNames().SingleOrDefault(a => string.Equals(a, entry.asset, StringComparison.OrdinalIgnoreCase));
                    var source = path == null ? null : bundle.LoadAsset<GameObject>(path);
                    if (!source) throw new InvalidDataException("找不到原作特效：" + entry.asset);
                    var actor = UnityEngine.Object.Instantiate(source);
                    try
                    {
                        int unsupportedScripts = 0;
                        foreach (var node in actor.GetComponentsInChildren<Transform>(true))
                            unsupportedScripts += GameObjectUtility.RemoveMonoBehavioursWithMissingScript(node.gameObject);
                        int particleCount = actor.GetComponentsInChildren<ParticleSystem>(true).Length;
                        if (particleCount == 0 && actor.GetComponentsInChildren<Renderer>(true).Length == 0)
                            throw new InvalidDataException("原作特效缺少可见组件：" + entry.asset);
                        string root = Path.GetDirectoryName(Application.dataPath) ?? throw new InvalidDataException("工程路径不存在");
                        Directory.CreateDirectory(Path.Combine(root, Path.GetDirectoryName(output) ?? throw new InvalidDataException(output)));
                        SaveMaterials(actor, output, entry.textureFolder, root);
                        if (manifest.shaders != null) RestoreRenderers(source, actor, entry, manifest);
                        var saved = PrefabUtility.SaveAsPrefabAsset(actor, output);
                        if (!saved) throw new IOException("无法保存特效 Prefab：" + output);
                        int rendererCount = saved.GetComponentsInChildren<Renderer>(true).Length;
                        Debug.Log("原作特效已导入：" + output + " · 粒子 " + particleCount + " · Renderer " + rendererCount + " · 缺失原包脚本 " + unsupportedScripts);
                    }
                    finally { UnityEngine.Object.DestroyImmediate(actor); }
                }
                finally
                {
                    if (bundle) bundle.Unload(true);
                    foreach (var dependency in dependencies) if (dependency) dependency.Unload(true);
                }
            }
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
        }

        private static void SaveMaterials(GameObject actor, string output, string textureFolder, string projectRoot)
        {
            var shader = Shader.Find("Universal Render Pipeline/Particles/Unlit") ?? Shader.Find("Particles/Standard Unlit");
            if (!shader || !shader.isSupported) throw new InvalidDataException("工程缺少可用的粒子 Shader");
            string folder = Path.ChangeExtension(output, null).Replace('\\', '/');
            Directory.CreateDirectory(Path.Combine(projectRoot, folder));
            var materials = new System.Collections.Generic.Dictionary<Material, Material>();
            var textures = new System.Collections.Generic.Dictionary<Texture, Texture>();
            int serial = 0;
            foreach (var renderer in actor.GetComponentsInChildren<Renderer>(true))
            {
                var slots = renderer.sharedMaterials;
                for (int i = 0; i < slots.Length; i++)
                {
                    var original = slots[i];
                    if (!original) continue;
                    if (!materials.TryGetValue(original, out var saved))
                    {
                        saved = new Material(shader) { name = original.name + "_Tuanjie" };
                        ConfigureTransparency(saved);
                        var main = original.mainTexture;
                        if (main)
                        {
                            if (!textures.TryGetValue(main, out var copy))
                            {
                                if (string.IsNullOrEmpty(textureFolder)) throw new InvalidDataException("未配置特效贴图目录：" + main.name);
                                copy = AssetDatabase.LoadAssetAtPath<Texture>(textureFolder.TrimEnd('/') + "/" + main.name + ".png");
                                if (!copy) throw new FileNotFoundException("特效贴图未导入：" + main.name);
                                textures.Add(main, copy);
                            }
                            saved.mainTexture = copy;
                            if (saved.HasProperty("_BaseMap")) saved.SetTexture("_BaseMap", copy);
                        }
                        if (original.HasProperty("_TintColor") && saved.HasProperty("_BaseColor"))
                            saved.SetColor("_BaseColor", original.GetColor("_TintColor"));
                        AssetDatabase.CreateAsset(saved, folder + "/material_" + serial++ + ".mat");
                        materials.Add(original, saved);
                    }
                    slots[i] = saved;
                }
                renderer.sharedMaterials = slots;
            }
            Debug.Log("原包特效兼容材质：" + output + " · 材质 " + materials.Count + " · 贴图 " + textures.Count);
        }

        private static void ConfigureTransparency(Material material)
        {
            if (material.shader.name != "Universal Render Pipeline/Particles/Unlit") return;
            material.SetFloat("_Surface", 1);
            BaseShaderGUI.SetupMaterialBlendMode(material);
        }

        public static void BatchRestoreSourceRendering()
        {
            var arg = Environment.GetCommandLineArgs().Single(a => a.StartsWith("-effectManifest=", StringComparison.Ordinal));
            var manifest = JsonUtility.FromJson<Manifest>(File.ReadAllText(arg.Substring("-effectManifest=".Length)));
            var deps = manifest.entries.SelectMany(e => e.dependencies).Distinct()
                .Select(path => AssetBundle.LoadFromFile(Path.Combine(manifest.sourceRoot, path))).ToArray();
            try
            {
                foreach (var group in manifest.entries.GroupBy(e => e.bundle))
                {
                    var bundle = AssetBundle.LoadFromFile(Path.Combine(manifest.sourceRoot, group.Key));
                    try
                    {
                        foreach (var entry in group)
                        {
                            var contents = PrefabUtility.LoadPrefabContents(entry.output);
                            try
                            {
                                RestoreRenderers(bundle.LoadAsset<GameObject>(entry.asset), contents, entry, manifest);
                                PrefabUtility.SaveAsPrefabAsset(contents, entry.output);
                            }
                            finally { PrefabUtility.UnloadPrefabContents(contents); }
                        }
                    }
                    finally { if (bundle) bundle.Unload(true); }
                }
            }
            finally { foreach (var dep in deps) if (dep) dep.Unload(true); }
            AssetDatabase.SaveAssets();
        }

        // Compare the source and the converted prefab under the same camera and particle seeds.
        public static void BatchCompareRendering()
        {
            var arg = Environment.GetCommandLineArgs().Single(a => a.StartsWith("-effectManifest=", StringComparison.Ordinal));
            var manifest = JsonUtility.FromJson<Manifest>(File.ReadAllText(arg.Substring("-effectManifest=".Length)));
            var folder = Path.Combine("Temp", "source-effect-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"));
            Directory.CreateDirectory(folder);
            UnityEditor.SceneManagement.EditorSceneManager.NewScene(UnityEditor.SceneManagement.NewSceneSetup.EmptyScene);
            var camera = new GameObject("Effect comparison").AddComponent<Camera>();
            camera.transform.position = new Vector3(0, 6, -9);
            camera.transform.LookAt(Vector3.up * .8f);
            camera.orthographic = true;
            camera.orthographicSize = 3.5f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(.2f,.24f,.28f);
            var buffer = new RenderTexture(320,320,24);
            camera.targetTexture = buffer;
            var deps = manifest.entries.SelectMany(e => e.dependencies).Distinct()
                .Select(path => AssetBundle.LoadFromFile(Path.Combine(manifest.sourceRoot,path))).ToArray();
            try
            {
                foreach (var group in manifest.entries.GroupBy(e => e.bundle))
                {
                    var bundle = AssetBundle.LoadFromFile(Path.Combine(manifest.sourceRoot,group.Key));
                    try
                    {
                        foreach (var e in group)
                        {
                            var source = bundle.LoadAsset<GameObject>(e.asset);
                            var local = string.IsNullOrEmpty(e.output) ? null : AssetDatabase.LoadAssetAtPath<GameObject>(e.output);
                            if (!string.IsNullOrEmpty(e.output) && !local) throw new FileNotFoundException(e.output);
                            var prefix = Path.Combine(folder,Path.GetFileNameWithoutExtension(e.asset));
                            bool supported = source.GetComponentsInChildren<Renderer>(true)
                                .SelectMany(r => r.sharedMaterials).Where(m => m)
                                .All(m => m.shader && m.shader.isSupported);
                            Debug.Log("特效画面对照 " + prefix + " 原包材质支持=" + supported);
                            Capture(source,prefix+"-source");
                            if (local) Capture(local,prefix+"-local");
                        }
                    }
                    finally { if (bundle) bundle.Unload(true); }
                }
            }
            finally
            {
                foreach (var dep in deps) if (dep) dep.Unload(true);
                camera.targetTexture = null;
                UnityEngine.Object.DestroyImmediate(buffer);
                UnityEngine.Object.DestroyImmediate(camera.gameObject);
            }

            void Capture(GameObject prefab,string prefix)
            {
                var actor = UnityEngine.Object.Instantiate(prefab);
                var previous = RenderTexture.active;
                var image = new Texture2D(320,320,TextureFormat.RGB24,false);
                try
                {
                    var particles = actor.GetComponentsInChildren<ParticleSystem>(true);
                    for (int i=0;i<particles.Length;i++)
                    {
                        particles[i].Stop(false,ParticleSystemStopBehavior.StopEmittingAndClear);
                        particles[i].useAutoRandomSeed=false;
                        particles[i].randomSeed=(uint)(42+i);
                    }
                    foreach (int ms in new[]{180,400})
                    {
                        foreach (var p in particles) p.Simulate(ms/1000f,false,true,true);
                        camera.Render();
                        RenderTexture.active=buffer;
                        image.ReadPixels(new Rect(0,0,320,320),0,0);
                        File.WriteAllBytes(prefix+"-"+ms+".png",image.EncodeToPNG());
                    }
                }
                finally
                {
                    RenderTexture.active=previous;
                    UnityEngine.Object.DestroyImmediate(image);
                    UnityEngine.Object.DestroyImmediate(actor);
                }
            }
        }

        private static void RestoreRenderers(GameObject source, GameObject dest, Entry entry, Manifest manifest)
        {
            var folder = Path.ChangeExtension(entry.output, null).Replace('\\','/');
            var meshes = new System.Collections.Generic.Dictionary<Mesh,Mesh>();
            var seen = new System.Collections.Generic.HashSet<Material>();
            Mesh LocalMesh(Mesh original)
            {
                if (!original) return null;
                if (meshes.TryGetValue(original, out var known)) return known;
                var path = folder + "/mesh_" + meshes.Count + ".asset";
                var local = AssetDatabase.LoadAssetAtPath<Mesh>(path);
                if (!local) { local = UnityEngine.Object.Instantiate(original); local.name = original.name; AssetDatabase.CreateAsset(local,path); }
                meshes.Add(original,local);
                return local;
            }
            void Transfer(Transform a, Transform b)
            {
                if (a.childCount != b.childCount || a.name != b.name && a.parent && b.parent)
                    throw new InvalidDataException("特效层级不匹配：" + entry.asset + "/" + a.name);
                var src = a.GetComponent<Renderer>();
                var dst = b.GetComponent<Renderer>();
                if (src && dst)
                {
                    var from = src.sharedMaterials;
                    var to = dst.sharedMaterials;
                    if (from.Length != to.Length) throw new InvalidDataException("材质槽位不一致：" + a.name);
                    for (int slot = 0; slot < from.Length; slot++)
                    {
                        var original = from[slot];
                        var local = to[slot];
                        if (!original || !local || !seen.Add(local)) continue;
                        var map = manifest.shaders.FirstOrDefault(m => original.shader && m.original == original.shader.name);
                        if (map == null) { Debug.LogWarning("未映射源材质：" + original.name + " / " + original.shader?.name); continue; }
                        var shader = AssetDatabase.LoadAssetAtPath<Shader>(map.asset);
                        if (!shader || !shader.isSupported) throw new InvalidDataException(map.asset);
                        var converted = new Material(shader);
                        try
                        {
                            converted.CopyPropertiesFromMaterial(original);
                            var saved = new SerializedObject(original);
                            foreach (var keywordField in new[]{"m_ValidKeywords","m_InvalidKeywords"})
                            {
                                var keys = saved.FindProperty(keywordField);
                                if (keys == null) continue;
                                for (int i=0;i<keys.arraySize;i++) converted.EnableKeyword(keys.GetArrayElementAtIndex(i).stringValue);
                            }
                            if (original.HasProperty("_FxCullMode") && converted.HasProperty("_Cull"))
                                converted.SetFloat("_Cull",original.GetFloat("_FxCullMode"));
                            var textures = saved.FindProperty("m_SavedProperties.m_TexEnvs");
                            for (int i=0;i<textures.arraySize;i++)
                            {
                                var pair = textures.GetArrayElementAtIndex(i);
                                var key = pair.FindPropertyRelative("first").stringValue;
                                var originalTex = pair.FindPropertyRelative("second.m_Texture").objectReferenceValue as Texture2D;
                                if (!originalTex) continue;
                                var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(entry.textureFolder + "/" + originalTex.name + ".png");
                                if (!tex) throw new FileNotFoundException(original.name + "/" + originalTex.name);
                                converted.SetTexture(key,tex);
                                if (key == "_MainTex" && converted.HasProperty("_BaseMap")) converted.SetTexture("_BaseMap",tex);
                            }
                            converted.renderQueue = original.renderQueue;
                            local.shader = shader;
                            local.CopyPropertiesFromMaterial(converted);
                            EditorUtility.SetDirty(local);
                        }
                        finally { UnityEngine.Object.DestroyImmediate(converted); }
                    }
                    if (src is ParticleSystemRenderer pr && dst is ParticleSystemRenderer dr && pr.renderMode == ParticleSystemRenderMode.Mesh)
                    {
                        var slots = new Mesh[pr.meshCount];
                        pr.GetMeshes(slots);
                        dr.SetMeshes(slots.Select(LocalMesh).ToArray());
                    }
                    if (a.TryGetComponent<MeshFilter>(out var mf) && b.TryGetComponent<MeshFilter>(out var df))
                        df.sharedMesh = LocalMesh(mf.sharedMesh);
                    if (src is SkinnedMeshRenderer skin && dst is SkinnedMeshRenderer localSkin)
                        localSkin.sharedMesh = LocalMesh(skin.sharedMesh);
                }
                if (!string.IsNullOrEmpty(entry.singleStateClip) && a.TryGetComponent<Animator>(out var animator) && animator.runtimeAnimatorController &&
                    b.TryGetComponent<Animator>(out var localAnimator))
                {
                    var clip = animator.runtimeAnimatorController.animationClips.Distinct().Single();
                    if (clip.name != entry.singleStateClip) throw new InvalidDataException("默认状态动画与清单不符：" + clip.name);
                    var path = folder + "/" + clip.name;
                    // Resources addresses omit the extension. Give the controller and clip distinct keys.
                    var controllerPath = path + "_Controller.controller";
                    var controller = AssetDatabase.LoadAssetAtPath<UnityEditor.Animations.AnimatorController>(controllerPath);
                    if (!controller) controller = AssetDatabase.LoadAssetAtPath<UnityEditor.Animations.AnimatorController>(path + ".controller");
                    if (!controller)
                    {
                        var clipPath = path + ".anim";
                        var baked = AssetDatabase.LoadAssetAtPath<AnimationClip>(clipPath);
                        if (!baked)
                        {
                            baked = SkillSourceClipImporter.Bake(clip,a.gameObject);
                            AssetDatabase.CreateAsset(baked,clipPath);
                        }
                        controller = UnityEditor.Animations.AnimatorController.CreateAnimatorControllerAtPathWithClip(controllerPath,baked);
                    }
                    localAnimator.runtimeAnimatorController = controller;
                }
                if (a.TryGetComponent<Animation>(out var animation) && animation.clip &&
                    b.TryGetComponent<Animation>(out var localAnimation))
                {
                    var clip = animation.clip;
                    var path = folder + "/" + clip.name + ".anim";
                    var saved = AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
                    if (!saved)
                    {
                        saved = UnityEngine.Object.Instantiate(clip);
                        if (AnimationUtility.GetCurveBindings(saved).Length == 0)
                            throw new InvalidDataException("源动画没有可读曲线：" + clip.name);
                        AssetDatabase.CreateAsset(saved,path);
                    }
                    localAnimation.RemoveClip(clip);
                    localAnimation.AddClip(saved,clip.name);
                    localAnimation.clip = saved;
                    localAnimation.playAutomatically = animation.playAutomatically;
                }
                for(int i=0;i<a.childCount;i++) Transfer(a.GetChild(i),b.GetChild(i));
            }
            Transfer(source.transform,dest.transform);
            Debug.Log("原材质与网格核对 " + entry.asset + " · " + seen.Count + " 材质 · " + meshes.Count + " 网格");
        }

        public static void BatchRepairParticleTransparency()
        {
            var arg = Environment.GetCommandLineArgs().Single(a => a.StartsWith("-effectManifest=", StringComparison.Ordinal));
            var manifest = JsonUtility.FromJson<Manifest>(File.ReadAllText(arg.Substring("-effectManifest=".Length)));
            foreach (var entry in manifest.entries)
            {
                var folder = Path.ChangeExtension(entry.output, null).Replace('\\', '/');
                if (!AssetDatabase.IsValidFolder(folder)) continue;
                foreach (var guid in AssetDatabase.FindAssets("t:Material", new[] { folder }))
                {
                    var material = AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath(guid));
                    if (!material || !material.HasProperty("_Surface") || material.GetFloat("_Surface") != 0) continue;
                    ConfigureTransparency(material);
                    EditorUtility.SetDirty(material);
                }
            }
            AssetDatabase.SaveAssets();
        }
    }
}
