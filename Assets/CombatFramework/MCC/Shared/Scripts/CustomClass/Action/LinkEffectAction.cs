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

        public Endpoint start = new Endpoint();
        public Endpoint end = new Endpoint();
        public float seconds = 1f;
        public Endpoint At(int port) => port == 1 ? start : port == 2 ? end : null;
        internal SkillLinkEffectSettings Copy() => new SkillLinkEffectSettings
        {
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
            internal readonly int Count;
            internal Targets(LinkEffectAction action, int port, GraphRuntimeState state)
            {
                var endpoint = action.linkEffect.At(port);
                many = endpoint.byRule ? endpoint.EffectiveRule?.PickMany(state) : null;
                single = endpoint.byRule ? default : new SkillEntityHandle(SkillPlayback.ReadEntity(action, port, state));
                Count = endpoint.byRule ? many?.Count ?? 0 : single.Id == 0 ? 0 : 1;
            }

            internal EntityComponent Get(int index) => many == null ? single.Actor : many[Count == 1 ? 0 : index].Actor;
        }

        public override void Execute(GraphRuntimeState state)
        {
            if (linkEffect == null || !(linkEffect.seconds > 0f) || float.IsInfinity(linkEffect.seconds) ||
                prefabBinding == null || !prefabBinding.TryGetAddress(out var address)) return;
            var starts = new Targets(this, 1, state);
            if (starts.Count == 0) return;
            var ends = new Targets(this, 2, state);
            int pairs = starts.Count == 1 ? ends.Count : ends.Count == 1 ? starts.Count : Mathf.Min(starts.Count, ends.Count);
            double now = CombatClock.Now();
            for (int i = 0; i < pairs; i++)
            {
                var a = starts.Get(i);
                var b = ends.Get(i);
                if (!a || !b || !a.isActiveAndEnabled || !b.isActiveAndEnabled) continue;
                var root = state.RootState.RootInstance;
                var scene = root && root.scene.IsValid() ? root.scene : a.gameObject.scene;
                if (scene.isLoaded) new Link(scene, a, b, linkEffect, now).Load(scene, address, now);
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
            private bool disposed;
            public MonoBehaviour Owner { get; }
            public SkillPlayback BusyHost => null;
            public int EnqueueFrame { get; } = CombatClock.FrameCount;
            public bool IsTimedWait => false;
            public double WakeTime { get; }
            public ulong WakeSequence => 0;
            public bool PreTick() => true;

            internal Link(UnityEngine.SceneManagement.Scene scene, EntityComponent a, EntityComponent b,
                SkillLinkEffectSettings settings, double now)
            {
                Owner = SkillScheduler.ForScene(scene);
                start = new Anchor(a, settings.start);
                end = new Anchor(b, settings.end);
                WakeTime = now + settings.seconds;
            }

            internal void Load(UnityEngine.SceneManagement.Scene scene, string address, double now)
            {
                SkillScheduler.EnqueueUpdateTask(this);
                if (!CanShow()) return;
                var view = SkillOwnedPrefabSlot.CreateStandalone(scene, "技能链接特效", address, now, Show,
                    activateOnSpawn: false, canSpawn: CanShow);
                // 同步命中缓存时，实例回调可能先于资源槽返回。
                if (disposed && view) view.DisposeSlot();
                else slot = view;
            }

            private bool CanShow() => !disposed && CombatClock.Now() < WakeTime &&
                start.TryPoint(out _) && end.TryPoint(out _);

            private void Show(GameObject instance)
            {
                lines = instance.GetComponentsInChildren<LineRenderer>(true);
                scale = instance.transform.localScale;
                instance.SetActive(UpdatePose(instance));
            }

            public bool Step() => slot && !slot.IsDisposed && (slot.Instance ? UpdatePose(slot.Instance) : slot.IsLoading && CanShow());

            private bool UpdatePose(GameObject instance)
            {
                if (disposed || CombatClock.Now() >= WakeTime || !start.TryPoint(out var a) || !end.TryPoint(out var b)) return false;
                var delta = b - a;
                float distance = delta.magnitude;
                var root = instance.transform;
                root.SetPositionAndRotation(a, distance > .00001f ? Quaternion.LookRotation(delta) : root.rotation);
                scale.z = Mathf.Max(.00001f, distance);
                root.localScale = scale;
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
