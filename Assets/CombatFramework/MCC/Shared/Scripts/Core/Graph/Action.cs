using UnityEngine;
using System.Collections.Generic;


namespace SoftKitty
{
    [System.Serializable]
    [UnityEngine.Scripting.APIUpdating.MovedFrom(true, "SoftKitty", "Assembly-CSharp")]
    public class Action : CustomNode
    {
        public ActionType Type = ActionType.Only_Once;
        [SerializeField] public bool includeInReactionDuration;
        public int Count = 1;
        public float WaitTime = 0F;
        public float KeepTime = 0F;
        public float Interval = 0F;
        public string hitReactionKey = "";
        public HitReactionTriggerMode hitReactionMode;
        public HitReactionSubTiming hitReactionTiming;
        public string hitReactionStageId, customStageTag;
        public bool markCritical;
        public PassiveSnapshotMode passiveSnapshotMode;
        public bool buffByTag;
        public string buffTag = "";
        public int buffAddLayers = 1;
        public string buffAddLayersVariableUid = "";
        public List<SkillDynamicVariableOverride> buffVariableOverrides = new List<SkillDynamicVariableOverride>();
        [SerializeReference] public SkillCooldownModifySettings cooldownModify;
        [SerializeReference] public DerivedSkillSettings derivedSkill;
        [SerializeReference] public HitKnockbackSettings knockback;
        [SerializeReference] public HitBoneTiltSettings tilt;
        [SerializeReference] public HitLagSettings lag;
        [SerializeReference] public SkillCalculation calculation;
        [SerializeReference] public SkillMotion motion;
        [SerializeReference] public SkillTargetSelection selectionRules;
        public SkillTargetRule selectionRuleAsset;
        public SkillTargetSelection EffectiveSelection => selectionRuleAsset ? selectionRuleAsset.settings : selectionRules;
        [SerializeReference] public SkillProjectile projectile;
        [SerializeReference] public SkillBoneHitbox boneHitbox;
        [SerializeReference] public SkillSocketBake socketBake;
        // Launch targeting belongs to this action, even when several actions share a projectile asset.
        // Zero uses the wired target (or the first result when selecting by rule).
        public int castTargetIndex;
        public enum RosterShortfall { Skip, Cycle, Last, Random }
        public RosterShortfall rosterShortfall;
        public SkillTargetRule aimRule;
        public bool useAimRule;
        public SkillTargetRule ActiveAimRule => useAimRule ? aimRule : null;
        [System.Serializable]
        public struct AimCondition
        {
            public enum Local { Alive, Radius, HealthPercent, UnhitProjectile, UnhitCast, UnitTag }
            public bool useAsset;
            public SkillTargetRule asset;
            public Local local;
            public UnitTagQuery unitTag;
            public float radius, healthPercent;
            public TargetFilter Filter() => local switch {
                Local.Alive => new TargetAlive(),
                Local.UnitTag => new TargetUnitTag { query = unitTag },
                Local.Radius => new TargetInRadius { radius = radius },
                Local.HealthPercent => new TargetLowHealth { percent = healthPercent },
                Local.UnhitProjectile => new TargetUnhit(),
                Local.UnhitCast => new TargetUnhitDuringCast(),
                _ => null
            };
        }
        public List<AimCondition> aimConditions;

        public SkillProjectileSnap projectileSnap;
        public bool requiresProjectileSnap;
        public float projectileSpeedOverride; // Speed overrides saved before per-field overrides were introduced.
        // Serialize as an integer: Unity's enum serializer only supports 32 bits.
        [SerializeField, UnityEngine.Serialization.FormerlySerializedAs("projectileOverrideFields")]
        private long projectileOverrideMask;
        public SkillProjectile.Field projectileOverrideFields
        {
            get => (SkillProjectile.Field)projectileOverrideMask;
            set => projectileOverrideMask = (long)value;
        }
        public int projectileHitNumber; // 0 runs on every contact from a projectile.
        [SerializeReference] public SkillProjectile projectileOverrides;

        [SerializeReference] public OriginalSkillGraph.EffectCue visualEffect;
        [SerializeReference] public SkillAudioBinding audioBinding;
        [SerializeReference] public SkillPrefabBinding prefabBinding;
        [SerializeReference] public AreaPointSampleSettings areaPointSample;
        [SerializeReference] public SkillLinkEffectSettings linkEffect;
        public SamplePointFilterMode samplePointFilterMode;
        public string samplePointIndicesSpec = "";
        public SampledPointUsageMode sampledPointUsage;
        public Vector3 sampledPointSpawnOffset = new Vector3(0f, 10f, 0f);
        public bool triggerOnPointArrival;

       
        public Action()
        {

        }
        public Action(Root _root)
        {
            mRoot = _root;
            minimized = false;
            Name = "Action";
            Uid = _root != null ? "Node" + _root.GetAvailableUid().ToString() : "Node0";
            ClassName = "AttributeChange";
            Position = Vector2.zero;
            Type = ActionType.Only_Once;
            Count = 1;
            WaitTime = 0F;
            KeepTime = 0F;
            Interval = 0F;
            outputPort.Clear();
            ResetInputPortSetting();
        }

        public Action(Action _source)
        {
            CopyCustomSetting((CustomNode)_source);
            this.Name = _source.Name;
            this.Uid = _source.Uid;
            this.Position = _source.Position;
            this.minimized = _source.minimized;
            inputPort.Clear();
            for (int i = 0; i < _source.inputPort.Count; i++)
            {
                inputPort.Add(_source.inputPort[i].Copy());
            }
            outputPort.Clear();
            for (int i = 0; i < _source.outputPort.Count; i++)
            {
                outputPort.Add(_source.outputPort[i].Copy());
            }
            this.ClassName = _source.ClassName;
            this.Type = _source.Type;
            this.Count = _source.Count;
            this.WaitTime = _source.WaitTime;
            this.KeepTime = _source.KeepTime;
            this.Interval = _source.Interval;
            includeInReactionDuration = _source.includeInReactionDuration;
            hitReactionKey = _source.hitReactionKey ?? "";
            hitReactionMode = _source.hitReactionMode;
            hitReactionTiming = _source.hitReactionTiming;
            hitReactionStageId = _source.hitReactionStageId;
            customStageTag = _source.customStageTag;
            markCritical = _source.markCritical;
            passiveSnapshotMode = _source.passiveSnapshotMode;
            buffByTag = _source.buffByTag;
            buffTag = _source.buffTag;
            buffAddLayers = _source.buffAddLayers;
            buffAddLayersVariableUid = _source.buffAddLayersVariableUid;
            buffVariableOverrides = _source.buffVariableOverrides != null
                ? _source.buffVariableOverrides.ConvertAll(v => v?.Copy())
                : new List<SkillDynamicVariableOverride>();
            cooldownModify = _source.cooldownModify?.Copy();
            derivedSkill = _source.derivedSkill?.Copy();
            knockback = _source.knockback?.Copy();
            tilt = _source.tilt?.Copy();
            lag = _source.lag?.Copy();
            calculation = _source.calculation;
            motion = _source.motion?.Copy();
            selectionRules = _source.selectionRules;
            selectionRuleAsset = _source.selectionRuleAsset;
            projectile = _source.projectile?.Copy();
            boneHitbox = _source.boneHitbox?.Copy();
            socketBake = _source.socketBake?.Copy();
            castTargetIndex = _source.castTargetIndex;
            rosterShortfall = _source.rosterShortfall;
            useAimRule = _source.useAimRule;
            aimRule = _source.aimRule;
            aimConditions = _source.aimConditions?.Count > 0 ? new List<AimCondition>(_source.aimConditions) : null;
            projectileSnap = _source.projectileSnap;
            projectileSpeedOverride = _source.projectileSpeedOverride;
            projectileOverrideFields = _source.projectileOverrideFields;
            projectileHitNumber = _source.projectileHitNumber;
            projectileOverrides = _source.projectileOverrides?.Copy();
            requiresProjectileSnap = _source.requiresProjectileSnap;
            visualEffect = _source.visualEffect?.Copy();
            audioBinding = _source.audioBinding?.Copy();
            prefabBinding = _source.prefabBinding?.Copy();
            areaPointSample = _source.areaPointSample?.Copy();
            linkEffect = _source.linkEffect?.Copy();
            samplePointFilterMode = _source.samplePointFilterMode;
            samplePointIndicesSpec = _source.samplePointIndicesSpec ?? "";
            sampledPointUsage = _source.sampledPointUsage;
            sampledPointSpawnOffset = _source.sampledPointSpawnOffset;
            triggerOnPointArrival = _source.triggerOnPointArrival;
        }

        public bool OverridesProjectileField(SkillProjectile.Field field) =>
            (projectileOverrideFields & field) != 0 || (field == SkillProjectile.Field.Speed && projectileSpeedOverride > 0);

        // A null source restores inheritance. A null prefab or an empty tag list inside a source is a real override.
        public void SetProjectileOverride(SkillProjectile.Field field, SkillProjectile source)
        {
            if (field == SkillProjectile.Field.Speed) projectileSpeedOverride = 0;
            if (source != null)
            {
                projectileOverrides ??= new SkillProjectile();
                projectileOverrides.CopyFieldsFrom(source, field);
                projectileOverrideFields |= field;
            }
            else
            {
                projectileOverrideFields &= ~field;
                if (projectileOverrideFields == SkillProjectile.Field.None) projectileOverrides = null;
                else projectileOverrides?.CopyFieldsFrom(new SkillProjectile(), field);
            }
        }

        public void ClearProjectileOverrides()
        {
            projectileOverrides = null;
            projectileOverrideFields = SkillProjectile.Field.None;
            projectileSpeedOverride = 0;
        }

        public void ResetInputPortSetting()
        {
            inputPort.Clear(); ;
            inputPort.Add(new PortSetting("Action", "ActionIn", new string[2] { "RootOut", "BranchOutAction" }, false));
            CustomInit("Action", ClassName);
            EnsureExecutionConditionPort();
            EnsureStatusRemovalPort();
            if (ClassName == "AreaWarning") AreaWarningAction.EnsureDefaults(this);
            if (ClassName == "ModifySkillCooldown") cooldownModify ??= new SkillCooldownModifySettings();
            if (ClassName == "TriggerDerivedSkill") derivedSkill ??= new DerivedSkillSettings();
            if (ClassName == "HitKnockback")
            {
                knockback ??= new HitKnockbackSettings();
                if (knockback.enableWallCheck)
                {
                    EnsureArrivalPort();
                    outputPort[0].Name = "撞墙触发";
                }
            }
            if (ClassName == "HitBoneTilt") tilt ??= new HitBoneTiltSettings();
            if (ClassName == "HitLag") lag ??= new HitLagSettings();
            if (ClassName == "SelectTarget")
            {
                selectionRules ??= new SkillTargetSelection();
                EnsureArrivalPort();
                outputPort[0].Name = "找到目标时";
            }
            if (ClassName == "CountTargets")
            {
                selectionRules ??= new SkillTargetSelection();
                EnsureArrivalPort();
                outputPort[0].Name = "统计完成后";
            }
            if (ClassName == "LinkEffect") linkEffect ??= new SkillLinkEffectSettings();
            if (ClassName == "SampleAreaPoints")
            {
                areaPointSample ??= new AreaPointSampleSettings();
                EnsureArrivalPort();
                outputPort[0].Name = "每个采样位置";
            }
            if (ClassName == "BoneHitbox")
            {
                boneHitbox ??= new SkillBoneHitbox();
                EnsureArrivalPort();
            }
            if (ClassName == "RedirectProjectile" || SkillProjectile.IsLaunch(this) || SkillProjectile.IsImpactLaunch(this)) EnsureArrivalPort();
        }

        // Append after the class-specific inputs so all existing entity/value port numbers stay valid.
        public int ExecutionConditionPort => inputPort.Count > 0 && inputPort[inputPort.Count - 1].Type == "ConditionIn"
            ? inputPort.Count - 1 : -1;

        public int EnsureExecutionConditionPort()
        {
            if (ExecutionConditionPort < 0)
                inputPort.Add(new PortSetting("动作前置条件", "ConditionIn", new[] { "ConditionOut" }, true));
            return ExecutionConditionPort;
        }

        public void EnsureArrivalPort()
        {
            if (outputPort.Count == 0)
                outputPort.Add(new PortSetting("命中", "BranchOutAction", new[] { "ActionIn", "BranchInAction" }, true));
        }

        public bool ProducesStatusRemovalResult => ClassName == "OverTimeEffect" && IntValues.Count > 0 &&
            IntValues[0] is (int)OverTimeEffectAction.actions.Dispell_Effect or (int)OverTimeEffectAction.actions.Remove_Effect;

        public void EnsureStatusRemovalPort()
        {
            if (!ProducesStatusRemovalResult) return;
            EnsureArrivalPort();
            outputPort[0].Name = "状态移除结算后";
        }

        public bool EmitsSettledHit => IntValues.Count > 0 && IntValues[0] == (int)SkillPlayback.Style.Direct &&
            (ClassName == "SkillImpact" || ClassName == "FormulaImpact" && calculation?.EffectiveMode != SkillCalculation.Mode.NativeGraph);

        internal ulong BoundEntityId(int port, GraphRuntimeState runtime, string defaultRole)
        {
            if (inputPort.Count > port && inputPort[port].Type == "EntityIn" && inputPort[port].uid.Count > 0)
                return SkillPlayback.ReadEntity(this, port, runtime)?.RuntimeId ?? 0;
            return runtime.RootState.InvolvedEntityDic.TryGetValue(defaultRole, out var id) ? id : 0;
        }

        private static int nextExecutionHash;
        internal static int NextExecutionHash()
            => nextExecutionHash = nextExecutionHash == int.MinValue ? -1 : nextExecutionHash - 1;

        public bool ConditionsMet(ref GraphRuntimeState state) => ConditionsMet(ref state, 0);

        public bool ConditionsMet(ref GraphRuntimeState state, uint ordinal)
        {
            if (ExecutionConditionPort < 0) return true;
            var port = inputPort[ExecutionConditionPort];
            if (port.uid.Count == 0) return true;
            if (port.connectedNodes.Count != port.uid.Count) return false;
            var check = state;
            check.Hash = NextExecutionHash();
            check.RootState.RandomKey = state.EventKey.With("condition").With(Uid).With(ordinal);
            // Re-evaluate live attributes for the action as well, with its own random context.
            state.Hash = NextExecutionHash();
            foreach (var condition in port.connectedNodes)
                if (!condition.isConditionActive(check)) return false;
            return true;
        }

        // Reaction conditions keep the input roles of the authored graph. Damage and its
        // downstream events use the roles of the impact, including on a wall branch.
        internal bool ImpactConditionsMet(ref GraphRuntimeState impact, RootRuntimeState? reactionInputs, uint ordinal = 0)
        {
            if (!reactionInputs.HasValue) return ConditionsMet(ref impact, ordinal);
            var conditions = impact;
            conditions.RootState = reactionInputs.Value;
            return ConditionsMet(ref conditions, ordinal);
        }

        public static void ExecuteChecked(NodeBase node, GraphRuntimeState state)
        {
            if (state.isPassiveHost && state.CastInterrupted) return;
            if (node is Action action)
            {
                if (state.sampledPoint.hasValue && action.samplePointFilterMode != SamplePointFilterMode.EveryPoint &&
                    !SampleAreaPointsAction.MatchesPointFilter(action, state.sampledPoint.index, state.sampledPoint.count))
                    return;
                if (!action.ConditionsMet(ref state)) return;
            }
            if (state.RootState.isPassiveDerivedCast || PassiveSkillRunner.HasActivePassives)
            {
                using var scope = CombatPassiveEventBus.Enter(state);
                node?.Execute(state);
            }
            else node?.Execute(state);
        }

        public Action Copy(bool _runtime=false)
        {
            Action _copy = new Action(this);
            if (!_runtime && selectionRules != null)
                _copy.selectionRules = JsonUtility.FromJson<SkillTargetSelection>(JsonUtility.ToJson(selectionRules));
            if (_runtime) _copy.InitRuntimeNodeName();
            _copy.mType = NodeType.Action;
            return _copy;
        }


        public override void Run(GraphInstance instance, GraphRuntimeState state) => RunTimed(instance, state);

        protected void RunTimed(GraphInstance _instance, GraphRuntimeState _runtime, System.Action onComplete = null)
        {
            _runtime.NodeStates[NodeIndex].lastBool = true;
            if (_runtime.isPassiveHost && WaitTime <= 0f && Type == ActionType.Only_Once)
            {
                try
                {
                    if (!_runtime.CastInterrupted) ExecuteChecked(this, _runtime.ForRelease(Uid, 0));
                }
                finally { onComplete?.Invoke(); }
                return;
            }
            _instance.StartActionCoroutine(WaitTime, Type == ActionType.Multiple_Time ? Count : 1, Type == ActionType.For_X_Seconds ? KeepTime : 0F, Type == ActionType.Only_Once ?0.01F:Interval, this, _runtime, onComplete);
        }

        public override void Execute(GraphRuntimeState _runtime)
        {

        }



    }
}
