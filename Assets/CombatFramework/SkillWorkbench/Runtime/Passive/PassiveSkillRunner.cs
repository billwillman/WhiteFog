using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SoftKitty
{
    [DefaultExecutionOrder(115)]
    public sealed class PassiveSkillRunner : MonoBehaviour
    {
        private sealed class Slot
        {
            internal ulong owner, id;
            internal Entity ownerEntity;
            internal PassiveSkillGraph graph;
            internal SkillPassiveBinding lease;
            internal string address;
            internal int scene, level, triggerCount, matchedCounter, frame = -1, frameCount;
            internal uint rollOrdinal;
            internal double cooldown, nextTick = double.PositiveInfinity;
            internal bool entered, evaluating;
            internal readonly Dictionary<ulong, double> targetCooldowns = new();
            internal readonly Dictionary<uint, int> castCounts = new();
            internal HandlerRuntimeState[] handlers;
            internal bool[] latched;
            internal PassiveSkillHost.LatchReset reset;
            internal Dictionary<string, float> variables;
            internal ISkillExternalTargetProvider externalTargets;
        }

        // The no-passive branch reads a primitive without initializing the registry.
        private static class Registry
        {
            internal static readonly Dictionary<ulong, Slot> slots = new();
            internal static Slot[] ordered;
            internal static readonly Dictionary<int, PassiveSkillRunner> scenes = new();
            internal static readonly Dictionary<ulong, ulong> runs = new(); // run -> equipment slot
            internal static readonly Dictionary<ulong, Entity> runOwners = new(); // run -> owner entity
            internal static readonly HashSet<ulong> exiting = new();
            internal static readonly SkillTargetSelection nearest = SkillTargetSelection.CreateForHitReaction();
        }
        private static ulong sequence;
        private static int equippedCount;
        private int sceneId;
        public static bool HasActivePassives => equippedCount > 0;
        public static event System.Action<PassiveTriggeredNotice> OnPassiveTriggered;

        public readonly struct EquippedPassiveInfo
        {
            public readonly ulong SlotId;
            public readonly string Name, Guid, Path;
            public readonly int Level, TriggerCount;
            public readonly float CooldownRemaining;
            internal EquippedPassiveInfo(ulong id, string name, string guid, string path, int level, int count, float remaining)
            { SlotId = id; Name = name; Guid = guid; Path = path; Level = level; TriggerCount = count; CooldownRemaining = remaining; }
        }

        public readonly struct PassiveTriggeredNotice
        {
            public readonly ulong OwnerRuntimeId, TargetRuntimeId, SlotId, RunId;
            public readonly string PassiveName;
            public readonly PassiveTriggerEvent EventType;
            public readonly int Level, TriggerCount, ChainDepth;
            internal PassiveTriggeredNotice(ulong owner, ulong target, ulong slot, ulong run, string name,
                PassiveTriggerEvent type, int level, int count, int depth)
            {
                OwnerRuntimeId = owner; TargetRuntimeId = target; SlotId = slot; RunId = run;
                PassiveName = name; EventType = type; Level = level; TriggerCount = count; ChainDepth = depth;
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetSession()
        {
            sequence = 0;
            OnPassiveTriggered = null;
        }

        private static ulong NextId()
        {
            do { unchecked { ++sequence; } } while (sequence == 0 || Registry.slots.ContainsKey(sequence) || Registry.runs.ContainsKey(sequence));
            return sequence;
        }

        private static PassiveSkillRunner For(Scene scene)
        {
            if (Registry.scenes.TryGetValue(scene.handle, out var runner) && runner) return runner;
            var root = new GameObject("被动技能");
            SceneManager.MoveGameObjectToScene(root, scene);
            runner = root.AddComponent<PassiveSkillRunner>();
            runner.sceneId = scene.handle;
            if (Registry.scenes.Count == 0)
            {
                GameManager.RuntimeEntityUnregistering += OnExit;
                NsLibSkillAssetLoader.BeforeInstanceDestroyed += OnLoaderExit;
            }
            Registry.scenes[scene.handle] = runner;
            return runner;
        }

        private PassiveSkillHost Rent()
        {
            for (int i = 0; i < transform.childCount; ++i)
                if (transform.GetChild(i).TryGetComponent<PassiveSkillHost>(out var host) && host.Idle)
                {
                    host.gameObject.SetActive(true);
                    return host;
                }
            var go = new GameObject("被动图实例");
            go.transform.SetParent(transform, false);
            return go.AddComponent<PassiveSkillHost>();
        }

        public static ulong Equip(ulong ownerRuntimeId, SkillPassiveBinding binding, int skillLevel = 1)
            => Equip(ownerRuntimeId, binding, skillLevel, null);

        public static ulong Equip(ulong ownerRuntimeId, SkillPassiveBinding binding, int skillLevel = 1,
            IReadOnlyList<SkillDynamicVariableOverride> variableOverrides = null, IDictionary<string, float> runtimeVariables = null)
        {
            if (binding == null) return 0;
            var lease = binding.Copy();
            var graph = lease.LoadGraph(out bool release);
            return Add(ownerRuntimeId, graph, skillLevel, lease, release, true, variableOverrides, runtimeVariables);
        }

        public static ulong Equip(ulong ownerRuntimeId, PassiveSkillGraph graph, int skillLevel = 1) =>
            Equip(ownerRuntimeId, graph, skillLevel, true);

        public static ulong Equip(ulong ownerRuntimeId, PassiveSkillGraph graph, int skillLevel = 1,
            IReadOnlyList<SkillDynamicVariableOverride> variableOverrides = null, IDictionary<string, float> runtimeVariables = null)
            => Equip(ownerRuntimeId, graph, skillLevel, true, variableOverrides, runtimeVariables);

        internal static ulong Equip(ulong ownerRuntimeId, PassiveSkillGraph graph, int skillLevel, bool enterImmediately,
            IReadOnlyList<SkillDynamicVariableOverride> variableOverrides = null, IDictionary<string, float> runtimeVariables = null)
        {
            var binding = new SkillPassiveBinding();
#if UNITY_EDITOR
            if (graph)
            {
                binding.path = UnityEditor.AssetDatabase.GetAssetPath(graph);
                if (!string.IsNullOrEmpty(binding.path)) binding.guid = UnityEditor.AssetDatabase.AssetPathToGUID(binding.path);
            }
#endif
            return Add(ownerRuntimeId, graph, skillLevel, binding, false, enterImmediately, variableOverrides, runtimeVariables);
        }

        private static ulong Add(ulong owner, PassiveSkillGraph graph, int level, SkillPassiveBinding lease, bool release, bool enterImmediately,
            IReadOnlyList<SkillDynamicVariableOverride> variableOverrides, IDictionary<string, float> runtimeVariables)
        {
            try
            {
                var ownerEntity = GameManager.GetEntityByRuntimeId(owner);
                if (!graph || graph.entry == null || graph.RootSet == null || Registry.exiting.Contains(owner) ||
                    ownerEntity == null) return 0;
                foreach (var action in graph.RootSet.Actions)
                    if (!PassiveSkillGraph.IsAllowedActionClass(action.ClassName)) return 0;
                var actor = GameManager.FindEntityInstance(owner);
                var runner = For(actor ? actor.gameObject.scene : SceneManager.GetActiveScene());
                var slot = new Slot { id = NextId(), owner = owner, ownerEntity = ownerEntity, graph = graph, scene = runner.sceneId,
                    level = Mathf.Max(1, level), lease = lease,
                    variables = SkillDynamicVariables.BuildEffectiveMap(null, graph.dynamicVariables, variableOverrides,
                        runtimeVariables, isPassive: true) };
                if (release) lease.TryGetAddress(out slot.address);
                Registry.slots.Add(slot.id, slot);
                Registry.ordered = null;
                equippedCount++;
                release = false;
                try { if (enterImmediately && actor && actor.RegisteredRuntimeId == owner) Enter(slot); }
                catch { Unequip(owner, slot.id); throw; }
                return slot.id;
            }
            finally { lease.ReleaseGraph(release); }
        }

        private static void Enter(Slot slot)
        {
            if (slot.entered) return;
            slot.entered = true;
            var entry = slot.graph.entry;
            var ownerEntity = GameManager.GetEntityByRuntimeId(slot.owner) ?? slot.ownerEntity;
            slot.ownerEntity = ownerEntity;
            SkillTagRuntime.BeginPassiveEquipLease(ownerEntity, slot.id, entry.equippedActiveTags);
            if (entry.eventType == PassiveTriggerEvent.OnPeriodicTimer)
                slot.nextTick = CombatClock.Now() + Mathf.Max(.05f, entry.periodicInterval);
            if (entry.eventType != PassiveTriggerEvent.OnBattleEnter) return;
            if (entry.battleEnterDelay > 0) slot.nextTick = CombatClock.Now() + entry.battleEnterDelay;
            else WakeTimer(slot);
        }

        internal static void OnBattleEnter(ulong owner, Scene scene)
        {
            if (!HasActivePassives) return;
            foreach (var slot in Ordered())
                if (slot.owner == owner && Registry.slots.ContainsKey(slot.id))
                {
                    slot.scene = For(scene).sceneId;
                    Enter(slot);
                }
        }

        private static bool Find(ulong owner, ulong id, out Slot slot) =>
            Registry.slots.TryGetValue(id, out slot) && slot.owner == owner;

        public static bool SetLevel(ulong ownerRuntimeId, ulong slotId, int skillLevel)
        {
            if (!Find(ownerRuntimeId, slotId, out var slot)) return false;
            slot.level = Mathf.Max(1, skillLevel);
            return true;
        }

        public static int SetExternalTargets(ulong ownerRuntimeId, ISkillExternalTargetProvider externalTargets)
        {
            int updated = 0;
            foreach (var slot in Registry.slots.Values)
            {
                if (slot.owner == ownerRuntimeId)
                {
                    slot.externalTargets = externalTargets;
                    updated++;
                }
            }
            return updated;
        }

        public static bool Unequip(ulong ownerRuntimeId, ulong slotId)
        {
            if (!Find(ownerRuntimeId, slotId, out var slot)) return false;
            var ownerEntity = GameManager.GetEntityByRuntimeId(ownerRuntimeId) ?? slot.ownerEntity;
            CancelRuns(slot);
            SkillTagRuntime.EndPassiveEquipLease(ownerEntity, slotId);
            Registry.slots.Remove(slotId);
            Registry.ordered = null;
            equippedCount--;
            slot.lease.ReleaseGraph(slot.address != null);
            return true;
        }

        public static int UnequipByGraph(ulong ownerRuntimeId, PassiveSkillGraph graph) =>
            RemoveMatching(ownerRuntimeId, slot => slot.graph == graph);
        public static int UnequipByGuidOrPath(ulong ownerRuntimeId, string guidOrPath) =>
            string.IsNullOrEmpty(guidOrPath) ? 0 : RemoveMatching(ownerRuntimeId, slot =>
                string.Equals(slot.lease.guid, guidOrPath, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(slot.lease.path, guidOrPath, StringComparison.OrdinalIgnoreCase) ||
                slot.lease.TryGetAddress(out var addr) && string.Equals(addr, guidOrPath, StringComparison.OrdinalIgnoreCase));
        public static void ClearEquipped(ulong ownerRuntimeId) => RemoveMatching(ownerRuntimeId, null);

        private static int RemoveMatching(ulong owner, Predicate<Slot> match)
        {
            int count = 0;
            foreach (var slot in new List<Slot>(Registry.slots.Values))
                if (slot.owner == owner && (match == null || match(slot)) && Unequip(owner, slot.id)) count++;
            return count;
        }

        public static int GetEquippedInfos(ulong ownerRuntimeId, List<EquippedPassiveInfo> results)
        {
            results.Clear();
            foreach (var slot in Ordered())
                if (slot.owner == ownerRuntimeId)
                    results.Add(new EquippedPassiveInfo(slot.id, slot.graph.name, slot.lease.guid, slot.lease.path,
                        slot.level, slot.triggerCount, Remaining(slot)));
            return results.Count;
        }
        private static float Remaining(Slot slot) => Mathf.Max(0, (float)(slot.cooldown - CombatClock.Now()));
        public static float GetCooldownRemaining(ulong ownerRuntimeId, ulong slotId) =>
            Find(ownerRuntimeId, slotId, out var slot) ? Remaining(slot) : 0f;
        public static int GetTriggerCount(ulong ownerRuntimeId, ulong slotId) =>
            Find(ownerRuntimeId, slotId, out var slot) ? slot.triggerCount : 0;

        // Snapshot membership for this delivery. An action or a notice listener can change equipment recursively.
        private static Slot[] Ordered()
        {
            var cached = Registry.ordered;
            if (cached != null)
            {
                int i = 1;
                while (i < cached.Length && CompareSlots(cached[i - 1], cached[i]) <= 0) i++;
                if (i >= cached.Length) return cached;
            }
            var result = new Slot[Registry.slots.Count];
            Registry.slots.Values.CopyTo(result, 0);
            Array.Sort(result, CompareSlots);
            return Registry.ordered = result;
        }

        private static int CompareSlots(Slot a, Slot b)
        {
            int priority = b.graph.entry.priority.CompareTo(a.graph.entry.priority);
            return priority != 0 ? priority : a.id.CompareTo(b.id);
        }

        internal static void Dispatch(in PassiveTriggerContext context, bool selfDeath = false)
        {
            if (!HasActivePassives) return;
            int nextDepth = context.PassiveChainDepth + 1;
            if (nextDepth > GameSkillPaths.MaxPassiveChainDepth) return;
            var actor = GameManager.FindEntityInstance(context.SubjectRuntimeId);
            if (!actor) return;
            int scene = actor.gameObject.scene.handle;
            foreach (var slot in Ordered())
            {
                if (!Registry.slots.ContainsKey(slot.id) || slot.scene != scene ||
                    slot.graph.entry.eventType != context.EventType) continue;
                if (context.EventType == PassiveTriggerEvent.OnCombatStage && context.StageTiming == HitReactionSubTiming.LethalHit &&
                    slot.graph.entry.stagePerspective is (PassiveStagePerspective.VictimSelf or PassiveStagePerspective.VictimAnyAlly) &&
                    GameManager.GetEntityByRuntimeId(context.VictimRuntimeId)?.GetAttributeFloat("chp") > 0f) continue;
                if (context.EventType == PassiveTriggerEvent.OnDeathOrKill &&
                    (selfDeath != (slot.graph.entry.deathScope == PassiveDeathScope.SelfLethalOrDeath) ||
                     GameManager.GetEntityByRuntimeId(context.SubjectRuntimeId)?.GetAttributeFloat("chp") > 0f)) continue;
                Evaluate(slot, context);
            }
        }

        private static void Evaluate(Slot slot, PassiveTriggerContext context)
        {
            var entry = slot.graph.entry;
            if (context.SourcePassiveSlotId == slot.id && !(entry.overrideDerivedDamageRule && entry.allowDerivedDamageTrigger)) return;
            var owner = GameManager.GetEntityByRuntimeId(slot.owner);
            int nextDepth = context.PassiveChainDepth + 1;
            if (nextDepth > GameSkillPaths.MaxPassiveChainDepth || owner == null || slot.evaluating) return;
            bool lethalWindow = entry.eventType == PassiveTriggerEvent.OnDeathOrKill && entry.deathScope == PassiveDeathScope.SelfLethalOrDeath ||
                entry.eventType == PassiveTriggerEvent.OnCombatStage && context.StageTiming == HitReactionSubTiming.LethalHit &&
                (entry.stagePerspective == PassiveStagePerspective.VictimSelf || entry.stagePerspective == PassiveStagePerspective.VictimAnyAlly);
            if (!lethalWindow && (!owner.AvailableForInteraction || owner.GetAttributeFloat("chp") <= 0f)) return;
            if (!PassiveEventMatch.Matches(entry, owner, context, out ulong targetId)) return;
            if (entry.concurrencyMode == PassiveConcurrencyMode.IgnoreWhileRunning && Registry.runs.ContainsValue(slot.id)) return;
            if (slot.frame != Time.frameCount) { slot.frame = Time.frameCount; slot.frameCount = 0; }
            double now = CombatClock.Now();
            slot.castCounts.TryGetValue(context.SourceCastVersion, out int castCount);
            if (slot.frameCount >= 64 || now < slot.cooldown || entry.maxTriggersPerBattle > 0 && slot.triggerCount >= entry.maxTriggersPerBattle ||
                context.SourceCastVersion != 0 && entry.maxTriggersPerCast > 0 && castCount >= entry.maxTriggersPerCast ||
                targetId != 0 && slot.targetCooldowns.TryGetValue(targetId, out double end) && now < end) return;

            PassiveSkillHost host = null;
            bool committed = false;
            ulong run = NextId();
            try
            {
                slot.evaluating = true;
                var target = GameManager.GetEntityByRuntimeId(targetId);
                context.OwnerSnapshot = SkillAttributeSnapshot.Capture(owner);
                context.OwnerSnapshot.ExternalTargets = (slot.externalTargets != null
                    ? SkillExternalTargetScope.From(slot.externalTargets, owner)
                    : null) ?? context.SourceSnapshot?.ExternalTargets;
                if (context.TargetSnapshot?.DealerId != targetId)
                    context.TargetSnapshot = target != null ? SkillAttributeSnapshot.Capture(target)
                        : (context.SourceSnapshot?.DealerId == targetId ? context.SourceSnapshot : null);
                context.SlotVariables = slot.variables;
                if (!SkillTagRuntime.CanActivate(owner, slot.graph.tagRules)) return;
                if (entry.conditionAsset && !entry.conditionAsset.Evaluate(in context, owner, target)) return;
                if (!Registry.slots.ContainsKey(slot.id)) return;
                host = Registry.scenes[slot.scene].Rent();
                host.transform.position = context.EventPoint;
                if (!host.Prepare(slot.graph, slot.owner, targetId, run, slot.level, slot.triggerCount + 1, in context,
                    slot.address, ref slot.handlers, ref slot.latched, ref slot.reset) || !Registry.slots.ContainsKey(slot.id)) return;
                if (++slot.matchedCounter < Mathf.Max(1, entry.triggerEveryN)) return;
                slot.matchedCounter = 0;
                if (entry.procChance < 1f && new CombatRoll(context.CombatEventSeed).With("passiveProc").With((uint)slot.id)
                    .With(slot.rollOrdinal++).Unit >= entry.procChance) return;

                if (entry.concurrencyMode == PassiveConcurrencyMode.RestartCurrent) CancelRuns(slot);
                slot.frameCount++;
                slot.triggerCount++;
                slot.cooldown = now + Mathf.Max(0, entry.cooldownSeconds);
                if (entry.perTargetCooldownSeconds > 0 && GameManager.GetEntityByRuntimeId(targetId) != null) slot.targetCooldowns[targetId] = now + entry.perTargetCooldownSeconds;
                if (context.SourceCastVersion != 0 && entry.maxTriggersPerCast > 0) slot.castCounts[context.SourceCastVersion] = castCount + 1;
                Registry.runs.Add(run, slot.id);
                Registry.runOwners[run] = owner;
                committed = true;
                slot.evaluating = false;
                SkillTagRuntime.CancelMatching(owner, slot.graph.tagRules, excludePassiveRunId: run);
                if (IsRunning(run))
                {
                    SkillTagRuntime.BeginPassiveRunLease(owner, run, slot.graph.tagRules);
                    host.Execute(new PassiveTriggeredNotice(slot.owner, targetId, slot.id, run, slot.graph.name, entry.eventType,
                        slot.level, slot.triggerCount, nextDepth));
                    if (IsRunning(run)) host.FinishIfIdle();
                }
            }
            catch (Exception error)
            {
                Debug.LogException(error);
                if (committed && IsRunning(run)) host.Cancel();
            }
            finally
            {
                slot.evaluating = false;
                if (!committed && host) host.Return();
            }
        }

        internal static PassiveSkillHost FindHost(ulong run)
        {
            if (!Registry.runs.TryGetValue(run, out var id) || !Registry.slots.TryGetValue(id, out var slot) ||
                !Registry.scenes.TryGetValue(slot.scene, out var runner) || !runner) return null;
            for (int i = 0; i < runner.transform.childCount; i++)
                if (runner.transform.GetChild(i).TryGetComponent<PassiveSkillHost>(out var host) && host.RunId == run) return host;
            return null;
        }

        internal static void Notify(PassiveTriggeredNotice notice) => OnPassiveTriggered?.Invoke(notice);
        internal static bool IsRunning(ulong run) => Registry.runs.ContainsKey(run);
        internal static void EndRun(ulong run)
        {
            if (run == 0) return;
            Registry.runs.Remove(run);
            if (Registry.runOwners.TryGetValue(run, out var owner))
            {
                Registry.runOwners.Remove(run);
                SkillTagRuntime.EndPassiveRunLease(owner, run);
            }
        }

        internal static void CancelRun(ulong run)
        {
            if (run == 0) return;
            var host = FindHost(run);
            if (host) host.Cancel();
            else EndRun(run);
        }

        private static void CancelRuns(Slot slot)
        {
            if (!Registry.runs.ContainsValue(slot.id) || !Registry.scenes.TryGetValue(slot.scene, out var runner) || !runner) return;
            for (int i = 0; i < runner.transform.childCount; ++i)
                if (runner.transform.GetChild(i).TryGetComponent<PassiveSkillHost>(out var host) &&
                    Registry.runs.TryGetValue(host.RunId, out ulong id) && id == slot.id) host.Cancel();
        }

        private static void WakeTimer(Slot slot)
        {
            var owner = GameManager.GetEntityByRuntimeId(slot.owner);
            if (owner == null) return;
            var externalScope = slot.externalTargets != null ? SkillExternalTargetScope.From(slot.externalTargets, owner) : null;
            var targets = Registry.nearest.PickForCast(owner, null, 1, externalScope);
            var context = CombatPassiveEventBus.Create(slot.graph.entry.eventType, owner, targets.Count == 0 ? 0 : targets[0].RuntimeId);
            Evaluate(slot, context);
        }

        internal static void RearmLatched()
        {
            foreach (var slot in Ordered())
                if (slot.reset != null && Registry.slots.ContainsKey(slot.id)) RearmLatched(slot);
        }

        private static void RearmLatched(Slot slot)
        {
            if (slot.evaluating || slot.reset == null) return;
            var owner = GameManager.GetEntityByRuntimeId(slot.owner);
            if (owner == null) return;
            slot.evaluating = true;
            try
            {
                slot.reset.Evaluate(owner, slot.latched, slot.handlers);
                if (Array.IndexOf(slot.latched, true) < 0) slot.reset = null;
            }
            catch (Exception error) { Debug.LogException(error); }
            finally { slot.evaluating = false; }
        }

        private void Update()
        {
            if (!HasActivePassives) return;
            double now = CombatClock.Now();
            foreach (var slot in Ordered())
            {
                if (slot.scene != sceneId || !Registry.slots.ContainsKey(slot.id)) continue;
                RearmLatched(slot);
                if (double.IsPositiveInfinity(slot.nextTick)) continue;
                slot.nextTick += Time.deltaTime * (1f - UnitHitLagDriver.GetTimeScale(slot.owner));
                if (now < slot.nextTick) continue;
                slot.nextTick = slot.graph.entry.eventType == PassiveTriggerEvent.OnPeriodicTimer ?
                    now + Mathf.Max(.05f, slot.graph.entry.periodicInterval) : double.PositiveInfinity;
                WakeTimer(slot);
            }
        }

        private static void OnExit(ulong owner, EntityComponent actor)
        {
            if (!HasActivePassives) return;
            if (!Registry.exiting.Add(owner)) return;
            try
            {
                ClearEquipped(owner);
                foreach (var slot in Registry.slots.Values) slot.targetCooldowns.Remove(owner);
            }
            finally { Registry.exiting.Remove(owner); }
        }

        private static void OnLoaderExit()
        {
            if (!PassiveSkillRunner.HasActivePassives) return;
            foreach (var slot in new List<Slot>(Registry.slots.Values))
                if (slot.address != null) Unequip(slot.owner, slot.id);
        }

        private void OnDestroy()
        {
            foreach (var slot in new List<Slot>(Registry.slots.Values))
                if (slot.scene == sceneId) Unequip(slot.owner, slot.id);
            Registry.scenes.Remove(sceneId);
            if (Registry.scenes.Count == 0)
            {
                GameManager.RuntimeEntityUnregistering -= OnExit;
                NsLibSkillAssetLoader.BeforeInstanceDestroyed -= OnLoaderExit;
            }
        }
    }
}
