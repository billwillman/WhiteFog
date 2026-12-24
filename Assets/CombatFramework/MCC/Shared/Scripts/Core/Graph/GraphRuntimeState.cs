using UnityEngine;
using System.Collections.Generic;

namespace SoftKitty
{
    // Immutable effective caster attributes for the lifetime of one skill execution.
    public class SkillAttributeSnapshot
    {
        // Install a project-specific snapshot factory at startup if a subclass supplies extra inputs.
        public static System.Func<Entity, SkillAttributeSnapshot> Factory { private get; set; }
        public ulong DealerId { get; }
        internal string EnemyTag { get; }
        internal SkillExternalTargetScope ExternalTargets { get; set; }
        private readonly Dictionary<string, float> values = new Dictionary<string, float>();

        protected SkillAttributeSnapshot(Entity dealer)
        {
            if (dealer == null) throw new System.ArgumentNullException(nameof(dealer));
            DealerId = dealer.RuntimeId;
            EnemyTag = SkillTargetSelection.EnemyTag(dealer);
            foreach (var attribute in GameManager.AttributeData.AttributeList)
                if (!attribute.stringValue) values[attribute.uid] = dealer.GetAttributeFloat(attribute.uid);
        }

        public static SkillAttributeSnapshot Capture(Entity dealer)
        {
            var snapshot = Factory == null ? new SkillAttributeSnapshot(dealer) : Factory(dealer);
            if (snapshot == null || dealer == null || snapshot.DealerId != dealer.RuntimeId)
                throw new System.InvalidOperationException("属性快照必须属于本次施放者。");
            return snapshot;
        }

        public virtual bool TryGetAttribute(string key, out float value) => values.TryGetValue(key, out value);

        public float GetAttribute(string key) => TryGetAttribute(key, out var value)
            ? value : throw new KeyNotFoundException("技能施放快照缺少属性 " + key);

        internal bool IsSource(Entity entity, NodeBase selector)
        {
            if (selector is EntityClass owner)
            {
                if (owner.Type == EntityType.Dealer) return true;
                if (owner.Type == EntityType.Target) return false;
            }
            return entity != null && entity.RuntimeId == DealerId;
        }
    }

    public struct GraphRuntimeState
    {
        private ulong castOwnerId;
        private uint castVersion;
        private static uint nextCastVersion;
        internal uint sourceCastVersion;
        internal PassiveTriggerContext passiveContext;
        public PassiveTriggerContext PassiveContext => passiveContext;
        public SkillAttributeSnapshot TargetSnapshot => passiveContext.TargetSnapshot;
        internal GraphInstance ExecutionHost => isPassiveHost ? PassiveSkillRunner.FindHost(passiveRunId) :
            RootState.RootInstance.GetComponent<GraphInstance>();
        internal bool isPassiveHost, detachedDerived, deathrattleCast, isBuffTick;
        internal bool trackPassiveDerivedFlights;
        internal int[] passiveConditionUpdates;
        internal bool passiveEntryEvaluation => passiveConditionUpdates != null;
        internal ulong passiveRunId;
        internal string passiveGraphAddress;

        // Struct copies (cast, release, selection, flight and direct impact) inherit provenance.
        internal void InheritPassiveSource(in GraphRuntimeState source)
        {
            passiveContext = source.passiveContext;
            RootState.isPassiveDerivedCast = source.RootState.isPassiveDerivedCast;
            RootState.passiveChainDepth = source.RootState.passiveChainDepth;
            detachedDerived = source.detachedDerived;
            passiveGraphAddress = source.passiveGraphAddress;
        }

        internal static uint NextCastVersion()
        {
            if (unchecked(++nextCastVersion) == 0) ++nextCastVersion;
            return nextCastVersion;
        }
        internal int sourceGraphInstanceId;
        internal Vector3 contactDirection;
        internal Vector3? hitPoint, hitOrigin;
        internal SampledPointContext sampledPoint;
        internal int contactNumber;
        private ulong reactionOwnerId, reactionRunId;
        internal ulong TimingOwnerId => reactionOwnerId != 0 ? reactionOwnerId : castOwnerId;
        internal ulong ReactionOwnerId => reactionOwnerId;
        internal ulong ReactionRunId => reactionRunId;
        internal string ReactionGraphAddress;
        internal bool wallReactionBranch;
        internal bool includeWallMotionDuration;

        internal GraphRuntimeState ForWallContact(Vector3 point, Vector3 direction, float remainingDistance)
        {
            var branch = this;
            branch.wallReactionBranch = true;
            branch.Hash = Action.NextExecutionHash();
            if (NodeStates != null) branch.NodeStates = (NodeRuntimeState[])NodeStates.Clone();
            if (HandlerStates != null) branch.HandlerStates = (HandlerRuntimeState[])HandlerStates.Clone();
            var hit = ReactionContext;
            hit.HitPoint = point;
            hit.HitDirection = direction;
            hit.WallRemainingDistance = remainingDistance;
            branch.ReactionContext = hit;
            branch.hitPoint = point;
            branch.hitOrigin = point;
            branch.contactDirection = hit.HitDirection;
            branch.RootState.DynamicVariableDic = new Dictionary<string, float>(RootState.DynamicVariableDic)
            {
                ["hit.wallRemainingDistance"] = remainingDistance
            };
            return branch;
        }
        internal bool CountsWallMotion(Action action) => wallReactionBranch && action.includeInReactionDuration &&
            RootState.RootInstance.GetComponent<GraphInstance>().mGraph is HitReactionGraph graph &&
            !graph.entry.overrideDuration && graph.TargetsVictim(action);

        internal HitReactionContext ReactionContext { get; private set; }
        internal void BindReactionRun(ulong victimRuntimeId, ulong runId)
        {
            reactionOwnerId = victimRuntimeId;
            reactionRunId = runId;
        }
        internal void SetReactionContext(in HitReactionContext context) => ReactionContext = context;

        internal bool AllowsPresentation(ulong actorId) => RootState.isHitReaction && actorId == reactionOwnerId &&
            !CastInterrupted;
        private CombatRoll? releaseKey;
        public SkillAttributeSnapshot CasterSnapshot
        {
            get => RootState.CasterSnapshot;
            internal set => RootState.CasterSnapshot = value;
        }
        internal SkillTargetRoster orderedTargets;
        internal SkillExternalTargetScope externalTargets;
        internal SkillExternalTargetScope EffectiveExternalTargets =>
            externalTargets ?? CasterSnapshot?.ExternalTargets ?? RootState.AttackerSnapshot?.ExternalTargets ?? passiveContext.SourceSnapshot?.ExternalTargets;
        public bool HasExternalTargets => EffectiveExternalTargets != null;
        public int ExternalTargetCount => EffectiveExternalTargets?.Count ?? 0;
        public bool TryGetExternalTargetInfo(Entity target, out SkillExternalTargetInfo info) =>
            TryGetExternalTargetInfo(target != null ? SkillExternalTargetScope.EnsureRuntimeId(target) : 0, out info);
        public bool TryGetExternalTargetInfo(ulong runtimeId, out SkillExternalTargetInfo info)
        {
            var scope = EffectiveExternalTargets;
            if (scope != null) return scope.TryGetInfo(runtimeId, out info);
            info = default;
            return false;
        }
        internal Dictionary<ulong, SkillSocketBake.Playback> socketMotions;
        internal uint releaseOrdinal;

        internal void RecordSocketMotion(Entity actor, string uid, bool virtualClock = false)
        {
            var graph = RootState.RootInstance ? RootState.RootInstance.GetComponent<GraphInstance>()?.mGraph : null;
            if (actor != null && socketMotions != null && graph)
                socketMotions[actor.RuntimeId] = new SkillSocketBake.Playback(
                    graph.GetInstanceID(), uid, Time.time, actor.RuntimeId,
                    virtualClock || GameSkillPaths.PresentationDisabled);
        }
        internal ProjectileContact projectileHit;
        internal ulong selectedTargetId;
        internal SkillTargetRoster selectedTargets;
        internal float[] selectedTargetDistances;
        internal Entity selectedTarget
        {
            get => GameManager.GetEntityByRuntimeId(selectedTargetId);
            set => selectedTargetId = value?.RuntimeId ?? 0;
        }
        internal bool HasSelectedTargets => selectedTargets != null && selectedTargets.Count > 0;
        internal bool ContainsSelectedTarget(Entity target) => target != null && selectedTargets != null && selectedTargets.ContainsId(target.RuntimeId);
        internal void ClearSelectedTargets()
        {
            selectedTargetId = 0;
            selectedTargets = null;
            selectedTargetDistances = null;
        }
        internal ulong GetSelectedTargetIdAt(int ordinal, Action.RosterShortfall shortfall, string consumerUid)
        {
            if (ordinal <= 0) return selectedTargetId;
            if (selectedTargets == null || selectedTargets.Count == 0)
                return selectedTargetId != 0 && (ordinal == 1 || shortfall != Action.RosterShortfall.Skip) ? selectedTargetId : 0UL;
            int index = ordinal - 1;
            if (index < selectedTargets.Count) return selectedTargets.IdAt(index);
            return shortfall switch
            {
                Action.RosterShortfall.Cycle => selectedTargets.IdAt(index % selectedTargets.Count),
                Action.RosterShortfall.Last => selectedTargets.IdAt(selectedTargets.Count - 1),
                Action.RosterShortfall.Random => selectedTargets.IdAt(EventKey.With("selectedListOverflow").With(consumerUid ?? "").Index(selectedTargets.Count)),
                _ => 0UL
            };
        }
        internal Entity GetSelectedTargetAt(int ordinal, Action.RosterShortfall shortfall, string consumerUid)
        {
            ulong id = GetSelectedTargetIdAt(ordinal, shortfall, consumerUid);
            return id == 0 ? null : GameManager.GetEntityByRuntimeId(id);
        }
        internal GraphInstance selectionInstance;
        internal HashSet<ulong> castProjectileHits;
        internal bool projectileContact;
        internal System.Action<int, Entity, float, float> onDamageSettled;
        internal SkillCastTrace trace;
        internal string traceOwner, traceTrigger, traceEmitter;
        internal int traceFlight, traceSegment;

        internal void BeginTracedFlight(string node)
        {
            if (trace == null) return;
            traceEmitter = traceOwner ?? node;
            traceFlight = trace.NextFlight();
        }

        internal void TraceLoss(string node, Entity target, float before, int segment = 0)
        {
            if (trace == null) return;
            float loss = before - target.GetAttributeFloat("chp");
            if (loss > 0) trace.Add(SkillCastTrace.Event.HealthLoss, node, target, this, traceSegment > 0 ? traceSegment : segment, loss);
        }

        internal SkillDamageReport.Cast replay;
        internal HashSet<GraphObject> nativeGraphPath;

        internal void InheritCastOwner(GraphRuntimeState source)
        {
            castOwnerId = source.castOwnerId;
            castVersion = source.castVersion;
            reactionOwnerId = source.reactionOwnerId;
            reactionRunId = source.reactionRunId;
            ReactionContext = source.ReactionContext;
        }
        internal CombatRoll EventKey => releaseKey ?? RootState.RandomKey;
        public bool CastInterrupted => passiveRunId != 0 ? !PassiveSkillRunner.IsRunning(passiveRunId) :
            reactionOwnerId != 0 ? HitReactionRunner.IsReactionInterrupted(reactionOwnerId, reactionRunId) :
            castOwnerId != 0 && (detachedDerived ? GameManager.GetEntityByRuntimeId(castOwnerId) == null :
                GameManager.GetEntityByRuntimeId(castOwnerId)?.CastInterruptionVersion != castVersion);

        internal GraphRuntimeState ForRelease(string nodeUid, uint ordinal)
        {
            var release = this;
            release.releaseOrdinal = ordinal;
            // Shared graph variables retain their once-per-evaluation cache across sibling actions.
            release.releaseKey = EventKey.With("release").With(nodeUid).With(ordinal);
            return release;
        }

        internal GraphRuntimeState ForSelectedTarget(Entity target, string nodeUid, int encounterOrder, int selectedCount = 1,
            float distance = -1f, float nearestDistance = -1f, SkillTargetRoster roster = null, float[] distances = null)
        {
            var branch = this;
            ulong targetId = target?.RuntimeId ?? 0;
            branch.selectedTargetId = targetId;
            branch.selectedTargets = roster ?? (targetId != 0 ? SkillTargetRoster.CaptureIds(new[] { targetId }) : null);
            branch.selectedTargetDistances = distances;
            branch.releaseKey = EventKey.With("select").With(nodeUid).With(target?.CombatRandomId ?? "").With((uint)encounterOrder);
            branch.RootState.InvolvedEntityDic = RootState.InvolvedEntityDic != null
                ? new Dictionary<string, ulong>(RootState.InvolvedEntityDic) : new Dictionary<string, ulong>();
            branch.RootState.DynamicVariableDic = RootState.DynamicVariableDic != null
                ? new Dictionary<string, float>(RootState.DynamicVariableDic) : new Dictionary<string, float>();
            branch.RootState.DynamicVariableDic[SkillDynamicVariables.SelectedTargetCountKey] = Mathf.Max(0, selectedCount);
            branch.RootState.DynamicVariableDic[SkillDynamicVariables.SelectedTargetDistanceKey] = distance;
            branch.RootState.DynamicVariableDic[SkillDynamicVariables.SelectedNearestDistanceKey] = nearestDistance >= 0f ? nearestDistance : distance;
            if (HandlerStates != null) branch.HandlerStates = (HandlerRuntimeState[])HandlerStates.Clone();
            if (NodeStates != null)
            {
                branch.NodeStates = (NodeRuntimeState[])NodeStates.Clone();
                for (int i = 0; i < branch.NodeStates.Length; i++) branch.NodeStates[i].lastHash = ~Hash;
            }
            return branch;
        }

        internal GraphRuntimeState ForSelectedTargetList(string nodeUid, SkillTargetRoster roster, float[] distances, float nearestDistance)
        {
            var branch = this;
            int count = roster?.Count ?? 0;
            ulong firstId = count > 0 ? roster.IdAt(0) : 0UL;
            var firstEntity = firstId != 0 ? GameManager.GetEntityByRuntimeId(firstId) : null;
            float firstDistance = distances != null && distances.Length > 0 ? distances[0] : -1f;
            branch.selectedTargetId = firstId;
            branch.selectedTargets = roster;
            branch.selectedTargetDistances = distances;
            branch.releaseKey = EventKey.With("selectList").With(nodeUid).With(firstEntity?.CombatRandomId ?? "").With((uint)Mathf.Max(0, count));
            branch.RootState.InvolvedEntityDic = RootState.InvolvedEntityDic != null
                ? new Dictionary<string, ulong>(RootState.InvolvedEntityDic) : new Dictionary<string, ulong>();
            branch.RootState.DynamicVariableDic = RootState.DynamicVariableDic != null
                ? new Dictionary<string, float>(RootState.DynamicVariableDic) : new Dictionary<string, float>();
            branch.RootState.DynamicVariableDic[SkillDynamicVariables.SelectedTargetCountKey] = Mathf.Max(0, count);
            branch.RootState.DynamicVariableDic[SkillDynamicVariables.SelectedTargetDistanceKey] = firstDistance;
            branch.RootState.DynamicVariableDic[SkillDynamicVariables.SelectedNearestDistanceKey] = nearestDistance;
            if (HandlerStates != null) branch.HandlerStates = (HandlerRuntimeState[])HandlerStates.Clone();
            if (NodeStates != null)
            {
                branch.NodeStates = (NodeRuntimeState[])NodeStates.Clone();
                for (int i = 0; i < branch.NodeStates.Length; i++) branch.NodeStates[i].lastHash = ~Hash;
            }
            return branch;
        }

        internal GraphRuntimeState ForCountedTargets(string nodeUid, int countedTargets, float nearestDistance = -1f)
        {
            var branch = this;
            branch.releaseKey = EventKey.With("countTargets").With(nodeUid).With((uint)Mathf.Max(0, countedTargets));
            branch.RootState.InvolvedEntityDic = RootState.InvolvedEntityDic != null
                ? new Dictionary<string, ulong>(RootState.InvolvedEntityDic) : new Dictionary<string, ulong>();
            branch.RootState.DynamicVariableDic = RootState.DynamicVariableDic != null
                ? new Dictionary<string, float>(RootState.DynamicVariableDic) : new Dictionary<string, float>();
            branch.RootState.DynamicVariableDic[SkillDynamicVariables.CountedTargetCountKey] = Mathf.Max(0, countedTargets);
            branch.RootState.DynamicVariableDic[SkillDynamicVariables.CountedNearestDistanceKey] = countedTargets > 0 ? nearestDistance : -1f;
            if (HandlerStates != null) branch.HandlerStates = (HandlerRuntimeState[])HandlerStates.Clone();
            if (NodeStates != null)
            {
                branch.NodeStates = (NodeRuntimeState[])NodeStates.Clone();
                for (int i = 0; i < branch.NodeStates.Length; i++) branch.NodeStates[i].lastHash = ~Hash;
            }
            return branch;
        }

        internal GraphRuntimeState ForSampledPoint(string nodeUid, uint centerOrdinal, in SampledPointContext point)
        {
            var branch = this;
            branch.Hash = Action.NextExecutionHash();
            branch.sampledPoint = point;
            if (point.centerEntityId != 0 && branch.selectedTargetId == 0)
                branch.selectedTargetId = point.centerEntityId;
            branch.releaseKey = EventKey.With("samplePoint").With(nodeUid).With(centerOrdinal).With((uint)Mathf.Max(0, point.index));
            branch.RootState.InvolvedEntityDic = RootState.InvolvedEntityDic != null
                ? new Dictionary<string, ulong>(RootState.InvolvedEntityDic) : new Dictionary<string, ulong>();
            branch.RootState.DynamicVariableDic = RootState.DynamicVariableDic != null
                ? new Dictionary<string, float>(RootState.DynamicVariableDic) : new Dictionary<string, float>();
            branch.RootState.DynamicVariableDic[SkillDynamicVariables.SamplePointIndexKey] = Mathf.Max(0, point.index);
            branch.RootState.DynamicVariableDic[SkillDynamicVariables.SamplePointCountKey] = Mathf.Max(0, point.count);
            branch.RootState.DynamicVariableDic[SkillDynamicVariables.SamplePointDistanceKey] = Mathf.Max(0f, point.distance);
            if (HandlerStates != null) branch.HandlerStates = (HandlerRuntimeState[])HandlerStates.Clone();
            if (NodeStates != null)
            {
                branch.NodeStates = (NodeRuntimeState[])NodeStates.Clone();
                for (int i = 0; i < branch.NodeStates.Length; i++) branch.NodeStates[i].lastHash = 0;
            }
            return branch;
        }

        internal void SetContactKey(string targetId, int ordinal = 0)
        {
            var key = EventKey.With("contact").With(targetId);
            RootState.RandomKey = ordinal > 0 ? key.With((uint)ordinal) : key;
            releaseKey = null;
        }

        public GraphRuntimeState ForCast(Entity owner, SkillAttributeSnapshot snapshot = null)
        {
            var cast = this;
            cast.castOwnerId = owner?.RuntimeId ?? 0;
            cast.castVersion = owner?.CastInterruptionVersion ?? 0;
            if (owner != null || sourceCastVersion == 0) cast.sourceCastVersion = NextCastVersion();
            cast.CasterSnapshot = snapshot ?? (owner == null ? CasterSnapshot : SkillAttributeSnapshot.Capture(owner));
            if (cast.CasterSnapshot != null && cast.externalTargets != null && cast.CasterSnapshot.ExternalTargets == null)
                cast.CasterSnapshot.ExternalTargets = cast.externalTargets;
            else if (cast.externalTargets == null && cast.CasterSnapshot?.ExternalTargets != null)
                cast.externalTargets = cast.CasterSnapshot.ExternalTargets;
            cast.projectileContact = false;
            // Pooled emitters may acquire a different target and skill level while this timeline waits.
            cast.RootState.InvolvedEntityDic = new Dictionary<string, ulong>(RootState.InvolvedEntityDic);
            cast.RootState.DynamicVariableDic = new Dictionary<string, float>(RootState.DynamicVariableDic);
            return cast;
        }

        internal GraphRuntimeState ForFlight()
        {
            var flight = ForCast(null);
            flight.passiveRunId = 0;
            flight.trackPassiveDerivedFlights = false;
            flight.isPassiveHost = false;
            flight.contactDirection = default;
            flight.hitPoint = flight.hitOrigin = null;
            flight.contactNumber = 0;
            if (RootState.isHitReaction)
            {
                flight.EnsureCasterSnapshot(GameManager.GetEntityByRuntimeId(reactionOwnerId) ?? RootState.GetInvolvedEntity("Dealer"));
                flight.RootState.isHitReaction = false;
                flight.RootState.AttackerSnapshot = null;
                flight.RootState.hitReactionDepth = RootState.hitReactionDepth + 1;
            }
            // A counter-impact already has damage roles but still belongs to the reaction until release.
            if (RootState.isHitReaction || flight.ReactionOwnerId != 0)
            {
                flight.BindReactionRun(0, 0);
                flight.ReactionContext = default;
                flight.wallReactionBranch = false;
                flight.includeWallMotionDuration = false;
            }
            flight.RootState.PassiveTargetSnapshot = null;
            flight.RootState.PassiveFormulaReadsTargetSnapshot = false;
            flight.RootState.RootInstance = null;
            flight.selectionInstance = null;
            return flight;
        }

        internal ulong ResolvePortEntityId(Action action, int port, string defaultRole)
        {
            if (action.inputPort.Count > port && action.inputPort[port].Type == "EntityIn" && action.inputPort[port].connectedNodes.Count > 0)
            {
                var selector = AttributeSelector(action.inputPort[port].connectedNodes[0]);
                return ResolveSelectorId(selector?.GetEntity(this), selector);
            }
            return RootState.InvolvedEntityDic != null && RootState.InvolvedEntityDic.TryGetValue(defaultRole, out var id) ? id : 0;
        }

        internal bool TryPrepareImpact(Action action, Entity source, Entity target, out GraphRuntimeState impact)
        {
            impact = this;
            if (isPassiveHost)
            {
                ulong sourceId = source?.RuntimeId ?? ResolvePortEntityId(action, 1, "Dealer");
                ulong targetId = target?.RuntimeId ?? ResolvePortEntityId(action, 2, "Target");
                var passiveSnap = ResolvePassiveActionSnapshot(action.passiveSnapshotMode, sourceId, source);
                if (passiveSnap == null) return false;
                impact.CasterSnapshot = passiveSnap;
                impact.RootState.InvolvedEntityDic = new Dictionary<string, ulong>(RootState.InvolvedEntityDic) {
                    ["Dealer"] = sourceId, ["Target"] = targetId
                };
                bool targetMatchesSource = action.passiveSnapshotMode == PassiveSnapshotMode.SourceSnapshotOrLive &&
                    passiveContext.SourceSnapshot?.DealerId == targetId;
                impact.RootState.PassiveTargetSnapshot = targetMatchesSource ? passiveContext.SourceSnapshot :
                    (passiveContext.TargetSnapshot?.DealerId == targetId ? passiveContext.TargetSnapshot :
                     passiveContext.SourceSnapshot?.DealerId == targetId ? passiveContext.SourceSnapshot : null);
                impact.RootState.PassiveFormulaReadsTargetSnapshot = targetMatchesSource;
                return true;
            }
            if (!RootState.isHitReaction) return source != null || HasDetachedDealer(action);

            var snapshot = RootState.AttackerSnapshot;
            bool originalAttacker = target?.RuntimeId == ReactionOwnerId && source?.RuntimeId != ReactionOwnerId &&
                snapshot != null &&
                (source != null ? source.RuntimeId == snapshot.DealerId :
                    action.inputPort[1].connectedNodes.Count == 1 &&
                    AttributeSelector(action.inputPort[1].connectedNodes[0]) is EntityClass { Type: EntityType.Target });
            if (source == null && !originalAttacker) return false;
            impact.CasterSnapshot = originalAttacker ? snapshot : SkillAttributeSnapshot.Capture(source);
            impact.RootState.InvolvedEntityDic = new Dictionary<string, ulong>(RootState.InvolvedEntityDic) {
                ["Dealer"] = impact.CasterSnapshot.DealerId, ["Target"] = target?.RuntimeId ?? 0
            };
            impact.RootState.isHitReaction = false;
            impact.RootState.AttackerSnapshot = null;
            impact.RootState.hitReactionDepth++;
            return true;
        }

        internal bool HasDetachedDealer(Action action)
        {
            if ((!projectileContact && !isBuffTick) || CasterSnapshot == null) return false;
            var bindings = action.inputPort[1].connectedNodes;
            return bindings.Count == 1 && AttributeSelector(bindings[0]) is EntityClass role && role.Type == EntityType.Dealer;
        }

        internal void EnsureCasterSnapshot(Entity dealer)
        {
            if (dealer != null && CasterSnapshot == null)
                CasterSnapshot = SkillAttributeSnapshot.Capture(dealer);
            if (CasterSnapshot != null && externalTargets != null && CasterSnapshot.ExternalTargets == null)
                CasterSnapshot.ExternalTargets = externalTargets;
        }

        internal NodeBase AttributeSelector(NodeBase selector)
        {
            while (selector is Branch branch && branch.Type == BranchType.Entity)
            {
                var links = branch.inputPort[branch.AllConditionMatch(this) ? 1 : 2].connectedNodes;
                if (links.Count == 0) return null;
                selector = links[0];
            }
            return selector;
        }

        internal SkillAttributeSnapshot ResolvePassiveActionSnapshot(PassiveSnapshotMode mode, ulong actorId, Entity actor)
        {
            if (actorId == 0 && actor != null) actorId = actor.RuntimeId;
            if (mode == PassiveSnapshotMode.SourceSnapshotOrLive && actorId != 0 && passiveContext.SourceSnapshot?.DealerId == actorId)
                return passiveContext.SourceSnapshot;
            if (actor != null) return SkillAttributeSnapshot.Capture(actor);
            if (actorId != 0)
            {
                if (passiveContext.SourceSnapshot?.DealerId == actorId) return passiveContext.SourceSnapshot;
                if (passiveContext.TargetSnapshot?.DealerId == actorId) return passiveContext.TargetSnapshot;
                if (CasterSnapshot?.DealerId == actorId) return CasterSnapshot;
            }
            return null;
        }

        private ulong ResolveSelectorId(Entity entity, NodeBase selector)
        {
            if (entity != null) return entity.RuntimeId;
            if (selector is EntityClass role)
            {
                if (role.Type == EntityType.Dealer) return RootState.InvolvedEntityDic != null && RootState.InvolvedEntityDic.TryGetValue("Dealer", out var d) ? d : 0;
                if (role.Type == EntityType.Target) return RootState.InvolvedEntityDic != null && RootState.InvolvedEntityDic.TryGetValue("Target", out var t) ? t : 0;
                if (role.Type == EntityType.SelectedTarget)
                    return role.selectedListIndex <= 0 ? selectedTargetId : GetSelectedTargetIdAt(role.selectedListIndex, role.selectedListShortfall, role.Uid);
            }
            return 0;
        }

        internal SkillAttributeSnapshot ResolvePassiveNodeSnapshot(Entity entity, NodeBase selector, PassiveSnapshotMode mode)
        {
            ulong id = ResolveSelectorId(entity, selector);
            if (id == 0) return null;
            if (mode == PassiveSnapshotMode.SourceSnapshotOrLive && passiveContext.SourceSnapshot?.DealerId == id)
                return passiveContext.SourceSnapshot;
            if (entity != null) return null;
            if (passiveContext.SourceSnapshot?.DealerId == id) return passiveContext.SourceSnapshot;
            if (passiveContext.TargetSnapshot?.DealerId == id) return passiveContext.TargetSnapshot;
            if (RootState.PassiveTargetSnapshot?.DealerId == id) return RootState.PassiveTargetSnapshot;
            if (CasterSnapshot?.DealerId == id) return CasterSnapshot;
            return null;
        }

        internal bool HasNodeSnapshotFor(Entity entity, NodeBase selector, PassiveSnapshotMode mode) =>
            isPassiveHost ? ResolvePassiveNodeSnapshot(entity, selector, mode) != null : HasSnapshotFor(entity, selector);

        internal float ReadNodeAttribute(Entity entity, NodeBase selector, string key, PassiveSnapshotMode mode)
        {
            if (isPassiveHost)
            {
                var snap = ResolvePassiveNodeSnapshot(entity, selector, mode);
                if (snap != null) return snap.GetAttribute(key);
                if (entity == null) return 0f;
                AttributeObject.RequireDefinition(key, selector?.Uid ?? "属性读取");
                return entity.GetAttributeFloat(key);
            }
            return ReadAttribute(entity, selector, key);
        }

        public bool HasSnapshotFor(Entity entity, NodeBase selector)
        {
            if (!RootState.isHitReaction)
            {
                if (CasterSnapshot != null && CasterSnapshot.IsSource(entity, selector)) return true;
                return RootState.PassiveTargetSnapshot != null && selector is EntityClass { Type: EntityType.Target } &&
                    (entity == null || RootState.PassiveFormulaReadsTargetSnapshot) &&
                    RootState.InvolvedEntityDic != null && RootState.InvolvedEntityDic.TryGetValue("Target", out var tid) &&
                    tid == RootState.PassiveTargetSnapshot.DealerId;
            }
            if (RootState.AttackerSnapshot == null) return false;
            if (selector is EntityClass role)
            {
                if (role.Type == EntityType.Target) return true;
                if (role.Type == EntityType.Dealer) return false;
            }
            return entity != null && entity.RuntimeId == RootState.AttackerSnapshot.DealerId;
        }

        public float ReadAttribute(Entity entity, NodeBase selector, string key)
        {
            if (HasSnapshotFor(entity, selector))
            {
                if (RootState.isHitReaction) return RootState.AttackerSnapshot.GetAttribute(key);
                if (CasterSnapshot != null && CasterSnapshot.IsSource(entity, selector)) return CasterSnapshot.GetAttribute(key);
                return RootState.PassiveTargetSnapshot.GetAttribute(key);
            }
            if ((RootState.isHitReaction || RootState.isPassiveDerivedCast) && entity == null) return 0f;
            AttributeObject.RequireDefinition(key, selector?.Uid ?? "属性读取");
            return entity.GetAttributeFloat(key);
        }

        public int Hash;
        public RootRuntimeState RootState;
        public NodeRuntimeState [] NodeStates;
        public HandlerRuntimeState[] HandlerStates;

        
    }
}
