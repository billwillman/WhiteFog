#if SKILL_CINEMACHINE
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
            if (prefab == null || !prefab.TryGetAddress(out var address)) return;
            var view = SkillOwnedPrefabSlot.CreateStandalone(scene, "技能镜头", address, startedAt, Show,
                activateOnSpawn: false, canSpawn: CanShow);
            // 缓存命中时回调可能先于 CreateStandalone 返回，并触发新的镜头。
            if (CanShow()) slot = view;
            else if (view) view.DisposeSlot();
        }

        private bool CanShow() => SkillCameraManager.CanShow(this);

        private void Show(GameObject instance)
        {
            if (!CanShow())
            {
                instance.SetActive(false);
                return;
            }
            if (!ConfigureCamera(instance, Priority.priority))
            {
                instance.SetActive(false);
                Debug.LogWarning("镜头 Prefab 根物体缺少可用的 Cinemachine 虚拟相机。", instance);
                return;
            }
            // Enabling the virtual camera may itself trigger a new request.
            if (instance) instance.SetActive(CanShow());
        }

        // The optional Cinemachine packages have different assembly names and priority APIs.
        // Only write to the spawned virtual camera, never to the source Prefab.
        internal static Behaviour VirtualCamera(GameObject root)
        {
            foreach (var component in root.GetComponents<Behaviour>())
            {
                if (!component) continue;
                for (var type = component.GetType(); type != null; type = type.BaseType)
                    if (type.FullName is "Cinemachine.CinemachineVirtualCameraBase" or "Unity.Cinemachine.CinemachineVirtualCameraBase")
                        return component;
            }
            return null;
        }

        private static bool ConfigureCamera(GameObject instance, int priority)
        {
            var camera = VirtualCamera(instance);
            if (!camera) return false;
            camera.enabled = false;
            var type = camera.GetType();
            var priority2 = type.GetField("m_Priority");
            if (priority2 != null) priority2.SetValue(camera, priority);
            else
            {
                var priority3 = type.GetField("Priority");
                var value = priority3?.FieldType.GetProperty("Value");
                if (value == null || !value.CanWrite) return false;
                var settings = priority3.GetValue(camera);
                value.SetValue(settings, priority);
                priority3.SetValue(camera, settings);
            }
            camera.enabled = true;
            return true;
        }

        public MonoBehaviour Owner { get; }
        public SkillPlayback BusyHost => null;
        public int EnqueueFrame { get; } = CombatClock.FrameCount;
        public bool IsTimedWait => true;
        public double WakeTime { get; }
        public ulong WakeSequence { get; } = SkillScheduler.NextSequence();
        public bool PreTick() => SkillCameraManager.IsCurrent(this);
        public bool Step() => false;

        public void OnDisposed() => SkillCameraManager.Release(this);

        internal void ReleaseView()
        {
            var view = slot;
            slot = null;
            if (view) view.DisposeSlot();
        }
    }
}
#endif
