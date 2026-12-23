#if SKILL_CINEMACHINE
using UnityEngine.SceneManagement;
using Entry = SoftKitty.SkillCameraPriorityCatalog.Entry;

namespace SoftKitty
{
    /// <summary>所有场景共享一个镜头使用权，按节点触发顺序和战斗时间决定归属。</summary>
    public static class SkillCameraManager
    {
        private static CinemachineTrackNode current;
        // 新请求加载期间，画面仍由上一次成功交付的相机输出。
        private static CinemachineTrackNode displayed;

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
            if (previous != displayed) previous?.ReleaseView();

            // 取消未完成的加载也可能触发新请求。
            if (!GameSkillPaths.PresentationDisabled && CanShow(next)) next.LoadView(scene, prefab, now);
            return true;
        }

        internal static bool IsCurrent(CinemachineTrackNode request) => current == request;

        internal static bool CanShow(CinemachineTrackNode request)
            => IsCurrent(request) && CombatClock.Now() < request.WakeTime;

        internal static void SwitchView(CinemachineTrackNode next)
        {
            var previous = displayed;
            displayed = next;
            previous?.DeactivateView();
        }

        internal static bool Step(CinemachineTrackNode request)
        {
            if (IsCurrent(request))
            {
                // 到期时立即放开逻辑使用权，包括仍在等待资源的请求。
                current = null;
                SwitchView(null);
            }
            return displayed == request || request.IsBlendingOut();
        }

        internal static void Release(CinemachineTrackNode request)
        {
            // 场景卸载或重置会直接调用 OnDisposed，不能再等待混合。
            if (IsCurrent(request))
            {
                current = null;
                SwitchView(null);
            }
            if (displayed == request) displayed = null;
            request.ReleaseView();
        }
    }
}
#endif
