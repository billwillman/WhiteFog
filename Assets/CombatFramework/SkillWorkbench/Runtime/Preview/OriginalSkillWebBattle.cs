using System.Collections;
using System.Linq;
using System.Runtime.InteropServices;
using SoftKitty;
using UnityEngine;
using UnityEngine.Scripting;

public sealed class OriginalSkillWebBattle : MonoBehaviour
{
    public OriginalSkillGraph[] skills;
    public string[] editorSkillIds;
    public GraphObject[] editorSkills;
    public EntityComponent hero, enemy;
    public Transform bird;
    private GameObject boss;
    private SpriteRenderer birdSprite;
    public Vector3 center;
    public bool reverseEnemyVisual;
    private float elapsed;
    [System.Serializable]
    public sealed class PreviewMovement
    {
        [InspectorName("遭遇标识"), Tooltip("填写网页传入的遭遇标识。匹配时启用这段敌方移动，留空会关闭。")] public string encounter;
        [InspectorName("开始靠近时间（秒）"), Tooltip("从本场网页试放开始计时，经过多少秒后敌人开始靠近。")] public float approachStart;
        [InspectorName("靠近用时（秒）"), Tooltip("敌人从起点移动到靠近位置所用的时间。")] public float approachSeconds;
        [InspectorName("开始退开时间（秒）"), Tooltip("从本场网页试放开始计时，经过多少秒后敌人开始退开。")] public float retreatStart;
        [InspectorName("退开用时（秒）"), Tooltip("敌人移动到退开位置所用的时间。")] public float retreatSeconds;
        [InspectorName("靠近位置偏移（米）"), Tooltip("填写靠近终点相对敌人起始位置的世界坐标偏移。")] public Vector3 approachOffset;
        [InspectorName("退开位置偏移（米）"), Tooltip("填写退开终点相对敌人起始位置的世界坐标偏移。三个分量都填零会回到起点。")] public Vector3 retreatOffset;
    }
    public PreviewMovement movement;
    private bool playMovement;
    private EntityComponent previewCaster, previewTarget;
    private float nextReadout, trialStart;
    private int previewCast;

    [System.Serializable]
    private sealed class EditorRequest
    {
        public string guid;
        public int level = 1;
        public float distance = 8, fallbackDamage = 10;
        public bool opponent;
    }

    [System.Serializable]
    private sealed class Readout
    {
        public string kind, text, casterStates, targetStates;
        public float casterHp, targetHp, loss, shield, elapsed;
        public int segment;
    }

#if UNITY_WEBGL && !UNITY_EDITOR
    [DllImport("__Internal")] private static extern void SkillEditorReadout(string json);
#endif
    private void Report(string kind, string text = "", int segment = 0, float loss = 0, float shield = 0)
    {
#if UNITY_WEBGL && !UNITY_EDITOR
        SkillEditorReadout(JsonUtility.ToJson(new Readout {
            kind = kind, text = text, segment = segment, loss = loss, shield = shield, elapsed = Time.time - trialStart,
            casterHp = previewCaster ? previewCaster.GetAttributeFloat("chp") : 0,
            targetHp = previewTarget ? previewTarget.GetAttributeFloat("chp") : 0,
            casterStates = States(previewCaster), targetStates = States(previewTarget)
        }));
#endif
    }

    private static string States(EntityComponent actor) => actor && actor.mData != null
        ? string.Join("、", actor.mData.GetOverTimeEffectList().Select(e => e.uid + " ×" + e.layer)) : "";

    [Preserve]
    public void PlayEditorSkill(string json)
    {
        var request = JsonUtility.FromJson<EditorRequest>(json);
        int index = System.Array.IndexOf(editorSkillIds, request.guid);
        if (index < 0 || index >= editorSkills.Length) { Report("error", "该技能尚未打入 WebGL 包"); return; }
        Time.timeScale = 1;
        StartCoroutine(Preview(editorSkills[index], request));
    }

    private IEnumerator Preview(GraphObject skill, EditorRequest request)
    {
        SkillPreviewResources.EnsureInitialized();
        while (SkillPreviewResources.IsLoading) yield return null;
        while (hero.mData == null || enemy.mData == null) yield return null;
        SkillPreviewTrial.Begin(hero);
#if UNITY_WEBGL && !UNITY_EDITOR
        WebGLInput.captureAllKeyboardInput = false;
#endif
        trialStart = Time.time;
        float distance = Mathf.Clamp(request.distance, 2, 20);
        hero.SetPosition(center + Vector3.back * distance * .5f, false);
        enemy.SetPosition(center + Vector3.forward * distance * .5f, false);
        hero.transform.forward = Vector3.forward;
        enemy.transform.forward = Vector3.back;
        if (bird && reverseEnemyVisual) bird.rotation = Quaternion.LookRotation(-enemy.transform.forward);
        var original = skill as OriginalSkillGraph;
        bool hasEnemyModel = original && original.previewEnemyBinding != null && original.previewEnemyBinding.HasValue;
        SelectOpponent(hasEnemyModel ? original.previewEnemyBinding : null);
        Camera.main.orthographicSize = Mathf.Max(hasEnemyModel ? 5.9f : 3.75f, distance * .32f + 2.3f);
        while ((hero && hero.IsModelLoading) || (enemy && enemy.IsModelLoading))
            yield return null;
        if (!hero || !enemy || hero.mData == null || enemy.mData == null) yield break;
        hero.UpdateData();
        enemy.UpdateData();
        Physics.SyncTransforms();
        bool opponent = original ? original.previewAsOpponent : request.opponent;
        previewCaster = opponent ? enemy : hero;
        previewTarget = opponent ? hero : enemy;
        var go = new GameObject(skill.name);
        go.transform.position = previewCaster.transform.position;
        var damage = go.AddComponent<CombatDamage>();
        damage.PhysicsDetection = false;
        damage.mGraph = skill;
        damage.Init();
        if (!damage.inited) { Destroy(go); Report("error", "技能图初始化失败"); yield break; }
        damage.SetDynamicValue("skill.level", Mathf.Max(1, request.level));
        SkillDamageNumbers.Observe(previewCaster);
        SkillDamageNumbers.Observe(previewTarget);
        var host = SkillPlayback.On(damage);
        host.RetireAfter(1 + skill.RootSet.Actions.Select(a => a.WaitTime +
            (a.Type == ActionType.Multiple_Time ? Mathf.Max(0, a.Count-1) * a.Interval :
            a.Type == ActionType.For_X_Seconds ? a.KeepTime : 0)).DefaultIfEmpty(0).Max());
        host.OriginalProjectileImpact = (source, victim) => SkillPlayback.ApplyIncomingDamage(source, victim, Mathf.Max(0, request.fallbackDamage));
        int sequence = ++previewCast;
        bool started = SkillCooldownService.TryCast(GameSkillPaths.Current?.cooldownCatalog, damage, previewCaster.mData, previewTarget.mData, (index, victim, loss, shield) => {
            if (previewCast == sequence) Report("hit", victim.CombatRandomId, index, loss, shield);
        });
        if (started) Report("cast", skill.name);
        else
        {
            float remaining = SkillCooldownService.Remaining(GameSkillPaths.Current?.cooldownCatalog, previewCaster.mData, skill);
            Report("blocked", remaining > 0 ? $"技能冷却中，还需 {remaining:0.0} 秒" : "本次试放未满足施法条件");
        }
    }

    [Preserve]
    public void InterruptEditorSkill(string unused)
    {
        if (previewCaster) { previewCaster.InterruptCast(); Report("interrupt"); }
    }

    [Preserve]
    public void Begin(string encounter)
    {
        CombatRandom.BeginBattle(CombatRandom.Seed);
        Time.timeScale = 1;
        StopAllCoroutines();
        playMovement = movement != null && !string.IsNullOrEmpty(movement.encounter) && encounter == movement.encounter;
        elapsed = 0;
        StartCoroutine(Prepare());
    }

    private IEnumerator Prepare()
    {
        SkillPreviewResources.EnsureInitialized();
        while (SkillPreviewResources.IsLoading) yield return null;
        while (hero.mData == null || enemy.mData == null) yield return null;
        hero.SetAttributeValue("chp", 50f);
        enemy.SetAttributeValue("chp", 50f);
        hero.SetPosition(center + Vector3.back * 4, false);
        hero.transform.forward = Vector3.forward;
        enemy.SetPosition(center + Vector3.forward * 4, false);
        enemy.transform.forward = Vector3.back;
        if (bird && reverseEnemyVisual) bird.rotation = Quaternion.LookRotation(-enemy.transform.forward);
        SelectOpponent(null);
        hero.UpdateData();
        enemy.UpdateData();
        SkillDamageNumbers.Observe(hero);
        SkillDamageNumbers.Observe(enemy);
    }

    // The H5 impostor converter supplies its front tile as bottom-up RGBA32 pixels.
    [Preserve]
    public void SetBirdSprite(string encoded)
    {
        if (birdSprite || string.IsNullOrEmpty(encoded)) return;
        var parts = encoded.Split(',');
        if (parts.Length != 3 || !int.TryParse(parts[0], out var w) || !int.TryParse(parts[1], out var h) ||
            w <= 0 || h <= 0 || w > SystemInfo.maxTextureSize || h > SystemInfo.maxTextureSize) return;
        var pixels = System.Convert.FromBase64String(parts[2]);
        if (pixels.LongLength != (long)w * h * 4) return;
        var texture = new Texture2D(w, h, TextureFormat.RGBA32, false);
        texture.wrapMode = TextureWrapMode.Clamp;
        texture.LoadRawTextureData(pixels);
        texture.Apply(false, true);
        var view = new GameObject("目标替身");
        view.transform.SetParent(enemy.transform, false);
        view.transform.localPosition = Vector3.up;
        view.transform.rotation = Camera.main.transform.rotation;
        birdSprite = view.AddComponent<SpriteRenderer>();
        float width = Camera.main.orthographicSize * 9f / 16f;
        birdSprite.sprite = Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height),
            new Vector2(.5f, .5f), texture.width / width);
        SelectOpponent(null);
    }

    private string activeOpponentPath = "";

    private void SelectOpponent(SkillPrefabBinding modelBinding)
    {
        bool hasModel = modelBinding != null && modelBinding.HasValue;
        string path = hasModel ? modelBinding.path : "";
        if (hasModel)
        {
            if (activeOpponentPath != path || !enemy.ActiveModelInstance)
            {
                activeOpponentPath = path;
                enemy.LoadModelPrefab(modelBinding, "试放敌位模型", spawned => boss = spawned);
            }
        }
        else
        {
            activeOpponentPath = "";
            boss = null;
            enemy.ClearModelPrefab();
        }
        if (bird) bird.gameObject.SetActive(!hasModel && !birdSprite);
        if (birdSprite) birdSprite.gameObject.SetActive(!hasModel);
        Camera.main.orthographicSize = hasModel ? 5.9f : 4.86f;
    }

    [Preserve]
    public void Cast(string sourceId)
    {
        if (!int.TryParse(sourceId, out var id)) return;
        var skill = System.Array.Find(skills, item => item && item.sourceId == id);
        if (!skill || hero.mData == null || enemy.mData == null) return;
        StartCoroutine(CastWhenReady(skill, sourceId));
    }

    private IEnumerator CastWhenReady(OriginalSkillGraph skill, string sourceId)
    {
        SkillPreviewResources.EnsureInitialized();
        while (SkillPreviewResources.IsLoading) yield return null;
        SelectOpponent(skill.previewEnemyBinding);
        while ((hero && hero.IsModelLoading) || (enemy && enemy.IsModelLoading))
            yield return null;
        if (!skill || !hero || !enemy || hero.mData == null || enemy.mData == null) yield break;
        var caster = skill.previewAsOpponent ? enemy : hero;
        var target = skill.previewAsOpponent ? hero : enemy;
        // Encounter previews repeat. Restore the dummy before the next cast so it stays targetable.
        if (target.GetAttributeFloat("chp") < 8f) target.SetAttributeValue("chp", 50f);
        var go = new GameObject(skill.name);
        var damage = go.AddComponent<CombatDamage>();
        damage.PhysicsDetection = false;
        damage.mGraph = skill;
        damage.Init();
        if (!damage.inited) { Destroy(go); yield break; }
        var playback = SkillPlayback.On(damage);
        float last = 0;
        foreach (var action in skill.RootSet.Actions) last = Mathf.Max(last, action.WaitTime);
        playback.RetireAfter(1 + last);
        playback.OriginalProjectileImpact = (source, victim) => SkillPlayback.ApplyIncomingDamage(source, victim, 1f);
        if (SkillCooldownService.TryCast(GameSkillPaths.Current?.cooldownCatalog, damage, caster.mData, target.mData))
            Debug.Log("Skill cast " + sourceId);
    }

    [Preserve]
    public void Pause(string unused) { Time.timeScale = 0; }

    private void Update()
    {
        if (previewCaster && Time.unscaledTime >= nextReadout)
        {
            nextReadout = Time.unscaledTime + .25f;
            Report("state");
        }
        elapsed += Time.deltaTime;
        if (!playMovement || enemy.mData == null || !enemy.mData.AvailableForInteraction) return;
        float approach = Mathf.SmoothStep(0, 1, (elapsed - movement.approachStart) / Mathf.Max(.001f, movement.approachSeconds));
        float retreat = Mathf.SmoothStep(0, 1, (elapsed - movement.retreatStart) / Mathf.Max(.001f, movement.retreatSeconds));
        var offset = movement.approachOffset * approach * (1 - retreat) + movement.retreatOffset * retreat;
        enemy.SetPosition(center + Vector3.forward * 4 + offset, false);
    }
}
