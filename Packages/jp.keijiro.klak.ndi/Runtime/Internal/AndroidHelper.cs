using UnityEngine;

namespace Klak.Ndi {

// Platform specific helper functions for Android

static class AndroidHelper
{
    #if UNITY_ANDROID && !UNITY_EDITOR

    static AndroidJavaObject _mcastLock;

    internal static AndroidJavaObject GetWifiManager()
    {
        using var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
        using var activity = player.GetStatic<AndroidJavaObject>("currentActivity");
        using var app = activity?.Call<AndroidJavaObject>("getApplicationContext");
        return app?.Call<AndroidJavaObject>("getSystemService", "wifi");
    }

    public static void SetupNetwork()
    {
        try
        {
            using var wifi = GetWifiManager();
            _mcastLock = wifi?.Call<AndroidJavaObject>("createMulticastLock", "KlakNDI");
            _mcastLock?.Call("acquire");
        }
        catch (AndroidJavaException e)
        {
            _mcastLock?.Dispose();
            _mcastLock = null;
            Debug.LogWarning("NDI multicast unavailable: " + e.Message);
        }
    }

    #else

    public static void SetupNetwork() {}

    #endif
}

} // namespace Klak.Ndi
