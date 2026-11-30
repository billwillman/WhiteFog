using UnityEngine;

/// <summary>Shared driver for GameStart and standalone resource consumers.</summary>
[AddComponentMenu("")]
public sealed class ResourceManagerFramePump : MonoBehaviour
{
    static int lastFrame = -1;
    static ResourceManagerFramePump instance;
    static bool quitting;
    internal static MonoBehaviour CoroutineHost
    {
        get { EnsureRunning(); return instance; }
    }
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetFrame() { lastFrame = -1; quitting = false; }

    // ResourceMgr is global: its pending callbacks must still be processed
    // after the final scene owner dies. This driver retains NO map/asset/lease.
    public static void EnsureRunning()
    {
        if (!Application.isPlaying || quitting || instance != null) return;
        var go = new GameObject("ResourceManager frame pump") { hideFlags = HideFlags.HideInHierarchy | HideFlags.DontSave };
        instance = go.AddComponent<ResourceManagerFramePump>();
        DontDestroyOnLoad(go);
    }
    void Update() { Tick(); }
    void OnApplicationQuit() { quitting = true; }
    void OnDestroy() { if (instance == this) instance = null; }

    // Unity main thread only. Multiple scenes/loaders must not advance timers
    // more than once per frame. The sole persistent driver owns no assets.
    public static void Tick()
    {
        if (lastFrame == Time.frameCount) return;
        lastFrame = Time.frameCount;
        TimerMgr.Instance.ScaleTick(Time.deltaTime);
        TimerMgr.Instance.UnScaleTick(Time.unscaledDeltaTime);
    }
}
