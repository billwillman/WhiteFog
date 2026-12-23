using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Scripting;

namespace SoftKitty
{
    [System.Serializable]
    public sealed class SkillLinkEffectSettings
    {
        [System.Serializable]
        public sealed class Endpoint
        {
            public string bone = "";
            public Vector3 offset;
            public bool byRule;
            public SkillTargetRule ruleAsset;
            [SerializeReference] public SkillTargetSelection rules;
            public SkillTargetSelection EffectiveRule => ruleAsset ? ruleAsset.settings : rules;

            internal Endpoint Copy() => new Endpoint
            {
                bone = bone, offset = offset, byRule = byRule, ruleAsset = ruleAsset, rules = rules?.Clone()
            };
        }

        public enum LinkMode { Pair, Chain }
        public LinkMode mode;
        public float propagationSpeed;
        public Endpoint start = new Endpoint();
        public Endpoint end = new Endpoint();
        public float seconds = 1f;
        public Endpoint At(int port) => port == 1 ? start : port == 2 ? end : null;
        internal SkillLinkEffectSettings Copy() => new SkillLinkEffectSettings
        {
            mode = mode, propagationSpeed = propagationSpeed,
            start = start.Copy(), end = end.Copy(), seconds = seconds
        };
    }

    [Preserve]
    public sealed class LinkEffectAction : Action
    {
        public LinkEffectAction() { }
        private LinkEffectAction(Action source) : base(source) { }
        [Preserve] public LinkEffectAction InitAction(Action source) => new LinkEffectAction(source);

        public override void Run(GraphInstance instance, GraphRuntimeState state)
        {
            state.NodeStates[NodeIndex].lastBool = true;
            SkillScheduler.ScheduleGraphAction(instance, mRoot, WaitTime,
                Type == ActionType.Multiple_Time ? Count : 1, Type == ActionType.For_X_Seconds ? KeepTime : 0f,
                Type == ActionType.Only_Once ? .01f : Interval, this, state, null, null);
        }

        // 在同一次事件上下文里各取一次，不向父节点写回选择结果。
        private readonly struct Targets
        {
            private readonly SkillEntityHandle single;
            private readonly List<TargetCandidate> many;
            private readonly SkillTargetRoster roster;
            internal readonly int Count;
            internal Targets(LinkEffectAction action, int port, GraphRuntimeState state)
            {
                var endpoint = action.linkEffect.At(port);
                // 只有“所选目标”整份名单参与串联。显式指定第 N 人仍按单个目标处理。
                var inputs = action.inputPort[port].connectedNodes;
                roster = port == 2 && action.linkEffect.mode == SkillLinkEffectSettings.LinkMode.Chain &&
                    !endpoint.byRule && inputs.Count > 0 && inputs[0] is EntityClass role &&
                    role.Type == EntityType.SelectedTarget && role.selectedListIndex <= 0 ? state.selectedTargets : null;
                // 逐人分支也携带整份名单，只由首位触发一次串联。
                if (roster != null && roster.Count > 0 && state.selectedTargetId != roster.IdAt(0))
                {
                    many = null;
                    single = default;
                    Count = 0;
                    return;
                }
                many = endpoint.byRule ? endpoint.EffectiveRule?.PickMany(state) : null;
                single = endpoint.byRule || roster != null ? default : new SkillEntityHandle(SkillPlayback.ReadEntity(action, port, state));
                Count = roster != null ? roster.Count : endpoint.byRule ? many?.Count ?? 0 : single.Id == 0 ? 0 : 1;
            }

            internal EntityComponent Get(int index) => roster != null
                ? SkillPlayback.FindActor(roster[index])
                : many == null ? single.Actor : many[Count == 1 ? 0 : index].Actor;
        }

        public override void Execute(GraphRuntimeState state)
        {
            if (GameSkillPaths.PresentationDisabled) return;
            if (linkEffect == null || !(linkEffect.seconds > 0f) || float.IsInfinity(linkEffect.seconds) ||
                prefabBinding == null || !prefabBinding.TryGetAddress(out var address)) return;
            var starts = new Targets(this, 1, state);
            if (starts.Count == 0) return;
            var ends = new Targets(this, 2, state);
            if (ends.Count == 0) return;
            double now = CombatClock.Now();
            var root = state.RootState.RootInstance;
            float speed = linkEffect.propagationSpeed;
            if (!(speed >= 0f) || float.IsInfinity(speed)) return;
            if (linkEffect.mode == SkillLinkEffectSettings.LinkMode.Chain)
            {
                for (int i = 0; i < starts.Count; i++)
                {
                    var caster = starts.Get(i);
                    if (!caster || !caster.isActiveAndEnabled) continue;
                    var scene = root && root.scene.IsValid() ? root.scene : caster.gameObject.scene;
                    if (!scene.isLoaded) continue;
                    var from = new Anchor(caster, linkEffect.start);
                    if (!from.TryPoint(out var a)) continue;
                    double at = now, expires = now + linkEffect.seconds;
                    for (int j = 0; j < ends.Count && at < expires; j++)
                    {
                        var target = ends.Get(j);
                        if (!target || !target.isActiveAndEnabled) continue;
                        var to = new Anchor(target, linkEffect.end);
                        if (!to.TryPoint(out var b)) continue;
                        float length = Vector3.Distance(a, b);
                        double travel = speed > 0f ? length / speed : 0;
                        if (length > 0f)
                            new Link(scene, from, to, at, travel, expires).Load(address);
                        from = to;
                        a = b;
                        at += travel;
                    }
                }
                return;
            }
            int pairs = starts.Count == 1 ? ends.Count : ends.Count == 1 ? starts.Count : Mathf.Min(starts.Count, ends.Count);
            for (int i = 0; i < pairs; i++)
            {
                var a = starts.Get(i);
                var b = ends.Get(i);
                if (!a || !b || !a.isActiveAndEnabled || !b.isActiveAndEnabled) continue;
                var scene = root && root.scene.IsValid() ? root.scene : a.gameObject.scene;
                if (!scene.isLoaded) continue;
                var from = new Anchor(a, linkEffect.start);
                var to = new Anchor(b, linkEffect.end);
                double travel = speed > 0f && from.TryPoint(out var p) && to.TryPoint(out var q)
                    ? Vector3.Distance(p, q) / speed : 0;
                new Link(scene, from, to, now, travel, now + linkEffect.seconds).Load(address);
            }
        }

        // 缓存骨骼在层级中的位置，不持有角色、模型或骨骼。换装后重新找挂点。
        private sealed class Anchor
        {
            private readonly SkillEntityHandle handle;
            private readonly string bone;
            private readonly Vector3 offset;
            private int[] path;
            private int modelId, boneId;

            internal Anchor(EntityComponent actor, SkillLinkEffectSettings.Endpoint endpoint)
            {
                handle = new SkillEntityHandle(actor);
                bone = endpoint.bone;
                offset = endpoint.offset;
            }

            internal bool TryPoint(out Vector3 point)
            {
                point = default;
                var actor = handle.Actor;
                if (!actor || !actor.isActiveAndEnabled) return false;
                var root = actor.transform;
                var anchor = root;
                if (!string.IsNullOrEmpty(bone))
                {
                    var model = actor.ActiveModelInstance;
                    int currentModel = model ? model.GetInstanceID() : 0;
                    if (path != null && currentModel == modelId)
                        foreach (int child in path)
                        {
                            if (child >= anchor.childCount) break;
                            anchor = anchor.GetChild(child);
                        }
                    if (currentModel != modelId || anchor.GetInstanceID() != boneId)
                    {
                        anchor = OriginalSkillVisualAction.Anchor(actor, bone);
                        modelId = currentModel;
                        boneId = anchor.GetInstanceID();
                        int depth = 0;
                        for (var t = anchor; t != root; t = t.parent) depth++;
                        path = new int[depth];
                        for (var t = anchor; t != root; t = t.parent) path[--depth] = t.GetSiblingIndex();
                    }
                }
                // 与轨道特效共用受击点回退，挂点存在时仍按挂点局部坐标偏移。
                point = OriginalSkillVisualAction.CuePoint(actor, anchor, bone) + anchor.TransformVector(offset);
                return true;
            }
        }

        private sealed class Link : ISkillScheduledTask
        {
            private readonly Anchor start, end;
            private SkillOwnedPrefabSlot slot;
            private LineRenderer[] lines;
            private Vector3 scale;
            private readonly double startsAt, travel;
            private string pendingAddress;
            private bool disposed;
            public MonoBehaviour Owner { get; }
            public SkillPlayback BusyHost => null;
            public int EnqueueFrame { get; } = CombatClock.FrameCount;
            public bool IsTimedWait => false;
            public double WakeTime { get; }
            public ulong WakeSequence => 0;
            public bool PreTick() => true;

            internal Link(UnityEngine.SceneManagement.Scene scene, Anchor a, Anchor b, double at, double duration, double expires)
            {
                Owner = SkillScheduler.ForScene(scene);
                start = a;
                end = b;
                startsAt = at;
                travel = duration;
                WakeTime = expires;
            }

            internal void Load(string address)
            {
                pendingAddress = address;
                SkillScheduler.EnqueueUpdateTask(this);
                if (CombatClock.Now() >= startsAt && CanShow()) Spawn();
            }

            private void Spawn()
            {
                var address = pendingAddress;
                pendingAddress = null;
                var scene = Owner.gameObject.scene;
                bool synchronous = !GameSkillPaths.UseAsyncPresentation;
                var view = SkillOwnedPrefabSlot.CreateStandalone(scene, "技能链接特效", address, startsAt, Show,
                    activateOnSpawn: false, canSpawn: CanShow);
                // 同步命中缓存时，实例回调可能先于资源槽返回。
                if (disposed && view) view.DisposeSlot();
                else slot = view;
                // 同步加载时资源槽不追帧。若本帧跨过了多个段首，每段分别补到当前时刻。
                if (synchronous && slot && slot.Instance && CombatClock.Now() > startsAt)
                    SkillEffectCatchUp.Advance(slot.Instance, (float)(CombatClock.Now() - startsAt), false);
            }

            private bool CanShow() => !disposed && CombatClock.Now() < WakeTime &&
                start.TryPoint(out _) && end.TryPoint(out _);

            private void Show(GameObject instance)
            {
                lines = instance.GetComponentsInChildren<LineRenderer>(true);
                scale = instance.transform.localScale;
                instance.SetActive(UpdatePose(instance));
            }

            public bool Step()
            {
                if (pendingAddress != null)
                {
                    if (!CanShow()) return false;
                    if (CombatClock.Now() < startsAt) return true;
                    Spawn();
                }
                return slot && !slot.IsDisposed && (slot.Instance ? UpdatePose(slot.Instance) : slot.IsLoading && CanShow());
            }

            private bool UpdatePose(GameObject instance)
            {
                if (disposed || CombatClock.Now() >= WakeTime || !start.TryPoint(out var a) || !end.TryPoint(out var b)) return false;
                if (travel > 0) b = Vector3.Lerp(a, b, (float)((CombatClock.Now() - startsAt) / travel));
                var delta = b - a;
                float distance = delta.magnitude;
                var root = instance.transform;
                root.SetPositionAndRotation(a, distance > .00001f ? Quaternion.LookRotation(delta) : root.rotation);
                scale.z = Mathf.Max(.00001f, distance);
                float width = travel > 0 ? Mathf.Min(1f, distance) : 1f;
                root.localScale = new Vector3(scale.x * width, scale.y * width, scale.z);
                foreach (var line in lines)
                {
                    if (!line || line.positionCount != 2) continue;
                    line.SetPosition(0, line.useWorldSpace ? a : line.transform.InverseTransformPoint(a));
                    line.SetPosition(1, line.useWorldSpace ? b : line.transform.InverseTransformPoint(b));
                }
                return true;
            }

            public void OnDisposed()
            {
                disposed = true;
                lines = null;
                if (slot) slot.DisposeSlot();
                slot = null;
            }
        }
    }
}
