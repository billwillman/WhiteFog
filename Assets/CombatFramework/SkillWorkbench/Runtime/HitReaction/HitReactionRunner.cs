using System;
using System.Collections.Generic;
using Taco.Gameplay;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SoftKitty
{
    [DefaultExecutionOrder(120)]
    public sealed class HitReactionRunner : MonoBehaviour
    {
        private struct Run
        {
            public int priority, frame;
            public double endsAt;
            public bool manual, overlay;
            public string tag;
            public HashSet<ulong> motionActors;
            public uint nextWall;
            public Dictionary<uint, (GraphRuntimeState state, PortSetting output)> walls;
        }

        private sealed class VictimState
        {
            public int scene;
            public readonly Dictionary<ulong, Run> runs = new();
            public readonly Dictionary<string, (int count, bool added)> tags = new();
            public int? lastPriority;
            public double lastTime;
            public ulong latestRunId;
        }

        private static readonly Dictionary<ulong, VictimState> victims = new();
        private static readonly Dictionary<int, HitReactionRunner> scenes = new();
        private static ulong sequence;
        private static bool clearing;
        private int sceneId;
        private readonly List<ulong> actorIds = new();
        private readonly List<ulong> runIds = new();
        public static event System.Action<ulong, ulong, HitReactionEndReason> OnReactionEnded;
        public static event System.Action<ulong> OnAllReactionsEnded;

        private static readonly HashSet<ulong> exiting = new();

        private static void OnEntityExit(ulong owner, EntityComponent actor)
        {
            if (!exiting.Add(owner)) return;
            try
            {
                if (actor && actor.TryGetComponent<HitReactionClipPlayer>(out var player)) player.OnActorExit(owner);
                UnitHitBoneTiltDriver.Clear(owner, actor);
                UnitHitLagDriver.Clear(owner, actor);
                ClearVictim(owner);
            }
            finally { exiting.Remove(owner); }
        }

        internal static HitReactionRunner For(Scene scene)
        {
            if (!scenes.TryGetValue(scene.handle, out var runner) || !runner)
            {
                var root = new GameObject("受击处理");
                SceneManager.MoveGameObjectToScene(root, scene);
                runner = root.AddComponent<HitReactionRunner>();
                runner.sceneId = scene.handle;
                if (scenes.Count == 0) GameManager.RuntimeEntityUnregistering += OnEntityExit;
                scenes[scene.handle] = runner;
            }
            return runner;
        }

        private HitReactionHost Rent()
        {
            for (int i = 0; i < transform.childCount; ++i)
                if (transform.GetChild(i).TryGetComponent<HitReactionHost>(out var host) && host.Idle)
                {
                    host.gameObject.SetActive(true);
                    return host;
                }
            var go = new GameObject("受击图实例");
            go.transform.SetParent(transform, false);
            return go.AddComponent<HitReactionHost>();
        }

        public static bool TryStart(SkillHitReactionBinding binding, in HitReactionContext context, out ulong runId)
        {
            runId = 0;
            if (binding == null) return false;
            var lease = binding.Copy();
            var graph = lease.LoadGraph(out var release);
            return StartRun(graph, context, lease, release, out runId);
        }

        public static bool TryStartByKey(string key, in HitReactionContext context, string sourceLabel, out ulong runId)
        {
            runId = 0;
            ulong owner = context.VictimRuntimeId;
            if (clearing || owner == 0 || exiting.Contains(owner) || !GameManager.FindEntityInstance(owner)) return false;
            if (string.IsNullOrWhiteSpace(key))
            {
                Debug.LogError($"[HitReaction] 受击反馈节点未填写受击 Key（来源：{sourceLabel}）");
                return false;
            }

            var paths = GameSkillPaths.Current;
            var character = paths ? paths.FindCharacterForVictim(owner) : null;
            string entityUid = GameManager.GetEntityByRuntimeId(owner)?.uid ?? "";
            if (!character)
            {
                Debug.LogError($"[HitReaction] 受击实体 '{entityUid}' (RuntimeId={owner}) 未配置角色资产 (SkillLibraryCharacter)，无法解析受击 Key '{key}'（来源：{sourceLabel}）");
                return false;
            }
            if (!character.TryFindHitReactionSlot(key, out var slot))
            {
                Debug.LogError($"[HitReaction] 角色 '{character.name}' (entityUid='{entityUid}') 未配置受击 Key '{key}'（来源：{sourceLabel}）");
                return false;
            }
            if (slot.ignore) return false;
            if (slot.binding == null || !slot.binding.HasValue)
            {
                Debug.LogError($"[HitReaction] 角色 '{character.name}' (entityUid='{entityUid}') 的受击 Key '{key}' 未绑定受击图资产（来源：{sourceLabel}）");
                return false;
            }

            var lease = slot.binding.Copy();
            var graph = lease.LoadGraph(out var release);
            if (!graph)
            {
                lease.ReleaseGraph(release);
                Debug.LogError($"[HitReaction] 角色 '{character.name}' 的受击 Key '{key}' 受击图加载失败（path='{lease.path}', guid='{lease.guid}'，来源：{sourceLabel}）");
                return false;
            }
            return StartRun(graph, context, lease, release, out runId);
        }

        public static bool TryStart(HitReactionGraph graph, in HitReactionContext context, out ulong runId) =>
            StartRun(graph, context, null, false, out runId);

        private static bool StartRun(HitReactionGraph graph, HitReactionContext context,
            SkillHitReactionBinding lease, bool release, out ulong runId)
        {
            runId = 0;
            ulong owner = context.VictimRuntimeId;
            HitReactionHost host = null;
            try
            {
                var actor = GameManager.FindEntityInstance(owner);
                if (clearing || exiting.Contains(owner) || !actor || !graph || graph.entry == null || context.ReactionDepth < 0 ||
                    context.ReactionDepth > GameSkillPaths.MaxReactionChainDepth) return false;
                var entry = graph.entry;
                if (!context.Victim.AllowsHitReaction(context) ||
                    (entry.conditionAsset && !entry.conditionAsset.Evaluate(context, context.Victim, context.Attacker))) return false;
                if (!GameManager.FindEntityInstance(owner)) return false;
                victims.TryGetValue(owner, out var state);
                double now = CombatClock.Now();
                if (!CanEnter(state, entry, now)) return false;
                if (context.AttackerSnapshot == null && context.Attacker != null)
                    context.AttackerSnapshot = SkillAttributeSnapshot.Capture(context.Attacker);
                context.FreezeDirection();
                var runner = For(actor.gameObject.scene);
                host = runner.Rent();
                host.transform.position = context.HitPoint;
                ulong id = unchecked(++sequence);
                if (id == 0) id = ++sequence;
                bool transfer = release;
                release = false;
                if (!host.Prepare(graph, context, id, lease, transfer)) return false;

                if (!GameManager.FindEntityInstance(owner)) return false;
                victims.TryGetValue(owner, out state);
                if (!CanEnter(state, entry, now)) return false;
                state ??= new VictimState { scene = runner.sceneId };
                victims[owner] = state;
                var replaced = new List<ulong>();
                if (entry.reentryPolicy == HitReactionReentryPolicy.ByPriority)
                {
                    foreach (var pair in state.runs)
                        if (!pair.Value.overlay) replaced.Add(pair.Key);
                    state.lastPriority = entry.priority;
                    state.lastTime = now;
                }
                double endsAt = now + graph.ResolveDuration();
                string tag = AcquireTag(state, context.Victim, entry.scopedReactionTag);
                state.runs.Add(id, new Run {
                    priority = entry.priority, manual = entry.overrideDuration, tag = tag,
                    overlay = entry.reentryPolicy == HitReactionReentryPolicy.AdditiveOverlay,
                    frame = Time.frameCount, endsAt = endsAt
                });
                state.latestRunId = runId = id;
                foreach (var old in replaced) Cancel(owner, old, HitReactionEndReason.InterruptedByHigherReaction);
                if (entry.interruptCastOnEnter && !IsReactionInterrupted(owner, id))
                    HitReactionClipPlayer.InterruptActiveCast(actor);
                if (!IsReactionInterrupted(owner, id)) host.Execute();
                return true;
            }
            catch
            {
                if (runId != 0) Cancel(owner, runId, HitReactionEndReason.InterruptedByHigherReaction);
                throw;
            }
            finally
            {
                if (host && runId == 0) host.Return();
                lease?.ReleaseGraph(release);
            }
        }

        private static bool CanEnter(VictimState state, HitReactionEntrySettings entry, double now)
        {
            if (state == null || entry.reentryPolicy == HitReactionReentryPolicy.AdditiveOverlay) return true;
            if (entry.reentryPolicy == HitReactionReentryPolicy.IgnoreWhilePlaying) return state.runs.Count == 0;
            int? highest = null;
            foreach (var run in state.runs.Values)
                if (!run.overlay && (!highest.HasValue || run.priority > highest.Value)) highest = run.priority;
            if (highest.HasValue && entry.priority != highest.Value) return entry.priority > highest.Value;
            return state.lastPriority != entry.priority || now - state.lastTime >= entry.minTriggerInterval;
        }

        private static string AcquireTag(VictimState state, Entity victim, string tag)
        {
            if (string.IsNullOrEmpty(tag)) return null;
            var library = GameplayTagData.Shared;
            var definition = library?.Find(tag) ?? library?.FromStorage(tag);
            if (definition == null && library)
                foreach (var item in library.Definitions)
                    if (item.Name == tag) { definition = item; break; }
            string key = definition?.StorageKey ?? tag;
            if (!state.tags.TryGetValue(key, out var hold))
            {
                hold.added = !victim.Tags.Contains(key);
                if (hold.added)
                {
                    if (definition != null) UnitGameplayTags.Set(victim, definition.Guid, false);
                    else victim.Tags.Add(key);
                }
            }
            state.tags[key] = (++hold.count, hold.added);
            return key;
        }

        public static bool IsReactionInterrupted(ulong victimRuntimeId, ulong runId) =>
            !victims.TryGetValue(victimRuntimeId, out var state) || !state.runs.ContainsKey(runId) || !GameManager.FindEntityInstance(victimRuntimeId);

        // The run owns graph continuations. Each moving actor carries only its numeric ticket.
        internal static uint RegisterWallOutput(GraphRuntimeState state, PortSetting output)
        {
            if (!victims.TryGetValue(state.ReactionOwnerId, out var victim) ||
                !victim.runs.TryGetValue(state.ReactionRunId, out var run)) return 0;
            run.walls ??= new Dictionary<uint, (GraphRuntimeState, PortSetting)>();
            do { unchecked { ++run.nextWall; } } while (run.nextWall == 0 || run.walls.ContainsKey(run.nextWall));
            run.walls.Add(run.nextWall, (state, output));
            victim.runs[state.ReactionRunId] = run;
            return run.nextWall;
        }

        internal static void CompleteWallOutput(ulong owner, ulong id, uint ticket, Vector3 point = default,
            Vector3 normal = default, float remaining = 0f)
        {
            if (ticket == 0 || !victims.TryGetValue(owner, out var victim) || !victim.runs.TryGetValue(id, out var run) ||
                !run.walls.TryGetValue(ticket, out var branch)) return;
            run.walls.Remove(ticket);
            if (normal == Vector3.zero || branch.state.CastInterrupted) return;
            var state = branch.state.ForWallContact(point, normal, remaining);
            state.RootState.RootInstance.GetComponent<GraphInstance>().RunWallContact(branch.output, state);
        }

        internal static void TrackMotion(ulong owner, ulong runId, ulong actor)
        {
            if (!victims.TryGetValue(owner, out var state) || !state.runs.TryGetValue(runId, out var run)) return;
            (run.motionActors ??= new HashSet<ulong>()).Add(actor);
            state.runs[runId] = run;
        }

        public static void ExtendActiveReactionDuration(ulong victimRuntimeId, ulong runId, float requiredRemainingSeconds)
        {
            if (!victims.TryGetValue(victimRuntimeId, out var state) || !state.runs.TryGetValue(runId, out var run) || run.manual) return;
            run.endsAt = Math.Max(run.endsAt, CombatClock.Now() + requiredRemainingSeconds);
            state.runs[runId] = run;
        }

        public static void Cancel(ulong owner, ulong id, HitReactionEndReason reason = HitReactionEndReason.InterruptedByHigherReaction)
        {
            if (!victims.TryGetValue(owner, out var state) || !state.runs.TryGetValue(id, out var run)) return;
            state.runs.Remove(id);
            UnitHitBoneTiltDriver.EndRun(owner, id);
            if (run.motionActors != null)
                foreach (var actorId in run.motionActors)
                {
                    UnitHitBoneTiltDriver.EndRun(actorId, id);
                    var actor = GameManager.FindEntityInstance(actorId);
                    if (actor && actor.TryGetComponent<HitReactionClipPlayer>(out var player)) player.EndRun(owner, id, reason);
                }
            if (run.tag != null && state.tags.TryGetValue(run.tag, out var hold))
            {
                if (--hold.count > 0) state.tags[run.tag] = hold;
                else
                {
                    state.tags.Remove(run.tag);
                    var unit = GameManager.GetEntityByRuntimeId(owner);
                    int index = hold.added && unit != null ? unit.Tags.IndexOf(run.tag) : -1;
                    if (index >= 0) UnitGameplayTags.RemoveAt(unit, index);
                }
            }
            bool last = state.runs.Count == 0;
            ulong lastEntry = state.latestRunId;
            if (OnReactionEnded != null)
                foreach (System.Action<ulong, ulong, HitReactionEndReason> listener in OnReactionEnded.GetInvocationList())
                    try { listener(owner, id, reason); }
                    catch (Exception error) { Debug.LogException(error); }
            SendEndEvent(owner, "HitReactionEnd");
            if (!last || lastEntry != state.latestRunId || state.runs.Count != 0) return;
            if (OnAllReactionsEnded != null)
                foreach (System.Action<ulong> listener in OnAllReactionsEnded.GetInvocationList())
                    try { listener(owner); }
                    catch (Exception error) { Debug.LogException(error); }
            if (lastEntry == state.latestRunId && state.runs.Count == 0) SendEndEvent(owner, "AllHitReactionsEnd");
        }

        private static void SendEndEvent(ulong owner, string eventName)
        {
            try { GameManager.GetEntityByRuntimeId(owner)?.OnEntityEvent(eventName, 0f, null, false); }
            catch (Exception error) { Debug.LogException(error); }
        }

        private void Update()
        {
            if (TryGetComponent<UnitHitLagDriver>(out var lag) && lag.enabled) lag.SyncAnimationSpeeds();
        }

        private void LateUpdate()
        {
            actorIds.Clear();
            foreach (var pair in victims) if (pair.Value.scene == sceneId) actorIds.Add(pair.Key);
            foreach (var owner in actorIds)
            {
                if (!victims.TryGetValue(owner, out var state)) continue;
                var actor = GameManager.FindEntityInstance(owner);
                if (!actor) { ClearVictim(owner); continue; }
                runIds.Clear();
                runIds.AddRange(state.runs.Keys);
                foreach (var id in runIds)
                {
                    if (!state.runs.TryGetValue(id, out var run) || run.frame == Time.frameCount) continue;
                    run.endsAt += (1f - UnitHitLagDriver.GetTimeScale(owner)) * Time.deltaTime;
                    state.runs[id] = run;
                    if (CombatClock.Now() < run.endsAt) continue;
                    if (!run.manual && actor && actor.TryGetComponent<HitReactionClipPlayer>(out var player) &&
                        player.IsWaitingForDuration(owner, id)) continue;
                    Cancel(owner, id, HitReactionEndReason.Completed);
                }
            }
        }

        internal static void ClearVictim(ulong owner, HitReactionEndReason reason = HitReactionEndReason.CancelledByEntityExit)
        {
            if (!victims.TryGetValue(owner, out var state)) return;
            foreach (var id in new List<ulong>(state.runs.Keys)) Cancel(owner, id, reason);
            if (reason == HitReactionEndReason.CancelledByEntityExit && state.runs.Count == 0) victims.Remove(owner);
        }

        public static void ClearAll()
        {
            if (clearing) return;
            clearing = true;
            try
            {
                foreach (var id in new List<ulong>(victims.Keys)) ClearVictim(id);
                foreach (var scene in scenes.Values)
                    if (scene) scene.ReleaseHosts();
                UnitHitBoneTiltDriver.ClearAll();
                UnitHitLagDriver.ClearAll();
            }
            finally { clearing = false; }
        }

        private void ReleaseHosts()
        {
            foreach (var host in GetComponentsInChildren<HitReactionHost>(true))
                if (!host.Idle)
                {
                    host.ReleaseGraph();
                    host.gameObject.SetActive(false);
                    Destroy(host.gameObject);
                }
        }

        private void OnDestroy()
        {
            foreach (var owner in new List<ulong>(victims.Keys))
                if (victims.TryGetValue(owner, out var state) && state.scene == sceneId) ClearVictim(owner);
            scenes.Remove(sceneId);
            if (scenes.Count == 0) GameManager.RuntimeEntityUnregistering -= OnEntityExit;
        }
    }
}
