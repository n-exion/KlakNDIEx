using IntPtr = System.IntPtr;

namespace Klak.Ndi {

// Small helper class for NDI recv interop
static class RecvHelper
{
    public static Interop.Source? FindSource(string sourceName)
    {
        foreach (var source in SharedInstance.Find.CurrentSources)
            if (source.NdiName == sourceName) return source;
        return null;
    }

    public static unsafe Interop.Recv TryCreateRecv(string sourceName)
    {
        var source = FindSource(sourceName);
        if (source == null) return null;

        var opt = new Interop.Recv.Settings
          { Source = (Interop.Source)source,
            ColorFormat = Interop.ColorFormat.Fastest,
            Bandwidth = Interop.Bandwidth.Highest };

        return Interop.Recv.Create(opt);
    }

    public static Interop.VideoFrame? TryCaptureVideoFrame
      (Interop.Recv recv, int tolerance, out int skipped)
    {
        skipped = 0;
        // Bound the work even when the sender outpaces the render loop.
        Interop.VideoFrame? latest = null;
        for (var i = 0; i < 10; i++)
        {
            var type = recv.Capture(out var video, IntPtr.Zero, IntPtr.Zero, 0);
            if (type == Interop.FrameType.StatusChange) continue;
            if (type != Interop.FrameType.Video) break;
            if (latest.HasValue)
            {
                recv.FreeVideoFrame(latest.Value);
                skipped++;
            }
            latest = video;
            // Keep short bursts for the next display updates. Never wait for
            // additional frames, and trim longer backlogs as before.
            if (tolerance > 0 && recv.QueuedVideoFrames <= tolerance) break;
        }
        return latest;
    }
}

} // namespace Klak.Ndi
