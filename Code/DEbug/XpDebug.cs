using UnityEngine;

public static class XpDebug
{
    // flip this to false to mute everything fast
    public const bool On = true;

    public static void Log(Object ctx, string msg)
    {
        if (On) Debug.Log($"[XP-DEBUG] {msg}", ctx);
    }
    public static void Warn(Object ctx, string msg)
    {
        if (On) Debug.LogWarning($"[XP-DEBUG] {msg}", ctx);
    }
    public static void Err(Object ctx, string msg)
    {
        Debug.LogError($"[XP-DEBUG] {msg}", ctx);
    }
}
