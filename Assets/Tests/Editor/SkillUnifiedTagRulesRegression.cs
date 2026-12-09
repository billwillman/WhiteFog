using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SoftKitty;
using SoftKitty.MasterCombatCore;
using Taco.Gameplay;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace SoftKitty.Tests
{
    [InitializeOnLoad]
    public static class SkillUnifiedTagRulesRegression
    {
        private const string MenuEditMode = "Tools/技能工作台/统一标签验证：快速核验 Tag 规则与底盘保护（EditMode）";
        private const string MenuFullSuite = "Tools/技能工作台/统一标签验证：运行四模块全链路回归（含 PlayMode）";
        private const string SessionPrefix = "SoftKitty.Tests.UnifiedTagRules.";

        private static IEnumerator playRoutine;
        private static string playFailure;
        private static int playAssertions;
        private static double playDeadline;
        private static int lastStepFrame = -1;

        static SkillUnifiedTagRulesRegression()
        {
            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
        }

        [MenuItem(MenuEditMode)]
        public static void RunEditModeFromMenu()
        {
            int passed = RunEditModeSuite();
            Debug.Log($"[SkillUnifiedTagRulesRegression] EditMode PASS ({passed} assertions, LegacyCoroutineLaunchCount={SkillPlayback.LegacyCoroutineLaunchCount})");
        }

        public static void RunEditModeFromCommandLine()
        {
            int passed = RunEditModeSuite();
            Debug.Log($"[SkillUnifiedTagRulesRegression] EditMode PASS ({passed} assertions, LegacyCoroutineLaunchCount={SkillPlayback.LegacyCoroutineLaunchCount})");
        }

        [MenuItem(MenuFullSuite)]
        public static void RunFullSuiteFromMenu()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("请先退出 Play 模式再启动四模块 Tag 全链路回归。");
                return;
            }
            int editPassed = RunEditModeSuite();
            SessionState.SetInt(SessionPrefix + "editAssertions", editPassed);
            SessionState.SetString(SessionPrefix + "prevScene", SceneManager.GetActiveScene().path);
            SessionState.SetBool(SessionPrefix + "batch", false);
            SessionState.SetBool(SessionPrefix + "active", true);
            EditorApplication.EnterPlaymode();
        }

        public static void RunFromCommandLine()
        {
            if (!Application.isBatchMode)
                throw new InvalidOperationException("Batch mode required.");

            string project = Path.GetDirectoryName(Path.GetFullPath(Application.dataPath));
            string tempRoot = Path.GetFullPath(Path.GetTempPath());
            if (project == null || !project.StartsWith(tempRoot, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("批量命令行回归请在 $env:TEMP 隔离镜像中执行。");

            int editPassed = RunEditModeSuite();
            var tempScenePath = "Assets/Resources/__UnifiedTagTestScene_" + Guid.NewGuid().ToString("N") + ".unity";
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            EditorSceneManager.SaveScene(scene, tempScenePath);
            EditorSceneManager.playModeStartScene = AssetDatabase.LoadAssetAtPath<SceneAsset>(tempScenePath);
            SessionState.SetString(SessionPrefix + "tempScene", tempScenePath);
            SessionState.SetInt(SessionPrefix + "editAssertions", editPassed);
            SessionState.SetBool(SessionPrefix + "batch", true);
            SessionState.SetBool(SessionPrefix + "active", true);
            EditorApplication.EnterPlaymode();
        }

        public static int RunEditModeSuite()
        {
            int assertions = 0;
            void Check(bool ok, string msg)
            {
                if (!ok) throw new InvalidOperationException("断言失败：" + msg);
                assertions++;
            }

            var paths = GameSkillPaths.Current;
            Check(paths != null, "已绑定工程 GameSkillPaths");
            var originalTags = paths.tags;
            var tempLibrary = GameplayTagData.CreateWithMccDefaults();

            var tagWeaponSword = tempLibrary.AddPath("Weapon.Sword");
            var tagWeaponHeavySword = tempLibrary.AddPath("Weapon.Sword.Heavy");
            var tagUnitBoss = tempLibrary.AddPath("Unit.Boss");
            var tagUnitBossElite = tempLibrary.AddPath("Unit.Boss.Elite");
            var tagStateSuperArmor = tempLibrary.AddPath("State.SuperArmor");
            var tagStateStun = tempLibrary.AddPath("State.Control.Stun");
            var tagStateCasting = tempLibrary.AddPath("State.Casting");
            var tagTraitAura = tempLibrary.AddPath("State.Trait.Aura");
            var tagAbilityAction = tempLibrary.AddPath("Ability.Action");
            var tagAbilityAttackNormal = tempLibrary.AddPath("Ability.Action.Attack.Normal");
            var tagAbilitySkillDash = tempLibrary.AddPath("Ability.Action.Skill.Dash");
            var tagAbilityBuffChannel = tempLibrary.AddPath("Ability.Action.Channel");
            var tagAbilityReactionLight = tempLibrary.AddPath("Ability.Action.Reaction.Light");

            var createdObjects = new List<Object> { tempLibrary };
            var previousBuffList = GameManager.OverTimeEffectData != null
                ? new List<OverTimeEffect>(GameManager.OverTimeEffectData.overTimeEffects)
                : null;

            paths.tags = tempLibrary;
            SkillTagRuntime.ResetAllForTesting();

            try
            {
                // 1. UI "?" Help Text Completeness Check
                Check(!string.IsNullOrWhiteSpace(SkillTagRulesGui.OverviewHelp), "总览 ? 说明非空");
                Check(!string.IsNullOrWhiteSpace(SkillTagRulesGui.AbilityTagsHelp), "AbilityTags ? 说明非空");
                Check(!string.IsNullOrWhiteSpace(SkillTagRulesGui.RequiredTagsHelp), "RequiredTags ? 说明非空");
                Check(!string.IsNullOrWhiteSpace(SkillTagRulesGui.BlockedByTagsHelp) &&
                      SkillTagRulesGui.BlockedByTagsHelp.Contains("BlockAbilitiesWithTag"), "BlockedByTags ? 说明包含与 BlockAbilitiesWithTag 的清晰对比");
                Check(!string.IsNullOrWhiteSpace(SkillTagRulesGui.BlockAbilitiesHelp) &&
                      SkillTagRulesGui.BlockAbilitiesHelp.Contains("BlockedByTags"), "BlockAbilitiesWithTag ? 说明包含与 BlockedByTags 的清晰对比");
                Check(!string.IsNullOrWhiteSpace(SkillTagRulesGui.CancelAbilitiesHelp), "CancelAbilitiesWithTag ? 说明非空");
                Check(!string.IsNullOrWhiteSpace(SkillTagRulesGui.ActiveTagsHelp), "ActiveTags ? 说明非空");
                Check(!string.IsNullOrWhiteSpace(SkillTagRulesGui.EquippedActiveTagsHelp), "EquippedActiveTags ? 说明非空");
                Check(!string.IsNullOrWhiteSpace(SkillTagRulesGui.ActiveCastDurationHelp), "ActiveCastDuration ? 说明非空");

                // 2. Baseline Entity.Tags Protection + Hierarchical RequiredTags / BlockedByTags
                var bossUnit = new Entity
                {
                    uid = "__tag_test_boss",
                    Tags = new List<string> { "hostile", "character", tagUnitBossElite.StorageKey, tagWeaponHeavySword.StorageKey }
                };

                var reqSwordRule = new SkillTagRuleSet { requiredTags = new List<string> { tagWeaponSword.Guid } };
                Check(SkillTagRuntime.CanActivate(bossUnit, reqSwordRule),
                    "持有子标签 Weapon.Sword.Heavy 满足父标签 RequiredTags=[Weapon.Sword]");

                var antiBossRule = new SkillTagRuleSet { blockedByTags = new List<string> { tagUnitBoss.Guid } };
                Check(!SkillTagRuntime.CanActivate(bossUnit, antiBossRule),
                    "持有子标签 Unit.Boss.Elite 命中父标签 BlockedByTags=[Unit.Boss]");

                var overlapRules = new SkillTagRuleSet
                {
                    activeTags = new List<string> { tagUnitBossElite.Guid, tagStateSuperArmor.Guid }
                };
                ulong leaseOverlap = SkillTagRuntime.EnsureBuffLease(bossUnit, 990001, overlapRules);
                Check(leaseOverlap != 0, "重叠固有标签租约创建成功");
                Check(bossUnit.Tags[0] == "hostile" && bossUnit.Tags[1] == "character", "0/1 号阵营与角色槽未偏移");
                Check(bossUnit.hasMatchingTag(tagStateSuperArmor.StorageKey), "临时霸体标签已赋予");
                SkillTagRuntime.EndLease(bossUnit, leaseOverlap);
                Check(bossUnit.Tags[0] == "hostile" && bossUnit.Tags[1] == "character", "释放后 0/1 号槽位保持原样");
                Check(bossUnit.hasMatchingTag(tagUnitBossElite.StorageKey), "释放同名 ActiveTag 绝不误删角色天生固有标签");
                Check(!bossUnit.hasMatchingTag(tagStateSuperArmor.StorageKey), "释放临时 ActiveTag 后干净移除");

                // Explicit SetUnitTag persistence while temporary lease is active
                ulong tempStunLease = SkillTagRuntime.EnsureBuffLease(bossUnit, 990002,
                    new SkillTagRuleSet { activeTags = new List<string> { tagStateStun.Guid } });
                Check(bossUnit.hasMatchingTag(tagStateStun.StorageKey), "临时眩晕标签生效");
                UnitGameplayTags.Set(bossUnit, tagStateStun.Guid, remove: false);
                SkillTagRuntime.EndLease(bossUnit, tempStunLease);
                Check(bossUnit.hasMatchingTag(tagStateStun.StorageKey), "节点显式 SetUnitTag(add) 后临时租约结束仍保留标签");
                UnitGameplayTags.Set(bossUnit, tagStateStun.Guid, remove: true);
                Check(!bossUnit.hasMatchingTag(tagStateStun.StorageKey), "节点显式 SetUnitTag(remove) 无活跃租约时正常移除");

                // 3. Buff Module (OverTimeEffect + Entity): Copy, Immunity, Stacking Single Lease, Dispel & Expiry, Block & Multi-Cancel
                var oteDb = GameManager.OverTimeEffectData;
                Check(oteDb != null, "OverTimeEffectData 已就绪");

                var stunBuff = new OverTimeEffect
                {
                    uid = "__test_buff_stun",
                    name = "测试眩晕",
                    duration = 1.5f,
                    layered = true,
                    maxLayer = 3,
                    canBeDispelled = true,
                    tagRules = new SkillTagRuleSet
                    {
                        abilityTags = new List<string> { tagAbilityBuffChannel.Guid },
                        blockedByTags = new List<string> { tagStateSuperArmor.Guid },
                        blockAbilitiesWithTag = new List<string> { tagAbilityAction.Guid },
                        activeTags = new List<string> { tagStateStun.Guid }
                    }
                };
                var copiedBuff = stunBuff.Copy();
                Check(copiedBuff.tagRules != null && copiedBuff.tagRules.activeTags.Contains(tagStateStun.Guid) &&
                      !ReferenceEquals(copiedBuff.tagRules, stunBuff.tagRules), "OverTimeEffect.Copy 深拷贝 tagRules");

                oteDb.overTimeEffects.Add(stunBuff);

                var heroEntity = new Entity
                {
                    uid = "__tag_test_hero",
                    Tags = new List<string> { "friendly", "character", tagWeaponHeavySword.StorageKey }
                };

                UnitGameplayTags.Set(heroEntity, tagStateSuperArmor.Guid, remove: false);
                Check(heroEntity.AddOverTimeEffect(stunBuff.uid, bossUnit) == null, "持有霸体标签时免疫眩晕 Buff");
                Check(!heroEntity.hasMatchingTag(tagStateStun.StorageKey), "免疫失败时未写入眩晕 ActiveTag");
                UnitGameplayTags.Set(heroEntity, tagStateSuperArmor.Guid, remove: true);

                Check(heroEntity.AddOverTimeEffect(stunBuff.uid, bossUnit) != null, "第 1 层眩晕挂载成功");
                Check(heroEntity.AddOverTimeEffect(stunBuff.uid, bossUnit)?.layer == 2, "第 2 层眩晕叠层成功（不自我封锁）");
                Check(heroEntity.hasMatchingTag(tagStateStun.StorageKey), "眩晕 Buff 赋予 State.Control.Stun");

                var dashRule = new SkillTagRuleSet { abilityTags = new List<string> { tagAbilitySkillDash.Guid } };
                Check(!SkillTagRuntime.CanActivate(heroEntity, dashRule),
                    "眩晕 Buff 的 BlockAbilitiesWithTag=[Ability.Action] 封锁子标签 Ability.Action.Skill.Dash");

                heroEntity.DispellOverTimeEffect(stunBuff.uid);
                Check(heroEntity.hasMatchingTag(tagStateStun.StorageKey), "驱散剩余 1 层时仍保留 ActiveTag");
                heroEntity.DispellOverTimeEffect(stunBuff.uid);
                Check(!heroEntity.hasMatchingTag(tagStateStun.StorageKey), "最后一层被驱散后自动回收 ActiveTag");
                Check(SkillTagRuntime.CanActivate(heroEntity, dashRule), "眩晕移除后解除对技能的封锁");

                // Natural expiry via UpdateOverTimeEffect
                Check(heroEntity.AddOverTimeEffect(stunBuff.uid, bossUnit) != null &&
                      heroEntity.hasMatchingTag(tagStateStun.StorageKey), "再次施加眩晕测试自然到期");
                heroEntity.UpdateOverTimeEffect(2.0f);
                Check(!heroEntity.hasMatchingTag(tagStateStun.StorageKey), "Buff 自然到期后自动回收 ActiveTag");

                // 4. Cross-Module RefCount + Multi-Instance CancelAbilitiesWithTag (verifying no premature break!)
                Check(heroEntity.AddOverTimeEffect(stunBuff.uid, bossUnit) != null, "挂载 Buff 实例 #1");
                ulong hitLease = SkillTagRuntime.BeginHitReactionLease(
                    heroEntity, 7701UL,
                    new SkillTagRuleSet { abilityTags = new List<string> { tagAbilityReactionLight.Guid } },
                    tagStateStun.Guid);
                ulong passiveEquipLease = SkillTagRuntime.BeginPassiveEquipLease(
                    heroEntity, 8801UL, new List<string> { tagTraitAura.Guid });
                Check(hitLease != 0 && passiveEquipLease != 0, "受击与被动装备租约创建成功");

                // End HitReaction lease -> stunBuff still active, so State.Control.Stun stays!
                SkillTagRuntime.EndLease(heroEntity, hitLease);
                Check(heroEntity.hasMatchingTag(tagStateStun.StorageKey),
                    "跨模块共享 ActiveTag 引用计数：受击释放但 Buff 仍在时保留标签");

                // Re-add HitReaction lease + PassiveRun lease -> 3 cancellable leases under Ability.Action, plus 1 PassiveEquip lease (must NOT be cancelled!)
                ulong hitLease2 = SkillTagRuntime.BeginHitReactionLease(
                    heroEntity, 7702UL,
                    new SkillTagRuleSet
                    {
                        abilityTags = new List<string> { tagAbilityReactionLight.Guid },
                        activeTags = new List<string> { tagStateCasting.Guid }
                    },
                    null);
                ulong passiveRunLease = SkillTagRuntime.BeginPassiveRunLease(
                    heroEntity, 8802UL,
                    new SkillTagRuleSet { abilityTags = new List<string> { tagAbilityAttackNormal.Guid } });
                Check(hitLease2 != 0 && passiveRunLease != 0, "并发受击与被动触发租约就绪");

                int cancelled = SkillTagRuntime.CancelMatching(heroEntity, new SkillTagRuleSet
                {
                    cancelAbilitiesWithTag = new List<string> { tagAbilityAction.Guid }
                });
                Check(cancelled == 3, $"CancelAbilitiesWithTag 一次性全量取消所有匹配实例（期望 3，实际 {cancelled}）");
                Check(!heroEntity.hasMatchingTag(tagStateStun.StorageKey) &&
                      !heroEntity.hasMatchingTag(tagStateCasting.StorageKey), "所有被取消实例的 ActiveTags 全部归零移除");
                Check(heroEntity.hasMatchingTag(tagTraitAura.StorageKey), "CancelAbilitiesWithTag 不误卸载被动装备常驻标签");
                SkillTagRuntime.EndPassiveEquipLease(heroEntity, 8801UL);
                Check(!heroEntity.hasMatchingTag(tagTraitAura.StorageKey), "卸载被动后常驻标签移除");
                Check(heroEntity.Tags[0] == "friendly" && heroEntity.Tags[1] == "character" &&
                      heroEntity.hasMatchingTag(tagWeaponHeavySword.StorageKey), "全部测试后固有 Entity.Tags 100% 完好");

                // 5. ActiveSkill Cast Duration excludes detached Projectile post-hit delays
                var castSkill = ScriptableObject.CreateInstance<OriginalSkillGraph>();
                createdObjects.Add(castSkill);
                castSkill.castSeconds = 0.30f;
                castSkill.RootSet = SkillWorkbench.CreateSkillRoot(0, false);
                var projAction = SkillWorkbench.AddConfiguredAction(castSkill.RootSet, "Projectile", 0, 0.12f);
                var postHitAction = new Action { Uid = "NodeAfterHit", ClassName = "Flash", WaitTime = 4.0f, Type = ActionType.Only_Once };
                postHitAction.Reset();
                if (projAction.outputPort.Count == 0) projAction.outputPort.Add(new PortSetting());
                projAction.outputPort[0].uid.Add("NodeAfterHit#0");
                castSkill.RootSet.Actions.Add(postHitAction);
                Check(Mathf.Approximately(castSkill.ComputeAutoCastDuration(), 0.30f),
                    "主动技能自动激活时长忽略脱手投射物命中后分支");

                // 6. Existing project assets backward-compatibility read check (zero mutation!)
                var sampleSkillGuid = GameSkillPaths.FindContent("t:OriginalSkillGraph").FirstOrDefault();
                if (!string.IsNullOrEmpty(sampleSkillGuid))
                {
                    var sampleSkill = AssetDatabase.LoadAssetAtPath<OriginalSkillGraph>(AssetDatabase.GUIDToAssetPath(sampleSkillGuid));
                    Check(sampleSkill != null && sampleSkill.tagRules != null, "既有主动技能资产加载并兼容默认 tagRules");
                }
                var samplePassiveGuid = GameSkillPaths.FindContent("t:PassiveSkillGraph").FirstOrDefault();
                if (!string.IsNullOrEmpty(samplePassiveGuid))
                {
                    var samplePassive = AssetDatabase.LoadAssetAtPath<PassiveSkillGraph>(AssetDatabase.GUIDToAssetPath(samplePassiveGuid));
                    Check(samplePassive != null && samplePassive.tagRules != null && samplePassive.entry?.equippedActiveTags != null,
                        "既有被动技能资产加载并兼容默认 tagRules / equippedActiveTags");
                }
                var sampleReactionGuid = GameSkillPaths.FindContent("t:HitReactionGraph").FirstOrDefault();
                if (!string.IsNullOrEmpty(sampleReactionGuid))
                {
                    var sampleReaction = AssetDatabase.LoadAssetAtPath<HitReactionGraph>(AssetDatabase.GUIDToAssetPath(sampleReactionGuid));
                    Check(sampleReaction != null && sampleReaction.tagRules != null,
                        "既有受击图资产加载并兼容默认 tagRules");
                }

                return assertions;
            }
            finally
            {
                SkillTagRuntime.ResetAllForTesting();
                if (previousBuffList != null && GameManager.OverTimeEffectData != null)
                    GameManager.OverTimeEffectData.overTimeEffects = previousBuffList;
                paths.tags = originalTags;
                for (int i = 0; i < createdObjects.Count; i++)
                    if (createdObjects[i]) Object.DestroyImmediate(createdObjects[i]);
            }
        }

        private static void OnPlayModeStateChanged(PlayModeStateChange state)
        {
            if (!SessionState.GetBool(SessionPrefix + "active", false)) return;
            if (state == PlayModeStateChange.EnteredPlayMode)
            {
                playFailure = null;
                playAssertions = SessionState.GetInt(SessionPrefix + "editAssertions", 0);
                playDeadline = EditorApplication.timeSinceStartup + 25d;
                lastStepFrame = -1;
                playRoutine = RunPlayModeChecks();
                EditorApplication.update += DrivePlayMode;
            }
            else if (state == PlayModeStateChange.EnteredEditMode)
            {
                SessionState.SetBool(SessionPrefix + "active", false);
                bool batch = SessionState.GetBool(SessionPrefix + "batch", false);
                string tempScene = SessionState.GetString(SessionPrefix + "tempScene", "");
                if (!string.IsNullOrEmpty(tempScene))
                {
                    EditorSceneManager.playModeStartScene = null;
                    AssetDatabase.DeleteAsset(tempScene);
                    SessionState.EraseString(SessionPrefix + "tempScene");
                }
                if (!string.IsNullOrEmpty(playFailure))
                {
                    Debug.LogError("[SkillUnifiedTagRulesRegression] FAIL: " + playFailure);
                    if (batch) EditorApplication.Exit(1);
                }
                else
                {
                    Debug.Log($"[SkillUnifiedTagRulesRegression] FULL SUITE PASS ({playAssertions} assertions, LegacyCoroutineLaunchCount={SkillPlayback.LegacyCoroutineLaunchCount})");
                    if (batch) EditorApplication.Exit(0);
                }
            }
        }

        private static void DrivePlayMode()
        {
            if (Time.frameCount == lastStepFrame) return;
            lastStepFrame = Time.frameCount;
            try
            {
                if (EditorApplication.timeSinceStartup > playDeadline)
                    throw new TimeoutException("统一标签 PlayMode 回归超时。");
                if (playRoutine != null && playRoutine.MoveNext()) return;
            }
            catch (Exception ex)
            {
                playFailure = ex.ToString();
            }
            EditorApplication.update -= DrivePlayMode;
            playRoutine = null;
            EditorApplication.isPlaying = false;
        }

        private static IEnumerator RunPlayModeChecks()
        {
            void Check(bool ok, string msg)
            {
                if (!ok) throw new InvalidOperationException("PlayMode 断言失败：" + msg);
                playAssertions++;
            }

            SkillPreviewResources.EnsureInitialized();
            while (SkillPreviewResources.IsLoading) yield return null;

            GameManager.EntityManagerData.RuntimeInit();
            var seed = GameManager.EntityManagerData.EntityData.EntityList
                .Select(e => GameManager.GetEntity(e.uid))
                .FirstOrDefault(e => e != null && e.GetAttributeData("hp") != null && e.GetAttributeData("chp") != null);
            Check(seed != null, "找到有效 MCC 实体模板");

            bool prevMulti = seed.MultipleInstances;
            seed.MultipleInstances = true;

            var paths = GameSkillPaths.Current;
            var originalTags = paths.tags;
            var tempLibrary = GameplayTagData.CreateWithMccDefaults();
            var tagSword = tempLibrary.AddPath("Weapon.Sword");
            var tagCasting = tempLibrary.AddPath("State.Casting");
            var tagStun = tempLibrary.AddPath("State.Control.Stun");
            var tagAura = tempLibrary.AddPath("State.Trait.Aura");
            var tagAbilityAttack = tempLibrary.AddPath("Ability.Attack");
            var tagAbilitySkill = tempLibrary.AddPath("Ability.Skill");
            paths.tags = tempLibrary;

            int baselineLegacyCoroutines = SkillPlayback.LegacyCoroutineLaunchCount;
            var battleScene = SceneManager.CreateScene("UnifiedTagPlayBattle", new CreateSceneParameters(LocalPhysicsMode.Physics3D));
            var prevScene = SceneManager.GetActiveScene();
            SceneManager.SetActiveScene(battleScene);

            var transients = new List<Object> { tempLibrary };
            EntityComponent SpawnActor(string label, float z)
            {
                var go = new GameObject(label);
                go.SetActive(false);
                SceneManager.MoveGameObjectToScene(go, battleScene);
                var anim = go.AddComponent<Animator>();
                anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                var actor = go.AddComponent<EntityComponent>();
                actor.uid = seed.uid;
                go.AddComponent<BoxCollider>();
                go.AddComponent<DamageReciever>();
                go.SetActive(true);
                actor.SetPosition(Vector3.forward * z, false);
                actor.mData.SetAttributeValue("chp", Mathf.Max(100f, actor.mData.GetAttributeFloat("hp")));
                return actor;
            }

            EntityComponent hero = null, foe = null;
            try
            {
                hero = SpawnActor("TagHero", 0f);
                foe = SpawnActor("TagFoe", 3f);
                string initialSlot0 = hero.mData.Tags.Count > 0 ? hero.mData.Tags[0] : null;

                // 1. ActiveSkill blocked when missing RequiredTag (Weapon.Sword), then succeeds once granted by Passive EquippedActiveTags!
                var activeSkill = ScriptableObject.CreateInstance<OriginalSkillGraph>();
                transients.Add(activeSkill);
                activeSkill.name = "PlaySlash";
                activeSkill.castWithoutTarget = true;
                activeSkill.overrideActiveDuration = true;
                activeSkill.manualActiveDuration = 0.15f;
                activeSkill.RootSet = SkillWorkbench.CreateSkillRoot(0, false);
                activeSkill.tagRules = new SkillTagRuleSet
                {
                    abilityTags = new List<string> { tagAbilityAttack.Guid },
                    requiredTags = new List<string> { tagSword.Guid },
                    blockAbilitiesWithTag = new List<string> { tagAbilitySkill.Guid },
                    activeTags = new List<string> { tagCasting.Guid }
                };

                var castGo = new GameObject("PlayCastHost");
                SceneManager.MoveGameObjectToScene(castGo, battleScene);
                var cd = castGo.AddComponent<CombatDamage>();
                cd.mGraph = activeSkill;
                cd.Init();

                var castTargets = SkillCastTargets.Direct(activeSkill, hero.mData, foe.mData);
                Check(!cd.TryCastSkill(castTargets), "缺少 Weapon.Sword 时主动技能无法启动");
                Check(!hero.mData.hasMatchingTag(tagCasting.StorageKey), "未启动时不赋予 State.Casting");

                // Equip passive that grants Weapon.Sword + State.Trait.Aura via EquippedActiveTags
                var passive = ScriptableObject.CreateInstance<PassiveSkillGraph>();
                transients.Add(passive);
                passive.name = "SwordMastery";
                passive.RootSet = SkillWorkbench.CreateSkillRoot(0, false);
                passive.entry.eventType = PassiveTriggerEvent.OnSkillCast;
                passive.entry.equippedActiveTags = new List<string> { tagSword.Guid, tagAura.Guid };
                ulong pSlot = PassiveSkillRunner.Equip(hero.mData.RuntimeId, passive, 1);
                Check(pSlot != 0 && hero.mData.hasMatchingTag(tagSword.StorageKey), "装备被动赋予 Weapon.Sword");

                // Now ActiveSkill starts, grants State.Casting, and blocks Ability.Skill during 0.15s!
                Check(cd.TryCastSkill(castTargets), "获得 Weapon.Sword 后主动技能成功启动");
                Check(hero.mData.hasMatchingTag(tagCasting.StorageKey), "施法期间持有 State.Casting");
                Check(!SkillTagRuntime.CanActivate(hero.mData, new SkillTagRuleSet
                {
                    abilityTags = new List<string> { tagAbilitySkill.Guid }
                }), "施法期间 BlockAbilitiesWithTag 拦截 Ability.Skill");

                // Wait for 0.15s cast duration to finish via SkillScheduler (zero coroutines!)
                double waitUntil = CombatClock.Now() + 0.25d;
                while (CombatClock.Now() < waitUntil && hero.mData.hasMatchingTag(tagCasting.StorageKey))
                    yield return null;

                Check(!hero.mData.hasMatchingTag(tagCasting.StorageKey), "施法激活期结束后 SkillScheduler 自动释放 State.Casting");
                Check(SkillTagRuntime.CanActivate(hero.mData, new SkillTagRuleSet
                {
                    abilityTags = new List<string> { tagAbilitySkill.Guid }
                }), "施法结束后自动解除 BlockAbilitiesWithTag");

                // HitReaction with CancelAbilitiesWithTag cancels a newly started longer ActiveSkill cast!
                activeSkill.manualActiveDuration = 2.0f;
                Check(cd.TryCastSkill(castTargets) && hero.mData.hasMatchingTag(tagCasting.StorageKey), "再次启动长施法");

                var hitGraph = ScriptableObject.CreateInstance<HitReactionGraph>();
                transients.Add(hitGraph);
                hitGraph.name = "PlayHitCancel";
                hitGraph.RootSet = SkillWorkbench.CreateSkillRoot(0, false);
                hitGraph.entry.overrideDuration = true;
                hitGraph.entry.manualDuration = 0.10f;
                hitGraph.tagRules = new SkillTagRuleSet
                {
                    cancelAbilitiesWithTag = new List<string> { tagAbilityAttack.Guid },
                    activeTags = new List<string> { tagStun.Guid }
                };
                var hitCtx = new HitReactionContext
                {
                    VictimRuntimeId = hero.mData.RuntimeId,
                    AttackerRuntimeId = foe.mData.RuntimeId,
                    HitDirection = -hero.transform.forward,
                    HitPoint = hero.transform.position,
                    DamageAmount = 5f,
                    CombatEventSeed = 42,
                    HitSegment = 1,
                    SourceCastVersion = 1
                };
                Check(HitReactionRunner.TryStart(hitGraph, in hitCtx, out ulong runId) && runId != 0, "受击图启动成功");
                Check(!hero.mData.hasMatchingTag(tagCasting.StorageKey), "受击图 CancelAbilitiesWithTag 瞬间打断主动技能并回收 State.Casting");
                Check(hero.mData.hasMatchingTag(tagStun.StorageKey), "受击期间赋予 State.Control.Stun");

                double hitEnd = CombatClock.Now() + 0.22d;
                while (CombatClock.Now() < hitEnd && hero.mData.hasMatchingTag(tagStun.StorageKey))
                    yield return null;
                Check(!hero.mData.hasMatchingTag(tagStun.StorageKey), "受击自然结束后自动回收 State.Control.Stun");

                PassiveSkillRunner.Unequip(hero.mData.RuntimeId, pSlot);
                Check(!hero.mData.hasMatchingTag(tagSword.StorageKey) && !hero.mData.hasMatchingTag(tagAura.StorageKey),
                    "卸载被动后常驻标签全部回收");
                if (initialSlot0 != null)
                    Check(hero.mData.Tags.Count > 0 && hero.mData.Tags[0] == initialSlot0, "全链路结束后 0 号阵营槽完好");

                Check(SkillPlayback.LegacyCoroutineLaunchCount == baselineLegacyCoroutines,
                    "PlayMode 全链路零新增 LegacyCoroutine");
            }
            finally
            {
                HitReactionRunner.ClearAll();
                if (hero && hero.mData != null) PassiveSkillRunner.ClearEquipped(hero.mData.RuntimeId);
                if (foe && foe.mData != null) PassiveSkillRunner.ClearEquipped(foe.mData.RuntimeId);
                SkillScheduler.ClearScene(battleScene);
                SkillTagRuntime.ResetAllForTesting();
                seed.MultipleInstances = prevMulti;
                paths.tags = originalTags;
                if (prevScene.IsValid()) SceneManager.SetActiveScene(prevScene);
                if (battleScene.IsValid()) SceneManager.UnloadSceneAsync(battleScene);
                for (int i = 0; i < transients.Count; i++)
                    if (transients[i]) Object.DestroyImmediate(transients[i]);
            }
        }
    }
}
