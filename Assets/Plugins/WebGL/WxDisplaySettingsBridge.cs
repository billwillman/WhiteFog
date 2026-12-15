#if (UNITY_WEIXINMINIGAME || WEIXINMINIGAME) && !UNITY_EDITOR
using System.Runtime.InteropServices;
using UnityEngine;

namespace SoftKitty.Platform
{
    internal static class WxDisplaySettingsBridge
    {
        [DllImport("__Internal")]
        private static extern int AB_GetWxAndroidTargetFps();

        // Unity configures the frame loop after game.js starts. Let it apply the Android target.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void ApplyAndroidFrameRate()
        {
            int fps = AB_GetWxAndroidTargetFps();
            if (fps == 60 || fps == 30) Application.targetFrameRate = fps;
        }
    }
}
#endif
