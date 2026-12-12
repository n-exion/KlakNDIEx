using IntPtr = System.IntPtr;

namespace Klak.Ndi {

// Small helper class for NDI recv interop
static class RecvHelper
{
    public static Interop.Recv TryCreateRecv(string sourceName)
    {
        lock (SharedInstance.FindLock)
        {
            var find = SharedInstance.Find;
            if (find == null) return null;
            foreach (var source in find.CurrentSources)
            {
                if (source.NdiName != sourceName) continue;
                var opt = new Interop.Recv.Settings
                  { Source = source,
                    ColorFormat = Interop.ColorFormat.Fastest,
                    Bandwidth = Interop.Bandwidth.Highest };
                var recv = Interop.Recv.Create(opt);
                if (recv != null && !recv.IsInvalid) return recv;
                recv?.Dispose();
                return null;
            }
            return null;
        }
    }

    public static Interop.VideoFrame? TryCaptureVideoFrame
      (Interop.Recv recv, int tolerance, out int skipped)
    {
        skipped = 0;
        // Bound the work even when the sender outpaces the render loop.
        Interop.VideoFrame? latest = null;
        try
        {
            for (var i = 0; i < 10; i++)
            {
                var type = recv.Capture(out var video, IntPtr.Zero, IntPtr.Zero, 0);
                if (type == Interop.FrameType.StatusChange) continue;
                if (type != Interop.FrameType.Video) break;
                var previous = latest;
                latest = video;
                if (previous.HasValue)
                {
                    recv.FreeVideoFrame(previous.Value);
                    skipped++;
                }
                // Keep short bursts for later updates without waiting.
                if (tolerance > 0 && recv.QueuedVideoFrames <= tolerance) break;
            }
            return latest;
        }
        catch
        {
            if (latest.HasValue) recv.FreeVideoFrame(latest.Value);
            throw;
        }
    }
}

} // namespace Klak.Ndi
