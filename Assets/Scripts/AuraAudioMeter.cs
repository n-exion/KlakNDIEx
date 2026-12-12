using System.Threading;
using UnityEngine;

// Place after NdiAudioOutput to measure the signal delivered to the mixer.
public sealed class AuraAudioMeter : MonoBehaviour
{
    internal readonly AuraLatency latency = new AuraLatency();

    int _frames, _silentBlocks, _blocks, _left, _right;
    float _lastLeft, _lastRight;

    void OnAudioFilterRead(float[] data, int channels)
    {
        if (channels < 2) return;
        latency.Audio(data, channels);
        int left = 0, right = 0;
        float peak = 0;
        for (var i = 0; i < data.Length; i += channels)
        {
            var l = data[i];
            var r = data[i + 1];
            if (_lastLeft <= 0 && l > 0) left++;
            if (_lastRight <= 0 && r > 0) right++;
            _lastLeft = l;
            _lastRight = r;
            peak = Mathf.Max(peak, Mathf.Max(Mathf.Abs(l), Mathf.Abs(r)));
        }
        Interlocked.Add(ref _frames, data.Length / channels);
        Interlocked.Add(ref _left, left);
        Interlocked.Add(ref _right, right);
        if (peak < 0.000001f)
        {
            Interlocked.Increment(ref _silentBlocks);
            latency.Silence(data.Length / channels);
        }
        Interlocked.Increment(ref _blocks);
    }

    public string Sample()
    {
        var frames = Interlocked.Exchange(ref _frames, 0);
        var left = Interlocked.Exchange(ref _left, 0);
        var right = Interlocked.Exchange(ref _right, 0);
        var silent = Interlocked.Exchange(ref _silentBlocks, 0);
        var blocks = Interlocked.Exchange(ref _blocks, 0);
        if (frames == 0) return "No stereo callbacks";
        var scale = (double)AudioSettings.outputSampleRate / frames;
        return $"L/R {left * scale:F0}/{right * scale:F0} Hz   Silent {silent}/{blocks}";
    }
}
