#if SKILL_CINEMACHINE
using UnityEngine;
using UnityEngine.SceneManagement;
using Entry = SoftKitty.SkillCameraPriorityCatalog.Entry;

namespace SoftKitty
{
    /// <summary>镜头的优先级和结束时间在动作执行时确定，与表现资源是否已加载无关。</summary>
    public sealed class CinemachineTrackNode : ISkillScheduledTask
    {
        private static CinemachineTrackNode current;
        private readonly Entry priority;
        private SkillOwnedPrefabSlot slot;

        private CinemachineTrackNode(Scene scene, Entry priority, double end)
        {
            Owner = SkillScheduler.ForScene(scene);
            this.priority = priority;
            WakeTime = end;
        }

        /// <summary>返回是否取得镜头使用权。加载失败也保留原逻辑区间。</summary>
        public static bool TryPlay(Scene scene, string priorityKey, SkillPrefabBinding prefab, float seconds)
        {
            var catalog = GameSkillPaths.Current?.CameraPriorities;
            return catalog && catalog.TryGetByKey(priorityKey, out var entry) && TryPlay(scene, entry, prefab, seconds);
        }

        internal static bool TryPlay(Scene scene, Entry priority, SkillPrefabBinding prefab, float seconds)
        {
            if (!scene.IsValid() || !scene.isLoaded || string.IsNullOrEmpty(priority.id) ||
                !(seconds > 0f) || float.IsInfinity(seconds)) return false;

            double now = CombatClock.Now();
            if (current != null && current.WakeTime > now && !priority.CanReplace(current.priority)) return false;
            var previous = current;
            var next = new CinemachineTrackNode(scene, priority, now + seconds);
            current = next;
            SkillScheduler.EnqueueUpdateTask(next);
            previous?.OnDisposed();

            // Decide ownership before starting IO. A failed/late load never changes the winner.
            if (current == next && prefab != null && prefab.TryGetAddress(out var address))
            {
                var view = SkillOwnedPrefabSlot.CreateStandalone(scene, "技能镜头", address, now, next.Show, activateOnSpawn: false);
                if (current == next) next.slot = view;
                else if (view) view.DisposeSlot();
            }
            return true;
        }

        private void Show(GameObject instance)
        {
            if (current != this || CombatClock.Now() >= WakeTime)
            {
                instance.SetActive(false);
                return;
            }
            if (!ConfigureCamera(instance, priority.priority))
            {
                instance.SetActive(false);
                Debug.LogWarning("镜头 Prefab 根物体缺少可用的 Cinemachine 虚拟相机。", instance);
                return;
            }
            instance.SetActive(true);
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
        public bool PreTick() => current == this;
        public bool Step() => false;

        public void OnDisposed()
        {
            if (current == this) current = null;
            var view = slot;
            slot = null;
            if (view) view.DisposeSlot();
        }
    }
}
#endif
