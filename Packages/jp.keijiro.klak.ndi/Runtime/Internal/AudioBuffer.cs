using System;
using Klak.Ndi.Interop;

namespace Klak.Ndi {

// Single producer (capture thread), single consumer (Unity DSP thread).
// Publish indices only after copying. One slot stays empty to distinguish full.
sealed class AudioBuffer
{
    readonly int _rate, _channels, _capacity;
    readonly float[] _samples;
    volatile int _read, _write;
    volatile bool _overflow;

    // DSP thread only
    bool _playing;
    double _phase, _speed = 1;

    public static bool IsValid(in AudioFrame frame)
      => frame.Data != IntPtr.Zero && frame.Channels > 0 &&
         frame.SampleRate >= 8000 && frame.SampleRate <= 384000 &&
         frame.Samples > 0 && frame.Samples <= frame.SampleRate * 3 / 10 &&
         (frame.Channels == 1 ||
          (frame.ChannelStrideInBytes >= frame.Samples * sizeof(float) &&
           frame.ChannelStrideInBytes % sizeof(float) == 0));

    public AudioBuffer(in AudioFrame frame)
    {
        _rate = frame.SampleRate;
        _channels = frame.Channels;
        _capacity = _rate * 3 / 10 + 1; // 300 ms
        _samples = new float[_capacity * 2];
    }

    public bool Matches(in AudioFrame frame)
      => _rate == frame.SampleRate && _channels == frame.Channels;

    public unsafe void Write(in AudioFrame frame)
    {
        if (_overflow) return;
        var left = (float*)frame.Data;
        var right = _channels == 1 ? left :
          left + frame.ChannelStrideInBytes / sizeof(float);
        var write = _write;
        var free = (_read - write + _capacity - 1) % _capacity;
        if (frame.Samples > free)
        {
            _overflow = true;
            return;
        }

        for (var i = 0; i < frame.Samples; i++)
        {
            _samples[2 * write] = left[i];
            _samples[2 * write + 1] = right[i];
            if (++write == _capacity) write = 0;
        }
        _write = write;
    }

    void ResetPlayback()
    {
        _playing = false;
        _speed = 1;
        _phase = 0;
    }

    // The caller supplies silence for unused channels and underruns.
    public void Read(float[] data, int channels, int rate)
    {
        if (channels <= 0 || rate <= 0) return;
        if (_overflow)
        {
            // After a DSP pause, discard stale audio and prime from live input.
            _read = _write;
            _overflow = false;
            ResetPlayback();
            return;
        }
        var read = _read;
        var count = (_write - read + _capacity) % _capacity;
        if (!_playing && count < _rate / 20) return; // 50 ms pre-roll

        // Gradually compensate clock drift around 70 ms, with a 20 ms deadband.
        var depth = (double)count / _rate;
        var target = depth > 0.09 ? 1.02 : depth < 0.05 ? 0.98 : 1;
        _speed += (target - _speed) * 0.05;
        var step = _speed * _rate / rate;
        var frames = data.Length / channels;
        if (count < (int)(_phase + frames * step) + 2)
        {
            _read = (read + count) % _capacity;
            ResetPlayback();
            return;
        }

        _playing = true;
        for (var i = 0; i < frames; i++)
        {
            var next = (read + 1) % _capacity;
            var l = _samples[2 * read];
            var r = _samples[2 * read + 1];
            l += (_samples[2 * next] - l) * (float)_phase;
            r += (_samples[2 * next + 1] - r) * (float)_phase;
            data[i * channels] = channels == 1 ? (l + r) * 0.5f : l;
            if (channels > 1) data[i * channels + 1] = r;

            _phase += step;
            var advance = (int)_phase;
            read = (read + advance) % _capacity;
            _phase -= advance;
        }
        _read = read;
    }
}

} // namespace Klak.Ndi
