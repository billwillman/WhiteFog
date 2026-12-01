using System;
using System.Collections.Generic;
using System.Linq;
using SoftKitty;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

// Temporary, game-independent batch probe. The asset config and IDs come from command-line arguments.
[InitializeOnLoad]
public static class SkillRuntimeSmokeProbe
{
    private static readonly string[] ids = Argument("-skillSmokeIds=")?.Split(',') ?? Array.Empty<string>();
    private static readonly List<string> spawned = new List<string>();
    private static EntityComponent hero, enemy;
    private static OriginalSkillGraph[] skills;
    private static SkillCastTrace trace;
    private static float started, before;
    private static int index;
    private static bool ready, motionSeen;

    static SkillRuntimeSmokeProbe()
    {
        if (ids.Length > 0) EditorApplication.playModeStateChanged += OnMode;
    }

    private static string Argument(string prefix) => Environment.GetCommandLineArgs()
        .FirstOrDefault(a => a.StartsWith(prefix, StringComparison.Ordinal))?.Substring(prefix.Length);

    public static void Run()
    {
        var config = GameSkillPaths.Current;
        if (!config || !config.previewScene) throw new InvalidOperationException("[SKILL-SMOKE] Missing project skill config or preview scene");
        EditorSceneManager.OpenScene(AssetDatabase.GetAssetPath(config.previewScene));
        Debug.Log("[SKILL-SMOKE] Enter Play Mode");
        EditorApplication.isPlaying = true;
    }

    private static void OnMode(PlayModeStateChange mode)
    {
        if (mode == PlayModeStateChange.EnteredPlayMode) EditorApplication.update += Tick;
    }

    private static void Tick()
    {
        try
        {
            if (!ready)
            {
                var config = GameSkillPaths.Current;
                var actors = SceneManager.GetActiveScene().GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<EntityComponent>(true)).ToArray();
                hero = actors.FirstOrDefault(a => a.uid == config.friendlyUid);
                enemy = actors.FirstOrDefault(a => a.uid == config.enemyUid);
                if (!hero || !enemy || hero.mData == null || enemy.mData == null) return;
                var folder = AssetDatabase.GetAssetPath(config.skillFolder);
                skills = AssetDatabase.FindAssets("t:OriginalSkillGraph", new[] { folder })
                    .Select(guid => AssetDatabase.LoadAssetAtPath<OriginalSkillGraph>(AssetDatabase.GUIDToAssetPath(guid)))
                    .Where(g => g && ids.Contains(g.sourceId.ToString())).OrderBy(g => Array.IndexOf(ids, g.sourceId.ToString())).ToArray();
                if (skills.Length != ids.Length) throw new InvalidOperationException("[SKILL-SMOKE] Skill count " + skills.Length + "/" + ids.Length);
                SkillPlayback.TemporaryObjectCreated += Track;
                ready = true;
                CastNext();
                return;
            }
            if (hero && hero.GetComponentInChildren<SkillClipPlayer>() is SkillClipPlayer player && player.enabled) motionSeen = true;
            if (Time.time - started < 3.4f) return;
            Debug.Log("[SKILL-SMOKE] " + skills[index].name + " hp=" + before + "->" + enemy.GetAttributeFloat("chp") +
                " marks=" + (trace?.Marks.Count ?? -1) + " motion=" + motionSeen + " spawned=" + string.Join(",", spawned.Distinct()) +
                " states=" + string.Join(",", enemy.mData.GetOverTimeEffectList().Select(e => e.uid + ":" + e.layer)));
            if (++index < skills.Length) CastNext();
            else Finish(0);
        }
        catch (Exception e)
        {
            Debug.LogError("[SKILL-SMOKE] " + e);
            Finish(1);
        }
    }

    private static void CastNext()
    {
        var config = GameSkillPaths.Current;
        var templates = GameManager.EntityManagerData.EntityData.EntityList;
        SkillPreviewTrial.BeginQuickPreview(hero, enemy,
            templates.Find(t => t.uid == config.friendlyUid), templates.Find(t => t.uid == config.enemyUid));
        hero.SetPosition(config.previewCenter + Vector3.back * 4, false);
        enemy.SetPosition(config.previewCenter + Vector3.forward * 4, false);
        hero.transform.forward = Vector3.forward;
        enemy.transform.forward = Vector3.back;
        hero.UpdateData();
        enemy.UpdateData();
        Physics.SyncTransforms();
        var skill = skills[index];
        var host = new GameObject("Smoke · " + skill.name);
        SceneManager.MoveGameObjectToScene(host, hero.gameObject.scene);
        var damage = host.AddComponent<CombatDamage>();
        damage.PhysicsDetection = false;
        damage.mGraph = skill;
        damage.Init();
        if (!damage.inited) throw new InvalidOperationException("Failed to initialize " + skill.name);
        damage.SetDynamicValue("skill.level", 1);
        SkillPlayback.On(damage).RetireAfter(5);
        spawned.Clear();
        motionSeen = false;
        before = enemy.GetAttributeFloat("chp");
        trace = new SkillCastTrace();
        var targets = SkillCastTargets.Resolve(skill, hero.mData, enemy.mData);
        bool cast = SkillCooldownService.TryCast(config.cooldownCatalog, damage, targets, null, trace);
        Debug.Log("[SKILL-SMOKE] Cast " + skill.name + " started=" + cast + " primary=" + (targets.Primary?.uid ?? "null"));
        started = Time.time;
    }

    private static void Track(GameObject obj) { if (obj) spawned.Add(obj.name); }

    private static void Finish(int code)
    {
        EditorApplication.update -= Tick;
        SkillPlayback.TemporaryObjectCreated -= Track;
        EditorApplication.Exit(code);
    }
}
