using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SoftKitty
{
    internal sealed class SkillWaitSeconds
    {
        public readonly float Seconds;
        public SkillWaitSeconds(float seconds) => Seconds = Mathf.Max(0f, seconds);
    }

    internal interface ISkillScheduledTask
    {
        MonoBehaviour Owner { get; }
        SkillPlayback BusyHost { get; }
        int EnqueueFrame { get; }
        bool IsTimedWait { get; }
        double WakeTime { get; }
        ulong WakeSequence { get; }
        bool PreTick();
        bool Step();
        void OnDisposed();
    }

    /// <summary>
    /// Per-scene coroutine-free skill runtime scheduler driven by <see cref="CombatClock"/>.
    /// Coexists side-by-side with the legacy Unity coroutine path via <see cref="GameSkillPaths.UseCoroutineFreeScheduler"/>.
    /// Ordered after normal MonoBehaviour Update/FixedUpdate (and before LateUpdate) to match Unity's CoroutineUpdate / WaitForFixedUpdate phase.
    /// </summary>
    [DefaultExecutionOrder(10000)]
    public sealed class SkillScheduler : MonoBehaviour
    {
        private static readonly Dictionary<Scene, SkillScheduler> instances = new Dictionary<Scene, SkillScheduler>();
        private static ulong nextTaskId;
        private static ulong nextSequence;

        public static int ScheduledLaunchCount { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState()
        {
            instances.Clear();
            nextTaskId = 0;
            nextSequence = 0;
            ScheduledLaunchCount = 0;
        }

        internal static void ResetDiagnosticCounters()
        {
            ScheduledLaunchCount = 0;
        }

        public static SkillScheduler ForScene(Scene scene)
        {
            if (!scene.IsValid()) scene = SceneManager.GetActiveScene();
            if (instances.TryGetValue(scene, out var existing) && existing && existing.isActiveAndEnabled)
                return existing;

            var go = new GameObject("技能运行调度器");
            if (scene.IsValid() && scene.isLoaded)
                SceneManager.MoveGameObjectToScene(go, scene);
            var scheduler = go.AddComponent<SkillScheduler>();
            scheduler.boundScene = scene;
            instances[scene] = scheduler;
            SkillPlayback.TrackTemporaryObject(go);
            return scheduler;
        }

        public static SkillScheduler ForOwner(MonoBehaviour owner)
            => ForScene(owner ? owner.gameObject.scene : SceneManager.GetActiveScene());

        public static void ClearScene(Scene scene)
        {
            if (instances.TryGetValue(scene, out var scheduler) && scheduler)
                scheduler.DisposeAll();
        }

        public static void CancelForOwner(MonoBehaviour owner)
        {
            if (!owner) return;
            if (instances.TryGetValue(owner.gameObject.scene, out var scheduler) && scheduler)
                scheduler.CancelOwnerInternal(owner);
        }

        public static bool CancelTimer(Scene scene, ulong timerId)
        {
            if (timerId == 0) return false;
            if (instances.TryGetValue(scene, out var scheduler) && scheduler)
                return scheduler.CancelTimerInternal(timerId);
            return false;
        }

        private static ulong NextId()
        {
            if (unchecked(++nextTaskId) == 0) ++nextTaskId;
            return nextTaskId;
        }

        private static ulong NextSeq() => unchecked(++nextSequence);
        internal static ulong NextSequence() => NextSeq();
        internal static void CountScheduledLaunch() => ScheduledLaunchCount++;

        private Scene boundScene;

        // ---------------- Channel 1: Binary Min-Heap Timer Queue ----------------
        private struct TimerNode
        {
            public ulong id;
            public double dueTime;
            public ulong sequence;
            public int enqueueFrame;
            public MonoBehaviour owner;
            public SkillPlayback busyHost;
            public System.Action callback;

            public bool Precedes(in TimerNode other)
                => dueTime < other.dueTime || (dueTime == other.dueTime && sequence < other.sequence);
        }

        private TimerNode[] timerHeap = new TimerNode[32];
        private int timerCount;
        private readonly HashSet<ulong> cancelledTimers = new HashSet<ulong>();
        private readonly List<TimerNode> sameFrameDeferred = new List<TimerNode>(8);

        // ---------------- Channel 2: Update Continuous Stepper List ----------------
        private sealed class ActiveSlot
        {
            public ISkillScheduledTask task;
            public bool disposed;
        }

        private struct DueWork
        {
            public double dueTime;
            public ulong sequence;
            public int slotIndex;
            public TimerNode timer;
            public bool isTimer;

            public bool Precedes(in DueWork other)
                => dueTime < other.dueTime || (dueTime == other.dueTime && sequence < other.sequence);
        }

        private readonly List<ActiveSlot> updateSlots = new List<ActiveSlot>(32);
        private readonly List<ActiveSlot> pendingUpdateAdds = new List<ActiveSlot>(16);
        private readonly List<DueWork> dueFrameBuffer = new List<DueWork>(32);
        private bool iteratingUpdate;

        // ---------------- Channel 3: FixedUpdate Physics Stepper List ----------------
        private readonly List<ActiveSlot> fixedSlots = new List<ActiveSlot>(16);
        private readonly List<ActiveSlot> pendingFixedAdds = new List<ActiveSlot>(8);
        private bool iteratingFixed;

        // Matches Unity's native StartCoroutine host liveness: active GameObject + non-destroyed MonoBehaviour
        // (CombatDamage intentionally sets enabled = false while running active skill/impact casts).
        private static bool IsOwnerAlive(MonoBehaviour owner) => owner && owner.gameObject.activeInHierarchy;

        public static ulong ScheduleDelayCallback(MonoBehaviour owner, float delaySeconds, System.Action callback, SkillPlayback busyHost = null)
        {
            if (!IsOwnerAlive(owner) || callback == null) return 0;
            var scheduler = ForOwner(owner);
            ScheduledLaunchCount++;
            ulong id = NextId();
            if (busyHost) busyHost.RetainScheduled();
            scheduler.PushTimer(new TimerNode
            {
                id = id,
                dueTime = CombatClock.Now() + Mathf.Max(0f, delaySeconds),
                sequence = NextSeq(),
                enqueueFrame = CombatClock.FrameCount,
                owner = owner,
                busyHost = busyHost,
                callback = callback
            });
            return id;
        }

        internal static void EnqueueUpdateTask(ISkillScheduledTask task)
        {
            if (task == null || !IsOwnerAlive(task.Owner))
            {
                task?.OnDisposed();
                return;
            }
            ScheduledLaunchCount++;
            EnqueuePreCountedUpdateTask(task);
        }

        internal static void EnqueuePreCountedUpdateTask(ISkillScheduledTask task)
        {
            if (task == null || !IsOwnerAlive(task.Owner))
            {
                task?.OnDisposed();
                return;
            }
            var scheduler = ForOwner(task.Owner);
            if (task.BusyHost) task.BusyHost.RetainScheduled();
            var slot = new ActiveSlot { task = task, disposed = false };
            if (scheduler.iteratingUpdate) scheduler.pendingUpdateAdds.Add(slot);
            else scheduler.updateSlots.Add(slot);
        }

        internal static void EnqueueFixedTask(ISkillScheduledTask task)
        {
            if (task == null || !IsOwnerAlive(task.Owner))
            {
                task?.OnDisposed();
                return;
            }
            var scheduler = ForOwner(task.Owner);
            ScheduledLaunchCount++;
            if (task.BusyHost) task.BusyHost.RetainScheduled();
            var slot = new ActiveSlot { task = task, disposed = false };
            if (scheduler.iteratingFixed) scheduler.pendingFixedAdds.Add(slot);
            else scheduler.fixedSlots.Add(slot);
        }

        private void PushTimer(in TimerNode node)
        {
            if (timerCount == timerHeap.Length)
                Array.Resize(ref timerHeap, timerHeap.Length * 2);
            int idx = timerCount++;
            timerHeap[idx] = node;
            while (idx > 0)
            {
                int parent = (idx - 1) >> 1;
                if (timerHeap[parent].Precedes(in timerHeap[idx])) break;
                (timerHeap[parent], timerHeap[idx]) = (timerHeap[idx], timerHeap[parent]);
                idx = parent;
            }
        }

        private TimerNode PopTimer()
        {
            var top = timerHeap[0];
            int last = --timerCount;
            if (last > 0)
            {
                timerHeap[0] = timerHeap[last];
                timerHeap[last] = default;
                int idx = 0;
                while (true)
                {
                    int left = (idx << 1) + 1;
                    if (left >= last) break;
                    int right = left + 1;
                    int smallest = right < last && timerHeap[right].Precedes(in timerHeap[left]) ? right : left;
                    if (timerHeap[idx].Precedes(in timerHeap[smallest])) break;
                    (timerHeap[idx], timerHeap[smallest]) = (timerHeap[smallest], timerHeap[idx]);
                    idx = smallest;
                }
            }
            else timerHeap[0] = default;
            return top;
        }

        private static void ReleaseTimerBusy(in TimerNode node)
        {
            if (node.busyHost) node.busyHost.ReleaseScheduled();
        }

        private static void DisposeSlot(ActiveSlot slot)
        {
            if (slot == null || slot.disposed) return;
            slot.disposed = true;
            var task = slot.task;
            var busyHost = task?.BusyHost;
            slot.task = null;
            try { task?.OnDisposed(); }
            catch (Exception e) { Debug.LogException(e); }
            finally
            {
                if (busyHost) busyHost.ReleaseScheduled();
            }
        }

        private void ReleaseAndClearTimerAt(int index)
        {
            ReleaseTimerBusy(in timerHeap[index]);
            timerHeap[index].busyHost = null;
            timerHeap[index].owner = null;
            timerHeap[index].callback = null;
            cancelledTimers.Add(timerHeap[index].id);
        }

        private bool CancelTimerInternal(ulong timerId)
        {
            for (int i = 0; i < timerCount; i++)
            {
                if (timerHeap[i].id == timerId)
                {
                    ReleaseAndClearTimerAt(i);
                    return true;
                }
            }
            return false;
        }

        private void CancelOwnerInternal(MonoBehaviour owner)
        {
            for (int i = 0; i < timerCount; i++)
                if (timerHeap[i].owner == owner || timerHeap[i].busyHost == owner)
                    ReleaseAndClearTimerAt(i);

            for (int i = 0; i < updateSlots.Count; i++)
                if (!updateSlots[i].disposed && (updateSlots[i].task?.Owner == owner || updateSlots[i].task?.BusyHost == owner))
                    DisposeSlot(updateSlots[i]);
            for (int i = 0; i < pendingUpdateAdds.Count; i++)
                if (!pendingUpdateAdds[i].disposed && (pendingUpdateAdds[i].task?.Owner == owner || pendingUpdateAdds[i].task?.BusyHost == owner))
                    DisposeSlot(pendingUpdateAdds[i]);

            for (int i = 0; i < fixedSlots.Count; i++)
                if (!fixedSlots[i].disposed && (fixedSlots[i].task?.Owner == owner || fixedSlots[i].task?.BusyHost == owner))
                    DisposeSlot(fixedSlots[i]);
            for (int i = 0; i < pendingFixedAdds.Count; i++)
                if (!pendingFixedAdds[i].disposed && (pendingFixedAdds[i].task?.Owner == owner || pendingFixedAdds[i].task?.BusyHost == owner))
                    DisposeSlot(pendingFixedAdds[i]);
        }

        private void Update()
        {
            StepUpdateFrame();
        }

        private void FixedUpdate()
        {
            StepFixedFrame();
        }

        private static void SortDueWork(List<DueWork> buffer)
        {
            for (int i = 1; i < buffer.Count; i++)
            {
                var current = buffer[i];
                int j = i - 1;
                while (j >= 0 && !buffer[j].Precedes(in current))
                {
                    buffer[j + 1] = buffer[j];
                    j--;
                }
                buffer[j + 1] = current;
            }
        }

        private static void StepSlot(ActiveSlot slot)
        {
            if (slot == null || slot.disposed || slot.task == null) return;
            if (!IsOwnerAlive(slot.task.Owner))
            {
                DisposeSlot(slot);
                return;
            }
            bool keepAlive = false;
            try { keepAlive = slot.task.Step(); }
            catch (Exception e)
            {
                Debug.LogException(e, slot.task.Owner);
                keepAlive = false;
            }
            if (!keepAlive) DisposeSlot(slot);
        }

        internal void StepUpdateFrame()
        {
            double now = CombatClock.Now();
            int frame = CombatClock.FrameCount;

            for (int i = 0; i < timerCount; i++)
            {
                if (timerHeap[i].owner != null && !IsOwnerAlive(timerHeap[i].owner))
                    ReleaseAndClearTimerAt(i);
            }

            if (pendingUpdateAdds.Count > 0)
            {
                updateSlots.AddRange(pendingUpdateAdds);
                pendingUpdateAdds.Clear();
            }

            iteratingUpdate = true;
            try
            {
                // Phase 1: Per-frame tasks (yield return null equivalents) in FIFO sequence order, matching Unity Update coroutines.
                dueFrameBuffer.Clear();
                for (int i = 0; i < updateSlots.Count; i++)
                {
                    var slot = updateSlots[i];
                    if (slot.disposed || slot.task == null) continue;
                    if (!IsOwnerAlive(slot.task.Owner))
                    {
                        DisposeSlot(slot);
                        continue;
                    }
                    if (slot.task.IsTimedWait || frame <= slot.task.EnqueueFrame) continue;
                    dueFrameBuffer.Add(new DueWork
                    {
                        dueTime = 0d,
                        sequence = slot.task.WakeSequence,
                        slotIndex = i,
                        isTimer = false
                    });
                }
                SortDueWork(dueFrameBuffer);
                for (int i = 0; i < dueFrameBuffer.Count; i++)
                    StepSlot(updateSlots[dueFrameBuffer[i].slotIndex]);
                dueFrameBuffer.Clear();

                if (pendingUpdateAdds.Count > 0)
                {
                    updateSlots.AddRange(pendingUpdateAdds);
                    pendingUpdateAdds.Clear();
                }

                // Phase 2: Timed-wait tasks & timers (WaitForSeconds equivalents) merged in chronological (dueTime, sequence) order,
                // matching Unity's DelayedCallManager priority queue while strictly honoring the next-frame boundary.
                sameFrameDeferred.Clear();
                while (timerCount > 0 && timerHeap[0].dueTime <= now)
                {
                    var entry = PopTimer();
                    if (cancelledTimers.Remove(entry.id) || !IsOwnerAlive(entry.owner))
                    {
                        ReleaseTimerBusy(in entry);
                        continue;
                    }
                    if (frame <= entry.enqueueFrame)
                    {
                        sameFrameDeferred.Add(entry);
                        continue;
                    }
                    dueFrameBuffer.Add(new DueWork
                    {
                        dueTime = entry.dueTime,
                        sequence = entry.sequence,
                        timer = entry,
                        isTimer = true
                    });
                }
                for (int i = 0; i < sameFrameDeferred.Count; i++)
                    PushTimer(sameFrameDeferred[i]);
                sameFrameDeferred.Clear();

                for (int i = 0; i < updateSlots.Count; i++)
                {
                    var slot = updateSlots[i];
                    if (slot.disposed || slot.task == null) continue;
                    if (!IsOwnerAlive(slot.task.Owner))
                    {
                        DisposeSlot(slot);
                        continue;
                    }
                    if (!slot.task.IsTimedWait || frame <= slot.task.EnqueueFrame) continue;
                    bool alive = true;
                    try { alive = slot.task.PreTick(); }
                    catch (Exception e)
                    {
                        Debug.LogException(e, slot.task.Owner);
                        alive = false;
                    }
                    if (!alive)
                    {
                        DisposeSlot(slot);
                        continue;
                    }
                    if (slot.task.WakeTime > now) continue;
                    dueFrameBuffer.Add(new DueWork
                    {
                        dueTime = slot.task.WakeTime,
                        sequence = slot.task.WakeSequence,
                        slotIndex = i,
                        isTimer = false
                    });
                }

                SortDueWork(dueFrameBuffer);
                for (int i = 0; i < dueFrameBuffer.Count; i++)
                {
                    var work = dueFrameBuffer[i];
                    if (work.isTimer)
                    {
                        var entry = work.timer;
                        if (cancelledTimers.Remove(entry.id) || !IsOwnerAlive(entry.owner))
                        {
                            ReleaseTimerBusy(in entry);
                            continue;
                        }
                        try { entry.callback?.Invoke(); }
                        catch (Exception e) { Debug.LogException(e, entry.owner); }
                        finally { ReleaseTimerBusy(in entry); }
                    }
                    else
                    {
                        StepSlot(updateSlots[work.slotIndex]);
                    }
                }
                dueFrameBuffer.Clear();

                if (timerCount == 0 && cancelledTimers.Count > 0)
                    cancelledTimers.Clear();
            }
            finally
            {
                iteratingUpdate = false;
                dueFrameBuffer.Clear();
            }
            CompactSlots(updateSlots);
            if (pendingUpdateAdds.Count > 0)
            {
                updateSlots.AddRange(pendingUpdateAdds);
                pendingUpdateAdds.Clear();
            }
        }

        internal void StepFixedFrame()
        {
            if (pendingFixedAdds.Count > 0)
            {
                fixedSlots.AddRange(pendingFixedAdds);
                pendingFixedAdds.Clear();
            }
            iteratingFixed = true;
            try
            {
                for (int i = 0; i < fixedSlots.Count; i++)
                {
                    var slot = fixedSlots[i];
                    if (slot.disposed || slot.task == null) continue;
                    if (!IsOwnerAlive(slot.task.Owner))
                    {
                        DisposeSlot(slot);
                        continue;
                    }
                    bool keepAlive = false;
                    try { keepAlive = slot.task.Step(); }
                    catch (Exception e)
                    {
                        Debug.LogException(e, slot.task.Owner);
                        keepAlive = false;
                    }
                    if (!keepAlive) DisposeSlot(slot);
                }
            }
            finally
            {
                iteratingFixed = false;
            }
            CompactSlots(fixedSlots);
            if (pendingFixedAdds.Count > 0)
            {
                fixedSlots.AddRange(pendingFixedAdds);
                pendingFixedAdds.Clear();
            }
        }

        private static void CompactSlots(List<ActiveSlot> list)
        {
            int write = 0;
            for (int read = 0; read < list.Count; read++)
            {
                if (!list[read].disposed && list[read].task != null)
                    list[write++] = list[read];
            }
            if (write < list.Count)
                list.RemoveRange(write, list.Count - write);
        }

        public void DisposeAll()
        {
            for (int i = 0; i < timerCount; i++)
            {
                ReleaseTimerBusy(in timerHeap[i]);
                timerHeap[i] = default;
            }
            timerCount = 0;
            cancelledTimers.Clear();
            sameFrameDeferred.Clear();

            for (int i = 0; i < updateSlots.Count; i++) DisposeSlot(updateSlots[i]);
            for (int i = 0; i < pendingUpdateAdds.Count; i++) DisposeSlot(pendingUpdateAdds[i]);
            if (!iteratingUpdate)
            {
                updateSlots.Clear();
                pendingUpdateAdds.Clear();
            }

            for (int i = 0; i < fixedSlots.Count; i++) DisposeSlot(fixedSlots[i]);
            for (int i = 0; i < pendingFixedAdds.Count; i++) DisposeSlot(pendingFixedAdds[i]);
            if (!iteratingFixed)
            {
                fixedSlots.Clear();
                pendingFixedAdds.Clear();
            }
        }

        private void OnDestroy()
        {
            DisposeAll();
            if (instances.TryGetValue(boundScene, out var current) && current == this)
                instances.Remove(boundScene);
        }

        // ===================================================================================
        // Isolated Coroutine-Free Implementations (Phase 1: Timers, Releases, Strikes, Motion)
        // ===================================================================================

        internal static void ScheduleGraphAction(GraphInstance instance, Root root, float delay, int count, float keepTime,
            float interval, NodeBase node, GraphRuntimeState runtime, SkillPlayback impactHost, System.Action onComplete)
        {
            if (!IsOwnerAlive(instance))
            {
                onComplete?.Invoke();
                return;
            }
            var busyHost = impactHost ? impactHost : instance.GetComponent<SkillPlayback>();
            EnqueueUpdateTask(new GraphActionTask(instance, root, delay, count, keepTime, interval, node, runtime, busyHost, onComplete));
        }

        internal static void ScheduleReleases(SkillPlayback host, GraphRuntimeState cast, ulong casterId, float wait,
            int count, float interval, System.Action release)
        {
            if (!IsOwnerAlive(host) || count <= 0 || release == null) return;
            EnqueueUpdateTask(new ReleaseScheduleTask(host, cast, casterId, wait, count, interval, release));
        }

        internal static void ScheduleRoutine(SkillPlayback host, IEnumerator routine, bool synchronous)
        {
            if (routine == null) return;
            if (!IsOwnerAlive(host))
            {
                (routine as IDisposable)?.Dispose();
                return;
            }
            ScheduledLaunchCount++;
            var task = new RoutineStepperTask(host, routine);
            // Both synchronous passive impacts and Unity's StartCoroutine execute synchronously up to the first yield point.
            if (!task.AdvanceInitial())
            {
                task.OnDisposed();
                return;
            }
            task.ResetEnqueueFrame();
            host.RetainScheduled();
            var scheduler = ForOwner(host);
            var slot = new ActiveSlot { task = task, disposed = false };
            if (scheduler.iteratingUpdate) scheduler.pendingUpdateAdds.Add(slot);
            else scheduler.updateSlots.Add(slot);
        }

        internal static void SchedulePulse(SkillPlayback host, SkillEntityHandle owner, Vector3 point, string label, float seconds, Color color)
        {
            if (!IsOwnerAlive(host)) return;
            var line = host.CreateTraceLine(label, color, .06f, true);
            bool shield = label == "护盾";
            var shape = SkillPlayback.BuildRingShape(shield ? 1f : .75f, shield);
            line.positionCount = shape.Length;
            line.SetPositions(shape);
            var task = new PulseTask(host, line, owner, point, shield, Mathf.Max(.05f, seconds));
            if (!task.ApplyStep(0f))
            {
                task.OnDisposed();
                return;
            }
            EnqueueUpdateTask(task);
        }

        internal static void ScheduleKnockback(SkillPlayback host, ulong actorId, ulong reactionOwner, ulong reactionRun, uint wall,
            Vector3 dir, float distance, float duration, HitKnockbackSettings.CurveMode curve, bool ground, bool checkWall, int layers)
        {
            if (!IsOwnerAlive(host)) return;
            var task = new KnockbackTask(host, actorId, reactionOwner, reactionRun, wall, dir, distance, duration, curve, ground, checkWall, layers);
            if (!task.StepNow())
            {
                task.OnDisposed();
                return;
            }
            EnqueueUpdateTask(task);
        }

        internal static void ScheduleEntityRotate(EntityComponent actor, Vector3 angleOffset, float duration, bool worldSpace)
        {
            if (!IsOwnerAlive(actor)) return;
            var task = new EntityRotateTask(actor, angleOffset, duration, worldSpace);
            if (!task.StepNow()) return;
            EnqueueUpdateTask(task);
        }

        internal static void ScheduleEntityScale(EntityComponent actor, Vector3 targetScale, float duration)
        {
            if (!IsOwnerAlive(actor)) return;
            var task = new EntityScaleTask(actor, targetScale, duration);
            if (!task.StepNow()) return;
            EnqueueUpdateTask(task);
        }

        internal static void ScheduleEntityFixedMove(EntityComponent actor, Vector3 offset, float duration, bool worldSpace, bool stickToGround, Entity interruptOnMove)
        {
            if (!IsOwnerAlive(actor)) return;
            Vector3 worldOffset = worldSpace ? offset : actor.transform.TransformDirection(offset);
            EnqueueFixedTask(new EntityFixedMoveTask(actor, worldOffset, duration, stickToGround, interruptOnMove));
        }

        // ---------------- Task Implementations ----------------

        private sealed class GraphActionTask : ISkillScheduledTask
        {
            public MonoBehaviour Owner { get; }
            public SkillPlayback BusyHost { get; }
            public int EnqueueFrame { get; private set; }
            public bool IsTimedWait => !isReaction && !inLagCompensation;
            public double WakeTime => waitStartedAt + currentWaitDuration;
            public ulong WakeSequence { get; private set; }
            public bool PreTick() => true;

            private readonly Root root;
            private readonly NodeBase node;
            private readonly GraphRuntimeState runtime;
            private readonly System.Action onComplete;
            private readonly ulong timingOwnerId;
            private readonly bool isReaction;
            private readonly ulong reactionOwnerId;
            private readonly ulong reactionRunId;
            private readonly float initialDelay;
            private readonly int totalCount;
            private readonly float keepTime;
            private readonly float interval;

            private bool initialWaitDone;
            private bool inLagCompensation;
            private double waitStartedAt;
            private double initialLag;
            private float currentWaitDuration;
            private int countIndex;
            private float keepTimer;
            private uint ordinal;
            private bool completedInvoked;

            public GraphActionTask(GraphInstance instance, Root root, float delay, int count, float keepTime, float interval,
                NodeBase node, GraphRuntimeState runtime, SkillPlayback busyHost, System.Action onComplete)
            {
                Owner = instance;
                BusyHost = busyHost;
                EnqueueFrame = CombatClock.FrameCount;
                WakeSequence = NextSeq();
                this.root = root;
                this.node = node;
                this.runtime = runtime;
                this.onComplete = onComplete;
                timingOwnerId = runtime.TimingOwnerId;
                isReaction = runtime.RootState.isHitReaction;
                reactionOwnerId = runtime.ReactionOwnerId;
                reactionRunId = runtime.ReactionRunId;
                initialDelay = Mathf.Max(0f, delay);
                totalCount = count;
                this.keepTime = keepTime;
                this.interval = interval < 0.01f ? 0.01f : interval;

                waitStartedAt = CombatClock.Now();
                initialLag = UnitHitLagDriver.AccumulatedDelay(timingOwnerId);
                currentWaitDuration = initialDelay;
            }

            private bool IsWaitComplete()
            {
                double now = CombatClock.Now();
                if (isReaction)
                {
                    if (!HitReactionRunner.IsReactionInterrupted(reactionOwnerId, reactionRunId) && now < waitStartedAt + currentWaitDuration)
                        return false;
                }
                else
                {
                    if (now < waitStartedAt + currentWaitDuration)
                        return false;
                }

                double lost = UnitHitLagDriver.AccumulatedDelay(timingOwnerId) - initialLag;
                if (lost > 0d && (now - waitStartedAt - lost) < currentWaitDuration && !runtime.CastInterrupted)
                {
                    if (!inLagCompensation)
                    {
                        inLagCompensation = true;
                        WakeSequence = NextSeq();
                    }
                    return false;
                }

                return true;
            }

            public bool Step()
            {
                if (!IsWaitComplete()) return true;
                inLagCompensation = false;

                if (!initialWaitDone)
                {
                    initialWaitDone = true;
                    countIndex = 0;
                    keepTimer = 0f;
                }
                else
                {
                    keepTimer += interval;
                    if (keepTimer > keepTime)
                    {
                        countIndex++;
                        keepTimer = 0f;
                    }
                }

                while (countIndex < totalCount)
                {
                    if (keepTimer <= keepTime)
                    {
                        if (runtime.CastInterrupted) return false;
                        root.ExecuteAction(node, runtime.ForRelease(node.Uid, ordinal++));
                        waitStartedAt = CombatClock.Now();
                        initialLag = UnitHitLagDriver.AccumulatedDelay(timingOwnerId);
                        currentWaitDuration = interval;
                        EnqueueFrame = CombatClock.FrameCount;
                        WakeSequence = NextSeq();
                        return true;
                    }
                    countIndex++;
                    keepTimer = 0f;
                }

                return false;
            }

            public void OnDisposed()
            {
                if (completedInvoked) return;
                completedInvoked = true;
                onComplete?.Invoke();
            }
        }

        private sealed class ReleaseScheduleTask : ISkillScheduledTask
        {
            public MonoBehaviour Owner { get; }
            public SkillPlayback BusyHost { get; }
            public int EnqueueFrame { get; private set; }
            public bool IsTimedWait => true;
            public double WakeTime => due;
            public ulong WakeSequence { get; private set; }

            private readonly GraphRuntimeState cast;
            private readonly ulong casterId;
            private readonly int totalCount;
            private readonly float interval;
            private readonly System.Action release;
            private double due;
            private int index;

            public ReleaseScheduleTask(SkillPlayback host, GraphRuntimeState cast, ulong casterId, float wait, int count, float interval, System.Action release)
            {
                Owner = host;
                BusyHost = host;
                EnqueueFrame = CombatClock.FrameCount;
                WakeSequence = NextSeq();
                this.cast = cast;
                this.casterId = casterId;
                totalCount = count;
                this.interval = Mathf.Max(.01f, interval);
                this.release = release;
                due = CombatClock.Now() + Mathf.Max(0f, wait);
            }

            public bool PreTick()
            {
                bool released = (cast.projectileContact || cast.deathrattleCast || cast.isPassiveHost || cast.isBuffTick) &&
                    cast.CasterSnapshot != null &&
                    (casterId == 0 || casterId == cast.CasterSnapshot.DealerId);
                if (cast.CastInterrupted || (!released && GameManager.GetEntityByRuntimeId(casterId)?.AvailableForInteraction != true &&
                    !cast.AllowsPresentation(casterId)))
                    return false;

                if (cast.TimingOwnerId != 0)
                    due += CombatClock.DeltaTime - UnitHitLagDriver.EffectiveDeltaTime(cast.TimingOwnerId);

                return true;
            }

            public bool Step()
            {
                if (CombatClock.Now() < due)
                    return true;

                release();
                index++;
                if (index >= totalCount) return false;
                due = CombatClock.Now() + interval;
                EnqueueFrame = CombatClock.FrameCount;
                WakeSequence = NextSeq();
                return true;
            }

            public void OnDisposed() { }
        }

        private sealed class RoutineStepperTask : ISkillScheduledTask
        {
            public MonoBehaviour Owner { get; }
            public SkillPlayback BusyHost { get; }
            public int EnqueueFrame { get; private set; }
            public bool IsTimedWait => waitingSeconds;
            public double WakeTime => waitUntil;
            public ulong WakeSequence { get; private set; }
            public bool PreTick() => true;

            private readonly Stack<IEnumerator> stack = new Stack<IEnumerator>(2);
            private double waitUntil;
            private bool waitingSeconds;
            private bool disposed;

            public RoutineStepperTask(SkillPlayback host, IEnumerator root)
            {
                Owner = host;
                BusyHost = host;
                EnqueueFrame = CombatClock.FrameCount;
                WakeSequence = NextSeq();
                stack.Push(root);
            }

            public void ResetEnqueueFrame() => EnqueueFrame = CombatClock.FrameCount;

            public bool AdvanceInitial() => Advance();

            public bool Step()
            {
                if (waitingSeconds)
                {
                    if (CombatClock.Now() < waitUntil) return true;
                    waitingSeconds = false;
                }
                return Advance();
            }

            private bool Advance()
            {
                while (stack.Count > 0)
                {
                    var top = stack.Peek();
                    bool moved;
                    try { moved = top.MoveNext(); }
                    catch
                    {
                        DisposeStack();
                        throw;
                    }
                    if (!moved)
                    {
                        stack.Pop();
                        (top as IDisposable)?.Dispose();
                        continue;
                    }
                    var yielded = top.Current;
                    if (yielded is IEnumerator nested)
                    {
                        stack.Push(nested);
                        continue;
                    }
                    if (yielded is SkillWaitSeconds waitSec)
                    {
                        waitingSeconds = true;
                        waitUntil = CombatClock.Now() + waitSec.Seconds;
                        WakeSequence = NextSeq();
                        return true;
                    }
                    WakeSequence = NextSeq();
                    return true;
                }
                return false;
            }

            private void DisposeStack()
            {
                while (stack.Count > 0)
                    (stack.Pop() as IDisposable)?.Dispose();
            }

            public void OnDisposed()
            {
                if (disposed) return;
                disposed = true;
                DisposeStack();
            }
        }

        private sealed class PulseTask : ISkillScheduledTask
        {
            public MonoBehaviour Owner { get; }
            public SkillPlayback BusyHost { get; }
            public int EnqueueFrame { get; }
            public bool IsTimedWait => false;
            public double WakeTime => 0d;
            public ulong WakeSequence { get; } = NextSeq();
            public bool PreTick() => true;

            private LineRenderer line;
            private readonly SkillEntityHandle actorHandle;
            private readonly Vector3 fallbackPoint;
            private readonly bool shield;
            private readonly float seconds;
            private float elapsed;

            public PulseTask(SkillPlayback host, LineRenderer line, SkillEntityHandle actorHandle, Vector3 fallbackPoint, bool shield, float seconds)
            {
                Owner = host;
                BusyHost = host;
                EnqueueFrame = CombatClock.FrameCount;
                this.line = line;
                this.actorHandle = actorHandle;
                this.fallbackPoint = fallbackPoint;
                this.shield = shield;
                this.seconds = seconds;
            }

            public bool ApplyStep(float dt)
            {
                elapsed += dt;
                if (elapsed >= seconds || !line) return false;
                if (!line.enabled && line.sharedMaterial) line.enabled = true;
                line.transform.position = SkillPlayback.ComputeSignalPosition(actorHandle.Actor, fallbackPoint, shield);
                line.transform.localScale = Vector3.one * (shield ? 1f : .65f + elapsed / seconds);
                if (shield) line.transform.rotation = Quaternion.Euler(0f, elapsed * 170f, 0f);
                return true;
            }

            public bool Step() => ApplyStep(CombatClock.DeltaTime);

            public void OnDisposed()
            {
                if (line)
                {
                    Destroy(line.gameObject);
                    line = null;
                }
            }
        }

        private sealed class KnockbackTask : ISkillScheduledTask
        {
            public MonoBehaviour Owner { get; }
            public SkillPlayback BusyHost { get; }
            public int EnqueueFrame { get; }
            public bool IsTimedWait => false;
            public double WakeTime => 0d;
            public ulong WakeSequence { get; } = NextSeq();
            public bool PreTick() => true;

            private readonly ulong actorId;
            private readonly ulong reactionOwner;
            private readonly ulong reactionRun;
            private readonly uint wall;
            private readonly Vector3 dir;
            private readonly float distance;
            private readonly float duration;
            private readonly HitKnockbackSettings.CurveMode curve;
            private readonly bool ground;
            private readonly bool checkWall;
            private readonly int layers;
            private float elapsed;
            private float moved;
            private bool completedWall;

            public KnockbackTask(SkillPlayback host, ulong actorId, ulong reactionOwner, ulong reactionRun, uint wall,
                Vector3 dir, float distance, float duration, HitKnockbackSettings.CurveMode curve, bool ground, bool checkWall, int layers)
            {
                Owner = host;
                BusyHost = host;
                EnqueueFrame = CombatClock.FrameCount;
                this.actorId = actorId;
                this.reactionOwner = reactionOwner;
                this.reactionRun = reactionRun;
                this.wall = wall;
                this.dir = dir;
                this.distance = distance;
                this.duration = duration;
                this.curve = curve;
                this.ground = ground;
                this.checkWall = checkWall;
                this.layers = layers;
            }

            public bool StepNow()
            {
                if (HitReactionRunner.IsReactionInterrupted(reactionOwner, reactionRun) || !GameManager.FindEntityInstance(actorId))
                {
                    CompleteNormal();
                    return false;
                }
                elapsed = Mathf.Min(duration, elapsed + UnitHitLagDriver.EffectiveDeltaTime(actorId));
                float planned = distance * HitKnockbackSettings.Progress(curve, elapsed, duration);
                float step = Mathf.Max(0f, planned - moved);
                if (step > 0f && HitKnockbackAction.ExecuteStep(actorId, dir, step, ground, checkWall, layers, ref moved, out var point, out var normal))
                {
                    completedWall = true;
                    HitReactionRunner.CompleteWallOutput(reactionOwner, reactionRun, wall, point, normal, Mathf.Max(0f, distance - moved));
                    return false;
                }
                if (elapsed >= duration)
                {
                    CompleteNormal();
                    return false;
                }
                return true;
            }

            public bool Step() => StepNow();

            private void CompleteNormal()
            {
                if (completedWall) return;
                completedWall = true;
                HitReactionRunner.CompleteWallOutput(reactionOwner, reactionRun, wall);
            }

            public void OnDisposed() { }
        }

        private sealed class EntityRotateTask : ISkillScheduledTask
        {
            public MonoBehaviour Owner => actor;
            public SkillPlayback BusyHost => null;
            public int EnqueueFrame { get; }
            public bool IsTimedWait => false;
            public double WakeTime => 0d;
            public ulong WakeSequence { get; } = NextSeq();
            public bool PreTick() => true;

            private readonly EntityComponent actor;
            private readonly Vector3 angleOffset;
            private readonly float duration;
            private readonly bool worldSpace;
            private float timer;

            public EntityRotateTask(EntityComponent actor, Vector3 angleOffset, float duration, bool worldSpace)
            {
                this.actor = actor;
                this.angleOffset = angleOffset;
                this.duration = duration;
                this.worldSpace = worldSpace;
                EnqueueFrame = CombatClock.FrameCount;
            }

            public bool StepNow()
            {
                if (!actor || timer >= duration) return false;
                float dt = CombatClock.DeltaTime;
                if (worldSpace) actor.transform.localEulerAngles += angleOffset * dt / duration;
                else actor.transform.eulerAngles += angleOffset * dt / duration;
                return true;
            }

            public bool Step()
            {
                timer += duration * CombatClock.DeltaTime;
                return StepNow();
            }

            public void OnDisposed() { }
        }

        private sealed class EntityScaleTask : ISkillScheduledTask
        {
            public MonoBehaviour Owner => actor;
            public SkillPlayback BusyHost => null;
            public int EnqueueFrame { get; }
            public bool IsTimedWait => false;
            public double WakeTime => 0d;
            public ulong WakeSequence { get; } = NextSeq();
            public bool PreTick() => true;

            private readonly EntityComponent actor;
            private readonly Vector3 targetScale;
            private readonly float duration;
            private float timer;

            public EntityScaleTask(EntityComponent actor, Vector3 targetScale, float duration)
            {
                this.actor = actor;
                this.targetScale = targetScale;
                this.duration = duration;
                EnqueueFrame = CombatClock.FrameCount;
            }

            public bool StepNow()
            {
                if (!actor || timer >= duration) return false;
                actor.transform.localScale = Vector3.Lerp(actor.transform.localScale, targetScale, CombatClock.DeltaTime / duration);
                return true;
            }

            public bool Step()
            {
                timer += duration * CombatClock.DeltaTime;
                return StepNow();
            }

            public void OnDisposed() { }
        }

        private sealed class EntityFixedMoveTask : ISkillScheduledTask
        {
            public MonoBehaviour Owner => actor;
            public SkillPlayback BusyHost => null;
            public int EnqueueFrame => 0;
            public bool IsTimedWait => false;
            public double WakeTime => 0d;
            public ulong WakeSequence { get; } = NextSeq();
            public bool PreTick() => true;

            private readonly EntityComponent actor;
            private readonly Vector3 worldOffset;
            private readonly float duration;
            private readonly bool stickToGround;
            private Entity interruptOnMove;
            private float elapsed;
            private bool pendingRigidInterruptCheck;
            private Rigidbody lastBody;
            private Vector3 lastBefore;

            public EntityFixedMoveTask(EntityComponent actor, Vector3 worldOffset, float duration, bool stickToGround, Entity interruptOnMove)
            {
                this.actor = actor;
                this.worldOffset = worldOffset;
                this.duration = duration;
                this.stickToGround = stickToGround;
                this.interruptOnMove = interruptOnMove;
            }

            public bool Step()
            {
                if (!actor) return false;
                if (pendingRigidInterruptCheck)
                {
                    pendingRigidInterruptCheck = false;
                    if (interruptOnMove != null && lastBody && lastBody.position != lastBefore)
                    {
                        interruptOnMove.InterruptCast();
                        interruptOnMove = null;
                    }
                }
                if (elapsed >= duration) return false;

                float next = Mathf.Min(duration, elapsed + CombatClock.FixedDeltaTime);
                Vector3 delta = worldOffset * ((next - elapsed) / duration);
                elapsed = next;

                var controller = actor.MyCharacterController;
                var body = controller ? null : actor.MyRigidbody;
                var before = body ? body.position : controller ? controller.transform.position : actor.transform.position;
                if (controller)
                {
                    controller.Move(delta);
                }
                else if (body)
                {
                    body.MovePosition(before + delta);
                }
                else
                {
                    Vector3 pos = actor.transform.position + delta;
                    if (stickToGround && Physics.Raycast(pos, Vector3.down, out var hit, 500f, SGD_Settings.Instance.GroundLayer, QueryTriggerInteraction.Ignore))
                        pos.y = hit.point.y + 0.01f;
                    actor.transform.position = pos;
                }

                if (interruptOnMove != null && !body && (controller ? controller.transform.position : actor.transform.position) != before)
                {
                    interruptOnMove.InterruptCast();
                    interruptOnMove = null;
                }
                else if (interruptOnMove != null && body)
                {
                    pendingRigidInterruptCheck = true;
                    lastBody = body;
                    lastBefore = before;
                    return true;
                }

                return elapsed < duration;
            }

            public void OnDisposed() { }
        }
    }
}
