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
    int _reserveMs, _windowFrames, _lowWater = int.MaxValue;
    volatile int _targetMs;
    public int TargetMs => _targetMs;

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
        _windowFrames = 0;
        _lowWater = int.MaxValue;
    }

    // Track the least audio left after a DSP block over one second. Short
    // bursts can raise average occupancy while still nearly starving the DSP.
    void Adapt(int remaining, int frames, int rate)
    {
        _lowWater = Math.Min(_lowWater, remaining);
        _windowFrames += frames;
        if (_windowFrames < rate) return;
        if (_lowWater < _rate * 4 / 1000) _reserveMs += 5;
        else if (_lowWater > _rate * 12 / 1000) _reserveMs = Math.Max(0, _reserveMs - 2);
        _windowFrames = 0;
        _lowWater = int.MaxValue;
    }

    // The caller supplies silence for unused channels and underruns.
    public void Read(float[] data, int channels, int rate, int preRollMs = 50,
                     bool adaptive = false)
    {
        if (channels <= 0 || rate <= 0) return;
        if (_overflow)
        {
            // After a DSP pause, discard stale audio and prime from live input.
            _read = _write;
            _overflow = false;
            _reserveMs = 0;
            ResetPlayback();
            return;
        }
        var read = _read;
        var count = (_write - read + _capacity) % _capacity;
        var frames = data.Length / channels;
        var blockSamples = (double)frames * _rate / rate;
        // Leave room for interpolation even when one block exceeds the pre-roll.
        // Until playback starts, an incomplete block is not an underrun.
        var floorMs = Math.Clamp(preRollMs, 10, 200);
        if (!adaptive)
        {
            _reserveMs = _windowFrames = 0;
            _lowWater = int.MaxValue;
        }
        else if (_playing)
        {
            Adapt(count - (int)Math.Ceiling(blockSamples), frames, rate);
        }
        _reserveMs = Math.Min(_reserveMs, Math.Min(65, 200 - floorMs));
        var preRollSamples = _rate * (floorMs + _reserveMs) / 1000;
        var minimum = Math.Max(preRollSamples, (int)Math.Ceiling(blockSamples) + 2);
        _targetMs = (int)Math.Ceiling(1000.0 * minimum / _rate);
        if (!_playing && count < minimum) return;

        // Allow one 60 Hz packet of jitter in adaptive mode. Limit changes
        // to 1% and slew smoothly so a single late packet has little effect.
        var surplus = (double)(count - minimum) / _rate;
        var target = adaptive
          ? (surplus > 0.017 ? 1.01 : surplus < 0 ? 0.99 : 1)
          : (surplus > 0.04 ? 1.02 : surplus < 0 ? 0.98 : 1);
        _speed += (target - _speed) * 0.05;
        var step = _speed * _rate / rate;
        if (count < (int)(_phase + frames * step) + 2)
        {
            if (adaptive) _reserveMs += 15;
            _read = (read + count) % _capacity;
            ResetPlayback();
            return;
        }

        _playing = true;
        // With aligned stereo samples the ring already has Unity's layout.
        // Keep the read index private until both sides of a wrap are copied.
        if (channels == 2 && step == 1 && _phase == 0)
        {
            var first = Math.Min(frames, _capacity - read);
            Array.Copy(_samples, read * 2, data, 0, first * 2);
            if (first < frames)
                Array.Copy(_samples, 0, data, first * 2, (frames - first) * 2);
            _read = (read + frames) % _capacity;
            return;
        }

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
