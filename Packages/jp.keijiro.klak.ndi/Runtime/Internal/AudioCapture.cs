using System.Threading;
using Klak.Ndi.Interop;

namespace Klak.Ndi {

// One worker per receiver session. Never reuse a buffer or handle on restart.
sealed class AudioCapture
{
    readonly Recv _recv;
    readonly Thread _worker;
    const int ShutdownTimeoutMs = 100;
    int _owners = 2; // Main thread and capture worker
    volatile bool _stop;
    volatile AudioBuffer _buffer;

    public AudioCapture(Recv recv)
    {
        _recv = recv;
        _worker = new Thread(Run) { IsBackground = true, Name = "NDI audio" };
        _worker.Start();
    }

    public int TargetMs => _buffer?.TargetMs ?? 0;

    public void Read(float[] data, int channels, int rate, int preRollMs, bool adaptive)
      => _buffer?.Read(data, channels, rate, preRollMs, adaptive);

    // The main thread has finished using the shared video/audio handle.
    public void StopAndDisposeReceiver()
    {
        // Hand off final disposal before asking the worker to exit. If a native
        // call stalls, the worker retains its handle until the frame is freed.
        ReleaseReceiver();
        _stop = true;
        if (!_worker.Join(ShutdownTimeoutMs))
            UnityEngine.Debug.LogWarning
              ("NDI audio shutdown timed out. Receiver cleanup will continue in the background.");
    }

    void ReleaseReceiver()
    {
        if (Interlocked.Decrement(ref _owners) == 0) _recv.Dispose();
    }

    void Run()
    {
        try
        {
            while (!_stop)
            {
                var type = _recv.CaptureAudio(out var frame, 10);
                if (type == FrameType.Error) Thread.Sleep(10);
                if (type != FrameType.Audio) continue;
                try
                {
                    if (!AudioBuffer.IsValid(frame)) continue;
                    var buffer = _buffer;
                    if (buffer == null || !buffer.Matches(frame))
                        _buffer = buffer = new AudioBuffer(frame);
                    buffer.Write(frame);
                }
                finally
                {
                    _recv.FreeAudioFrame(frame);
                }
            }
        }
        catch (System.Exception e)
        {
            UnityEngine.Debug.LogException(e);
        }
        finally
        {
            // A failed worker must leave the handle alive for video.
            ReleaseReceiver();
        }
    }
}

} // namespace Klak.Ndi
