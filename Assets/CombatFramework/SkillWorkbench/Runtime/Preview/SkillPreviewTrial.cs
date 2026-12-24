using SoftKitty;
using System.Collections.Generic;
using UnityEngine;

// Shared baseline for the dedicated workbench scene and its HTML5 player.
public sealed class SkillPreviewTrial : MonoBehaviour
{
    private float previousMaximumDelta;

    public static void Begin(EntityComponent hero)
    {
        if (!hero.TryGetComponent<SkillPreviewTrial>(out _)) hero.gameObject.AddComponent<SkillPreviewTrial>();
        HitReactionRunner.ClearAll();
        CombatRandom.BeginBattle(CombatRandom.Seed);
        GameManager.EntityManagerData.RuntimeInit();
        GameManager.SetPlayerInstance(hero);
    }

#if UNITY_EDITOR
    public EntityComponent OpponentSlot { get; private set; }

    // 只记录试放场景原有且启用的美术子树，保留角色本体、碰撞体和原本隐藏的子物体。
    private readonly List<int> hiddenVisuals = new List<int>();

    public void ShowDefaultFriendlyModel(bool visible)
    {
        if (visible)
        {
            foreach (Transform child in transform)
                if (hiddenVisuals.Contains(child.GetInstanceID())) child.gameObject.SetActive(true);
            hiddenVisuals.Clear();
            return;
        }
        if (hiddenVisuals.Count != 0) return;
        foreach (Transform child in transform)
        {
            if (!child.gameObject.activeSelf || child.GetComponent<SkillOwnedPrefabSlot>() ||
                !child.GetComponentInChildren<Renderer>(true)) continue;
            hiddenVisuals.Add(child.GetInstanceID());
            child.gameObject.SetActive(false);
        }
    }

    private readonly HashSet<GameObject> spawned = new HashSet<GameObject>();

    public static void BeginQuickPreview(EntityComponent hero, EntityComponent opponent)
    {
        var templates = GameManager.EntityManagerData.EntityData.EntityList;
        BeginQuickPreview(hero, opponent, templates.Find(t => t.uid == hero.uid), templates.Find(t => t.uid == opponent.uid));
    }

    public static void BeginQuickPreview(EntityComponent hero, EntityComponent opponent, Entity friendlyTemplate, Entity enemyTemplate)
    {
        if (friendlyTemplate == null || enemyTemplate == null)
            throw new System.InvalidOperationException("快速试放的双方均需绑定有效的 MCC 实体。");
        if (!hero.TryGetComponent<SkillPreviewTrial>(out var trial))
            trial = hero.gameObject.AddComponent<SkillPreviewTrial>();
        trial.OpponentSlot = opponent;
        SkillPlayback.TemporaryObjectCreated -= trial.Track;
        SkillScheduler.ClearScene(hero.gameObject.scene);
        foreach (var obj in trial.spawned)
        {
            if (!obj) continue;
            // Destroy runs at frame end. Disable now to stop releases and collisions before the next cast.
            obj.SetActive(false);
            Destroy(obj);
        }
        trial.spawned.Clear();
        SkillPlayback.TemporaryObjectCreated += trial.Track;
        HitReactionRunner.ClearAll();
        CombatRandom.BeginBattle(CombatRandom.Seed);
        bool shared = friendlyTemplate == enemyTemplate;
        ResetActor(hero, friendlyTemplate, shared);
        ResetActor(opponent, enemyTemplate, shared);
        GameManager.Refresh();
        GameManager.SetPreviewPlayer(hero);
    }

    private void Track(GameObject obj)
    {
        if (obj.scene == gameObject.scene) spawned.Add(obj);
    }

    private static void ResetActor(EntityComponent actor, Entity template, bool independent)
    {
        actor.InterruptCast();
        actor.ClearBaseAnimation();
        actor.StopAllCoroutines();
        SkillScheduler.CancelForOwner(actor);
        GameManager.EntityManagerData.ResetPreviewEntity(actor, template, independent);
        foreach (var animator in actor.GetComponentsInChildren<Animator>(true))
        {
            if (animator.TryGetComponent<SkillClipPlayer>(out var player)) player.StopClip();
            if (!animator.isActiveAndEnabled || !animator.runtimeAnimatorController) continue;
            animator.Rebind();
            animator.Update(0);
        }
    }
#endif

    private void Awake()
    {
        previousMaximumDelta = Time.maximumDeltaTime;
        // A slow render frame must not skip over successive releases or their delayed hit checks.
        Time.maximumDeltaTime = Mathf.Min(previousMaximumDelta, .02f);
    }

    private void OnDestroy()
    {
#if UNITY_EDITOR
        SkillPlayback.TemporaryObjectCreated -= Track;
#endif
        HitReactionRunner.ClearAll();
        Time.maximumDeltaTime = previousMaximumDelta;
    }
}
