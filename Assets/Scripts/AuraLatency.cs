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

    volatile Thread _clock;
    readonly object _gate = new object();
    TcpClient _client;
    AuraMarkerDecoder _decoder;
    Thread _audioOwner;
    struct Marker { public long stamp; public int id, offset; }
    readonly Marker[] _markers = new Marker[1024];
    volatile int _read, _write;
    int _dropped;

    public void Video(string metadata)
    {
        var stamp = Now;
        const string prefix = "<aura id=\"";
        if (metadata == null || !metadata.StartsWith(prefix, StringComparison.Ordinal)) return;
        var end = metadata.IndexOf('"', prefix.Length);
        if (end <= prefix.Length ||
            !int.TryParse(metadata.Substring(prefix.Length, end - prefix.Length), out var id)) return;
        if (_clock == null)
        {
            _clock = new Thread(Echo) { IsBackground = true, Name = "AURA clock" };
            _clock.Start();
        }
        UnityEngine.Debug.Log($"AURAT V {id} {stamp}");
    }

    // A previous worker must never resume on a new session's connection.
    void Echo()
    {
        var owner = Thread.CurrentThread;
        while (_clock == owner)
        {
            try
            {
                using var client = new TcpClient { NoDelay = true, ReceiveTimeout = 5000,
                                                   SendTimeout = 1000 };
                lock (_gate)
                {
                    if (_clock != owner) return;
                    _client = client;
                }
                client.Connect(IPAddress.Loopback, 38672);
                using var stream = client.GetStream();
                while (_clock == owner && stream.ReadByte() == 65 && _clock == owner)
                    stream.Write(BitConverter.GetBytes(Now), 0, 8);
            }
            catch (InvalidOperationException) when (_clock != owner) {}
            catch (Exception e) when (e is SocketException || e is System.IO.IOException ||
                                      e is ObjectDisposedException) {}
            lock (_gate)
            {
                if (_clock != owner) return;
                _client = null;
                Monitor.Wait(_gate, 500);
            }
        }
    }

    public void Stop()
    {
        lock (_gate)
        {
            _clock = null;
            _client?.Close();
            _client = null;
            Monitor.PulseAll(_gate);
        }
        Flush();
    }

    public void Audio(float[] data, int channels)
    {
        var owner = _clock;
        if (owner == null) return;
        if (owner != _audioOwner)
        {
            _audioOwner = owner;
            _decoder = default;
        }
        var stamp = Now;
        for (int i = 0; i < data.Length; i += channels)
            if (_decoder.Push(data[i], data[i + 1], stamp, i / channels))
                Enqueue(_decoder.Id, _decoder.Stamp, _decoder.Offset);
    }

    public void Silence(int frames)
    {
        if (_clock != null) Enqueue(-1, Now, frames);
    }

    void Enqueue(int id, long stamp, int offset)
    {
        int next = (_write + 1) % _markers.Length;
        if (next == _read)
        {
            Interlocked.Increment(ref _dropped);
            return;
        }
        _markers[_write] = new Marker { id = id, stamp = stamp, offset = offset };
        _write = next;
    }

    public void Flush()
    {
        var dropped = Interlocked.Exchange(ref _dropped, 0);
        if (dropped != 0) UnityEngine.Debug.Log($"AURAT Overflow {dropped}");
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

// DSP-thread only. Validate both halves of the 24-sample clock period.
// Gain varies by device, so a fixed amplitude cutoff would miss quiet pulses.
struct AuraMarkerDecoder
{
    int _bits, _high, _gap, _bit;
    bool _armed;
    float _peak;
    public int Id { get; private set; }
    public long Stamp { get; private set; }
    public int Offset { get; private set; }

    public bool Push(float left, float right, long stamp, int offset)
    {
        _peak = Math.Max(right, _peak * 0.99999f);
        if (right > _peak * 0.5f)
        {
            if (_high == 0)
            {
                if (_bits == 0)
                {
                    Stamp = stamp;
                    Offset = offset;
                }
                else if (_gap < 9 || _gap > 15) _bits = 16;
            }
            _gap = 0;
            if (_high < 16 && ++_high == 6) _bit = left > 0 ? 1 : 0;
            return false;
        }

        if (_gap < 60 && ++_gap == 60)
        {
            _armed = true;
            _bits = Id = 0;
        }
        if (_high == 0) return false;
        var width = _high;
        _high = 0;
        // Wait for the falling edge even on bit 16. A 660 Hz tone can
        // cross the threshold after silence, but stays high for ~24 samples.
        if (width < 9 || width > 15) _bits = 16;
        if (!_armed || _bits >= 16) return false;
        Id = (Id << 1) | _bit;
        return ++_bits == 16 && Id % 6 == 0;
    }
}
