using System;
using UnityEngine;

namespace Klak.Ndi {

// One scope per active playback session. Create/dispose on Unity's main
// thread. Android requires WAKE_LOCK and only honors this hint in foreground.
public sealed class NdiLowLatencyWifi : IDisposable
{
    public bool isHeld { get; private set; }

#if UNITY_ANDROID && !UNITY_EDITOR
    AndroidJavaObject _lock;

    public NdiLowLatencyWifi()
    {
        try
        {
            using var version = new AndroidJavaClass("android.os.Build$VERSION");
            if (version.GetStatic<int>("SDK_INT") < 29) return;
            using var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
            using var activity = player.GetStatic<AndroidJavaObject>("currentActivity");
            using var wifi = activity.Call<AndroidJavaObject>("getSystemService", "wifi");
            if (wifi == null) return;
            using var manager = new AndroidJavaClass("android.net.wifi.WifiManager");
            var mode = manager.GetStatic<int>("WIFI_MODE_FULL_LOW_LATENCY");
            _lock = wifi.Call<AndroidJavaObject>("createWifiLock", mode, "KlakNDI");
            _lock.Call("acquire");
            isHeld = _lock.Call<bool>("isHeld");
        }
        catch (AndroidJavaException e)
        {
            Debug.LogWarning("NDI Wi-Fi low latency unavailable: " + e.Message);
            Dispose();
        }
    }

    public void Dispose()
    {
        if (_lock == null) return;
        try
        {
            if (_lock.Call<bool>("isHeld")) _lock.Call("release");
        }
        catch (AndroidJavaException e)
        {
            Debug.LogWarning("NDI Wi-Fi release failed: " + e.Message);
        }
        finally
        {
            _lock.Dispose();
            _lock = null;
            isHeld = false;
        }
    }
#else
    public void Dispose() {}
#endif
}

} // namespace Klak.Ndi
