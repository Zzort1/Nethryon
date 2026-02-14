// GameSession.cs
using System;
using UnityEngine;
public static class GameSession
{
    // [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    // private static void ResetStatics()
    // {
    //     Clear();
    // }

    // Set these right after login / character pick.
    public static string SelectedCharacterId = null;

    public static string AccessToken = null;

    public static string RefreshToken = null;
    public static string AccountId = null;
    public static string Username = null;

    public static void Clear()
    {
        Debug.LogWarning("[Auth] GameSession.Clear CALLED\n" + Environment.StackTrace);
        SelectedCharacterId = null;
        AccessToken = null;
        RefreshToken = null;
        AccountId = null;
        Username = null;
    }
}
