using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SoftKitty
{
    public partial class SkillWorkbench
    {
        [SerializeField] private float trialDamageRatio = .1f, trialShield, trialWallDistance = .15f, trialComboDelay = .04f;
        [SerializeField] private bool showReactionTrial = true;
        [SerializeField] private bool trialCrit, trialWall, trialCast, trialCombo, trialFriendlyVictim;
        [SerializeField] private int trialAngle;
        [SerializeField] private AnimationClip trialCastClip;
        [SerializeField] private HitReactionGraph trialFollowup;
        private ulong followupVictim, followupAttacker;
        private double followupAt;
        private GameObject trialObstacle;

        private static GUIStyle boldTrialFoldout;

        private void DrawReactionTrialPanel(HitReactionGraph reaction)
        {
            EditorGUILayout.Space(6f);
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                boldTrialFoldout ??= new GUIStyle(EditorStyles.foldout) { fontStyle = FontStyle.Bold };
                showReactionTrial = EditorGUILayout.Foldout(showReactionTrial, "受击试放", true, boldTrialFoldout);
                if (!showReactionTrial) return;

                if (reaction.RootSet?.Uid != "Node0")
                {
                    EditorGUILayout.HelpBox("请先在受击处理页初始化受击入口。", MessageType.Info);
                    return;
                }

                EditorGUILayout.Space(2f);
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    EditorGUILayout.LabelField("试放角色与站位", EditorStyles.miniBoldLabel);
                    trialFriendlyVictim = EditorGUILayout.Popup("受击角色", trialFriendlyVictim ? 1 : 0, new[] { "敌方", "友方" }) == 1;
                    DrawTrialRole(false);
                    DrawTrialRole(true);
                    demoRange = EditorGUILayout.Slider("双方距离（米）", demoRange, .5f, 20f);
                }

                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    EditorGUILayout.LabelField("本次受击参数", EditorStyles.miniBoldLabel);
                    trialDamageRatio = EditorGUILayout.Slider("伤害占最大生命比例", trialDamageRatio, .01f, 1f);
                    trialShield = Nonnegative("护盾吸收量", trialShield);
                    trialCrit = EditorGUILayout.Toggle("是否暴击", trialCrit);
                    trialAngle = EditorGUILayout.Popup("受击方向", trialAngle, new[] { "正面", "侧面", "背后" });
                }

                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    EditorGUILayout.LabelField("环境与状态模拟", EditorStyles.miniBoldLabel);
                    trialWall = EditorGUILayout.Toggle("生成后方测试墙体", trialWall);
                    if (trialWall) trialWallDistance = EditorGUILayout.Slider("墙面距角色外缘（米）", trialWallDistance, .01f, 3f);
                    trialCast = EditorGUILayout.Toggle("模拟受击者正在主动出招", trialCast);
                    if (trialCast)
                        trialCastClip = (AnimationClip)SkillFieldHelp.ObjectField("主动出招片段（可选）", trialCastClip,
                            typeof(AnimationClip), false, "留空时从受击者的技能或 Animator 中选择动作。");
                }

                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    EditorGUILayout.LabelField("连击与重入验证", EditorStyles.miniBoldLabel);
                    trialFollowup = (HitReactionGraph)SkillFieldHelp.ObjectField("连击第二次受击图", trialFollowup, typeof(HitReactionGraph), false,
                        "留空时再次触发当前图。选另一优先级的图可测试打断。");
                    trialComboDelay = Nonnegative("连击间隔（秒）", trialComboDelay);
                }

                EditorGUILayout.Space(2f);
                if (!GameSkillPaths.Current.previewScene || Application.isPlaying && !InPreviewStage)
                    EditorGUILayout.HelpBox("请在总配置绑定独立试放场景，并在该场景试放。", MessageType.Info);
                else if (!demoQueued && !EditorApplication.isPaused && TrialTemplate(false) != null && TrialTemplate(true) != null)
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        if (GUILayout.Button("试放单次受击", GUILayout.Height(24f))) { trialCombo = false; QueueDemoPreview(); }
                        if (GUILayout.Button("连击测试（验证同级间隔/优先级）", GUILayout.Height(24f))) { trialCombo = true; QueueDemoPreview(); }
                    }
                }
                if (!string.IsNullOrEmpty(demoResult)) EditorGUILayout.HelpBox(demoResult, MessageType.Info);
                if (InPreviewStage && Application.isPlaying)
                {
                    if (GUILayout.Button("停止试放", GUILayout.Height(22f))) EditorApplication.isPlaying = false;
                    DrawStageCamera();
                }
            }
        }

        private void ResetReactionTrial()
        {
            followupVictim = followupAttacker = 0;
            if (trialObstacle)
            {
                trialObstacle.SetActive(false);
                Destroy(trialObstacle);
                trialObstacle = null;
            }
        }

        private Vector3 TrialDirection(EntityComponent victim) =>
            Quaternion.AngleAxis(trialAngle == 1 ? 90f : trialAngle == 2 ? 180f : 0f, Vector3.up) * -victim.transform.forward;

        private void StartReactionTrial(HitReactionGraph reaction, EntityComponent hero, EntityComponent opponent)
        {
            var victim = trialFriendlyVictim ? hero : opponent;
            var attacker = trialFriendlyVictim ? opponent : hero;
            if (trialCast)
            {
                var clip = trialCastClip;
                if (!clip)
                {
                    var role = TrialCharacter(!trialFriendlyVictim);
                    if (role)
                        clip = GameSkillPaths.FindSkills("t:GraphObject").Select(AssetDatabase.GUIDToAssetPath)
                            .Select(AssetDatabase.LoadAssetAtPath<GraphObject>).Where(g => g && g.libraryCharacter == role && g.RootSet != null)
                            .SelectMany(g => g.RootSet.Actions.Where(SkillMotion.UsesBinding)
                                .Select(a => SkillAnimationClipField.Resolve(SkillMotion.For(a, g as OriginalSkillGraph))))
                            .FirstOrDefault(c => c && !c.legacy);
                    if (!clip) clip = victim.SkillAnimator?.runtimeAnimatorController?.animationClips
                        .Where(c => c && !c.legacy).OrderBy(c => c.isLooping).FirstOrDefault();
                }
                if (!clip) { demoResult = "此角色没有可用的主动动作，请指定主动出招片段。"; return; }
                var motion = new SkillMotion { source = SkillMotion.Source.AnimationClip, transientClip = clip };
                var state = new GraphRuntimeState();
                reaction.RootSet.InitRuntimeState(ref state);
                if (!victim.PlaySkillMotion(motion, state.ForCast(victim.mData), out var reason))
                { demoResult = "主动出招动作播放失败：" + reason; return; }
            }
            if (trialWall)
            {
                var dir = TrialDirection(victim);
                var collider = victim.GetComponent<Collider>();
                float radius = collider && collider.enabled ? Mathf.Max(collider.bounds.extents.x, collider.bounds.extents.z) : .25f;
                trialObstacle = GameObject.CreatePrimitive(PrimitiveType.Cube);
                trialObstacle.name = "受击试放墙";
                SceneManager.MoveGameObjectToScene(trialObstacle, victim.gameObject.scene);
                trialObstacle.transform.SetPositionAndRotation(victim.transform.position + dir * (radius + trialWallDistance + .1f) + Vector3.up,
                    Quaternion.LookRotation(dir));
                trialObstacle.transform.localScale = new Vector3(3f, 2.5f, .2f);
                var wall = reaction.RootSet.Actions.FirstOrDefault(a => a.ClassName == "HitKnockback" && a.knockback?.enableWallCheck == true);
                int mask = wall?.knockback.obstacleLayers.value ?? Physics.DefaultRaycastLayers;
                if (mask != 0) trialObstacle.layer = Enumerable.Range(0, 32).First(i => (mask & (1 << i)) != 0);
                SkillPlayback.TrackTemporaryObject(trialObstacle);
                Physics.SyncTransforms();
            }
            demoResult = TrialHit(reaction, victim, attacker);
            if (!trialCombo) return;
            followupVictim = victim.mData.RuntimeId;
            followupAttacker = attacker.mData.RuntimeId;
            followupAt = CombatClock.Now() + trialComboDelay;
        }

        private string TrialHit(HitReactionGraph reaction, EntityComponent victim, EntityComponent attacker)
        {
            float before = victim.GetAttributeFloat("chp");
            float damage = Mathf.Min(Mathf.Max(0f, before), HitReactionConditionAsset.MaxHp(victim.mData) * trialDamageRatio);
            victim.mData.SetAttributeValue("chp", Mathf.Max(0f, before - damage));
            var context = new HitReactionContext {
                VictimRuntimeId = victim.mData.RuntimeId, AttackerRuntimeId = attacker.mData.RuntimeId,
                HitDirection = TrialDirection(victim), HitPoint = victim.transform.position,
                RawDamage = damage + trialShield, DamageAmount = damage, ShieldAbsorbed = trialShield,
                IsCritical = trialCrit, IsLethal = before - damage <= 0, TriggerStageUid = "ApplyHealth", HitSegment = 1,
                SourceCastVersion = GraphRuntimeState.NextCastVersion()
            };
            bool entered = HitReactionRunner.TryStart(reaction, in context, out ulong run);
            return $"{reaction.name} · {victim.name} · 模拟扣血 {damage:0.##} · " + (entered ? $"进入受击 #{run}" : "受入口条件或重入策略限制");
        }

        private void UpdateReactionCombo()
        {
            if (followupVictim == 0 || EditorApplication.isPaused || CombatClock.Now() < followupAt) return;
            var victim = GameManager.FindEntityInstance(followupVictim);
            var attacker = GameManager.FindEntityInstance(followupAttacker);
            followupVictim = followupAttacker = 0;
            if (InPreviewStage && victim && attacker && graph is HitReactionGraph reaction)
                demoResult += "\n" + TrialHit(trialFollowup ? trialFollowup : reaction, victim, attacker);
        }
    }
}
