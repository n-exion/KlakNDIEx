using System;
using System.Threading;
using Klak.Ndi;
using Klak.Ndi.Interop;

// Managed stand-ins for finder-owned data and native capture failures.
namespace Klak.Ndi.Interop
{
    enum ColorFormat { Fastest }
    enum Bandwidth { Highest }

    sealed class Send : IDisposable
    {
        public static Send Create(string name) => new Send();
        public void Dispose() {}
    }

    sealed class Find : IDisposable
    {
        public static Find Last;
        public static Find Create(string ip) => Last = new Find();
        public bool IsInvalid => false;
        public bool Released;
        public Span<Source> CurrentSources => new Source[1];
        public void Dispose() => Released = true;
    }

    sealed partial class Recv
    {
        public struct Settings
        {
            public Source Source;
            public ColorFormat ColorFormat;
            public Bandwidth Bandwidth;
        }
        public static Func<Recv> Factory;
        public static Recv Create(in Settings settings) => Factory();
        public bool IsInvalid;
        public int Calls, Releases;
        public int QueuedVideoFrames => throw new EntryPointNotFoundException();
        public FrameType Capture(out VideoFrame video, IntPtr audio, IntPtr meta, uint timeout)
        {
            if (++Calls > 2) throw new EntryPointNotFoundException();
            video = new VideoFrame { Timecode = Calls };
            return FrameType.Video;
        }
        public void FreeVideoFrame(in VideoFrame frame)
        {
            if (++Releases != frame.Timecode) throw new Exception("Wrong frame released");
        }
    }
}

static class VideoChecks
{
    public static void Run()
    {
        var invalid = new Recv { IsInvalid = true };
        Recv.Factory = () =>
        {
            if (!Monitor.IsEntered(SharedInstance.FindLock))
                throw new Exception("Source pointers escaped the finder lock");
            return invalid;
        };
        // The stub source's null name matches this query.
        if (RecvHelper.TryCreateRecv(null) != null || invalid.DisposeCount != 1)
            throw new Exception("Invalid receiver retained");
        var old = Find.Last;
        NdiFinder.SetExtraAddress(null);
        if (!old.Released || old == Find.Last) throw new Exception("Finder not replaced");

        foreach (var tolerance in new[] { 0, 4 })
        {
            var recv = new Recv();
            try
            {
                RecvHelper.TryCaptureVideoFrame(recv, tolerance, out _);
                throw new Exception("Capture error swallowed");
            }
            catch (EntryPointNotFoundException)
            {
                if (recv.Releases != (tolerance == 0 ? 2 : 1))
                    throw new Exception("Native video frame leaked");
            }
        }
    }
}
