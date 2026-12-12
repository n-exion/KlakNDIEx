using System.Threading;
using Klak.Ndi.Interop;

namespace Klak.Ndi {

// One worker per receiver session. Never reuse a buffer or handle on restart.
sealed class AudioCapture
{
    readonly Recv _recv;
    int _owners = 2; // Main thread and capture worker
    volatile bool _stop;
    volatile AudioBuffer _buffer;

    public AudioCapture(Recv recv)
    {
        _recv = recv;
        new Thread(Run) { IsBackground = true, Name = "NDI audio" }.Start();
    }

    public void Read(float[] data, int channels, int rate)
      => _buffer?.Read(data, channels, rate);

    // The main thread has finished using the shared video/audio handle.
    public void StopAndDisposeReceiver()
    {
        _stop = true;
        ReleaseReceiver();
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
