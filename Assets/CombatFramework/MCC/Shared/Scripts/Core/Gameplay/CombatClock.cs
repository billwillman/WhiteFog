using UnityEngine;

namespace SoftKitty
{
    public static class CombatClock
    {
        /// <summary>当前战斗时间，单位为秒，随游戏时间缩放。</summary>
        public static double Now() => Time.timeAsDouble;
    }
}
