using System;
using System.Linq;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SoftKitty
{
    public partial class SkillWorkbench
    {
        private const string DemoPath = "Assets/CombatFramework/MCC/MasterCombatCore/Demo/Scenes/DemoScene.unity";
        private static string StagePath => GameSkillPaths.PathOf(GameSkillPaths.Current?.previewScene);
        private const float PortraitAspect = 9f / 16f;
        private static Vector3 StageCenter => GameSkillPaths.Current?.previewCenter ?? Vector3.zero;
        private const string PreviousStart = "SoftKitty.Workbench.PreviousPlayStart";
        private const string OwnsStart = "SoftKitty.Workbench.OwnsPlayStart";
        private Camera monitorCamera;
        private RenderTexture monitor;
        [SerializeField] private bool showGamePreview;
        [SerializeField] private GraphObject comboLeadSkill;
        [SerializeField] private float comboChainDelay = 0.80f;
        private bool comboFollowupPending;
        private float comboFollowupAtTime;
        private GraphObject pendingInitialCastOverride;

        private static bool HasBlendedClipMotion(GraphObject skill)
        {
            if (!skill || skill is HitReactionGraph or PassiveSkillGraph || skill.RootSet?.Actions == null)
                return false;
            var original = skill as OriginalSkillGraph;
            foreach (var action in skill.RootSet.Actions)
            {
                if (!SkillMotion.UsesBinding(action)) continue;
                var motion = SkillMotion.For(action, original);
                if (motion.source == SkillMotion.Source.AnimationClip && motion.enableClipBlend)
                    return true;
            }
            return false;
        }

        private void DrawComboPreviewBox(bool inStage)
        {
            if (!HasBlendedClipMotion(graph))
                return;

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField("连招换招预演（3B 交叉融合）", EditorStyles.boldLabel);
                passivePreviewChoices ??= GameSkillPaths.FindSkills("t:GraphObject").Select(AssetDatabase.GUIDToAssetPath)
                    .Select(AssetDatabase.LoadAssetAtPath<GraphObject>).Where(SkillPassiveField.IsActiveSkill).OrderBy(g => g.name).ToArray();
                int leadIndex = comboLeadSkill ? System.Array.IndexOf(passivePreviewChoices, comboLeadSkill) + 1 : 0;
                if (leadIndex < 0) leadIndex = 0;
                var leadLabels = passivePreviewChoices.Select(g => g.name).Prepend("本技能自身连发（" + graph.name + "）").ToArray();
                int nextLead = SkillFieldHelp.Popup("前置起手技能", leadIndex, leadLabels,
                    "先施放前置起手技能，经过下方的换招介入时刻后，不重置角色 Animator 直接衔接施放当前技能，用于可视化调校「换招融合时长」。");
                comboLeadSkill = nextLead <= 0 ? null : passivePreviewChoices[nextLead - 1];

                comboChainDelay = SkillFieldHelp.Slider("换招介入时刻（秒）", comboChainDelay, 0.05f, 3.0f,
                    "从前置起手技能开播起经过多少秒后直接插播当前技能，复现固定帧位的 3B 双槽换招混合。");

                using (new EditorGUI.DisabledScope(demoQueued || EditorApplication.isPaused || (Application.isPlaying && !inStage) ||
                    TrialTemplate(false) == null || TrialTemplate(true) == null))
                {
                    var lead = comboLeadSkill ? comboLeadSkill : graph;
                    if (GUILayout.Button($"试放连招衔接（{lead.name} → {comboChainDelay:0.00}s → {graph.name}）"))
                        QueueComboPreview(lead);
                }

                if (inStage && Application.isPlaying && !EditorApplication.isPaused && lastCaster)
                {
                    if (GUILayout.Button("趁当前动作未完立即续放本招（不重置姿态）"))
                    {
                        comboFollowupPending = false;
                        TriggerFollowupWithoutReset();
                    }
                    var clipPlayer = lastCaster.SkillAnimator ? lastCaster.SkillAnimator.GetComponent<SkillClipPlayer>() : null;
                    if (clipPlayer && clipPlayer.enabled)
                    {
                        string phaseText = clipPlayer.IsLoadingClip ? "异步加载中"
                            : clipPlayer.IsFadingOut ? "切回基底中"
                            : clipPlayer.OutgoingClipCount > 0 ? $"换招交叉混合中（旧槽 {clipPlayer.OutgoingClipCount}）"
                            : clipPlayer.HasOverlayClip ? "正片播放中"
                            : clipPlayer.IsLoadingBaseClip ? "基底异步加载中"
                            : clipPlayer.HasBaseController ? "基底状态后台播放中"
                            : clipPlayer.HasBaseClip ? "基底片段常驻中"
                            : "过渡中";
                        string extraBase = clipPlayer.HasBaseController
                            ? $" · 基底进度 {clipPlayer.BaseStateInfo.normalizedTime:0.00} · 基底权 {clipPlayer.OutputWeight * clipPlayer.BaseRootWeight:0.00}"
                            : clipPlayer.HasBaseClip && clipPlayer.HasOverlayClip
                            ? $" · 基底权 {clipPlayer.BaseRootWeight:0.00}"
                            : "";
                        EditorGUILayout.LabelField("实时动作层",
                            $"{phaseText} · 输出权重 {clipPlayer.OutputWeight:0.00}{extraBase} · 片段时刻 {(clipPlayer.HasOverlayClip ? clipPlayer.CurrentTime : clipPlayer.BaseCurrentTime):0.00}s",
                            EditorStyles.miniLabel);
                    }
                }
            }
        }

        private void QueueComboPreview(GraphObject leadSkill)
        {
            if (!leadSkill || !graph || demoQueued) return;
            if (!ValidatePreviewLevel(leadSkill, ResolveMinimumPreviewLevel(leadSkill, demoSkillLevel), out demoResult)) return;
            if (!ValidatePreviewLevel(graph, demoSkillLevel, out demoResult)) return;
            pendingInitialCastOverride = leadSkill;
            comboFollowupPending = true;
            QueueDemoPreview();
        }

        private void TriggerFollowupWithoutReset()
        {
            if (!lastCaster || !graph) return;
            SkillCooldownService.ModifyCooldown(
                GameSkillPaths.Current?.cooldownCatalog,
                lastCaster.mData,
                new SkillCooldownModifySettings
                {
                    scope = SkillCooldownModifySettings.Scope.AllCoolingSkills,
                    mode = SkillCooldownModifySettings.Mode.ResetCooldown
                },
                0f,
                default);
            var target = graph.castWithoutTarget ? quickOpponent : lastReceiver;
            if (target && target.GetAttributeFloat("chp") < 10f)
                target.SetAttributeValue("chp", Mathf.Max(50f, healthBefore));
            CastPreviewActors(lastCaster, lastReceiver, out demoResult);
            Repaint();
        }
        private Camera stageCamera;
        private Rect savedStageRect;
        private RenderTexture savedStageTarget;
        private bool savedStageEnabled;
        private static bool InPreviewStage => !string.IsNullOrEmpty(StagePath) && SceneManager.GetActiveScene().path == StagePath;

        [InitializeOnLoadMethod]
        private static void RegisterPreviewSceneRestore()
        {
            EditorApplication.playModeStateChanged -= RestorePreviewStart;
            EditorApplication.playModeStateChanged += RestorePreviewStart;
        }

        private static void RestorePreviewStart(PlayModeStateChange change)
        {
            if ((change != PlayModeStateChange.EnteredPlayMode && change != PlayModeStateChange.EnteredEditMode) ||
                !SessionState.GetBool(OwnsStart, false)) return;
            if (EditorSceneManager.playModeStartScene && AssetDatabase.GetAssetPath(EditorSceneManager.playModeStartScene) == StagePath)
            {
                string path = SessionState.GetString(PreviousStart, "");
                EditorSceneManager.playModeStartScene = string.IsNullOrEmpty(path) ? null : AssetDatabase.LoadAssetAtPath<SceneAsset>(path);
            }
            SessionState.EraseBool(OwnsStart);
            SessionState.EraseString(PreviousStart);
        }

        private void OnPreviewSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (demoQueued && scene.path == StagePath && Camera.main)
                SetStageOutput(Camera.main);
        }

        private void EnsureMonitorTexture()
        {
            if (!monitor)
                monitor = new RenderTexture(540, 960, 24) { name = "技能工作台 Preview", hideFlags = HideFlags.DontSave };
        }

        private void SetStageOutput(Camera cam)
        {
            if (!stageCamera)
            {
                stageCamera = cam;
                savedStageRect = cam.rect;
                savedStageTarget = cam.targetTexture;
                savedStageEnabled = cam.enabled;
            }
            EnsureMonitorTexture();
            cam.enabled = true;
            if (showGamePreview)
            {
                cam.targetTexture = savedStageTarget;
                float screenAspect = (float)Screen.width / Mathf.Max(1, Screen.height);
                float w = Mathf.Min(1, PortraitAspect / screenAspect), h = Mathf.Min(1, screenAspect / PortraitAspect);
                cam.rect = new Rect((1-w)*.5f, (1-h)*.5f, w, h);
            }
            else
            {
                if (monitorCamera) monitorCamera.enabled = false;
                cam.targetTexture = monitor;
                cam.rect = new Rect(0, 0, 1, 1);
            }
        }

        private void RestoreStageOutput()
        {
            if (stageCamera)
            {
                stageCamera.targetTexture = savedStageTarget;
                stageCamera.rect = savedStageRect;
                stageCamera.enabled = savedStageEnabled;
            }
            stageCamera = null;
            savedStageTarget = null;
        }

        private void FrameStageCamera()
        {
            var cam = stageCamera ? stageCamera : Camera.main;
            if (!cam) return;
            SetStageOutput(cam);
            cam.transform.rotation = Quaternion.Euler(38, 0, 0);
            cam.transform.position = StageCenter + Vector3.up * 1.05f - cam.transform.forward * 16;
            float size = Mathf.Max(TrialEnemyModel() ? 5.9f : 3.75f, demoRange * .32f + 2.3f);
            SkillPreviewResources.SetDefaultCameraSize(cam, size, syncPose: true);
        }

        private void DrawStageCamera(EntityComponent from = null, EntityComponent to = null)
        {
            var cam = stageCamera ? stageCamera : Camera.main;
            if (!cam && !from) return;
            if (!from && InPreviewStage)
            {
                SetStageOutput(cam);
                if (!showGamePreview)
                {
                    DrawMonitorTexture();
                    return;
                }
            }
            EnsureMonitorTexture();
            if (!monitorCamera)
            {
                monitorCamera = new GameObject("工作台预览镜头").AddComponent<Camera>();
                if (cam) monitorCamera.CopyFrom(cam);
                if (cam && cam.TryGetComponent<OriginalSkillPreviewLight>(out var stageLight)) stageLight.monitorCamera = monitorCamera;
                monitorCamera.targetTexture = monitor;
                monitorCamera.rect = new Rect(0, 0, 1, 1);
            }
            monitorCamera.enabled = true;
            monitorCamera.orthographic = true;
            if (from && to)
            {
                Vector3 delta = to.transform.position - from.transform.position;
                Vector3 forward = Vector3.ProjectOnPlane(delta, Vector3.up).normalized;
                if (forward.sqrMagnitude < .01f) forward = Vector3.forward;
                Vector3 center = (from.transform.position + to.transform.position) * .5f + Vector3.up;
                monitorCamera.transform.position = center - forward * 12 + Vector3.up * 9.4f;
                monitorCamera.transform.LookAt(center);
                monitorCamera.orthographicSize = Mathf.Max(3.05f, delta.magnitude * .32f + 1.45f, Mathf.Abs(delta.y) * .5f + 2);
            }
            else
            {
                monitorCamera.transform.SetPositionAndRotation(cam.transform.position, cam.transform.rotation);
                monitorCamera.orthographicSize = cam.orthographicSize;
            }
            DrawMonitorTexture();
        }

        private void DrawMonitorTexture()
        {
            float height = Mathf.Clamp(position.height - 315f, 225, 850);
            var row = GUILayoutUtility.GetRect(1, height, GUILayout.ExpandWidth(true));
            float width = Mathf.Min(row.width, height * PortraitAspect);
            var rect = new Rect(row.center.x - width * .5f, row.y, width, width / PortraitAspect);
            if (Event.current.type == EventType.Repaint) EditorGUI.DrawPreviewTexture(rect, monitor, null, ScaleMode.ScaleToFit);
        }

        private void ReleasePreviewCamera()
        {
            RestoreStageOutput();
            if (monitorCamera) { monitorCamera.targetTexture = null; DestroyImmediate(monitorCamera.gameObject); }
            if (monitor) { monitor.Release(); DestroyImmediate(monitor); }
        }
        [SerializeField] private bool demoQueued;
        [SerializeField] private float demoRange = 8f;
        [SerializeField] private int demoSkillLevel = 1;
        [SerializeField] private List<SkillDynamicVariableOverride> previewSkillVariables = new List<SkillDynamicVariableOverride>();
        [SerializeField] private float previewHitDamage = 10f;

        [SerializeField] private SkillDamageReport previewDamageReport;

        private List<(int index, string target, float loss, float shield)> measuredHits;
        private string measuredCaster;
        [SerializeField] private GraphObject timelineTrialSkill;
        [SerializeField] private SkillCastTrace timelineTrial;
        [SerializeField] private string trialContext;
        [SerializeField] private bool previewEmpty;
        [SerializeField] private bool previewTargetPair = true;
        [SerializeField] private bool previewAllyPartner;
        private EntityComponent quickSecondTarget, quickAllyPartner, quickOpponent;
        [SerializeField] private List<EntityComponent> sceneExtraTargets = new List<EntityComponent>();

        private static bool UsesOtherAllyPool(GraphObject skill)
        {
            if (!skill) return false;
            if (skill.CastSelection?.EffectivePool == SkillTargetSelection.CandidatePool.SceneAlliesExcludeSelf) return true;
            if (skill.RootSet?.Actions == null) return false;
            foreach (var action in skill.RootSet.Actions)
            {
                if (action == null) continue;
                if (action.EffectiveSelection?.EffectivePool == SkillTargetSelection.CandidatePool.SceneAlliesExcludeSelf) return true;
                if (action.ActiveAimRule?.settings?.EffectivePool == SkillTargetSelection.CandidatePool.SceneAlliesExcludeSelf) return true;
                if (action.aimConditions != null && action.aimConditions.Any(c => c.useAsset &&
                    c.asset?.settings?.EffectivePool == SkillTargetSelection.CandidatePool.SceneAlliesExcludeSelf)) return true;
            }
            return false;
        }

        private static bool HasUnwiredHit(GraphObject skill) => skill.RootSet.Actions.Any(a =>
            (SkillProjectile.IsLaunch(a) || a.ClassName == "OriginalSkillVisual" && a.IntValues.FirstOrDefault() == 6 &&
             OriginalSkillVisualAction.EffectFor(a, skill as OriginalSkillGraph)?.triggerHit == true) &&
            (a.outputPort.Count == 0 || a.outputPort[0].uid.Count == 0));

        private void DrawPreviewHitDamage()
        {
            var segments = graph.RootSet.Actions.Where(a => a.ClassName == "FormulaImpact" && a.calculation?.independentSegment == true)
                .Select(a => a.calculation).OrderBy(c => c.logicIndex).ToArray();
            if (segments.Length > 0)
            {
                bool matches = false;
                if (graph is OriginalSkillGraph original)
                {
                    previewDamageReport = (SkillDamageReport)SkillFieldHelp.ObjectField("对照战报（可选）", previewDamageReport,
                        typeof(SkillDamageReport), false, "选择与当前技能及施放者匹配的战报，按逻辑段对照本次实算扣血、耗盾和战报记录。");
                    matches = previewDamageReport &&
                        previewDamageReport.skillId == original.sourceId && (measuredCaster == null || measuredCaster == previewDamageReport.casterId);
                    if (previewDamageReport && !matches) EditorGUILayout.HelpBox("所选战报与当前技能或施放者不符，试放继续使用技能公式。", MessageType.Warning);
                }
                foreach (var c in segments)
                {
                    var seen = measuredHits?.Where(h => h.index == c.logicIndex);
                    var rows = matches ? previewDamageReport.entries?.Where(e => e.logicIndex == c.logicIndex) : null;
                    string label = "逻辑段 " + c.logicIndex;
                    string actual = seen == null ? "" : string.Join("，", seen.Select(h => h.target + " 扣血 " + h.loss.ToString("G6") + " / 耗盾 " + h.shield.ToString("G6")));
                    EditorGUILayout.LabelField(label, actual.Length > 0 ? actual : "尚无实算命中", EditorStyles.wordWrappedMiniLabel);
                    if (matches)
                    {
                        string expected = rows == null ? "" : string.Join("，", rows.Select(e =>
                            e.targetId + " 扣血 " + (e.healthBefore - e.healthAfter) + " / 耗盾 " + e.shieldSpent));
                        EditorGUILayout.LabelField("战报对照", expected.Length > 0 ? expected : "本段无记录", EditorStyles.wordWrappedMiniLabel);
                    }
                }
            }
            if (HasUnwiredHit(graph)) DrawPreviewDamageInput();
        }

        private void DrawPreviewDamageInput()
        {
            previewHitDamage = Mathf.Max(0, SkillFieldHelp.FloatField("每段预览来伤", previewHitDamage, "仅用于工作台试放。投射物命中口有连线时执行连线；设为 0 可关闭预览回调的扣血。"));
        }
        [SerializeField] private int previewDirection;
        [SerializeField] private int previewMode;
        private Vector2 previewScroll;
        private static readonly string[] PreviewModes = { "快速试放", "当前场景试放" };
        private float healthBefore;
        private string activeFriendlyModelPath;
        private const string EnemyModelSlot = "原作怪物模型";

        private static string PreviewActorName(EntityComponent actor)
        {
            if (!actor) return "";
            var model = actor.ActiveModelInstance ? actor.ActiveModelInstance.transform : actor.transform.Find(EnemyModelSlot);
            if (!model || !model.gameObject.activeInHierarchy)
                return actor.name;
            var anim = model.GetComponentInChildren<Animator>();
            var ctrl = anim ? anim.runtimeAnimatorController : null;
            if (ctrl) return ctrl.name;
            return actor.ActiveModelInstance ? actor.ActiveModelInstance.name.Replace("(Clone)", "") : actor.name;
        }

        private bool PreviewAsOpponent => graph is OriginalSkillGraph ? graph.previewAsOpponent : (previewDirection == 0 ? graph.previewAsOpponent : previewDirection == 2);
        private double nextReadout;
        private EntityComponent lastCaster, lastReceiver;
        private string demoResult;

        [SerializeField] private GraphObject passivePreviewSkill;
        [SerializeField] private bool passiveStandby, simulateAsEnemy;
        [SerializeField] private string passiveEventUid = "";
        [SerializeField] private float passiveEventValue = 10;
        [SerializeField] private bool passiveEventFlag;
        [SerializeField] private string passiveTrialBuff, passiveTrialTag;
        private GraphObject[] passivePreviewChoices;
        private ulong trialHeroId, trialEnemyId;

        private void DrawPassivePreview(PassiveSkillGraph passive)
        {
            DrawTrialRole(false);
            DrawTrialRole(true);
            void EnsureMounted(TrialRole role)
            {
                var slot = role.passives.Find(s => SkillPassiveField.Resolve(s.binding) == passive);
                if (slot == null)
                {
                    var binding = SkillPassiveField.Bind<SkillPassiveBinding>(passive);
                    if (binding == null) { ShowNotification(new GUIContent("请将被动技能保存至 Assets/Resources/")); return; }
                    role.passives.Add(new TrialPassiveSlot { binding = binding });
                }
                else slot.enabled = true;
                role.showPassives = true;
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("将当前被动挂载到友方")) EnsureMounted(friendlyTrial);
                if (GUILayout.Button("将当前被动挂载到敌方")) EnsureMounted(enemyTrial);
            }
            passivePreviewChoices ??= GameSkillPaths.FindSkills("t:GraphObject").Select(AssetDatabase.GUIDToAssetPath)
                .Select(AssetDatabase.LoadAssetAtPath<GraphObject>).Where(SkillPassiveField.IsActiveSkill).OrderBy(g => g.name).ToArray();
            int index = System.Array.IndexOf(passivePreviewChoices, passivePreviewSkill) + 1;
            index = EditorGUILayout.Popup("联动主动技能", index, passivePreviewChoices.Select(g => g.name).Prepend("选择主动技能").ToArray());
            passivePreviewSkill = index == 0 ? null : passivePreviewChoices[index - 1];
            if (passivePreviewSkill) demoSkillLevel = Mathf.Max(1, EditorGUILayout.IntField("联动技能等级", demoSkillLevel));
            previewTargetPair = EditorGUILayout.Toggle("试放目标 A、B", previewTargetPair);
            previewAllyPartner = EditorGUILayout.Toggle("同阵营试放队友", previewAllyPartner);
            using (new EditorGUI.DisabledScope(demoQueued || EditorApplication.isPaused || Application.isPlaying && !InPreviewStage))
            {
                if (passivePreviewSkill && GUILayout.Button("打开角色预览并施放联动技能"))
                { previewMode = 0; passiveStandby = false; QueueDemoPreview(); }
                if (GUILayout.Button("打开角色预览（仅挂载被动待命）"))
                { previewMode = 0; passiveStandby = true; QueueDemoPreview(); }
            }
            if (!string.IsNullOrEmpty(demoResult)) EditorGUILayout.HelpBox(demoResult, MessageType.Info);
            if (!Application.isPlaying || !InPreviewStage) return;
            var hero = GameManager.FindEntityInstance(trialHeroId);
            var monster = GameManager.FindEntityInstance(trialEnemyId);
            if (!hero || !monster) return;
            DrawStageCamera();
            simulateAsEnemy = EditorGUILayout.Popup("模拟操作方", simulateAsEnemy ? 1 : 0, new[] { "友方", "敌方" }) == 1;
            var actor = simulateAsEnemy ? monster : hero;
            var other = simulateAsEnemy ? hero : monster;
            EditorGUILayout.LabelField("双方生命", $"{actor.name} {actor.GetAttributeFloat("chp"):0.##} · {other.name} {other.GetAttributeFloat("chp"):0.##}");
            if (GUILayout.Button("模拟主动技能施放"))
            {
                if (passivePreviewSkill) CastPreviewActors(actor, other, out demoResult);
                else CombatPassiveEventBus.NotifySkillCast(actor.mData, other.mData, null, GraphRuntimeState.NextCastVersion());
            }
            passiveEventValue = EditorGUILayout.FloatField("事件数值 / 模拟伤害", passiveEventValue);
            if (GUILayout.Button("对敌造成普通伤害")) SimulatePassiveHit(actor, other, false, false);
            if (GUILayout.Button("对敌造成暴击伤害")) SimulatePassiveHit(actor, other, true, false);
            if (GUILayout.Button("对自身造成伤害")) SimulatePassiveHit(other, actor, false, false);
            if (GUILayout.Button("对自身造成致命一击")) SimulatePassiveHit(other, actor, false, true);
            var entry = passive.entry;
            if (entry.eventType == PassiveTriggerEvent.OnCombatStage && GUILayout.Button("模拟所选结算时机（仅发送事件）"))
            {
                var state = new GraphRuntimeState { sourceCastVersion = GraphRuntimeState.NextCastVersion() };
                state.passiveContext.SetSource(passivePreviewSkill);
                if (entry.stageMode == PassiveStageMode.Contact)
                    CombatPassiveEventBus.NotifyCombatContact(state, actor.mData.RuntimeId, other.mData, other.transform.position, 1);
                else
                    CombatPassiveEventBus.NotifyCombatStage(state, other.mData.RuntimeId, actor.mData.RuntimeId, 1,
                        new HitReactionStageDispatch.Notice { stageId = entry.stageId, timing = entry.stageTiming, raw = passiveEventValue,
                            lost = passiveEventValue, critical = entry.ReferenceDamageFlow?.stages.Find(s => s?.id == entry.stageId)?.markCritical == true,
                            lethal = entry.stageTiming == HitReactionSubTiming.LethalHit },
                        entry.stageMode == PassiveStageMode.CustomStageTag ? entry.customStageTag : null);
            }
            passiveEventUid = EditorGUILayout.TextField("自定义事件名", passiveEventUid);
            passiveEventFlag = EditorGUILayout.Toggle("事件布尔参数", passiveEventFlag);
            if (GUILayout.Button("发送自定义事件"))
                CombatPassiveEventBus.NotifyCustomEvent(actor.mData, passiveEventUid, passiveEventValue, other.mData, passiveEventFlag);
            if (entry.eventType == PassiveTriggerEvent.OnBuffChanged)
            {
                string uid = entry.buffUid;
                if (string.IsNullOrEmpty(uid))
                {
                    var buffs = GameManager.OverTimeEffectData?.overTimeEffects;
                    if (buffs?.Count > 0)
                    {
                        int choice = EditorGUILayout.Popup("试放状态", Mathf.Max(0, buffs.FindIndex(b => b.uid == passiveTrialBuff)),
                            buffs.Select(b => b.name).ToArray());
                        uid = passiveTrialBuff = buffs[choice].uid;
                    }
                }
                using (new EditorGUI.DisabledScope(string.IsNullOrEmpty(uid)))
                {
                    if (GUILayout.Button("施加监听状态")) actor.mData.AddOverTimeEffect(uid, other.mData);
                    if (GUILayout.Button("移除监听状态")) actor.mData.RemoveOverTimeEffect(uid);
                }
            }
            if (entry.eventType == PassiveTriggerEvent.OnUnitTagChanged)
            {
                if (string.IsNullOrEmpty(passiveTrialTag) && !string.IsNullOrEmpty(entry.unitTagGuid))
                    passiveTrialTag = entry.unitTagGuid;
                passiveTrialTag = GameplayTagEditor.Field(
                    "试放增删标签",
                    passiveTrialTag,
                    "【试放模拟标签增删】\n可选择父标签或子标签模拟角色获得/失去该标签。\n例如：上方被动配置监听父标签 Faction（包含子标签），此处可以专门选子标签 Faction.Hostile 点「添加试放标签」，验证子标签变化能否正确触发父标签监听！");
                string tag = passiveTrialTag;
                using (new EditorGUI.DisabledScope(string.IsNullOrEmpty(tag)))
                {
                    if (GUILayout.Button("添加试放标签")) UnitGameplayTags.Set(actor.mData, tag, false);
                    if (GUILayout.Button("移除试放标签")) UnitGameplayTags.Set(actor.mData, tag, true);
                }
            }
            if (entry.eventType == PassiveTriggerEvent.OnAttributeChanged && GUILayout.Button("调整监听属性"))
            {
                var attribute = actor.mData.GetAttributeData(entry.attributeUid);
                attribute?.SetValue(attribute.floatValue + passiveEventValue, other.mData);
            }
        }

        private void SimulatePassiveHit(EntityComponent source, EntityComponent receiver, bool critical, bool lethal)
        {
            var targetData = receiver.mData;
            if (!targetData.AvailableForInteraction) return;
            var hp = targetData.GetAttributeData("chp");
            var state = new GraphRuntimeState { sourceCastVersion = GraphRuntimeState.NextCastVersion() };
            state.passiveContext.SetSource(passivePreviewSkill);
            float before = hp.floatValue;
            float amount = lethal ? before + SkillDefence.ShieldAbsorption(hp, float.MaxValue) : Mathf.Max(0, passiveEventValue);
            var stages = passiveGraph.entry.ReferenceDamageFlow?.stages;
            ulong attacker = source.mData.RuntimeId, victim = targetData.RuntimeId;
            CombatPassiveEventBus.NotifyCombatContact(state, attacker, targetData, receiver.transform.position, 1);
            float absorbed = SkillDefence.ShieldAbsorption(hp, amount);
            void Emit(SkillDamageFlow.Stage stage, HitReactionSubTiming timing, float lost = 0)
            {
                var notice = new HitReactionStageDispatch.Notice { stageId = stage?.id, timing = timing, raw = amount, absorbed = absorbed,
                    critical = critical, lethal = hp.floatValue <= 0, lost = lost };
                CombatPassiveEventBus.NotifyCombatStage(state, victim, attacker, 1, notice);
            }
            using var scope = CombatPassiveEventBus.Enter(state, victim);
            if (stages != null)
                foreach (var stage in stages)
                {
                    if (stage == null) continue;
                    if (stage.kind == SkillDamageFlow.Kind.HitChance) Emit(stage, HitReactionSubTiming.HitChancePass);
                    if (stage.kind == SkillDamageFlow.Kind.ModifyDamage && (!stage.conditionChance || critical && stage.markCritical))
                        Emit(stage, stage.conditionChance ? HitReactionSubTiming.ModifyChanceTriggered : HitReactionSubTiming.ModifyCompleted);
                    if (stage.kind == SkillDamageFlow.Kind.Shield && absorbed > 0)
                        Emit(stage, amount > absorbed ? HitReactionSubTiming.ShieldBroken : HitReactionSubTiming.ShieldAbsorbedAll);
                }
            SkillDefence.SpendShield(hp, absorbed);
            SkillPlayback.ApplySettledDamage(source.mData, targetData, hp, amount - absorbed);
            var health = stages?.FirstOrDefault(s => s?.kind == SkillDamageFlow.Kind.ApplyHealth);
            float loss = Mathf.Max(0, before - hp.floatValue);
            Emit(health, loss > 0 ? HitReactionSubTiming.HealthLost : HitReactionSubTiming.ZeroHealthLoss, loss);
            if (hp.floatValue <= 0) Emit(health, HitReactionSubTiming.LethalHit, loss);
            if (hp.floatValue <= 0) CombatPassiveEventBus.NotifyDeath(targetData, attacker);
            demoResult = $"{receiver.name} 生命 {before:0.##} → {hp.floatValue:0.##}";
        }

        private void DrawPreviewPage()
        {
            if (graph is PassiveSkillGraph passive)
            {
                using var view = new EditorGUILayout.ScrollViewScope(previewScroll);
                previewScroll = view.scrollPosition;
                DrawPassivePreview(passive);
                DrawPreviewContactLog();
                return;
            }
            if (graph is HitReactionGraph reaction)
            {
                using var scrollView = new EditorGUILayout.ScrollViewScope(previewScroll);
                previewScroll = scrollView.scrollPosition;
                DrawReactionTrialPanel(reaction);
                return;
            }
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar)) DrawSkillLibraryButton();
            using (var view = new EditorGUILayout.ScrollViewScope(previewScroll))
            {
                previewScroll = view.scrollPosition;
                if (showLibrary || !graph)
                {
                    DrawLibrary();
                    return;
                }
                if (graph.RootSet == null || graph.RootSet.Uid != "Node0")
                {
                    EditorGUILayout.HelpBox("请先在「技能编辑」中初始化技能时间轴。", MessageType.Info);
                    return;
                }
                if (MasterGraphWindow.IsEditing(graph))
                {
                    EditorGUILayout.HelpBox("请先保存并关闭这张技能的节点图，再进行试放。", MessageType.Info);
                    return;
                }
                EditorGUILayout.Space();
                EditorGUILayout.LabelField(graph.name, EditorStyles.largeLabel);
                previewMode = DrawSubTabs("试放方式", previewMode, PreviewModes);
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    if (previewMode == 0) DrawQuickPreview();
                    else DrawPlayTest();
                }
                DrawPreviewContactLog();
            }
        }

        private void DrawPreviewContactLog()
        {
            DrawPassiveReadout();
            if (timelineTrialSkill != graph || timelineTrial == null) return;
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("上次试放的接触与扣血", EditorStyles.boldLabel);
            if (!string.IsNullOrEmpty(trialContext))
                EditorGUILayout.LabelField(trialContext, EditorStyles.wordWrappedMiniLabel);
            if (timelineTrial.Marks.Count == 0)
            {
                EditorGUILayout.LabelField("本次试放尚无接触或扣血记录。");
                return;
            }
            EditorGUILayout.LabelField("从本次出招开始计时，时间随场景和角色位置变化。", EditorStyles.wordWrappedMiniLabel);
            foreach (var mark in timelineTrial.Marks)
            {
                string flight = mark.flight > 0 ? $" · 第 {mark.flight} 发（{mark.emitter}）" : "";
                string via = string.IsNullOrEmpty(mark.via) ? "" : " · 转向 " + mark.via;
                string segment = mark.segment > 0 ? $" · 第 {mark.segment} 段" : "";
                string result = mark.kind == SkillCastTrace.Event.Contact ? "接触受击体" : $"扣血 {mark.loss:0.###}";
                EditorGUILayout.LabelField($"约 {mark.seconds:0.00} 秒 · {mark.node}{flight}{via}{segment} · {mark.target} · {result}",
                    EditorStyles.wordWrappedLabel);
            }
        }

        private void DrawQuickPreview()
        {
            if (!(graph is OriginalSkillGraph))
            {
                EditorGUILayout.LabelField("当前技能", "自定义技能图");

            }
            else EditorGUILayout.LabelField("来源", "原始版本 " + ((OriginalSkillGraph)graph).sourceVersion + " · " + ((OriginalSkillGraph)graph).sourceId);
            if (!(graph is OriginalSkillGraph)) previewDirection = SkillFieldHelp.Popup("本次施放方向", previewDirection,
                new[] { graph.previewAsOpponent ? "按技能默认（怪物 → 主角）" : "按技能默认（主角 → 怪物）", "主角 → 怪物", "怪物 → 主角" }, "在快速试放中指定谁出招、谁受击。也可以让试放沿用技能的默认施放方。");
            bool reverse = PreviewAsOpponent;
            if (graph.castWithoutTarget) EditorGUILayout.LabelField("施放者", reverse ? "敌方（直接出招）" : "友方（直接出招）");
            else EditorGUILayout.LabelField("施放者 → 目标", reverse ? "敌方 → 友方" : "友方 → 敌方");
            if (graph.castWithoutTarget) previewEmpty = EditorGUILayout.Toggle("空场试放（没有对手）", previewEmpty);
            bool empty = graph.castWithoutTarget && previewEmpty;
            if (!graph.castWithoutTarget && previewEmpty) EditorGUILayout.LabelField("已存空场试放", "开启（无需目标出招时可用）");
            DrawTrialRole(false, empty && reverse);
            DrawTrialRole(true, empty && !reverse);
            if (!reverse && !empty)
                previewTargetPair = EditorGUILayout.Toggle("试放目标 A、B", previewTargetPair);
            else if (previewTargetPair) EditorGUILayout.LabelField("已存双目标试放", "开启（友方出招且场上有对手时生效）");
            previewAllyPartner = EditorGUILayout.Toggle("同阵营试放队友", previewAllyPartner);
            if (empty)
                EditorGUILayout.LabelField("预览站位间距", demoRange + " 米（沿用双人站位，开场隐藏对手）");
            else demoRange = SkillFieldHelp.Slider("双方距离（米）", demoRange, 2, 20, "开始这次快速试放时，施法者与目标之间的间距。改变间距会影响飞行时间和接触结果。");
            if (UsesSkillLevel(graph)) demoSkillLevel = Mathf.Max(1, SkillFieldHelp.DelayedIntField("试放技能等级", demoSkillLevel, "选择这次试放传给技能图的等级。绑定等级表的技能会读取该等级对应的数值。"));
            DrawActiveSkillPreviewVariables();
            DrawPreviewHitDamage();
            showGamePreview = SkillFieldHelp.ToggleLeft("同时在 Game 视图预览", showGamePreview, "快速试放只运行独立角色预览场景。勾选后同步显示竖屏战斗画面。");
            bool inStage = InPreviewStage;
            if (Application.isPlaying && !inStage)
            {
                EditorGUILayout.HelpBox("当前在运行「" + SceneManager.GetActiveScene().name + "」。要试放场上角色，请选「当前场景试放」；要打开配置的预览场景，请先退出 Play。", MessageType.Info);
                if (GUILayout.Button("退出当前 Play")) EditorApplication.isPlaying = false;
                return;
            }
            if (demoQueued) EditorGUILayout.LabelField("正在准备试放角色…");
            else if (!EditorApplication.isPaused && TrialTemplate(false) != null && TrialTemplate(true) != null
                && GUILayout.Button(inStage && Application.isPlaying ? "再次试放所选技能" : "打开角色预览并试放"))
            {
                pendingInitialCastOverride = null;
                comboFollowupPending = false;
                QueueDemoPreview();
            }
            DrawComboPreviewBox(inStage);
            if (Application.isPlaying && EditorApplication.isPaused) EditorGUILayout.HelpBox("Play 已暂停，继续播放后可以试放。", MessageType.Info);
            if (!string.IsNullOrEmpty(demoResult)) EditorGUILayout.HelpBox(demoResult, MessageType.Info);
            if (inStage && !string.IsNullOrEmpty(trialOpening)) EditorGUILayout.LabelField("本次开场实值", trialOpening, EditorStyles.wordWrappedLabel);
            if (inStage && Application.isPlaying)
            {
                DrawStageCamera();
                if (graph is OriginalSkillGraph)
                    EditorGUILayout.LabelField("表现回放", "原作动作、施放与命中特效");
                var observed = graph.castWithoutTarget ? quickOpponent : lastReceiver;
                if (lastCaster)
                {
                    EditorGUILayout.LabelField("施放者生命", PreviewActorName(lastCaster) + "  " + lastCaster.GetAttributeFloat("chp").ToString("0.##"));
                    var cooldowns = GameSkillPaths.Current?.cooldownCatalog;
                    var cooldown = cooldowns ? cooldowns.Find(graph) : null;
                    if (cooldown != null)
                    {
                        float remaining = SkillCooldownService.Remaining(cooldowns, lastCaster.mData, graph);
                        EditorGUILayout.LabelField("技能冷却", remaining > 0
                            ? $"剩余 {remaining:0.0} 秒 / 基础 {cooldown.baseSeconds:0.0} 秒"
                            : $"已就绪 / 基础 {cooldown.baseSeconds:0.0} 秒");
                    }
                    if (observed)
                    {
                        string observedTitle = observed == quickOpponent ? "对手" : observed == quickAllyPartner ? "队友主目标" : "主目标";
                        EditorGUILayout.LabelField(observedTitle + "生命", PreviewActorName(observed) + "  " + healthBefore.ToString("0.##") + " → " + observed.GetAttributeFloat("chp").ToString("0.##"));
                    }
                    EditorGUILayout.LabelField("施放者状态", BuffReadout(lastCaster), EditorStyles.wordWrappedLabel);
                    if (quickAllyPartner && quickAllyPartner != observed)
                    {
                        EditorGUILayout.LabelField("本方队友生命", quickAllyPartner.GetAttributeFloat("chp").ToString("0.##"));
                        EditorGUILayout.LabelField("本方队友状态", BuffReadout(quickAllyPartner), EditorStyles.wordWrappedLabel);
                    }
                    if (quickSecondTarget) EditorGUILayout.LabelField("目标 B 生命", quickSecondTarget.GetAttributeFloat("chp").ToString("0.##"));
                    if (observed && observed != lastCaster)
                        EditorGUILayout.LabelField((observed == quickOpponent ? "对手" : "主目标") + "状态", BuffReadout(observed), EditorStyles.wordWrappedLabel);
                }
                DrawInterruptButton(lastCaster, ref demoResult);
                if (GUILayout.Button("退出角色预览")) EditorApplication.isPlaying = false;
            }
        }

        private static void DrawInterruptButton(EntityComponent caster, ref string status)
        {
            if (Application.isPlaying && !EditorApplication.isPaused && caster && GUILayout.Button("打断施放者"))
            {
                caster.InterruptCast();
                status = "已打断 " + caster.name + " 的施法。已离手的投射物继续飞行。";
            }
        }

        private static string BuffReadout(EntityComponent actor)
        {
            var effects = actor.mData.GetOverTimeEffectList();
            return effects.Count == 0 ? "无" : string.Join("、", effects.Select(e => e.uid + " ×" + e.layer + "（" + e.timer.ToString("0.#") + " 秒）"));
        }

        internal void QueueDemoPreview()
        {
            if (!graph || demoQueued) return;
            if (Application.isPlaying && !InPreviewStage) return;
            var toCast = graph is PassiveSkillGraph ? (passiveStandby ? null : passivePreviewSkill) : graph;
            if (toCast && !(toCast is HitReactionGraph) && !ValidatePreviewLevel(toCast, demoSkillLevel, out demoResult)) return;
            ResetReactionTrial();
            if (!Application.isPlaying)
            {
                var start = AssetDatabase.LoadAssetAtPath<SceneAsset>(StagePath);
                if (!start) { demoResult = "找不到角色预览场景：" + StagePath; return; }
                var prior = EditorSceneManager.playModeStartScene;
                SessionState.SetString(PreviousStart, prior ? AssetDatabase.GetAssetPath(prior) : "");
                SessionState.SetBool(OwnsStart, true);
                EditorSceneManager.playModeStartScene = start;
            }
            demoQueued = true;
            trialOpening = null;
            measuredHits = null;
            timelineTrialSkill = null;
            lastCaster = lastReceiver = null;
            demoResult = "正在准备本次试放";
            if (!Application.isPlaying) EditorApplication.isPlaying = true;
        }

        private void UpdateDemoPreview()
        {
            if (!Application.isPlaying)
            {
                if (!EditorApplication.isPlayingOrWillChangePlaymode)
                {
                    demoQueued = false;
                    comboFollowupPending = false;
                    pendingInitialCastOverride = null;
                    followupVictim = followupAttacker = 0;
                    if (monitor) ReleasePreviewCamera();
                }
                return;
            }
            UpdateReactionCombo();
            if (comboFollowupPending && !demoQueued && InPreviewStage && !EditorApplication.isPaused && Time.time >= comboFollowupAtTime)
            {
                comboFollowupPending = false;
                TriggerFollowupWithoutReset();
            }
            if (stageCamera && (!InPreviewStage || previewMode != 0))
                RestoreStageOutput();
            if (stageCamera && !showGamePreview)
                stageCamera.enabled = page == PreviewPage || page == HitReactionPage;
            var sceneTarget = timelineTrialSkill == graph && lastCaster == dealer ? lastReceiver : null;
            if (monitorCamera && (page != PreviewPage || (previewMode == 1 && (!dealer || !sceneTarget)))) monitorCamera.enabled = false;
            if (demoQueued && InPreviewStage && !EditorApplication.isPaused && Time.timeSinceLevelLoad > 0)
            {
                if (graph is HitReactionGraph or PassiveSkillGraph || friendlyTrial.passives.Count != 0 || enemyTrial.passives.Count != 0)
                {
                    SkillPreviewResources.EnsureInitialized();
                    if (SkillPreviewResources.IsLoading) return;
                }
                demoQueued = false;
                var actors = SceneManager.GetActiveScene().GetRootGameObjects()
                    .SelectMany(go => go.GetComponentsInChildren<EntityComponent>(true)).ToArray();
                // Applying a trial template changes the actor UID. Reuse the scene slots on replay.
                var trial = actors.Select(e => e.GetComponent<SkillPreviewTrial>()).FirstOrDefault(t => t && t.OpponentSlot);
                var hero = trial ? trial.GetComponent<EntityComponent>() : actors.FirstOrDefault(e => e.uid == GameSkillPaths.Current?.friendlyUid);
                var monster = trial ? trial.OpponentSlot : actors.FirstOrDefault(e => e.uid == GameSkillPaths.Current?.enemyUid);
                if (!hero || !monster || hero.mData == null || monster.mData == null)
                    demoResult = "请检查总配置中的友方、敌方实体 UID，以及预览场景上的实体。";
                else
                {
                    hero.gameObject.SetActive(true);
                    monster.gameObject.SetActive(true);
                    quickSecondTarget = null;
                    quickAllyPartner = null;
                    var friendly = TrialTemplate(false);
                    var hostile = TrialTemplate(true);
                    if (friendly == null || hostile == null)
                    {
                        demoResult = "请先在角色属性中绑定有效实体。";
                        trialOpening = null;
                        Repaint();
                        return;
                    }
                    SkillPreviewTrial.BeginQuickPreview(hero, monster, friendly, hostile);
                    hero.SetPosition(StageCenter + Vector3.back * demoRange * .5f, false);
                    monster.SetPosition(StageCenter + Vector3.forward * demoRange * .5f, false);
                    hero.transform.forward = Vector3.forward;
                    monster.transform.forward = Vector3.back;
                    // The extracted bird faces local -Z. Keep the entity forward available for skill targeting.
                    var birdModel = string.IsNullOrEmpty(GameSkillPaths.Current?.enemyVisual) ? null : monster.transform.Find(GameSkillPaths.Current.enemyVisual);
                    if (birdModel && GameSkillPaths.Current.reverseEnemyVisual) birdModel.rotation = Quaternion.LookRotation(-monster.transform.forward, monster.transform.up);
                    var enemyBinding = GameSkillPaths.PresentationDisabled ? null : TrialEnemyModelBinding();
                    bool hasEnemyModel = enemyBinding != null && enemyBinding.HasValue;
                    if (birdModel) birdModel.gameObject.SetActive(!hasEnemyModel && !GameSkillPaths.PresentationDisabled);
                    void FinishQuickPreview()
                    {
                        if (!hero || !monster || !Application.isPlaying) return;
                        hero.UpdateData();
                        monster.UpdateData();
                        Physics.SyncTransforms();
                        FrameStageCamera();
                        if (!showGamePreview) Focus();
                        lastCaster = PreviewAsOpponent ? monster : hero;
                        lastReceiver = PreviewAsOpponent ? hero : monster;
                        if (!(graph is HitReactionGraph) && previewTargetPair && !PreviewAsOpponent && !(graph.castWithoutTarget && previewEmpty))
                        {
                            // BeginQuickPreview has just created the runtime entity copy for this trial.
                            GameManager.GetEntity(monster.uid).MultipleInstances = true;
                            monster.RefreshData();
                            monster.ApplyData();
                            quickSecondTarget = Instantiate(monster);
                            quickSecondTarget.name = "试放目标 B";
                            SkillPlayback.TrackTemporaryObject(quickSecondTarget.gameObject);
                            var center = monster.transform.position;
                            monster.SetPosition(center + Vector3.left * 1.5f, false);
                            quickSecondTarget.SetPosition(center + Vector3.right * 1.5f, false);
                            Physics.SyncTransforms();
                        }
                        if (!(graph is HitReactionGraph) && (previewAllyPartner || UsesOtherAllyPool(graph)))
                        {
                            GameManager.GetEntity(lastCaster.uid).MultipleInstances = true;
                            lastCaster.RefreshData();
                            lastCaster.ApplyData();
                            quickAllyPartner = Instantiate(lastCaster);
                            if (quickAllyPartner.TryGetComponent<SkillPreviewTrial>(out var clonedTrial))
                                DestroyImmediate(clonedTrial);
                            quickAllyPartner.name = "试放本方队友";
                            SkillPlayback.TrackTemporaryObject(quickAllyPartner.gameObject);
                            quickAllyPartner.SetPosition(lastCaster.transform.position + lastCaster.transform.right * 1.8f, false);
                            Physics.SyncTransforms();
                        }
                        friendlyTrial.Apply(hero.mData);
                        enemyTrial.Apply(monster.mData);
                        if (quickSecondTarget)
                            enemyTrial.Apply(quickSecondTarget.mData);
                        if (quickAllyPartner)
                            (PreviewAsOpponent ? enemyTrial : friendlyTrial).Apply(quickAllyPartner.mData);
                        if (quickSecondTarget || quickAllyPartner)
                            GameManager.SetPreviewPlayer(hero);
                        if (graph.castWithoutTarget && previewEmpty)
                        {
                            lastReceiver.gameObject.SetActive(false);
                            lastReceiver = null;
                        }
                        trialHeroId = hero.mData.RuntimeId;
                        trialEnemyId = monster.mData.RuntimeId;
                        quickOpponent = lastReceiver;
                        MountPreviewPassives((hero, friendlyTrial.passives), (monster, enemyTrial.passives),
                            (quickSecondTarget, enemyTrial.passives),
                            (quickAllyPartner, (PreviewAsOpponent ? enemyTrial : friendlyTrial).passives));
                        if (graph is PassiveSkillGraph && passiveStandby) demoResult = "被动技能已挂载待命";
                        else if (graph is HitReactionGraph reaction) StartReactionTrial(reaction, hero, monster);
                        else if (pendingInitialCastOverride)
                        {
                            var lead = pendingInitialCastOverride;
                            pendingInitialCastOverride = null;
                            var savedGraph = graph;
                            int savedLevel = demoSkillLevel;
                            try
                            {
                                graph = lead;
                                demoSkillLevel = ResolveMinimumPreviewLevel(lead, savedLevel);
                                CastPreviewActors(lastCaster, lastReceiver, out demoResult);
                            }
                            finally
                            {
                                graph = savedGraph;
                                demoSkillLevel = savedLevel;
                            }
                            if (comboFollowupPending)
                            {
                                comboFollowupAtTime = Time.time + Mathf.Max(0.05f, comboChainDelay);
                                demoResult = $"已起手「{lead.name}」，将于 {comboChainDelay:0.00} 秒后衔接「{graph.name}」";
                            }
                        }
                        else CastPreviewActors(lastCaster, lastReceiver, out demoResult);
                        Repaint();
                    }
                    int loadToken = ++quickPreviewLoadToken;
                    var friendlyRole = TrialCharacter(false);
                    var friendlyBinding = friendlyRole ? friendlyRole.enemyPreviewModelBinding : null;
                    var stage = hero.GetComponent<SkillPreviewTrial>();
                    bool hasFriendlyModel = !GameSkillPaths.PresentationDisabled && friendlyBinding != null && friendlyBinding.HasValue;
                    stage.ShowDefaultFriendlyModel(!hasFriendlyModel && !GameSkillPaths.PresentationDisabled);
                    int pendingModels = 2;
                    PrepareModel(hero, hasFriendlyModel ? friendlyBinding : null, false);
                    PrepareModel(monster, hasEnemyModel ? enemyBinding : null, true);

                    void PrepareModel(EntityComponent actor, SkillPrefabBinding binding, bool enemy)
                    {
                        bool completed = false;
                        void Ready(bool ok)
                        {
                            if (completed || loadToken != quickPreviewLoadToken || !actor) return;
                            completed = true;
                            if (!ok)
                            {
                                if (enemy && birdModel) birdModel.gameObject.SetActive(true);
                                if (!enemy && stage) stage.ShowDefaultFriendlyModel(true);
                            }
                            string path = ok ? binding?.path : null;
                            if (enemy) activeTrialModelPath = path;
                            else activeFriendlyModelPath = path;
                            if (--pendingModels == 0) FinishQuickPreview();
                        }

                        if (binding == null)
                        {
                            actor.ClearModelPrefab();
                            Ready(true);
                            return;
                        }
                        if ((enemy ? activeTrialModelPath : activeFriendlyModelPath) == binding.path &&
                            actor.ActiveModelInstance && actor.ActiveModelInstance.activeInHierarchy)
                        {
                            Ready(true);
                            return;
                        }
                        if (!actor.LoadModelPrefab(binding, enemy ? EnemyModelSlot : "友方预览模型",
                                onLoaded: _ => Ready(true), onFailed: () => Ready(false))) Ready(false);
                    }
                }
                Repaint();
            }
            if ((page == PreviewPage || page == HitReactionPage) && EditorApplication.timeSinceStartup >= nextReadout)
            { nextReadout = EditorApplication.timeSinceStartup + .05; Repaint(); }
        }

        private void CastPreviewActors(EntityComponent caster, EntityComponent receiver, out string result, CombatDamage damage = null)
        {
            var hits = new List<(int, string, float, float)>();
            measuredHits = hits;
            measuredCaster = caster ? caster.mData?.CombatRandomId : null;
            var extraTargets = previewMode == 0
                ? (quickSecondTarget ? new[] { quickSecondTarget } : System.Array.Empty<EntityComponent>())
                : sceneExtraTargets.Where(actor => actor && actor.gameObject.scene == caster.gameObject.scene).ToArray();
            GraphObject playbackGraph = graph is PassiveSkillGraph ? passivePreviewSkill : graph;
            if (!playbackGraph) { result = "请选择联动技能"; return; }
            if (previewMode == 1) MountPreviewPassives((caster, sceneDealerPassives), (receiver, sceneTargetPassives));
            var targets = SkillCastTargets.Resolve(playbackGraph, caster.mData, receiver ? receiver.mData : null, extraTargets.Select(actor => actor.mData).ToArray());
            lastCaster = caster;
            lastReceiver = SkillPlayback.FindActor(targets.Primary);
            var observed = playbackGraph.castWithoutTarget && previewMode == 0 ? quickOpponent : lastReceiver;
            healthBefore = observed ? observed.GetAttributeFloat("chp") : 0;
            trialOpening = lastReceiver ? "施放者 " + OpeningStats(caster) + "\n主目标 " + OpeningStats(lastReceiver) : null;
            var trace = new SkillCastTrace();
            timelineTrialSkill = null;
            if (CastActors(playbackGraph, caster, lastReceiver, targets, demoSkillLevel, out result, damage, previewHitDamage,
                (index, target, loss, shield) => hits.Add((index, target.CombatRandomId, loss, shield)), trace,
                playbackGraph == graph ? previewSkillVariables : null))
            {
                timelineTrial = trace;
                timelineTrialSkill = graph;
                string primary = lastReceiver ? PreviewActorName(lastReceiver) + " · " + lastReceiver.mData.CombatRandomId : "无";
                trialContext = $"{PreviewModes[previewMode]} · {caster.gameObject.scene.name}　主目标：{primary}";
            }
        }

        private static bool ValidatePreviewLevel(GraphObject skill, int level, out string info)
        {
            foreach (var table in BoundLevelTables(skill))
                if (table.rows == null || !table.rows.Any(row => row != null && row.level == level))
                { info = table.name + "没有 " + level + " 级，请选择已配置的等级。"; return false; }
            info = "";
            return true;
        }

        private static int ResolveMinimumPreviewLevel(GraphObject skill, int preferred)
        {
            if (ValidatePreviewLevel(skill, preferred, out _)) return preferred;
            foreach (var table in BoundLevelTables(skill))
            {
                if (table.rows != null && table.rows.Exists(row => row != null))
                    return table.rows.Where(row => row != null).Min(row => row.level);
            }
            return 1;
        }

        private static bool UsesSkillLevel(GraphObject skill) => skill && skill.RootSet != null &&
            (skill.skillLevelTable ||
             skill.RootSet.Variables.Any(v => v.Type == VariableType.DynamicVariable && v.VariableUid == "skill.level") ||
             skill.RootSet.Actions.Any(a => a?.ClassName == "SampleAreaPoints" &&
                 a.areaPointSample?.pointCountFormula?.RootSet?.Variables?.Any(v => v.Type == VariableType.DynamicVariable && v.VariableUid == "skill.level") == true));

        internal static bool TryDemoCast(GraphObject skill, bool arrange, float distance, out EntityComponent caster,
            out EntityComponent receiver, out string info, int skillLevel = 1, bool? asOpponent = null,
            IReadOnlyList<SkillDynamicVariableOverride> variableOverrides = null)
        {
            caster = receiver = null;
            info = "正在等待可交互的主角和怪物。若角色已死亡，请在预览场景中重新开始。";
            if (!Application.isPlaying || !skill || skill.RootSet == null || SceneManager.GetActiveScene().path != DemoPath) return false;
            var player = GameManager.GetPlayerInstance();
            if (!player || !player.AvailableForInteraction) return false;
            var enemy = GameManager.GetEntityInstanceList().Where(e => e && e != player && e.isActiveAndEnabled &&
                e.gameObject.scene == player.gameObject.scene && e.AvailableForInteraction && e.GetComponent("EnemyControl"))
                .OrderBy(e => (e.transform.position - player.transform.position).sqrMagnitude).FirstOrDefault();
            bool opponent = asOpponent ?? skill.previewAsOpponent;
            bool needsEnemy = opponent || (!skill.castWithoutTarget &&
                skill.CastSelection?.EffectivePool is null or SkillTargetSelection.CandidatePool.CastRoster or SkillTargetSelection.CandidatePool.SceneEnemies);
            if (!enemy && needsEnemy) return false;
            if (arrange && enemy)
            {
                var dir = Vector3.ProjectOnPlane(player.transform.forward, Vector3.up).normalized;
                enemy.SetPosition(player.transform.position + (dir == Vector3.zero ? Vector3.forward : dir) * distance, false);
                Physics.SyncTransforms();
            }
            caster = opponent ? enemy : player;
            receiver = opponent ? player : enemy;
            var targets = SkillCastTargets.Resolve(skill, caster.mData, receiver ? receiver.mData : null);
            receiver = SkillPlayback.FindActor(targets.Primary);
            return CastActors(skill, caster, receiver, targets, skillLevel, out info, variableOverrides: variableOverrides);
        }

        private void DrawActiveSkillPreviewVariables()
        {
            if (!graph || graph is PassiveSkillGraph or HitReactionGraph or SkillFormula ||
                IsBuffDesignGraph(graph) || IsNativeDamageGraph(graph) || graph.dynamicVariables == null) return;
            previewSkillVariables ??= new List<SkillDynamicVariableOverride>();
            DrawVariableOverrides(graph.dynamicVariables, previewSkillVariables, write => { write(); Repaint(); });
        }

        private static bool CastActors(GraphObject skill, EntityComponent caster, EntityComponent receiver, SkillCastTargets targets, int skillLevel, out string info, CombatDamage damage = null, float previewHitDamage = 10f, System.Action<int, Entity, float, float> onSettled = null, SkillCastTrace trace = null, IReadOnlyList<SkillDynamicVariableOverride> variableOverrides = null)
        {
            if (!skill.castWithoutTarget && skill.CastSelection == null)
            { info = "技能缺少可用的选目标规则。"; return false; }
            if (!skill.castWithoutTarget && targets.Primary == null)
            { info = "「" + skill.CastSelectionName + "」没有选到符合条件的角色，本次未施放。"; return false; }
            if (!caster || !caster.isActiveAndEnabled || !caster.AvailableForInteraction ||
                (!skill.castWithoutTarget && (!receiver || !receiver.isActiveAndEnabled || !receiver.AvailableForInteraction)))
            { info = "施放者或目标不可交互，请检查实体数据和存活状态。"; return false; }
            if (SkillPlayback.FindActor(caster.mData) != caster || (receiver && SkillPlayback.FindActor(receiver.mData) != receiver))
            { info = "场景中有多个角色共用同一份实体数据。请为所选角色使用独立实体或启用多实例。"; return false; }
            var original = skill as OriginalSkillGraph;
            bool logicOnly = GameSkillPaths.PresentationDisabled;
            foreach (var node in skill.RootSet.Actions.Where(SkillMotion.UsesBinding))
            {
                if (logicOnly) break;
                // Conditional and dynamic branches validate when the action actually runs.
                if (!skill.RootSet.outputPort[0].uid.Contains(node.Uid + "#0")) continue;
                var entity = MotionEntity(skill, node);
                var actor = entity == EntityType.Dealer ? caster : entity == EntityType.Target ? receiver : null;
                if (!actor) continue; // Dynamic entity bindings resolve when the graph reaches the action.
                var motionCfg = SkillMotion.For(node, original);
                string error = !actor.SkillAnimator && actor.IsModelLoading
                    ? motionCfg.CheckConfigOnly()
                    : motionCfg.Check(actor.SkillAnimator);
                if (error != null && !actor.SkillAnimator && skill.RootSet.Actions.Any(a =>
                    a.socketBake?.enabled == true && a.socketBake.tracks.Any(t => t.sourceUid == node.Uid && !t.useStateClock))) continue;
                if (error != null) { info = node.Uid + " · " + error; return false; }
            }
            foreach (var node in skill.RootSet.Actions.Where(a => a.socketBake?.enabled == true && UsesSocket(a)))
            {
                try
                {
                    // In logic-only trials the saved samples are authoritative. Computing the stamp opens the source rig.
                    if (node.socketBake.tracks == null || node.socketBake.tracks.Length == 0 ||
                        (!logicOnly && node.socketBake.sourceHash != SocketStamp(skill, node)))
                    { info = node.Uid + " 需要重新烘焙挂点。"; return false; }
                }
                catch (InvalidOperationException e) { info = node.Uid + " · " + e.Message; return false; }
            }
            if (!ValidatePreviewLevel(skill, skillLevel, out info)) return false;
            if (!damage)
            {
                var go = new GameObject("试放 · " + skill.name);
                SceneManager.MoveGameObjectToScene(go, caster.gameObject.scene);
                go.transform.position = caster.transform.position;
                damage = go.AddComponent<CombatDamage>();
                damage.PhysicsDetection = false;
                damage.mGraph = skill;
                damage.Init();
                if (!damage.inited) { Destroy(go); info = "技能图初始化失败，请检查 Console。"; return false; }
                SkillPlayback.On(damage).RetireAfter(1f + SkillPlayback.EstimateMaxChainSeconds(skill.RootSet));
            }
            if (UsesSkillLevel(skill)) damage.SetDynamicValue("skill.level", Mathf.Max(1, skillLevel));
            if (variableOverrides != null && skill.dynamicVariables != null)
            {
                foreach (var overrideVar in variableOverrides)
                {
                    if (overrideVar == null || !overrideVar.enabled || SkillDynamicVariables.IsReservedKey(overrideVar.uid, false)) continue;
                    if (skill.dynamicVariables.Any(d => d != null && d.uid == overrideVar.uid))
                        damage.SetDynamicValue(overrideVar.uid, overrideVar.value);
                }
            }
            SkillDamageNumbers.Observe(caster);
            if (receiver) SkillDamageNumbers.Observe(receiver);
            if (targets.Ordered != null)
                foreach (var other in targets.Ordered)
                    if (other != targets.Primary && SkillPlayback.FindActor(other) is EntityComponent actor && actor) SkillDamageNumbers.Observe(actor);
            bool started;
            if (HasUnwiredHit(skill))
            {
                var playback = SkillPlayback.On(damage);
                var previousImpact = playback.OriginalProjectileImpact;
                playback.OriginalProjectileImpact = (source, victim) => SkillPlayback.ApplyIncomingDamage(source, victim, previewHitDamage);
                try { started = SkillCooldownService.TryCast(GameSkillPaths.Current?.cooldownCatalog, damage, targets, onSettled, trace); }
                finally { playback.OriginalProjectileImpact = previousImpact; }
            }
            else started = SkillCooldownService.TryCast(GameSkillPaths.Current?.cooldownCatalog, damage, targets, onSettled, trace);
            if (!started)
            {
                float remaining = SkillCooldownService.Remaining(GameSkillPaths.Current?.cooldownCatalog, targets.Dealer, skill);
                info = remaining > 0 ? $"技能冷却中，还需 {remaining:0.0} 秒。" : "本次试放未满足施法条件。";
                return false;
            }
            var description = original ? "原作表现 " + original.sourceId
                : UsesSkillLevel(skill) ? skillLevel + " 级" : "自定义技能图";
            if (!receiver)
            {
                info = skill.name + " · " + PreviewActorName(caster) + " 已出招，本次没有预选目标。";
                return true;
            }
            info = skill.name + "  ·  " + description + "  ·  " + PreviewActorName(caster) + "（" + caster.uid + "） → " + PreviewActorName(receiver) + "（" + receiver.uid + "）  ·  起始距离 "
                + Vector3.Distance(caster.transform.position, receiver.transform.position).ToString("0.0") + " m";
            return true;
        }
    }
}
