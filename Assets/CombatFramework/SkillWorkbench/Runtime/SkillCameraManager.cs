#if SKILL_CINEMACHINE
using UnityEngine.SceneManagement;
using Entry = SoftKitty.SkillCameraPriorityCatalog.Entry;

namespace SoftKitty
{
    /// <summary>所有场景共享一个镜头使用权，按节点触发顺序和战斗时间决定归属。</summary>
    public static class SkillCameraManager
    {
        private static CinemachineTrackNode current;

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
            if (current != null && current.WakeTime > now && !priority.CanReplace(current.Priority)) return false;

            var previous = current;
            var next = new CinemachineTrackNode(scene, priority, now + seconds);
            current = next;
            SkillScheduler.EnqueueUpdateTask(next);
            previous?.OnDisposed();

            // 旧镜头停用时可能再次触发抢占，加载前重新核对本次请求。
            if (CanShow(next)) next.LoadView(scene, prefab, now);
            return true;
        }

        internal static bool IsCurrent(CinemachineTrackNode request) => current == request;

        internal static bool CanShow(CinemachineTrackNode request)
            => IsCurrent(request) && CombatClock.Now() < request.WakeTime;

        internal static void Release(CinemachineTrackNode request)
        {
            // 旧调度任务迟到时只能清理自己的资源槽。
            if (IsCurrent(request)) current = null;
            request.ReleaseView();
        }
    }
}
#endif
