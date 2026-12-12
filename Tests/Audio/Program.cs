// Run with dotnet run --project Tests/Audio
using System;
using Klak.Ndi;
using Klak.Ndi.Interop;

static class Program
{
    static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    static unsafe void Main()
    {
        const int stride = 512;
        var samples = new float[stride * 2];
        fixed (float* ptr = samples)
        {
            var frame = new AudioFrame
            {
                SampleRate = 48000, Channels = 2, Samples = 480,
                Data = (IntPtr)ptr, ChannelStrideInBytes = stride * sizeof(float)
            };
            Check(AudioBuffer.IsValid(frame), "Padded stereo");
            var bad = frame;
            bad.ChannelStrideInBytes = 4;
            Check(!AudioBuffer.IsValid(bad), "Reject overlapping planes");

            var buffer = new AudioBuffer(frame);
            var output = new float[960];
            Array.Fill(samples, 0.25f, 0, stride);
            Array.Fill(samples, 0.75f, stride, stride);
            for (var i = 0; i < 4; i++) buffer.Write(frame);
            buffer.Read(output, 2, 48000);
            Check(output[0] == 0, "Wait for pre-roll");
            for (var i = 0; i < 100; i++)
            {
                buffer.Write(frame);
                buffer.Read(output, 2, 48000);
                Check(output[0] == 0.25f && output[959] == 0.75f, "Wrap and stride");
            }

            buffer.Read(output, 1, 48000);
            Check(output[0] == 0.5f, "Mono mix");
            for (var i = 0; i < 31; i++) buffer.Write(frame);
            Array.Clear(output);
            buffer.Read(output, 2, 48000);
            Check(output[0] == 0, "Flush after overflow");

            frame.Channels = 1;
            Check(!buffer.Matches(frame), "Format change");
            buffer = new AudioBuffer(frame);
            for (var i = 0; i < 6; i++) buffer.Write(frame);
            for (var i = 0; i < 6; i++) buffer.Read(output, 2, 48000);
            Array.Clear(output);
            buffer.Read(output, 2, 48000);
            Check(output[0] == 0, "Underrun");
            buffer.Write(frame);
            buffer.Read(output, 2, 48000);
            Check(output[0] == 0, "Re-prime after underrun");

            for (var i = 0; i < 4; i++) buffer.Write(frame);
            buffer.Read(output, 2, 48000);
            Check(output[0] == 0.25f, "Resume playback");

            buffer = new AudioBuffer(frame);
            for (var i = 0; i < 480; i++) samples[i] = i;
            for (var i = 0; i < 6; i++) buffer.Write(frame);
            var block = new float[256];
            buffer.Read(block, 2, 44100);
            buffer.Read(block, 2, 44100);
            Check(Math.Abs(block[0] - 128 * 48000.0 / 44100) < 0.001 &&
                  block[0] == block[1], "Fractional phase and mono duplication");
        }
        Console.WriteLine("Audio buffer checks passed");
    }
}
