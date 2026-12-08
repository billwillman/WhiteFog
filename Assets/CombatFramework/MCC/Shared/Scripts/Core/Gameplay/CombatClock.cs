using UnityEngine;

namespace SoftKitty
{
    public static class CombatClock
    {
        private static bool useManualClock;
        private static double manualNow;
        private static float manualDeltaTime;
        private static float manualFixedDeltaTime;
        private static int manualFrameCount;

        /// <summary>当前战斗时间，单位为秒，随游戏时间缩放。</summary>
        public static double Now() => useManualClock ? manualNow : Time.timeAsDouble;

        public static float DeltaTime => useManualClock ? manualDeltaTime : Time.deltaTime;
        public static float FixedDeltaTime => useManualClock ? manualFixedDeltaTime : Time.fixedDeltaTime;
        public static int FrameCount => useManualClock ? manualFrameCount : Time.frameCount;

        internal static void BeginManualClock(double startNow = 0d, int startFrame = 1, float fixedDt = 0.02f)
        {
            useManualClock = true;
            manualNow = startNow;
            manualDeltaTime = 0f;
            manualFixedDeltaTime = fixedDt;
            manualFrameCount = startFrame;
        }

        internal static void AdvanceManualFrame(float deltaTime)
        {
            if (!useManualClock) return;
            manualDeltaTime = Mathf.Max(0f, deltaTime);
            manualNow += manualDeltaTime;
            manualFrameCount++;
        }

        internal static void AdvanceManualFixedStep(float fixedDeltaTime)
        {
            if (!useManualClock) return;
            manualFixedDeltaTime = Mathf.Max(0f, fixedDeltaTime);
            manualNow += manualFixedDeltaTime;
        }

        internal static void EndManualClock()
        {
            useManualClock = false;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState()
        {
            useManualClock = false;
            manualNow = 0d;
            manualDeltaTime = 0f;
            manualFixedDeltaTime = 0f;
            manualFrameCount = 0;
        }
    }
}
