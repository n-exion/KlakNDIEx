using System;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Threading;

// Only active for the opt-in latency probe. All timestamps are monotonic µs.
sealed class AuraLatency
{
    public static long Now => (long)(Stopwatch.GetTimestamp() *
                                     (1000000.0 / Stopwatch.Frequency));

    volatile bool _active;
    Thread _clock;
    int _bits = 16, _id, _high, _gap;
    float _peak;
    long _stamp;
    int _offset;
    struct Marker { public long stamp; public int id, offset; }
    readonly Marker[] _markers = new Marker[32];
    volatile int _read, _write;

    public void Video(string metadata)
    {
        var stamp = Now;
        const string prefix = "<aura id=\"";
        if (metadata == null || !metadata.StartsWith(prefix, StringComparison.Ordinal)) return;
        var end = metadata.IndexOf('"', prefix.Length);
        if (end <= prefix.Length ||
            !int.TryParse(metadata.Substring(prefix.Length, end - prefix.Length), out var id)) return;
        if (!_active)
        {
            _active = true;
            _clock = new Thread(Echo) { IsBackground = true, Name = "AURA clock" };
            _clock.Start();
        }
        UnityEngine.Debug.Log($"AURAT V {id} {stamp}");
    }

    // USB via adb reverse. Echo the local timestamp for each host ping.
    void Echo()
    {
        while (_active)
        {
            try
            {
                using var client = new TcpClient { NoDelay = true, ReceiveTimeout = 5000,
                                                   SendTimeout = 1000 };
                client.Connect(IPAddress.Loopback, 38672);
                using var stream = client.GetStream();
                while (_active && stream.ReadByte() == 65)
                    stream.Write(BitConverter.GetBytes(Now), 0, 8);
            }
            catch (Exception e) when (e is SocketException || e is System.IO.IOException) {}
            if (_active) Thread.Sleep(500);
        }
    }

    public void Stop() => _active = false;

    // Right channel pulses clock the signed bits on the left. Sample at
    // pulse center so interpolation and a split across DSP blocks are safe.
    public void Audio(float[] data, int channels)
    {
        if (!_active) return;
        var stamp = Now;
        for (int i = 0; i < data.Length; i += channels)
        {
            // Strobes are four times the tone amplitude before mixer gain.
            // Track a slowly decaying peak across callbacks and packet edges.
            var right = data[i + 1];
            _peak = Math.Max(right, _peak * 0.99999f);
            if (right <= _peak * 0.5f)
            {
                _high = 0;
                if (_gap < 60 && ++_gap == 60) _bits = _id = 0;
                continue;
            }
            _gap = 0;
            if (++_high == 1 && _bits == 0)
            {
                _stamp = stamp;
                _offset = i / channels;
            }
            if (_high != 6 || _bits >= 16) continue;
            _id = (_id << 1) | (data[i] > 0 ? 1 : 0);
            if (++_bits != 16) continue;
            Enqueue(_id, _stamp, _offset);
        }
    }

    public void Silence(int frames)
    {
        if (_active) Enqueue(-1, Now, frames);
    }

    void Enqueue(int id, long stamp, int offset)
    {
        int next = (_write + 1) % _markers.Length;
        if (next == _read) return;
        _markers[_write] = new Marker { id = id, stamp = stamp, offset = offset };
        _write = next;
    }

    public void Flush()
    {
        while (_read != _write)
        {
            var m = _markers[_read];
            _read = (_read + 1) % _markers.Length;
            if (m.id < 0)
                UnityEngine.Debug.Log($"AURAT Silent {m.stamp} {m.offset}");
            else
                UnityEngine.Debug.Log($"AURAT A {m.id} {m.stamp} {m.offset}");
        }
    }
}
