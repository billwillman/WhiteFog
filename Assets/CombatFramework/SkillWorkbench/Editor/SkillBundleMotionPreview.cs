using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace SoftKitty
{
    // A quick-preview profile. The graph, the actor prefab and their normal runtime bindings stay on disk.
    public sealed class SkillBundleMotionPreview : ScriptableObject
    {
        [Serializable] public sealed class Binding
        {
            public OriginalSkillGraph graph;
            public AnimationClip authoredClip;
            public string bundleEntry;
        }
        public TextAsset bundle;
        public Avatar avatar;
        public Binding[] bindings;

        internal static SkillBundleMotionPreview Find(GraphObject graph)
        {
            if (!(graph is OriginalSkillGraph) || !GameSkillPaths.Current) return null;
            var folder=GameSkillPaths.Current.contentFolder ? GameSkillPaths.Current.contentFolder : GameSkillPaths.Current.skillFolder;
            if (!folder) return null;
            if (profiles==null || cachedFolder!=folder)
            {
                cachedFolder=folder;
                profiles=GameSkillPaths.Find("t:SkillBundleMotionPreview",folder)
                    .Select(guid=>AssetDatabase.LoadAssetAtPath<SkillBundleMotionPreview>(AssetDatabase.GUIDToAssetPath(guid))).ToArray();
            }
            return profiles.FirstOrDefault(p=>p && p.Match(graph)!=null);
        }

        Binding Match(GraphObject graph) => bindings?.FirstOrDefault(b=>b.graph==graph && b.authoredClip &&
            graph.RootSet.Actions.Any(n=>SkillMotion.UsesBinding(n) && SkillAnimationClipField.Resolve(SkillMotion.For(n, graph as OriginalSkillGraph))==b.authoredClip));

        static AssetBundle resident;
        static TextAsset residentSource;
        static Animator actor;
        static Avatar previousAvatar;
        static OriginalSkillGraph trial;
        static UnityEngine.Object cachedFolder;
        static SkillBundleMotionPreview[] profiles;

        static SkillBundleMotionPreview()
        {
            EditorApplication.projectChanged += ()=>profiles=null;
            EditorApplication.playModeStateChanged += state => {
                if (state!=PlayModeStateChange.ExitingPlayMode) return;
                EndTrial();
                if (resident) resident.Unload(true);
                resident=null;
                residentSource=null;
            };
        }

        internal static void EndTrial()
        {
            if (actor)
            {
                var player=actor.GetComponent<SkillClipPlayer>();
                if (player) player.StopClip();
                actor.avatar=previousAvatar;
                actor.Rebind();
            }
            actor=null;
            previousAvatar=null;
            if (trial) Destroy(trial);
            trial=null;
        }

        internal OriginalSkillGraph Begin(OriginalSkillGraph graph, Animator animator)
        {
            var binding=Match(graph);
            if (binding==null || !bundle || !avatar || !avatar.isValid || !animator)
                throw new InvalidOperationException("原包动作试放缺少技能映射、有效 Avatar 或施法者 Animator。");
            EndTrial();
            if (residentSource!=bundle || !resident)
            {
                if (resident) resident.Unload(true);
                resident=AssetBundle.LoadFromMemory(bundle.bytes);
                residentSource=bundle;
            }
            var clip=resident ? resident.LoadAsset<AnimationClip>(binding.bundleEntry) : null;
            if (!clip || !clip.isHumanMotion || !avatar.isHuman)
                throw new InvalidOperationException("请检查原包中的 Humanoid 动作与角色 Avatar。");
            trial=Instantiate(graph);
            trial.hideFlags=HideFlags.DontSave;
            trial.name=graph.name;
            if (SkillAnimationClipField.ResolveCastMotion(trial, out _, out _)==binding.authoredClip) trial.transientCastMotion=clip;
            foreach (var action in trial.RootSet.Actions)
                if (SkillMotion.UsesBinding(action) && SkillAnimationClipField.Resolve(SkillMotion.For(action, trial))==binding.authoredClip)
                {
                    action.motion ??= SkillMotion.For(action, trial);
                    action.motion.transientClip=clip;
                }
            trial.InvalidateCompiledGraph();
            actor=animator;
            previousAvatar=actor.avatar;
            actor.avatar=avatar;
            actor.Rebind();
            Debug.Log("[原包动作试放] "+graph.name+" · "+clip.name+" · "+avatar.name);
            return trial;
        }

        [Serializable] sealed class Import { public string bundle,avatar,output; public Row[] entries; }
        [Serializable] sealed class Row { public string graph,clip,baked; }
        public static void CreateProfile()
        {
            string option=Environment.GetCommandLineArgs().Single(a=>a.StartsWith("-motionProfile="));
            var spec=JsonUtility.FromJson<Import>(File.ReadAllText(option.Substring("-motionProfile=".Length)));
            if (File.Exists(spec.output)) throw new IOException(spec.output);
            var asset=CreateInstance<SkillBundleMotionPreview>();
            asset.bundle=AssetDatabase.LoadAssetAtPath<TextAsset>(spec.bundle);
            asset.avatar=AssetDatabase.LoadAssetAtPath<Avatar>(spec.avatar);
            asset.bindings=spec.entries.Select(e=>new Binding { graph=AssetDatabase.LoadAssetAtPath<OriginalSkillGraph>(e.graph),
                authoredClip=AssetDatabase.LoadAssetAtPath<AnimationClip>(e.baked),bundleEntry=e.clip }).ToArray();
            if (!asset.bundle || !asset.avatar || asset.bindings.Any(b=>!b.graph || !b.authoredClip || asset.Match(b.graph)==null))
                throw new InvalidDataException("试放映射无法匹配工程动作节点。");
            AssetDatabase.CreateAsset(asset,spec.output);
            AssetDatabase.SaveAssets();
        }
    }
}
