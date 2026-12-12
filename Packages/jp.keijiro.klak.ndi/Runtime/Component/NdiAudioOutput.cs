using UnityEngine;

namespace Klak.Ndi {

// Use a dedicated clipless AudioSource as a procedural signal generator.
[DisallowMultipleComponent]
[RequireComponent(typeof(NdiReceiver), typeof(AudioSource))]
public sealed class NdiAudioOutput : MonoBehaviour
{
    volatile NdiReceiver _receiver;
    volatile int _rate;

    void OnEnable()
    {
        _receiver = GetComponent<NdiReceiver>();
        _receiver.SetAudioEnabled(true);
        AudioSettings.OnAudioConfigurationChanged += Configure;
        Configure(false);
    }

    void Configure(bool deviceChanged)
    {
        _rate = AudioSettings.outputSampleRate;
        GetComponent<AudioSource>().Play();
    }

    void OnDisable()
    {
        AudioSettings.OnAudioConfigurationChanged -= Configure;
        var receiver = _receiver;
        _receiver = null;
        if (receiver != null) receiver.SetAudioEnabled(false);
    }

    void OnAudioFilterRead(float[] data, int channels)
    {
        System.Array.Clear(data, 0, data.Length);
        _receiver?.ReadAudio(data, channels, _rate);
    }
}

} // namespace Klak.Ndi
