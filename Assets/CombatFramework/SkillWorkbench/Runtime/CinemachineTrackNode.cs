#if SKILL_CINEMACHINE
#if SKILL_CINEMACHINE_3
using Unity.Cinemachine;
#else
using Cinemachine;
#endif
using UnityEngine;
using UnityEngine.SceneManagement;
using Entry = SoftKitty.SkillCameraPriorityCatalog.Entry;

namespace SoftKitty
{
    /// <summary>一次镜头请求的调度任务，负责加载、配置和释放本次虚拟相机。</summary>
    public sealed class CinemachineTrackNode : ISkillScheduledTask
    {
        internal Entry Priority { get; }
        private SkillOwnedPrefabSlot slot;
        private CinemachineVirtualCameraBase camera;
#if SKILL_CINEMACHINE_3
        private CinemachineBrain outgoingBrain;
        private ICinemachineCamera blendTarget;
#endif

        internal CinemachineTrackNode(Scene scene, Entry priority, double end)
        {
            Owner = SkillScheduler.ForScene(scene);
            Priority = priority;
            WakeTime = end;
        }

        /// <summary>返回是否取得镜头使用权。加载失败也保留原逻辑区间。</summary>
        public static bool TryPlay(Scene scene, string priorityKey, SkillPrefabBinding prefab, float seconds)
            => SkillCameraManager.TryPlay(scene, priorityKey, prefab, seconds);

        internal static bool TryPlay(Scene scene, Entry priority, SkillPrefabBinding prefab, float seconds)
            => SkillCameraManager.TryPlay(scene, priority, prefab, seconds);

        internal void LoadView(Scene scene, SkillPrefabBinding prefab, double startedAt)
        {
            if (prefab == null || !prefab.TryGetAddress(out var address))
            {
                LoadFailed();
                return;
            }
            var view = SkillOwnedPrefabSlot.CreateStandalone(scene, "技能镜头", address, startedAt, Show,
                activateOnSpawn: false, onFailed: LoadFailed, canSpawn: CanShow);
            // 缓存命中时回调可能先于 CreateStandalone 返回，并触发新的镜头。
            if (CanShow() || camera) slot = view;
            else if (view) view.DisposeSlot();
        }

        private bool CanShow() => SkillCameraManager.CanShow(this);

        private void LoadFailed()
        {
            if (SkillCameraManager.IsCurrent(this)) SkillCameraManager.SwitchView(null);
        }

        private void Show(GameObject instance)
        {
            if (!CanShow())
            {
                instance.SetActive(false);
                return;
            }

            var next = instance.GetComponent<CinemachineVirtualCameraBase>();
            if (!next)
            {
                instance.SetActive(false);
                Debug.LogWarning("镜头 Prefab 根物体缺少可用的 Cinemachine 虚拟相机。", instance);
                LoadFailed();
                return;
            }

            // 只改实例。重新启用使相机以节点的优先级进入 Brain 的候选队列。
            next.enabled = false;
            next.Priority = Priority.priority;
            next.enabled = true;
            if (instance) instance.SetActive(CanShow());
            // 组件启用或激活时可能再次触发抢占。
            if (!next || !next.isActiveAndEnabled || !CanShow()) return;
            camera = next;
            SkillCameraManager.SwitchView(this);
        }

        internal static Behaviour VirtualCamera(GameObject root) => root.GetComponent<CinemachineVirtualCameraBase>();

        internal void DeactivateView()
        {
            if (!camera) return;
#if SKILL_CINEMACHINE_3
            var brain = CinemachineCore.FindPotentialTargetBrain(camera);
            if (brain && ReferenceEquals(brain.ActiveVirtualCamera, camera))
                outgoingBrain = brain;
#endif
            // 退出竞争，保留实例供 Brain 读取混合源，包括连续抢占时的嵌套混合。
            camera.gameObject.SetActive(false);
        }

        internal bool IsBlendingOut()
        {
            if (!camera) return false;
#if SKILL_CINEMACHINE_3
            // 混出冻结会把源相机换成快照，IsLive 在第一帧就可能为 false。
            // 只等待本次切换。再次抢占后，仍参与嵌套混合的实例交给 IsLive 判断。
            if (outgoingBrain && outgoingBrain.isActiveAndEnabled && outgoingBrain.IsBlending)
            {
                var target = outgoingBrain.ActiveVirtualCamera;
                if (!ReferenceEquals(target, camera))
                {
                    blendTarget ??= target;
                    if (ReferenceEquals(blendTarget, target)) return true;
                }
            }
            return CinemachineCore.IsLive(camera);
#else
            return CinemachineCore.Instance.IsLive(camera);
#endif
        }

        public MonoBehaviour Owner { get; }
        public SkillPlayback BusyHost => null;
        public int EnqueueFrame { get; } = CombatClock.FrameCount;
        // 获准时等到逻辑截止时间。交接后逐帧检查 Brain 何时不再使用这台相机。
        public bool IsTimedWait => SkillCameraManager.IsCurrent(this);
        public double WakeTime { get; }
        public ulong WakeSequence { get; } = SkillScheduler.NextSequence();
        public bool PreTick() => true;
        public bool Step() => SkillCameraManager.Step(this);

        public void OnDisposed() => SkillCameraManager.Release(this);

        internal void ReleaseView()
        {
            camera = null;
#if SKILL_CINEMACHINE_3
            outgoingBrain = null;
            blendTarget = null;
#endif
            var view = slot;
            slot = null;
            if (view) view.DisposeSlot();
        }
    }
}
#endif
