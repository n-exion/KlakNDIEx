using System;
using System.Threading;
using Klak.Ndi;
using Klak.Ndi.Interop;

// Simulate a native call that holds a frame until the test lets it return.
namespace Klak.Ndi.Interop
{
    sealed partial class Recv
    {
        public readonly ManualResetEventSlim Entered = new();
        public readonly ManualResetEventSlim Resume = new();
        public readonly ManualResetEventSlim Disposed = new();
        public int Freed, DisposeCount, FreedAtDispose;

        public FrameType CaptureAudio(out AudioFrame frame, uint timeout)
        {
            Entered.Set();
            Resume.Wait();
            frame = default;
            return FrameType.Audio;
        }

        public void FreeAudioFrame(in AudioFrame frame) => Freed++;

        public void Dispose()
        {
            FreedAtDispose = Freed;
            Interlocked.Increment(ref DisposeCount);
            Disposed.Set();
        }
    }
}

namespace UnityEngine
{
    static class Debug
    {
        public static int Warnings;
        public static void Log(string message) {}
        public static void LogWarning(string message) => Warnings++;
        public static void LogException(Exception error) => throw error;
    }
}

static class CaptureChecks
{
    public static void Run(bool stall)
    {
        var recv = new Recv();
        var capture = new AudioCapture(recv);
        if (!recv.Entered.Wait(2000)) throw new Exception("Capture never started");

        var stop = new Thread(capture.StopAndDisposeReceiver) { IsBackground = true };
        stop.Start();
        try
        {
            if (stall)
            {
                if (!stop.Join(2000) || recv.Disposed.IsSet || UnityEngine.Debug.Warnings != 1)
                    throw new Exception("Timeout must leave the live receiver with the worker");
            }
            else
            {
                // Release capture only once the stopping thread is waiting for it.
                if (!SpinWait.SpinUntil(() => !stop.IsAlive ||
                    (stop.ThreadState & ThreadState.WaitSleepJoin) != 0, 2000) ||
                    !stop.IsAlive)
                    throw new Exception("Stop did not wait for the in-flight frame");
            }
        }
        finally
        {
            recv.Resume.Set();
        }

        if (!stop.Join(2000) || (!stall && !recv.Disposed.IsSet) ||
            !recv.Disposed.Wait(2000) ||
            recv.DisposeCount != 1 || recv.FreedAtDispose != 1)
            throw new Exception("Expected frame release before a single receiver disposal");
    }
}
