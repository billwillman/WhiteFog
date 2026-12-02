using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using SoftKitty;

// Opt-in Play Mode check. Each semicolon-delimited trial resets the actors. Format: id@time,id@time.
[InitializeOnLoad]
internal static class SkillPreviewSequenceCheck
{
    static readonly string plan = Environment.GetCommandLineArgs().FirstOrDefault(s => s.StartsWith("-trialSequences="));
    static readonly Dictionary<string,OriginalSkillGraph> graphs = new Dictionary<string,OriginalSkillGraph>();
    static readonly List<SkillCastTrace> traces = new List<SkillCastTrace>();
    static readonly float[] samples = { .45f, .8f, .94f, 1.1f, 1.3f, 1.55f, 2.55f, 5.7f };
    static int trial, step, sample;
    static float start;
    static EntityComponent hero, first, second;
    static string[] trials, steps;
    static Camera camera;
    static SkillPairedCapture paired;
    static RenderTexture view;
    static string output;
    static double deadline;
    static readonly bool movie = Environment.GetCommandLineArgs().Contains("-trialMovie");
    static int movieFrame, lastGameFrame;

    static SkillPreviewSequenceCheck()
    {
        if (plan != null) EditorApplication.playModeStateChanged += state => {
            if (state != PlayModeStateChange.EnteredPlayMode) return;
            deadline = EditorApplication.timeSinceStartup + 120;
            EditorApplication.update += Tick;
        };
    }

    public static void Run()
    {
        EditorSceneManager.OpenScene(AssetDatabase.GetAssetPath(GameSkillPaths.Current.previewScene));
        EditorApplication.EnterPlaymode();
    }

    static void Tick()
    {
        try
        {
            if (EditorApplication.timeSinceStartup > deadline) throw new TimeoutException("Preview sequence timed out");
            var config = GameSkillPaths.Current;
            if (trials == null)
            {
                var actors = SceneManager.GetActiveScene().GetRootGameObjects().SelectMany(x => x.GetComponentsInChildren<EntityComponent>(true)).ToArray();
                hero = actors.First(a => a.uid == config.friendlyUid);
                first = actors.First(a => a.uid == config.enemyUid);
                if (hero.mData == null || first.mData == null || Time.timeSinceLevelLoad == 0) return;
                foreach (string guid in GameSkillPaths.FindSkills("t:OriginalSkillGraph"))
                {
                    var graph = AssetDatabase.LoadAssetAtPath<OriginalSkillGraph>(AssetDatabase.GUIDToAssetPath(guid));
                    if (graph) graphs[graph.sourceId.ToString()] = graph;
                }
                trials = plan.Substring(plan.IndexOf('=')+1).Split(';');
                output = Path.Combine(Directory.GetCurrentDirectory(), "Temp", "skill-sequence-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"));
                Directory.CreateDirectory(output);
                if (movie) Time.captureFramerate = 30;
                camera = Camera.main;
                view = new RenderTexture(360,640,24);
                camera.targetTexture = view;
                camera.enabled = true;
                if (SkillPairedCapture.Requested) paired = new SkillPairedCapture(camera,hero,first);
                Debug.Log("[SEQ] frames " + output);
            }
            if (steps == null)
            {
                SkillPreviewTrial.BeginQuickPreview(hero, first);
                GameManager.GetEntity(first.uid).MultipleInstances = true;
                first.RefreshData();
                first.ApplyData();
                second = UnityEngine.Object.Instantiate(first);
                SkillPlayback.TrackTemporaryObject(second.gameObject);
                hero.SetPosition(config.previewCenter + Vector3.back * 4, false);
                first.SetPosition(config.previewCenter + Vector3.forward * 4 + Vector3.left, false);
                second.SetPosition(first.transform.position + Vector3.right * 2, false);
                hero.transform.forward = Vector3.forward;
                first.transform.forward = second.transform.forward = Vector3.back;
                hero.UpdateData(); first.UpdateData(); second.UpdateData();
                GameManager.SetPreviewPlayer(hero);
                Physics.SyncTransforms();
                if (first.mData == second.mData) throw new InvalidOperationException("Targets share data");
                steps = trials[trial].Split(',');
                step = sample = 0;
                movieFrame = 0;
                lastGameFrame = -1;
                traces.Clear();
                start = Time.time;
                Debug.Log("[SEQ] trial " + trials[trial] + " opening " + Stats(first) + " / " + Stats(second));
            }
            float elapsed = Time.time-start;
            if (step < steps.Length)
            {
                string[] parts = steps[step].Split('@');
                if (elapsed >= float.Parse(parts[1],System.Globalization.CultureInfo.InvariantCulture))
                {
                    var graph = graphs[parts[0]];
                    if (paired != null)
                    {
                        UnityEngine.Random.InitState(137);
                        graph = paired.Prepare(graph);
                    }
                    if (paired?.Direct == true)
                    {
                        traces.Add(SkillWorkbench.CheckQuickMotion(graph,hero,first,second));
                        step++;
                        return;
                    }
                    var damage = new GameObject(graph.name).AddComponent<CombatDamage>();
                    damage.PhysicsDetection = false;
                    damage.mGraph = graph;
                    damage.Init();
                    damage.SetDynamicValue("skill.level",1);
                    SkillPlayback.On(damage).RetireAfter(7);
                    var targets = SkillCastTargets.Resolve(graph, hero.mData, first.mData, new[] {second.mData});
                    var trace = new SkillCastTrace();
                    traces.Add(trace);
                    var prior = graphs[steps[0].Split('@')[0]];
                    float cd = SkillCooldownService.Remaining(config.cooldownCatalog, hero.mData, prior);
                    bool cast = SkillCooldownService.TryCast(config.cooldownCatalog, damage, targets, null, trace);
                    Debug.Log($"[SEQ] {graph.name} cast={cast} priorCD={cd:F3}->{SkillCooldownService.Remaining(config.cooldownCatalog,hero.mData,prior):F3}");
                    if (!cast) throw new InvalidOperationException("Cast rejected: " + graph.name);
                    step++;
                }
            }
            if (movie && elapsed < 3 && Time.frameCount != lastGameFrame)
            {
                lastGameFrame = Time.frameCount;
                Capture(Path.Combine(output,$"movie-{trial}-{movieFrame++:D4}.png"));
            }
            if (sample < samples.Length && elapsed >= samples[sample])
            {
                float priorLeft = SkillCooldownService.Remaining(config.cooldownCatalog, hero.mData, graphs[steps[0].Split('@')[0]]);
                Debug.Log($"[SEQ] {elapsed:F2}s firstCD={priorLeft:F3} " + Stats(first) + " / " + Stats(second));
                var skill = graphs[steps[0].Split('@')[0]];
                var controllers = skill.RootSet.Actions
                    .Select(a => SkillPrefabField.Resolve(a.visualEffect?.prefabBinding))
                    .Where(p => p)
                    .SelectMany(p => p.GetComponentsInChildren<Animator>(true))
                    .Select(a => a.runtimeAnimatorController).Where(c => c).ToArray();
                if (controllers.Length > 0)
                    foreach (var rig in UnityEngine.Object.FindObjectsOfType<Animator>())
                        if (rig.isInitialized && controllers.Contains(rig.runtimeAnimatorController))
                            Debug.Log($"[SEQ] {skill.name} {rig.name} {elapsed:F2}s 动作进度={rig.GetCurrentAnimatorStateInfo(0).normalizedTime:F3}");
                if (sample < samples.Length - 1)
                    Capture(Path.Combine(output,$"{trial}-{sample}.png"));
                sample++;
            }
            if (sample < samples.Length) return;
            foreach (var trace in traces)
                Debug.Log("[SEQ] hits " + string.Join(", ",trace.Marks.Select(m => $"{m.node}:{m.target}={m.loss}@{m.seconds:F2}")));
            steps=null;
            if (++trial == trials.Length) { Debug.Log("[SEQ] finished"); EditorApplication.update -= Tick; EditorApplication.Exit(0); }
        }
        catch(Exception e) { Debug.LogError("[SEQ] " + e); EditorApplication.update -= Tick; EditorApplication.Exit(1); }
    }

    static void Capture(string path)
    {
        var previous = RenderTexture.active;
        var frame = new Texture2D(view.width,view.height,TextureFormat.RGB24,false);
        try
        {
            RenderTexture.active = view;
            frame.ReadPixels(new Rect(0,0,view.width,view.height),0,0);
            File.WriteAllBytes(path,frame.EncodeToPNG());
        }
        finally { UnityEngine.Object.Destroy(frame); RenderTexture.active = previous; }
    }

    static string Stats(EntityComponent actor) => $"hp={actor.GetAttributeFloat("chp")} speed={actor.GetAttributeFloat("speed")} crit={actor.GetAttributeFloat("crit")} buffs=" +
        string.Join(",",actor.mData.GetOverTimeEffectList().Select(e=>e.uid));
}

namespace SoftKitty
{
    public partial class SkillWorkbench
    {
        internal static SkillCastTrace CheckQuickMotion(OriginalSkillGraph selected, EntityComponent caster,
            EntityComponent receiver, EntityComponent extra)
        {
            var window=GetWindow<SkillWorkbench>();
            if (!SkillBundleMotionPreview.Find(selected)) throw new InvalidOperationException("工程未找到匹配此招的原包动作试放配置。");
            window.graph=selected;
            window.previewMode=0;
            window.demoSkillLevel=1;
            window.quickSecondTarget=extra;
            window.useOriginalPreviewMotion=true;
            window.CastPreviewActors(caster,receiver,out string result);
            if (window.timelineTrialSkill!=selected || window.timelineTrial==null)
                throw new InvalidOperationException(result);
            Debug.Log("[DIRECT] "+selected.name+" "+result);
            return window.timelineTrial;
        }
    }
}
